using System.Collections.Concurrent;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Dongle;

/// <summary>
/// Generic tracker for "@name"-addressed ESP-NOW devices relayed by the dongle. It owns no
/// device-specific logic: for each device it records presence (a line seen within
/// <see cref="ConnectedWindowMs"/> = connected) and the raw last payload, and rebroadcasts
/// raw messages to WS clients. Accessory plugins interpret the payloads.
///
/// Traffic arrives on the pendant/dongle serial connection; <see cref="PendantManager"/>
/// forwards "@…" lines to <see cref="OnDongleLine"/>. A watchdog broadcasts the disconnect
/// transition when a device's traffic stops.
/// </summary>
public sealed class DongleDeviceService : IDongleDeviceService, IDisposable
{
    // A linked device heartbeats a few times/sec, so tolerate several lost lines (the ESP-NOW
    // dongle link is lossy and can occasionally drop a newline) before declaring it gone.
    private const long ConnectedWindowMs = 6000;

    private sealed class DeviceState
    {
        public long LastSeenTicks;      // Environment.TickCount64 of last line, 0 = never
        public string? LastMessage;
        public bool WasConnected;
        public long LastBroadcastTicks;
        public string? LastState;       // the payload's state=<…> token, if it has one
        public long LastFrameSeq;       // order stamp of the last state frame ("0:S:12:R"), 0 = never
        public long WakeSentSeq;        // order stamp of the last "wake" sent to it, 0 = never
        public readonly BatteryReading Battery = new();
    }

    private readonly ILogger<DongleDeviceService> _logger;
    private readonly IBroadcaster _broadcaster;
    private readonly Timer _watchdog;
    private readonly ConcurrentDictionary<string, DeviceState> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Func<string, Task>> _wiredSenders = new(StringComparer.OrdinalIgnoreCase);
    // Devices the radio itself has paired: it named them in $DEVICES or relayed
    // a line from them. A device on a cable is in _devices without being here.
    private readonly ConcurrentDictionary<string, byte> _paired = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mirrors <see cref="DongleOtaService.SelfDeviceName"/>.</summary>
    private const string SelfDeviceName = "wireless-usb";

    private Func<string, Task>? _sender;
    // Orders a "wake" against the frames around it (clock ticks can tie).
    private long _orderSeq;
    private bool _enumerated;

    // Names reported by the enumeration currently in flight. Reconciling against
    // this at "$DEVICES:END" is what lets a swap drop the old dongle's devices
    // without a reattach of the SAME dongle emptying the list on the way past.
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private bool _enumerating;

    /// <summary>
    /// Inputs to invert for a device, one bit per input (see <see cref="InputInvertStore"/>).
    /// Applied to what the device reports before anything reads it.
    /// </summary>
    public Func<string, int>? InputInvertMask { get; set; }

    public event Action<string, string>? DeviceMessageReceived;
    public event Action<string, bool>? DeviceConnectivityChanged;

    public DongleDeviceService(ILogger<DongleDeviceService> logger, IBroadcaster broadcaster)
    {
        _logger = logger;
        _broadcaster = broadcaster;
        _watchdog = new Timer(_ => CheckDisconnects(), null, 1000, 1000);
    }

    public void SetSender(Func<string, Task>? sender) => _sender = sender;

    public bool RadioAttached => _sender is not null;

    public IReadOnlyList<DongleDeviceInfo> GetDevices()
    {
        var now = Environment.TickCount64;
        var list = new List<DongleDeviceInfo>(_devices.Count);
        foreach (var kv in _devices)
            list.Add(Snapshot(kv.Key, kv.Value, now));
        return list;
    }

    public DongleDeviceInfo? GetDevice(string name)
        => _devices.TryGetValue(name, out var st) ? Snapshot(name, st, Environment.TickCount64) : null;

