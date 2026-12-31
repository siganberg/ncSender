using NcSender.Core.Models;
using NcSender.Server.Probing.Strategies;

namespace NcSender.Server.Probing;

/// <summary>
/// Reads the backlash off a <see cref="BacklashStrategy"/> run. Each cycle
/// touches a surface and backs off until the probe lets go. The motor turns
/// through the slack before the axis follows, so the release is reported that
/// much past the touch. The probe's own play is in the figure too.
/// </summary>
internal sealed class BacklashMeasurement
{
    private readonly int _axis;
    private readonly int _direction;
    private readonly Lock _lock = new();
    private readonly List<double> _touches = [];
    private readonly List<double> _readings = [];
    private bool _releasing;
    private bool _found;
    private double? _touch;

    private BacklashMeasurement(int axis, int direction)
    {
        _axis = axis;
        _direction = direction;
    }

    /// <summary>A measurement for a backlash routine, or null for any other.</summary>
    public static BacklashMeasurement? For(IReadOnlyList<string> commands)
    {
        var name = commands.Count > 0 ? commands[0].Trim() : "";
        foreach (var approach in BacklashStrategy.Approaches)
            if (name == BacklashStrategy.Title(approach))
                return new BacklashMeasurement("XYZ".IndexOf(approach[0]), approach[1] == '-' ? -1 : 1);
        return null;
    }

    /// <summary>A routine line about to be sent.</summary>
    public void OnCommand(string command)
    {
        lock (_lock) _releasing = command.StartsWith("G38.4", StringComparison.Ordinal);
    }

    /// <summary>A line from the controller.</summary>
    public void OnData(string data)
    {
        if (!ProbeReport.TryParse(data, out var position)) return;
        lock (_lock)
        {
            double? at = position is not null && position.Length > _axis ? position[_axis] : null;
            if (!_releasing)
            {
                _touch = at;
                return;
            }
            // The first touch is the fast one that finds the surface.
            if (_found && _touch is { } touch && at is { } release)
            {
                _touches.Add(touch);
                _readings.Add(Math.Round((touch - release) * _direction, 4));
            }
            _found = true;
            _touch = null;
        }
    }

    public ProbeResult Result()
    {
        lock (_lock)
            return new ProbeResult
            {
                BacklashReadings = [.. _readings],
                TouchSpread = _touches.Count > 0 ? Math.Round(_touches.Max() - _touches.Min(), 4) : null,
                TouchPosition = _touches.Count > 0 ? Math.Round(_touches.Average(), 3) : null
            };
    }
}
