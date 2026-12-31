using System.Text.Json;
using System.Text.Json.Serialization;

namespace NcSender.Core.Models;

public class ProbeStartRequest
{
    public Dictionary<string, JsonElement>? Options { get; set; }
    public List<string>? Commands { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// What a probe run measured. Center probing reports the size between the
/// touched walls (mm, the probe tip accounted for); null when the routine
/// doesn't measure one.
/// </summary>
public class ProbeResult
{
    public double? MeasuredX { get; set; }
    public double? MeasuredY { get; set; }

    /// <summary>A backlash run's slack at each touch, mm; null for any other routine.</summary>
    public IReadOnlyList<double>? BacklashReadings { get; set; }
    /// <summary>How far apart a backlash run's touches of the one surface were, mm.</summary>
    public double? TouchSpread { get; set; }
    /// <summary>Where on its axis a backlash run touched, machine mm.</summary>
    public double? TouchPosition { get; set; }
}
