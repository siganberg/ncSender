using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Server.Connection;
using NcSender.Server.Protocols.FluidNc;
using NcSender.Server.Protocols.Grbl;
using NcSender.Server.Protocols.GrblHal;

namespace NcSender.Server.Tests;

/// <summary>
/// grblHAL with $13=1 reports in inches. ncSender converts what comes in to
/// mm and leaves the setting alone.
/// </summary>
public class GrblHalInchReportsTests : IDisposable
{
    private readonly CncController _controller;
    private readonly FakeTransport _transport = new();

    public GrblHalInchReportsTests()
    {
        _controller = new CncController(
            NullLogger<CncController>.Instance,
            new Mock<ISettingsManager>().Object,
            [new GrblProtocol { ToolFile = null }, new GrblHalProtocol(), new FluidNcProtocol { ToolFile = null }],
            new Mock<IDongleDeviceService>().Object);
        Set("_transport", _transport);
        Set("IsConnected", true);
        Invoke("StartQueueConsumer");
    }

    public void Dispose()
    {
        Invoke("StopPolling");
        Invoke("StopQueueConsumer");
    }

    private void Set(string name, object value)
    {
        var t = typeof(CncController);
        if (t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) is { } f) f.SetValue(_controller, value);
        else t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(_controller, value);
    }

    private void Invoke(string name) =>
        typeof(CncController).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_controller, null);

    private string[] Writes() { lock (_transport.WriteLog) return [.. _transport.WriteLog]; }

    private async Task WaitForWrite(string expected, int atLeast = 1)
    {
        for (var i = 0; i < 80; i++)
        {
            if (Writes().Count(w => w == expected) >= atLeast) return;
            await Task.Delay(25);
        }
        Assert.Fail($"transport never received {expected.Trim()} x{atLeast}; got: {string.Join(" | ", Writes()).Replace("\n", "\\n")}");
    }

    private static GrblHalInchReports Inches()
    {
        var r = new GrblHalInchReports();
        Assert.True(r.Observe("$13=1"));
        return r;
    }

    [Fact]
    public void Mm_LeavesLinesAlone()
    {
        var r = new GrblHalInchReports();
        Assert.False(r.Observe("$13=0"));
        const string status = "<Idle|MPos:551.469,-815.162,0.000|FS:0,0>";
        Assert.Equal(status, r.Convert(status));
    }

    [Fact]
    public void Status_PositionsOffsetsAndFeedBecomeMm()
    {
        var line = Inches().Convert("<Run|MPos:1.0000,-2.0000,0.5000|Bf:35,1023|FS:10,12000|WCO:24.2692,0.0770,-4.3134|Ov:100,100,100>");
        Assert.Equal("<Run|MPos:25.400,-50.800,12.700|Bf:35,1023|FS:254,12000|WCO:616.438,1.956,-109.560|Ov:100,100,100>", line);
    }

    [Fact]
    public void RotaryAxis_StaysInDegrees()
    {
        // grblHAL prints a rotary axis in degrees with three decimals.
        var r = Inches();
        Assert.Equal("<Idle|MPos:25.400,25.400,25.400,90.000|FS:0,0>", r.Convert("<Idle|MPos:1.0000,1.0000,1.0000,90.000|FS:0,0>"));
        Assert.Equal("[G54:25.400,0.000,-25.400,45.000]", r.Convert("[G54:1.0000,0.0000,-1.0000,45.000]"));
    }

    [Theory]
    [InlineData("[G54:24.2692,0.0770,-4.3134]", "[G54:616.438,1.956,-109.560]")]
    [InlineData("[G59.3:1.0000,0.0000,0.0000]", "[G59.3:25.400,0.000,0.000]")]
    [InlineData("[G92:0.0000,0.0000,0.1000]", "[G92:0.000,0.000,2.540]")]
    [InlineData("[TLO:0.5000]", "[TLO:12.700]")]
    [InlineData("[PRB:1.0000,2.0000,-0.5000:1]", "[PRB:25.400,50.800,-12.700:1]")]
    [InlineData("[HOME:0.0000,0.0000,-0.1000:7]", "[HOME:0.000,0.000,-2.540:7]")]
    [InlineData("[GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F39.4 S0]", "[GC:G0 G54 G17 G21 G90 G94 M5 M9 T0 F1001 S0]")]
    [InlineData("[MSG:Probe at 1.0000]", "[MSG:Probe at 1.0000]")]
    [InlineData("$130=810.000", "$130=810.000")]
    public void Reports_BecomeMm(string line, string expected) => Assert.Equal(expected, Inches().Convert(line));

    [Fact]
    public async Task Controller_ConvertsOnceItKnowsTheSetting()
    {
        _controller.HandleIncomingData("GrblHAL 1.1f ['$' or '$HELP' for help]");
        _controller.HandleIncomingData("<Idle|MPos:1.0000,2.0000,-0.5000|FS:0,0|WCO:24.2692,0.0770,-4.3134>");
        Assert.Equal("1.0000,2.0000,-0.5000", _controller.LastStatus.MPos);

        // The setting arrives: what was read before it is read again.
        _controller.HandleIncomingData("$13=1");
        await WaitForWrite("$#\n");
        _controller.HandleIncomingData("<Idle|MPos:1.0000,2.0000,-0.5000|FS:0,0|WCO:24.2692,0.0770,-4.3134>");
        Assert.Equal("25.400,50.800,-12.700", _controller.LastStatus.MPos);
        Assert.Equal("616.438,1.956,-109.560", _controller.LastStatus.WCO);
    }

    [Fact]
    public async Task Controller_FollowsTheSettingWhenTheUserChangesIt()
    {
        _controller.HandleIncomingData("GrblHAL 1.1f ['$' or '$HELP' for help]");
        var sent = _controller.SendCommandAsync("$13=1");
        await WaitForWrite("$13=1\n");
        _controller.HandleIncomingData("ok");
        await sent;
        await WaitForWrite("$#\n");
        _controller.HandleIncomingData("<Idle|MPos:1.0000,0.0000,0.0000|FS:0,0>");
        Assert.Equal("25.400,0.000,0.000", _controller.LastStatus.MPos);
    }

    [Fact]
    public void FluidNcAndClassicGrbl_AreNotConvertedHere()
    {
        Assert.Equal("$13", new GrblHalProtocol().GetInitCommands()[0]);
        Assert.True(new GrblHalProtocol().ReportsInchesWhenSet);
        Assert.False(new FluidNcProtocol { ToolFile = null }.ReportsInchesWhenSet);
        Assert.False(((IProtocolHandler)new GrblProtocol { ToolFile = null }).ReportsInchesWhenSet);
        Assert.DoesNotContain("$13", new FluidNcProtocol { ToolFile = null }.GetInitCommands());
    }

    private sealed class FakeTransport : IConnectionTransport
    {
        public readonly List<string> WriteLog = new();
        public bool IsConnected { get; private set; } = true;
        public string TransportType => "fake";
        public string PortPath => "fake://test";
        public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
        public Task DisconnectAsync() { IsConnected = false; return Task.CompletedTask; }
        public Task WriteAsync(string data, CancellationToken ct = default)
        {
            lock (WriteLog) WriteLog.Add(data);
            return Task.CompletedTask;
        }
        public Task WriteRawAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public event Action<string>? LineReceived;
        public event Action<Exception?>? ConnectionLost;
        public void RaiseLineReceived(string line) => LineReceived?.Invoke(line);
        public void RaiseConnectionLost(Exception? ex) => ConnectionLost?.Invoke(ex);
    }
}
