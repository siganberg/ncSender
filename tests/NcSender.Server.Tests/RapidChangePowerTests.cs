using NcSender.Server.Accessories;
using NcSender.Server.Dongle;
using NcSender.Server.Usb;

namespace NcSender.Server.Tests;

/// <summary>
/// The RapidChangeATC Air rests in low power with its sensors off. ncSender
/// wakes it for a tool change or while its page is open, and rests it after.
/// </summary>
public class RapidChangePowerTests
{
    [Theory]
    // tool change, awake, woken by hand, since wake, idle -> action
    [InlineData(true, false, false, 0, 0, "wake")]                              // a tool change starts
    [InlineData(true, true, false, 1000, 0, "none")]                            // already awake for it
    [InlineData(true, true, true, 1000, 0, "wake")]                             // a hand wake would time out mid-change
    [InlineData(true, true, false, RapidChangePower.RenewMs, 0, "wake")]        // renew before the board times out
    [InlineData(false, true, false, 1000, 500, "none")]                         // just ended: another change may follow
    [InlineData(false, true, false, 1000, RapidChangePower.RestGraceMs, "rest")]
    [InlineData(false, true, true, 1000, 60_000, "none")]                       // woken by hand: it rests itself
    [InlineData(false, false, false, 1000, 60_000, "none")]                     // resting and not needed
    public void Wakes_for_a_tool_change_and_rests_after(bool toolChange, bool awake, bool manual, long sinceWake, long idle, string expected)
    {
        Assert.Equal(expected, RapidChangePower.Decide(toolChange, awake, manual, sinceWake, idle));
    }

    [Theory]
    [InlineData("0:S:12:R", true)]
    [InlineData("@ncrapidchange 2:S:13:R", true)]
    [InlineData("1:E:14:R", true)]
    [InlineData("$SLEEP", false)]
    [InlineData("@ncrapidchange $SLEEP", false)]
    [InlineData("$COVER:1 open", false)]
    public void Only_a_state_frame_proves_it_is_awake(string line, bool awake)
    {
        Assert.Equal(awake, NcRapidChange.IsAwakeFrame(line));
    }

    [Fact]
    public void Going_to_rest_is_a_state_change_and_reaches_the_screens()
    {
        Assert.Equal("$SLEEP", DongleDeviceService.ChangeKey("$SLEEP"));
        Assert.Equal("$SLEEP", UsbAccessoryLink.ReportedState("ncrapidchange", "@ncrapidchange $SLEEP"));
        Assert.Null(UsbAccessoryLink.ReportedState("xio", "$SLEEP"));
    }

    // A board that reset on the wake went back to rest while ncSender still
    // thought it was awake: the page stayed on "did not answer" for minutes.
    [Theory]
    [InlineData("$SLEEP", true)]
    [InlineData("$POLL", true)]
    [InlineData("$POLL:B3820", true)]
    [InlineData("0:H:4:B3820:R", false)]
    [InlineData("$COVER:1 open", false)]
    public void The_board_says_when_it_is_at_rest(string payload, bool resting)
    {
        Assert.Equal(resting, RapidChangePower.SaysResting(payload));
    }

    // At rest the battery comes with each poll, not in a heartbeat: the tile
    // kept saying "Charging" after the cable was pulled.
    [Theory]
    [InlineData("$POLL:B3820", "3820")]
    [InlineData("$POLL:BC3840", "C3840")]
    [InlineData("$POLL", null)]
    public void A_resting_board_reports_its_battery_with_each_poll(string payload, string? token)
    {
        Assert.Equal(token, BatteryReading.Token(payload));
    }

    [Fact]
    public void Pulling_the_cable_at_rest_ends_charging()
    {
        var b = new BatteryReading();
        b.Observe("$POLL:BC3840", 1000);
        Assert.True(b.Charging);
        b.Observe("$POLL:B3820", 2000);
        Assert.False(b.Charging);
        Assert.Equal(3820, b.Millivolts);
    }

    // The tool change holds at its first lines until the board says it is
    // awake; one that never does becomes the operator pause, not a silent skip.
    [Theory]
    [InlineData("0:S:12:R", true, 1)]
    [InlineData("1:H:13:B3820:R", true, 1)]
    [InlineData("$SLEEP", true, 0)]
    [InlineData("$POLL:B3820", true, 0)]
    [InlineData("$COVER:1 open", false, 0)]
    public void Awake_is_read_from_what_the_board_says(string line, bool known, long value)
    {
        Assert.Equal(known, DongleDeviceService.TryReadField(line, "awake", out var v));
        if (known) Assert.Equal(value, v);
    }

    [Fact]
    public void The_wake_wait_is_a_valid_wait_and_pauses_with_its_own_words()
    {
        var wait = NcSender.Server.Connection.DongleWait.TryParse(RapidChangePower.WakeWaitLine);
        Assert.NotNull(wait);
        Assert.Equal(("ncrapidchange", "awake", 1L, 5000), (wait!.Name, wait.Field, wait.Target, wait.TimeoutMs));
        Assert.Contains("did not wake up", wait.PauseLine());
        Assert.EndsWith(")M0", wait.PauseLine());
        Assert.True(wait.MustArrive);      // Continue asks again; it cannot be waved through
        Assert.False(NcSender.Server.Connection.DongleWait.TryParse("(DONGLE_WAIT:autodustboot:pos=0:5:10)")!.MustArrive);
        Assert.True(wait.PauseLine().Length <= 250, "the pause line must fit the controller's line limit");
        Assert.Equal("(DONGLE:ncrapidchange:wake)", RapidChangePower.WakeLine);
    }

    [Theory]
    [InlineData("$HIBERNATE:idle:0", true, "idle", 0)]
    [InlineData("$HIBERNATE:host:32400", true, "host", 32400)]
    [InlineData("$HIBERNATE:USB", false, "", 0)]
    [InlineData("$SLEEP", false, "", 0)]
    public void The_board_says_why_it_hibernates(string payload, bool ok, string why, int seconds)
    {
        Assert.Equal(ok, RapidChangePower.TryReadHibernate(payload, out var w, out var s));
        if (ok) Assert.Equal((why, seconds), (w, s));
    }

    [Theory]
    [InlineData("22:00", "22:00", "07:00", 9 * 3600)]      // at the start: until morning, across midnight
    [InlineData("22:01", "22:00", "07:00", 9 * 3600 - 60)]
    [InlineData("22:03", "22:00", "07:00", 0)]             // the moment has passed
    [InlineData("21:59", "22:00", "07:00", 0)]
    [InlineData("12:00", "12:00", "13:30", 5400)]
    public void Quiet_time_hibernates_until_the_wake_time(string now, string start, string wake, int seconds)
    {
        Assert.Equal(seconds, RapidChangePower.QuietSeconds(TimeOnly.Parse(now), TimeOnly.Parse(start), TimeOnly.Parse(wake)));
    }

    [Theory]
    [InlineData("$HIB:240", 240)]
    [InlineData("$HIB:0", 0)]
    [InlineData("$HIB:99999", null)]
    [InlineData(null, null)]
    public void Idle_hibernate_minutes_are_read(string? reply, int? expected)
    {
        Assert.Equal(expected, NcRapidChange.ParseHibernateMin(reply));
    }
}
