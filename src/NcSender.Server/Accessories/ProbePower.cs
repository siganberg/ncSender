using NcSender.Core.Interfaces;
using NcSender.Server.Dongle;

namespace NcSender.Server.Accessories;

/// <summary>What a probing routine asks of the wireless probe before it moves.</summary>
public interface IProbeWake
{
    /// <summary>
    /// Wake the probe the routine uses and hold it awake while probing runs.
    /// Null when it is awake (or there is no wireless probe to wake); otherwise
    /// the probe's name as the operator knows it.
    /// </summary>
    Task<string?> WakeForProbingAsync(string? probeType);
}

/// <summary>
/// The 3D Wireless Probe (nc3DAir) and the Wireless Probe (ncZeroAir) rest in
/// low power after a minute idle: LED, probe power and radio off, checking in
/// every 2 s ("$POLL"). A probe that is resting does not trigger.
///
///   a probing routine          woken and held ("wake:120", renewed) before the
///                              first move, which waits for "$AWAKE"; rested
///                              ("sleep") once probing ends
///   the probe tool loaded      woken ("wake", its own idle timer then applies);
///                              rested when a tool change puts it away
///
/// On a cable the probe is always powered: "wake" is answered at once and
/// "sleep" is ignored. Firmware older than the low-power one does not know
/// either: an awake one is recognised by its state frames.
/// </summary>
public sealed class ProbePower : BackgroundService, IProbeWake
{
    public const string ThreeD = "nc3dair";
    public const string Zero = "nczeroair";

    internal const int WakeTimeoutMs = 5000;    // one 2 s check-in, the probe power settling, and margin
    internal const int HoldSec = 120;           // held awake with nothing touching it, while probing
    internal const int RenewMs = 90_000;        // renewed well before the hold runs out
    internal const int RestGraceMs = 3000;      // back-to-back routines stay awake
    internal const int SleepAfterWakeMs = 3500; // the probe ignores "sleep" in the first 3 s after a wake

    private readonly IServiceProvider _services;
    private readonly ILogger<ProbePower> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _held;                      // the probe held awake for probing
    private long _lastWake;
    private long _idleSince;
    private bool? _wasLoaded;

    public ProbePower(IServiceProvider services, ILogger<ProbePower> logger)
    {
        _services = services;
        _logger = logger;
    }

    private AccessoryService Accessories => _services.GetRequiredService<AccessoryService>();
    private IDongleDeviceService Devices => _services.GetRequiredService<IDongleDeviceService>();
    private ISettingsManager Settings => _services.GetRequiredService<ISettingsManager>();

    public static string DisplayName(string name) => name == Zero ? "Wireless Probe" : "3D Wireless Probe";

    /// <summary>The wireless probe a probe type uses: the 3D probe for "3d-probe", the ncZeroAir for its own type.</summary>
    internal static string? ProbeFor(string? probeType) => probeType switch
    {
        "3d-probe" => ThreeD,
        "nczeroair" => Zero,
        _ => null,
    };

    /// <summary>
    /// The wireless probe the Probe dialog wakes while it is open, so the probe
    /// test works: the routine's own probe, and the ncZeroAir for AutoZero Touch too.
    /// </summary>
    internal static string? DialogProbeFor(string? probeType) =>
        probeType == "autozero-touch" ? Zero : ProbeFor(probeType);

    // ---- the Probe dialog: awake while it is open ----

    internal const int DialogLeaseMs = 150_000;  // the dialog renews every 60 s; a closed window lets it lapse
    private string? _dialogProbe;
    private long _dialogUntil;

    private bool DialogOpen => _dialogProbe is not null && Environment.TickCount64 < _dialogUntil;

    /// <summary>
    /// The Probe dialog is open on this probe type: wake its wireless probe and
    /// hold it awake. False when it did not answer (nothing is blocked by that).
    /// </summary>
    public async Task<bool> HoldForDialogAsync(string? probeType)
    {
        var type = DialogProbeFor(probeType);
        var name = type is not null && InUse(type) ? type : null;
        _dialogProbe = name;
        if (name is null) return true;
        _dialogUntil = Environment.TickCount64 + DialogLeaseMs;
        if (_held == name && Environment.TickCount64 - _lastWake < RenewMs) return true;
        return await WakeAsync(name, hold: true).ConfigureAwait(false);
    }

