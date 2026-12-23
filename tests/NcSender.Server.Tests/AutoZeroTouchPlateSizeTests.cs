using System.Text.Json;
using NcSender.Server.Probing;
using Xunit;

namespace NcSender.Server.Tests;

/// <summary>The AutoZero Touch plate size the user entered under Adjust reaches the G-code.</summary>
public class AutoZeroTouchPlateSizeTests
{
    private static Dictionary<string, JsonElement> Opts(string axis, double? thickness = null, double? pocket = null)
    {
        var json = $$"""{"probeType":"autozero-touch","probingAxis":"{{axis}}","selectedCorner":"BottomLeft","selectedBitDiameter":"Auto"{{(thickness is { } t ? $",\"aztPlateThickness\":{t}" : "")}}{{(pocket is { } p ? $",\"aztPocketSize\":{p}" : "")}}}""";
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
    }

    [Fact]
    public void StandardPlate_WhenNothingIsAdjusted()
    {
        var (code, errors) = ProbeCommandGenerator.GenerateCommands(Opts("XYZ"));
        Assert.Empty(errors);
        Assert.Contains("G10 L20 Z5", code);
        Assert.Contains("G10 L20 X22.5 Y22.5", code);
    }

    [Fact]
    public void MeasuredPlate_SetsZeroFromItsOwnSize()
    {
        var (code, errors) = ProbeCommandGenerator.GenerateCommands(Opts("XYZ", 4.84, 45.2));
        Assert.Empty(errors);
        Assert.Contains("G10 L20 Z4.84", code);
        Assert.Contains("G10 L20 X22.6 Y22.6", code);
    }

    [Theory]
    [InlineData(0.5, 45)]
    [InlineData(5, 60)]
    public void SizesOutsideTheLimits_AreRefused(double thickness, double pocket)
    {
        var (code, errors) = ProbeCommandGenerator.GenerateCommands(Opts("Z", thickness, pocket));
        Assert.NotEmpty(errors);
        Assert.Empty(code);
    }

    [Fact]
    public void BitWiderThanThePocket_IsRefused()
    {
        var opts = Opts("XY");
        opts["selectedBitDiameter"] = JsonSerializer.SerializeToElement("3175");
        var (_, errors) = ProbeCommandGenerator.GenerateCommands(opts);
        Assert.Contains(errors, e => e.Contains("does not fit"));
    }
}