    private DongleDeviceInfo Snapshot(string name, DeviceState st, long now)
    {
        var last = st.LastSeenTicks;
        var sinceMs = last == 0 ? -1 : now - last;
        int? batteryMv;
        string? batteryState;
        lock (st)
        {
            batteryMv = st.Battery.Millivolts;
            batteryState = st.Battery.OnUsb ? "usb"
                : batteryMv is null ? null
                : st.Battery.Charging ? "charging" : "battery";
        }
        return new DongleDeviceInfo
        {
            Name = name,
            Connected = last != 0 && sinceMs >= 0 && sinceMs < ConnectedWindowMs,
            LastSeenMs = sinceMs,
            LastMessage = st.LastMessage,
            BatteryMv = batteryMv,
            BatteryState = batteryState,
            Paired = _paired.ContainsKey(name),
            Transport = _wiredSenders.ContainsKey(name) ? "usb" : (last != 0 ? "wireless" : null)
        };
    }

    // Line looks like: "@autodustboot status pos=123 …" — everything after "@name " is the raw payload.
    // Also accepts "$DEVICES:<name>" replies (seed the paired list on dongle attach), which
    // populate a "known but never seen" entry so the plugin can distinguish a paired-but-
    // offline device from an unpaired one after a server restart.
    public void OnDongleLine(string line) => OnLine(line, overRadio: true);

