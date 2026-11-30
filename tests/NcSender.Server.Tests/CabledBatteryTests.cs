using NcSender.Server.Accessories;

namespace NcSender.Server.Tests;

// A battery accessory on a USB cable alone sends no radio heartbeat, so its
// level is asked for with $BATT. Only the RapidChangeATC Air's reply was read;
// a Wireless Probe on a cable showed no battery at all.
public class CabledBatteryTests
{
    [Theory]
    // RapidChangeATC Air: "$BATT:<cellMv>:<usb>"
    [InlineData("$BATT:3990:1", "charging", 3990)]
    [InlineData("$BATT:3700:0", "battery", 3700)]
    [InlineData("$BATT:0:1", "usb", null)]
    // Probes: "$BATT:<netMv>:<cellMv>:<pct>:<charging>"
    [InlineData("$BATT:4950:-1:-1:1", "usb", null)]       // Super Mini: cell hidden by the cable
    [InlineData("$BATT:4120:4120:92:1\n", "charging", 4120)] // vert board reads the cell on the cable
    [InlineData("$BATT:3650:3850:58:0", "battery", 3850)]
    public void Reads_both_reply_shapes(string reply, string state, int? mv) =>
        Assert.Equal((state, mv), AccessoryService.ReadCabledBattery(reply));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("$BATT")]
    [InlineData("$VER:1.0.0:x")]
    [InlineData("$BATT:abc:1")]
    [InlineData("$BATT:0:0")]
    public void Anything_else_gives_no_reading(string? reply) =>
        Assert.Null(AccessoryService.ReadCabledBattery(reply));

    [Fact]
    public void Every_battery_accessory_is_marked_in_the_catalog() =>
        Assert.Equal(new[] { "nc3dair", "nczeroair", NcRapidChange.Id },
            AccessoryCatalog.All.Where(a => a.Battery).Select(a => a.Id));
}

// Pair / Re-pair from an accessory's page works by sending "$PAIR" down its USB
// cable. Every radio accessory takes it; the pendant pairs from its own screen.
public class CablePairingTests
{
    [Fact]
    public void Every_radio_accessory_but_the_pendant_can_be_paired_by_cable() =>
        Assert.Equal(new[] { "autodustboot", "rgbled", "xio", "nc3dair", "nczeroair", NcRapidChange.Id },
            AccessoryCatalog.All.Where(AccessoryService.CanPairByCable).Select(a => a.Id));
}
