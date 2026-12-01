using System.IO.Ports;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;

namespace NcSender.Server.Dongle;

/// <summary>
/// Combined USB scanner + wireless subscriber + priority arbiter for the
/// ncprobe device. Presents a single <see cref="INcProbeSource"/> that
/// status consumers read without knowing which transport
/// the payload arrived on.
///
/// Priority: wired (USB) wins whenever a ncprobe device is present on a USB
/// serial port. The wireless path keeps flowing (dongle still hears it,
/// heartbeats still arrive) but its <see cref="MessageReceived"/> notifications
/// are suppressed while USB is up — first-arrival semantics with less noise.
/// USB disconnect flips priority back to wireless within one heartbeat.
///
/// USB discovery: background probe of unclaimed serial ports every
/// <see cref="ScanIntervalMs"/> ms. Each candidate gets a <c>$ID</c> and
/// ~800 ms window; only <c>$ID:ncprobe</c> is claimed. Other identities /
/// CNC-looking greetings release the port immediately.
/// </summary>
public sealed class NcProbeRouter : INcProbeSource, IHostedService, IDisposable
{
    // The 3D Wireless Probe's device tag. Builds before the nc3DAir rename
    // answer as "ncprobe"; both are accepted, and wireless commands go to
    // whichever name the probe last spoke under.
    private const string DeviceName = "nc3dair";
    private const string LegacyDeviceName = "ncprobe";
    private static bool IsProbeName(string name) =>
        string.Equals(name, DeviceName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, LegacyDeviceName, StringComparison.OrdinalIgnoreCase);
    private volatile string _wirelessName = DeviceName;
    private const int ScanIntervalMs = 4000;
    private const int IdentifyTimeoutMs = 800;
    private const int BaudRate = 115200;

    private readonly IDongleDeviceService _devices;
    private readonly INcSenderUsbCatalog _usbCatalog;
    private readonly ILogger<NcProbeRouter> _logger;

    // Active USB link (null when wireless-only)
    private SerialPort? _usbPort;
    private string? _usbPortPath;
    private readonly object _usbLock = new();
    private readonly List<byte> _usbRxBuf = new(256);

    private CancellationTokenSource? _cts;
    private Task? _scanTask;

    // Someone waiting for the probe's answer to a command sent down the cable.
    private sealed record Waiter(Func<string, bool> Match, TaskCompletionSource<string?> Reply);
    private readonly List<Waiter> _waiters = new();

    public bool UsbActive => _usbPort is { IsOpen: true };

    public event Action<string>? MessageReceived;
    public event Action<bool>? ConnectivityChanged;

