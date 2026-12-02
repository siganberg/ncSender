using System.Text.Json;
using NcSender.Server.Probing;

namespace NcSender.Server.Tests;

// Carbide 3D BitZero V2: a plate 13.42 mm thick hooked over a corner, with a
// 14.7 mm bore whose centre is over the material's corner.
public class BitZeroProbeTests
{
    private static List<string> Generate(string axis, string corner = "BottomLeft", string? side = null)
    {
        var json = $$"""
            {"probeType":"bitzero","probingAxis":"{{axis}}","selectedCorner":"{{corner}}","selectedSide":"{{side}}","standardBlockBitDiameter":6}
            """;
        var (commands, errors) = ProbeCommandGenerator.GenerateCommands(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);
        Assert.Empty(errors);
        return commands;
    }

    [Fact]
    public void Z_ZeroesOnTheTopFace_AndParksThreeAbove()
    {
        var code = Generate("Z");
        var set = code.IndexOf("G10 L20 Z13.42");
        Assert.True(set > 0);
        Assert.Equal("G0 Z3", code[set + 1]);
    }

    [Theory]
    [InlineData("BottomLeft")]
    [InlineData("BottomRight")]
    [InlineData("TopLeft")]
    [InlineData("TopRight")]
    public void XY_TheBoresCentreIsTheCorner_OnEveryCorner(string corner)
    {
        var code = Generate("XY", corner);
        Assert.Contains("G10 L20 X0 Y0", code);
        // Both walls on both axes, and the tool stops halfway between each pair.
        Assert.Contains("G0 X[[#<X1>-#<X2>]/2]", code);
        Assert.Contains("G0 Y[[#<Y1>-#<Y2>]/2]", code);
        // The seek never asks for more than the bore is wide.
        Assert.Contains("G38.2 X8.35 F300", code);
        Assert.Contains("G38.2 X-15.7 F300", code);
        // Z is unknown: the tool stays in the bore.
        Assert.DoesNotContain(code, l => l.StartsWith('G') && l.Contains('Z'));
    }

    [Theory]
    [InlineData("BottomLeft", "G0 X10.607 Y10.607")]
    [InlineData("BottomRight", "G0 X-10.607 Y10.607")]
    [InlineData("TopLeft", "G0 X10.607 Y-10.607")]
    [InlineData("TopRight", "G0 X-10.607 Y-10.607")]
    public void XYZ_DoesTheBore_ThenLiftsAndGoesDiagonallyOntoThePlateForZ(string corner, string over)
    {
        var code = Generate("XYZ", corner);
        var xy = code.IndexOf("G10 L20 X0 Y0");
        Assert.True(xy > 0);
        // Out of the bore before anything moves sideways.
        Assert.Equal("G0 Z15", code[xy + 1]);
        Assert.Equal(over, code[xy + 2]);
        Assert.Equal("G38.2 Z-20 F200", code[xy + 3]);
        var z = code.IndexOf("G10 L20 Z13.42");
        Assert.True(z > xy);
        // Ends over the corner, above the probe, and does not come down again.
        Assert.Equal("G90", code[z + 1]);
        Assert.Equal("G0 Z16.42", code[z + 2]);
        Assert.Equal("G0 X0 Y0", code[z + 3]);
        Assert.DoesNotContain(code.Skip(z + 3), l => l.Contains('Z'));
    }

    [Fact]
    public void X_UsesTheLipsOuterSide_LikeATouchPlate()
    {
        var code = Generate("X", side: "Left");
        // 3.1 mm side plus half the 6 mm bit.
        Assert.Contains("G10 L20 X-6.1", code);
        Assert.DoesNotContain(code, l => l.Contains("#<X1>"));
    }

    [Fact]
    public void Y_UsesTheLipsOuterSide_LikeATouchPlate()
    {
        var code = Generate("Y", side: "Front");
        Assert.Contains("G10 L20 Y-6.1", code);
    }
}
