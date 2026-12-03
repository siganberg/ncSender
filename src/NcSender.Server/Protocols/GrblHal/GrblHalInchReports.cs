using System.Globalization;
using System.Text.RegularExpressions;

namespace NcSender.Server.Protocols.GrblHal;

/// <summary>
/// With $13=1 grblHAL reports positions, offsets, probe results and feed in
/// inches. Everything in ncSender reads them as mm, so they are converted here
/// as they come in and the user's $13 is left alone.
/// <para>
/// grblHAL prints a length in inches with four decimals. A rotary axis stays
/// in degrees with three, so a value is converted only when it has four.
/// </para>
/// </summary>
public sealed partial class GrblHalInchReports
{
    /// <summary>$13=1: reports come in inches.</summary>
    public bool Inches { get; private set; }

    /// <summary>
    /// A "$13=n" line: the controller listing its setting, or a command that
    /// set it. True when it changed what is known, so values read before it
    /// (work offsets, WCO) have to be read again.
    /// </summary>
    public bool Observe(string line)
    {
        if (SettingPattern().Match(line) is not { Success: true } m) return false;
        var inches = m.Groups[1].Value.TrimStart('0').Length > 0;
        if (inches == Inches) return false;
        Inches = inches;
        return true;
    }

    /// <summary>A controller line with its lengths in mm.</summary>
    public string Convert(string line)
    {
        if (!Inches || line.Length < 3) return line;
        if (line[0] == '<' && line[^1] == '>')
        {
            var fields = line[1..^1].Split('|');
            for (var i = 1; i < fields.Length; i++)
            {
                var colon = fields[i].IndexOf(':');
                if (colon < 0) continue;
                var key = fields[i][..colon];
                var values = fields[i][(colon + 1)..];
                fields[i] = key switch
                {
                    "MPos" or "WPos" or "WCO" or "DTG" => $"{key}:{LengthsToMm(values)}",
                    "FS" or "F" => $"{key}:{RateToMm(values)}",
                    _ => fields[i],
                };
            }
            return "<" + string.Join('|', fields) + ">";
        }
        if (line[0] != '[' || line[^1] != ']') return line;
        if (line.StartsWith("[GC:", StringComparison.Ordinal))
            return GcFeedPattern().Replace(line, m => " F" + RateToMm(m.Groups[1].Value), 1);
        if (OffsetReportPattern().Match(line) is { Success: true } o)
            return $"[{o.Groups[1].Value}:{LengthsToMm(o.Groups[2].Value)}{o.Groups[3].Value}]";
        // [T:<id>|<offsets>|<radius>|…] tool table entry.
        if (line.StartsWith("[T:", StringComparison.Ordinal))
        {
            var parts = line[1..^1].Split('|');
            for (var i = 1; i < parts.Length && i <= 2; i++) parts[i] = LengthsToMm(parts[i]);
            return "[" + string.Join('|', parts) + "]";
        }
        return line;
    }

    // Comma-separated lengths. Only the ones printed as inches are converted.
    private static string LengthsToMm(string values)
    {
        var parts = values.Split(',');
        for (var i = 0; i < parts.Length; i++)
        {
            var dot = parts[i].IndexOf('.');
            if (dot < 0 || parts[i].Length - dot - 1 != 4) continue;
            if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                parts[i] = (v * 25.4).ToString("0.000", CultureInfo.InvariantCulture);
        }
        return string.Join(',', parts);
    }

    // The feed is the first value; a spindle speed may follow it.
    private static string RateToMm(string values)
    {
        var comma = values.IndexOf(',');
        var first = comma < 0 ? values : values[..comma];
        if (!double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return values;
        return (v * 25.4).ToString("0", CultureInfo.InvariantCulture) + (comma < 0 ? "" : values[comma..]);
    }

    [GeneratedRegex(@"^\$13=(\d+)\s*$")]
    private static partial Regex SettingPattern();

    // [PRB:x,y,z:1], [G54:x,y,z] .. [G59.3:], [G28:], [G30:], [G92:], [HOME:x,y,z:7], [TLO:z], [TLR:z].
    [GeneratedRegex(@"^\[(PRB|HOME|TLO|TLR|G5[4-9](?:\.[1-3])?|G28|G30|G92):([-0-9.,]+)(:.*)?\]$")]
    private static partial Regex OffsetReportPattern();

    [GeneratedRegex(@" F([0-9.]+)")]
    private static partial Regex GcFeedPattern();
}
