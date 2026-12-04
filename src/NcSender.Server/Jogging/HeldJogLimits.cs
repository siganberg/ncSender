using System.Globalization;
using System.Text.RegularExpressions;
using NcSender.Core.Models;

namespace NcSender.Server.Jogging;

/// <summary>
/// A held jog asks for the axis's whole travel and relies on the controller to
/// stop it at the soft limit. grblHAL does that only with Limit jog commands
/// ($40) on; with it off and soft limits ($20) on it rejects the jog (error:15)
/// and nothing moves. Then the jog is sent to the limit instead, as a machine
/// position, so a status report that lags can't put its end past the limit.
/// Controllers without $40 are left alone: classic Grbl's jogs are shortened by
/// its translator.
/// </summary>
internal static partial class HeldJogLimits
{
    private const double Margin = 0.01;

    public static string Apply(string command, MachineState state, IReadOnlyDictionary<string, FirmwareSetting>? settings)
    {
        if (settings is null || !state.Homed) return command;
        double? Setting(string id) => settings.TryGetValue(id, out var s)
            && double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        if (Setting("40") is not 0 || (Setting("20") ?? 0) == 0) return command;

        var body = command.Trim();
        if (!body.StartsWith("$J=", StringComparison.OrdinalIgnoreCase) || !Incremental().IsMatch(body)
            || OtherAxis().IsMatch(body)) return command;

        // grblHAL's work envelope (limits_set_work_envelope): machine positions
        // run from -travel to 0, or from 0 to +travel for an axis that homes to
        // its min ($23) with Set machine origin to 0 ($22 bit 3). With hard
        // limits on it ends the homing pull-off ($27) short of the switches.
        var zeroAtHome = ((int)(Setting("22") ?? 0) & 8) != 0;
        var homesToMin = (int)(Setting("23") ?? 0);
        var pulloff = ((int)(Setting("21") ?? 0) & 1) != 0 ? Setting("27") ?? 0 : 0;

        var inches = Inches().IsMatch(body);
        var scale = inches ? 25.4 : 1.0;
        var mpos = state.MPos.Split(',');
        var moves = new List<(char Axis, double Pos, double Distance)>();
        var part = 1.0;   // how much of the jog fits, along its line
        foreach (Match m in AxisWord().Matches(body))
        {
            var letter = char.ToUpperInvariant(m.Groups[1].Value[0]);
            var axis = letter - 'X';
            if (axis >= mpos.Length
                || !double.TryParse(mpos[axis], NumberStyles.Float, CultureInfo.InvariantCulture, out var pos)
                || !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var distance))
                return command;
            distance *= scale;
            moves.Add((letter, pos, distance));

            var travel = Setting((130 + axis).ToString(CultureInfo.InvariantCulture)) ?? 0;
            if (travel <= 0 || distance == 0) continue;
            var fromZero = zeroAtHome && (homesToMin & (1 << axis)) != 0;
            // Not where this layout puts the machine: leave it to the controller.
            if (pos < (fromZero ? 0 : -travel) - 0.5 || pos > (fromZero ? travel : 0) + 0.5) return command;
            var min = fromZero ? 0 : -travel + pulloff;
            var max = fromZero ? travel - pulloff : zeroAtHome ? 0 : -pulloff;
            var target = pos + distance;
            if (target >= min && target <= max) continue;
            var room = distance > 0 ? max - Margin - pos : pos - min - Margin;
            part = Math.Min(part, Math.Max(0, room) / Math.Abs(distance));
        }
        if (moves.Count == 0 || part >= 1) return command;

        // At the limit already: a jog of no length, which the controller accepts.
        var blocked = moves.All(m => Math.Abs(m.Distance * part) < 0.001);
        var format = inches ? "0.####" : "0.###";
        var words = string.Join(' ', moves.Select(m => m.Axis
            + (blocked ? 0 : (m.Pos + m.Distance * part) / scale).ToString(format, CultureInfo.InvariantCulture)));
        var feed = Feed().Match(body);
        return $"$J={(inches ? "G20" : "G21")} {(blocked ? "G91" : "G53 G90")} {words}{(feed.Success ? " " + feed.Value : "")}";
    }

    [GeneratedRegex(@"G91(?![\d.])", RegexOptions.IgnoreCase)]
    private static partial Regex Incremental();

    [GeneratedRegex(@"G20(?![\d.])", RegexOptions.IgnoreCase)]
    private static partial Regex Inches();

    [GeneratedRegex(@"([XYZ])\s*([-+]?\d*\.?\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AxisWord();

    [GeneratedRegex(@"[ABCUVW]\s*[-+.\d]", RegexOptions.IgnoreCase)]
    private static partial Regex OtherAxis();

    [GeneratedRegex(@"F\s*\d*\.?\d+", RegexOptions.IgnoreCase)]
    private static partial Regex Feed();
}
