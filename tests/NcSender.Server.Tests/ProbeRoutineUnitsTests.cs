using System.Text.RegularExpressions;
using NcSender.Server.Probing.Strategies;

namespace NcSender.Server.Tests;

/// <summary>
/// Probe routines are written in mm. On a controller left in G20 every move
/// has to run under G21 (a mm distance read as inches drives into the limits),
/// and the routine hands the controller back in G20.
/// </summary>
public class ProbeRoutineUnitsTests
{
    public static TheoryData<string, List<string>> Routines()
    {
        var data = new TheoryData<string, List<string>>();
        foreach (var corner in new[] { "TopLeft", "TopRight", "BottomLeft", "BottomRight" })
        {
            data.Add($"standard block XYZ {corner}", StandardBlockStrategy.GetXYZProbeRoutine(corner));
            data.Add($"standard block XY {corner}", StandardBlockStrategy.GetXYProbeRoutine(corner));
            data.Add($"3D probe XYZ {corner}", ThreeDProbeStrategy.GetXYZProbeRoutine(corner));
            data.Add($"3D probe XY {corner}", ThreeDProbeStrategy.GetXYProbeRoutine(corner));
            data.Add($"AutoZero Touch XYZ {corner}", AutoZeroTouchStrategy.GetXYZProbeRoutine(corner));
            data.Add($"BitZero XYZ {corner}", BitZeroStrategy.GetXYZProbeRoutine(corner));
        }
        data.Add("standard block Z", StandardBlockStrategy.GetZProbeRoutine());
        data.Add("3D probe Z", ThreeDProbeStrategy.GetZProbeRoutine());
        data.Add("3D probe centre outer, Z first", ThreeDProbeStrategy.GetCenterOuterRoutine(50, 50, probeZFirst: true));
        data.Add("3D probe centre inner", ThreeDProbeStrategy.GetCenterInnerRoutine(50, 50));
        return data;
    }

    [Theory]
    [MemberData(nameof(Routines))]
    public void EveryMoveRunsInMm_AndInchesComeBack(string name, List<string> routine)
    {
        var metric = false;        // the controller starts in G20
        var saved = (bool?)null;
        foreach (var raw in routine)
        {
            var line = Regex.Replace(raw, @"\([^)]*\)", "").Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#<return_units>", StringComparison.Ordinal)) { saved = metric; continue; }
            if (line.Contains("G[#<return_units>]"))
            {
                Assert.True(saved.HasValue, $"{name}: units restored before they were saved");
                metric = saved!.Value;
                continue;
            }
            if (Regex.IsMatch(line, @"\bG21\b")) metric = true;
            if (Regex.IsMatch(line, @"\bG20\b")) metric = false;
            if (Regex.IsMatch(line, @"\bG(0|1|38\.[2-5])\b") && Regex.IsMatch(line, @"[XYZ]"))
                Assert.True(metric, $"{name}: '{raw}' runs while the controller is in inches");
        }
        Assert.False(metric, $"{name}: the controller is left in mm");
    }
}