    private void OnLine(string line, bool overRadio)
    {
        if (string.IsNullOrEmpty(line)) return;

        // "$DEVICES:<name>" — dongle reply enumerating currently-paired devices.
        // Bare "$DEVICES:" (or "$DEVICES:END") is a terminator, no seeding needed.
        // The multi-device dongle firmware sends one line per active peer.
        const string devicesPrefix = "$DEVICES:";
        if (line.StartsWith(devicesPrefix, StringComparison.Ordinal))
        {
            var seedName = line.Substring(devicesPrefix.Length).Trim();
            // The dongle always sends the terminator, even with zero peers, so
            // this - not a non-empty list - is what proves it answered us.
            if (seedName.Equals("END", StringComparison.Ordinal))
            {
                FinishEnumeration();
                Volatile.Write(ref _enumerated, true);
                return;
            }
            if (seedName.Length > 0 && IsValidDeviceName(seedName))
            {
                // Seed with LastSeenTicks = 0 so Snapshot() reports Connected=false /
                // LastSeenMs=-1 — the plugin sees "paired but offline" until the device
                // actually sends a message.
                lock (_seen) { if (_enumerating) _seen.Add(seedName); }
                _devices.GetOrAdd(seedName, _ => new DeviceState());
                _paired[seedName] = 0;
                _logger.LogInformation("Seeded paired device '{Name}' from dongle $DEVICES reply", seedName);
                _ = _broadcaster.Broadcast("dongle:device-changed",
                    new DongleDeviceChanged { Name = seedName, Connected = false },
                    NcSenderJsonContext.Default.DongleDeviceChanged);
            }
            return;
        }

        // "$PAIR:DONE" — a device just paired, and the radio closed its pairing
        // window by itself. Screens stop their countdown and the list is read again.
        if (line.StartsWith("$PAIR:DONE", StringComparison.Ordinal))
        {
            _logger.LogInformation("A device paired; the pairing window is closed");
            _ = RequestDevicesAsync();
            _ = _broadcaster.Broadcast("dongle:pair-done",
                new DongleDeviceChanged { Name = "", Connected = false },
                NcSenderJsonContext.Default.DongleDeviceChanged);
            return;
        }

        // An untagged "$OTA:ACK" is the dongle answering about its OWN update.
        // Everything else it says untagged is either a command reply (handled by
        // whoever asked) or pendant traffic, so only the ack is claimed here.
        if (line.StartsWith("$OTA:ACK ", StringComparison.Ordinal))
        {
            DeviceMessageReceived?.Invoke(SelfDeviceName, line);
            return;
        }

        if (line[0] != '@') return;
        var sp = line.IndexOf(' ');
        if (sp < 2) return;                          // need at least "@x "
        var name = line.Substring(1, sp - 1);
        var payload = line.Substring(sp + 1);

        // Guard against corrupted framing on the lossy serial link (e.g. a dropped newline
        // merging a fragment into the next line -> "@auto@autodustboot …"). Only accept sane
        // device names; drop the garbled line and wait for the next clean heartbeat.
        if (!IsValidDeviceName(name)) return;

        if (InputInvertMask?.Invoke(name) is int invert and not 0)
            payload = InputInvert.Apply(payload, invert);

        var st = _devices.GetOrAdd(name, _ => new DeviceState());
        // The radio only relays devices in its paired table.
        if (overRadio && _paired.TryAdd(name, 0))
            _ = _broadcaster.Broadcast("dongle:device-changed",
                new DongleDeviceChanged { Name = name, Connected = true },
                NcSenderJsonContext.Default.DongleDeviceChanged);
        bool justConnected;
        long now = Environment.TickCount64;
        lock (st)
        {
            justConnected = !st.WasConnected || st.LastSeenTicks == 0 || (now - st.LastSeenTicks) >= ConnectedWindowMs;
            st.LastSeenTicks = now;
            // Command replies ("$OK role 0 drawbar", "$ERR:…") carry no state.
            // Letting one replace the status line hid the device's fields from
            // DONGLE_WAIT (a sensor check) until the next status, up to 2 s.
            // "$SLEEP" is state too: the device is resting and its last frame no longer holds.
            if (!payload.StartsWith('$') || payload == SleepLine) st.LastMessage = payload;
            // A rest poll, or "$WAKE:<word>" (said once after every boot), is the
            // device at rest just as "$SLEEP" is. Without this a lost "$SLEEP",
            // or a reboot (a firmware update), left the last awake frame standing
            // and a wait for awake=1 passed at once with the board asleep.
            else if (payload.StartsWith("$POLL", StringComparison.Ordinal) || payload.StartsWith("$WAKE:", StringComparison.Ordinal))
                st.LastMessage = SleepLine;
            // A heartbeat does not answer a "wake": one already on its way when
            // the wake is sent lands just after it, see AwaitingWake.
            if (FrameBits(payload) is not null && !IsHeartbeat(payload)) st.LastFrameSeq = Interlocked.Increment(ref _orderSeq);
            if (justConnected) st.Battery.Clear();
            st.Battery.Observe(payload, now);
            st.WasConnected = true;
        }

        ResolvePendingOutputs(name, payload);

        // The device's own interlock refused a drawbar release (something got
        // past the host's check, e.g. the spindle started a moment earlier).
        if (payload.StartsWith("$ERR:SPINDLE", StringComparison.OrdinalIgnoreCase))
            _ = NcSender.Server.Infrastructure.BlockedNotice.ShowDrawbarBlockedAsync(_broadcaster, "drawbar release", $"{name} (refused by the device)");

        // Per-message hook for latency-sensitive consumers (e.g. probe status)
        // that need every payload immediately — the WS relay below is throttled.
        try { DeviceMessageReceived?.Invoke(name, payload); }
        catch (Exception ex) { _logger.LogWarning(ex, "DeviceMessageReceived handler threw for '{Name}'", name); }

        // Relay every raw message (throttled ~1/sec) so plugins can react; always emit the
        // connect edge immediately, and emit a device-changed edge on (re)connect.
        if (justConnected)
        {
            _ = _broadcaster.Broadcast("dongle:device-changed",
                new DongleDeviceChanged { Name = name, Connected = true },
                NcSenderJsonContext.Default.DongleDeviceChanged);
            try { DeviceConnectivityChanged?.Invoke(name, true); }
            catch (Exception ex) { _logger.LogWarning(ex, "DeviceConnectivityChanged handler threw for '{Name}'", name); }
        }
        // A change of the device's own state= token (e.g. the dust boot's
        // moving -> expanded) is relayed straight away, past the throttle, so
        // a UI following it never misses where a move ended.
        // The same goes for any sensor: an input edge or a changed state frame
        // goes out at once, so a screen showing it never lags or misses a tap.
        var state = ChangeKey(payload);
        long lastBc;
        bool stateChanged;
        lock (st)
        {
            lastBc = st.LastBroadcastTicks;
            stateChanged = state is not null && state != st.LastState;
            if (state is not null) st.LastState = state;
        }
        if (justConnected || stateChanged || now - lastBc >= 1000)
        {
            lock (st) st.LastBroadcastTicks = now;
            _ = _broadcaster.Broadcast("dongle:device-message",
                new DongleDeviceMessage { Name = name, Payload = payload },
                NcSenderJsonContext.Default.DongleDeviceMessage);
        }
    }

