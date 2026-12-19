using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Dongle;

namespace NcSender.Server.Tests;

// A wait for awake=1 must not pass on an awake frame from before the board
// went to rest, rebooted, or was sent a fresh "wake": on .117 a stale frame
// let a tool change start with the RapidChangeATC Air asleep.
public class DongleAwakeWaitTests
{
    private static DongleDeviceService NewService()
    {
        var bc = new Mock<IBroadcaster>();
        bc.Setup(b => b.Broadcast(It.IsAny<string>(), It.IsAny<System.Text.Json.JsonElement>())).Returns(Task.CompletedTask);
        return new DongleDeviceService(NullLogger<DongleDeviceService>.Instance, bc.Object);
    }

    [Theory]
    [InlineData("$POLL:B3900")]
    [InlineData("$WAKE:rcair")]
    [InlineData("$SLEEP")]
    public async Task A_rest_line_after_an_awake_frame_is_not_awake(string rest)
    {
        var svc = NewService();
        svc.OnDongleLine("@ncrapidchange 0:S:640:R");
        svc.OnDongleLine("@ncrapidchange " + rest);
        var r = await svc.WaitForValueAsync("ncrapidchange", "awake", 1, 0, 50);
        Assert.NotEqual(DongleWaitResult.AlreadyThere, r);
    }

    [Fact]
    public async Task After_a_wake_only_a_newer_frame_counts()
    {
        var svc = NewService();
        svc.OnDongleLine("@ncrapidchange 0:S:640:R");
        await svc.SendAsync("ncrapidchange", "wake");
        var wait = svc.WaitForValueAsync("ncrapidchange", "awake", 1, 0, 2000);
        Assert.False(wait.IsCompleted);
        svc.OnDongleLine("@ncrapidchange 0:S:641:R");
        Assert.Equal(DongleWaitResult.Arrived, await wait);
    }

    [Fact]
    public async Task A_frame_after_the_wake_is_already_there()
    {
        var svc = NewService();
        await svc.SendAsync("ncrapidchange", "wake");
        svc.OnDongleLine("@ncrapidchange 0:S:641:R");
        Assert.Equal(DongleWaitResult.AlreadyThere, await svc.WaitForValueAsync("ncrapidchange", "awake", 1, 0, 50));
    }
}
