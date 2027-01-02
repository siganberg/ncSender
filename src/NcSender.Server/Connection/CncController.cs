using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using NcSender.Core.Constants;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Core.Utils;

namespace NcSender.Server.Connection;

public partial class CncController : ICncController
{
    [GeneratedRegex(@"G10\s+L(2|20)\b", RegexOptions.IgnoreCase)]
    private static partial Regex G10WcoPattern();

    // A line that writes a Z work offset: G10 L2/L20 or G92 (not G92.1-.3)
    // carrying a Z word. Matched on the line with comments stripped.
    [GeneratedRegex(@"((?<![\d.])G0*10\s*L\s*(2|20)(?!\d)|(?<![\d.])G92(?![.\d])).*Z\s*[-+\d.\[#]", RegexOptions.IgnoreCase)]
    private static partial Regex ZOffsetWritePattern();

    [GeneratedRegex(@"\([^)]*\)|;.*$")]
    private static partial Regex GcodeCommentPattern();

    /// <summary>True when the line writes a Z work offset (G10 L2/L20 or G92 with a Z word).</summary>
    /// <summary>
    /// Records a Z work offset written while no Tool Length Reference exists,
    /// together with the tool in the spindle, so the next tool setter run can
    /// keep that Z0 instead of shifting it by the tool's length. With no tool
    /// loaded there is nothing to measure: that Z0 cannot be kept (the tool
    /// changers used to probe the empty spindle) and it replaces any earlier
    /// one. Returns whether the state changed.
    /// </summary>
    internal static bool NoteZeroWithoutTlr(MachineState status)
    {
        var keep = status.Tool > 0;
        var zeroTool = keep ? status.Tool : 0;
        if (status.ZeroSetWithoutTlr == keep && status.ZeroTool == zeroTool) return false;
        status.ZeroSetWithoutTlr = keep;
        status.ZeroTool = zeroTool;
        return true;
    }

    internal static bool WritesZWorkOffset(string line) =>
        !string.IsNullOrWhiteSpace(line) && ZOffsetWritePattern().IsMatch(GcodeCommentPattern().Replace(line, ""));

