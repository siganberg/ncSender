using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Server.Dongle;

namespace NcSender.Server.Tests;

// The device list holds what the radio has paired and anything on a USB cable.
// A cabled Wireless I/O was shown under "Paired devices", and Unpair seemed to
// do nothing: the next line from the cable put it straight back.
public class DonglePairedTests
{
    private static DongleDeviceService NewService()
    {
        var bc = new Mock<IBroadcaster>();
        bc.Setup(b => b.Broadcast(It.IsAny<string>(), It.IsAny<System.Text.Json.JsonElement>())).Returns(Task.CompletedTask);
        return new DongleDeviceService(NullLogger<DongleDeviceService>.Instance, bc.Object);
    }

    [Fact]
    public void A_device_known_only_by_cable_is_not_paired()
    {
        var svc = NewService();
        svc.SetWiredSender("xio", _ => Task.CompletedTask);
        svc.OnWiredLine("xio", "status out0=0");

        var xio = svc.GetDevice("xio")!;
        Assert.False(xio.Paired);
        Assert.Equal("usb", xio.Transport);
    }

    [Fact]
    public void Listed_or_relayed_by_the_radio_is_paired()
    {
        var svc = NewService();
        svc.OnDongleLine("$DEVICES:nczeroair");
        svc.OnDongleLine("@autodustboot status pos=0");

        Assert.True(svc.GetDevice("nczeroair")!.Paired);
        Assert.True(svc.GetDevice("autodustboot")!.Paired);
    }

    [Fact]
    public async Task Unpair_sticks_for_a_device_that_is_also_on_a_cable()
    {
        var svc = NewService();
        svc.SetWiredSender("xio", _ => Task.CompletedTask);
        svc.OnDongleLine("$DEVICES:xio");
        Assert.True(svc.GetDevice("xio")!.Paired);

        await svc.UnpairAsync("xio");
        svc.OnWiredLine("xio", "status out0=0");   // the cable keeps talking

        var xio = svc.GetDevice("xio");
        Assert.NotNull(xio);                        // still known: its outputs stay usable
        Assert.False(xio!.Paired);
    }

    [Fact]
    public async Task Unpair_removes_a_radio_only_device()
    {
        var svc = NewService();
        svc.OnDongleLine("$DEVICES:nczeroair");
        await svc.UnpairAsync("nczeroair");
        Assert.Null(svc.GetDevice("nczeroair"));
    }

    [Fact]
    public void A_new_enumeration_drops_pairings_the_radio_no_longer_lists()
    {
        var svc = NewService();
        svc.SetWiredSender("xio", _ => Task.CompletedTask);
        svc.OnDongleLine("$DEVICES:xio");
        svc.BeginEnumeration();
        svc.OnDongleLine("$DEVICES:nczeroair");
        svc.OnDongleLine("$DEVICES:END");

        Assert.False(svc.GetDevice("xio")!.Paired);
        Assert.True(svc.GetDevice("nczeroair")!.Paired);
    }
}