    /// <summary>The Probe dialog closed: the probe rests once nothing else needs it.</summary>
    public void ReleaseDialog()
    {
        _dialogProbe = null;
        _dialogUntil = 0;
    }

    private bool InUse(string name) => Accessories.IsCabled(name) || Devices.GetDevice(name)?.Paired == true;

    /// <summary>The probe to look after: the one the probe type uses, when it is paired or on a cable.</summary>
    private string? Active(string? probeType)
    {
        var name = ProbeFor(string.IsNullOrWhiteSpace(probeType) ? Settings.GetSetting<string>("probe.type", "") : probeType);
        return name is not null && InUse(name) ? name : null;
    }

    /// <summary>"$AWAKE", or a state frame from a probe that was already awake (older firmware never says "$AWAKE").</summary>
    internal static bool SaysAwake(string line)
    {
        var at = line.StartsWith('@') ? line.IndexOf(' ') : -1;
        var payload = at > 0 ? line[(at + 1)..] : line;
        return payload.StartsWith("$AWAKE", StringComparison.Ordinal) || DongleDeviceService.FrameBits(payload) is not null;
    }

    public async Task<string?> WakeForProbingAsync(string? probeType)
    {
        var name = Active(probeType);
        if (name is null) return null;
        return await WakeAsync(name, hold: true).ConfigureAwait(false) ? null : DisplayName(name);
    }

