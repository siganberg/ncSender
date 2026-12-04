using NcSender.Core.Models;
using NcSender.Server.Jogging;

namespace NcSender.Server.Tests;

public class HeldJogLimitsTests
{
    private static string Apply(string command, string mpos, string overrides = "", bool homed = true)
    {
        var settings = "20=1,21=0,22=1,23=0,27=2,40=0,130=1224,131=805,132=200"
            .Split(',').Concat(overrides.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Split('='))
            .GroupBy(s => s[0])
            .ToDictionary(g => g.Key, g => new FirmwareSetting { Value = g.Last()[1] });
        return HeldJogLimits.Apply(command, new MachineState { MPos = mpos, Homed = homed }, settings);
    }

    [Theory]
    [InlineData("$J=G21 G91 X1224 F3000", "$J=G21 G53 G90 X-0.01 F3000")]
    [InlineData("$J=G21 G91 X-1224 F3000", "$J=G21 G53 G90 X-1223.99 F3000")]
    [InlineData("$J=G21 G91 Z-200 F500", "$J=G21 G53 G90 Z-199.99 F500")]
    [InlineData("$J=G20 G91 X-48.189 F100", "$J=G20 G53 G90 X-48.1886 F100")]
    public void Held_jog_ends_at_the_soft_limit(string command, string expected) =>
        Assert.Equal(expected, Apply(command, "-1000.000,-400.000,-5.000"));

    // Limit jog commands on, soft limits off, not homed: the controller takes
    // the whole jog. The travel calibration turns $20 and $40 off on purpose.
    [Theory]
    [InlineData("40=1", true)]
    [InlineData("20=0", true)]
    [InlineData("", false)]
    public void Left_alone_when_the_controller_accepts_it(string overrides, bool homed) =>
        Assert.Equal("$J=G21 G91 X1224 F3000", Apply("$J=G21 G91 X1224 F3000", "-1000,-400,-5", overrides, homed));

    [Fact]
    public void Left_alone_without_the_setting()
    {
        var settings = new Dictionary<string, FirmwareSetting> { ["20"] = new() { Value = "1" }, ["130"] = new() { Value = "1224" } };
        var state = new MachineState { MPos = "-100,0,0", Homed = true };
        Assert.Equal("$J=G21 G91 X1224 F3000", HeldJogLimits.Apply("$J=G21 G91 X1224 F3000", state, settings));
        Assert.Equal("$J=G21 G91 X1224 F3000", HeldJogLimits.Apply("$J=G21 G91 X1224 F3000", state, null));
    }

    [Fact]
    public void Left_alone_when_it_fits() =>
        Assert.Equal("$J=G21 G91 X100 F3000", Apply("$J=G21 G91 X100 F3000", "-1000,-400,-5"));

    [Fact]
    public void Hard_limits_end_the_travel_at_the_pull_off()
    {
        Assert.Equal("$J=G21 G53 G90 X-2.01 F3000", Apply("$J=G21 G91 X1224 F3000", "-1000,-400,-5", "21=1"));
        Assert.Equal("$J=G21 G53 G90 X-1221.99 F3000", Apply("$J=G21 G91 X-1224 F3000", "-1000,-400,-5", "21=1"));
    }

    // Origin at home ($22 bit 3), X and Y homing to their min ($23).
    [Fact]
    public void Positive_machine_space()
    {
        Assert.Equal("$J=G21 G53 G90 X1223.99 F3000", Apply("$J=G21 G91 X1224 F3000", "600,400,-5", "22=9,23=3"));
        Assert.Equal("$J=G21 G53 G90 X0.01 F3000", Apply("$J=G21 G91 X-1224 F3000", "600,400,-5", "22=9,23=3"));
        Assert.Equal("$J=G21 G53 G90 Z-0.01 F500", Apply("$J=G21 G91 Z200 F500", "600,400,-5", "22=9,23=3"));
    }

    [Fact]
    public void Diagonal_keeps_its_direction() =>
        Assert.Equal("$J=G21 G53 G90 X-600.01 Y-0.01 F3000", Apply("$J=G21 G91 X1000 Y1000 F3000", "-1000,-400,-5"));

    [Theory]
    [InlineData("$J=G21 G91 X1224 F3000", "$J=G21 G91 X0 F3000")]
    [InlineData("$J=G21 G91 X1224 Y805 F3000", "$J=G21 G91 X0 Y0 F3000")]
    public void At_the_limit_nothing_moves(string command, string expected)
    {
        Assert.Equal(expected, Apply(command, "-0.010,-400,-5"));
        Assert.Equal(expected, Apply(command, "0.000,-400,-5"));
    }
}
