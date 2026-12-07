using NcSender.Server.Accessories;

namespace NcSender.Server.Tests;

public class ProbePowerTests
{
    [Theory]
    [InlineData("$AWAKE", true)]
    [InlineData("@nc3dair $AWAKE", true)]
    [InlineData("0:S:12:U250:P", true)]      // a state frame: awake (older firmware never says $AWAKE)
    [InlineData("$SLEEP", false)]
    [InlineData("$POLL:B3820", false)]
    [InlineData("$POLL:OK", false)]
    public void SaysAwake(string line, bool awake) => Assert.Equal(awake, ProbePower.SaysAwake(line));

    [Theory]
    [InlineData("3d-probe", ProbePower.ThreeD)]
    [InlineData("nczeroair", ProbePower.Zero)]
    [InlineData("autozero-touch", null)]
    [InlineData("standard-block", null)]
    public void ProbeFor(string type, string? name) => Assert.Equal(name, ProbePower.ProbeFor(type));

    [Theory]
    [InlineData("3d-probe", ProbePower.ThreeD)]
    [InlineData("nczeroair", ProbePower.Zero)]
    [InlineData("autozero-touch", ProbePower.Zero)]
    [InlineData("standard-block", null)]
    public void DialogProbeFor(string type, string? name) => Assert.Equal(name, ProbePower.DialogProbeFor(type));

    [Fact]
    public void Probing_HoldsAwake_AndRenews()
    {
        Assert.Equal("hold", ProbePower.Decide(probing: true, held: false, 0, 0, false, false));
        Assert.Equal("none", ProbePower.Decide(probing: true, held: true, 1000, 0, false, false));
        Assert.Equal("hold", ProbePower.Decide(probing: true, held: true, ProbePower.RenewMs, 0, false, false));
    }

    [Fact]
    public void AfterProbing_RestsOnceIdle_AndNotRightAfterAWake()
    {
        Assert.Equal("none", ProbePower.Decide(false, true, 10_000, 1000, false, false));
        Assert.Equal("rest", ProbePower.Decide(false, true, 10_000, ProbePower.RestGraceMs, false, false));
        Assert.Equal("none", ProbePower.Decide(false, true, 3000, ProbePower.RestGraceMs, false, false));
    }

    [Fact]
    public void ProbeTool_WakesWhenLoaded_RestsWhenPutAway()
    {
        Assert.Equal("wake", ProbePower.Decide(false, false, 0, 0, wasLoaded: false, loaded: true));
        Assert.Equal("rest", ProbePower.Decide(false, false, 0, 0, wasLoaded: true, loaded: false));
        Assert.Equal("none", ProbePower.Decide(false, false, 0, 0, wasLoaded: true, loaded: true));
        Assert.Equal("none", ProbePower.Decide(false, false, 0, 0, wasLoaded: null, loaded: true));   // at start-up
    }

    [Theory]
    [InlineData("$LOWPOWER:30", "$LOWPOWER", 30)]
    [InlineData("@nczeroair $LOWPOWER:0", "$LOWPOWER", 0)]
    [InlineData("$IDLE:2", "$IDLE", 2)]
    [InlineData("$IDLE:2", "$LOWPOWER", null)]
    [InlineData("$LOWPOWER", "$LOWPOWER", null)]
    public void ReadMinutes(string line, string key, int? minutes) => Assert.Equal(minutes, ProbePower.ReadMinutes(line, key));
}