    [GeneratedRegex(@"M64\s*P(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex M64Pattern();

    [GeneratedRegex(@"M65\s*P(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex M65Pattern();

    private readonly ILogger<CncController> _logger;
    private readonly ISettingsManager _settings;
    private readonly IProtocolHandler[] _protocolHandlers;

    private IConnectionTransport? _transport;
    private IProtocolHandler? _activeProtocol;
    // Set for controllers that can't run lines as written (classic Grbl).
    private IGcodeTranslator? _translator;
    // grblHAL with $13=1 reports in inches; converted to mm as lines come in.
    private NcSender.Server.Protocols.GrblHal.GrblHalInchReports? _inchReports;
    // Completed by the next status report (see TranslationResult.Sync "?").
    private TaskCompletionSource? _statusWaiter;
    private PeriodicTimer? _pollTimer;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;

    // Command queue
    private Channel<CommandEntry>? _commandChannel;
    private CancellationTokenSource? _queueCts;
    private Task? _queueConsumerTask;
    private CommandEntry? _activeCommand;
    private readonly object _activeLock = new();
    private readonly ConcurrentDictionary<string, CommandEntry> _pendingCommands = new();
    private string? _lastJogDirection;
    // Jog cancels (0x85) sent so far. A jog still waiting in the queue when
    // one goes out was cancelled before it was written, so it is dropped:
    // written afterwards it would run with nothing left to stop it.
    private int _jogCancels;
    // Keeps a jog's check-and-write and a cancel's count-and-write apart.
    private readonly SemaphoreSlim _jogWriteGate = new(1, 1);
    private volatile string? _queuedUnits;

    // Raw mode (for Ymodem etc.) — suspends line-based parsing
    private volatile bool _rawMode;

    // Connection state
    private bool _isVerifying;
    private bool _hasReceivedFirstStatus;
    private bool _hasReceivedGreeting;
    // Any line at all since the port opened.
    private volatile bool _heardSinceOpen;
    internal const int SilentPortResendMs = 1000;
    private string? _greetingMessage;
    private CancellationTokenSource? _verificationCts;
    private string? _rawStatusData;
    private string? _pendingFullStatusSourceId;
    private MachineState _lastStatus = new();

    // Throttling
    #pragma warning disable CS0414
    private long _lastConnectionErrorLog;
    #pragma warning restore CS0414
    private long _lastDisconnectLog;
    private long _lastConnectionOpenLog;
    private const long ConnectionErrorThrottleMs = 30000;

    // Commands to skip in command-sent logs (noisy/system)
    private static readonly HashSet<string> LogSkipCommands = new(StringComparer.OrdinalIgnoreCase) { "?", "$PINSTATE" };

    // Watched fields for change detection
    private static readonly string[] WatchedStatusFields =
    [
        "Status", "Homed", "Workspace", "Tool", "ToolLengthSet", "ZeroSetWithoutTlr",
        "SpindleActive", "FloodCoolant", "MistCoolant",
        "FeedrateOverride", "RapidOverride", "ActiveProbe", "Pn"
    ];

    // Relevant fields for determining if a status report has changes worth emitting
    private static readonly string[] RelevantFields =
    [
        "ActiveProbe", "Status", "FeedRate", "SpindleRpmTarget", "SpindleRpmActual",
        "FeedrateOverride", "RapidOverride", "SpindleOverride",
        "Tool", "ToolLengthSet", "ZeroSetWithoutTlr", "Homed", "Pn",
        "SpindleActive", "FloodCoolant", "MistCoolant", "Workspace"
    ];

    private volatile bool _isConnecting;
    internal static TimeSpan TransportOpenTimeout = TimeSpan.FromSeconds(15);
    public bool IsConnected { get; private set; }
    public bool IsTransportOpen => _transport is not null;
    public string ConnectionStatus { get; private set; } = "disconnected";
    public MachineState LastStatus => _lastStatus;
    public string? RawStatusData => _rawStatusData;
    public string? GreetingMessage => _greetingMessage;
    public string? QueuedUnits => _queuedUnits;

    public IConnectionTransport? Transport => _transport;
    public IProtocolHandler? ActiveProtocol => _activeProtocol;

    // Snapshot of WCO taken at G10 L2/L20 detection. ParseWorkOffset
    // uses it to distinguish "WCO still stale, apply the workspace-
    // offset delta" from "WCO already updated by an auto status report
    // that beat the $# response, don't apply the delta again." The
    // existing wcoAlreadyCorrect string-compare fails when WCO and G54
    // differ (TLO or G92 nonzero on any axis) and double-applies the
    // delta, producing a wrong intermediate WCO in the next broadcast.
    private string? _wcoBeforeG10Refresh;

    // A $# owed after a G10 on a controller that only answers it when idle
    // (classic Grbl); sent by the first Idle status report.
    private volatile bool _offsetReadOwed;

    public event Action<string, bool>? ConnectionStatusChanged;
    public event Action<MachineState>? StatusReportReceived;
    public event Action<CommandResult>? CommandQueued;
    public event Action<CommandResult>? CommandAcknowledged;
    public event Action<string, string?>? DataReceived;
    public event Action<CncError>? ErrorReceived;
    public event Action? StopReceived;
    public event Action? PauseReceived;
    public event Action? ResumeReceived;
    public event Action? UnlockReceived;

    private readonly IDongleDeviceService? _dongleDevices;
    private readonly NcSender.Server.Plugins.PluginOutputRegistry? _pluginOutputs;

    public CncController(ILogger<CncController> logger, ISettingsManager settings, IEnumerable<IProtocolHandler> protocolHandlers, IDongleDeviceService dongleDevices, NcSender.Server.Plugins.PluginOutputRegistry? pluginOutputs = null)
    {
        _pluginOutputs = pluginOutputs;
        _logger = logger;
        _settings = settings;
        _protocolHandlers = protocolHandlers.ToArray();
        _dongleDevices = dongleDevices;
    }

    public async Task ConnectAsync(ConnectionSettings settings, CancellationToken ct = default)
    {
        if (IsConnected || _isConnecting || _transport is not null)
        {
            _logger.LogInformation("Already connected or connecting to CNC controller");
            return;
        }

        _isConnecting = true;
        try
        {
            var type = settings.Type.ToLowerInvariant();
            EmitConnectionStatus("connecting", false);

            IConnectionTransport transport = type switch
            {
                "usb" => new SerialTransport(settings.UsbPort, settings.BaudRate),
                "ethernet" when settings.Protocol.Equals("websocket", StringComparison.OrdinalIgnoreCase)
                    => new WebSocketTransport(settings.Ip, settings.Port),
                "ethernet" => new TcpTransport(settings.Ip, settings.Port),
                _ => throw new ArgumentException($"Unsupported connection type: {type}")
            };

            transport.LineReceived += HandleIncomingData;
            transport.ConnectionLost += OnConnectionLost;

            // A network controller greets as the connection opens, before the
            // open call returns, and not again after the soft reset below.
            _hasReceivedGreeting = false;
            _greetingMessage = null;
            _activeProtocol = null;
            _translator = null;
            _inchReports = null;
            _transport = transport;

            try
            {
                // Opening a serial port is synchronous and can block for good
                // on a USB device whose firmware has hung. Without a bound,
                // _isConnecting stayed set and every later connect was refused
                // until ncSender restarted.
                var open = Task.Run(() => transport.ConnectAsync(ct), ct);
                if (await Task.WhenAny(open, Task.Delay(TransportOpenTimeout, ct)) != open)
                    throw new TimeoutException($"Opening the connection did not finish within {TransportOpenTimeout.TotalSeconds:0} s");
                await open;
            }
            catch (Exception ex)
            {
                transport.LineReceived -= HandleIncomingData;
                transport.ConnectionLost -= OnConnectionLost;
                if (_transport == transport) _transport = null;
                StopPolling();
                // A transport stuck in its open call can block its dispose too.
                _ = transport.DisposeAsync().AsTask().ContinueWith(_ => { }, TaskScheduler.Default);
                HandleConnectionError(ex);
                throw;
            }

            // Disconnected while opening.
            if (_transport != transport)
                return;

            OnConnectionEstablished(type);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    public void Disconnect()
    {
        _logger.LogInformation("Disconnecting CNC controller");
        StopPolling();
        FlushQueue("disconnect");


        var transport = _transport;
        _transport = null;

        if (transport is not null)
        {
            transport.LineReceived -= HandleIncomingData;
            transport.ConnectionLost -= OnConnectionLost;
            _ = transport.DisposeAsync();
        }

        StopQueueConsumer();

        IsConnected = false;
        ConnectionStatus = "disconnected";
        _isVerifying = false;
        _hasReceivedFirstStatus = false;
        _hasReceivedGreeting = false;
        _greetingMessage = null;
        _activeProtocol = null;
        _translator = null;
            _inchReports = null;
        EmitConnectionStatus("disconnected", false);
    }

    private void OnConnectionEstablished(string type)
    {
        _heardSinceOpen = false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now - _lastConnectionOpenLog > ConnectionErrorThrottleMs)
        {
            _logger.LogInformation("CNC controller connection opened via {Type}, verifying controller readiness...", type);
            _lastConnectionOpenLog = now;
        }

        _lastConnectionErrorLog = 0;
        _lastDisconnectLog = 0;
        _isVerifying = true;
        _hasReceivedFirstStatus = false;

        EmitConnectionStatus("verifying", false);

        StartQueueConsumer();
        _logger.LogInformation("Queue consumer started, sending soft-reset...");

        // Send soft-reset — the controller will respond with its greeting,
        // which determines the protocol handler. Polling starts after greeting.
        _ = SendCommandAsync("\x18", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } })
            .ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    var msg = t.Exception?.InnerException?.Message ?? t.Exception?.Message ?? "unknown error";
                    _logger.LogWarning("Soft-reset send failed: {Error}", msg);
                }
                else
                    _logger.LogInformation("Soft-reset sent, waiting for greeting...");
            });

        // Start verification timeout — disconnect if no greeting received.
        // 15s covers FluidNC's slow boot (config dump + WiFi STA connect +
        // mDNS) which routinely exceeds 5s before the canonical Grbl
        // greeting line is emitted. grblHAL is sub-second so this is safe.
        _verificationCts?.Cancel();
        _verificationCts = new CancellationTokenSource();
        var cts = _verificationCts;
        _ = Task.Run(async () =>
        {
            try
            {
                // A controller on native USB can drop its greeting when the
                // soft-reset lands in the first milliseconds after the port
                // opens (grblHAL on a Teensy only writes to a host that has
                // held DTR for 15 ms). It then stays silent for good, so a
                // port that has said nothing gets the soft-reset once more.
                await Task.Delay(SilentPortResendMs, cts.Token);
                if (_isVerifying && !_hasReceivedGreeting && !_heardSinceOpen)
                {
                    _logger.LogInformation("Nothing heard after the soft-reset, sending it again");
                    _ = SendCommandAsync("\x18", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
                }
                await Task.Delay(15000 - SilentPortResendMs, cts.Token);
                if (_isVerifying && !_hasReceivedGreeting)
                {
                    _logger.LogWarning("No CNC greeting received within 15s, disconnecting (wrong device?)");
                    OnConnectionLost(new TimeoutException("No CNC greeting received"));
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    private void OnConnectionLost(Exception? ex)
    {
        // Guard against multiple invocations from concurrent write/read failures
        if (!IsConnected && !_isVerifying)
            return;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now - _lastDisconnectLog > ConnectionErrorThrottleMs)
        {
            _logger.LogInformation("CNC controller connection lost: {Error}", ex?.Message ?? "closed");
            _lastDisconnectLog = now;
        }

        IsConnected = false;
        ConnectionStatus = "disconnected";
        _isVerifying = false;
        _hasReceivedFirstStatus = false;
        _hasReceivedGreeting = false;
        _greetingMessage = null;
        _activeProtocol = null;
        _translator = null;
            _inchReports = null;

        StopPolling();
        FlushQueue("connection-lost");


        // Clean up the stale transport (matching Disconnect() behavior)
        var transport = _transport;
        _transport = null;

        if (transport is not null)
        {
            transport.LineReceived -= HandleIncomingData;
            transport.ConnectionLost -= OnConnectionLost;
            _ = transport.DisposeAsync();
        }

        StopQueueConsumer();

        EmitConnectionStatus("disconnected", false);
    }

    private void HandleConnectionError(Exception ex)
    {
        IsConnected = false;
        ConnectionStatus = "error";
        _isVerifying = false;
        _hasReceivedFirstStatus = false;
        _hasReceivedGreeting = false;
        _greetingMessage = null;
        _activeProtocol = null;
        _translator = null;
            _inchReports = null;
        FlushQueue("connection-error");
        EmitConnectionStatus("error", false);
    }

    private void EmitConnectionStatus(string status, bool isConnected)
    {
        ConnectionStatus = status;
        IsConnected = isConnected;
        ConnectionStatusChanged?.Invoke(status, isConnected);
    }

    #region Command Queue

    private void StartQueueConsumer()
    {
        StopQueueConsumer();

        _commandChannel = Channel.CreateBounded<CommandEntry>(200);
        _queueCts = new CancellationTokenSource();
        _queueConsumerTask = ConsumeQueueAsync(_queueCts.Token);
    }

    private void StopQueueConsumer()
    {
        _commandChannel?.Writer.TryComplete();
        _queueCts?.Cancel();

        if (_queueConsumerTask is not null)
        {
            try { _queueConsumerTask.Wait(TimeSpan.FromSeconds(2)); }
            catch { /* best effort */ }
        }

        _queueCts?.Dispose();
        _queueCts = null;
        _queueConsumerTask = null;
        _commandChannel = null;
    }

    private async Task ConsumeQueueAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var entry in _commandChannel!.Reader.ReadAllAsync(ct))
            {
                // Move from pending → active (V1 parity: pendingCommands.delete())
                _pendingCommands.TryRemove(entry.Id, out _);
                lock (_activeLock) _activeCommand = entry;

                try
                {
                    if (_transport is null || (!IsConnected && !_isVerifying))
                    {
                        var error = new Exception("Connection is not available");
                        entry.Tcs.TrySetException(error);
                        EmitCommandAck(entry, "error", error.Message);
                        continue;
                    }

                    // A (DONGLE_ELSE)…(DONGLE_END) block after an `else` wait:
                    // skipped when the wait succeeded, sent when it failed.
                    // The markers themselves never reach the controller.
                    if (SkipForDongleElse(entry))
                    {
                        CompleteUnsent(entry);
                        continue;
                    }

                    // A plugin prompt's abort block, see GateAbortBlock.
                    if (await HandleGateAbortLineAsync(entry, ct))
                    {
                        if (!entry.Tcs.Task.IsCompleted) CompleteUnsent(entry);
                        continue;
                    }

                    if (entry.PrependJogCancel)
                        await _transport.WriteRawAsync([0x85], ct);

                    // Dongle sentinel — fire ESP-NOW at CNC-serial-write
                    // time so the packet lands right after grblHAL ack'd
                    // every prior queued command. Fire-and-forget; the
                    // comment itself still goes to grblHAL as a no-op.
                    if (entry.DongleSend is { } ds && _dongleDevices is not null)
                    {
                        _lastDongleSend[ds.Name] = ds.Payload;
                        try { _ = _dongleDevices.SendAsync(ds.Name, ds.Payload); }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Dongle sentinel send failed: {Name}={Payload}",
                                ds.Name, ds.Payload);
                        }
                    }

                    // A plugin's own output. The plugin switches it off this loop;
                    // the line still goes to the controller as the comment it is.
                    if (entry.PluginOutput is { } po && _pluginOutputs is not null
                        && !_pluginOutputs.Request(po.PluginId, po.Id, po.On))
                        _logger.LogWarning("No plugin output {Plugin}:{Id} is registered; nothing switched", po.PluginId, po.Id);

                    // Dongle wait — hold the stream until the accessory reports
                    // it reached the position (replaces a fixed G4 dwell). The
                    // queue is send-and-wait, so the machine is stopped here.
                    // If the accessory never gets there, this line becomes a pause
                    // instead: the operator decides whether to run on without it.
                    var toWrite = entry.CommandToWrite;
                    if (entry.DongleWait is { } dw)
                    {
                        var arrived = _dongleDevices is not null && await WaitForDongleAsync(dw, ct);
                        // With `else` the plugin's own block decides what happens;
                        // the wait line goes out as the no-op comment it is.
                        if (dw.Else) _dongleElseWaitFailed = !arrived;
                        else if (!arrived && _dongleDevices is not null && dw.MustArrive)
                        {
                            // The operator cannot wave this one through: each
                            // Continue asks the accessory again, and the pause
                            // comes back until it answers. Abort is the way out.
                            var asked = 0;
                            var flushed = false;
                            while (!arrived)
                            {
                                if (await SendTranslatedLineAsync(entry, dw.PauseLine(), ++asked, ct) is null)
                                {
                                    flushed = true;      // aborted or reset while paused
                                    break;
                                }
                                if (_lastDongleSend.TryGetValue(dw.Name, out var again))
                                    await _dongleDevices.SendAsync(dw.Name, again);
                                arrived = await WaitForDongleAsync(dw, ct);
                            }
                            if (flushed) continue;
                        }
                        else if (!arrived && _dongleDevices is not null) toWrite = dw.PauseLine() + "\n";
                    }

                    if (_translator is { } translator)
                    {
                        var lines = SplitLines(toWrite);
                        var first = lines.Length == 1 ? translator.Translate(lines[0]) : null;
                        // The common case, one line that goes out as one line, keeps
                        // the normal path (jog timeouts, fire-and-forget).
                        if (first is { Kind: TranslationKind.Run, Steps: [{ Write: { } only, Message: null }] })
                        {
                            toWrite = only + "\n";
                        }
                        else
                        {
                            await RunTranslatedAsync(entry, lines, first, translator, ct);
                            continue;
                        }
                    }

                    if (entry.RawCommand.StartsWith("$J=", StringComparison.Ordinal))
                    {
                        await _jogWriteGate.WaitAsync(ct);
                        try
                        {
                            if (entry.JogCancelsSeen != _jogCancels)
                            {
                                _logger.LogInformation("Jog dropped, it was cancelled while queued: {Command}", entry.RawCommand);
                                CompleteUnsent(entry);
                                continue;
                            }
                            await WriteTrackedAsync(toWrite, entry, ct);
                        }
                        finally { _jogWriteGate.Release(); }
                    }
                    else
                    {
                        await WriteTrackedAsync(toWrite, entry, ct);
                    }

                    LogCommandSent(entry.RawCommand, isRealTime: false, entry.Meta);

                    // Fire-and-forget commands (e.g. grblHAL $REBOOT) never get an
                    // "ok" — the controller is gone. Complete the entry now so the
                    // UI's busy state clears instead of spinning until reload.
                    if (_activeProtocol?.IsFireAndForget(entry.RawCommand) == true)
                    {
                        DropReplySlots(entry);
                        var result = new CommandResult
                        {
                            Id = entry.Id,
                            Command = entry.RawCommand,
                            DisplayCommand = entry.DisplayCommand,
                            Meta = entry.Meta,
                            Status = "success",
                            Timestamp = DateTime.UtcNow.ToString("o")
                        };
                        entry.Tcs.TrySetResult(result);
                        CommandAcknowledged?.Invoke(result);
                        continue;
                    }

                    // Per-command timeout only applies to jog commands ($J=...),
                    // whether they come from the UI jog buttons or a pendant jog
                    // wheel. Jogs need a tight UX-responsiveness fallback if "ok"
                    // is missed. Everything else — spindle (M3/M4/M5 with VFD
                    // ramp), homing ($H), motion, dwell, job/macro streaming —
                    // waits as long as the controller takes. The planner buffer
                    // paces things naturally and a slow op can legitimately
                    // delay "ok" well beyond a second.
                    var isJog = entry.RawCommand.StartsWith("$J=", StringComparison.Ordinal);
                    var timeout = isJog ? CommandTimeoutPolicy.GetTimeout(entry.RawCommand) : null;
                    try
                    {
                        if (timeout is { } t)
                            await entry.Tcs.Task.WaitAsync(t, ct);
                        else
                            await entry.Tcs.Task.WaitAsync(ct);
                    }
                    catch (TimeoutException)
                    {
                        var msg = $"No 'ok' from controller within {timeout!.Value.TotalSeconds:0.##}s for: {entry.RawCommand}";
                        _logger.LogWarning(msg);
                        var err = new TimeoutException(msg);
                        DropReplySlots(entry);
                        entry.Tcs.TrySetException(err);
                        EmitCommandAck(entry, "error", msg);
                        // Continue draining the queue — don't soft-reset. If the
                        // controller is genuinely hung, subsequent commands will
                        // also time out and the user can hit Stop manually.
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    entry.Tcs.TrySetCanceled(ct);
                    break;
                }
                catch (Exception ex)
                {
                    entry.Tcs.TrySetException(ex);
                }
                finally
                {
                    RememberQuietMeta(entry.Meta);
                    lock (_activeLock) _activeCommand = null;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task WriteRawAsync(byte[] data, CancellationToken ct = default)
    {
        if (_transport is null)
            throw new InvalidOperationException("CNC controller is not connected");

        await _transport.WriteRawAsync(data, ct);
    }

    public void EnterRawMode() => _rawMode = true;

    public void ExitRawMode() => _rawMode = false;

    public async Task<CommandResult> SendCommandAsync(string command, CommandOptions? options = null, CancellationToken cancellationToken = default)
    {
        if ((!IsConnected && !_isVerifying) || _transport is null)
            throw new InvalidOperationException("CNC controller is not connected");

        var meta = options?.Meta;
        var commandId = options?.CommandId ?? $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24];
        var displayCommand = options?.DisplayCommand;

        // Don't trim single-byte realtime commands (0x85 jog cancel, 0x18 soft reset, etc.)
        var cleanCommand = (command.Length == 1 && (command[0] < 0x20 || command[0] > 0x7E))
            ? command
            : command.Trim();
        if (string.IsNullOrEmpty(cleanCommand))
            throw new ArgumentException("Command is empty");

        // Intercept user ? command — return cached status
        if (cleanCommand == "?" && meta?.SourceId != "system")
        {
            var cachedData = _rawStatusData ?? "<Idle>";
            var pendingResult = new CommandResult
            {
                Id = commandId,
                Command = cleanCommand,
                DisplayCommand = displayCommand ?? cleanCommand,
                Meta = meta,
                Status = "success",
                RealTime = true,
                Data = cachedData,
                Timestamp = DateTime.UtcNow.ToString("o")
            };

            CommandQueued?.Invoke(pendingResult);
            CommandAcknowledged?.Invoke(pendingResult);
            DataReceived?.Invoke(cachedData, meta?.SourceId);
            return pendingResult;
        }

        // Check if this is a real-time command
        char[] realTimeChars = ['!', '~', '?', '\x18'];
        var isRealTime = cleanCommand.Length == 1 &&
            (realTimeChars.Contains(cleanCommand[0]) || cleanCommand[0] >= 0x80);

        string commandToSend;
        if (isRealTime)
        {
            commandToSend = cleanCommand;
        }
        else
        {
            // Upper-casing is right for g-code, and grblHAL echoes back whatever
            // it is handed -- a lower-case g0 would come back lower-case and read
            // as an error. Two things must survive as written: expressions, where
            // named parameters like #<_metric> are case-sensitive, and an
            // NCSENDER_PAUSE message, which is the operator's own sentence on its
            // way to a dialog. "FIT THE DUST SHOE, THEN CLICK CONTINUE" is not
            // what they typed into the settings field.
            var preserveCase = cleanCommand.StartsWith('%')
                || cleanCommand.Contains('[')
                || cleanCommand.Contains("NCSENDER_PAUSE", StringComparison.OrdinalIgnoreCase);
            commandToSend = (preserveCase ? cleanCommand : cleanCommand.ToUpperInvariant()) + "\n";
            // The controller answers each line end, so a CR/LF pair would earn
            // two replies; keep one terminator per line for the reply count.
            if (commandToSend.Contains('\r'))
                commandToSend = commandToSend.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        // Track pending full status report request (0x87) from user
        if (cleanCommand.Length == 1 && cleanCommand[0] == 0x87 && meta?.SourceId != "system")
            _pendingFullStatusSourceId = meta?.SourceId;

        // Prepend 0x85 jog cancel only when jog direction changes
        var prependJogCancel = false;
        if (cleanCommand.StartsWith("$J=", StringComparison.OrdinalIgnoreCase))
        {
            var dir = GetJogDirection(cleanCommand);
            if (_lastJogDirection != null && dir != _lastJogDirection)
                prependJogCancel = true;
            _lastJogDirection = dir;
        }

        if (isRealTime)
        {
            if (cleanCommand == "\x18") _queuedUnits = null;
            return await SendRealTimeCommand(cleanCommand, commandToSend, commandId, displayCommand, meta);
        }

        // Coolant/aux commands bypass the queue — send immediately so they work during job execution
        if (IsCoolantOrAuxCommand(normalizedCommand: cleanCommand.ToUpperInvariant()))
        {
            // Out of band too: the translator still decides what may go out.
            if (_translator?.Translate(cleanCommand) is { } translated)
            {
                if (translated.Kind == TranslationKind.Fail)
                    return RejectUnsent(cleanCommand, commandId, displayCommand, meta, $"{translated.Error} ({cleanCommand})");
                if (translated is { Kind: TranslationKind.Run, Steps: [{ Write: { } only, Message: null }] })
                    commandToSend = only + "\n";
            }
            if (NeedsErrorStateClear(meta, cleanCommand))
            {
                // Bypasses the queue like the command itself; the empty line's
                // "ok" is unmatched, same as the immediate command's own.
                await WriteTrackedAsync("\n", null);
            }
            return await SendImmediateCommand(cleanCommand, commandToSend, commandId, displayCommand, meta);
        }

        // Regular queued command
        var hasVarSyntax = cleanCommand.StartsWith('%') || cleanCommand.Contains('[');
        var normalizedCommand = hasVarSyntax ? cleanCommand : cleanCommand.ToUpperInvariant();

        // Track M64/M65 output pin state changes
        TrackOutputPinCommand(normalizedCommand);
        if (GcodePatterns.UnitsWord(cleanCommand) is { } units) _queuedUnits = units;
        var display = displayCommand ?? cleanCommand;

        // Sentinel parse — case preserved (cleanCommand hasn't been
        // upper-cased yet). Format: `(DONGLE:<name>:<payload>)`. Payload
        // may contain colons (e.g. `goto:0`). Fires at write time so
        // ESP-NOW lands after grblHAL ack'd every prior queued command
        // — pair with `G4 P0` before this line for physical sync.
        (string, string)? dongleSend = null;
        if (cleanCommand.StartsWith("(DONGLE:", StringComparison.OrdinalIgnoreCase)
            && cleanCommand.EndsWith(")"))
        {
            var inner = cleanCommand.Substring(8, cleanCommand.Length - 9);
            var colon = inner.IndexOf(':');
            if (colon > 0)
                dongleSend = (inner.Substring(0, colon).Trim(), inner.Substring(colon + 1).Trim());
        }

        var dongleWait = DongleWait.TryParse(cleanCommand);

        // A plugin's own output, `(PLUGIN:<pluginId>:out <id> <0|1>)`: switched
        // at write time like the dongle sentinel, so it keeps its place in a job.
        (string, string, bool)? pluginOutput = null;
        if (NcSender.Server.Plugins.PluginOutputRegistry.TryReadCommand(cleanCommand, out var outPlugin, out var outId, out var outOn))
            pluginOutput = (outPlugin, outId, outOn);

        if (NeedsErrorStateClear(meta, cleanCommand))
            EnqueueErrorStateClear();

        var entry = new CommandEntry
        {
            Id = commandId,
            RawCommand = normalizedCommand,
            CommandToWrite = commandToSend,
            PrependJogCancel = prependJogCancel,
            JogCancelsSeen = Volatile.Read(ref _jogCancels),
            Meta = meta,
            DisplayCommand = display,
            Tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously),
            DongleSend = dongleSend,
            DongleWait = dongleWait,
            PluginOutput = pluginOutput
        };

        var pendingPayload = new CommandResult
        {
            Id = commandId,
            Command = normalizedCommand,
            DisplayCommand = display,
            Meta = meta,
            Status = "pending",
            Timestamp = DateTime.UtcNow.ToString("o")
        };

        // Track in pending map BEFORE broadcasting (V1 parity: pendingCommands.set()).
        // FlushQueue iterates this to catch commands not yet in the channel.
        _pendingCommands[commandId] = entry;

        CommandQueued?.Invoke(pendingPayload);

        if (_commandChannel is null || !_commandChannel.Writer.TryWrite(entry))
        {
            // Queue full or not available — wait for space
            if (_commandChannel is not null)
                await _commandChannel.Writer.WriteAsync(entry, cancellationToken);
            else
            {
                _pendingCommands.TryRemove(commandId, out _);
                throw new InvalidOperationException("Command queue is not available");
            }
        }

        // Honor the caller's cancellation token by cancelling the entry's TCS
        // when it fires. This unblocks both the caller (await below) and the
        // queue consumer (WaitAsync on the same TCS), so the consumer can
        // move on to the next command instead of waiting forever for an "ok"
        // that isn't coming. Without this, any missed "ok" would wedge the
        // whole send pipeline until soft-reset.
        CancellationTokenRegistration ctReg = default;
        if (cancellationToken.CanBeCanceled)
        {
            ctReg = cancellationToken.Register(static state =>
            {
                var (tcs, ct) = ((TaskCompletionSource<CommandResult>, CancellationToken))state!;
                tcs.TrySetCanceled(ct);
            }, (entry.Tcs, cancellationToken));
        }

        try
        {
            return await entry.Tcs.Task;
        }
        finally
        {
            ctReg.Dispose();
        }
    }

    private async Task<CommandResult> SendRealTimeCommand(
        string command, string commandToSend,
        string commandId, string? displayCommand, CommandMeta? meta)
    {
        var display = displayCommand ?? command;
        var pendingResult = new CommandResult
        {
            Id = commandId,
            Command = command,
            DisplayCommand = display,
            Meta = meta,
            Status = "pending",
            RealTime = true,
            Timestamp = DateTime.UtcNow.ToString("o")
        };

        CommandQueued?.Invoke(pendingResult);

        try
        {
            // Realtime commands with bytes > 0x7F (like 0x85 jog cancel) must be sent
            // as raw bytes — WriteAsync(string) would UTF-8 encode them incorrectly
            if (command == "\x85")
            {
                await _jogWriteGate.WaitAsync();
                try
                {
                    _jogCancels++;
                    await _transport!.WriteRawAsync([0x85]);
                }
                finally { _jogWriteGate.Release(); }
            }
            else if (commandToSend.Length == 1 && commandToSend[0] > 0x7E)
                await _transport!.WriteRawAsync([(byte)commandToSend[0]]);
            else
                await _transport!.WriteAsync(commandToSend);

            LogCommandSent(command, isRealTime: true, meta);

            if (command == "\x18")
            {
                FlushQueue("soft-reset");
                StopReceived?.Invoke();
            }
            else if (command == "!" || command == "\x84")
            {
                // "!" = feed hold, "\x84" = grblHAL toggle safety-door / park.
                // Both put the machine into Hold and are how the client's "Pause"
                // action reaches us (which one depends on the "Park on Pause"
                // setting). Either should flip job.Status to "paused".
                PauseReceived?.Invoke();
            }
            else if (command == "~")
            {
                ResumeReceived?.Invoke();
            }

            var ackResult = new CommandResult
            {
                Id = commandId,
                Command = command,
                DisplayCommand = display,
                Meta = meta,
                Status = "success",
                RealTime = true,
                Timestamp = DateTime.UtcNow.ToString("o")
            };

            CommandAcknowledged?.Invoke(ackResult);
            return ackResult;
        }
        catch (Exception ex)
        {
            var errorResult = new CommandResult
            {
                Id = commandId,
                Command = command,
                DisplayCommand = display,
                Meta = meta,
                Status = "error",
                RealTime = true,
                ErrorMessage = ex.Message,
                Timestamp = DateTime.UtcNow.ToString("o")
            };

            CommandAcknowledged?.Invoke(errorResult);
            throw;
        }
    }

    private static bool IsCoolantOrAuxCommand(string normalizedCommand)
    {
        return normalizedCommand is "M7" or "M8" or "M9"
            || normalizedCommand.StartsWith("M64", StringComparison.Ordinal)
            || normalizedCommand.StartsWith("M65", StringComparison.Ordinal);
    }

    // A command the controller can't run, answered without sending it.
    private CommandResult RejectUnsent(string command, string commandId, string? displayCommand, CommandMeta? meta, string? error)
    {
        var normalized = command.ToUpperInvariant();
        var pending = new CommandResult
        {
            Id = commandId,
            Command = normalized,
            DisplayCommand = displayCommand ?? command,
            Meta = meta,
            Status = "pending",
            Timestamp = DateTime.UtcNow.ToString("o")
        };
        CommandQueued?.Invoke(pending);
        _logger.LogWarning("{Protocol} can't run '{Command}': {Reason}", _activeProtocol?.Name, command, error);
        var result = new CommandResult
        {
            Id = commandId,
            Command = normalized,
            DisplayCommand = displayCommand ?? command,
            Meta = meta,
            Status = "error",
            ErrorMessage = error,
            Timestamp = DateTime.UtcNow.ToString("o")
        };
        CommandAcknowledged?.Invoke(result);
        return result;
    }

    private async Task<CommandResult> SendImmediateCommand(string command, string commandToSend, string commandId, string? displayCommand, CommandMeta? meta)
    {
        var display = displayCommand ?? command;
        var normalized = command.ToUpperInvariant();

        TrackOutputPinCommand(normalized);

        var pendingResult = new CommandResult
        {
            Id = commandId,
            Command = normalized,
            DisplayCommand = display,
            Meta = meta,
            Status = "pending",
            Timestamp = DateTime.UtcNow.ToString("o")
        };
        CommandQueued?.Invoke(pendingResult);

        try
        {
            await WriteTrackedAsync(commandToSend, null);
            LogCommandSent(command, isRealTime: false, meta);

            var ackResult = new CommandResult
            {
                Id = commandId,
                Command = normalized,
                DisplayCommand = display,
                Meta = meta,
                Status = "success",
                Timestamp = DateTime.UtcNow.ToString("o")
            };
            CommandAcknowledged?.Invoke(ackResult);
            return ackResult;
        }
        catch (Exception ex)
        {
            var errorResult = new CommandResult
            {
                Id = commandId,
                Command = normalized,
                DisplayCommand = display,
                Meta = meta,
                Status = "error",
                ErrorMessage = ex.Message,
                Timestamp = DateTime.UtcNow.ToString("o")
            };
            CommandAcknowledged?.Invoke(errorResult);
            throw;
        }
    }

    // grblHAL stops parsing G-code after an error reply and re-reports the
    // same error for every following line until it sees an empty line, a
    // '$' command, or a soft reset (grbl/protocol.c, gc_state.last_error).
    // Every interactive command is therefore preceded by an empty line so it
    // is always parsed fresh. A job stream is left alone on purpose: after an
    // error it must not carry on with the lines buffered behind the bad one.
    private static readonly HashSet<string> InteractiveSources = new(StringComparer.Ordinal) { "client", "macro" };

    private static bool NeedsErrorStateClear(CommandMeta? meta, string cleanCommand)
    {
        if (meta?.SourceId is not { } source || !InteractiveSources.Contains(source)) return false;
        // '$' and '[' lines (including $J= jogs) reset the error state on their own.
        return cleanCommand[0] != '$' && cleanCommand[0] != '[';
    }

    /// <summary>
    /// Queue a bare newline ahead of an interactive command. grblHAL answers an
    /// empty line with "ok" and resets its last error, so the user's line is
    /// parsed instead of being rejected with a stale error. Hidden from the terminal.
    /// </summary>
    private void EnqueueErrorStateClear()
    {
        var id = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24];
        var entry = new CommandEntry
        {
            Id = id,
            RawCommand = "",
            CommandToWrite = "\n",
            Meta = new CommandMeta { SourceId = "system", Silent = true, Quiet = new CommandQuiet { LogCommand = true, LogResponse = true } },
            DisplayCommand = "(clear error state)",
            Tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        _pendingCommands[id] = entry;
        if (_commandChannel is null || !_commandChannel.Writer.TryWrite(entry))
            _pendingCommands.TryRemove(id, out _);
    }

    public void FlushQueue(string reason)
    {
        lock (_replyLock) _replySlots.Clear();
        // Whatever o-word block was running is abandoned with the queue.
        _translator?.OnLineFailed();
        ResetDongleElse();
        ResetGateAbort();
        // 1. Flush active command
        CommandEntry? active;
        lock (_activeLock)
        {
            active = _activeCommand;
            _activeCommand = null;
        }
        RememberQuietMeta(active?.Meta);

        if (active is not null)
        {
            _pendingCommands.TryRemove(active.Id, out _);
            active.Tcs.TrySetCanceled();
            EmitCommandAck(active, "flushed", reason);
        }

        // 2. Drain channel entries
        if (_commandChannel is not null)
        {
            while (_commandChannel.Reader.TryRead(out var entry))
            {
                _pendingCommands.TryRemove(entry.Id, out _);
                entry.Tcs.TrySetCanceled();
                EmitCommandAck(entry, "flushed", reason);
            }
        }

        // 3. Flush any remaining pending commands not yet in the channel
        //    (V1 parity: pendingCommands.forEach() + .clear())
        foreach (var kvp in _pendingCommands)
        {
            if (_pendingCommands.TryRemove(kvp.Key, out var entry))
            {
                entry.Tcs.TrySetCanceled();
                EmitCommandAck(entry, "flushed", reason);
            }
        }
    }

    private void EmitCommandAck(CommandEntry entry, string status, string? errorMessage = null)
    {
        CommandAcknowledged?.Invoke(new CommandResult
        {
            Id = entry.Id,
            Command = entry.RawCommand,
            DisplayCommand = entry.DisplayCommand,
            Meta = entry.Meta,
            Status = status,
            ErrorMessage = errorMessage,
            Timestamp = DateTime.UtcNow.ToString("o")
        });
    }

    private void LogCommandSent(string command, bool isRealTime, CommandMeta? meta = null)
    {
        if (LogSkipCommands.Contains(command)) return;
        // Sender asked for this one to stay out of the log.
        if (meta?.Quiet?.LogCommand == true) return;

        var formatted = FormatCommandForLog(command);

        if (isRealTime)
            _logger.LogInformation("Real-time command sent: {Command}", formatted);
        else
            _logger.LogInformation("Command sent: {Command}", formatted);
    }

    private static string FormatCommandForLog(string command)
    {
        // Convert control characters to hex display, matching V1's formatCommandForLog
        var parts = new List<string>();
        foreach (var ch in command)
        {
            if (ch < 0x20 || ch > 0x7E)
                parts.Add($"0x{(int)ch:X2}");
            else
                parts.Add(ch.ToString());
        }
        return string.Concat(parts).ToUpperInvariant();
    }

    private static string GetJogDirection(string command)
    {
        var parts = new List<string>();
        foreach (Match m in Regex.Matches(command, @"([XYZABC])\s*(-?)", RegexOptions.IgnoreCase))
        {
            parts.Add(m.Groups[1].Value.ToUpperInvariant() + (m.Groups[2].Value == "-" ? "-" : "+"));
        }
        parts.Sort();
        return string.Join("", parts);
    }

    // A multi-line command is one queue entry but the controller acks every
    // line, so all the acks after the first arrive once the entry is already
    // complete and _activeCommand is null. Hold on to the finished command's
    // noise settings for a moment so its trailing output is still covered.
    private const int TrailingResponseGraceMs = 500;
    private CommandMeta? _recentQuietMeta;
    private long _recentQuietUntil;

    private void RememberQuietMeta(CommandMeta? meta)
    {
        lock (_activeLock)
        {
            if (meta?.Quiet is null)
            {
                _recentQuietMeta = null;
                _recentQuietUntil = 0;
                return;
            }
            _recentQuietMeta = meta;
            _recentQuietUntil = Environment.TickCount64 + TrailingResponseGraceMs;
        }
    }

    // Controller output belongs to whatever command is in flight, so the
    // opt-out rides on that command's meta rather than on the line itself.
    private CommandMeta? EffectiveResponseMeta()
    {
        lock (_activeLock)
        {
            if (_activeCommand?.Meta is not null) return _activeCommand.Meta;
            if (_recentQuietMeta is not null && Environment.TickCount64 < _recentQuietUntil)
                return _recentQuietMeta;
            return null;
        }
    }

    private bool ActiveResponseIsQuietInLog()
    {
        return EffectiveResponseMeta()?.Quiet?.LogResponse == true;
    }

    private void LogControllerData(string data)
    {
        if (ActiveResponseIsQuietInLog()) return;
        _logger.LogInformation("CNC data: {Data}", data);
    }

    private void LogControllerResponse(string response)
    {
        if (ActiveResponseIsQuietInLog()) return;
        _logger.LogInformation("CNC controller responded: {Response}", response);
    }

    #endregion

    #region Protocol Parser

    internal void HandleIncomingData(string trimmedData)
    {
        _heardSinceOpen = true;
        // In raw mode (Ymodem etc.), skip line-based parsing
        if (_rawMode) return;

        // Noise. A controller reset inside a motor-fault alarm was seen emitting
        // space-padded lines and torn status reports ("O:367.000,…>", a bare
        // ">", "<Alarm:17|…|FW:gr") every poll. Parsing those produced bogus
        // states and a crash; echoing them flooded the terminal. Drop them.
        if (IsControllerNoise(trimmedData)) return;

        // Status reports too: the translator tells a report sent after the
        // last reply from an older one.
        if (_translator is { } correcting)
        {
            // Null: a line that means nothing to ncSender (FluidNC's spindle
            // speed chatter, already folded into the status report).
            if (correcting.CorrectReport(trimmedData) is not { } corrected) return;
            trimmedData = corrected;
        }
        if (_inchReports is { } inch)
        {
            if (inch.Observe(trimmedData)) RereadAfterReportUnitChange();
            trimmedData = inch.Convert(trimmedData);
        }
        _translator?.ObserveData(trimmedData);
        if (_activeProtocol?.RedirectProtocol(trimmedData) is { } redirect)
            SwitchProtocol(redirect);

        // Status report (<...>)
        if (trimmedData.EndsWith('>'))
        {
            // If we got a GRBL status report but no greeting yet (e.g., e-stop/alarm active),
            // cancel the greeting timeout — we know this is a real CNC controller.
            if (!_hasReceivedGreeting && trimmedData.StartsWith('<'))
            {
                _verificationCts?.Cancel();
                _logger.LogInformation("Status report received before greeting — controller detected, waiting for protocol identification");
            }

            if (_isVerifying && !_hasReceivedFirstStatus)
            {
                _hasReceivedFirstStatus = true;
                _isVerifying = false;
                _logger.LogInformation("CNC controller connected — first status received");
                EmitConnectionStatus("connected", true);

                // Send protocol-specific init commands
                if (_activeProtocol is not null)
                {
                    var systemMeta = new CommandOptions { Meta = new CommandMeta { SourceId = "system" } };
                    foreach (var cmd in _activeProtocol.GetInitCommands())
                        _ = SendCommandAsync(cmd, systemMeta);
                }

            }

            _rawStatusData = trimmedData;
            ParseStatusReport(trimmedData);
            Interlocked.Exchange(ref _statusWaiter, null)?.TrySetResult();

            // Emit raw status to terminal for pending 0x87 full status request
            if (_pendingFullStatusSourceId is not null)
            {
                DataReceived?.Invoke(trimmedData, _pendingFullStatusSourceId);
                _pendingFullStatusSourceId = null;
            }
        }
        // G-code parser state ([GC:...])
        else if (trimmedData.StartsWith("[GC:") && trimmedData.EndsWith(']'))
        {
            ParseGCodeModes(trimmedData);
            var sourceId = GetActiveSourceId();
            DataReceived?.Invoke(trimmedData, sourceId);
        }
        // Work offsets ([G54:...] through [G59:...])
        else if (trimmedData.Length > 6 && trimmedData[0] == '[' && trimmedData[1] == 'G' && trimmedData[2] == '5'
                 && trimmedData[3] >= '4' && trimmedData[3] <= '9' && trimmedData[4] == ':' && trimmedData[^1] == ']')
        {
            ParseWorkOffset(trimmedData);
            LogControllerData(trimmedData);
            var sourceId = GetActiveSourceId();
            DataReceived?.Invoke(trimmedData, sourceId);
        }
        // G92 offset (current G92 modal offset), for GrblTranslator's #5211-#5213
        else if (trimmedData.StartsWith("[G92:", StringComparison.Ordinal) && trimmedData[^1] == ']')
        {
            _lastStatus.G92Offset = trimmedData[5..^1];
            LogControllerData(trimmedData);
            var sourceId = GetActiveSourceId();
            DataReceived?.Invoke(trimmedData, sourceId);
        }
        // Error response
        else if (trimmedData.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
        {
            LogControllerResponse(trimmedData);
            // System commands and commands sent silently (e.g. the alarm dialog's
            // unlock retries) keep their error responses off the terminal too.
            var errorMeta = ActiveCommandMeta;
            var suppressError = errorMeta?.SourceId == "system" || errorMeta?.Silent == true
                || errorMeta?.Quiet?.TerminalResponse == true;
            if (_activeProtocol is not null && _activeProtocol.TryParseError(trimmedData, out var code, out var message))
            {
                var failed = HandleCommandError(message, code);
                if (!suppressError)
                    ErrorReceived?.Invoke(new CncError { Code = code?.ToString() ?? "", Message = message, Raw = trimmedData, Command = failed?.DisplayCommand ?? failed?.RawCommand, SourceId = failed?.Meta?.SourceId });
            }
            else
            {
                // Fallback: parse error code directly
                var codePart = trimmedData.Split(':')[1];
                if (int.TryParse(codePart, out var fallbackCode))
                {
                    var msg = GrblErrors.GetMessage(fallbackCode);
                    var failed = HandleCommandError(msg, fallbackCode);
                    if (!suppressError)
                        ErrorReceived?.Invoke(new CncError { Code = fallbackCode.ToString(), Message = msg, Raw = trimmedData, Command = failed?.DisplayCommand ?? failed?.RawCommand, SourceId = failed?.Meta?.SourceId });
                }
            }
        }
        // Alarm
        else if (trimmedData.StartsWith("alarm", StringComparison.OrdinalIgnoreCase))
        {
            int? alarmCode = null;
            var match = System.Text.RegularExpressions.Regex.Match(trimmedData, @"alarm:(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success)
                alarmCode = int.Parse(match.Groups[1].Value);

            var failed = HandleCommandError(trimmedData, null);
            ErrorReceived?.Invoke(new CncError
            {
                Code = "ALARM",
                AlarmCode = alarmCode,
                Message = trimmedData,
                Raw = trimmedData,
                Command = failed?.DisplayCommand ?? failed?.RawCommand,
                SourceId = failed?.Meta?.SourceId
            });
        }
        // Ok response
        else if (string.Equals(trimmedData, "ok", StringComparison.OrdinalIgnoreCase) ||
                 trimmedData.EndsWith(":ok", StringComparison.OrdinalIgnoreCase))
        {
            LogControllerResponse("ok");
            HandleCommandOk();
        }
        // Trailing ok (grblHAL $F<= file dump appends 'ok' to last content line)
        else if (trimmedData.Length > 2 &&
                 trimmedData[^2..].Equals("ok", StringComparison.OrdinalIgnoreCase) &&
                 !trimmedData.EndsWith(":ok", StringComparison.OrdinalIgnoreCase))
        {
            var dataLine = trimmedData[..^2];
            if (!string.IsNullOrWhiteSpace(dataLine))
            {
                LogControllerData(dataLine);
                var sourceId = GetActiveSourceId();
                DataReceived?.Invoke(dataLine, sourceId);
            }
            LogControllerResponse("ok");
            HandleCommandOk();
        }
        else
        {
            // If we receive a pendant/dongle ID or pendant ping during verification, wrong device
            if (_isVerifying && !_hasReceivedGreeting)
            {
                if (trimmedData.StartsWith("$ID:", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Connected to {Device} instead of CNC controller, disconnecting", trimmedData);
                    OnConnectionLost(new InvalidOperationException($"Wrong device: {trimmedData}"));
                    return;
                }
                if (trimmedData == "P")
                {
                    _logger.LogWarning("Pendant ping detected on CNC port, disconnecting (wrong device)");
                    OnConnectionLost(new InvalidOperationException("Wrong device: pendant"));
                    return;
                }
            }

            // Try greeting detection — selects protocol handler and starts polling
            if (!_hasReceivedGreeting)
            {
                TryDetectGreeting(trimmedData);
                if (_hasReceivedGreeting) _queuedUnits = null;
            }
            else if (_activeProtocol?.MatchesGreeting(trimmedData) == true)
            {
                _translator?.Reset();
                _queuedUnits = null;
                SettleUnansweredLines("controller reset");
            }

            // Delegate to active protocol handler for controller-specific messages
            if (_activeProtocol is not null && _activeProtocol.TryHandleData(trimmedData, _lastStatus, out var stateChanged))
            {
                // A reference is active now: any earlier Z0 has been folded into it.
                if (_lastStatus.ToolLengthSet && _lastStatus.ZeroSetWithoutTlr)
                {
                    _lastStatus.ZeroSetWithoutTlr = false;
                    stateChanged = true;
                }
                if (stateChanged)
                    StatusReportReceived?.Invoke(_lastStatus);
                DataReceived?.Invoke(trimmedData, GetActiveSourceId());
                return;
            }

            // Don't broadcast unrecognized data during verification (boot garbage from
            // wrong device, ESP32 boot log, etc.). Only broadcast after greeting is confirmed.
            if (_hasReceivedGreeting)
            {
                LogControllerData(trimmedData);
                var sid = GetActiveSourceId();
                DataReceived?.Invoke(trimmedData, sid);
            }
        }
    }

    private void TryDetectGreeting(string line)
    {
        foreach (var handler in _protocolHandlers)
        {
            if (!handler.MatchesGreeting(line)) continue;

            _hasReceivedGreeting = true;
            _greetingMessage = line;
            _activeProtocol = handler;
            _translator = handler.CreateTranslator(() => _lastStatus);
            _inchReports = handler.ReportsInchesWhenSet ? new() : null;
            _verificationCts?.Cancel();
            _logger.LogInformation("Detected {Protocol} controller: {Greeting}", handler.Name, line);

            // Start polling now that we know what controller we're talking to
            StartPolling();
            _logger.LogInformation("Status polling started");

            // Request full status report if protocol supports it
            if (handler.FullStatusRequestByte is { } statusByte)
            {
                _ = Task.Run(async () =>
                {
                    try { await _transport!.WriteRawAsync([statusByte]); }
                    catch { /* ignore */ }
                });
            }
            return;
        }
    }

    // The greeting picked one protocol and a later line proved it is another
    // (see IProtocolHandler.RedirectProtocol). Its init commands still run.
    private void SwitchProtocol(string cacheKey)
    {
        var next = Array.Find(_protocolHandlers, h => h.CacheKey == cacheKey);
        if (next is null || ReferenceEquals(next, _activeProtocol)) return;
        _logger.LogInformation("Controller greeted as {Old} but is {New}; switching", _activeProtocol?.Name, next.Name);
        _activeProtocol = next;
        _translator = next.CreateTranslator(() => _lastStatus);
        _inchReports = next.ReportsInchesWhenSet ? new() : null;
        var systemMeta = new CommandOptions { Meta = new CommandMeta { SourceId = "system" } };
        foreach (var cmd in next.GetInitCommands())
            _ = SendCommandAsync(cmd, systemMeta);
        if (next.FullStatusRequestByte is { } statusByte && _transport is { } transport)
            _ = Task.Run(async () => { try { await transport.WriteRawAsync([statusByte]); } catch { /* ignore */ } });
    }

    // What was read in the other unit (work offsets, WCO) is read again.
    private void RereadAfterReportUnitChange()
    {
        _logger.LogInformation("Controller reports in {Unit} ($13); values are read in mm", _inchReports?.Inches == true ? "inches" : "mm");
        if (_activeProtocol?.FullStatusRequestByte is { } statusByte && _transport is { } transport)
            _ = Task.Run(async () => { try { await transport.WriteRawAsync([statusByte]); } catch { /* ignore */ } });
        _ = SendCommandAsync("$#", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
    }

    private void HandleCommandOk()
    {
        var cmd = TakeReplyOwner(out var settles);
        if (cmd is null || !settles)
            return;

        var result = new CommandResult
        {
            Id = cmd.Id,
            Command = cmd.RawCommand,
            DisplayCommand = cmd.DisplayCommand,
            Meta = cmd.Meta,
            Status = "success",
            Timestamp = DateTime.UtcNow.ToString("o")
        };

        cmd.Tcs.TrySetResult(result);
        // A translated line is reported through the command it came from.
        if (!cmd.Internal)
        {
            _pendingCommands.TryRemove(cmd.Id, out _);
            CommandAcknowledged?.Invoke(result);
        }

        // Track $X unlock
        if (string.Equals(cmd.RawCommand, "$X", StringComparison.OrdinalIgnoreCase))
            UnlockReceived?.Invoke();

        // G49 cancels tool length compensation
        if (cmd.RawCommand is not null && cmd.RawCommand.Contains("G49", StringComparison.OrdinalIgnoreCase))
        {
            if (_lastStatus.ToolLengthSet)
            {
                _lastStatus.ToolLengthSet = false;
                StatusReportReceived?.Invoke(_lastStatus);
            }
        }

        // Z0 written while no Tool Length Reference exists: remember it so the
        // next tool setter run keeps this Z0 (see NoteZeroWithoutTlr).
        if (cmd.RawCommand is not null && !_lastStatus.ToolLengthSet && WritesZWorkOffset(cmd.RawCommand)
            && NoteZeroWithoutTlr(_lastStatus))
        {
            if (_lastStatus.ZeroSetWithoutTlr)
                _logger.LogInformation("Z0 set without a Tool Length Reference (T{Tool}); the next TLS will keep it", _lastStatus.ZeroTool);
            else
                _logger.LogInformation("Z0 set with no tool loaded; there is no tool to measure, so it is not kept");
            StatusReportReceived?.Invoke(_lastStatus);
        }

        // $13 set: reports change unit from here on.
        if (cmd.RawCommand is not null && _inchReports?.Observe(cmd.RawCommand) == true)
            RereadAfterReportUnitChange();

        // G10 L2/L20 sets work coordinate offsets — refresh WCO first, then G54-G59 values
        if (cmd.RawCommand is not null && G10WcoPattern().IsMatch(cmd.RawCommand))
        {
            _logger.LogInformation("G10 L2/L20 detected - refreshing WCO then work offsets");
            // Snapshot WCO BEFORE the refresh so ParseWorkOffset can tell
            // whether an intervening auto status report already updated
            // WCO (skip delta) or WCO is still stale (apply delta). See
            // _wcoBeforeG10Refresh field comment for the underlying bug.
            _wcoBeforeG10Refresh = _lastStatus.WCO;
            // Use 0x87 (full status request) instead of '?' to guarantee WCO is included in the response
            if (_transport is not null)
                _ = Task.Run(async () => { try { await _transport.WriteRawAsync([0x87]); } catch { /* ignore */ } });
            // The next line of a routine is usually already moving by now.
            if (_activeProtocol?.OffsetsReadableOnlyWhenIdle == true)
                _offsetReadOwed = true;
            else
                _ = SendCommandAsync("$#", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
        }

        // Protocol-specific: refresh G-code parser state after commands that change it
        if (cmd.RawCommand is not null && _activeProtocol?.NeedsGCodeStateRefresh(cmd.RawCommand) == true)
        {
            _ = SendCommandAsync("$G", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
        }
    }

    // Returns the command the error answered, when there was one in flight.
    private CommandEntry? HandleCommandError(string message, int? code)
    {
        var cmd = TakeReplyOwner(out _, isError: true);
        if (cmd is null)
        {
            _logger.LogWarning("Controller error for a line sent outside the queue: {Message}", message);
            return null;
        }

        var result = new CommandResult
        {
            Id = cmd.Id,
            Command = cmd.RawCommand,
            DisplayCommand = cmd.DisplayCommand,
            Meta = cmd.Meta,
            Status = "error",
            ErrorMessage = message,
            ErrorCode = code,
            Timestamp = DateTime.UtcNow.ToString("o")
        };

        cmd.Tcs.TrySetResult(result);
        if (!cmd.Internal)
        {
            _pendingCommands.TryRemove(cmd.Id, out _);
            CommandAcknowledged?.Invoke(result);
            // The translator already counted this line's modal words.
            _translator?.OnLineFailed();
        }
        return cmd;
    }

    private string? GetActiveSourceId()
    {
        lock (_activeLock) return _activeCommand?.Meta?.SourceId;
    }

    /// <summary>
    /// Meta of the command currently awaiting an ack, if any. Controller output
    /// arrives while its command is still in flight, so this is what tells the
    /// event bridge whether that output was asked to stay off the terminal.
    /// </summary>
    public CommandMeta? ActiveCommandMeta => EffectiveResponseMeta();

    #endregion

    #region Status Report Parser

    // "x,y,z" + "x,y,z", per axis, 3 decimals. Axes missing from b count as 0.
    private static string AddPositions(string a, string b)
    {
        var aParts = a.Split(',');
        var bParts = b.Split(',');
        var sum = new string[aParts.Length];
        for (var i = 0; i < aParts.Length; i++)
        {
            double.TryParse(aParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var x);
            var y = 0.0;
            if (i < bParts.Length) double.TryParse(bParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
            sum[i] = (x + y).ToString("F3", CultureInfo.InvariantCulture);
        }
        return string.Join(",", sum);
    }

    // Blank lines, and status-report fragments: a real report is one whole
    // "<…>" (the transports split inline reports out of longer lines), so a
    // line with only one of the brackets is a torn report, never a response.
    internal static bool IsControllerNoise(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;
        var opens = line[0] == '<';
        var closes = line[^1] == '>';
        if (opens && closes) return line.Length < 3;
        return opens != closes;
    }

    internal void ParseStatusReport(string data)
    {
        // Remove < and >
        var inner = data[1..^1];
        var parts = inner.Split('|');

        var prevStatus = _lastStatus.Status;
        var hasFsField = false;

        // Reset Pn each report — grblHAL omits it when no pins are active, so
        // absence genuinely means "nothing triggered".
        //
        // Do NOT reset ActiveProbe: `|P:<n>` is a one-shot change notification
        // (grblHAL `report_add_realtime(Report_ProbeId)`, emitted only when the
        // active probe changes). Absence means "unchanged", not "unknown".
        // Resetting per report would snap to -1 every tick and force
        // NormalizePinState into its ambiguous PT fallback.
        _lastStatus.Pn = "";

        // First part is always the machine status. grblHAL appends the alarm
        // code as a substate ("Alarm:11") once it knows it, which is the only
        // way to learn the code when we connect to an already-alarmed board
        // (no ALARM:N line is ever sent for that).
        var stateParts = parts[0].Split(':');
        _lastStatus.Status = stateParts[0];
        if (_offsetReadOwed && string.Equals(stateParts[0], "Idle", StringComparison.OrdinalIgnoreCase))
        {
            _offsetReadOwed = false;
            _ = SendCommandAsync("$#", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
        }
        _lastStatus.AlarmCode = stateParts.Length > 1
            && string.Equals(stateParts[0], "Alarm", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(stateParts[1], out var alarmSub) && alarmSub > 0
            ? alarmSub : null;

        var reportedWPos = false;
        for (var i = 1; i < parts.Length; i++)
        {
            var colonIdx = parts[i].IndexOf(':');
            if (colonIdx < 0) continue;

            var key = parts[i][..colonIdx];
            var value = parts[i][(colonIdx + 1)..];

            switch (key)
            {
                case "Ov":
                    var ovParts = value.Split(',');
                    if (ovParts.Length >= 3)
                    {
                        if (double.TryParse(ovParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var fr)) _lastStatus.FeedrateOverride = fr;
                        if (double.TryParse(ovParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var rp)) _lastStatus.RapidOverride = rp;
                        if (double.TryParse(ovParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var sp)) _lastStatus.SpindleOverride = sp;
                    }
                    break;

                case "T":
                    if (int.TryParse(value, out var tool))
                        _lastStatus.Tool = tool;
                    break;

                case "H":
                    {
                        // grblHAL: H:<homed>,<axes mask>. Only the first field
                        // says whether the machine is homed; the mask alone can
                        // contain a '1' (e.g. 15 for XYZA), which used to read
                        // as "homed" on an un-homed 4-axis machine.
                        var homedField = value.Split(',')[0].Trim();
                        _lastStatus.Homed = int.TryParse(homedField, out var homedFlag) && homedFlag != 0;
                        break;
                    }

                case "FS":
                    hasFsField = true;
                    var fsParts = value.Split(',');
                    if (fsParts.Length >= 1 && double.TryParse(fsParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var feed))
                        _lastStatus.FeedRate = feed;
                    if (fsParts.Length >= 2 && double.TryParse(fsParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var targetRpm))
                        _lastStatus.SpindleRpmTarget = targetRpm;
                    if (fsParts.Length >= 3 && double.TryParse(fsParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var actualRpm))
                        _lastStatus.SpindleRpmActual = actualRpm;
                    break;

                case "A":
                    if (!string.IsNullOrEmpty(value))
                    {
                        _lastStatus.SpindleActive = value.Contains('S') || value.Contains('C');
                        _lastStatus.FloodCoolant = value.Contains('F');
                        _lastStatus.MistCoolant = value.Contains('M');
                    }
                    else
                    {
                        _lastStatus.SpindleActive = false;
                        _lastStatus.FloodCoolant = false;
                        _lastStatus.MistCoolant = false;
                    }
                    break;

                case "Pn":
                    _lastStatus.Pn = value;
                    break;

                case "P":
                    if (int.TryParse(value, out var probe))
                        _lastStatus.ActiveProbe = probe;
                    break;

                case "WCS":
                    _lastStatus.Workspace = value;
                    break;

                case "MPos":
                    _lastStatus.MPos = value;
                    reportedWPos = false;
                    break;

                case "WPos":
                    _lastStatus.WPos = value;
                    reportedWPos = true;
                    break;

                case "WCO":
                    _lastStatus.WCO = value;
                    break;

                case "Bf":
                    var bfParts = value.Split(',');
                    if (bfParts.Length >= 2)
                    {
                        if (int.TryParse(bfParts[0], out var b0)) _lastStatus.Bf[0] = b0;
                        if (int.TryParse(bfParts[1], out var b1)) _lastStatus.Bf[1] = b1;
                    }
                    break;

                case "Ln":
                    if (int.TryParse(value, out var ln))
                        _lastStatus.Ln = ln;
                    break;
            }
        }

        // Delegate Pn normalization to protocol handler (probe/TLS mapping)
        if (_activeProtocol is not null && _lastStatus.Pn.Length > 0)
        {
            var tlsIdx = _settings.GetSetting<int>("tlsIndex", 0);
            _lastStatus.Pn = _activeProtocol.NormalizePinState(_lastStatus.Pn, _lastStatus.ActiveProbe, tlsIdx, _lastStatus.ProbeCount);
        }

        // Protocol-specific post-processing (homing detection, axes from MPos).
        _activeProtocol?.PostProcessStatus(_lastStatus, prevStatus ?? "");

        // Grbl set to report work position ($10 bit 0 clear) sends WPos and
        // no MPos: machine position is WPos + WCO, and everything else (the
        // DRO, the jog clamp, limits) works from MPos.
        if (reportedWPos)
        {
            if (!string.IsNullOrEmpty(_lastStatus.WCO))
                _lastStatus.MPos = AddPositions(_lastStatus.WPos, _lastStatus.WCO);
        }
        // Compute wPos from MPos - WCO (GRBL typically only sends MPos + WCO)
        // V1 client computes work coords client-side, but we store WPos for internal use
        else if (!string.IsNullOrEmpty(_lastStatus.MPos) && !string.IsNullOrEmpty(_lastStatus.WCO))
        {
            var mParts = _lastStatus.MPos.Split(',');
            var wcoParts = _lastStatus.WCO.Split(',');
            var len = Math.Min(mParts.Length, wcoParts.Length);
            var wParts = new string[len];
            for (var i = 0; i < len; i++)
            {
                if (double.TryParse(mParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && double.TryParse(wcoParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var w))
                    wParts[i] = (m - w).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                else
                    wParts[i] = "0.000";
            }
            _lastStatus.WPos = string.Join(",", wParts);
        }

        // Derive SpindleActive from FS: RPM readback (always present)
        // rather than the A: accessory field (which is only re-emitted on
        // change and thus flip-flops). Check both target and actual —
        // either non-zero blocks (target = M3/M4 commanded, actual =
        // physically spinning incl. M5 spin-down). See Pro edition
        // mirror for full rationale.
        // Override / correct with the FS: RPM signal — see Pro edition
        // mirror for full rationale. FS is always present so RPM is
        // authoritative; force clear only when FS is actually there and
        // both are 0 (preserve prior state for rare no-FS frames).
        if (hasFsField)
        {
            _lastStatus.SpindleActive = _lastStatus.SpindleRpmTarget > 0
                                      || _lastStatus.SpindleRpmActual > 0;
        }

        // Check for changes
        var hasChanges = CheckForRelevantChanges();

        if (hasChanges)
            StatusReportReceived?.Invoke(_lastStatus);
    }

    // Track previous values for change detection
    private readonly Dictionary<string, string> _prevFieldValues = new();

    private bool CheckForRelevantChanges()
    {
        var hasChanges = false;
        List<string>? watchedChanges = null;

        foreach (var field in RelevantFields)
        {
            var currentValue = GetFieldValueString(field);
            if (!_prevFieldValues.TryGetValue(field, out var prevValue) || prevValue != currentValue)
            {
                hasChanges = true;

                // Log watched field transitions (skip noisy position/feed data)
                if (prevValue is not null && Array.IndexOf(WatchedStatusFields, field) >= 0)
                {
                    watchedChanges ??= [];
                    watchedChanges.Add($"{field}: \"{prevValue}\" → \"{currentValue}\"");
                }

                _prevFieldValues[field] = currentValue;
            }
        }

        // Also check position strings (MPos, WCO)
        if (!_prevFieldValues.TryGetValue("MPos", out var prevMPos) || prevMPos != _lastStatus.MPos)
        {
            hasChanges = true;
            _prevFieldValues["MPos"] = _lastStatus.MPos;
        }

        if (!_prevFieldValues.TryGetValue("WCO", out var prevWco) || prevWco != _lastStatus.WCO)
        {
            hasChanges = true;
            _prevFieldValues["WCO"] = _lastStatus.WCO;
        }

        var bfStr = string.Join(",", _lastStatus.Bf);
        if (!_prevFieldValues.TryGetValue("Bf", out var prevBf) || prevBf != bfStr)
        {
            hasChanges = true;
            _prevFieldValues["Bf"] = bfStr;
        }

        if (watchedChanges is { Count: > 0 })
        {
            _logger.LogInformation("[STATUS REPORT]\n    Changes: [{Changes}]\n    Raw: {Raw}",
                string.Join(", ", watchedChanges), _rawStatusData);
        }

        return hasChanges;
    }

    private string GetFieldValueString(string field)
    {
        return field switch
        {
            "ActiveProbe" => _lastStatus.ActiveProbe.ToString(),
            "Status" => _lastStatus.Status,
            "FeedRate" => _lastStatus.FeedRate.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            "SpindleRpmTarget" => _lastStatus.SpindleRpmTarget.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            "SpindleRpmActual" => _lastStatus.SpindleRpmActual.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            "FeedrateOverride" => _lastStatus.FeedrateOverride.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            "RapidOverride" => _lastStatus.RapidOverride.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            "SpindleOverride" => _lastStatus.SpindleOverride.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            "Tool" => _lastStatus.Tool.ToString(),
            "ToolLengthSet" => _lastStatus.ToolLengthSet.ToString(),
            "ZeroSetWithoutTlr" => _lastStatus.ZeroSetWithoutTlr.ToString(),
            "Homed" => _lastStatus.Homed.ToString(),
            "Pn" => _lastStatus.Pn,
            "SpindleActive" => _lastStatus.SpindleActive.ToString(),
            "FloodCoolant" => _lastStatus.FloodCoolant.ToString(),
            "MistCoolant" => _lastStatus.MistCoolant.ToString(),
            "Workspace" => _lastStatus.Workspace,
            _ => ""
        };
    }

    private void ParseGCodeModes(string data)
    {
        // [GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F0 S0]
        var content = data[4..^1];
        var modes = content.Split(' ');
        var hasChanges = false;

        var wcsMode = Array.Find(modes, m => m is "G54" or "G55" or "G56" or "G57" or "G58" or "G59");
        if (wcsMode is not null && _lastStatus.Workspace != wcsMode)
        {
            _lastStatus.Workspace = wcsMode;
            hasChanges = true;
        }

        _queuedUnits ??= Array.Find(modes, m => m is "G20" or "G21");

        var toolMode = Array.Find(modes, m => m.Length >= 2 && m[0] == 'T' && char.IsDigit(m[1]));
        if (toolMode is not null && int.TryParse(toolMode[1..], out var toolNumber))
        {
            if (_lastStatus.Tool != toolNumber)
            {
                _lastStatus.Tool = toolNumber;
                hasChanges = true;
            }
        }

        if (hasChanges)
            StatusReportReceived?.Invoke(_lastStatus);
    }

    private void ParseWorkOffset(string data)
    {
        // [G54:0.000,0.000,0.000,0.000]
        if (data.Length < 7) return;
        var workspace = data[1..4]; // "G54" through "G59"
        var value = data[5..^1];    // coordinates after ':'

        var prev = workspace switch
        {
            "G54" => _lastStatus.G54,
            "G55" => _lastStatus.G55,
            "G56" => _lastStatus.G56,
            "G57" => _lastStatus.G57,
            "G58" => _lastStatus.G58,
            "G59" => _lastStatus.G59,
            _ => null
        };

        if (prev == value) return;

        // If the active workspace offset changed, update WCO to stay in sync.
        // WCO = workspaceOffset + G92 + TLO. The G92+TLO portion is unchanged,
        // so newWCO = newOffset + (oldWCO - oldOffset). Controllers that report
        // WCO only every few cycles (classic Grbl, FluidNC) otherwise show the
        // old offset until the next one.
        //
        // Skip recalculation if the current WCO already reflects the new offset
        // (i.e., a 0x87 status report with the real WCO arrived before $#).
        // In that case, recalculating would double-apply the delta and overshoot.
        if (prev is not null && workspace == _lastStatus.Workspace
            && !string.IsNullOrEmpty(_lastStatus.WCO))
        {
            // Skip the delta recompute when an auto status report already
            // updated WCO between G10 detection and this $# response
            // arriving. The existing string-compare below can't catch it
            // (WCO includes TLO/G92 offsets that raw G54 doesn't, so the
            // strings never match on those axes) and applying delta on
            // top of an already-updated WCO doubles it — the "wrong
            // intermediate frame" during G10 L2/L20. Snapshot taken in
            // the G10 handler above.
            var wcoUpdatedSinceG10 = _wcoBeforeG10Refresh is not null
                && _lastStatus.WCO != _wcoBeforeG10Refresh;
            var wcoAlreadyCorrect = wcoUpdatedSinceG10 || _lastStatus.WCO == value;
            if (!wcoAlreadyCorrect)
            {
                var prevParts = prev.Split(',');
                var newParts = value.Split(',');
                var wcoParts = _lastStatus.WCO.Split(',');
                var len = Math.Min(Math.Min(prevParts.Length, newParts.Length), wcoParts.Length);
                var updatedWco = new string[wcoParts.Length];
                Array.Copy(wcoParts, updatedWco, wcoParts.Length);
                for (var i = 0; i < len; i++)
                {
                    if (double.TryParse(prevParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var oldVal)
                        && double.TryParse(newParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var newVal)
                        && double.TryParse(wcoParts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var wcoVal))
                    {
                        updatedWco[i] = (wcoVal + (newVal - oldVal)).ToString("F3", CultureInfo.InvariantCulture);
                    }
                }
                _lastStatus.WCO = string.Join(",", updatedWco);
            }
        }

        switch (workspace)
        {
            case "G54": _lastStatus.G54 = value; break;
            case "G55": _lastStatus.G55 = value; break;
            case "G56": _lastStatus.G56 = value; break;
            case "G57": _lastStatus.G57 = value; break;
            case "G58": _lastStatus.G58 = value; break;
            case "G59": _lastStatus.G59 = value; break;
        }

        // Snapshot has served its purpose for this workspace line — clear
        // so the next unrelated ParseWorkOffset doesn't reuse it.
        _wcoBeforeG10Refresh = null;

        StatusReportReceived?.Invoke(_lastStatus);
    }

    private void TrackOutputPinCommand(string command)
    {
        // M64 Pn — turn ON output pin n
        var m64Match = M64Pattern().Match(command);
        if (m64Match.Success)
        {
            var pinNumber = int.Parse(m64Match.Groups[1].Value);
            if (!_lastStatus.OutputPinsState.Contains(pinNumber))
            {
                _lastStatus.OutputPinsState = [.. _lastStatus.OutputPinsState, pinNumber];
                _lastStatus.OutputPinsState.Sort();
                _logger.LogInformation("Output pin {Pin} turned ON via M64", pinNumber);
                StatusReportReceived?.Invoke(_lastStatus);
            }
            return;
        }

        // M65 Pn — turn OFF output pin n
        var m65Match = M65Pattern().Match(command);
        if (m65Match.Success)
        {
            var pinNumber = int.Parse(m65Match.Groups[1].Value);
            if (_lastStatus.OutputPinsState.Contains(pinNumber))
            {
                _lastStatus.OutputPinsState = _lastStatus.OutputPinsState.Where(p => p != pinNumber).ToList();
                _logger.LogInformation("Output pin {Pin} turned OFF via M65", pinNumber);
                StatusReportReceived?.Invoke(_lastStatus);
            }
        }
    }

    #endregion

    #region Status Polling

    private void StartPolling()
    {
        if (_pollTimer is not null) return;

        var interval = _settings.GetSetting<int>("pollingInterval", 100);
        if (interval < 10) interval = 100;

        _pollCts = new CancellationTokenSource();
        _pollTimer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        _pollTask = PollLoopAsync(_pollCts.Token);
    }

    private void StopPolling()
    {
        _pollCts?.Cancel();
        _pollTimer?.Dispose();
        _pollTimer = null;

        if (_pollTask is not null)
        {
            try { _pollTask.Wait(TimeSpan.FromSeconds(2)); }
            catch { /* best effort */ }
        }

        _pollCts?.Dispose();
        _pollCts = null;
        _pollTask = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await _pollTimer!.WaitForNextTickAsync(ct))
            {
                if (_transport is null || (!IsConnected && !_isVerifying))
                    continue;

                try
                {
                    await SendCommandAsync("?", new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
                }
                catch
                {
                    // Polling failure — continue
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    #endregion

    // One slot per line written, in write order: the controller answers every
    // line (empty ones too) with exactly one ok/error, first in first out. A
    // multi-line entry (a plugin's joined sequence) owns one slot per line and
    // completes on its last reply; a line written outside the queue (coolant/aux
    // bypass, its clear line) owns a null slot whose reply is absorbed. Without
    // this the extra replies completed the commands queued after them early.
    private readonly object _replyLock = new();
    private readonly LinkedList<CommandEntry?> _replySlots = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private async Task WriteTrackedAsync(string data, CommandEntry? owner, CancellationToken ct = default)
    {
        var lines = 0;
        foreach (var c in data) if (c == '\n') lines++;
        await _writeGate.WaitAsync(ct);
        try
        {
            lock (_replyLock)
            {
                for (var i = 0; i < lines; i++) _replySlots.AddLast(owner);
                if (owner is not null) owner.RepliesLeft = lines;
            }
            try
            {
                await _transport!.WriteAsync(data, ct);
            }
            catch
            {
                lock (_replyLock)
                    for (var i = 0; i < lines && _replySlots.Count > 0; i++) _replySlots.RemoveLast();
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // A greeting mid-session means the controller reset (leaving check mode,
    // a reset button, a soft reset): it dropped every line it had not answered,
    // including any written while it restarted. Their replies will never come,
    // so settle them now or the send-and-wait queue stalls on the first one.
    // Lines not written yet stay queued and go out to the restarted controller.
    private void SettleUnansweredLines(string reason)
    {
        List<CommandEntry> lost;
        lock (_replyLock)
        {
            lost = _replySlots.OfType<CommandEntry>().Where(e => !e.Settled).Distinct().ToList();
            _replySlots.Clear();
            foreach (var entry in lost) entry.Settled = true;
        }
        foreach (var entry in lost)
        {
            _logger.LogWarning("No reply for {Command}: {Reason}", entry.RawCommand, reason);
            if (!entry.Internal) _pendingCommands.TryRemove(entry.Id, out _);
            entry.Tcs.TrySetCanceled();
            if (!entry.Internal) EmitCommandAck(entry, "flushed", reason);
        }
    }

    private void DropReplySlots(CommandEntry entry)
    {
        lock (_replyLock)
        {
            for (var node = _replySlots.First; node is not null;)
            {
                var next = node.Next;
                if (ReferenceEquals(node.Value, entry)) _replySlots.Remove(node);
                node = next;
            }
        }
    }

    // The entry a reply belongs to. `settles` is true when this reply finishes
    // it: its last line, or the first error. Null means the reply belongs to
    // nothing waiting (a bypass line, or an entry already settled). With no
    // slots recorded (nothing written since a flush) the active entry takes it,
    // as before.
    private CommandEntry? TakeReplyOwner(out bool settles, bool isError = false)
    {
        settles = false;
        CommandEntry? owner;
        lock (_replyLock)
        {
            if (_replySlots.First is { } head)
            {
                _replySlots.RemoveFirst();
                owner = head.Value;
                if (owner is null || owner.Settled) return null;
                owner.RepliesLeft--;
                if (!isError && owner.RepliesLeft > 0) return owner;
                owner.Settled = true;
                settles = true;
                return owner;
            }
        }
        lock (_activeLock) owner = _activeCommand;
        if (owner is null || owner.Settled) return null;
        owner.Settled = true;
        settles = true;
        return owner;
    }

    private class CommandEntry
    {
        // Replies still owed for this entry's lines, and whether an ok/error
        // has already completed it (see _replySlots).
        public int RepliesLeft { get; set; }
        public bool Settled { get; set; }
        // One line of a translated command (see RunTranslatedAsync): its reply
        // settles only this line, the command reports once at the end.
        public bool Internal { get; init; }
        public string Id { get; init; } = "";
        public string RawCommand { get; init; } = "";
        public string CommandToWrite { get; init; } = "";
        public bool PrependJogCancel { get; init; }
        // _jogCancels when this entry was queued.
        public int JogCancelsSeen { get; init; }
        public CommandMeta? Meta { get; init; }
        public string? DisplayCommand { get; init; }
        public TaskCompletionSource<CommandResult> Tcs { get; init; } = null!;
        // Optional dongle send — see CncController.SendCommandAsync
        // (Pro edition mirror). `(DONGLE:name:payload)` sentinel comment.
        public (string Name, string Payload)? DongleSend { get; init; }
        // Optional hold from a `(DONGLE_WAIT:…)` sentinel, see DongleWait.
        public DongleWait? DongleWait { get; init; }
        // Optional plugin output switched when this line is written.
        public (string PluginId, string Id, bool On)? PluginOutput { get; init; }
    }

    private enum DongleElseBlock { None, Skip, Run }
    private DongleElseBlock _dongleElseBlock = DongleElseBlock.None;
    private bool _dongleElseWaitFailed;

    // True for a line that must not be sent: either marker, or a line inside
    // a block whose wait succeeded. A (DONGLE_ELSE) with no failed `else` wait
    // before it is skipped too, so a failure block can never run by accident.
    private bool SkipForDongleElse(CommandEntry entry)
    {
        if (DongleWait.IsElseMarker(entry.RawCommand))
        {
            _dongleElseBlock = _dongleElseWaitFailed ? DongleElseBlock.Run : DongleElseBlock.Skip;
            _dongleElseWaitFailed = false;
            return true;
        }
        if (DongleWait.IsEndMarker(entry.RawCommand))
        {
            _dongleElseBlock = DongleElseBlock.None;
            return true;
        }
        return _dongleElseBlock == DongleElseBlock.Skip;
    }

    private enum GateAbortState { None, Offered, Armed, Running, Skipping }
    private GateAbortState _gateAbort = GateAbortState.None;
    private TaskCompletionSource? _gateAbortDone;
    private TaskCompletionSource? _gateAbortHold;
    private readonly object _gateAbortLock = new();

    public bool TryArmGateAbort(out Task blockDone)
    {
        lock (_gateAbortLock)
        {
            if (_gateAbort != GateAbortState.Offered) { blockDone = Task.CompletedTask; return false; }
            _gateAbort = GateAbortState.Armed;
            _gateAbortDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            blockDone = _gateAbortDone.Task;
            return true;
        }
    }

    // True for a line that must not be sent: the markers, and the block's
    // lines on Continue. After the block has run on Abort the stream holds
    // here (nothing after it may go out) until the gate's soft reset flushes
    // the queue.
    private async Task<bool> HandleGateAbortLineAsync(CommandEntry entry, CancellationToken ct)
    {
        var line = entry.RawCommand ?? "";
        Task? hold = null;
        lock (_gateAbortLock)
        {
            if (GateAbortBlock.IsOffered(line)) { _gateAbort = GateAbortState.Offered; return true; }
            if (GateAbortBlock.IsStart(line))
            {
                _gateAbort = _gateAbort == GateAbortState.Armed ? GateAbortState.Running : GateAbortState.Skipping;
                return true;
            }
            if (GateAbortBlock.IsEnd(line))
            {
                if (_gateAbort == GateAbortState.Running)
                {
                    _gateAbortHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    hold = _gateAbortHold.Task;
                    _gateAbortDone?.TrySetResult();
                }
                _gateAbort = GateAbortState.None;
                if (hold is null) return true;
            }
            else return _gateAbort == GateAbortState.Skipping;
        }
        _logger.LogInformation("Abort block finished: holding the stream for the reset");
        try { await hold.WaitAsync(ct); } catch (OperationCanceledException) { }
        return true;
    }

    private void ResetGateAbort()
    {
        lock (_gateAbortLock)
        {
            _gateAbort = GateAbortState.None;
            _gateAbortDone?.TrySetResult();
            _gateAbortDone = null;
            _gateAbortHold?.TrySetResult();
            _gateAbortHold = null;
        }
    }

    private void ResetDongleElse()
    {
        _dongleElseBlock = DongleElseBlock.None;
        _dongleElseWaitFailed = false;
    }

    private static string[] SplitLines(string data)
    {
        var lines = data.Replace("\r", "").Split('\n');
        // The terminator of the last line leaves one empty entry behind.
        return lines.Length > 1 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    // Runs a command line by line through the translator: each line is
    // translated only after the previous one was answered, so expressions see
    // the probe result or offset that line produced. The command completes
    // once, after its last line, or fails at the first line that can't run.
    // A wait is a status request or a 0.1 s dwell: about a minute of motion.
    private const int MaxTranslatorWaits = 1200;

    private async Task RunTranslatedAsync(CommandEntry entry, string[] lines, TranslationResult? first,
        IGcodeTranslator translator, CancellationToken ct)
    {
        var index = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var result = i == 0 && first is not null ? first : translator.Translate(lines[i]);
            for (int syncs = 0, waits = 0; result.Kind == TranslationKind.Sync;)
            {
                // Waiting for a move to finish is not a failed read, so it has its own, longer budget.
                if (result.Waiting ? ++waits > MaxTranslatorWaits : syncs++ >= 4)
                {
                    result = TranslationResult.Failed("the controller's state could not be read");
                    break;
                }
                if (result.SyncCommand == "?")
                {
                    if (!await RequestStatusAsync(ct))
                    {
                        FailTranslated(entry, translator, "no status report from the controller", null);
                        return;
                    }
                    result = translator.Translate(lines[i]);
                    continue;
                }
                var synced = await SendTranslatedLineAsync(entry, result.SyncCommand!, ++index, ct);
                if (synced is null) return;
                if (synced.Status != "success")
                {
                    FailTranslated(entry, translator, synced.ErrorMessage, synced.ErrorCode);
                    return;
                }
                result = translator.Translate(lines[i]);
            }

            if (result.Kind == TranslationKind.Fail)
            {
                _logger.LogWarning("{Protocol} can't run '{Line}': {Reason}", _activeProtocol?.Name, lines[i].Trim(), result.Error);
                FailTranslated(entry, translator, $"{result.Error} ({lines[i].Trim()})", null);
                return;
            }

            foreach (var step in result.Steps)
            {
                if (step.Message is { } data)
                {
                    // As if the controller had echoed it.
                    HandleIncomingData(data);
                    continue;
                }
                var reply = await SendTranslatedLineAsync(entry, step.Write!, ++index, ct);
                if (reply is null) return;
                if (reply.Status != "success")
                {
                    FailTranslated(entry, translator, reply.ErrorMessage, reply.ErrorCode);
                    return;
                }
            }
        }
        if (!entry.Tcs.Task.IsCompleted) CompleteUnsent(entry);
    }

    // Asks for a status report and waits until it has been parsed.
    private async Task<bool> RequestStatusAsync(CancellationToken ct)
    {
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _statusWaiter, waiter);
        await _transport!.WriteRawAsync([(byte)'?'], ct);
        var done = await Task.WhenAny(waiter.Task, Task.Delay(TimeSpan.FromSeconds(2), ct));
        return done == waiter.Task;
    }

    // Null when the command was flushed while this line was out.
    private async Task<CommandResult?> SendTranslatedLineAsync(CommandEntry parent, string line, int index, CancellationToken ct)
    {
        var sub = new CommandEntry
        {
            Id = $"{parent.Id}#{index}",
            RawCommand = line,
            CommandToWrite = line + "\n",
            Meta = parent.Meta,
            DisplayCommand = line,
            Internal = true,
            Tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        await WriteTrackedAsync(sub.CommandToWrite, sub, ct);
        LogCommandSent(line, isRealTime: false, parent.Meta);

        var done = await Task.WhenAny(sub.Tcs.Task, parent.Tcs.Task).WaitAsync(ct);
        if (done != sub.Tcs.Task)
        {
            DropReplySlots(sub);
            return null;
        }
        // The controller reset before answering (SettleUnansweredLines): the
        // command it belongs to is flushed with it, like a soft reset does.
        if (sub.Tcs.Task.IsCanceled)
        {
            if (parent.Tcs.TrySetCanceled())
            {
                _pendingCommands.TryRemove(parent.Id, out _);
                EmitCommandAck(parent, "flushed", "controller reset");
            }
            return null;
        }
        return await sub.Tcs.Task;
    }

    private void FailTranslated(CommandEntry entry, IGcodeTranslator translator, string? message, int? code)
    {
        translator.OnLineFailed();
        var result = new CommandResult
        {
            Id = entry.Id,
            Command = entry.RawCommand,
            DisplayCommand = entry.DisplayCommand,
            Meta = entry.Meta,
            Status = "error",
            ErrorMessage = message,
            ErrorCode = code,
            Timestamp = DateTime.UtcNow.ToString("o")
        };
        entry.Tcs.TrySetResult(result);
        CommandAcknowledged?.Invoke(result);
    }

    // Answer a line the controller never sees, as if it had said "ok".
    private void CompleteUnsent(CommandEntry entry)
    {
        var result = new CommandResult
        {
            Id = entry.Id,
            Command = entry.RawCommand,
            DisplayCommand = entry.DisplayCommand,
            Meta = entry.Meta,
            Status = "success",
            Timestamp = DateTime.UtcNow.ToString("o")
        };
        entry.Tcs.TrySetResult(result);
        CommandAcknowledged?.Invoke(result);
    }

    // Last payload fired at each accessory by a (DONGLE:…) sentinel, so a wait
    // that finds the accessory gone can send it again once it is back.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _lastDongleSend =
        new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? AccessoryWaitChanged;

    /// <summary>
    /// Holds the stream until the accessory reports the target. An accessory
    /// that is offline (radio reconnecting) or never arrives (packet lost) gets
    /// one more chance: the UI shows it is being waited for, the last command is
    /// re-sent once it answers, and it is waited for again. False when it still
    /// is not there — the caller pauses the job rather than moving on with, say,
    /// a dust boot still down during a tool change.
    /// </summary>
    private async Task<bool> WaitForDongleAsync(DongleWait dw, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await _dongleDevices!.WaitForValueAsync(dw.Name, dw.Field, dw.Target, dw.Tolerance,
                dw.TimeoutMs, ct);
            if (result is DongleWaitResult.AlreadyThere or DongleWaitResult.Arrived)
            {
                _logger.LogInformation("Dongle wait {Name} {Field}={Target}: {Result} in {Ms} ms",
                    dw.Name, dw.Field, dw.Target, result, sw.ElapsedMilliseconds);
                return true;
            }

            // The plugin's failure block takes over. No re-send: repeating the
            // last command (a clamp release, say) is not a safe default there.
            if (dw.Else)
            {
                _logger.LogWarning("Dongle wait {Name} {Field}={Target}: {Result} after {Ms} ms, running the failure block",
                    dw.Name, dw.Field, dw.Target, result, sw.ElapsedMilliseconds);
                return false;
            }

            _logger.LogWarning("Dongle wait {Name} {Field}={Target}: {Result} after {Ms} ms, waiting for it to answer",
                dw.Name, dw.Field, dw.Target, result, sw.ElapsedMilliseconds);
            AccessoryWaitChanged?.Invoke(dw.Name);
            try
            {
                var deadline = Environment.TickCount64 + dw.TimeoutMs;
                while (_dongleDevices.GetDevice(dw.Name) is not { Connected: true }
                       && Environment.TickCount64 < deadline)
                    await Task.Delay(100, ct);

                if (_dongleDevices.GetDevice(dw.Name) is { Connected: true })
                {
                    if (_lastDongleSend.TryGetValue(dw.Name, out var payload))
                        await _dongleDevices.SendAsync(dw.Name, payload);
                    result = await _dongleDevices.WaitForValueAsync(dw.Name, dw.Field, dw.Target, dw.Tolerance,
                        dw.TimeoutMs, ct);
                }
            }
            finally
            {
                AccessoryWaitChanged?.Invoke("");
            }

            var ok = result is DongleWaitResult.AlreadyThere or DongleWaitResult.Arrived;
            if (ok)
                _logger.LogInformation("Dongle wait {Name} {Field}={Target}: {Result} after resend, {Ms} ms",
                    dw.Name, dw.Field, dw.Target, result, sw.ElapsedMilliseconds);
            else
                _logger.LogWarning("Dongle wait {Name} {Field}={Target}: still {Result} after {Ms} ms, pausing",
                    dw.Name, dw.Field, dw.Target, result, sw.ElapsedMilliseconds);
            return ok;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Dongle wait {Name} failed, pausing", dw.Name);
            return false;
        }
    }
}
