using System.IO.Ports;
using NcSender.Server.Usb;

namespace NcSender.Server.Tests;

public class SerialPortReleaseTests
{
    [Fact]
    public void Release_OfNothingOrANeverOpenedPort_DoesNotThrow()
    {
        SerialPorts.Release(null);
        using var port = new SerialPort("/dev/does-not-exist", 115200);
        SerialPorts.Release(port);
        Assert.False(port.IsOpen);
    }
}
