using System.Text.Json.Nodes;
using NcSender.Server.Plugins;

namespace NcSender.Server.Tests;

public class PluginApprovalsTests
{
    private static readonly string Hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("good"u8));

    private static readonly JsonObject List = JsonNode.Parse($$"""
        { "com.ann.gauge": {
            "stable": { "version": "1.0.0", "sha256": "{{Hash}}", "url": "https://github.com/ann/gauge/releases/download/v1.0.0/g.zip", "tag": "v1.0.0" },
            "beta": { "version": "1.1.0-beta.1", "sha256": "{{Hash}}", "url": "https://github.com/ann/gauge/releases/download/v1.1.0-beta.1/g.zip", "tag": "v1.1.0-beta.1" } } }
        """)!.AsObject();

    [Fact]
    public void Offers_the_approved_release_of_the_channel()
    {
        Assert.Equal("1.0.0", PluginApprovals.Find(List, "com.ann.gauge", "ann/gauge", beta: false)?.Version);
        Assert.Equal("1.1.0-beta.1", PluginApprovals.Find(List, "com.ann.gauge", "ann/renamed", beta: true)?.Version);
        Assert.Equal("com.ann.gauge", PluginApprovals.Find(List, null, "Ann/Gauge", beta: false)?.Id);
    }

    [Fact]
    public void A_fork_or_an_unlisted_plugin_is_not_on_the_list()
    {
        Assert.True(PluginApprovals.IsListed(List, "com.ann.gauge", "ann/gauge"));
        Assert.False(PluginApprovals.IsListed(List, "com.ann.gauge", "mallory/gauge"));
        Assert.Null(PluginApprovals.Find(List, null, "mallory/gauge", beta: false));
        Assert.Null(PluginApprovals.Find(List, "com.ann.other", "ann/other", beta: false));
    }

    [Fact]
    public void A_plugin_that_was_taken_out_is_offered_from_nowhere()
    {
        var list = JsonNode.Parse("""{ "com.ann.gauge": { "blocked": true } }""")!.AsObject();
        Assert.True(PluginApprovals.IsListed(list, "com.ann.gauge", "ann/gauge"));
        Assert.Null(PluginApprovals.Find(list, "com.ann.gauge", "ann/gauge", beta: true));
        Assert.Null(PluginApprovals.Find(list, null, "ann/gauge", beta: true));
    }

    [Fact]
    public void Only_the_approved_file_passes()
    {
        var approval = PluginApprovals.Find(List, "com.ann.gauge", "ann/gauge", beta: false)!;
        PluginApprovals.Verify(approval, "good"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => PluginApprovals.Verify(approval, "swapped"u8.ToArray()));
    }
}
