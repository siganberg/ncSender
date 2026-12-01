using NcSender.Server.Dongle;
using NcSender.Server.Usb;

namespace NcSender.Server.Tests;

/// <summary>
/// A sensor change is relayed to the screens at once, past the one-a-second
/// throttle. The RapidChangeATC Air's tool setter and IR beam lagged by up to
/// a second, and a short tap was missed: the page only polled.
/// </summary>
public class SensorPushTests
{
    [Theory]
    [InlineData("1:E:41:R", "1")]
    [InlineData("0:S:42:R", "0")]
    [InlineData("3:H:12:B3648:P", "3")]
    [InlineData("status pos=0 expand=34388 state=home homed=1", "state=home")]
    [InlineData("status in=01 out=2 vin=24100 seq=7", "in=01 out=2")]
    [InlineData("in 2 1 in0=0 in2=1 seq=8", "in 2 1 in0=0 in2=1 seq=8")]
    public void A_payload_names_its_sensor_state(string payload, string expected)
    {
        Assert.Equal(expected, DongleDeviceService.ChangeKey(payload));
    }

    [Theory]
    [InlineData("$OK out 1 1")]
    [InlineData("$COVER:1 open")]
    [InlineData("$VERSION:0.1.5")]
    [InlineData("status pos=12 seq=4")]
    [InlineData("1:e:41:R")]
    [InlineData(":E:41:R")]
    public void Other_lines_carry_no_sensor_state(string payload)
    {
        Assert.Null(DongleDeviceService.ChangeKey(payload));
    }

    [Fact]
    public void A_repeated_frame_is_not_a_change_but_an_edge_is()
    {
        // The device sends each edge twice, 20 ms apart, then heartbeats.
        Assert.Equal(DongleDeviceService.ChangeKey("1:E:41:R"), DongleDeviceService.ChangeKey("1:E:42:R"));
        Assert.Equal(DongleDeviceService.ChangeKey("1:E:41:R"), DongleDeviceService.ChangeKey("1:H:43:B3600:R"));
        Assert.NotEqual(DongleDeviceService.ChangeKey("1:E:41:R"), DongleDeviceService.ChangeKey("0:E:44:R"));
    }

    [Theory]
    [InlineData("@ncrapidchange 2:E:41:R", "2:E:41:R")]
    [InlineData("@ncrapidchange 0:S:42:R", "0:S:42:R")]
    public void A_cabled_RapidChange_frame_is_taken_as_state(string line, string expected)
    {
        Assert.Equal(expected, UsbAccessoryLink.ReportedState("ncrapidchange", line));
    }

    [Theory]
    [InlineData("ncrapidchange", "@ncrapidchange $COVER:1 open")]
    [InlineData("ncrapidchange", "$SERVO:F:2000:1000")]
    [InlineData("nczeroair", "1:E:41:P")]
    public void Answers_and_other_devices_frames_are_left_alone(string peer, string line)
    {
        Assert.Null(UsbAccessoryLink.ReportedState(peer, line));
    }

    // Not every changer has a tool setter or an IR beam: "$EN" turns one off.
    [Theory]
    [InlineData("$EN:1:1", true, true)]
    [InlineData("$EN:1:0", true, false)]
    [InlineData("$EN:0:1", false, true)]
    public void Enabled_sensors_are_read_from_the_answer(string reply, bool tls, bool ir)
    {
        Assert.Equal((tls, ir), NcSender.Server.Accessories.NcRapidChange.ParseEnabled(reply));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("$EN:1")]
    [InlineData("$EN:x:1")]
    [InlineData("$INV:1:1")]
    public void An_older_firmware_gives_no_enabled_answer(string? reply)
    {
        Assert.Null(NcSender.Server.Accessories.NcRapidChange.ParseEnabled(reply));
    }

    [Fact]
    public void A_cabled_RapidChange_is_asked_for_its_state_when_quiet()
    {
        Assert.True(UsbAccessoryLink.NeedsStatePoll("ncrapidchange", 0, 10_000));
        Assert.False(UsbAccessoryLink.NeedsStatePoll("ncrapidchange", 9_000, 10_000));
    }
}