    /// <summary>
    /// What a payload says about the device's sensors and state, so a change
    /// can be told from a repeat. Null when it says nothing about them.
    ///   "in 2 1 in0=0 … seq=8"      an input edge: always new
    ///   "1:E:41:R"                  a state frame: its leading digits
    ///   "status in=00 out=2 state=home …"   its state=, in= and out= values
    /// </summary>
    /// <summary>What a battery device says as it goes to low power.</summary>
    public const string SleepLine = "$SLEEP";

    public static string? ChangeKey(string payload)
    {
        if (payload.StartsWith("in ", StringComparison.Ordinal)) return payload;
        if (FrameBits(payload) is { } bits) return bits;
        if (payload == SleepLine) return payload;
        string? key = null;
        foreach (var tok in payload.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (tok.StartsWith("state=", StringComparison.Ordinal)
                || tok.StartsWith("in=", StringComparison.Ordinal)
                || tok.StartsWith("out=", StringComparison.Ordinal))
                key = key is null ? tok : key + " " + tok;
        return key;
    }

    /// <summary>The leading digits of a state frame ("2:E:41:R" -> "2"), or null for any other line.</summary>
    public static string? FrameBits(string payload)
    {
        var colon = payload.IndexOf(':');
        if (colon is < 1 or > 3 || payload.Length < colon + 3) return null;
        for (var i = 0; i < colon; i++)
            if (!char.IsAsciiDigit(payload[i])) return null;
        return char.IsAsciiLetterUpper(payload[colon + 1]) && payload[colon + 2] == ':' ? payload[..colon] : null;
    }

    /// <summary>
    /// A heartbeat frame ("0:H:277:BC3966:R"): what an awake device sends by
    /// itself every few seconds. It shows the device is awake, but not that it
    /// has acted on a "wake" just sent: that one is answered with a state frame
    /// ("0:S:12:R"), which a RapidChangeATC Air sends once its cover is open.
    /// </summary>
    public static bool IsHeartbeat(string payload) =>
        FrameBits(payload) is { } bits && payload[bits.Length + 1] == 'H';

    // The value of a "state=<…>" token in a status payload, or null.
    public static string? StateToken(string payload)
    {
        foreach (var tok in payload.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (tok.StartsWith("state=", StringComparison.Ordinal)) return tok.Substring(6);
        return null;
    }

    // Accept only [A-Za-z0-9_-], 1-32 chars — enough for real device names, rejects garbled framing.
    private static bool IsValidDeviceName(string name)
    {
        if (name.Length is 0 or > 32) return false;
        foreach (var c in name)
        {
            var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    private void CheckDisconnects()
    {
        long now = Environment.TickCount64;
        foreach (var kv in _devices)
        {
            var st = kv.Value;
            bool transitioned;
            lock (st)
            {
                var last = st.LastSeenTicks;
                var sinceMs = last == 0 ? -1 : now - last;
                var connected = last != 0 && sinceMs >= 0 && sinceMs < ConnectedWindowMs;
                transitioned = st.WasConnected && !connected;
                if (transitioned) st.WasConnected = false;
            }
            if (transitioned)
            {
                _logger.LogDebug("Dongle device '{Name}' disconnected (no traffic > {Ms}ms)", kv.Key, ConnectedWindowMs);
                _ = _broadcaster.Broadcast("dongle:device-changed",
                    new DongleDeviceChanged { Name = kv.Key, Connected = false },
                    NcSenderJsonContext.Default.DongleDeviceChanged);
                try { DeviceConnectivityChanged?.Invoke(kv.Key, false); }
                catch (Exception ex) { _logger.LogWarning(ex, "DeviceConnectivityChanged handler threw for '{Name}'", kv.Key); }
            }
        }
    }

    public Func<bool>? SpindleActive { get; set; }

    // Output commands ("out <n> <0|1>", "lo <n> <0|1>") over the radio are
    // confirmed: the device answers "$OK out <n> <v>", and a command it never
    // answered is sent again. One lost ESP-NOW packet otherwise left a drawbar
    // shut (a manual swap's Release that did nothing). Sending again is safe:
    // the command sets a level, it doesn't toggle.
    private static readonly System.Text.RegularExpressions.Regex OutputCommand =
        new(@"^(out|lo)\s+(\d+)\s+([01])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex OutputReply =
        new(@"^\$OK\s+(out|lo)\s+(\d+)\s+([01])\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private sealed class PendingOutput
    {
        public required string Value;
        public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    // Keyed "<device>:<out|lo>:<n>": the last command per output, so a retry
    // never overrides a newer command for the same output.
    private readonly ConcurrentDictionary<string, PendingOutput> _pendingOutputs = new(StringComparer.OrdinalIgnoreCase);

    internal int OutputAckTimeoutMs { get; set; } = 300;
    internal int OutputAttempts { get; set; } = 3;
    // A sensor wait that times out asks the device for its status this many times.
    internal int StatusQueryAttempts { get; set; } = 2;
    internal int StatusQueryTimeoutMs { get; set; } = 300;

    private static string OutputKey(string name, string kind, string index) => $"{name}:{kind.ToLowerInvariant()}:{index}";

    private async Task SendConfirmedAsync(Func<string, Task> sender, string name, string payload, string key, string value)
    {
        var pending = new PendingOutput { Value = value };
        _pendingOutputs[key] = pending;
        try
        {
            for (var attempt = 1; attempt <= OutputAttempts; attempt++)
            {
                await sender($"@{name} {payload}").ConfigureAwait(false);
                var done = await Task.WhenAny(pending.Done.Task, Task.Delay(OutputAckTimeoutMs)).ConfigureAwait(false);
                if (done == pending.Done.Task) return;              // confirmed, or refused by the device
                if (!_pendingOutputs.TryGetValue(key, out var now) || now != pending) return;   // a newer command took over
                if (attempt < OutputAttempts)
                    _logger.LogWarning("No reply from {Name} to '{Payload}', sending again ({Attempt}/{Attempts})", name, payload, attempt + 1, OutputAttempts);
            }
            _logger.LogWarning("{Name} never confirmed '{Payload}' after {Attempts} sends", name, payload, OutputAttempts);
        }
        finally
        {
            _pendingOutputs.TryRemove(new KeyValuePair<string, PendingOutput>(key, pending));
        }
    }

    // A reply from the device ends the matching wait: "$OK out <n> <v>" with
    // the commanded level confirms it; an "$ERR:…" refuses every pending one.
    private void ResolvePendingOutputs(string name, string payload)
    {
        if (_pendingOutputs.IsEmpty || !payload.StartsWith('$')) return;
        var ok = OutputReply.Match(payload);
        if (ok.Success)
        {
            if (_pendingOutputs.TryGetValue(OutputKey(name, ok.Groups[1].Value, ok.Groups[2].Value), out var p) && p.Value == ok.Groups[3].Value)
                p.Done.TrySetResult(true);
            return;
        }
        if (payload.StartsWith("$ERR", StringComparison.OrdinalIgnoreCase))
            foreach (var kv in _pendingOutputs)
                if (kv.Key.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) kv.Value.Done.TrySetResult(false);
    }

    public Task SendAsync(string name, string payload)
    {
        // An output the device reports as a drawbar ("dr=" mask) never switches
        // on while the spindle turns, whoever asks: a released collet at speed
        // throws the tool. The device enforces the same rule itself.
        if (IsRefusedDrawbarRelease(name, payload))
        {
            _logger.LogWarning("Refused '{Payload}' to {Name}: that output is a drawbar and the spindle is turning", payload, name);
            _ = NcSender.Server.Infrastructure.BlockedNotice.ShowDrawbarBlockedAsync(_broadcaster, payload, $"{name} output {DrawbarIndex(payload) + 1}");
            return Task.CompletedTask;
        }
        if (IsWake(payload) && _devices.TryGetValue(name, out var woken))
            lock (woken) woken.WakeSentSeq = Interlocked.Increment(ref _orderSeq);
        if (_wiredSenders.TryGetValue(name, out var wired)) return wired(payload);
        var sender = _sender;
        if (sender is null) return Task.CompletedTask;
        var output = OutputCommand.Match(payload.Trim());
        if (output.Success)
            return SendConfirmedAsync(sender, name, payload, OutputKey(name, output.Groups[1].Value, output.Groups[2].Value), output.Groups[3].Value);
        return sender($"@{name} {payload}");
    }

    private static bool IsWake(string payload)
    {
        var p = payload.Trim();
        return p.Equals("wake", StringComparison.OrdinalIgnoreCase) || p.StartsWith("wake:", StringComparison.OrdinalIgnoreCase);
    }

    // A "wake" was sent and no state frame has come back since: what the
    // device said before the wake does not count as awake, and neither does a
    // heartbeat after it (sent before the wake arrived, or while the cover is
    // still opening).
    private bool AwaitingWake(string name)
    {
        if (!_devices.TryGetValue(name, out var st)) return false;
        lock (st) return st.WakeSentSeq > st.LastFrameSeq;
    }

    internal bool IsRefusedDrawbarRelease(string name, string payload)
    {
        if (SpindleActive?.Invoke() != true) return false;
        var m = System.Text.RegularExpressions.Regex.Match(payload.Trim(), @"^(?:out\s+(\d+)\s+1|pulse\s+(\d+)\s+\d+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        var index = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        return (DrawbarMask(name) & (1 << index)) != 0;
    }

    private static int DrawbarIndex(string payload)
    {
        var m = System.Text.RegularExpressions.Regex.Match(payload.Trim(), @"^(?:out|pulse)\s+(\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    // Outputs the device itself reports as drawbars: "dr=<hex>" in its status.
    private int DrawbarMask(string name)
    {
        if (!_devices.TryGetValue(name, out var st)) return 0;
        string? last;
        lock (st) last = st.LastMessage;
        var m = last is null ? null : System.Text.RegularExpressions.Regex.Match(last, @"(?:^|\s)dr=([0-9a-fA-F]+)(?:\s|$)");
        return m is { Success: true } ? Convert.ToInt32(m.Groups[1].Value, 16) : 0;
    }

    private IEnumerable<KeyValuePair<string, Func<string, Task>>> WiredDroSubscribers() =>
        _wiredSenders.Where(kv => _devices.TryGetValue(kv.Key, out var st) && HasDrawbarField(st));

    private static bool HasDrawbarField(DeviceState st)
    {
        lock (st) return st.LastMessage is { } m && System.Text.RegularExpressions.Regex.IsMatch(m, @"(?:^|\s)dr=");
    }

    public bool HasWiredDroSubscribers => WiredDroSubscribers().Any();

    public async Task SendDroToWiredAsync(string line)
    {
        foreach (var (name, send) in WiredDroSubscribers().ToList())
        {
            try { await send(line); }
            catch (Exception ex) { _logger.LogDebug(ex, "DRO to wired {Name} failed", name); }
        }
    }

    public void SetWiredSender(string name, Func<string, Task>? send)
    {
        if (send is null) { _wiredSenders.TryRemove(name, out _); return; }
        _wiredSenders[name] = send;

        // A cabled device is a known device from the moment its link opens,
        // paired to a Wireless USB or not. The lists that offer its outputs
        // (Edit Output, a tool changer's drawbar output) ask only whether it
        // is known, and a board that was never paired was never listed.
        var added = false;
        _devices.GetOrAdd(name, _ => { added = true; return new DeviceState(); });
        if (added)
            _ = _broadcaster.Broadcast("dongle:device-changed",
                new DongleDeviceChanged { Name = name, Connected = false },
                NcSenderJsonContext.Default.DongleDeviceChanged);
    }

    public void OnWiredLine(string name, string payload) => OnLine($"@{name} {payload}", overRadio: false);

    public Task SendRawLineAsync(string line)
    {
        var sender = _sender;
        return sender is null ? Task.CompletedTask : sender(line);
    }

    public Task OpenPairingAsync()
    {
        var sender = _sender;
        return sender is null ? Task.CompletedTask : sender("$PAIR");
    }

    // Close an open pairing window early. Ignored by older firmware that predates
    // the $PAIR:STOP command (the window then just expires on its own).
    public Task CancelPairingAsync()
    {
        var sender = _sender;
        return sender is null ? Task.CompletedTask : sender("$PAIR:STOP");
    }

    // Ask the dongle for its current paired-devices list. Reply arrives async
    // as "$DEVICES:<name>" and is handled by OnDongleLine (which seeds _devices).
    // Called on dongle attach so we know about paired-but-offline devices without
    // relying on the host's in-memory state.
    public async Task<string?> QueryAsync(string name, string payload,
                                         Func<string, bool> match, int timeoutMs)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnMessage(string from, string line)
        {
            if (!string.Equals(from, name, StringComparison.OrdinalIgnoreCase)) return;
            if (match(line)) tcs.TrySetResult(line);
        }

        // Subscribe BEFORE sending: a device can answer faster than the await
        // that follows, and a reply that lands first would otherwise be missed.
        DeviceMessageReceived += OnMessage;
        try
        {
            await SendAsync(name, payload).ConfigureAwait(false);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            return done == tcs.Task ? await tcs.Task.ConfigureAwait(false) : null;
        }
        finally
        {
            DeviceMessageReceived -= OnMessage;
        }
    }

    public async Task<DongleWaitResult> WaitForValueAsync(string name, string field, long target,
        long tolerance, int timeoutMs, CancellationToken ct = default)
    {
        bool AtTarget(string? line) =>
            TryReadField(line, field, out var v) && Math.Abs(v - target) <= tolerance;

        var wakeWait = field == "awake" && target == 1;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnMessage(string from, string line)
        {
            if (string.Equals(from, name, StringComparison.OrdinalIgnoreCase) && AtTarget(line)
                && !(wakeWait && IsHeartbeat(line) && AwaitingWake(name)))
                tcs.TrySetResult(true);
        }

        // Subscribe before reading the snapshot so a status landing in between
        // is not missed.
        DeviceMessageReceived += OnMessage;
        try
        {
            var device = GetDevice(name);
            if (device is null || !device.Connected) return DongleWaitResult.Offline;
            // Devices only report between moves (the move itself blocks their
            // loop), so the latest position is where they are or were told to
            // stop — never a mid-move reading that would end the wait early.
            if (AtTarget(device.LastMessage) && !(wakeWait && AwaitingWake(name)))
                return DongleWaitResult.AlreadyThere;

            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs, CancellationToken.None)).ConfigureAwait(false);
            // A lost report (the edge didn't make it over the radio, the next
            // periodic status is up to 2 s off) would fail a sensor that did
            // change: ask the device for its state before giving up.
            for (var ask = 0; done != tcs.Task && ask < StatusQueryAttempts; ask++)
            {
                _logger.LogWarning("No {Field}={Target} from {Name} in {Ms} ms, asking for its status", field, target, name, timeoutMs);
                await SendAsync(name, "status").ConfigureAwait(false);
                done = await Task.WhenAny(tcs.Task, Task.Delay(StatusQueryTimeoutMs, CancellationToken.None)).ConfigureAwait(false);
            }
            if (done != tcs.Task) return DongleWaitResult.TimedOut;
            await tcs.Task.ConfigureAwait(false);   // rethrows cancellation
            return DongleWaitResult.Arrived;
        }
        finally
        {
            DeviceMessageReceived -= OnMessage;
        }
    }

    // "status pos=-3 expand=46524 …" -> pos = -3.
    internal static bool TryReadField(string? line, string field, out long value)
    {
        value = 0;
        if (string.IsNullOrEmpty(line)) return false;
        // "awake" is not a token: a state frame ("0:S:12:R") means the device
        // is awake, "$SLEEP" or a rest poll ("$POLL:B3820") that it is not.
        if (field == "awake")
        {
            if (FrameBits(line) is not null) { value = 1; return true; }
            return line == SleepLine || line.StartsWith("$POLL", StringComparison.Ordinal);
        }
        // A state frame carries its inputs as bits in the leading digits
        // ("2:E:41:R"): bit 0 is the tool setter, bit 1 the tool sensor (IR
        // beam). A sleeping board sends no frame, so its inputs are unknown.
        if (field is "tls" or "ir" && FrameBits(line) is { } bits)
        {
            value = (long.Parse(bits, System.Globalization.CultureInfo.InvariantCulture) >> (field == "ir" ? 1 : 0)) & 1;
            return true;
        }
        var key = field + "=";
        var i = 0;
        while ((i = line.IndexOf(key, i, StringComparison.Ordinal)) >= 0)
        {
            if (i == 0 || char.IsWhiteSpace(line[i - 1]))
            {
                var start = i + key.Length;
                var end = start;
                while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
                return long.TryParse(line.AsSpan(start, end - start), System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out value);
            }
            i += key.Length;
        }
        return false;
    }

    public Task RequestDevicesAsync()
    {
        var sender = _sender;
        return sender is null ? Task.CompletedTask : sender("$DEVICES");
    }

    public bool DevicesEnumerated => Volatile.Read(ref _enumerated);

    public void BeginEnumeration()
    {
        Volatile.Write(ref _enumerated, false);
        lock (_seen)
        {
            _seen.Clear();
            _enumerating = true;
        }
        // Deliberately does NOT clear here. Clearing on attach emptied the list
        // every time the dongle handler flapped — and on Windows it flaps: the
        // port drops and is reopened within milliseconds, several times a
        // session, with the same dongle on the same COM port. Each flap wiped
        // four devices out of the UI and put them back a second later. The list
        // is instead reconciled when the reply lands, so a re-attach of the same
        // dongle is invisible and only a genuine swap removes anything.
    }

    /// <summary>
    /// Drop devices the just-completed enumeration did not mention. They belong
    /// to a dongle that is no longer the one plugged in.
    /// </summary>
    private void FinishEnumeration()
    {
        string[] stale;
        lock (_seen)
        {
            if (!_enumerating) return;
            _enumerating = false;
            // A cabled device stays: it is here whatever this dongle has paired.
            // ...but it is no longer paired if this radio did not list it.
            foreach (var k in _paired.Keys.Where(k => !_seen.Contains(k)).ToArray()) _paired.TryRemove(k, out _);
            stale = _devices.Keys.Where(k => !_seen.Contains(k) && !_wiredSenders.ContainsKey(k)).ToArray();
        }

        foreach (var name in stale)
        {
            if (!_devices.TryRemove(name, out _)) continue;
            _ = _broadcaster.Broadcast("dongle:device-changed",
                new DongleDeviceChanged { Name = name, Connected = false },
                NcSenderJsonContext.Default.DongleDeviceChanged);
        }
        if (stale.Length > 0)
            _logger.LogInformation("Dropped {Count} device(s) not paired to this dongle: {Names}",
                stale.Length, string.Join(", ", stale));
    }

    public Task UnpairAsync(string name)
    {
        // Drop it locally so the device list updates immediately; the dongle stops relaying it.
        // A device on a cable stays known (its outputs are still usable), just not paired.
        var wasPaired = _paired.TryRemove(name, out _);
        if (_wiredSenders.ContainsKey(name) ? wasPaired : _devices.TryRemove(name, out _))
            _ = _broadcaster.Broadcast("dongle:device-changed",
                new DongleDeviceChanged { Name = name, Connected = false },
                NcSenderJsonContext.Default.DongleDeviceChanged);
        var sender = _sender;
        return sender is null ? Task.CompletedTask : sender($"$UNPAIR {name}");
    }

    public void Dispose() => _watchdog.Dispose();
}
