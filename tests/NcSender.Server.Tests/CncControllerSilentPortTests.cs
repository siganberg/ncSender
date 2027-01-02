using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Server.Connection;
using NcSender.Server.Protocols.GrblHal;

namespace NcSender.Server.Tests;

// grblHAL on a Teensy's own USB drops its greeting when the soft-reset lands
// within 15 ms of the port opening, then says nothing: a port that stays
// silent gets the soft-reset once more.
public class CncControllerSilentPortTests : IDisposable
{
    private readonly CncController _controller;
    private readonly FakeTransport _transport = new();

    public CncControllerSilentPortTests()
    {
        _controller = new CncController(
            NullLogger<CncController>.Instance,
            new Mock<ISettingsManager>().Object,
            [new GrblHalProtocol()],
            new Mock<IDongleDeviceService>().Object);
        Set("_transport", _transport);
        Set("_isVerifying", true);
        Invoke("StartQueueConsumer");
    }

    public void Dispose() => Invoke("StopQueueConsumer");

    // Opening sends the first soft-reset itself.
    private async Task<int> ResetsAfterOpen(Action? afterOpen = null)
    {
        Invoke("OnConnectionEstablished", "usb");
        afterOpen?.Invoke();
        await Task.Delay(CncController.SilentPortResendMs + 500);
        lock (_transport.Raw) return _transport.Raw.Count(b => b == 0x18);
    }

    [Fact]
    public async Task A_port_that_says_nothing_gets_the_soft_reset_again() =>
        Assert.Equal(2, await ResetsAfterOpen());

    [Fact]
    public async Task A_port_that_is_talking_is_left_alone() =>
        Assert.Equal(1, await ResetsAfterOpen(() => _controller.HandleIncomingData("[MSG:INFO: FluidNC booting]")));

    private void Set(string name, object value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var type = typeof(CncController);
        if (type.GetField(name, flags) is { } field) field.SetValue(_controller, value);
        else type.GetProperty(name, flags)!.SetValue(_controller, value);
    }

    private void Invoke(string name, params object[] args) =>
        typeof(CncController).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_controller, args);

    private sealed class FakeTransport : IConnectionTransport
    {
        public readonly List<byte> Raw = new();
        public bool IsConnected { get; private set; } = true;
        public string TransportType => "fake";
        public string PortPath => "fake://test";
        public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
        public Task DisconnectAsync() { IsConnected = false; return Task.CompletedTask; }
        public Task WriteAsync(string data, CancellationToken ct = default)
        {
            lock (Raw) Raw.AddRange(System.Text.Encoding.Latin1.GetBytes(data));
            return Task.CompletedTask;
        }
        public Task WriteRawAsync(byte[] data, CancellationToken ct = default)
        {
            lock (Raw) Raw.AddRange(data);
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public event Action<string>? LineReceived;
        public event Action<Exception?>? ConnectionLost;
        public void RaiseLineReceived(string line) => LineReceived?.Invoke(line);
        public void RaiseConnectionLost(Exception? ex) => ConnectionLost?.Invoke(ex);
    }
}
