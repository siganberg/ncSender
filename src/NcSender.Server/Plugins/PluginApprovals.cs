using System.Security.Cryptography;
using System.Text.Json.Nodes;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Plugins;

/// <summary>A plugin release that was reviewed: exactly this file may be installed.</summary>
public sealed record PluginApproval(
    string Id, string Version, string Sha256, string Url, string Tag, string? MinAppVersion)
{
    public string RepoPath => string.Join('/', new Uri(Url).AbsolutePath.Trim('/').Split('/').Take(2));
}

/// <summary>
/// The plugin releases approved for the Plugin Manager (approved.json in the plugin registry).
/// A listed plugin installs and updates only to a file on this list, checked by its hash, so a
/// plugin that was fine when it was added can't turn harmful in an update, or swap its zip after
/// the review.
///
/// Plugins the user installed from a file or link are theirs, and are not on the list.
/// </summary>
public static class PluginApprovals
{
    private const string ListUrl =
        "https://raw.githubusercontent.com/siganberg/ncSender.plugins-registry/main/approved.json";

    /// <summary>The list, or null when it can't be read: then nothing is known to be safe.</summary>
    public static async Task<JsonObject?> GetAsync()
    {
        try
        {
            return JsonNode.Parse(await GitHubApi.GetJsonAsync(ListUrl).ConfigureAwait(false)) as JsonObject;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The approved release of a repository's plugin. On the beta channel, the newer of the two.</summary>
    internal static PluginApproval? Find(JsonObject list, string? pluginId, string repoPath, bool beta)
    {
        foreach (var (id, channels) in list)
        {
            if (pluginId is not null && id != pluginId) continue;
            var stable = Read(id, channels?["stable"]);
            var newest = beta ? Newer(stable, Read(id, channels?["beta"])) : stable;
            if (newest is not null && SameSource(newest, pluginId, repoPath)) return newest;
        }
        return null;
    }

    /// <summary>Whether the plugin comes from the registry. A fork keeps the id, but not the owner.</summary>
    internal static bool IsListed(JsonObject list, string pluginId, string repoPath) =>
        // Taken out after it was live: offered from nowhere
        list[pluginId]?["blocked"] is not null
        || new[] { "stable", "beta" }.Any(channel =>
            Read(pluginId, list[pluginId]?[channel]) is { } approval && SameSource(approval, pluginId, repoPath));

    public static void Verify(PluginApproval approval, byte[] zip)
    {
        if (!Convert.ToHexString(SHA256.HashData(zip)).Equals(approval.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This isn't the plugin file that was approved, so it wasn't installed.");
    }

    private static bool SameSource(PluginApproval approval, string? pluginId, string repoPath) =>
        pluginId is null
            ? approval.RepoPath.Equals(repoPath, StringComparison.OrdinalIgnoreCase)
            : approval.RepoPath.Split('/')[0].Equals(repoPath.Split('/')[0], StringComparison.OrdinalIgnoreCase);

    private static PluginApproval? Newer(PluginApproval? a, PluginApproval? b) =>
        a is null || b is not null && NcSender.Server.Updates.UpdateService.CompareVersions(b.Version, a.Version) > 0 ? b : a;

    private static PluginApproval? Read(string id, JsonNode? node)
    {
        string? Text(string name) => node?[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
        return Text("version") is { } version && Text("sha256") is { Length: 64 } sha256
            && Text("url") is { } url && url.StartsWith("https://github.com/", StringComparison.Ordinal)
                ? new PluginApproval(id, version, sha256, url, Text("tag") ?? "", Text("minAppVersion"))
                : null;
    }
}
