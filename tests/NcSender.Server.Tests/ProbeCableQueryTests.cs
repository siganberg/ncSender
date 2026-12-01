using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Dongle;

namespace NcSender.Server.Tests;

/// <summary>
/// The 3D probe's cable is held by the probe router, so the Accessories page
/// asks a cabled probe its version, licence and battery through the router.
/// </summary>
public class ProbeCableQueryTests
{
    private static NcProbeRouter Router()
    {
        var catalog = new Mock<INcSenderUsbCatalog>();
        catalog.Setup(c => c.GetDevices()).Returns(Array.Empty<NcSenderUsbDevice>());
        return new NcProbeRouter(new Mock<IDongleDeviceService>().Object, catalog.Object,
            NullLogger<NcProbeRouter>.Instance);
    }

    [Fact]
    public async Task Query_WithNoCable_AnswersNullAtOnce()
    {
        var router = Router();
        Assert.False(router.UsbActive);
        Assert.Null(await router.QueryUsbAsync("$VERSION", l => l.StartsWith("$VERSION:"), 5000));
        Assert.False(router.SendUsb("$PAIR"));
    }

    [Fact]
    public void UntaggedReply_IsNotProbeTraffic()
    {
        var router = Router();
        var seen = new List<string>();
        router.MessageReceived += seen.Add;

        router.HandleUsbLine("$VERSION:0.0.12");
        router.HandleUsbLine("$LICENSE:STATUS:LICENSED");
        router.HandleUsbLine("@nc3dair status t=0 b=4012");

        Assert.Equal(new[] { "status t=0 b=4012" }, seen);
    }
}