    public NcProbeRouter(
        IDongleDeviceService devices,
        INcSenderUsbCatalog usbCatalog,
        ILogger<NcProbeRouter> logger)
    {
        _devices = devices;
        _usbCatalog = usbCatalog;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Wireless subscription is cheap and adds no side-effects, so we
        // always hook it — the enable gate only guards the USB scanner.
        _devices.DeviceMessageReceived += OnWirelessMessage;
        _devices.DeviceConnectivityChanged += OnWirelessConnectivity;
        _cts = new CancellationTokenSource();
        _scanTask = Task.Run(() => ScanLoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _devices.DeviceMessageReceived -= OnWirelessMessage;
        _devices.DeviceConnectivityChanged -= OnWirelessConnectivity;
        _cts?.Cancel();
        CloseUsb("shutdown");
        return _scanTask ?? Task.CompletedTask;
    }

    public void Dispose()
    {
        _cts?.Dispose();
        CloseUsb("dispose");
    }

    // ---- wireless side ----

    private void OnWirelessMessage(string name, string payload)
    {
        if (!IsProbeName(name)) return;
        _wirelessName = name;
        if (UsbActive) return;   // wired wins — swallow wireless while USB is up
        Fire(payload);
    }

    private void OnWirelessConnectivity(string name, bool connected)
    {
        if (!IsProbeName(name)) return;
        if (connected) _wirelessName = name;
        if (UsbActive) return;
        FireConnectivity(connected);
    }

    // ---- USB side ----

    private async Task ScanLoopAsync(CancellationToken ct)
    {
        // Small startup delay to let the pendant/CNC scanner claim their ports
        // first, so we don't collide on the same candidates.
        try { await Task.Delay(2000, ct); } catch { return; }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (UsbActive) CheckUsbAlive();
                // Don't re-grab the port underneath an in-flight update.
                if (!UsbActive && Volatile.Read(ref _flashHold) == 0) ProbeOnce();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "NcProbeRouter scan tick threw");
            }
            try { await Task.Delay(ScanIntervalMs, ct); } catch { break; }
        }
    }

    private void ProbeOnce()
    {
        foreach (var port in EnumerateCandidatePorts())
        {
            SerialPort? sp = null;
            try
            {
                // With the catalog filter every candidate is already a
                // known-VID/PID NcProbe — no third-party device can appear
                // here. Open with DTR/RTS FALSE anyway so we never toggle
                // reset lines on the NcProbe itself during identification.
                sp = new SerialPort(port, BaudRate)
                {
                    // DTR HIGH. It was low to avoid kicking the auto-reset
                    // circuit on a CH340-bridged board, but the NcProbe is a
                    // native-USB S3: there is no reset circuit to protect, and
                    // TinyUSB CDC only transmits once the host asserts DTR — so
                    // with it low the device never answered "$ID" and wired
                    // identification could never succeed.
                    DtrEnable = true,
                    RtsEnable = false,
                    ReadTimeout = 200,
                    WriteTimeout = 500,
                };
                sp.Open();
                sp.DiscardInBuffer();
                sp.WriteLine("$ID");

                var deadline = Environment.TickCount64 + IdentifyTimeoutMs;
                var buf = new System.Text.StringBuilder();
                bool matched = false;
                while (Environment.TickCount64 < deadline)
                {
                    try
                    {
                        var chunk = sp.ReadExisting();
                        if (chunk.Length > 0) buf.Append(chunk);
                    }
                    catch { /* timeout ok */ }

                    var text = buf.ToString();
                    if (text.Contains("$ID:" + DeviceName, StringComparison.Ordinal)
                        || text.Contains("$ID:" + LegacyDeviceName, StringComparison.Ordinal))
                    {
                        matched = true;
                        break;
                    }
                    Thread.Sleep(50);
                }

                if (matched)
                {
                    ClaimUsbPort(sp!, port);
                    return;   // one ncprobe is enough
                }
            }
            catch (Exception ex)
            {
                _logger.LogTrace(ex, "NcProbeRouter probe of {Port} failed", port);
            }
            finally
            {
                if (sp is not null && (sp != _usbPort))
                {
                    try { NcSender.Server.Usb.SerialPorts.Release(sp); } catch { }
                    sp.Dispose();
                }
            }
        }
    }

    private void ClaimUsbPort(SerialPort sp, string path)
    {
        lock (_usbLock)
        {
            _usbPort = sp;
            _usbPortPath = path;
            _usbRxBuf.Clear();
        }
        sp.DataReceived += OnUsbData;
        _logger.LogInformation("NCPROBE USB claimed on {Port} — wired priority active", path);
        FireConnectivity(true);
        // Immediately ask for state so translator can drive controller to reality.
        _ = SendAsync("status");
    }

    private void CheckUsbAlive()
    {
        var sp = _usbPort;
        var path = _usbPortPath;
        if (sp is null || !sp.IsOpen)
        {
            CloseUsb("port closed");
            return;
        }

        // .NET's SerialPort.IsOpen stays true after the underlying tty is
        // yanked (unplug, brownout, USB re-enumeration to a different port
        // number) — the FD only faults on the next read/write. Meanwhile
        // OnUsbData never fires for a dead device, so the router happily
        // holds a phantom port and blocks fresh scans forever. Check the
        // system-level port list, which DOES reflect physical presence.
        try
        {
            var live = SerialPort.GetPortNames();
            bool present = false;
            foreach (var p in live)
            {
                if (string.Equals(p, path, StringComparison.Ordinal)) { present = true; break; }
            }
            if (!present) CloseUsb("device removed");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "NcProbeRouter GetPortNames failed during liveness check");
        }
    }

    // Held while a firmware update is in flight. The router owns the NcProbe's
    // USB port, which blocked the updater from claiming it ("Access denied")
    // AND kept the device busy on two transports at once — a wireless flash
    // then died mid-stream and took the dongle's watchdog with it. A flash must
    // own the device exclusively, whichever transport it picks.
    private int _flashHold;

    public IDisposable SuspendForFlash()
    {
        Interlocked.Increment(ref _flashHold);
        CloseUsb("firmware update in progress");
        return new FlashHold(this);
    }

    private sealed class FlashHold : IDisposable
    {
        private NcProbeRouter? _r;
        public FlashHold(NcProbeRouter r) => _r = r;
        public void Dispose()
        {
            var r = _r; _r = null;
            if (r is null) return;
            // The next scan tick re-probes and re-claims on its own.
            Interlocked.Decrement(ref r._flashHold);
        }
    }

    private void CloseUsb(string reason)
    {
        SerialPort? old;
        string? oldPath;
        lock (_usbLock)
        {
            old = _usbPort;
            oldPath = _usbPortPath;
            _usbPort = null;
            _usbPortPath = null;
        }
        if (old is null) return;
        lock (_waiters)
        {
            foreach (var waiter in _waiters) waiter.Reply.TrySetResult(null);
        }
        try { old.DataReceived -= OnUsbData; } catch { }
        try { NcSender.Server.Usb.SerialPorts.Release(old); } catch { }
        try { old.Dispose(); } catch { }
        _logger.LogInformation("NCPROBE USB released ({Port}, reason: {Reason}) — falling back to wireless", oldPath, reason);
        FireConnectivity(false);
    }

    private void OnUsbData(object sender, SerialDataReceivedEventArgs e)
    {
        var sp = _usbPort;
        if (sp is null || !sp.IsOpen) return;
        try
        {
            var available = sp.BytesToRead;
            if (available <= 0) return;
            var chunk = new byte[available];
            int read = sp.Read(chunk, 0, available);
            for (int i = 0; i < read; i++)
            {
                byte c = chunk[i];
                if (c == (byte)'\n')
                {
                    var line = System.Text.Encoding.ASCII.GetString(_usbRxBuf.ToArray()).TrimEnd('\r');
                    _usbRxBuf.Clear();
                    HandleUsbLine(line);
                }
                else
                {
                    _usbRxBuf.Add(c);
                    if (_usbRxBuf.Count > 4096) _usbRxBuf.Clear();  // overflow safety
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "NcProbeRouter USB read failed");
            CloseUsb("read exception");
        }
    }

    /// <summary>
    /// Sends one line down the probe's cable and waits for the first line that
    /// matches: version, licence, battery. This router holds the probe's port,
    /// so the Accessories page reaches a cabled probe through here. Null when
    /// the probe is not on a cable, or nothing matched in time.
    /// </summary>
    public async Task<string?> QueryUsbAsync(string payload, Func<string, bool> match, int timeoutMs)
    {
        var sp = _usbPort;
        if (sp is not { IsOpen: true }) return null;

        var waiter = new Waiter(match, new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_waiters) _waiters.Add(waiter);
        try
        {
            try { sp.WriteLine(payload); }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "NcProbeRouter USB write failed for '{Cmd}'", payload);
                CloseUsb("write failed");
                return null;
            }
            var finished = await Task.WhenAny(waiter.Reply.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            return finished == waiter.Reply.Task ? await waiter.Reply.Task.ConfigureAwait(false) : null;
        }
        finally
        {
            lock (_waiters) _waiters.Remove(waiter);
        }
    }

    /// <summary>Sends one line down the probe's cable. False when it is not on one.</summary>
    public bool SendUsb(string command)
    {
        var sp = _usbPort;
        if (sp is not { IsOpen: true }) return false;
        try { sp.WriteLine(command); return true; }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "NcProbeRouter USB write failed for '{Cmd}'", command);
            CloseUsb("write failed");
            return false;
        }
    }

    internal void HandleUsbLine(string line)
    {
        if (line.Length == 0) return;
        lock (_waiters)
        {
            foreach (var waiter in _waiters)
            {
                bool matched;
                try { matched = waiter.Match(line); } catch { matched = false; }
                if (matched) waiter.Reply.TrySetResult(line);
            }
        }

        // Only protocol frames — the XIAO shares this serial with LOGF debug
        // lines, so we filter to the "@nc3dair " (or older "@ncprobe ") prefix
        // that sendState() emits.
        const string tag = "@" + DeviceName + " ";
        const string legacyTag = "@" + LegacyDeviceName + " ";
        string payload;
        if (line.StartsWith(tag, StringComparison.Ordinal)) payload = line.Substring(tag.Length);
        else if (line.StartsWith(legacyTag, StringComparison.Ordinal)) payload = line.Substring(legacyTag.Length);
        else return;
        if (payload.Length == 0) return;
        Fire(payload);
    }

    // ---- shared plumbing ----

    private void Fire(string payload)
    {
        try { MessageReceived?.Invoke(payload); }
        catch (Exception ex) { _logger.LogWarning(ex, "NcProbeRouter MessageReceived handler threw"); }
    }

    private void FireConnectivity(bool connected)
    {
        try { ConnectivityChanged?.Invoke(connected); }
        catch (Exception ex) { _logger.LogWarning(ex, "NcProbeRouter ConnectivityChanged handler threw"); }
    }

    public Task SendAsync(string command)
    {
        var sp = _usbPort;
        if (sp is { IsOpen: true })
        {
            try
            {
                sp.WriteLine(command);
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "NcProbeRouter USB write failed for '{Cmd}' — releasing port and falling through to wireless", command);
                // Write faults are how a physically-gone-but-still-open port
                // announces itself. Release now so the scan loop can pick up
                // whatever the device re-enumerated as, and don't spend the
                // next N ticks pretending the port is fine.
                CloseUsb("write failed");
            }
        }
        return _devices.SendAsync(_wirelessName, command);
    }

    private IEnumerable<string> EnumerateCandidatePorts()
    {
        // Only devices whose USB descriptors match the NcProbe VID/PID are
        // candidates. No probing arbitrary serial devices, no reset kicks,
        // no port lock-ups. The catalog reads sysfs / ioreg / SetupAPI and
        // never opens the port itself.
        var currentUsb = _usbPortPath;
        var kept = new List<string>();
        foreach (var dev in _usbCatalog.GetDevices())
        {
            if (dev.Kind != NcSenderUsbKind.NcProbe) continue;
            if (string.Equals(dev.PortName, currentUsb, StringComparison.Ordinal)) continue;
            kept.Add(dev.PortName);
        }
        // Drop /dev/tty.* twins when the /dev/cu.* twin is also visible
        // (macOS surfaces both call-in and dial-out nodes for the same
        // physical port).
        var cuNames = new HashSet<string>(
            kept.Where(p => p.StartsWith("/dev/cu.", StringComparison.Ordinal))
                .Select(p => "/dev/tty." + p["/dev/cu.".Length..]));
        return kept.Where(p => !cuNames.Contains(p));
    }
}
