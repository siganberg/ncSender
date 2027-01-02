using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Native.Array;
using Jint.Native.Object;
using Jint.Runtime.Interop;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Plugins;

public partial class JsPluginEngine : IJsPluginEngine
{
    private readonly ILogger<JsPluginEngine> _logger;
    private readonly PluginDialogDispatcher _dialogs;
    private readonly IGateService _gates;
    private readonly IToolService _toolService;
    private readonly IDongleDeviceService _dongleDevices;
    private readonly NcSender.Server.Tools.IPendingToolTloWriteback _pendingTloWriteback;
    private readonly Dictionary<string, PluginState> _plugins = new();
    private readonly Lock _lock = new();

    private sealed class PluginState
    {
        public required Engine JintEngine { get; init; }
        public JsValue CachedSettings { get; set; } = JsValue.Undefined;
        public int Priority { get; init; }
        public Dictionary<int, Timer> Timers { get; } = new();
        public int NextTimerId;
    }

    private readonly IServerContext _serverContext;
    private readonly IFirmwareService _firmwareService;
    private readonly ICncController _cncController;
    // JobManager already depends on IJsPluginEngine (through the command
    // pipeline), so we can't take an IJobManager constructor dep without
    // a DI cycle. Resolve it lazily on demand from the service provider.
    private readonly IServiceProvider _serviceProvider;

    public JsPluginEngine(ILogger<JsPluginEngine> logger, PluginDialogDispatcher dialogs, IGateService gates, IToolService toolService, IDongleDeviceService dongleDevices, NcSender.Server.Tools.IPendingToolTloWriteback pendingTloWriteback, IServerContext serverContext, IFirmwareService firmwareService, ICncController cncController, IServiceProvider serviceProvider, IToolChangeTracker? toolChangeTracker = null, IControllerErrorFeed? errorFeed = null, PluginOutputRegistry? outputs = null)
    {
        _logger = logger;
        _dialogs = dialogs;
        _gates = gates;
        _toolService = toolService;
        _dongleDevices = dongleDevices;
        _pendingTloWriteback = pendingTloWriteback;
        _serverContext = serverContext;
        _firmwareService = firmwareService;
        _cncController = cncController;
        _serviceProvider = serviceProvider;
        _outputs = outputs ?? new PluginOutputRegistry();

        if (toolChangeTracker is not null)
        {
            toolChangeTracker.Started += e => QueueToolChangeHook("onToolChangeStart", e);
            toolChangeTracker.Ended += e => QueueToolChangeHook("onToolChangeEnd", e);
        }
        if (errorFeed is not null)
            errorFeed.Raised += e =>
            {
                // The job's line as it was when the error came in, not when the hook runs
                var job = _serverContext.State.JobLoaded;
                var running = job?.Status is "running" or "paused";
                var at = new ErrorAt(DateTime.UtcNow, running, running && job!.CurrentLine > 0 ? job.CurrentLine : null, running ? job!.Filename : null);
                QueueHook(() => RunControllerErrorHook(e, at));
            };
    }

    // Tool change hooks run off the controller's read loop (a plugin may be
    // slow, or the plugin lock held by a dialog), one at a time so a plugin
    // always sees a change's start before its end.
    private readonly Lock _hookGate = new();
    private Task _hookChain = Task.CompletedTask;

    private void QueueToolChangeHook(string hook, ToolChangeEvent e) => QueueHook(() => RunToolChangeHook(hook, e));

    private void QueueHook(Action run)
    {
        lock (_hookGate)
            _hookChain = _hookChain.ContinueWith(_ => run(), TaskScheduler.Default);
    }

    internal Task ToolChangeHooksIdle
    {
        get { lock (_hookGate) return _hookChain; }
    }

    internal string? EvaluateForTest(string pluginId, string script)
    {
        lock (_lock)
            return _plugins.TryGetValue(pluginId, out var state) ? state.JintEngine.Evaluate(script).ToString() : null;
    }

