using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Probing;
using NcSender.Server.Probing.Strategies;

namespace NcSender.Server.Tests;

/// <summary>
/// The backlash routine runs against a machine with real slack: the motor's
/// position is what the controller reports, and the tip only follows once the
/// slack is taken up.
/// </summary>
public class BacklashMeasurementTests
{
    private sealed class Machine(double slack, int axis, int direction)
    {
        private const double Surface = 5;
        private double _motor, _tip;

        public double Deepest { get; private set; }
        public double End => _motor;

        private void MoveTo(double motor)
        {
            _motor = motor;
            _tip = Math.Clamp(_tip, _motor - slack, _motor);
            Deepest = Math.Max(Deepest, _tip - Surface);
        }

        // Works along the approach, so + is always towards the surface.
        public string? Run(string cmd)
        {
            if (!cmd.StartsWith('G')) return null;
            var word = cmd.Split(' ').FirstOrDefault(w => w.Length > 1 && w[0] == "XYZ"[axis]);
            if (word is null) return null;
            var distance = double.Parse(word[1..], CultureInfo.InvariantCulture) * direction;
            if (!cmd.StartsWith("G38"))
            {
                MoveTo(_motor + distance);
                return null;
            }
            var away = cmd.StartsWith("G38.4");
            Assert.Equal(away, _tip >= Surface);
            var trip = away ? Surface : Surface + slack;
            Assert.InRange(trip, Math.Min(_motor, _motor + distance), Math.Max(_motor, _motor + distance));
            MoveTo(trip);
            var at = new double[3];
            at[axis] = trip * direction;
            // Just past the edge, as a real probe is when its state has changed.
            if (away) _tip = Surface - 1e-9;
            return FormattableString.Invariant($"[PRB:{at[0]:F3},{at[1]:F3},{at[2]:F3}:1]");
        }
    }

    private static async Task<(ProbeResult Result, List<string> Sent, Machine Machine)> Run(string approach, double slack)
    {
        var machine = new Machine(slack, "XYZ".IndexOf(approach[0]), approach[1] == '-' ? -1 : 1);
        var sent = new List<string>();
        var controller = new Mock<ICncController>();
        controller.SetupGet(c => c.IsConnected).Returns(true);
        controller.Setup(c => c.SendCommandAsync(It.IsAny<string>(), It.IsAny<CommandOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string cmd, CommandOptions? _, CancellationToken _) =>
            {
                sent.Add(cmd);
                if (machine.Run(cmd) is { } line) controller.Raise(c => c.DataReceived += null, line, (string?)null);
                return new CommandResult { Command = cmd, Status = "success" };
            });
        var context = new Mock<IServerContext>();
        context.SetupGet(c => c.State).Returns(new ServerState());
        var service = new ProbeService(controller.Object, context.Object, new Mock<IBroadcaster>().Object, NullLogger<ProbeService>.Instance);
        var options = new Dictionary<string, JsonElement>
        {
            ["probeType"] = JsonSerializer.SerializeToElement("backlash"),
            ["probingAxis"] = JsonSerializer.SerializeToElement(approach)
        };
        return (await service.StartAsync(options, null), sent, machine);
    }

    [Theory]
    [InlineData("X+", 0.12)]
    [InlineData("X-", 0.12)]
    [InlineData("Y+", 0.05)]
    [InlineData("Y-", 1.5)]
    [InlineData("Z-", 0)]
    public async Task ReportsTheMachinesSlack(string approach, double slack)
    {
        var (result, _, machine) = await Run(approach, slack);

        Assert.Equal(BacklashStrategy.Cycles, result.BacklashReadings!.Count);
        Assert.All(result.BacklashReadings, r => Assert.Equal(slack, r, 3));
        Assert.Equal(0, result.TouchSpread!.Value, 3);
        Assert.Equal((5 + slack) * (approach[1] == '-' ? -1 : 1), result.TouchPosition!.Value, 3);
        Assert.InRange(machine.Deepest, 0, 0.201);
        Assert.True(machine.End < 5 - 4, "parks clear of the surface");
    }

    [Fact]
    public async Task ChangesNoOffsetOrSetting()
    {
        var (_, sent, _) = await Run("X+", 0.1);
        Assert.DoesNotContain(sent, c => c.Contains("G10") || c.Contains("G92") || c.StartsWith('$'));
        Assert.Contains("G90", sent);
    }

    [Theory]
    [InlineData("Z+")]
    [InlineData("X")]
    [InlineData("A+")]
    public void RefusesADirectionItCannotProbe(string approach)
    {
        var (commands, errors) = ProbeCommandGenerator.GenerateCommands(new Dictionary<string, JsonElement>
        {
            ["probeType"] = JsonSerializer.SerializeToElement("backlash"),
            ["probingAxis"] = JsonSerializer.SerializeToElement(approach)
        });
        Assert.Empty(commands);
        Assert.Single(errors);
    }

    [Fact]
    public void AMissedTouchGivesNoReading()
    {
        var m = BacklashMeasurement.For([BacklashStrategy.Title("X+")])!;
        m.OnCommand("G38.4 X-3 F150");
        m.OnData("[PRB:1.000,0.000,0.000:1]");
        m.OnCommand("G38.2 X3 F30");
        m.OnData("[PRB:0.000,0.000,0.000:0]");
        m.OnCommand("G38.4 X-3 F30");
        m.OnData("[PRB:1.000,0.000,0.000:1]");
        Assert.Empty(m.Result().BacklashReadings!);
    }

    [Fact]
    public void OtherRoutinesAreNotMeasured() =>
        Assert.Null(BacklashMeasurement.For(ThreeDProbeStrategy.GetZProbeRoutine()));
}
