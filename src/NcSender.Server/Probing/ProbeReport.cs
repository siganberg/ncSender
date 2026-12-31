using System.Globalization;

namespace NcSender.Server.Probing;

/// <summary>The controller's <c>[PRB:x,y,z:1]</c> line: where the probe tripped, in machine mm.</summary>
internal static class ProbeReport
{
    /// <summary>True for a PRB line; the position is null when the probe did not trip or it can't be read.</summary>
    public static bool TryParse(string data, out double[]? position)
    {
        position = null;
        var line = data.Trim();
        if (!line.StartsWith("[PRB:", StringComparison.Ordinal) || !line.EndsWith(']')) return false;
        var body = line[5..^1];
        var colon = body.LastIndexOf(':');
        if (colon < 0) return false;
        if (body[(colon + 1)..].Trim() != "1") return true;
        var parts = body[..colon].Split(',');
        var values = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return true;
        position = values;
        return true;
    }
}
