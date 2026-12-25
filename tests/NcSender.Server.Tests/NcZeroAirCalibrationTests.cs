using System.Text.Json.Nodes;
using NcSender.Server.Probing;
using NcSender.Server.Probing.Strategies;

namespace NcSender.Server.Tests;

// The ncZeroAir Probe's saved sizes, as its routines use them.
public class NcZeroAirCalibrationTests
{
    [Fact]
    public void ASavedCalibration_IsUsed_AndTurnsWithTheCorner()
    {
        var saved = new JsonObject { ["top"] = 25.3, ["floor"] = 5.2, ["centreA"] = 20.1, ["centreB"] = 19.9, ["sideA"] = 10.05, ["sideB"] = 9.95 };
        var d = NcZeroAirDimensions.FromSetting(saved);

        Assert.Equal((20.1, 19.9), d.Centre("BottomLeft"));
        Assert.Equal((19.9, 20.1), d.Centre("BottomRight"));
        Assert.Equal((20.1, 19.9), d.Centre("TopRight"));
        Assert.Equal((9.95, 10.05), d.Side("TopLeft"));

        var hole = NcZeroAirStrategy.GetHoleXYZProbeRoutine("BottomRight", d);
        Assert.Contains("G10 L20 Z5.2", hole);
        Assert.Contains("G10 L20 X-19.9 Y20.1", hole);
        Assert.Contains("G10 L20 Z25.3", NcZeroAirStrategy.GetUpsideDownZProbeRoutine(d));
    }

    [Fact]
    public void ACalibrationFarFromTheDrawing_IsIgnored()
    {
        var saved = new JsonObject { ["top"] = 31, ["floor"] = 5, ["centreA"] = 20, ["centreB"] = 20, ["sideA"] = 10, ["sideB"] = 10 };
        Assert.Equal(NcZeroAirDimensions.Nominal, NcZeroAirDimensions.FromSetting(saved));
        Assert.Equal(NcZeroAirDimensions.Nominal, NcZeroAirDimensions.FromSetting(null));
    }
}
