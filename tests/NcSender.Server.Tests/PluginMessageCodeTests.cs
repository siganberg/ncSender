using NcSender.Server.Connection;
using NcSender.Server.Plugins;

namespace NcSender.Server.Tests;

public class PluginMessageCodeTests
{
    [Fact]
    public void One_tool_is_the_last_number()
    {
        var p = PluginMessageCode.Split("LOAD_MESSAGE_MANUAL_5");
        Assert.Equal("LOAD_MESSAGE_MANUAL", p.Base);
        Assert.Equal(5, p.Tool);
        Assert.Null(p.FromTool);
    }

    [Fact]
    public void A_swap_names_the_tool_coming_out_and_the_one_going_in()
    {
        var p = PluginMessageCode.Split("MANUAL_SWAP_TOOL_13_TO_5");
        Assert.Equal("MANUAL_SWAP_TOOL", p.Base);
        Assert.Equal(5, p.Tool);
        Assert.Equal(13, p.FromTool);
    }

    [Theory]
    [InlineData("MANUAL_SWAP_TO_PROBE_13_TO_99", "MANUAL_SWAP_TO_PROBE", 13, 99)]
    [InlineData("MANUAL_SWAP_FROM_PROBE_99_TO_13", "MANUAL_SWAP_FROM_PROBE", 99, 13)]
    public void Probe_swaps_keep_their_own_key(string code, string key, int from, int to)
    {
        var p = PluginMessageCode.Split(code);
        Assert.Equal(key, p.Base);
        Assert.Equal(from, p.FromTool);
        Assert.Equal(to, p.Tool);
    }

    [Fact]
    public void No_number_leaves_the_code_alone()
    {
        var p = PluginMessageCode.Split("ABORTED_$31_ABOVE_LOAD_RPM");
        Assert.Equal("ABORTED_$31_ABOVE_LOAD_RPM", p.Base);
        Assert.Null(p.Tool);
    }

    [Fact]
    public void Swap_prompt_text_names_both_tools()
    {
        var dialog = new NcSender.Core.Models.PluginDialogInfo
        {
            Title = "Tool Change", Message = "", Heading = "Swap the bit",
            ContinueTask = "Remove {fromToolNumber}, install {toolNumber}, then continue.",
        };
        var data = CncEventBridge.StepListData(dialog, 5, "Flat", 13, "Downcut")!;
        Assert.Equal("Remove T13, install T5, then continue.", data["continueTask"]);
        Assert.Equal("T13", data["fromToolId"]);
        Assert.Equal("Downcut", data["fromToolName"]);
        Assert.Equal("T5", data["toolId"]);
    }
}
