using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Core.Constants;
using NcSender.Server.Infrastructure;
using NcSender.Server.Plugins;

namespace NcSender.Server.Connection;

public class CncEventBridge
{
    private readonly ICncController _controller;
    private readonly IServerContext _context;
    private readonly IBroadcaster _broadcaster;
    private readonly ILogger<CncEventBridge> _logger;
    private readonly IFirmwareService _firmwareService;
    private readonly IAlarmService _alarmService;
    private readonly IErrorService _errorService;
    private readonly IJobManager _jobManager;
    private readonly IPluginManager _pluginManager;
    private readonly ISettingsManager _settingsManager;
    private readonly IToolProjection _toolProjection;
    private readonly IToolService _toolService;
    private readonly IGateService _gates;
    private readonly WorkOffsetAfterReset _workOffsetAfterReset = new();
    // The open "work offset changed" question, withdrawn when it no longer
    // applies, and when it was opened (a job started after it withdraws it).
    private CancellationTokenSource? _workOffsetAsk;
    private DateTime _workOffsetAskAt;
    internal const string WorkOffsetSetting = "workOffsetAfterReset";
    private const string ResetSays = "The controller was reset, which put it back in";
    private const string ProgramEndSays = "The program's end (M2/M30) put the controller back in";
    private readonly IControllerErrorFeed? _errorFeed;
    private readonly StateDeltaTracker _deltaTracker = new();
    private int? _lastAlarmCode; // V1 parity: persist alarm code across status reports
    private bool _alarmFromStartup; // code came from the status substate only, never an ALARM:N line

