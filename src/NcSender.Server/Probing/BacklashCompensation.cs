using System.Globalization;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Probing;

/// <summary>
/// grblHAL's backlash settings ($160 X, $161 Y, $162 Z; mm). They only exist in
/// firmware built with ENABLE_BACKLASH_COMPENSATION, which is off by default.
/// Always asks the controller: the firmware cache can hold values from before.
/// </summary>
public class BacklashCompensation(ICncController controller, IServerContext context, IFirmwareService firmware)
{
    public const double Max = 1;
    private const string Axes = "XYZ";
    private const int FirstSetting = 160;

    public async Task<BacklashCompensationResponse> ReadAsync()
    {
        if (!controller.IsConnected)
            throw new InvalidOperationException("Controller not connected");
        if (controller.ActiveProtocol?.CacheKey is { } protocol && protocol != "grblhal")
            return new BacklashCompensationResponse(false, []);

        var values = new Dictionary<string, double>();
        var answered = false;
        void OnData(string data, string? _)
        {
            var parts = data.Trim().Split('=', 2);
            if (parts.Length != 2 || !parts[0].StartsWith('$') || !int.TryParse(parts[0][1..], out var id)) return;
            answered = true;
            if (id >= FirstSetting && id < FirstSetting + Axes.Length
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                values[Axes[id - FirstSetting].ToString()] = value;
        }

        controller.DataReceived += OnData;
        try
        {
            await SendAsync("$$");
        }
        finally
        {
            controller.DataReceived -= OnData;
        }

        if (!answered) throw new InvalidOperationException("The controller did not report its settings");
        return new BacklashCompensationResponse(values.Count > 0, values);
    }

    public async Task<BacklashCompensationResponse> WriteAsync(Dictionary<string, double> values)
    {
        if (values.Count == 0 || values.Any(v => v.Key.Length != 1 || !Axes.Contains(v.Key[0]) || !(v.Value is >= 0 and <= Max)))
            throw new InvalidOperationException($"Backlash must be from 0 to {Max} mm, for X, Y or Z");

        var before = await ReadAsync();
        if (values.Keys.FirstOrDefault(axis => !before.Values.ContainsKey(axis)) is { } missing)
            throw new InvalidOperationException($"This controller has no backlash setting for {missing}");

        foreach (var (axis, value) in values)
        {
            if (context.State.MachineState.IsProbing || controller.LastStatus.Status != "Idle")
                throw new InvalidOperationException("The machine has to be idle");
            await SendAsync(FormattableString.Invariant($"${Id(axis)}={value:F3}"));
        }

        var after = await ReadAsync();
        var cached = await firmware.GetCachedAsync();
        foreach (var (axis, value) in after.Values)
            if (cached?.Settings.TryGetValue(Id(axis).ToString(), out var setting) == true)
                setting.Value = value.ToString("F3", CultureInfo.InvariantCulture);

        if (values.FirstOrDefault(v => !after.Values.TryGetValue(v.Key, out var now) || Math.Abs(now - v.Value) > 0.0006) is { Key: { } wrong })
            throw new InvalidOperationException($"The controller did not keep the new value for {wrong}");
        return after;
    }

    private static int Id(string axis) => FirstSetting + Axes.IndexOf(axis[0]);

    private async Task SendAsync(string command)
    {
        using var timeout = new CancellationTokenSource(20000);
        try
        {
            var result = await controller.SendCommandAsync(command,
                new CommandOptions { Meta = new CommandMeta { SourceId = "system", Silent = command == "$$" } }, timeout.Token);
            if (result.Status == "error")
                throw new InvalidOperationException(result.ErrorMessage ?? $"The controller refused {command}");
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException($"The controller did not answer {command}");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}