    private async Task<bool> WakeAsync(string name, bool hold)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var reply = await Accessories.QueryPeerAsync(name, hold ? $"wake:{HoldSec}" : "wake", SaysAwake, WakeTimeoutMs)
                .ConfigureAwait(false);
            if (reply is null && !SeemsAwake(name))
            {
                _logger.LogWarning("The {Probe} did not answer \"wake\"", DisplayName(name));
                return false;
            }
            if (hold)
            {
                if (_held is null) _logger.LogInformation("{Probe} awake for probing", DisplayName(name));
                _held = name;
                _idleSince = 0;
            }
            _lastWake = Environment.TickCount64;
            return true;
        }
        finally { _gate.Release(); }
    }

    // No answer to "wake", but the probe is on its cable, or its last word was
    // a state frame heard just now: an awake probe on older firmware.
    private bool SeemsAwake(string name)
    {
        if (Accessories.IsCabled(name)) return true;
        var d = Devices.GetDevice(name);
        return d is { Connected: true, LastMessage: { } last } && DongleDeviceService.FrameBits(last) is not null;
    }

    private async Task RestAsync(string name)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Accessories.IsCabled(name)) return;   // ignored on the cable
            await Accessories.QueryPeerAsync(name, "sleep",
                l => l.Contains(DongleDeviceService.SleepLine, StringComparison.Ordinal), 3000).ConfigureAwait(false);
            _logger.LogInformation("{Probe} back to low power", DisplayName(name));
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Resting the {Probe} failed", DisplayName(name)); }
        finally { _gate.Release(); }
    }

    // ---- power settings, kept on the probe ----

    internal const int LowPowerDefaultMinutes = 30;
    internal static readonly int[] IdleChoices = [1, 2, 3, 4, 5];
    private const int SettingTimeoutMs = 3500;  // a probe in low power answers at its next check-in (2 s)

    /// <summary>"…$LOWPOWER:30" -> 30. Null when the line is not that reply.</summary>
    internal static int? ReadMinutes(string? line, string key)
    {
        if (line is null) return null;
        var i = line.IndexOf(key + ":", StringComparison.Ordinal);
        if (i < 0) return null;
        var rest = line[(i + key.Length + 1)..].Trim();
        var end = 0;
        while (end < rest.Length && char.IsAsciiDigit(rest[end])) end++;
        return end > 0 && int.TryParse(rest[..end], out var v) ? v : null;
    }

    private async Task<int?> AskAsync(string name, string command, string key)
    {
        var reply = await Accessories.QueryPeerAsync(name, command,
            l => ReadMinutes(l, key) is not null, SettingTimeoutMs).ConfigureAwait(false);
        return ReadMinutes(reply, key);
    }

    /// <summary>
    /// The probe's power settings. Null when it does not answer: hibernating,
    /// out of range, or firmware older than these settings (the page hides them).
    /// </summary>
    public async Task<NcSender.Core.Models.ProbePowerSettings?> ReadSettingsAsync(string name)
    {
        var low = await AskAsync(name, "$LOWPOWER", "$LOWPOWER").ConfigureAwait(false);
        if (low is null) return null;
        var idle = await AskAsync(name, "$IDLE", "$IDLE").ConfigureAwait(false);
        if (idle is null) return null;
        return new NcSender.Core.Models.ProbePowerSettings(low > 0, low.Value, idle.Value);
    }

    public async Task<NcSender.Core.Models.ProbePowerSettings?> SaveSettingsAsync(string name, bool? lowPower, int? idleMinutes)
    {
        if (idleMinutes is { } m && Array.IndexOf(IdleChoices, m) < 0)
            throw new InvalidOperationException("The idle time is 1 to 5 minutes");
        if (lowPower is { } on
            && await AskAsync(name, $"$LOWPOWER:{(on ? LowPowerDefaultMinutes : 0)}", "$LOWPOWER").ConfigureAwait(false) is null)
            throw new InvalidOperationException($"The {DisplayName(name)} did not answer. Wake it and try again.");
        if (idleMinutes is { } idle
            && await AskAsync(name, $"$IDLE:{idle}", "$IDLE").ConfigureAwait(false) is null)
            throw new InvalidOperationException($"The {DisplayName(name)} did not answer. Wake it and try again.");
        return await ReadSettingsAsync(name).ConfigureAwait(false);
    }

    private bool ProbeLoaded(int tool) =>
        tool > 0 && Settings.GetSetting<bool>("tool.probe", false) && tool == Settings.GetSetting<int>("tool.probeToolNumber", 99);

    /// <summary>What to do now. Kept apart so it can be tested.</summary>
    internal static string Decide(bool probing, bool held, long sinceWakeMs, long idleMs, bool? wasLoaded, bool loaded)
    {
        if (probing) return !held || sinceWakeMs >= RenewMs ? "hold" : "none";
        if (held) return idleMs >= RestGraceMs && sinceWakeMs >= SleepAfterWakeMs ? "rest" : "none";
        if (wasLoaded is null || wasLoaded == loaded) return "none";
        return loaded ? "wake" : "rest";
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var context = _services.GetRequiredService<IServerContext>();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(250, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            try
            {
                var ms = context.State.MachineState;
                var probing = ms.IsProbing || DialogOpen;
                var loaded = ProbeLoaded(ms.Tool);
                var now = Environment.TickCount64;
                if (!probing && _held is not null && _idleSince == 0) _idleSince = now;
                var wasLoaded = _wasLoaded;
                _wasLoaded = loaded;
                // A tool change that is still running has not loaded anything yet.
                if (ms.IsToolChanging && !probing) { _wasLoaded = wasLoaded; continue; }
                var action = Decide(probing, _held is not null, now - _lastWake, _idleSince == 0 ? 0 : now - _idleSince, wasLoaded, loaded);
                if (action == "none") continue;
                var name = _held ?? (DialogOpen ? _dialogProbe : null) ?? Active(null);
                if (name is null) { _held = null; continue; }
                switch (action)
                {
                    // Probing ncSender did not start (the controller announced it) is woken here too; it cannot be waited for.
                    case "hold": await WakeAsync(name, hold: true).ConfigureAwait(false); break;
                    case "wake":
                        if (await WakeAsync(name, hold: false).ConfigureAwait(false))
                            _logger.LogInformation("{Probe} woken: the probe tool is loaded", DisplayName(name));
                        break;
                    case "rest":
                        _held = null;
                        _idleSince = 0;
                        await RestAsync(name).ConfigureAwait(false);
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Probe power check failed");
            }
        }
    }
}
