using NcSender.Core.Interfaces;
using NcSender.Core.Models;

namespace NcSender.Server.Tools;

/// <summary>
/// Switching Tool Numbering with a tool in the spindle. The controller's tool
/// number is in the old scheme: T9 meant Tool ID 9 a moment ago, and with Slot
/// numbering it now means slot 9. A tool changer would put the bit back into
/// slot 9, which may hold another tool. So the current number is translated
/// (Tool ID → its slot, slot → its tool's Tool ID) and sent as M61 Q&lt;n&gt;.
/// When there is nothing to translate it to, the change is refused instead of
/// guessing.
/// </summary>
public static class ToolNumberingSwitch
{
    public sealed record Plan(int From, int To);

    /// <summary>Why the change is refused: a code the client translates, the
    /// tool number in the spindle and its name, and an English message.</summary>
    public sealed record Refusal(string Code, int Tool, string? Name, string Message);

    /// <summary>
    /// Checks a change from <paramref name="from"/> to <paramref name="to"/>.
    /// Returns the M61 to send (null when nothing needs to change), or why the
    /// change is refused.
    /// </summary>
    public static (Plan? Plan, Refusal? Refusal) Check(
        string from, string to, MachineState machine, string? jobStatus, List<ToolInfo> library)
    {
        if (from == to) return (null, null);
        var current = machine.Tool;
        if (!machine.Connected || current <= 0) return (null, null);

        if (jobStatus is "running" or "paused")
            return (null, new("job", current, null, "Stop the job before changing Tool Numbering."));
        if (machine.IsToolChanging || !string.Equals(machine.Status, "Idle", StringComparison.OrdinalIgnoreCase))
            return (null, new("notIdle", current, null, "Tool Numbering can only change while the machine is Idle."));

        if (to == ToolNumbering.Slot)
        {
            // T<n> was Tool ID n: where does that tool live?
            var tool = library.FirstOrDefault(t => t.ToolId == current);
            if (tool is null)
                return (null, new("unknownTool", current, null,
                    $"T{current} is in the spindle, and no tool in the Tool Library has that Tool ID. Take it out and send M61 Q0 first."));
            if (tool.ToolNumber is not > 0)
                return (null, new("noSlot", current, Name(tool),
                    $"T{current} ({Name(tool)}) is in the spindle and has no slot. Give it a slot in the Tool Library, or take it out and send M61 Q0 first."));
            return Result(current, tool.ToolNumber.Value);
        }
        else
        {
            // T<n> was slot n: which tool sits there?
            var tool = library.FirstOrDefault(t => t.ToolNumber == current);
            if (tool is null)
                return (null, new("emptySlot", current, null,
                    $"The spindle holds the bit from slot {current}, and the Tool Library has no tool in that slot. Add it to the Tool Library, or take it out and send M61 Q0 first."));
            if (tool.ToolId is not > 0)
                return (null, new("noToolId", current, Name(tool),
                    $"The spindle holds {Name(tool)} from slot {current}, which has no Tool ID. Give it one in the Tool Library first."));
            return Result(current, tool.ToolId.Value);
        }

        static (Plan?, Refusal?) Result(int from, int to) => (from == to ? null : new Plan(from, to), null);
    }

    private static string Name(ToolInfo tool) =>
        string.IsNullOrWhiteSpace(tool.Name) ? "a tool with no name" : tool.Name;

    public static string Normalize(string? value) =>
        value == ToolNumbering.ToolId ? ToolNumbering.ToolId : ToolNumbering.Slot;
}
