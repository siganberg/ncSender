using System.Text.Json;
using System.Text.Json.Nodes;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Probing;

public class ProbeService : IProbeService
{
    private readonly ICncController _controller;
    private readonly IServerContext _context;
    private readonly IBroadcaster _broadcaster;
    private readonly ILogger<ProbeService> _logger;
    private readonly ISettingsManager? _settings;

    public ProbeService(
        ICncController controller,
        IServerContext context,
        IBroadcaster broadcaster,
        ILogger<ProbeService> logger,
        ISettingsManager? settings = null)
    {
        _settings = settings;
        _controller = controller;
        _context = context;
        _broadcaster = broadcaster;
        _logger = logger;
    }

    public async Task<ProbeResult> StartAsync(Dictionary<string, JsonElement>? options, List<string>? commands)
    {
        if (!_controller.IsConnected)
            throw new InvalidOperationException("Controller not connected");

        // Generate commands from options if not provided
        if (commands is null or { Count: 0 })
        {
            options = WithCalibration(options);
            var (generated, errors) = ProbeCommandGenerator.GenerateCommands(options);
            if (errors.Count > 0)
                throw new InvalidOperationException(string.Join("; ", errors));
            commands = generated;
        }

        var measurement = CenterMeasurement.For(commands,
            options is null ? 2 : ProbeCommandGenerator.GetDouble(options, "toolDiameter", 2));
        var backlash = BacklashMeasurement.For(commands);
        Action<string, string?>? onData = measurement is null && backlash is null ? null : (data, _) =>
        {
            if (data is null) return;
            measurement?.OnData(data);
            backlash?.OnData(data);
        };
        if (onData is not null) _controller.DataReceived += onData;

        _context.State.MachineState.IsProbing = true;
        _context.UpdateSenderStatus();
        await _broadcaster.Broadcast("server-state-updated", _context.State, NcSenderJsonContext.Default.ServerState);

        _logger.LogInformation("Probe operation started");

        try
        {
            foreach (var cmd in commands)
            {
                var trimmed = cmd.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                measurement?.OnCommand(trimmed);
                backlash?.OnCommand(trimmed);

                var result = await _controller.SendCommandAsync(trimmed, new CommandOptions
                {
                    Meta = new CommandMeta { SourceId = "probe" }
                });

                // A rejected line leaves the routine half done (units, offsets,
                // the probe's retract), so nothing after it may run: a controller
                // that keeps executing after an error would move from the wrong
                // state.
                if (result.Status == "error")
                    throw new InvalidOperationException(
                        $"Probing stopped: the controller rejected '{trimmed}' ({result.ErrorMessage ?? "error"})");
            }

            return measurement?.Result() ?? backlash?.Result() ?? new ProbeResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Probe operation failed");
            throw;
        }
        finally
        {
            if (onData is not null) _controller.DataReceived -= onData;
            _context.State.MachineState.IsProbing = false;
            _context.UpdateSenderStatus();
            await _broadcaster.Broadcast("server-state-updated", _context.State, NcSenderJsonContext.Default.ServerState);
        }
    }

    /// <summary>Adds an ncZeroAir Probe's saved sizes to its run, for the client and the pendant alike.</summary>
    private Dictionary<string, JsonElement>? WithCalibration(Dictionary<string, JsonElement>? options)
    {
        if (_settings is null || options is null) return options;
        if (!options.TryGetValue("probeType", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "nczeroair")
            return options;
        var sized = new Dictionary<string, JsonElement>(options);
        NcZeroAirDimensions.FromSetting(_settings.GetSetting(NcZeroAirDimensions.SettingKey) as JsonObject).AddTo(sized);
        return sized;
    }

    public void Stop()
    {
        _context.State.MachineState.IsProbing = false;
        _context.UpdateSenderStatus();
        _ = _broadcaster.Broadcast("server-state-updated", _context.State, NcSenderJsonContext.Default.ServerState);
        _logger.LogInformation("Probe operation stopped");

        if (_controller.IsConnected)
        {
            // Send soft reset to stop probe
            _ = _controller.SendCommandAsync("\x18", new CommandOptions
            {
                Meta = new CommandMeta { SourceId = "system", Silent = true }
            });
        }
    }
}