    private static readonly Regex PluginMessageRegex = new(
        @"\[MSG[,\s]*:?\s*PLUGIN_([^:]+):([^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // An operator-authored pause: (MSG, NCSENDER_PAUSE: Title | Body) written
    // into any plugin's event field, a macro, or the g-code file itself.
    // Everything after the colon is the operator's own words.
    internal static readonly Regex PauseMessageRegex = new(
        @"\[MSG[,\s]*:?\s*NCSENDER_PAUSE\s*:?(.*?)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public CncEventBridge(
        ICncController controller,
        IServerContext context,
        IBroadcaster broadcaster,
        ILogger<CncEventBridge> logger,
        IFirmwareService firmwareService,
        IAlarmService alarmService,
        IErrorService errorService,
        IJobManager jobManager,
        IPluginManager pluginManager,
        ISettingsManager settingsManager,
        IToolProjection toolProjection,
        IToolService toolService,
        IGateService gates,
        IControllerErrorFeed? errorFeed = null)
    {
        _errorFeed = errorFeed;
        _gates = gates;
        _toolProjection = toolProjection;
        _toolService = toolService;
        _controller = controller;
        _context = context;
        _broadcaster = broadcaster;
        _logger = logger;
        _firmwareService = firmwareService;
        _alarmService = alarmService;
        _errorService = errorService;
        _jobManager = jobManager;
        _pluginManager = pluginManager;
        _settingsManager = settingsManager;

        _controller.StatusReportReceived += OnStatusReport;
        _controller.ConnectionStatusChanged += OnConnectionStatusChanged;
        _controller.CommandQueued += OnCommandQueued;
        _controller.CommandAcknowledged += OnCommandAcknowledged;
        _controller.DataReceived += OnDataReceived;
        _controller.ErrorReceived += OnErrorReceived;
        _controller.StopReceived += OnStop;
        _controller.PauseReceived += OnPause;
        _controller.ResumeReceived += OnResume;
        _controller.UnlockReceived += OnUnlock;
        _controller.AccessoryWaitChanged += OnAccessoryWaitChanged;

        // Initialize machineState from cached firmware (before connection)
        InitMachineStateFromFirmwareCache();
    }

    private void InitMachineStateFromFirmwareCache()
    {
        try
        {
            var firmware = _firmwareService.GetCachedAsync().GetAwaiter().GetResult();
            if (firmware?.Settings is null) return;

            if (firmware.Settings.TryGetValue("22", out var s22) && int.TryParse(s22.Value, out var hc))
            {
                _context.State.MachineState.HomingCycle = hc;
                _logger.LogInformation("Loaded machineState.HomingCycle={Value} from firmware cache", hc);
            }

            double? maxX = firmware.Settings.TryGetValue("110", out var s110) && double.TryParse(s110.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : null;
            double? maxY = firmware.Settings.TryGetValue("111", out var s111) && double.TryParse(s111.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var my) ? my : null;
            double? maxZ = firmware.Settings.TryGetValue("112", out var s112) && double.TryParse(s112.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mz) ? mz : null;
            var validRates = new[] { maxX, maxY }.Where(v => v is > 0).ToArray();
            if (validRates.Length > 0)
                _context.State.MachineState.MaxFeedrate = validRates.Min()!.Value;
            if (maxX is > 0) _context.State.MachineState.MaxFeedrateX = maxX.Value;
            if (maxY is > 0) _context.State.MachineState.MaxFeedrateY = maxY.Value;
            if (maxZ is > 0) _context.State.MachineState.MaxFeedrateZ = maxZ.Value;

            // $120/$121/$122 = max acceleration for X/Y/Z (mm/s²). Feed into
            // MachineState so accessories (currently the pendant's Z jog
            // cap) can size behaviour to actual machine kinematics via the
            // DRO L: field.
            double? accX = firmware.Settings.TryGetValue("120", out var s120) && double.TryParse(s120.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ax) ? ax : null;
            double? accY = firmware.Settings.TryGetValue("121", out var s121) && double.TryParse(s121.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ay) ? ay : null;
            double? accZ = firmware.Settings.TryGetValue("122", out var s122) && double.TryParse(s122.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var az) ? az : null;
            if (accX is > 0) _context.State.MachineState.MaxAccelerationX = accX.Value;
            if (accY is > 0) _context.State.MachineState.MaxAccelerationY = accY.Value;
            if (accZ is > 0) _context.State.MachineState.MaxAccelerationZ = accZ.Value;

            // $130/$131/$132 = per-axis max travel (mm). Emitted via the DRO
            // E: field so accessories (currently the RGB strip's X-follower)
            // can size their overlays to real machine travel.
            double? trvX = firmware.Settings.TryGetValue("130", out var s130) && double.TryParse(s130.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tx) ? tx : null;
            double? trvY = firmware.Settings.TryGetValue("131", out var s131) && double.TryParse(s131.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ty) ? ty : null;
            double? trvZ = firmware.Settings.TryGetValue("132", out var s132) && double.TryParse(s132.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tz) ? tz : null;
            if (trvX is > 0) _context.State.MachineState.MaxTravelX = trvX.Value;
            if (trvY is > 0) _context.State.MachineState.MaxTravelY = trvY.Value;
            if (trvZ is > 0) _context.State.MachineState.MaxTravelZ = trvZ.Value;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not initialize machineState from firmware cache");
        }
    }

    private void BroadcastStateDelta()
    {
        var state = _context.State;
        var delta = _deltaTracker.GetDelta(state);
        if (delta is not null)
            _ = _broadcaster.Broadcast("server-state-updated", delta.Value);
    }

    // Ln from the status report, ignored when it is above the lines sent this
    // run: after a stop and a new Start the controller can still report the
    // last line of the previous run, which read as starting mid-file (#82).
    internal static void TakeReportedLine(JobInfo job, int ln)
    {
        if (ln <= 0 || ln > job.SentLine) return;
        job.CurrentLine = ln;
        if (job.TotalLines > 0)
            job.ProgressPercent = Math.Round((double)ln / job.TotalLines * 100, 2);
    }

    private void OnStatusReport(MachineState status)
    {
        var state = _context.State;
        var prevStatus = state.MachineState.Status;
        var prevFeedOverride = state.MachineState.FeedrateOverride;

        // Merge status into machineState preserving non-report fields
        state.MachineState.Status = status.Status;
        state.MachineState.Homed = status.Homed;
        state.MachineState.Workspace = status.Workspace;
        if (_workOffsetAfterReset.Changed(status.Workspace, DateTime.UtcNow) is { } dropped)
            _ = OfferWorkOffsetBackAsync(dropped.Was, status.Workspace!, dropped.Why);
        // Out of G54 some other way (the offset set by hand), or a new job
        // started meanwhile: the question's moot.
        else if (_workOffsetAsk is not null && ((status.Workspace is not null && status.Workspace != "G54")
            || (state.JobLoaded?.Status == "running" && state.JobLoaded.JobStartTime > _workOffsetAskAt)))
            WithdrawWorkOffsetAsk();
        state.MachineState.Tool = status.Tool;
        // Clears the projection once the controller catches up with the last
        // queued change; intermediate tools in a batch leave it in place.
        _toolProjection.ActualToolObserved(status.Tool);
        state.MachineState.ToolLengthSet = status.ToolLengthSet;
        state.MachineState.ZeroSetWithoutTlr = status.ZeroSetWithoutTlr;
        state.MachineState.ZeroTool = status.ZeroTool;
        state.MachineState.SpindleActive = status.SpindleActive;
        state.MachineState.FloodCoolant = status.FloodCoolant;
        state.MachineState.MistCoolant = status.MistCoolant;
        state.MachineState.FeedrateOverride = status.FeedrateOverride;
        state.MachineState.RapidOverride = status.RapidOverride;
        state.MachineState.SpindleOverride = status.SpindleOverride;
        LinkRapidOverrideToFeed(prevFeedOverride, status.FeedrateOverride, status.RapidOverride);
        state.MachineState.ActiveProbe = status.ActiveProbe;
        state.MachineState.ProbeCount = status.ProbeCount;
        state.MachineState.Pn = status.Pn;
        state.MachineState.FeedRate = status.FeedRate;
        state.MachineState.SpindleRpmTarget = status.SpindleRpmTarget;
        state.MachineState.SpindleRpmActual = status.SpindleRpmActual;
        state.MachineState.MPos = status.MPos;
        state.MachineState.WPos = status.WPos;
        state.MachineState.WCO = status.WCO;
        state.MachineState.Bf = status.Bf;
        state.MachineState.Ln = status.Ln;
        state.MachineState.G54 = status.G54;
        state.MachineState.G55 = status.G55;
        state.MachineState.G56 = status.G56;
        state.MachineState.G57 = status.G57;
        state.MachineState.G58 = status.G58;
        state.MachineState.G59 = status.G59;
        state.MachineState.OutputPins = status.OutputPins;
        state.MachineState.OutputPinsState = status.OutputPinsState;

        // Update job currentLine from actual executing line (Ln field from grblHAL)
        // This matches V1's getExecutingLine() which reads Ln on every state broadcast
        var job = state.JobLoaded;
        if (job is not null && job.Status is "running")
            TakeReportedLine(job, status.Ln);

        if (status.Axes is not null)
        {
            state.MachineState.Axes = status.Axes;
            state.MachineState.AxisCount = status.AxisCount;
        }

        // Stop running job when machine enters alarm state (matching V1 cnc-events.js)
        if (string.Equals(status.Status, "Alarm", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(prevStatus, "Alarm", StringComparison.OrdinalIgnoreCase)
            && _jobManager.HasActiveJob)
        {
            _logger.LogInformation("Machine entered alarm state, resetting job manager");
            _jobManager.ForceReset();
        }

        // V1 parity: repopulate alarm info on every status report when in alarm,
        // or clear it when no longer in alarm
        if (string.Equals(status.Status, "Alarm", StringComparison.OrdinalIgnoreCase))
        {
            // Prefer the code from the status report substate when we never saw
            // an ALARM:N line (controller was already alarmed when we connected).
            if (_lastAlarmCode is null && status.AlarmCode is int subCode)
            {
                _lastAlarmCode = subCode;
                _alarmFromStartup = true;
            }

            state.MachineState.AlarmFromStartup = _alarmFromStartup;
            if (_lastAlarmCode is int code)
            {
                state.MachineState.AlarmCode = code;
                state.MachineState.AlarmDescription = _alarmService.GetAlarm(code)
                    ?? GrblAlarms.GetMessage(code);
            }
            else
            {
                // No ALARM:X received yet (e.g. connected to already-alarmed controller)
                // V1 sets alarmCode=null, alarmDescription="Unknown Alarm" so the UI
                // still shows the alarm overlay with the unlock button
                state.MachineState.AlarmCode = null;
                state.MachineState.AlarmDescription = "Unknown Alarm";
            }
        }
        else
        {
            state.MachineState.AlarmCode = null;
            state.MachineState.AlarmDescription = null;
            state.MachineState.AlarmFromStartup = false;
            _lastAlarmCode = null;
            _alarmFromStartup = false;
        }

        _context.UpdateSenderStatus();
        state.GreetingMessage = _controller.GreetingMessage;

        BroadcastStateDelta();
    }

    // After a Stop's soft reset: $G again, in case no greeting follows (a
    // networked grblHAL may not print one), so the offset it dropped to shows.
    private async Task RefreshModesAfterResetAsync()
    {
        try
        {
            await Task.Delay(1500);
            if (_context.State.MachineState.Connected)
                await _controller.SendCommandAsync("$G", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Reading the modes after a reset failed");
        }
    }

    // "Always switch back": remembered for this machine, and every screen's
    // Settings shown the new choice.
    private async Task RememberSwitchBackAsync()
    {
        await _settingsManager.SaveSettings(new System.Text.Json.Nodes.JsonObject { [WorkOffsetSetting] = "switch" });
        using var doc = System.Text.Json.JsonDocument.Parse($"{{\"{WorkOffsetSetting}\":\"switch\"}}");
        await _broadcaster.Broadcast("settings-changed", doc.RootElement.Clone());
    }

    // Where a work offset's zero is, in machine coordinates ("x,y,z,..." from $#).
    private string? OffsetOf(string workspace)
    {
        var ms = _context.State.MachineState;
        return workspace switch
        {
            "G54" => ms.G54, "G55" => ms.G55, "G56" => ms.G56,
            "G57" => ms.G57, "G58" => ms.G58, "G59" => ms.G59,
            _ => null,
        };
    }

    // (Not disposed: no timer in it, and a late Cancel on a disposed one would throw.)
    private void WithdrawWorkOffsetAsk() => Interlocked.Exchange(ref _workOffsetAsk, null)?.Cancel();

    // A reset or a program end put the controller back in G54 from the offset in use: ask, on
    // every screen, whether to stay or switch back (or, as remembered with
    // "Always switch back" or in Settings, do that: switching is still shown
    // in the console; "stay" is the old, silent behaviour). The question is withdrawn
    // on a disconnect, a new reset's question, or the offset leaving G54. Switching back only
    // sends the offset (no motion), once the controller can take it, and not
    // into a job, tool change or probe; when it can't, the console says so.
    private async Task OfferWorkOffsetBackAsync(string was, string now, string why)
    {
        var cts = new CancellationTokenSource();
        _workOffsetAskAt = DateTime.UtcNow;
        Interlocked.Exchange(ref _workOffsetAsk, cts)?.Cancel();
        var ct = cts.Token;
        try
        {
            var mode = _settingsManager.GetSetting<string>(WorkOffsetSetting, "ask");
            _logger.LogInformation("Work offset {Was} -> {Now} ({Why}); setting {Mode}", was, now, why, mode);
            if (mode == "stay") return;
            var told = false;
            if (mode != "switch")
            {
                var chosen = await _gates.AskAsync(new GateOptions(
                    Title: $"Work offset changed to {now}",
                    Message: $"{why} {now}. You were using {was}.",
                    Variant: "warning",
                    Buttons: [new GateButton("stay", $"Stay in {now}"), new GateButton("always", "Always switch back"),
                        new GateButton("switch", $"Switch back to {was}", "primary", IsDefault: true)],
                    Source: "system",
                    Key: $"work-offset-after-reset:{was}",
                    // For the app's own picture of this question: the two
                    // offsets side by side, each with where its zero is.
                    Data: new Dictionary<string, string>
                    {
                        ["kind"] = "work-offset",
                        ["was"] = was,
                        ["now"] = now,
                        ["why"] = why == ProgramEndSays ? "end" : "reset",
                        ["wasAt"] = OffsetOf(was) ?? "",
                        ["nowAt"] = OffsetOf(now) ?? "",
                    }), ct);
                if (ct.IsCancellationRequested || chosen is not ("switch" or "always")) return;
                if (chosen == "always") await RememberSwitchBackAsync();
                told = true;
            }
            var state = _context.State;
            var ms = state.MachineState;
            // Not yet: an alarm (a reset mid-motion), homing, a door, a hold or
            // check mode (G-code isn't taken, or not for real), or a job, tool
            // change, probe or command still running. A program's end comes
            // just before its job is marked done, and the Program End event
            // G-code or a plugin's after-job lines follow it: so wait until the
            // controller has been idle with nothing in flight for three checks
            // in a row (0.75 s); for the states above as long as it takes
            // (withdrawn as above meanwhile), otherwise up to 30 s.
            string? Busy() => state.JobLoaded?.Status is "running" or "paused" ? "a job is running"
                : ms.IsToolChanging ? "a tool change is running"
                : ms.IsProbing ? "probing is running"
                : ms.Status != "Idle" ? $"the controller is {ms.Status}"
                : _controller.ActiveCommandMeta is not null ? "a command is running"
                : null;
            var started = DateTime.UtcNow;
            for (var quiet = 0; quiet < 3 && !ct.IsCancellationRequested && ms.Connected && ms.Workspace == now; )
            {
                quiet = Busy() is null ? quiet + 1 : 0;
                if (quiet == 0 && ms.Status is not ("Alarm" or "Home" or "Door" or "Hold" or "Check")
                    && DateTime.UtcNow - started > TimeSpan.FromSeconds(30)) break;
                if (quiet < 3) await Task.Delay(250, ct);
            }
            if (ct.IsCancellationRequested || !ms.Connected || ms.Workspace != now) return;
            // A job started since the question was asked: not into that.
            if (state.JobLoaded?.Status == "running" && state.JobLoaded.JobStartTime > _workOffsetAskAt) return;
            var busy = Busy();
            if (busy is not null)
            {
                NcSender.Server.CommandProcessor.BlockedCommandNotice.Broadcast(_broadcaster, null, was, $"not switched back: {busy}. Select {was} when it's done", "client");
                return;
            }
            // Switched without asking: say so, so the offset never changes unseen.
            if (!told)
                _ = _broadcaster.Broadcast("cnc-data", $"(Work offset switched back to {was}: {why[0].ToString().ToLowerInvariant()}{why[1..]} {now}. Change this in Settings > Work Offset After Reset.)", NcSenderJsonContext.Default.String);
            await _controller.SendCommandAsync(was, new CommandOptions { Meta = new CommandMeta { SourceId = "client" } });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Offering the work offset back failed");
        }
        finally
        {
            Interlocked.CompareExchange(ref _workOffsetAsk, null, cts);
        }
    }

    private void OnConnectionStatusChanged(string status, bool isConnected)
    {
        var state = _context.State;
        state.MachineState.Connected = isConnected;

        // Anything queued is gone across a connect/disconnect boundary.
        _toolProjection.Reset();
        _workOffsetAfterReset.Connected();
        WithdrawWorkOffsetAsk();

        if (isConnected)
        {
            var greeting = _controller.GreetingMessage;
            if (greeting is not null)
                state.GreetingMessage = greeting;

            // Fetch firmware/alarm data on connection
            _ = Task.Run(async () =>
            {
                try
                {
                    // Small delay to let the controller settle
                    await Task.Delay(1000);

                    await _firmwareService.RefreshAsync(force: false);
                    await _alarmService.FetchAndCacheAsync();
                    await _errorService.FetchAndCacheAsync();

                    // Initialize machineState from firmware settings (matching V1 cnc-events.js)
                    var firmware = await _firmwareService.GetCachedAsync();
                    if (firmware?.Settings is not null)
                    {
                        // $22 = homing cycle (bitwise value)
                        if (firmware.Settings.TryGetValue("22", out var setting22) && setting22.Value is not null)
                        {
                            var val = int.TryParse(setting22.Value, out var hc) ? hc : 0;
                            state.MachineState.HomingCycle = val;
                            _logger.LogInformation("Initialized machineState.HomingCycle to {Value} (from $22={Raw})", val, setting22.Value);
                        }

                        // $110, $111, $112 = max feedrates for X, Y, Z (mm/min)
                        double? maxX = firmware.Settings.TryGetValue("110", out var s110) && double.TryParse(s110.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : null;
                        double? maxY = firmware.Settings.TryGetValue("111", out var s111) && double.TryParse(s111.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var my) ? my : null;
                        double? maxZ = firmware.Settings.TryGetValue("112", out var s112) && double.TryParse(s112.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mz) ? mz : null;
                        var validRates = new[] { maxX, maxY }.Where(v => v is > 0).ToArray();
                        if (validRates.Length > 0)
                        {
                            state.MachineState.MaxFeedrate = validRates.Min()!.Value;
                            _logger.LogInformation("Initialized machineState.MaxFeedrate to {Value} (from $110={X}, $111={Y})", state.MachineState.MaxFeedrate, maxX, maxY);
                        }
                        if (maxX is > 0) state.MachineState.MaxFeedrateX = maxX.Value;
                        if (maxY is > 0) state.MachineState.MaxFeedrateY = maxY.Value;
                        if (maxZ is > 0) state.MachineState.MaxFeedrateZ = maxZ.Value;

                        // $120/$121/$122 = per-axis max acceleration (mm/s²)
                        double? accX = firmware.Settings.TryGetValue("120", out var s120) && double.TryParse(s120.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ax) ? ax : null;
                        double? accY = firmware.Settings.TryGetValue("121", out var s121) && double.TryParse(s121.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ay) ? ay : null;
                        double? accZ = firmware.Settings.TryGetValue("122", out var s122) && double.TryParse(s122.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var az) ? az : null;
                        if (accX is > 0) state.MachineState.MaxAccelerationX = accX.Value;
                        if (accY is > 0) state.MachineState.MaxAccelerationY = accY.Value;
                        if (accZ is > 0) state.MachineState.MaxAccelerationZ = accZ.Value;

                        // $130/$131/$132 = per-axis max travel (mm)
                        double? trvX = firmware.Settings.TryGetValue("130", out var s130) && double.TryParse(s130.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tx) ? tx : null;
                        double? trvY = firmware.Settings.TryGetValue("131", out var s131) && double.TryParse(s131.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ty) ? ty : null;
                        double? trvZ = firmware.Settings.TryGetValue("132", out var s132t) && double.TryParse(s132t.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tz) ? tz : null;
                        if (trvX is > 0) state.MachineState.MaxTravelX = trvX.Value;
                        if (trvY is > 0) state.MachineState.MaxTravelY = trvY.Value;
                        if (trvZ is > 0) state.MachineState.MaxTravelZ = trvZ.Value;

                        // Broadcast key settings so client updates reactively
                        foreach (var id in new[] { "30", "31", "32", "130", "131", "132" })
                        {
                            if (firmware.Settings.TryGetValue(id, out var setting) && setting.Value is not null)
                            {
                                await _broadcaster.Broadcast("firmware-setting-changed",
                                    new WsFirmwareSettingChanged(id, setting.Value),
                                    NcSenderJsonContext.Default.WsFirmwareSettingChanged);
                                _logger.LogInformation("Broadcast ${Id}={Value} on connection", id, setting.Value);
                            }
                        }

                        _context.UpdateSenderStatus();
                        BroadcastStateDelta();
                    }

                    // The machine's travel is known now: plugins that publish
                    // something clipped to it do so again.
                    _pluginManager.NotifySettingsApplied("connected");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to refresh firmware/alarm data on connect");
                }
            });
        }

        _context.UpdateSenderStatus();
        BroadcastStateDelta();
    }

    private void OnCommandQueued(CommandResult cmd)
    {
        if (cmd.Meta?.SourceId == "system" || cmd.Meta?.Silent == true
            || cmd.Meta?.Quiet?.TerminalCommand == true)
            return;

        cmd.DisplayCommand = FormatCommandText(cmd.DisplayCommand ?? cmd.Command);
        cmd.SourceId = cmd.Meta?.SourceId;
        _ = _broadcaster.Broadcast("cnc-command", cmd, NcSenderJsonContext.Default.CommandResult);
    }

    private static readonly Regex FirmwareSettingRegex = new(@"^\$(\d+)=\s*(.+)$", RegexOptions.Compiled);

    private void OnCommandAcknowledged(CommandResult cmd)
    {
        // Detect firmware setting changes ($XX=YY) on successful commands
        if (cmd.Status == "success" && cmd.Command is not null)
            _ = HandleFirmwareSettingChange(cmd.Command);

        if (cmd.Meta?.SourceId == "system" || cmd.Meta?.Silent == true
            || cmd.Meta?.Quiet?.TerminalCommand == true)
            return;

        cmd.DisplayCommand = FormatCommandText(cmd.DisplayCommand ?? cmd.Command);
        cmd.SourceId = cmd.Meta?.SourceId;

        // V1 parity: convert flushed → error with nested error object
        if (cmd.Status == "flushed")
        {
            cmd.Status = "error";
            cmd.Error = new CommandError
            {
                Message = "Command flushed: likely due to connection loss or controller reset",
                Code = "FLUSHED"
            };
        }

        // Enrich error messages with controller-specific descriptions when available
        if (cmd.Status == "error" && cmd.ErrorCode is int errorCode)
        {
            var richMessage = _errorService.GetError(errorCode);
            if (richMessage is not null)
                cmd.ErrorMessage = richMessage;
        }

        // Continuous jog success: send with silentCompletion so UI clears pending
        // state without adding a new terminal line
        if (cmd.Status == "success" && cmd.Meta?.Continuous == true)
        {
            cmd.Meta.SilentCompletion = true;
        }

        _ = _broadcaster.Broadcast("cnc-command-result", cmd, NcSenderJsonContext.Default.CommandResult);
    }

    /// <summary>
    /// When a $XX=YY command succeeds, update firmware cache and broadcast changes.
    /// Matches V1's handleFirmwareAck in cnc-events.js.
    /// </summary>
    private async Task HandleFirmwareSettingChange(string command)
    {
        try
        {
            var match = FirmwareSettingRegex.Match(command);
            if (!match.Success) return;

            var id = match.Groups[1].Value;
            var newValue = match.Groups[2].Value.Trim();

            // Update firmware cache
            var firmware = await _firmwareService.GetCachedAsync();
            if (firmware is null) return;

            var oldValue = firmware.Settings.TryGetValue(id, out var existing) ? existing.Value : null;
            var valueChanged = oldValue != newValue;

            if (existing is not null)
                existing.Value = newValue;
            else
                firmware.Settings[id] = new FirmwareSetting { Id = int.TryParse(id, out var n) ? n : 0, Value = newValue };

            _logger.LogInformation("Updated firmware setting ${Id}={Value}", id, newValue);

            // Persist updated firmware cache
            await _firmwareService.SaveCacheAsync();

            if (!valueChanged) return;

            // $22 → update machineState.homingCycle
            if (id == "22")
            {
                var val = int.TryParse(newValue, out var hc) ? hc : 0;
                _context.State.MachineState.HomingCycle = val;
                _logger.LogInformation("Updated machineState.HomingCycle to {Value} (from $22={Raw})", val, newValue);
                BroadcastStateDelta();
            }

            // $20 → machineState.softLimits, which the classic Grbl jog clamp goes by
            if (id == "20")
                _context.State.MachineState.SoftLimits = newValue != "0";

            // $30/$31/$32/$130/$131/$132 → broadcast firmware-setting-changed for visualizer and spindle presets
            if (id is "30" or "31" or "32" or "130" or "131" or "132")
            {
                _ = _broadcaster.Broadcast("firmware-setting-changed",
                    new WsFirmwareSettingChanged(id, newValue),
                    NcSenderJsonContext.Default.WsFirmwareSettingChanged);
            }

            // $110/$111/$112 → update machineState.maxFeedrate (per-axis)
            if (id is "110" or "111" or "112")
            {
                double? maxX = firmware.Settings.TryGetValue("110", out var s110) && double.TryParse(s110.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : null;
                double? maxY = firmware.Settings.TryGetValue("111", out var s111) && double.TryParse(s111.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var my) ? my : null;
                double? maxZ = firmware.Settings.TryGetValue("112", out var s112z) && double.TryParse(s112z.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mz) ? mz : null;
                var validRates = new[] { maxX, maxY }.Where(v => v is > 0).ToArray();
                if (validRates.Length > 0)
                {
                    _context.State.MachineState.MaxFeedrate = validRates.Min()!.Value;
                    _logger.LogInformation("Updated machineState.MaxFeedrate to {Value}", _context.State.MachineState.MaxFeedrate);
                }
                if (maxX is > 0) _context.State.MachineState.MaxFeedrateX = maxX.Value;
                if (maxY is > 0) _context.State.MachineState.MaxFeedrateY = maxY.Value;
                if (maxZ is > 0) _context.State.MachineState.MaxFeedrateZ = maxZ.Value;
                BroadcastStateDelta();
            }

            // $120/$121/$122 → update machineState.maxAcceleration (per-axis)
            if (id is "120" or "121" or "122")
            {
                double? accX = firmware.Settings.TryGetValue("120", out var s120a) && double.TryParse(s120a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ax) ? ax : null;
                double? accY = firmware.Settings.TryGetValue("121", out var s121a) && double.TryParse(s121a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ay) ? ay : null;
                double? accZ = firmware.Settings.TryGetValue("122", out var s122a) && double.TryParse(s122a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var az) ? az : null;
                if (accX is > 0) _context.State.MachineState.MaxAccelerationX = accX.Value;
                if (accY is > 0) _context.State.MachineState.MaxAccelerationY = accY.Value;
                if (accZ is > 0) _context.State.MachineState.MaxAccelerationZ = accZ.Value;
                BroadcastStateDelta();
            }

            // $130/$131/$132 → update machineState.maxTravel (per-axis)
            if (id is "130" or "131" or "132")
            {
                double? trvX = firmware.Settings.TryGetValue("130", out var s130a) && double.TryParse(s130a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tx) ? tx : null;
                double? trvY = firmware.Settings.TryGetValue("131", out var s131a) && double.TryParse(s131a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ty) ? ty : null;
                double? trvZ = firmware.Settings.TryGetValue("132", out var s132a) && double.TryParse(s132a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tz) ? tz : null;
                if (trvX is > 0) _context.State.MachineState.MaxTravelX = trvX.Value;
                if (trvY is > 0) _context.State.MachineState.MaxTravelY = trvY.Value;
                if (trvZ is > 0) _context.State.MachineState.MaxTravelZ = trvZ.Value;
                BroadcastStateDelta();
            }

            // Check if setting requires restart (halDetails[7] === '1')
            if (existing?.HalDetails is not null && existing.HalDetails.Count > 7 && existing.HalDetails[7] == "1")
            {
                var msg = $"(Setting ${id} changed - Controller restart required for changes to take effect)";
                _ = _broadcaster.Broadcast("cnc-data", msg, NcSenderJsonContext.Default.String);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to handle firmware setting change");
        }
    }

    private void OnDataReceived(string data, string? sourceId)
    {
        // ZERO_KEEP_START T<n> / ZERO_KEEP_END — a tool changer plugin is
        // touching off the outgoing tool first so a Z0 set before any tool
        // length reference survives the change. Shown as a banner while it runs.
        if (data.Contains("ZERO_KEEP_START", StringComparison.OrdinalIgnoreCase))
        {
            var m = ZeroKeepStartRegex().Match(data);
            SetZeroKeepTool(m.Success && int.TryParse(m.Groups[1].Value, out var t) ? Math.Max(t, 0) : 0);
            return;
        }
        if (data.Contains("ZERO_KEEP_END", StringComparison.OrdinalIgnoreCase))
        {
            SetZeroKeepTool(0);
            return;
        }

        // Detect TOOL_CHANGE_START sentinel — prepended to every M6/TLS
        // expansion (see PluginCommandProcessor). Firing on the controller's
        // echo means each M6 in a macro batch flips the flag right when its
        // sub-commands actually start executing, regardless of expansion
        // batching. Idempotent set so multiple starts don't cause churn.
        if (data.Contains("TOOL_CHANGE_START", StringComparison.OrdinalIgnoreCase))
        {
            var state = _context.State;
            if (!state.MachineState.IsToolChanging)
            {
                state.MachineState.IsToolChanging = true;
                _context.UpdateSenderStatus();
                BroadcastStateDelta();
                _logger.LogInformation("Tool change start");
            }
            return;
        }

        // Detect TOOL_CHANGE_COMPLETE sentinel
        if (data.Contains("TOOL_CHANGE_COMPLETE", StringComparison.OrdinalIgnoreCase))
        {
            SetZeroKeepTool(0);
            // Retire one queued change. Until the count reaches zero the
            // projection stays authoritative, because the tool the controller
            // is reporting belongs to an earlier point in the batch.
            _toolProjection.ToolChangeCompleted();

            var state = _context.State;
            if (state.MachineState.IsToolChanging)
            {
                state.MachineState.IsToolChanging = false;
                _context.UpdateSenderStatus();
                BroadcastStateDelta();
                _logger.LogInformation("Tool change complete");
            }
            return;
        }

        // Detect [MSG:NCSENDER_PAUSE: ...] — operator-authored pause dialog.
        if (data.Contains("NCSENDER_PAUSE", StringComparison.OrdinalIgnoreCase))
        {
            var pauseMatch = PauseMessageRegex.Match(data);
            if (pauseMatch.Success)
                _ = HandlePauseMessageAsync(pauseMatch.Groups[1].Value);
        }

        // Detect [MSG:PLUGIN_*:*] — show plugin safety dialog (matches V1 plugin event handler)
        if (data.Contains("PLUGIN_", StringComparison.OrdinalIgnoreCase))
        {
            var pluginMatch = PluginMessageRegex.Match(data);
            if (pluginMatch.Success)
            {
                var normalizedName = pluginMatch.Groups[1].Value;
                var messageCode = pluginMatch.Groups[2].Value;
                _ = HandlePluginMessageAsync(normalizedName, messageCode);
            }
        }

        // A $G reply: the work offset shown from now on is the controller's.
        if (data.StartsWith("[GC:", StringComparison.Ordinal)) _workOffsetAfterReset.Confirmed(WorkOffsetAfterReset.WorkOffsetIn(data));
        // M2/M30: the program's end puts the work offset back to G54 too
        // (unless grblHAL is set not to: the $G then says so).
        else if (WorkOffsetAfterReset.IsProgramEnd(data)
            && _workOffsetAfterReset.Dropped(_context.State.MachineState.Workspace, DateTime.UtcNow, ProgramEndSays))
            _ = RefreshModesAfterResetAsync();

        // (Ahead of the returns below: a restart can come while a "system"
        // or quiet command is in flight, and its $G refresh must still go.)
        // When greeting arrives, store it and broadcast to all connected clients
        // (WebSocket clients may have connected before the greeting was captured)
        if (_controller.ActiveProtocol is not null && _controller.ActiveProtocol.MatchesGreeting(data))
        {
            _context.State.GreetingMessage = data;
            _context.State.DisplayFirmware = _controller.ActiveProtocol.SupportsSettingEnumeration
                || _controller.ActiveProtocol.StaticSettingDefinitions is not null;
            _context.State.DisplayConfig = _controller.ActiveProtocol.SupportsConfigFile;
            _ = _broadcaster.Broadcast("initial-greeting",
                System.Text.Json.JsonSerializer.SerializeToElement(data, NcSenderJsonContext.Default.String));

            // Refresh G-code parser state — soft-reset (0x18) clears modal state
            // (workspace, units, plane, etc.) and the status report doesn't echo
            // them, so the client's workspace dropdown would otherwise stay stale.
            // The offset in use until now, to offer back if the reset dropped it to G54.
            _workOffsetAfterReset.Dropped(_context.State.MachineState.Workspace, DateTime.UtcNow, ResetSays);
            _ = _controller.SendCommandAsync("$G", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
            return;
        }

        if (sourceId == "system")
            return;

        // Controller output for a command whose sender asked for a quiet
        // terminal — e.g. a plugin polling an aux input, where every reply
        // would otherwise scroll the operator's terminal. It still has to
        // reach plugin dialogs: the point is to keep the answer off the
        // operator's screen, not to withhold it from whoever asked. The
        // terminal only listens to cnc-data, so a separate channel splits
        // the two without changing either payload.
        if (_controller.ActiveCommandMeta?.Quiet?.TerminalResponse == true)
        {
            _ = _broadcaster.Broadcast("cnc-data-quiet", data, NcSenderJsonContext.Default.String);
            return;
        }

        _ = _broadcaster.Broadcast("cnc-data", data, NcSenderJsonContext.Default.String);
    }


    /// <summary>
    /// Description of the tool the operator is being asked to fit, or null.
    ///
    /// The number in the message is whatever the controller was told, and that
    /// depends on the setup. With slot-mapping in play the G-code has been
    /// rewritten to address magazine slots, so the number is a slot and the
    /// library entry to match is the one assigned to it (ToolNumber is the
    /// pocket). Without slot-mapping the number is the tool's own id. Try the
    /// slot first, fall back to the id, and return null if neither matches —
    /// an empty slot then reads exactly as it does today.
    /// </summary>
    private async Task<string?> DescribeToolAsync(int number)
    {
        try
        {
            var tools = await _toolService.GetAllAsync();
            // As the tool list numbers it (see PendingToolTloWriteback)
            var match = tools.FirstOrDefault(t => (t.ToolId ?? t.Id) == number);
            var name = match?.Name?.Trim();
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch (Exception ex)
        {
            // A tool-change prompt that cannot be dismissed is far worse than
            // one without a description, so this never propagates.
            _logger.LogDebug(ex, "Could not read tool library for tool-change prompt");
            return null;
        }
    }

    /// <summary>
    /// What the app draws a plugin prompt as a step list from, or null when
    /// the plugin gave no heading: the prompt then keeps its sentence.
    /// </summary>
    internal static Dictionary<string, string>? StepListData(PluginDialogInfo dialog, int? tool, string? toolName,
        int? fromTool = null, string? fromToolName = null)
    {
        if (string.IsNullOrWhiteSpace(dialog.Heading)) return null;

        var toolSaid = tool is int n ? $"T{n}" : "the tool";
        var fromSaid = fromTool is int f ? $"T{f}" : "the current tool";
        var data = new Dictionary<string, string> { ["kind"] = "steps" };
        void Put(string key, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                data[key] = text.Replace("{fromToolNumber}", fromSaid).Replace("{toolNumber}", toolSaid);
        }
        if (fromTool is int ft) data["fromToolId"] = $"T{ft}";
        Put("fromToolName", fromToolName);

        Put("heading", dialog.Heading);
        if (tool is int id) data["toolId"] = $"T{id}";
        Put("toolName", toolName);
        Put("continueTask", dialog.ContinueTask);
        Put("continueNote", dialog.ContinueNote);
        for (var i = 0; i < (dialog.Buttons?.Count ?? 0); i++)
        {
            Put($"step{i}.task", dialog.Buttons![i].Task);
            Put($"step{i}.done", dialog.Buttons[i].Done);
        }
        return data;
    }

    /// <summary>
    /// A plugin sent a message its manifest has no prompt for. If an M0
    /// follows and the machine holds, it would sit there with nothing on
    /// screen: offer a plain Continue / Abort instead. A message without a
    /// pause after it is just information and opens nothing.
    /// </summary>
    private async Task PromptForUnexplainedPauseAsync(string normalizedName, string messageCode)
    {
        try
        {
            static bool Holding(string? s) => s?.StartsWith("Hold", StringComparison.OrdinalIgnoreCase) == true;
            var until = DateTime.UtcNow.AddSeconds(3);
            while (!Holding(_context.State.MachineState.Status) && DateTime.UtcNow < until)
                await Task.Delay(100);
            if (!Holding(_context.State.MachineState.Status)) return;

            var plugin = _pluginManager.ListLoaded().Find(p =>
            {
                var dot = p.Id.LastIndexOf('.');
                var shortId = dot >= 0 ? p.Id[(dot + 1)..] : p.Id;
                return shortId.Equals(normalizedName, StringComparison.OrdinalIgnoreCase);
            });
            var name = string.IsNullOrWhiteSpace(plugin?.Name) ? normalizedName : plugin!.Name;
            _logger.LogWarning("Plugin {Name} paused on {Code}, which has no prompt text; showing a plain Continue/Abort prompt",
                normalizedName, messageCode);

            static string html(string s) => System.Net.WebUtility.HtmlEncode(s);
            var chosen = await _gates.AskAsync(new GateOptions(
                Title: "Paused",
                Message: $"<strong>{html(name)}</strong> paused the machine ({html(messageCode)}). Check the machine, then press Continue to go on or Abort to stop.",
                Variant: "warning",
                Buttons: new List<GateButton> { new("abort", "Abort", "danger"), new("continue", "Continue", "primary", IsDefault: true) },
                Source: $"plugin:{normalizedName}",
                Persist: false,
                Key: $"plugin:{normalizedName}:{messageCode}",
                MessageHtml: true));

            if (chosen == "abort")
                await DispatchGateAbortAsync(new PluginDialogInfo { PluginId = plugin?.Id ?? normalizedName, Title = "Paused" });
            else if (chosen == "continue")
                await DispatchGateContinueAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not prompt for plugin pause {Name}:{Code}", normalizedName, messageCode);
        }
    }

    private async Task HandlePluginMessageAsync(string normalizedName, string messageCode)
    {
        var dialog = _pluginManager.GetPluginMessageDialog(normalizedName, messageCode);
        if (dialog is null)
        {
            _logger.LogDebug("No dialog config for plugin message {Name}:{Code}", normalizedName, messageCode);
            _ = PromptForUnexplainedPauseAsync(normalizedName, messageCode);
            return;
        }

        // Substitute {toolNumber} placeholder — same styling the old HTML modal used.
        int? promptTool = null;
        string? promptToolName = null;
        string? fromToolName = null;
        var codeParts = PluginMessageCode.Split(messageCode);
        // A swap names the tool coming out too: {fromToolNumber}
        if (codeParts.FromTool is int fromNum)
        {
            fromToolName = await DescribeToolAsync(fromNum);
            var fromStyled = $"<strong style=\"color: var(--color-accent);\">T{fromNum}</strong>";
            if (fromToolName is not null)
                fromStyled += $" <strong style=\"color: var(--color-accent);\">({System.Net.WebUtility.HtmlEncode(fromToolName)})</strong>";
            dialog.Message = dialog.Message.Replace("{fromToolNumber}", fromStyled);
        }
        if (codeParts.Tool is int toolNum)
        {
            promptTool = toolNum;
            var isFailure = messageCode.Contains("FAILED_", StringComparison.OrdinalIgnoreCase);
            var styled = isFailure
                ? $"<strong style=\"color: var(--color-accent); font-size: 1.35em;\">T{toolNum}</strong>"
                : $"<strong style=\"color: var(--color-accent);\">T{toolNum}</strong>";
            // With slot mapping the number alone is meaningless to the operator —
            // it is a magazine slot, not the tool number they know from their CAM
            // job. Name the tool when the library knows it.
            var description = await DescribeToolAsync(toolNum);
            promptToolName = description;
            if (description is not null)
                styled += $" <strong style=\"color: var(--color-accent);\">({System.Net.WebUtility.HtmlEncode(description)})</strong>";
            dialog.Message = dialog.Message.Replace("{toolNumber}", styled);
        }
        else
        {
            dialog.Message = dialog.Message.Replace("{toolNumber}", "the tool");
        }

        _logger.LogInformation("Plugin message {Name}:{Code} — opening gate: {Title}",
            normalizedName, messageCode, dialog.Title);

        // Manifest "buttons" array becomes GateSteps (one morphing button in
        // browser, one full-width tap-to-fire button per step on pendant).
        // The Continue button is disabled until every step has fired.
        var extras = dialog.Buttons ?? new List<PluginDialogButton>();
        var steps = extras.Count > 0
            ? extras.Select(b => new GateStep(
                b.Label ?? "",
                b.Label ?? "",
                (IReadOnlyList<string>)(b.Gcode?.ToList() ?? new List<string>()))).ToList()
            : null;

        // An empty continueLabel means the prompt offers Abort only: the plugin
        // has nothing it can safely carry on with (a sensor check that failed
        // its retries). Null keeps the default label.
        var buttons = new List<GateButton> { new("abort", "Abort", "danger") };
        if (dialog.ContinueLabel != "")
            buttons.Add(new("continue", dialog.ContinueLabel ?? "Continue", "primary",
                IsDefault: true,
                RequiresStepsComplete: extras.Count > 0));

        GateStepConfig? stepConfig = steps is null ? null : new GateStepConfig(
            HoldMs: dialog.HoldMs.GetValueOrDefault(1000),
            CountdownSec: dialog.CountdownSec.GetValueOrDefault(5),
            ChainSteps: dialog.ChainSteps.GetValueOrDefault(false));

        // Key ensures duplicate MSG codes (controller re-emit) latch onto the
        // same open gate instead of stacking. Persist so the prompt survives a
        // browser refresh and a server restart.
        // Persist: false — the gate is only meaningful while the controller
        // holds the M0 that this plugin macro paused on. Server restart
        // triggers CncController's soft-reset (line 224 of CncController.cs),
        // which wipes the hold — sending `~` afterwards would be a no-op and
        // the user would think the tool change resumed when it didn't. Page
        // refresh alone is safe: server memory intact, M0 still held, gate:active
        // catches the refreshed client up. Server restart drops the gate; the
        // operator re-triggers the tool change.
        var chosen = await _gates.AskAsync(new GateOptions(
            Title: dialog.Title,
            Message: dialog.Message,
            Variant: "warning",
            Buttons: buttons,
            Source: $"plugin:{normalizedName}",
            Persist: false,
            Key: $"plugin:{normalizedName}:{messageCode}",
            Steps: (IReadOnlyList<GateStep>?)steps,
            StepConfig: stepConfig,
            MessageHtml: true,
            Data: StepListData(dialog, promptTool, promptToolName, codeParts.FromTool, fromToolName)));

        if (chosen == "abort")
            await DispatchGateAbortAsync(dialog);
        else if (chosen == "continue")
            await DispatchGateContinueAsync();
        // null — rehydrated orphan after restart with no live caller — nothing to dispatch.
    }

    // Abort: soft-reset FIRST so any lines still buffered from the interrupted
    // program (M6 macro, TLS routine, etc.) are purged. abortEventGcode would
    // otherwise be discarded by the reset. 200 ms lets grblHAL settle before
    // we send the plugin's post-abort gcode.
    // Pairs with an M0 exactly the way the plugin fault dialogs do: the
    // message opens the gate, the M0 holds the machine, Continue sends ~ to
    // release it. Written as two lines in an event field:
    //
    //     (MSG, NCSENDER_PAUSE: Dust shoe | Fit the dust shoe, then Continue)
    //     M0
    //
    // The text before "|" is the title, after it the body; either may be
    // omitted. It is passed as plain text, not HTML — this is whatever the
    // operator typed, and a stray "<" in "clearance < 5mm" has to read as a
    // character rather than an unclosed tag.
    //
    // g-code comments cannot contain parentheses and grblHAL caps a line at
    // roughly 256 characters, so the text always arrives on one short line.
    // An empty message still opens the gate: the operator asked for a pause,
    // and a pause with no words beats no pause at all.
    /// <summary>
    /// Splits the text of an NCSENDER_PAUSE message into title and body on the
    /// first "|". Either side may be omitted: no separator makes the whole
    /// string the body, an empty half falls back to a default.
    /// </summary>
    internal static (string Title, string Body) ParsePauseMessage(string raw)
    {
        var text = (raw ?? string.Empty).Trim();
        var title = "Paused";
        var body = text;

        var split = text.IndexOf('|');
        if (split >= 0)
        {
            var head = text[..split].Trim();
            body = text[(split + 1)..].Trim();
            if (head.Length > 0) title = head;
        }

        if (body.Length == 0)
            body = "The program is paused. Click Continue when you are ready.";

        return (title, body);
    }

    // The magazine's end cap with a ring pulsing on the wake button (the
    // round one beside the USB port). One self-contained SVG, so it needs no
    // stylesheet where the dialog draws it; 342,584 is the button in the picture.
    private const string WakeButtonPicture =
        "<svg viewBox=\"0 0 880 762\" role=\"img\" aria-label=\"The wake button, the round one beside the USB port\""
        + " style=\"display:block;width:100%;max-width:440px;height:auto;margin:16px auto 0\">"
        + "<image href=\"assets/accessories/rca-wake-button.webp\" width=\"880\" height=\"762\"/>"
        + "<circle cx=\"342\" cy=\"584\" r=\"46\" fill=\"none\" stroke=\"#4096ff\" stroke-width=\"8\">"
        + "<animate attributeName=\"r\" values=\"46;92\" dur=\"1.4s\" repeatCount=\"indefinite\"/>"
        + "<animate attributeName=\"opacity\" values=\"0.9;0\" dur=\"1.4s\" repeatCount=\"indefinite\"/>"
        + "<animate attributeName=\"stroke-width\" values=\"8;3\" dur=\"1.4s\" repeatCount=\"indefinite\"/></circle>"
        + "<circle cx=\"342\" cy=\"584\" r=\"46\" fill=\"none\" stroke=\"#4096ff\" stroke-width=\"7\">"
        + "<animate attributeName=\"opacity\" values=\"1;0.55;1\" dur=\"1.4s\" repeatCount=\"indefinite\"/></circle>"
        + "</svg>";

    private async Task HandlePauseMessageAsync(string raw)
    {
        var (title, body) = ParsePauseMessage(raw);

        _logger.LogInformation("Operator pause from g-code: {Title}", title);

        // A RapidChangeATC Air that did not wake: show where its button is.
        var showWakeButton = title.EndsWith(NcSender.Server.Connection.DongleWait.DidNotWake, StringComparison.OrdinalIgnoreCase);
        if (showWakeButton)
            body = System.Net.WebUtility.HtmlEncode(body) + WakeButtonPicture;

        var chosen = await _gates.AskAsync(new GateOptions(
            Title: title,
            Message: body,
            MessageHtml: showWakeButton,
            Variant: "warning",
            Buttons: new List<GateButton>
            {
                new("abort", "Abort", "danger"),
                new("continue", "Continue", "primary", IsDefault: true)
            },
            Source: "gcode:pause",
            Persist: false,
            Key: "gcode:pause"));

        if (chosen == "abort")
            await SendSoftResetAsync();
        else if (chosen == "continue")
            await DispatchGateContinueAsync();
    }

    private async Task SendSoftResetAsync()
    {
        await _controller.SendCommandAsync("\x18", new CommandOptions
        {
            DisplayCommand = "0x18 (Soft Reset)",
            Meta = new CommandMeta { SourceId = "system", Silent = true }
        });
        await Task.Delay(200);
    }

    // Abort with an abort block (see GateAbortBlock): resume the M0 so the
    // block runs (the plugin's way out, e.g. leaving the rack), then reset as
    // usual, so the rest of the change and a running job are still dropped.
    internal static readonly TimeSpan AbortBlockTimeout = TimeSpan.FromMinutes(5);

    private async Task DispatchGateAbortAsync(PluginDialogInfo dialog)
    {
        try
        {
            if (_controller.TryArmGateAbort(out var blockDone))
            {
                _logger.LogInformation("Gate abort: running the plugin's abort block before the reset");
                // Twice, as Continue does: the second is a no-op if the first resumed.
                foreach (var delay in new[] { 0, 500 })
                {
                    if (delay > 0) await Task.Delay(delay);
                    await _controller.SendCommandAsync("~", new CommandOptions
                    {
                        DisplayCommand = "~ (Cycle Start: abort block)",
                        Meta = new CommandMeta { SourceId = "system", Silent = true }
                    });
                }
                if (await Task.WhenAny(blockDone, Task.Delay(AbortBlockTimeout)) != blockDone)
                    _logger.LogWarning("Abort block did not finish in {Timeout}; resetting anyway", AbortBlockTimeout);
            }

            await SendSoftResetAsync();

            if (!string.IsNullOrWhiteSpace(dialog.AbortEventGcode))
            {
                foreach (var line in dialog.AbortEventGcode.Trim().Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (trimmed.Length == 0) continue;
                    await _controller.SendCommandAsync(trimmed, new CommandOptions
                    {
                        Meta = new CommandMeta { SourceId = "system" }
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gate abort dispatch failed");
        }
    }

    // Continue releases the M0 the dialog is paused on with one `~`. If the
    // door was opened during the pause the controller is in Door, and the
    // first `~` only brings it back to the underlying M0 Hold, so a second
    // one follows 500 ms later. It used to be sent every time: when the
    // program reached its NEXT M0 within those 500 ms (manual tool change,
    // probe -> tool: "unload probe" then "install T1" with no movement in
    // between), the spare `~` released that pause too and the TLS ran on an
    // empty spindle with the "install T1" prompt still on screen.
    private async Task DispatchGateContinueAsync()
    {
        try
        {
            var statusAtContinue = _context.State.MachineState.Status;
            await SendCycleStartAsync();
            if (!IsDoorStatus(statusAtContinue)) return;

            await Task.Delay(500);
            if (NeedsSecondCycleStart(statusAtContinue, _context.State.MachineState.Status))
                await SendCycleStartAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gate continue dispatch failed");
        }
    }

    private Task SendCycleStartAsync() =>
        _controller.SendCommandAsync("~", new CommandOptions
        {
            DisplayCommand = "~ (Cycle Start)",
            Meta = new CommandMeta { SourceId = "system", Silent = true }
        });

    private static bool IsDoorStatus(string? status) =>
        status?.StartsWith("Door", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Whether Continue sends a second cycle start, 500 ms after the first.
    /// Only when the pause had the door state stacked on it, and the machine
    /// is still held: a plain M0 is released by the first one, and a second
    /// would release the program's next M0.
    /// </summary>
    internal static bool NeedsSecondCycleStart(string? statusAtContinue, string? statusNow) =>
        IsDoorStatus(statusAtContinue)
        && (IsDoorStatus(statusNow) || statusNow?.StartsWith("Hold", StringComparison.OrdinalIgnoreCase) == true);

    private void LinkRapidOverrideToFeed(double previousFeed, double feed, double rapid)
    {
        var command = RapidCommandForFeedChange(previousFeed, feed, rapid);
        if (command is null) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await _controller.SendCommandAsync(command, new CommandOptions
                {
                    Meta = new CommandMeta { SourceId = "system" }
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send rapid override for feed override {Feed}%", feed);
            }
        });
    }

    internal static int RapidLevelForFeed(double feedOverride) => feedOverride switch
    {
        > 50 => 100,
        > 25 => 50,
        > 10 => 25,
        _ => 5,
    };

    internal static string RapidOverrideCommand(int level) => level switch
    {
        100 => "\x95",
        50 => "\x96",
        25 => "\x97",
        _ => "\x98",
    };

    internal static string? RapidCommandForFeedChange(double previousFeed, double feed, double rapid)
    {
        if (Math.Abs(feed - previousFeed) < 0.5) return null;
        var level = RapidLevelForFeed(feed);
        return Math.Abs(rapid - level) < 0.5 ? null : RapidOverrideCommand(level);
    }

    // Matches V1's formatCommandText: map known realtime commands, escape control chars
    private static readonly Dictionary<char, string> RealtimeCommandNames = new()
    {
        ['\x18'] = "0x18 (Soft Reset)",
        ['\x85'] = "0x85 (Jog Cancel)",
        ['\x84'] = "0x84 (Safety Door)",
        ['\x87'] = "0x87 (Status Report)",
        ['\x90'] = "0x90 (Feed Rate Override Reset 100%)",
        ['\x91'] = "0x91 (Feed Rate Override +10%)",
        ['\x92'] = "0x92 (Feed Rate Override -10%)",
        ['\x93'] = "0x93 (Feed Rate Override +1%)",
        ['\x94'] = "0x94 (Feed Rate Override -1%)",
        ['\x95'] = "0x95 (Rapid Override Reset 100%)",
        ['\x96'] = "0x96 (Rapid Override 50%)",
        ['\x97'] = "0x97 (Rapid Override 25%)",
        ['\x98'] = "0x98 (Rapid Override 5%)",
        ['\x99'] = "0x99 (Spindle Speed Override Reset 100%)",
        ['\x9A'] = "0x9A (Spindle Speed Override +10%)",
        ['\x9B'] = "0x9B (Spindle Speed Override -10%)",
        ['\x9C'] = "0x9C (Spindle Speed Override +1%)",
        ['\x9D'] = "0x9D (Spindle Speed Override -1%)",
        ['!'] = "! (Feed Hold)",
        ['~'] = "~ (Cycle Start/Resume)"
    };

    private static string? FormatCommandText(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        // Single-char known realtime command
        if (value.Length == 1 && RealtimeCommandNames.TryGetValue(value[0], out var name))
            return name;

        // Escape control characters to hex (preserve newlines)
        var needsEscaping = false;
        foreach (var ch in value)
        {
            if ((ch < 0x20 && ch != '\n') || ch == 0x7F)
            {
                needsEscaping = true;
                break;
            }
        }

        if (!needsEscaping)
            return value;

        var sb = new System.Text.StringBuilder(value.Length * 2);
        foreach (var ch in value)
        {
            if (ch == '\n')
                sb.Append('\n');
            else if (ch < 0x20 || ch == 0x7F)
                sb.Append($"0x{(int)ch:X2}");
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private void OnErrorReceived(CncError error)
    {
        // Enrich error messages with controller-fetched descriptions
        string? pluginMessage = null;
        if (error.Code != "ALARM" && int.TryParse(error.Code, out var errCode))
        {
            var richMessage = _errorService.GetError(errCode);
            if (richMessage is not null)
                error.Message = richMessage;
            pluginMessage = error.Message;
            error.Message += " (Jog any axis to clear error state)";
        }

        // Populate alarm info on machineState so the client can display the alarm overlay
        if (error.Code == "ALARM" && error.AlarmCode is int code)
        {
            _lastAlarmCode = code;
            _alarmFromStartup = false; // raised while connected, not a boot latch
            _context.State.MachineState.AlarmFromStartup = false;

            var description = _alarmService.GetAlarm(code)
                ?? GrblAlarms.GetMessage(code);

            // Enrich the cnc-error with alarm description (V1 parity)
            error.AlarmDescription = description;

            var state = _context.State;
            state.MachineState.AlarmCode = code;
            state.MachineState.AlarmDescription = description;
            state.MachineState.ZeroKeepTool = 0;
            _context.UpdateSenderStatus();
            BroadcastStateDelta();
        }

        _ = _broadcaster.Broadcast("cnc-error", error, NcSenderJsonContext.Default.CncError);
        // Plugins get the description alone, without the hint for the UI
        _errorFeed?.Publish(new CncError
        {
            Code = error.Code, AlarmCode = error.AlarmCode, Message = pluginMessage ?? error.Message,
            AlarmDescription = error.AlarmDescription, Raw = error.Raw, Command = error.Command, SourceId = error.SourceId,
        });
    }

    private static readonly System.Text.RegularExpressions.Regex ZeroKeepStartRegexInstance =
        new(@"ZERO_KEEP_START\s*T\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    private static System.Text.RegularExpressions.Regex ZeroKeepStartRegex() => ZeroKeepStartRegexInstance;

    private void OnAccessoryWaitChanged(string name)
    {
        var state = _context.State;
        if (state.MachineState.AccessoryWait == name) return;
        state.MachineState.AccessoryWait = name;
        BroadcastStateDelta();
    }

    private void SetZeroKeepTool(int tool)
    {
        var state = _context.State;
        if (state.MachineState.ZeroKeepTool == tool) return;
        state.MachineState.ZeroKeepTool = tool;
        BroadcastStateDelta();
        if (tool > 0) _logger.LogInformation("Measuring T{Tool} first to keep Z0", tool);
    }

    private void OnStop()
    {
        var state = _context.State;
        state.MachineState.ZeroKeepTool = 0;
        if (state.MachineState.IsToolChanging)
        {
            state.MachineState.IsToolChanging = false;
        }

        // A soft reset / stop flushes the queue, so any M6 we projected will
        // never run. Fall back to observed state instead of staying stuck on
        // a tool that was never loaded.
        _toolProjection.Reset();

        // The reset puts the parser back to G54: remember the offset in use,
        // and read the modes again (a networked grblHAL may not greet after it).
        if (_workOffsetAfterReset.Dropped(state.MachineState.Workspace, DateTime.UtcNow, ResetSays))
            _ = RefreshModesAfterResetAsync();

        // Update job state if a job is running/paused
        var job = state.JobLoaded;
        if (job is not null && job.Status is "running" or "paused")
        {
            job.Status = "stopped";
            job.JobEndTime = DateTime.UtcNow;

            if (job.JobPauseAt.HasValue)
            {
                job.JobPausedTotalSec += (DateTime.UtcNow - job.JobPauseAt.Value).TotalSeconds;
                job.JobPauseAt = null;
            }
        }

        _context.UpdateSenderStatus();
        BroadcastStateDelta();
    }

    private void OnPause()
    {
        // Update job state if a job is running
        var job = _context.State.JobLoaded;
        if (job is not null && job.Status == "running")
        {
            job.Status = "paused";
            job.JobPauseAt = DateTime.UtcNow;
        }

        _context.UpdateSenderStatus();
        BroadcastStateDelta();
    }

    private void OnResume()
    {
        // Update job state if a job is paused
        var job = _context.State.JobLoaded;
        if (job is not null && job.Status == "paused")
        {
            if (job.JobPauseAt.HasValue)
            {
                job.JobPausedTotalSec += (DateTime.UtcNow - job.JobPauseAt.Value).TotalSeconds;
                job.JobPauseAt = null;
            }
            job.Status = "running";
        }

        _context.UpdateSenderStatus();
        BroadcastStateDelta();
    }

    private void OnUnlock()
    {
        _context.UpdateSenderStatus();
        BroadcastStateDelta();
    }
}
