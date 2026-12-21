using NcSender.Server.Plugins;
using Microsoft.Extensions.Hosting;
using System.Globalization;
using System.Text.Json.Nodes;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Dongle;

namespace NcSender.Server.Accessories;

/// <summary>
/// The RapidChangeATC Air rests in low power: its sensors are unpowered and
/// read nothing.
///
///   a tool change or a tool-length measurement   ncSender wakes it before the
///                                                first line is sent, keeps it
///                                                awake, and rests it when the
///                                                change ends (finished,
///                                                stopped or reset)
///   Wake on its page in Accessories              "wake:30": the board itself
///                                                goes back to rest after
///                                                30 s with no command and
///                                                no sensor change
///
/// Whether it is awake is taken from what it says: a state frame means awake,
/// "$SLEEP" or "$POLL…" means resting.
/// </summary>
public sealed class RapidChangePower : BackgroundService
{
    /// <summary>Sent at the head of a tool change: wake, then hold until it reports awake.</summary>
    /// <summary>Sent ahead of the wake: the spindle does not run while the change waits for the board.</summary>
    public const string SpindleStopLine = "M5";
    public const string WakeLine = "(DONGLE:" + NcRapidChange.Id + ":wake)";
    public const string WakeWaitLine = "(DONGLE_WAIT:" + NcRapidChange.Id + ":awake=1:0:5)";

    internal const int WakeTimeoutMs = 5000;        // on battery it listens once every 2 s
    internal const int RestGraceMs = 3000;          // back-to-back tool changes stay awake
    internal const int ManualIdleSec = 30;          // a hand wake rests itself after this long idle
    internal const int RenewMs = 240_000;           // under the board's 10 minute timeout

    private readonly IServiceProvider _services;
    private readonly ILogger<RapidChangePower> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _manual;                           // awake from the page's Wake, on the board's own timer
    private long _lastWake;
    private long _idleSince;
    private bool _awake;

    public RapidChangePower(IServiceProvider services, ILogger<RapidChangePower> logger)
    {
        _services = services;
        _logger = logger;
    }

    private AccessoryService Accessories => _services.GetRequiredService<AccessoryService>();

    /// <summary>True when there is a board to wake: on a cable, or paired to the radio.</summary>
    public bool InUse
    {
        get
        {
            if (Accessories.IsCabled(NcRapidChange.Id)) return true;
            return _services.GetRequiredService<IDongleDeviceService>().GetDevice(NcRapidChange.Id)?.Paired == true;
        }
    }