    // onToolChangeStart(event, settings) / onToolChangeEnd(event, settings).
    // event: kind ("M6" | "TLS"), tool, previousTool, command, sourceId,
    // jobRunning; on end also outcome ("completed" | "aborted") and, when
    // aborted, reason ("error" | "alarm" | "stopped" | "disconnected").
    private void RunToolChangeHook(string hook, ToolChangeEvent e)
    {
        foreach (var pluginId in GetLoadedPluginIds())
        {
            lock (_lock)
            {
                if (!_plugins.TryGetValue(pluginId, out var state)) continue;
                try
                {
                    var fn = state.JintEngine.GetValue(hook);
                    if (fn.IsUndefined()) continue;
                    var engine = state.JintEngine;
                    var ev = new JsObject(engine);
                    ev.Set("kind", e.Info.Kind);
                    ev.Set("tool", e.Info.Tool);
                    ev.Set("previousTool", e.Info.PreviousTool);
                    ev.Set("command", e.Info.Command);
                    ev.Set("sourceId", e.Info.SourceId is null ? JsValue.Null : new JsString(e.Info.SourceId));
                    ev.Set("jobRunning", e.Info.JobRunning);
                    if (e.Outcome is not null)
                    {
                        ev.Set("outcome", e.Outcome);
                        ev.Set("reason", e.Reason is null ? JsValue.Null : new JsString(e.Reason));
                    }
                    fn.Call(ev, state.CachedSettings);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "JS plugin {PluginId} {Hook} failed", pluginId, hook);
                }
            }
        }
    }

    // onSettingsApplied(settings, info): called whenever a plugin's settings
    // come into effect: when it is loaded (startup, enable, install, update,
    // Save) and when the controller connects (the machine's travel is known
    // from then on). info.reason is "load" or "connected".
    //
    // This is where a plugin publishes what follows from its settings: its
    // keepout zones, roles on an accessory. That used to live in each
    // plugin's settings page and ran only when Save was pressed, so a plugin
    // update that changed it did nothing until the user opened the page and
    // saved again. Everything a plugin does here must be safe to repeat.
    public void NotifySettingsApplied(string reason, string? pluginId = null)
        => QueueHook(() => RunSettingsAppliedHook(reason, pluginId));

    private void RunSettingsAppliedHook(string reason, string? only)
    {
        foreach (var pluginId in only is null ? GetLoadedPluginIds() : [only])
        {
            lock (_lock)
            {
                if (!_plugins.TryGetValue(pluginId, out var state)) continue;
                try
                {
                    var fn = state.JintEngine.GetValue("onSettingsApplied");
                    if (fn.IsUndefined()) continue;
                    var info = new JsObject(state.JintEngine);
                    info.Set("reason", reason);
                    fn.Call(state.CachedSettings, info);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "JS plugin {PluginId} onSettingsApplied failed", pluginId);
                }
            }
        }
    }

    /// <summary>
    /// The machine's travel in machine coordinates: its size from $130/$131,
    /// its direction from the home corner in the settings (the derivation the
    /// app's own views use). Null while either is unknown.
    /// </summary>
    internal static (double MinX, double MaxX, double MinY, double MaxY)? MachineLimits(FirmwareData? firmware, string? homeLocation)
    {
        static double Travel(FirmwareData? fw, string id) =>
            fw?.Settings is not null && fw.Settings.TryGetValue(id, out var s)
            && double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        var sx = Travel(firmware, "130");
        var sy = Travel(firmware, "131");
        if (!(sx > 0) || !(sy > 0)) return null;
        var home = string.IsNullOrEmpty(homeLocation) ? "back-left" : homeLocation;
        var xHomeMax = home is "back-right" or "front-right";
        var yHomeMax = home is "back-left" or "back-right";
        return (xHomeMax ? -sx : 0, xHomeMax ? 0 : sx, yHomeMax ? -sy : 0, yHomeMax ? 0 : sy);
    }

    // onControllerError(event, settings), GitHub #78: once for each error:n
    // and ALARM:n. Read-only: the sender has already handled it.
    // event: type ("error" | "alarm"), code, message, raw, command and
    // sourceId (the command it answered, when known), jobRunning, line and
    // file (the program line running, when a job is), timestamp.
    private readonly record struct ErrorAt(DateTime Time, bool JobRunning, int? Line, string? File);

    private void RunControllerErrorHook(CncError e, ErrorAt at)
    {
        var alarm = e.Code == "ALARM";
        int? code = alarm ? e.AlarmCode : int.TryParse(e.Code, out var n) ? n : null;
        foreach (var pluginId in GetLoadedPluginIds())
        {
            lock (_lock)
            {
                if (!_plugins.TryGetValue(pluginId, out var state)) continue;
                try
                {
                    var fn = state.JintEngine.GetValue("onControllerError");
                    if (fn.IsUndefined()) continue;
                    var engine = state.JintEngine;
                    JsValue Str(string? v) => v is null ? JsValue.Null : new JsString(v);
                    var ev = new JsObject(engine);
                    ev.Set("type", alarm ? "alarm" : "error");
                    ev.Set("code", code is int c ? c : JsValue.Null);
                    ev.Set("message", Str(alarm ? e.AlarmDescription ?? e.Message : e.Message));
                    ev.Set("raw", Str(e.Raw));
                    ev.Set("command", Str(e.Command));
                    ev.Set("sourceId", Str(e.SourceId));
                    ev.Set("jobRunning", at.JobRunning);
                    ev.Set("line", at.Line is int line ? line : JsValue.Null);
                    ev.Set("file", Str(at.File));
                    ev.Set("timestamp", at.Time.ToString("o"));
                    fn.Call(ev, state.CachedSettings);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "JS plugin {PluginId} onControllerError failed", pluginId);
                }
            }
        }
    }

    public void LoadPlugin(string pluginId, string commandsFilePath, Dictionary<string, JsonElement> settings, int priority = 0)
    {
        lock (_lock)
        {
            // Remove existing engine if reloading
            // A reload replaces the engine: stop the old one's timers, or its
            // setInterval callbacks keep running beside the new ones.
            // Its outputs go with it; the new code registers them again.
            _outputs.RemovePlugin(pluginId);
            if (_plugins.Remove(pluginId, out var previous))
            {
                foreach (var t in previous.Timers.Values) t.Dispose();
                previous.Timers.Clear();
            }

            try
            {
                var source = File.ReadAllText(commandsFilePath);

                // Strip ESM export statements — Jint doesn't support ES modules.
                // All functions are already in global scope as declarations.
                source = Regex.Replace(source, @"^export\s*\{[^}]*\}\s*;?\s*$", "", RegexOptions.Multiline);

                var engine = new Engine(options =>
                {
                    // Jint counts every allocation a call makes (garbage included, host
                    // work inside the call too), not memory held: 50 MB failed jobs
                    // when a plugin read a ~10k-line program in one call.
                    options.LimitMemory(100_000_000); // 100 MB
                    // No TimeoutInterval: showDialog blocks the engine thread waiting
                    // for the user, and Jint counts that wall-clock wait against the
                    // budget. The dialog dispatcher has its own 10-min timeout, and
                    // the memory limit catches runaway loops.
                    options.Strict(false);
                });

                // Register the plugin state BEFORE running its module code so that
                // pluginContext.setInterval (called from module-level init) can find
                // its own entry to record timers against. CachedSettings is patched
                // in after buildInitialConfig has run.
                _plugins[pluginId] = new PluginState
                {
                    JintEngine = engine,
                    Priority = priority
                };

                // Inject pluginContext global with helpers (log, showDialog) — must be set
                // before engine.Execute so plugin module-level code can capture it.
                engine.SetValue("pluginContext", BuildPluginContext(engine, pluginId));

                engine.Execute(source);

                // Build sanitized settings via buildInitialConfig(raw)
                // const/arrow functions aren't accessible via GetValue() or Invoke(),
                // so pass raw settings as a temp global and use Evaluate().
                var rawSettings = BuildJsObject(engine, settings);
                engine.SetValue("__rawSettings", rawSettings);
                var cachedSettings = engine.Evaluate("buildInitialConfig(__rawSettings)");
                engine.SetValue("__rawSettings", JsValue.Undefined);
                _plugins[pluginId].CachedSettings = cachedSettings;

                _logger.LogInformation("JS plugin {PluginId} loaded from {Path}", pluginId, commandsFilePath);

                // Startup, enable, install, update and Save all end here.
                NotifySettingsApplied("load", pluginId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load JS plugin {PluginId} from {Path}", pluginId, commandsFilePath);
                _outputs.RemovePlugin(pluginId);
                if (_plugins.Remove(pluginId, out var partial))
                {
                    foreach (var t in partial.Timers.Values) t.Dispose();
                }
                throw;
            }
        }
    }

    public void UnloadPlugin(string pluginId)
    {
        lock (_lock)
        {
            _outputs.RemovePlugin(pluginId);
            if (_plugins.Remove(pluginId, out var state))
            {
                foreach (var t in state.Timers.Values) t.Dispose();
                state.Timers.Clear();
                _logger.LogInformation("JS plugin {PluginId} unloaded", pluginId);
            }
        }
    }

    public bool HasPlugin(string pluginId)
    {
        lock (_lock)
        {
            return _plugins.ContainsKey(pluginId);
        }
    }

    public List<string> GetLoadedPluginIds()
    {
        lock (_lock)
        {
            return _plugins.OrderBy(kv => kv.Value.Priority).Select(kv => kv.Key).ToList();
        }
    }

    public Task<List<ProcessedCommand>> ProcessOnBeforeCommandAsync(
        string pluginId,
        List<ProcessedCommand> commands,
        CommandProcessorContext context,
        List<ToolInfo> tools)
    {
        return Task.Run<List<ProcessedCommand>>(() =>
        {
            lock (_lock)
            {
                if (!_plugins.TryGetValue(pluginId, out var state))
                    return commands;

                try
                {
                    var engine = state.JintEngine;

                    // Build JS-compatible commands array
                    var jsCommands = engine.Intrinsics.Array.Construct(
                        commands.Select(c => (JsValue)BuildCommandObject(engine, c)).ToArray());

                    // Build context object with machineState and tools
                    var jsContext = new JsObject(engine);
                    var jsMachineState = new JsObject(engine);
                    jsMachineState.Set("tool", JsValue.FromObject(engine, context.ProjectedTool ?? context.MachineState.Tool));
                    // Spindle running/spinning-down signal — plugins use this
                    // to gate hazardous commands (e.g. block an unclamp aux
                    // output when the spindle is active). See Pro edition
                    // mirror for full rationale.
                    jsMachineState.Set("spindleActive", JsValue.FromObject(engine, context.MachineState.SpindleActive));
                    // Whether a tool length offset is active right now (G43.1
                    // after a TLS probe; `[_tool_offset=1]`). This is what the
                    // UI calls the Tool Length Reference. pneumaticatc probes
                    // instead of reusing a stored library TLO while it is
                    // missing, since a stored value is only meaningful
                    // relative to a reference that has been established.
                    jsMachineState.Set("toolLengthSet", JsValue.FromObject(engine, context.MachineState.ToolLengthSet));
                    // Z0 was set while no reference existed, and with which tool.
                    // Tool setter routines measure that tool and shift the work
                    // offset by its length so the operator's Z0 survives.
                    jsMachineState.Set("zeroSetWithoutTlr", JsValue.FromObject(engine, context.MachineState.ZeroSetWithoutTlr));
                    jsMachineState.Set("zeroTool", JsValue.FromObject(engine, context.MachineState.ZeroTool));
                    // Absolute machine XYZ from the last status report. Plugins
                    // that need to make routing decisions at gcode-generation
                    // time (e.g., "am I on the loading side of the rack?")
                    // read this instead of trying to sniff runtime state —
                    // grblHAL user-defined named parameters / o-word
                    // conditionals aren't reliably supported on every build.
                    var jsMpos = new JsObject(engine);
                    var mposParts = (context.MachineState.MPos ?? "0,0,0").Split(',');
                    double ParseCoord(int i) =>
                        i < mposParts.Length &&
                        double.TryParse(mposParts[i], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var v)
                            ? v : 0.0;
                    jsMpos.Set("x", JsValue.FromObject(engine, ParseCoord(0)));
                    jsMpos.Set("y", JsValue.FromObject(engine, ParseCoord(1)));
                    jsMpos.Set("z", JsValue.FromObject(engine, ParseCoord(2)));
                    jsMachineState.Set("mpos", jsMpos);
                    jsContext.Set("machineState", jsMachineState);
                    jsContext.Set("lineNumber", JsValue.FromObject(engine, context.LineNumber));
                    jsContext.Set("safeZHeight", JsValue.FromObject(engine, context.SafeZHeight));
                    // What the connected controller can do, so a plugin can leave out
                    // lines it would reject (a rejected line stops the sequence).
                    var jsController = new JsObject(engine);
                    jsController.Set("overrideControl", JsValue.FromObject(engine,
                        _cncController.ActiveProtocol?.SupportsOverrideControl ?? true));
                    jsContext.Set("controller", jsController);
                    // What this ncSender can do for plugins: a plugin checks a flag
                    // instead of an app version (Pro and Community number differently).
                    var jsHost = new JsObject(engine);
                    jsHost.Set("manualSwapPrompt", JsValue.FromObject(engine, true)); // MSG codes ending _<from>_TO_<to>
                    jsContext.Set("host", jsHost);
                    jsContext.Set("sourceId", context.Meta?.SourceId is not null
                        ? JsValue.FromObject(engine, context.Meta.SourceId)
                        : JsValue.Null);
                    // True while a job is actively executing — including the
                    // start-from-line preamble that runs before the file
                    // reader. Set by JobManager.StartAsync/StartJobFromLineAsync
                    // (Status="running") and cleared on complete/stop/error.
                    // Plugins use this to decide whether to inject job-start
                    // side effects that would be wrong in manual contexts.
                    var jobLoaded = _serverContext.State.JobLoaded;
                    // A paused job is still running: reporting it as stopped made
                    // its resume look like a new job start, and the AutoDustBoot retracted.
                    var jobRunning = jobLoaded is not null && jobLoaded.Status is "running" or "paused";
                    jsContext.Set("jobRunning", JsValue.FromObject(engine, jobRunning));
                    // Laser mode (Pro): the laser head is active, so plugins that
                    // drive spindle-side hardware (dust boot, clamps) stand
                    // down. Community never sets laserMode, so this reads false.
                    var settingsForPlugins = _serviceProvider.GetService(typeof(NcSender.Core.Interfaces.ISettingsManager)) as NcSender.Core.Interfaces.ISettingsManager;
                    var laserMode = settingsForPlugins?.GetSetting<bool>("laserMode", false) ?? false;
                    jsContext.Set("laserMode", JsValue.FromObject(engine, laserMode));
                    // Edition marker so cross-edition plugins can gate
                    // Pro-only features (e.g. `$keepout_off` prefix).
                    // Plugins check `context.edition === "pro"`.
                    jsContext.Set("edition", JsValue.FromObject(engine, "community"));

                    // Build tools array
                    var jsTools = engine.Intrinsics.Array.Construct(
                        tools.Select(t =>
                        {
                            var jsTool = new JsObject(engine);
                            jsTool.Set("toolNumber", JsValue.FromObject(engine, t.ToolNumber ?? 0));
                            jsTool.Set("toolId", JsValue.FromObject(engine, t.ToolId ?? t.Id));
                            var jsOffsets = new JsObject(engine);
                            jsOffsets.Set("x", JsValue.FromObject(engine, t.Offsets.X));
                            jsOffsets.Set("y", JsValue.FromObject(engine, t.Offsets.Y));
                            jsOffsets.Set("z", JsValue.FromObject(engine, t.Offsets.Tlo));
                            jsOffsets.Set("tlsZ", JsValue.FromObject(engine, t.Offsets.Z));
                            jsTool.Set("offsets", jsOffsets);
                            return (JsValue)jsTool;
                        }).ToArray());
                    jsContext.Set("tools", jsTools);

                    // Invoke onBeforeCommand(commands, context, settings)
                    var onBeforeCmd = engine.GetValue("onBeforeCommand");
                    // Background-only plugins (e.g. status pushers) never define this;
                    // pass the batch through untouched instead of throwing.
                    if (onBeforeCmd.IsUndefined() || onBeforeCmd.IsNull()) return commands;
                    var result = onBeforeCmd.Call(jsCommands, jsContext, state.CachedSettings);

                    // If the plugin returned a Promise (e.g. async wireless-device wait),
                    // pump Jint's microtask queue until it resolves. No-op for sync returns.
                    result = result.UnwrapIfPromise();

                    return ConvertResultToCommands(result);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "JS plugin {PluginId} onBeforeCommand failed", pluginId);
                    throw new PluginCommandException(pluginId, ex.Message, ex);
                }
            }
        });
    }

    private static ObjectInstance BuildCommandObject(Engine engine, ProcessedCommand cmd)
    {
        var obj = new JsObject(engine);
        obj.Set("command", cmd.Command);
        obj.Set("isOriginal", cmd.IsOriginal);
        obj.Set("displayCommand", cmd.DisplayCommand is not null
            ? JsValue.FromObject(engine, cmd.DisplayCommand)
            : JsValue.Null);

        if (cmd.Meta is not null)
        {
            var meta = new JsObject(engine);
            meta.Set("silent", cmd.Meta.Silent);
            meta.Set("sourceId", cmd.Meta.SourceId is not null
                ? JsValue.FromObject(engine, cmd.Meta.SourceId)
                : JsValue.Null);
            if (cmd.Meta.Quiet is not null)
            {
                var quiet = new JsObject(engine);
                quiet.Set("terminalCommand", cmd.Meta.Quiet.TerminalCommand);
                quiet.Set("terminalResponse", cmd.Meta.Quiet.TerminalResponse);
                quiet.Set("logCommand", cmd.Meta.Quiet.LogCommand);
                quiet.Set("logResponse", cmd.Meta.Quiet.LogResponse);
                meta.Set("quiet", quiet);
            }
            obj.Set("meta", meta);
        }
        else
        {
            obj.Set("meta", JsValue.Null);
        }

        return obj;
    }

    private static JsValue BuildJsObject(Engine engine, Dictionary<string, JsonElement> dict)
    {
        var obj = new JsObject(engine);
        foreach (var (key, value) in dict)
        {
            obj.Set(key, ConvertToJsValue(engine, value));
        }
        return obj;
    }

    private static JsValue ConvertToJsValue(Engine engine, JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => JsValue.FromObject(engine, element.GetString()!),
            JsonValueKind.Number => JsValue.FromObject(engine, element.GetDouble()),
            JsonValueKind.True => JsValue.FromObject(engine, true),
            JsonValueKind.False => JsValue.FromObject(engine, false),
            JsonValueKind.Null or JsonValueKind.Undefined => JsValue.Null,
            JsonValueKind.Object => ConvertJsonObjectToJs(engine, element),
            JsonValueKind.Array => ConvertJsonArrayToJs(engine, element),
            _ => JsValue.Undefined
        };
    }

    private static JsValue ConvertJsonObjectToJs(Engine engine, JsonElement element)
    {
        var obj = new JsObject(engine);
        foreach (var prop in element.EnumerateObject())
        {
            obj.Set(prop.Name, ConvertToJsValue(engine, prop.Value));
        }
        return obj;
    }

    private static JsValue ConvertJsonArrayToJs(Engine engine, JsonElement element)
    {
        var items = element.EnumerateArray()
            .Select(e => ConvertToJsValue(engine, e))
            .ToArray();
        return engine.Intrinsics.Array.Construct(items);
    }

    public void ProcessOnAfterJobEnd(string pluginId)
    {
        lock (_lock)
        {
            if (!_plugins.TryGetValue(pluginId, out var state))
                return;

            try
            {
                var fn = state.JintEngine.GetValue("onAfterJobEnd");
                if (fn.IsUndefined()) return;
                // Pass cached settings so plugins can decide behavior without
                // needing a separate side-channel; matches onBeforeCommand's
                // signature (which also gets settings).
                fn.Call(state.CachedSettings);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "JS plugin {PluginId} onAfterJobEnd failed", pluginId);
            }
        }
    }

    public string ProcessOnGcodeProgramLoad(string pluginId, string content, IReadOnlyDictionary<string, object?> context)
    {
        lock (_lock)
        {
            if (!_plugins.TryGetValue(pluginId, out var state))
                return content;

            try
            {
                var fn = state.JintEngine.GetValue("onGcodeProgramLoad");
                if (fn.IsUndefined()) return content;

                var jsContext = new JsObject(state.JintEngine);
                foreach (var (k, v) in context)
                    jsContext.Set(k, v is null ? JsValue.Null : JsValue.FromObject(state.JintEngine, v));

                var result = fn.Call(JsValue.FromObject(state.JintEngine, content), jsContext, state.CachedSettings);
                return result.IsString() ? result.AsString() : content;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "JS plugin {PluginId} onGcodeProgramLoad failed", pluginId);
                throw;
            }
        }
    }

    // "x,y,z[,a…]" from a status report as { x, y, z }.
    private static JsObject Xyz(Engine engine, string? csv)
    {
        var obj = new JsObject(engine);
        var parts = (csv ?? "").Split(',');
        string[] names = ["x", "y", "z"];
        for (var i = 0; i < names.Length; i++)
        {
            var v = i < parts.Length && double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
            obj.Set(names[i], new JsNumber(v));
        }
        return obj;
    }

    private JsObject BuildPluginContext(Engine engine, string pluginId)
    {
        var ctx = new JsObject(engine);

        ctx.Set("log", new ClrFunction(engine, "log", (_, args) =>
        {
            var parts = args.Select(a => a.IsUndefined() || a.IsNull() ? "" : a.ToString()).ToArray();
            _logger.LogInformation("[plugin:{PluginId}] {Message}", pluginId, string.Join(" ", parts));
            return JsValue.Undefined;
        }));

        ctx.Set("showDialog", new ClrFunction(engine, "showDialog", (_, args) =>
        {
            var title = args.Length > 0 && args[0].IsString() ? args[0].AsString() : "";
            var content = args.Length > 1 && args[1].IsString() ? args[1].AsString() : "";
            var options = args.Length > 2 ? JsValueToDialogOptions(args[2]) : null;

            var response = _dialogs.ShowDialog(pluginId, title, content, options);
            return JsonElementToJsValue(engine, response);
        }));

        // showNotice(title, message, details?) — a popup the operator dismisses,
        // for something the plugin refused (e.g. a drawbar release with the
        // spindle turning). Does not wait: safe from inside onBeforeCommand.
        // details: { Label: value, ... } shown as a small table.
        ctx.Set("showNotice", new ClrFunction(engine, "showNotice", (thisObj, args) =>
        {
            var title = args.Length > 0 && args[0].IsString() ? args[0].AsString() : "";
            var message = args.Length > 1 && args[1].IsString() ? args[1].AsString() : "";
            var details = new List<(string, string)>();
            if (args.Length > 2 && args[2].IsObject())
            {
                var obj = args[2].AsObject();
                foreach (var key in obj.GetOwnPropertyKeys())
                    details.Add((key.ToString(), obj.Get(key).ToString()));
            }
            var broadcaster = _serviceProvider.GetService(typeof(IBroadcaster)) as IBroadcaster;
            if (broadcaster is not null)
                _ = NcSender.Server.Infrastructure.BlockedNotice.ShowAsync(broadcaster, $"notice-{pluginId}", title, message, details);
            return JsValue.Undefined;
        }));

        // askGate({title, message, variant, buttons: [{value, label, style, isDefault}],
        //          persist?, key?, steps?: [{value, label, commands: []}], stepConfig?})
        // Blocks the Jint thread; returns chosen button value (string) or null.
        ctx.Set("askGate", new ClrFunction(engine, "askGate", (_, args) =>
        {
            var options = args.Length > 0 ? JsValueToGateOptions(args[0], pluginId) : null;
            if (options is null) return JsValue.Null;

            try
            {
                var chosen = _gates.AskAsync(options).GetAwaiter().GetResult();
                return chosen is null ? JsValue.Null : (JsValue)chosen;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[plugin:{PluginId}] askGate failed", pluginId);
                return JsValue.Null;
            }
        }));

        ctx.Set("getTools", new ClrFunction(engine, "getTools", (_, _) =>
        {
            try
            {
                var tools = _toolService.GetAllAsync().GetAwaiter().GetResult();
                var arr = engine.Intrinsics.Array.Construct(
                    tools.Select(t =>
                    {
                        var obj = new JsObject(engine);
                        obj.Set("id", JsValue.FromObject(engine, t.Id));
                        obj.Set("toolId", t.ToolId.HasValue ? JsValue.FromObject(engine, t.ToolId.Value) : JsValue.Null);
                        obj.Set("toolNumber", t.ToolNumber.HasValue ? JsValue.FromObject(engine, t.ToolNumber.Value) : JsValue.Null);
                        obj.Set("name", JsValue.FromObject(engine, t.Name));
                        obj.Set("type", JsValue.FromObject(engine, t.Type));
                        obj.Set("diameter", JsValue.FromObject(engine, t.Diameter));
                        return (JsValue)obj;
                    }).ToArray());
                return arr;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.getTools failed for {PluginId}", pluginId);
                return engine.Intrinsics.Array.Construct(Array.Empty<JsValue>());
            }
        }));

        // Generic bridge to "@name" ESP-NOW accessories reachable through the dongle.
        // Additive: existing plugins that never touch ctx.dongle are unaffected.
        var dongle = new JsObject(engine);

        // dongle.send(name, payload) — frame "@name payload" out over the dongle.
        dongle.Set("send", new ClrFunction(engine, "send", (_, args) =>
        {
            var name = args.Length > 0 && args[0].IsString() ? args[0].AsString() : "";
            var payload = args.Length > 1 && args[1].IsString() ? args[1].AsString() : "";
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(payload))
                return JsValue.Undefined;
            _dongleDevices.SendAsync(name.Trim(), payload.Trim());
            return JsValue.Undefined;
        }));

        // dongle.getDevices() — array of {name, connected, lastSeenMs, lastMessage}.
        dongle.Set("getDevices", new ClrFunction(engine, "getDevices", (_, _) =>
        {
            var devices = _dongleDevices.GetDevices();
            var arr = engine.Intrinsics.Array.Construct(
                devices.Select(d =>
                {
                    var obj = new JsObject(engine);
                    obj.Set("name", JsValue.FromObject(engine, d.Name));
                    obj.Set("connected", JsValue.FromObject(engine, d.Connected));
                    obj.Set("lastSeenMs", JsValue.FromObject(engine, d.LastSeenMs));
                    obj.Set("lastMessage", d.LastMessage is null ? JsValue.Null : JsValue.FromObject(engine, d.LastMessage));
                    return (JsValue)obj;
                }).ToArray());
            return arr;
        }));

        // Host understands `(DONGLE_WAIT:name:field=target:tolerance:timeoutSec)`
        // in the command stream; plugins fall back to a fixed G4 without it.
        dongle.Set("supportsWait", JsBoolean.True);

        ctx.Set("dongle", dongle);

        // Tool library APIs — let plugins update tool offsets after a probe.
        //
        // updateToolOffset(toolNumber, { tlo?, x?, y?, z? }) — synchronous
        //   patch of a tool's offsets. Missing keys are left untouched.
        //   Returns true on success, false if no tool with that number
        //   exists in the library.
        ctx.Set("updateToolOffset", new ClrFunction(engine, "updateToolOffset", (_, args) =>
        {
            try
            {
                var toolNumber = args.Length > 0 && args[0].IsNumber() ? (int)args[0].AsNumber() : 0;
                if (toolNumber <= 0) return JsBoolean.False;
                var patch = args.Length > 1 && args[1] is ObjectInstance p ? p : null;
                var tools = _toolService.GetAllAsync().GetAwaiter().GetResult();
                // As the tool list numbers it (see PendingToolTloWriteback)
                var tool = tools.FirstOrDefault(t => (t.ToolId ?? t.Id) == toolNumber);
                if (tool is null) return JsBoolean.False;

                double? Num(string key) =>
                    patch is not null && patch.Get(key) is var v && v.IsNumber() ? v.AsNumber() : null;
                // Offsets only (the tool as tool changes see it may carry its slot
                // as the Tool ID). Null for a plain slot tool: nothing is stored.
                var updated = _toolService.UpdateOffsetsAsync(tool.Id, Num("tlo"), Num("x"), Num("y"), Num("z"))
                    .GetAwaiter().GetResult();
                if (updated is null) return JsBoolean.False;
                tool = updated;
                _logger.LogInformation(
                    "[plugin:{PluginId}] updateToolOffset T{Tool} tlo={Tlo:F4}",
                    pluginId, toolNumber, tool.Offsets.Tlo);
                return JsBoolean.True;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.updateToolOffset failed for {PluginId}", pluginId);
                return JsBoolean.False;
            }
        }));

        // getFirmwareSetting(idOrKey) — return a firmware setting's
        // current value as a number, or null if unknown / not numeric.
        // Accepts "$31", "31", or 31 — plugins commonly want to guard
        // hazardous macros against dangerous $-setting values (e.g.
        // ATC plugins verifying $31 min-RPM stays below their load /
        // unload RPMs). Cached read; no controller round-trip.
        ctx.Set("getFirmwareSetting", new ClrFunction(engine, "getFirmwareSetting", (_, args) =>
        {
            if (args.Length == 0) return JsValue.Null;
            string? key = null;
            if (args[0].IsString()) key = args[0].AsString();
            else if (args[0].IsNumber()) key = ((int)args[0].AsNumber()).ToString();
            if (string.IsNullOrEmpty(key)) return JsValue.Null;
            if (key.StartsWith('$')) key = key[1..];
            try
            {
                var firmware = _firmwareService.GetCachedAsync().GetAwaiter().GetResult();
                if (firmware?.Settings is null) return JsValue.Null;
                if (!firmware.Settings.TryGetValue(key, out var setting)) return JsValue.Null;
                if (string.IsNullOrWhiteSpace(setting.Value)) return JsValue.Null;
                if (!double.TryParse(setting.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var num))
                    return JsValue.Null;
                return JsValue.FromObject(engine, num);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.getFirmwareSetting failed for {PluginId} key {Key}", pluginId, key);
                return JsValue.Null;
            }
        }));

        // getMachineLimits() — { minX, maxX, minY, maxY } in machine
        // coordinates, or null while the controller's travel isn't known.
        ctx.Set("getMachineLimits", new ClrFunction(engine, "getMachineLimits", (_, _) =>
        {
            try
            {
                var settings = _serviceProvider.GetService(typeof(ISettingsManager)) as ISettingsManager;
                var limits = MachineLimits(_firmwareService.GetCachedAsync().GetAwaiter().GetResult(),
                    settings?.GetSetting<string>("homeLocation", "back-left"));
                if (limits is not { } l) return JsValue.Null;
                var obj = new JsObject(engine);
                obj.Set("minX", l.MinX); obj.Set("maxX", l.MaxX);
                obj.Set("minY", l.MinY); obj.Set("maxY", l.MaxY);
                return obj;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.getMachineLimits failed for {PluginId}", pluginId);
                return JsValue.Null;
            }
        }));

        // stopJob() — safety hard-stop: feed hold, wait for the axes to stop, then
        // soft reset, and mark the active job stopped. Mirrors the
        // pendant's job:stop and gate-abort dispatch. Plugins call
        // this from safety checks that decide it's dangerous to
        // continue (e.g. detected firmware misconfiguration). No-op
        // when nothing is running. Fire-and-forget from the plugin's
        // perspective; returns undefined.
        ctx.Set("stopJob", new ClrFunction(engine, "stopJob", (_, _) =>
        {
            try
            {
                // Stop the job's dispatch loop FIRST so no more lines get pumped
                // to the controller while we're tearing down. Otherwise any
                // fallback commands the plugin returned (e.g. an M0 pause) will
                // beat the async feed-hold and leave the machine in Hold.
                var jobManager = _serviceProvider.GetService(typeof(IJobManager)) as IJobManager;
                if (jobManager?.HasActiveJob == true) jobManager.Stop();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Soft Reset only once the axes are at rest (see StopSequence).
                        await NcSender.Server.Job.StopSequence.FeedHoldThenResetAsync(_cncController, 200, $"plugin:{pluginId}");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "pluginContext.stopJob dispatch failed for {PluginId}", pluginId);
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.stopJob failed for {PluginId}", pluginId);
            }
            return JsValue.Undefined;
        }));

        // getServerState() — snapshot of the fields most accessory plugins
        // need to react to (senderStatus, jobStatus). Kept minimal on
        // purpose; extend as consumers ask, not preemptively.
        ctx.Set("getServerState", new ClrFunction(engine, "getServerState", (_, _) =>
        {
            var state = _serverContext.State;
            var obj = new JsObject(engine);
            obj.Set("senderStatus", JsValue.FromObject(engine, state.SenderStatus ?? ""));
            // The tool the controller reports (its T, i.e. the Tool ID), and
            // whether it is connected at all.
            obj.Set("tool", JsValue.FromObject(engine, state.MachineState.Tool));
            obj.Set("connected", JsValue.FromObject(engine, state.MachineState.Connected));
            obj.Set("jobStatus", state.JobLoaded?.Status is string js
                ? JsValue.FromObject(engine, js) : JsValue.Null);
            // Where the machine is and what it's running, as of the last
            // status report (about 10 a second): Idle / Run / Hold…, machine
            // and work-offset positions, the program line executing now,
            // and the overrides.
            var m = state.MachineState;
            obj.Set("machineStatus", JsValue.FromObject(engine, m.Status ?? ""));
            obj.Set("mpos", Xyz(engine, m.MPos));
            obj.Set("wco", Xyz(engine, m.WCO));
            obj.Set("line", JsValue.FromObject(engine, state.JobLoaded?.CurrentLine ?? 0));
            obj.Set("feedRate", JsValue.FromObject(engine, m.FeedRate));
            obj.Set("feedOverride", JsValue.FromObject(engine, m.FeedrateOverride));
            obj.Set("rapidOverride", JsValue.FromObject(engine, m.RapidOverride));
            return obj;
        }));

        // getProgram() — the loaded program as the job sends it:
        // { text, lineSec, stamp }. lineSec[i] is line i + 1's estimated
        // seconds (from $110–$122 and $11), 0 without motion; stamp changes
        // when another program loads. null when nothing is loaded. Reads the
        // file and runs the estimate, so call it once per program, not per tick.
        ctx.Set("getProgram", new ClrFunction(engine, "getProgram", (_, _) =>
        {
            try
            {
                var files = _serviceProvider.GetService(typeof(IGcodeFileService)) as IGcodeFileService;
                var program = files?.GetLoadedProgramAsync().GetAwaiter().GetResult();
                if (program is null) return JsValue.Null;
                var obj = new JsObject(engine);
                obj.Set("text", program.Content);
                obj.Set("lineSec", engine.Intrinsics.Array.Construct(
                    program.LineSec.Select(v => (JsValue)new JsNumber(Math.Round(v, 4))).ToArray()));
                obj.Set("stamp", program.Stamp.Ticks.ToString(CultureInfo.InvariantCulture));
                return obj;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "pluginContext.getProgram failed for {PluginId}", pluginId);
                return JsValue.Null;
            }
        }));

        // sendCommand(command, displayCommand?) — send one line to the
        // controller, outside any command batch (e.g. M61 Q0 from a sensor
        // watch). Does not wait; shown in the terminal like any other line.
        // sendCommand(command, displayCommand, callback) reads instead: the
        // line stays off the terminal and callback({ ok, lines }) gets what
        // the controller answered, e.g. "$N".
        ctx.Set("sendCommand", new ClrFunction(engine, "sendCommand", (_thisObj, args) =>
        {
            var command = args.Length > 0 && args[0].IsString() ? args[0].AsString().Trim() : "";
            if (command.Length == 0) return JsValue.Undefined;
            var display = args.Length > 1 && args[1].IsString() ? args[1].AsString() : command;
            if (args.Length > 2 && args[2] is ObjectInstance onReply)
            {
                _ = Task.Run(() => QueryControllerAsync(engine, pluginId, command, onReply));
                return JsValue.Undefined;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await _cncController.SendCommandAsync(command, new NcSender.Core.Models.CommandOptions
                    {
                        DisplayCommand = display,
                        Meta = new NcSender.Core.Models.CommandMeta { SourceId = $"plugin:{pluginId}" }
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "pluginContext.sendCommand failed for {PluginId}: {Command}", pluginId, command);
                }
            });
            return JsValue.Undefined;
        }));

        // showDialogAsync(title, content, options, callback) — showDialog
        // without the wait: returns the dialog id, and callback(response)
        // runs (under the engine lock) once the operator answers. For timers
        // and other background work, where showDialog would hold the plugin
        // lock and stall every command until it is answered.
        // closeDialog(id) — take it down on every client, no callback.
        ctx.Set("showDialogAsync", new ClrFunction(engine, "showDialogAsync", (_, args) =>
        {
            var title = args.Length > 0 && args[0].IsString() ? args[0].AsString() : "";
            var content = args.Length > 1 && args[1].IsString() ? args[1].AsString() : "";
            var options = args.Length > 2 ? JsValueToDialogOptions(args[2]) : null;
            var callback = args.Length > 3 && args[3] is ObjectInstance fn ? (JsValue)fn : null;
            var dialogId = _dialogs.ShowDialogAsync(pluginId, title, content, options, response =>
            {
                if (callback is null) return;
                lock (_lock)
                {
                    // Reloaded or unloaded since: this engine is gone.
                    if (!_plugins.TryGetValue(pluginId, out var s) || !ReferenceEquals(s.JintEngine, engine)) return;
                    try { callback.Call(JsonElementToJsValue(engine, response)); }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "plugin {PluginId} showDialogAsync callback threw", pluginId);
                    }
                }
            });
            return new JsString(dialogId);
        }));

        ctx.Set("closeDialog", new ClrFunction(engine, "closeDialog", (_, args) =>
        {
            if (args.Length > 0 && args[0].IsString()) _dialogs.Close(args[0].AsString());
            return JsValue.Undefined;
        }));

        // setInterval(fn, ms) / clearInterval(id) — background timer for
        // plugins that need a heartbeat (e.g. status keepalive to an ESP-NOW
        // accessory). Callback runs under the engine lock, so it can safely
        // touch Jint state. Timers are disposed on plugin unload.
        ctx.Set("setInterval", new ClrFunction(engine, "setInterval", (_, args) =>
        {
            if (args.Length < 2 || args[0] is not ObjectInstance fn || !args[1].IsNumber())
                return JsValue.FromObject(engine, 0);
            var period = TimeSpan.FromMilliseconds(Math.Max(50, args[1].AsNumber()));
            int id;
            Timer timer = null!;
            lock (_lock)
            {
                if (!_plugins.TryGetValue(pluginId, out var state))
                    return JsValue.FromObject(engine, 0);
                id = ++state.NextTimerId;
                timer = new Timer(_ =>
                {
                    // A tick that finds the lock taken is dropped, never queued:
                    // a plugin waiting on a dialog holds the lock for as long as
                    // the operator takes, and ticks waiting behind it would each
                    // keep a pool thread until the server has none left to answer
                    // the dialog with.
                    if (!_lock.TryEnter()) return;
                    try
                    {
                        // Same engine only: timer ids restart at 1 after a reload.
                        if (!_plugins.TryGetValue(pluginId, out var s) || !ReferenceEquals(s.JintEngine, engine) || !s.Timers.ContainsKey(id))
                            return;
                        try { ((JsValue)fn).Call(); }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "plugin {PluginId} setInterval callback threw", pluginId);
                        }
                    }
                    finally { _lock.Exit(); }
                }, null, period, period);
                state.Timers[id] = timer;
            }
            return JsValue.FromObject(engine, id);
        }));

        ctx.Set("clearInterval", new ClrFunction(engine, "clearInterval", (_, args) =>
        {
            if (args.Length < 1 || !args[0].IsNumber()) return JsValue.Undefined;
            var id = (int)args[0].AsNumber();
            lock (_lock)
            {
                if (_plugins.TryGetValue(pluginId, out var state) && state.Timers.Remove(id, out var t))
                    t.Dispose();
            }
            return JsValue.Undefined;
        }));

        // armTlsWriteback(toolNumber) — arm a one-shot writeback: the NEXT
        // [TLO:value] response from the controller will be saved into the
        // matching tool's Offsets.Tlo in the library. Idempotent per tool.
        // Plugins call this from onBeforeCommand right before emitting a
        // TLS probe routine that the tool doesn't yet have a stored TLO
        // for; the writeback then happens automatically once the probe
        // completes and the controller replies with [TLO:xxx].
        ctx.Set("armTlsWriteback", new ClrFunction(engine, "armTlsWriteback", (_, args) =>
        {
            var toolNumber = args.Length > 0 && args[0].IsNumber() ? (int)args[0].AsNumber() : 0;
            _pendingTloWriteback.Arm(toolNumber);
            return JsValue.Undefined;
        }));

        AddHostApi(ctx, engine, pluginId);

        return ctx;
    }

    private async Task QueryControllerAsync(Engine engine, string pluginId, string command, JsValue onReply)
    {
        var lines = new List<string>();
        void OnData(string data, string? _) { lock (lines) lines.Add(data); }
        var ok = false;
        _cncController.DataReceived += OnData;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var result = await _cncController.SendCommandAsync(command, new NcSender.Core.Models.CommandOptions
            {
                Meta = new NcSender.Core.Models.CommandMeta { SourceId = "system", Silent = true }
            }, cts.Token);
            ok = result.Status == "success";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "pluginContext.sendCommand got no answer for {PluginId}: {Command}", pluginId, command);
        }
        finally { _cncController.DataReceived -= OnData; }

        string[] answer;
        lock (lines) answer = [.. lines];
        lock (_lock)
        {
            // Reloaded or unloaded since: this engine is gone.
            if (!_plugins.TryGetValue(pluginId, out var s) || !ReferenceEquals(s.JintEngine, engine)) return;
            try
            {
                var reply = new JsObject(engine);
                reply.Set("ok", ok ? JsBoolean.True : JsBoolean.False);
                reply.Set("lines", engine.Intrinsics.Array.Construct(answer.Select(l => (JsValue)new JsString(l)).ToArray()));
                onReply.Call(reply);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "plugin {PluginId} sendCommand callback threw", pluginId);
            }
        }
    }

    private static GateOptions? JsValueToGateOptions(JsValue v, string pluginId)
    {
        if (v.IsUndefined() || v.IsNull() || v is not ObjectInstance obj) return null;

        var title = obj.Get("title");
        if (!title.IsString()) return null;

        string? message = obj.Get("message") is { } m && m.IsString() ? m.AsString() : null;
        var variant = obj.Get("variant") is { } vp && vp.IsString() ? vp.AsString() : "info";

        List<GateButton>? buttons = null;
        if (obj.Get("buttons") is ArrayInstance btnArr)
        {
            var length = (int)btnArr.Get("length").AsNumber();
            buttons = new List<GateButton>(length);
            for (var i = 0; i < length; i++)
            {
                if (btnArr[i] is not ObjectInstance btn) continue;
                var val = btn.Get("value");
                var label = btn.Get("label");
                if (!val.IsString() || !label.IsString()) continue;
                var style = btn.Get("style") is { } sp && sp.IsString() ? sp.AsString() : "secondary";
                var isDefault = btn.Get("isDefault") is { } dp && dp.IsBoolean() && dp.AsBoolean();
                var requiresSteps = btn.Get("requiresStepsComplete") is { } rp && rp.IsBoolean() && rp.AsBoolean();
                buttons.Add(new GateButton(val.AsString(), label.AsString(), style, isDefault, requiresSteps));
            }
        }

        List<GateStep>? steps = null;
        if (obj.Get("steps") is ArrayInstance stepArr)
        {
            var length = (int)stepArr.Get("length").AsNumber();
            steps = new List<GateStep>(length);
            for (var i = 0; i < length; i++)
            {
                if (stepArr[i] is not ObjectInstance st) continue;
                var val = st.Get("value");
                var label = st.Get("label");
                if (!val.IsString() || !label.IsString()) continue;
                var cmds = new List<string>();
                if (st.Get("commands") is ArrayInstance cArr)
                {
                    var cLen = (int)cArr.Get("length").AsNumber();
                    for (var j = 0; j < cLen; j++)
                    {
                        var c = cArr[j];
                        if (c.IsString()) cmds.Add(c.AsString());
                    }
                }
                steps.Add(new GateStep(val.AsString(), label.AsString(), cmds));
            }
        }

        GateStepConfig? stepConfig = null;
        if (obj.Get("stepConfig") is ObjectInstance sc)
        {
            var holdMs = sc.Get("holdMs") is { } h && h.IsNumber() ? (int)h.AsNumber() : 1000;
            var countdown = sc.Get("countdownSec") is { } cd && cd.IsNumber() ? (int)cd.AsNumber() : 5;
            var chain = sc.Get("chainSteps") is { } ch && ch.IsBoolean() && ch.AsBoolean();
            stepConfig = new GateStepConfig(holdMs, countdown, chain);
        }

        var persist = obj.Get("persist") is { } pp && pp.IsBoolean() && pp.AsBoolean();
        var key = obj.Get("key") is { } kp && kp.IsString() ? kp.AsString() : null;
        var messageHtml = obj.Get("messageHtml") is { } mh && mh.IsBoolean() && mh.AsBoolean();

        // Optional icon name for the dialog ("hand", "home", "warning", "info",
        // "success"); the client falls back to one that matches the variant.
        string? icon = obj.Get("icon") is { } ip && ip.IsString() ? ip.AsString() : null;
        return new GateOptions(
            title.AsString(), message, variant, buttons, $"plugin:{pluginId}",
            persist, key, steps, stepConfig, messageHtml, icon);
    }

    private static WsDialogOptions? JsValueToDialogOptions(JsValue v)
    {
        if (v.IsUndefined() || v.IsNull() || v is not ObjectInstance obj) return null;
        string? size = null;
        bool? closable = null;
        var sizeProp = obj.Get("size");
        if (sizeProp.IsString()) size = sizeProp.AsString();
        var closableProp = obj.Get("closable");
        if (closableProp.IsBoolean()) closable = closableProp.AsBoolean();
        return new WsDialogOptions(size, closable);
    }

    private static JsValue JsonElementToJsValue(Engine engine, JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => JsValue.FromObject(engine, element.GetString()!),
            JsonValueKind.Number => JsValue.FromObject(engine, element.GetDouble()),
            JsonValueKind.True => JsValue.FromObject(engine, true),
            JsonValueKind.False => JsValue.FromObject(engine, false),
            JsonValueKind.Null or JsonValueKind.Undefined => JsValue.Null,
            JsonValueKind.Object => JsonObjectElementToJs(engine, element),
            JsonValueKind.Array => JsonArrayElementToJs(engine, element),
            _ => JsValue.Undefined
        };
    }

    private static JsValue JsonObjectElementToJs(Engine engine, JsonElement element)
    {
        var obj = new JsObject(engine);
        foreach (var prop in element.EnumerateObject())
            obj.Set(prop.Name, JsonElementToJsValue(engine, prop.Value));
        return obj;
    }

    private static JsValue JsonArrayElementToJs(Engine engine, JsonElement element)
    {
        var items = element.EnumerateArray().Select(e => JsonElementToJsValue(engine, e)).ToArray();
        return engine.Intrinsics.Array.Construct(items);
    }

    private static List<ProcessedCommand> ConvertResultToCommands(JsValue result)
    {
        var commands = new List<ProcessedCommand>();

        if (result is not ArrayInstance arr)
            return commands;

        var length = (int)arr.Get("length").AsNumber();
        for (var i = 0; i < length; i++)
        {
            var item = arr[i];
            if (item is not ObjectInstance obj)
                continue;

            var isOriginal = obj.Get("isOriginal");
            var cmd = new ProcessedCommand
            {
                Command = obj.Get("command").AsString(),
                IsOriginal = isOriginal.IsBoolean() ? isOriginal.AsBoolean() : false
            };

            var displayCommand = obj.Get("displayCommand");
            if (!displayCommand.IsNull() && !displayCommand.IsUndefined())
                cmd.DisplayCommand = displayCommand.AsString();

            var meta = obj.Get("meta");
            if (meta is ObjectInstance metaObj)
            {
                cmd.Meta = new CommandMeta();
                var silent = metaObj.Get("silent");
                if (!silent.IsUndefined())
                    cmd.Meta.Silent = silent.AsBoolean();

                var sourceId = metaObj.Get("sourceId");
                if (!sourceId.IsNull() && !sourceId.IsUndefined())
                    cmd.Meta.SourceId = sourceId.AsString();

                // Per-command noise control, same shape as the HTTP/WS meta:
                // meta.quiet = { terminalCommand, terminalResponse,
                //                logCommand, logResponse }. Absent = shown+logged.
                if (metaObj.Get("quiet") is ObjectInstance quietObj)
                {
                    bool Flag(string name)
                    {
                        var v = quietObj.Get(name);
                        return !v.IsUndefined() && !v.IsNull() && v.AsBoolean();
                    }

                    var quiet = new CommandQuiet
                    {
                        TerminalCommand = Flag("terminalCommand"),
                        TerminalResponse = Flag("terminalResponse"),
                        LogCommand = Flag("logCommand"),
                        LogResponse = Flag("logResponse")
                    };
                    if (quiet.TerminalCommand || quiet.TerminalResponse
                        || quiet.LogCommand || quiet.LogResponse)
                        cmd.Meta.Quiet = quiet;
                }
            }

            commands.Add(cmd);
        }

        return commands;
    }
}
