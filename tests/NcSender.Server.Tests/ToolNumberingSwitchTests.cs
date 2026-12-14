using NcSender.Core.Models;
using NcSender.Server.Tools;

namespace NcSender.Server.Tests;

public class ToolNumberingSwitchTests
{
    private static MachineState Loaded(int tool, string status = "Idle") =>
        new() { Connected = true, Tool = tool, Status = status };

    // mspal's library: The Jenny is Tool ID 9 in slot 1; Tool ID 1 sits in slot 4.
    private static List<ToolInfo> Library() =>
    [
        new() { Id = 101, ToolId = 9, ToolNumber = 1, Name = "The Jenny" },
        new() { Id = 102, ToolId = 1, ToolNumber = 4, Name = "Quarter inch" },
        new() { Id = 103, ToolId = 7, ToolNumber = null, Name = "Hand bit" },
    ];

    [Fact]
    public void ToolIdToSlot_TranslatesTheLoadedToolToItsSlot()
    {
        var (plan, refusal) = ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, Loaded(9), null, Library());
        Assert.Null(refusal);
        Assert.Equal(new ToolNumberingSwitch.Plan(9, 1), plan);
    }

    [Fact]
    public void SlotToToolId_TranslatesTheSlotToItsToolsId()
    {
        var (plan, refusal) = ToolNumberingSwitch.Check(ToolNumbering.Slot, ToolNumbering.ToolId, Loaded(1), null, Library());
        Assert.Null(refusal);
        Assert.Equal(new ToolNumberingSwitch.Plan(1, 9), plan);
    }

    [Fact]
    public void SameNumberInBothSchemes_SendsNothing()
    {
        var library = new List<ToolInfo> { new() { Id = 1, ToolId = 3, ToolNumber = 3, Name = "x" } };
        var (plan, refusal) = ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, Loaded(3), null, library);
        Assert.Null(plan);
        Assert.Null(refusal);
    }

    [Fact]
    public void EmptySpindleOrDisconnected_AllowsTheChange()
    {
        Assert.Equal((null, null), ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, Loaded(0), null, Library()));
        var offline = new MachineState { Connected = false, Tool = 9, Status = "Idle" };
        Assert.Equal((null, null), ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, offline, null, Library()));
    }

    [Theory]
    [InlineData(ToolNumbering.ToolId, ToolNumbering.Slot, 7, "noSlot")]        // tool in no slot
    [InlineData(ToolNumbering.ToolId, ToolNumbering.Slot, 42, "unknownTool")]  // no such Tool ID
    [InlineData(ToolNumbering.Slot, ToolNumbering.ToolId, 6, "emptySlot")]     // nothing stored in slot 6
    public void NothingToTranslateTo_IsRefused(string from, string to, int tool, string code)
    {
        var (plan, refusal) = ToolNumberingSwitch.Check(from, to, Loaded(tool), null, Library());
        Assert.Null(plan);
        Assert.Equal(code, refusal?.Code);
        Assert.Equal(tool, refusal?.Tool);
    }

    [Fact]
    public void SlotToolWithoutToolId_IsRefused()
    {
        var library = new List<ToolInfo> { new() { Id = 1, ToolId = null, ToolNumber = 2, Name = "Old bit" } };
        var (_, refusal) = ToolNumberingSwitch.Check(ToolNumbering.Slot, ToolNumbering.ToolId, Loaded(2), null, library);
        Assert.Equal("noToolId", refusal?.Code);
        Assert.Equal("Old bit", refusal?.Name);
    }

    [Theory]
    [InlineData("running")]
    [InlineData("paused")]
    public void DuringAJob_IsRefused(string jobStatus)
    {
        var (_, refusal) = ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, Loaded(9), jobStatus, Library());
        Assert.Equal("job", refusal?.Code);
    }

    [Fact]
    public void NotIdleOrMidToolChange_IsRefused()
    {
        Assert.Equal("notIdle", ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, Loaded(9, "Hold"), null, Library()).Refusal?.Code);
        var changing = Loaded(9); changing.IsToolChanging = true;
        Assert.Equal("notIdle", ToolNumberingSwitch.Check(ToolNumbering.ToolId, ToolNumbering.Slot, changing, null, Library()).Refusal?.Code);
    }
}
