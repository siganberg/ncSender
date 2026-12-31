using Moq;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Probing;

namespace NcSender.Server.Tests;

public class BacklashCompensationTests
{
    private readonly Dictionary<int, string> _settings = new() { [130] = "800.000", [160] = "0.000", [161] = "0.050", [162] = "0.000" };
    private readonly List<string> _sent = [];
    private readonly Mock<ICncController> _controller = new();
    private readonly FirmwareData _cached = new();
    private string _status = "Idle";
    private bool _keeps = true;

    private BacklashCompensation Service(string protocol = "grblhal")
    {
        var handler = new Mock<IProtocolHandler>();
        handler.SetupGet(p => p.CacheKey).Returns(protocol);
        _controller.SetupGet(c => c.IsConnected).Returns(true);
        _controller.SetupGet(c => c.ActiveProtocol).Returns(handler.Object);
        _controller.SetupGet(c => c.LastStatus).Returns(() => new MachineState { Status = _status });
        _controller.Setup(c => c.SendCommandAsync(It.IsAny<string>(), It.IsAny<CommandOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string cmd, CommandOptions? _, CancellationToken _) =>
            {
                _sent.Add(cmd);
                if (cmd == "$$")
                    foreach (var (id, value) in _settings)
                        _controller.Raise(c => c.DataReceived += null, $"${id}={value}", (string?)null);
                else if (_keeps)
                    _settings[int.Parse(cmd[1..4])] = cmd[5..];
                return new CommandResult { Command = cmd };
            });
        var context = new Mock<IServerContext>();
        context.SetupGet(c => c.State).Returns(new ServerState());
        var firmware = new Mock<IFirmwareService>();
        firmware.Setup(f => f.GetCachedAsync()).ReturnsAsync(_cached);
        return new BacklashCompensation(_controller.Object, context.Object, firmware.Object);
    }

    private string[] Writes => _sent.Where(c => c != "$$").ToArray();

    [Fact]
    public async Task Read_ReportsTheThreeAxes()
    {
        var result = await Service().ReadAsync();
        Assert.True(result.Supported);
        Assert.Equal(new() { ["X"] = 0, ["Y"] = 0.05, ["Z"] = 0 }, result.Values);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Read_FirmwareWithoutTheSettings_IsNotSupported()
    {
        foreach (var id in new[] { 160, 161, 162 }) _settings.Remove(id);
        Assert.False((await Service().ReadAsync()).Supported);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().WriteAsync(new() { ["X"] = 0.1 }));
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Read_OtherFirmware_IsNotAsked()
    {
        Assert.False((await Service("fluidnc").ReadAsync()).Supported);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Read_NoAnswer_IsAnError()
    {
        _settings.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().ReadAsync());
    }

    [Fact]
    public async Task Write_ChangesOnlyTheAxesGiven_AndTheCachedCopy()
    {
        _cached.Settings["160"] = new FirmwareSetting { Id = 160, Value = "0.000" };
        var result = await Service().WriteAsync(new() { ["X"] = 0.125 });
        Assert.Equal(["$160=0.125"], Writes);
        Assert.Equal(0.125, result.Values["X"]);
        Assert.Equal(0.05, result.Values["Y"]);
        Assert.Equal("0.125", _cached.Settings["160"].Value);
    }

    [Theory]
    [InlineData("X", 1.01)]
    [InlineData("X", -0.1)]
    [InlineData("X", double.NaN)]
    [InlineData("A", 0.1)]
    [InlineData("XY", 0.1)]
    public async Task Write_RefusesAnythingElse(string axis, double value)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().WriteAsync(new() { [axis] = value }));
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Write_NeedsAnIdleMachine()
    {
        _status = "Run";
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().WriteAsync(new() { ["X"] = 0.1 }));
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Write_ValueNotKept_IsAnError()
    {
        _keeps = false;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Service().WriteAsync(new() { ["X"] = 0.1 }));
        Assert.Contains("did not keep", error.Message);
    }
}
