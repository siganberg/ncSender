using System.Text.RegularExpressions;

namespace NcSender.Server.Plugins;

/// <summary>
/// The tool numbers a plugin message code carries after its manifest key:
/// <c>LOAD_MESSAGE_MANUAL_5</c> names tool 5, and a swap
/// <c>MANUAL_SWAP_TOOL_13_TO_5</c> names the tool coming out (13) and the
/// one going in (5).
/// </summary>
public static partial class PluginMessageCode
{
    public readonly record struct Parts(string Base, int? Tool, int? FromTool);

    [GeneratedRegex(@"^(.+?)_(\d+)_TO_(\d+)$")]
    private static partial Regex SwapSuffix();

    [GeneratedRegex(@"^(.+)_(\d+)$")]
    private static partial Regex ToolSuffix();

    public static Parts Split(string code)
    {
        var swap = SwapSuffix().Match(code);
        if (swap.Success && int.TryParse(swap.Groups[2].Value, out var from) && int.TryParse(swap.Groups[3].Value, out var to))
            return new Parts(swap.Groups[1].Value, to, from);
        var one = ToolSuffix().Match(code);
        if (one.Success && int.TryParse(one.Groups[2].Value, out var tool))
            return new Parts(one.Groups[1].Value, tool, null);
        return new Parts(code, null, null);
    }
}