    /// <summary>
    /// Wake the board and wait for it to answer. False when it did not: its
    /// sensors must not be relied on then.
    /// </summary>
    public async Task<bool> WakeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var reply = await Accessories.QueryPeerAsync(NcRapidChange.Id, "wake",
                NcRapidChange.IsWakeAnswer, WakeTimeoutMs).ConfigureAwait(false);
            if (reply is null)
            {
                _logger.LogWarning("The RapidChangeATC Air did not answer \"wake\"");
                return false;
            }
            if (!_awake || _manual) _logger.LogInformation("RapidChangeATC Air awake for a tool change");
            _awake = true;
            _manual = false;
            _lastWake = Environment.TickCount64;
            return true;
        }
        finally { _gate.Release(); }
    }

    private async Task RestAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _awake = false;
            _manual = false;
            await Accessories.QueryPeerAsync(NcRapidChange.Id, "sleep",
                l => l.Contains("$SLEEP", StringComparison.Ordinal), 3000).ConfigureAwait(false);
            _logger.LogInformation("RapidChangeATC Air back to low power");
        }
        finally { _gate.Release(); }
    }

    public bool IsAwake => _awake;

    /// <summary>Wake it unless it already is. False when it did not answer.</summary>
    public async Task<bool> EnsureAwakeAsync() => _awake || await ManualWakeAsync().ConfigureAwait(false);

    /// <summary>On a cable it answers at rest too; over the radio only when awake.</summary>
    public bool CanAsk => _awake || Accessories.IsCabled(NcRapidChange.Id);

    /// <summary>
    /// "$SLEEP" or "$POLL…" is the board saying it is at rest. While it was
    /// believed awake that means it dropped back by itself (a reset, its own
    /// timeout): forget that it is awake, so it is woken again at once if it
    /// is still needed, not minutes later.
    /// </summary>
    internal static bool SaysResting(string payload) =>
        payload == DongleDeviceService.SleepLine || payload.StartsWith("$POLL", StringComparison.Ordinal)
        || payload.StartsWith("$WAKE:", StringComparison.Ordinal);   // said once after a boot

    private void OnDeviceMessage(string name, string payload)
    {
        if (!string.Equals(name, NcRapidChange.Id, StringComparison.OrdinalIgnoreCase)) return;
        if (TryReadHibernate(payload, out var why, out var seconds))
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _hibernation = (why, seconds > 0 ? now + seconds * 1000L : 0, Environment.TickCount64);
            _awake = false;
            _manual = false;
            _logger.LogInformation("RapidChangeATC Air is hibernating ({Why}, wakes in {Seconds} s; 0 = on its button)", why, seconds);
            return;
        }
        // Heard again (its "$SLEEP" just before hibernating does not count).
        if (_hibernation is { } h && Environment.TickCount64 - h.Since > 3000) _hibernation = null;
        if (SaysResting(payload))
        {
            // A line that was already on its way when the wake was answered.
            if (!_awake || Environment.TickCount64 - _lastWake < 1000) return;
            _awake = false;
            _manual = false;
            _logger.LogInformation("RapidChangeATC Air is in low power");
        }
        else if (!_awake && NcRapidChange.IsAwakeFrame(payload))
        {
            // Awake without being asked here (woken before a restart, say):
            // on its own timer as far as this server knows.
            _awake = true;
            _manual = true;
        }
    }

    /// <summary>
    /// Wake from its page: awake for testing, and back to rest by itself after
    /// 30 seconds idle. False when it did not answer. Not sent while a tool
    /// change holds the board: that would shorten its limit.
    /// </summary>
    public async Task<bool> ManualWakeAsync()
    {
        if (_awake && !_manual) return true;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var reply = await Accessories.QueryPeerAsync(NcRapidChange.Id, $"wake:{ManualIdleSec}",
                NcRapidChange.IsWakeAnswer, WakeTimeoutMs).ConfigureAwait(false);
            if (reply is null) return false;
            _awake = true;
            _manual = true;
            _lastWake = Environment.TickCount64;
            _logger.LogInformation("RapidChangeATC Air woken by hand");
            return true;
        }
        finally { _gate.Release(); }
    }

    // ---- hibernation (deep sleep) and the daily quiet time ----

    private (string Why, long WakeAt, long Since)? _hibernation;
    private DateOnly _quietSentOn;
    private long _quietCheckedAt;
    private long _outputCheckedAt;
    private bool _coverOutput;

    /// <summary>
    /// The cover is offered as an output (Settings > Auxiliary Outputs, macros,
    /// jobs) while the board is paired or on a cable, unless it is known to
    /// have no cover. Switching it wakes the board first, like the page's toggle.
    /// </summary>
    private void SyncCoverOutput()
    {
        var want = InUse && NcRapidChange.LastHasCover != false;
        if (want == _coverOutput) return;
        var outputs = _services.GetRequiredService<PluginOutputRegistry>();
        if (want) outputs.Register(NcRapidChange.Id, NcRapidChange.CoverOutputId, NcRapidChange.CoverOutputName, SwitchCover);
        else outputs.Remove(NcRapidChange.Id, NcRapidChange.CoverOutputId);
        _coverOutput = want;
    }

    private void SwitchCover(bool open) => _ = Task.Run(async () =>
    {
        var outputs = _services.GetRequiredService<PluginOutputRegistry>();
        try
        {
            if (!CanAsk && !await EnsureAwakeAsync().ConfigureAwait(false))
            {
                _logger.LogWarning("RapidChangeATC Air cover: the board did not wake");
                outputs.Refresh();
                return;
            }
            await NcRapidChange.MoveCoverAsync(Accessories, open).ConfigureAwait(false);
            outputs.SetState(NcRapidChange.Id, NcRapidChange.CoverOutputId, open);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("RapidChangeATC Air cover: {Message}", ex.Message);
            outputs.Refresh();
        }
    });
    private const string QuietKey = "accessories.rapidChange.quiet";

    /// <summary>"$HIBERNATE:idle:0" -> (idle, 0). False for "$HIBERNATE:USB" (refused on a cable) and anything else.</summary>
    internal static bool TryReadHibernate(string payload, out string why, out int seconds)
    {
        why = "";
        seconds = 0;
        var parts = payload.Split(':');
        if (parts.Length != 3 || parts[0] != "$HIBERNATE") return false;
        why = parts[1].Trim();
        return why.Length > 0 && int.TryParse(parts[2].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds);
    }

    private ISettingsManager Settings => _services.GetRequiredService<ISettingsManager>();
    private (bool Enabled, string Start, string Wake) Quiet() =>
        (Settings.GetSetting<bool>(QuietKey + ".enabled", false),
         Settings.GetSetting<string>(QuietKey + ".start", "22:00") ?? "22:00",
         Settings.GetSetting<string>(QuietKey + ".wake", "07:00") ?? "07:00");

    public RapidChangePowerInfo Info()
    {
        var q = Quiet();
        return new RapidChangePowerInfo(_hibernation is not null, _hibernation?.Why, _hibernation?.WakeAt ?? 0, q.Enabled, q.Start, q.Wake);
    }

    public async Task SetQuietAsync(bool enabled, string? start, string? wake)
    {
        var q = Quiet();
        start ??= q.Start;
        wake ??= q.Wake;
        if (!TimeOnly.TryParseExact(start, "HH:mm", out var from) || !TimeOnly.TryParseExact(wake, "HH:mm", out var to))
            throw new InvalidOperationException("Times must be HH:mm");
        if (from == to) throw new InvalidOperationException("The quiet time needs a different start and end");
        await Settings.SaveSettings(new JsonObject
        {
            ["accessories"] = new JsonObject
            {
                ["rapidChange"] = new JsonObject
                {
                    ["quiet"] = new JsonObject { ["enabled"] = enabled, ["start"] = start, ["wake"] = wake },
                },
            },
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Seconds to hibernate for when the quiet time starts now, or 0 when it
    /// is not the moment: only in the first two minutes after the start time,
    /// and once a day.
    /// </summary>
    internal static int QuietSeconds(TimeOnly now, TimeOnly start, TimeOnly wake)
    {
        var sinceStart = (now - start).TotalMinutes;             // TimeOnly subtraction wraps past midnight
        if (sinceStart is < 0 or >= 2) return 0;
        return (int)(wake - now).TotalSeconds;
    }

    // The daily quiet time: hibernate a resting board until the morning.
    // Never during a tool change or a running job, and not a board in use.
    private async Task CheckQuietAsync(IServerContext context)
    {
        var q = Quiet();
        if (!q.Enabled) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_quietSentOn == today) return;
        if (!TimeOnly.TryParseExact(q.Start, "HH:mm", out var start) || !TimeOnly.TryParseExact(q.Wake, "HH:mm", out var wake)) return;
        var seconds = QuietSeconds(TimeOnly.FromDateTime(DateTime.Now), start, wake);
        if (seconds <= 0) return;
        var state = context.State;
        if (_awake || state.MachineState.IsToolChanging || state.JobLoaded?.Status == "running" || !InUse) return;
        _quietSentOn = today;
        await Accessories.QueryPeerAsync(NcRapidChange.Id, $"hibernate:{seconds}",
            l => l.Contains("$HIBERNATE", StringComparison.Ordinal), WakeTimeoutMs).ConfigureAwait(false);
        _logger.LogInformation("Quiet time: asked the RapidChangeATC Air to hibernate for {Seconds} s", seconds);
    }

    /// <summary>What to do now, given who needs the board. Kept apart so it can be tested.</summary>
    internal static string Decide(bool toolChange, bool awake, bool manual, long sinceWakeMs, long idleMs) =>
        toolChange ? (!awake || manual || sinceWakeMs >= RenewMs ? "wake" : "none")
                   // A hand wake is left alone: the board rests itself.
                   : (awake && !manual && idleMs >= RestGraceMs ? "rest" : "none");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var context = _services.GetRequiredService<IServerContext>();
        _services.GetRequiredService<IDongleDeviceService>().DeviceMessageReceived += OnDeviceMessage;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(250, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            try
            {
                var now = Environment.TickCount64;
                if (now - _outputCheckedAt >= 2_000)
                {
                    _outputCheckedAt = now;
                    SyncCoverOutput();
                }
                if (now - _quietCheckedAt >= 20_000)
                {
                    _quietCheckedAt = now;
                    await CheckQuietAsync(context).ConfigureAwait(false);
                }
                var needed = context.State.MachineState.IsToolChanging;
                if (needed) _idleSince = 0;
                else if (_idleSince == 0) _idleSince = now;
                if (!needed && !_awake) continue;      // the usual case: nothing to do, nothing asked
                if (!InUse) { _awake = false; continue; }
                switch (Decide(needed, _awake, _manual, now - _lastWake, _idleSince == 0 ? 0 : now - _idleSince))
                {
                    case "wake": await WakeAsync().ConfigureAwait(false); break;
                    case "rest": await RestAsync().ConfigureAwait(false); break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "RapidChangeATC Air power check failed");
            }
        }
    }
}
