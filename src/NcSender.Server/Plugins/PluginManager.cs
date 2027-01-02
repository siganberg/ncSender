using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Plugins;

public class PluginManager : IPluginManager
{
    private readonly ILogger<PluginManager> _logger;
    private readonly IBroadcaster _broadcaster;
    private readonly IJsPluginEngine _jsEngine;
    private readonly ISettingsManager _settingsManager;


    private string PluginsDir => PathUtils.GetPluginsDir();
    private string RegistryPath => Path.Combine(PathUtils.GetUserDataDir(), "plugins.json");

    public PluginManager(
        ILogger<PluginManager> logger,
        IBroadcaster broadcaster,
        IJsPluginEngine jsEngine,
        ISettingsManager settingsManager)
    {
        _logger = logger;
        _broadcaster = broadcaster;
        _jsEngine = jsEngine;
        _settingsManager = settingsManager;

        // Auto-load enabled command plugins on startup
        LoadEnabledCommandPlugins();
    }

    // ListAll: scan pluginsDir for subdirectories with manifest.json, merge with registry state
    public List<PluginInfo> ListAll()
    {
        var manifests = LoadManifests();
        var registry = LoadRegistry();
        var result = new List<PluginInfo>();

        foreach (var manifest in manifests)
        {
            var entry = registry.Find(r => r.Id == manifest.Id);
            result.Add(new PluginInfo
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Version = manifest.Version,
                Author = manifest.Author,
                Description = manifest.Description,
                Category = manifest.Category,
                Enabled = entry?.Enabled ?? false,
                Priority = entry?.Priority ?? 0,
                Icon = manifest.Icon,
                HasIcon = !string.IsNullOrEmpty(manifest.Icon)
                    && File.Exists(Path.Combine(PluginsDir, manifest.Id, manifest.Icon)),
                Repository = manifest.Repository,
                ConfigUi = manifest.ConfigUi,
                InstalledAt = DateTime.TryParse(entry?.InstalledAt, out var dt) ? dt : DateTime.MinValue,
                UpdatedAt = DateTime.MinValue,
                RunState = entry?.Enabled == true && _runState.TryGetValue(manifest.Id, out var run) ? run.State : null,
                RunError = entry?.Enabled == true && _runState.TryGetValue(manifest.Id, out var runErr) ? runErr.Error : null,
                Manifest = manifest
            });
        }

        return result.OrderBy(p => p.Priority).ToList();
    }

    // ListLoaded: return only enabled plugins sorted by priority
    public List<PluginInfo> ListLoaded()
    {
        return ListAll().Where(p => p.Enabled).OrderBy(p => p.Priority).ToList();
    }

    public void NotifySettingsApplied(string reason) => _jsEngine.NotifySettingsApplied(reason);

    // Enable: update registry, enforce exclusive categories (tool-changer allows only one)
    public void Enable(string pluginId)
    {
        var manifests = LoadManifests();
        var manifest = manifests.Find(m => m.Id == pluginId);
        if (manifest is null) throw new ArgumentException($"Plugin '{pluginId}' not found");

        var registry = LoadRegistry();

        // Enforce exclusive categories
        if (manifest.Category == "tool-changer")
        {
            foreach (var entry in registry)
            {
                var otherManifest = manifests.Find(m => m.Id == entry.Id);
                if (otherManifest?.Category == "tool-changer" && entry.Id != pluginId)
                {
                    entry.Enabled = false;
                    _jsEngine.UnloadPlugin(entry.Id);
                    _runState.TryRemove(entry.Id, out _);
                }
            }
        }

        var existing = registry.Find(r => r.Id == pluginId);
        if (existing is not null)
        {
            existing.Enabled = true;
            existing.Name = manifest.Name;
            existing.Version = manifest.Version;
            existing.Category = manifest.Category;
            existing.Repository = manifest.Repository;
        }
        else
        {
            registry.Add(new PluginRegistryEntry
            {
                Id = pluginId,
                Name = manifest.Name,
                Version = manifest.Version,
                Category = manifest.Category,
                Enabled = true,
                InstalledAt = DateTime.UtcNow.ToString("o"),
                Priority = manifest.Priority > 0 ? manifest.Priority : registry.Count,
                Repository = manifest.Repository
            });
        }

        SaveRegistry(registry);

        // Load command plugin into JS engine if applicable
        TryLoadCommandPlugin(pluginId, manifest);

        // Sync tool settings from plugin config to server settings
        SyncToolSettingsOnEnable(pluginId);

        _ = _broadcaster.Broadcast("plugins:tools-changed",
            new WsPluginToolsChanged(pluginId, true), NcSenderJsonContext.Default.WsPluginToolsChanged);
        _logger.LogInformation("Plugin {PluginId} enabled", pluginId);
    }

    // Disable
    public void Disable(string pluginId)
    {
        var registry = LoadRegistry();
        var existing = registry.Find(r => r.Id == pluginId);
        if (existing is not null)
        {
            existing.Enabled = false;
            SaveRegistry(registry);
        }

        // Unload command plugin from JS engine
        _jsEngine.UnloadPlugin(pluginId);
        _runState.TryRemove(pluginId, out _);

        // Only reset tool settings if this plugin is the current tool source
        SyncToolSettingsOnDisable(pluginId);

        _ = _broadcaster.Broadcast("plugins:tools-changed",
            new WsPluginToolsChanged(pluginId, false), NcSenderJsonContext.Default.WsPluginToolsChanged);
        _logger.LogInformation("Plugin {PluginId} disabled", pluginId);
    }

    // Reorder: accept list of pluginIds, reassign priorities 0..N
    public void Reorder(List<string> pluginIds)
    {
        var registry = LoadRegistry();
        for (var i = 0; i < pluginIds.Count; i++)
        {
            var entry = registry.Find(r => r.Id == pluginIds[i]);
            if (entry is not null)
                entry.Priority = i;
        }
        SaveRegistry(registry);
    }

    // Install from ZIP stream
    public async Task InstallAsync(Stream zipStream, string? filename = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ncsender-plugin-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
            {
                archive.ExtractToDirectory(tempDir);
            }

            // Find manifest.json - might be in a subdirectory
            var manifestPath = FindManifest(tempDir);
            if (manifestPath is null)
                throw new InvalidOperationException("No manifest.json found in plugin archive");

            var manifestDir = Path.GetDirectoryName(manifestPath)!;
            var manifestJson = await File.ReadAllTextAsync(manifestPath);
            var manifest = JsonSerializer.Deserialize(manifestJson, NcSenderJsonContext.Default.PluginManifest);
            if (manifest is null || string.IsNullOrEmpty(manifest.Id))
                throw new InvalidOperationException("Invalid plugin manifest");

            // A plugin built for a newer ncSender (e.g. a beta) must not land
            // on an older one. Dev builds skip the check.
            var appVersion = BuildVersion.Value;
            if (!string.IsNullOrWhiteSpace(manifest.MinAppVersion)
                && !appVersion.Contains("-dev", StringComparison.Ordinal)
                && NcSender.Server.Updates.UpdateService.CompareVersions(appVersion, manifest.MinAppVersion) < 0)
                throw new InvalidOperationException(
                    $"{manifest.Name} {manifest.Version} needs ncSender {manifest.MinAppVersion} or newer (this is {appVersion}).");

            var targetDir = Path.Combine(PluginsDir, manifest.Id);
            var isUpdate = Directory.Exists(targetDir);
            if (isUpdate)
                Directory.Delete(targetDir, true);

            Directory.CreateDirectory(Path.GetDirectoryName(targetDir)!);
            MoveDirectory(manifestDir, targetDir);

            // Check exclusive category conflict for new installs
            var registry = LoadRegistry();
            var existingEntry = registry.Find(r => r.Id == manifest.Id);
            var shouldEnable = existingEntry?.Enabled ?? true;

            if (!isUpdate && shouldEnable && IsExclusiveCategory(manifest.Category))
            {
                var manifests = LoadManifests();
                var hasConflict = registry.Any(r =>
                    r.Id != manifest.Id &&
                    r.Enabled &&
                    manifests.Find(m => m.Id == r.Id)?.Category == manifest.Category);

                if (hasConflict)
                    shouldEnable = false;
            }

            var existingInstalledAt = existingEntry?.InstalledAt;
            registry.RemoveAll(r => r.Id == manifest.Id);
            registry.Add(new PluginRegistryEntry
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Version = manifest.Version,
                Category = manifest.Category,
                Enabled = shouldEnable,
                InstalledAt = !string.IsNullOrEmpty(existingInstalledAt) ? existingInstalledAt : DateTime.UtcNow.ToString("o"),
                Priority = manifest.Priority > 0 ? manifest.Priority : registry.Count,
                Repository = manifest.Repository
            });
            SaveRegistry(registry);

            if (shouldEnable)
            {
                TryLoadCommandPlugin(manifest.Id, manifest);
                SyncToolSettingsOnEnable(manifest.Id);
            }

            await _broadcaster.Broadcast("plugins:tools-changed",
                new WsPluginToolsChanged(manifest.Id, shouldEnable), NcSenderJsonContext.Default.WsPluginToolsChanged);

            _logger.LogInformation("Plugin {PluginId} installed (enabled={Enabled})", manifest.Id, shouldEnable);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    // Install from URL
    // Install the latest release of a plugin repository (the Plugin Manager's
    // Install button). The release lookup goes through GitHubApi's cache
    // instead of the browser calling GitHub itself.
    public async Task InstallLatestFromRepositoryAsync(string repository)
    {
        var repoPath = ExtractGitHubRepoPath(repository)
            ?? throw new InvalidOperationException($"Not a GitHub repository: {repository}");
        var approvals = await PluginApprovals.GetAsync()
            ?? throw new InvalidOperationException("The list of approved plugins can't be read. Check the internet connection and try again.");
        var approved = PluginApprovals.Find(approvals, null, repoPath, beta: false)
            ?? throw new InvalidOperationException("This plugin hasn't been approved yet.");
        await InstallApprovedAsync(approved);
    }

    private async Task InstallApprovedAsync(PluginApproval approved)
    {
        using var http = new HttpClient();
        var zip = await http.GetByteArrayAsync(approved.Url);
        PluginApprovals.Verify(approved, zip);
        using var stream = new MemoryStream(zip);
        await InstallAsync(stream);
    }

    public async Task InstallFromUrlAsync(string url)
    {
        using var http = new HttpClient();
        using var response = await http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync();
        await InstallAsync(stream);
    }

    // Uninstall: disable first (if enabled) to clean up settings, then delete
    public void Uninstall(string pluginId)
    {
        var registry = LoadRegistry();
        var entry = registry.Find(r => r.Id == pluginId);

        if (entry?.Enabled == true)
            Disable(pluginId);

        var pluginDir = Path.Combine(PluginsDir, pluginId);
        if (Directory.Exists(pluginDir))
            Directory.Delete(pluginDir, true);

        registry = LoadRegistry();
        registry.RemoveAll(r => r.Id == pluginId);
        SaveRegistry(registry);

        _logger.LogInformation("Plugin {PluginId} uninstalled", pluginId);
    }

    // GetSettings: read from shared plugin-config dir (V1-compatible)
    // Path: {userDataDir}/plugin-config/{pluginId}/config.json
    public Dictionary<string, JsonElement> GetSettings(string pluginId)
    {
        var configPath = Path.Combine(PathUtils.GetPluginConfigDir(), pluginId, "config.json");
        if (!File.Exists(configPath))
            return new Dictionary<string, JsonElement>();

        try
        {
            var json = File.ReadAllText(configPath);
            return JsonSerializer.Deserialize(json, NcSenderJsonContext.Default.DictionaryStringJsonElement)
                ?? new Dictionary<string, JsonElement>();
        }
        catch
        {
            return new Dictionary<string, JsonElement>();
        }
    }

    // SaveSettings: write to shared plugin-config dir (V1-compatible).
    // The engine reload + tool-settings sync are dispatched to a background
    // task on purpose: both take JsPluginEngine's global _lock, which is
    // ALSO held during any in-flight plugin JS callback (onBeforeCommand,
    // onAfterJobEnd, etc.) and during `context.showDialog()` waits (which
    // can block up to 10 minutes). Doing the reload inline would let the
    // PUT /api/plugins/{id}/settings request block on that lock — the
    // plugin's own Save button spins forever waiting for the response.
    // Running it in the background lets the PUT return immediately after
    // the config file is on disk; the reload happens when the lock frees.
    /// <summary>
    /// The Manual Tool Changer has slots only with RapidChangeSolo (autoSwap):
    /// its Magazine Size (numberOfTools). Tools in those slots go through the
    /// Solo; anything else, the probe included, is swapped by hand. Without the
    /// Solo there are no slots: every tool is a hand swap.
    /// </summary>
    internal static int ManualToolChangerSlots(IReadOnlyDictionary<string, JsonElement> settings)
    {
        var solo = settings.TryGetValue("autoSwap", out var autoSwap) && autoSwap.ValueKind == JsonValueKind.True;
        if (!solo || !settings.TryGetValue("numberOfTools", out var n)) return 0;
        var count = n.ValueKind switch
        {
            JsonValueKind.Number when n.TryGetInt32(out var i) => i,
            JsonValueKind.String when int.TryParse(n.GetString(), out var i) => i,
            _ => 0
        };
        return Math.Max(0, count);
    }

    public void SaveSettings(string pluginId, Dictionary<string, JsonElement> settings)
    {
        var configDir = Path.Combine(PathUtils.GetPluginConfigDir(), pluginId);
        Directory.CreateDirectory(configDir);

        var configPath = Path.Combine(configDir, "config.json");
        var json = JsonSerializer.Serialize(settings, NcSenderJsonContext.Default.DictionaryStringJsonElement);
        File.WriteAllText(configPath, json);

        if (_jsEngine.HasPlugin(pluginId))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var manifest = LoadManifest(pluginId);
                    if (manifest is not null)
                        TryLoadCommandPlugin(pluginId, manifest);
                    SyncToolSettingsOnEnable(pluginId);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Deferred plugin reload/tool-sync failed for {PluginId}", pluginId);
                }
            });
        }
    }

    // Reload: reload JS engine for command plugins
    public void Reload(string pluginId)
    {
        var manifest = LoadManifest(pluginId);
        if (manifest is not null && _jsEngine.HasPlugin(pluginId))
            TryLoadCommandPlugin(pluginId, manifest);

        _logger.LogInformation("Plugin {PluginId} reloaded", pluginId);
    }

    // GetToolMenuItems: scan loaded plugins for toolMenu entries
    public List<PluginToolMenuItem> GetToolMenuItems()
    {
        var loaded = ListLoaded();
        var items = new List<PluginToolMenuItem>();

        foreach (var plugin in loaded)
        {
            if (plugin.Manifest?.ToolMenu is null || Retired.ContainsKey(plugin.Id)) continue;
            foreach (var entry in plugin.Manifest.ToolMenu)
            {
                items.Add(new PluginToolMenuItem
                {
                    Id = entry.Id,
                    PluginId = plugin.Id,
                    Label = entry.Label,
                    Icon = entry.Icon,
                    ClientOnly = entry.ClientOnly,
                    Version = plugin.Manifest.Version ?? ""
                });
            }
        }

        return items;
    }

    // GetConfigUi: read HTML file
    public string? GetConfigUi(string pluginId)
    {
        // A retired plugin's own page can still rewrite and load a program
        if (Retired.ContainsKey(pluginId)) return null;
        var manifest = LoadManifest(pluginId);
        if (manifest is null || string.IsNullOrEmpty(manifest.ConfigUi)) return null;

        var configPath = Path.Combine(PluginsDir, pluginId, manifest.ConfigUi);
        return File.Exists(configPath) ? File.ReadAllText(configPath) : null;
    }

    // HasConfig
    public bool HasConfig(string pluginId)
    {
        if (Retired.ContainsKey(pluginId)) return false;
        var manifest = LoadManifest(pluginId);
        if (manifest is null || string.IsNullOrEmpty(manifest.ConfigUi)) return false;

        var configPath = Path.Combine(PluginsDir, pluginId, manifest.ConfigUi);
        return File.Exists(configPath);
    }

    // GetIconPath
    public string? GetIconPath(string pluginId)
    {
        var manifest = LoadManifest(pluginId);
        if (manifest is null || string.IsNullOrEmpty(manifest.Icon)) return null;

        var iconPath = Path.Combine(PluginsDir, pluginId, manifest.Icon);
        return File.Exists(iconPath) ? iconPath : null;
    }

    public string? GetPluginFilePath(string pluginId, string filename)
    {
        if (string.IsNullOrWhiteSpace(filename)) return null;

        var pluginDir = Path.GetFullPath(Path.Combine(PluginsDir, pluginId));
        var filePath = Path.GetFullPath(Path.Combine(pluginDir, filename));

        // Prevent path traversal
        if (!filePath.StartsWith(pluginDir, StringComparison.Ordinal)) return null;

        return File.Exists(filePath) ? filePath : null;
    }

    private async Task AddReleaseNotesAsync(PluginUpdateInfo info, PluginApproval approved)
    {
        try
        {
            using var doc = JsonDocument.Parse(await NcSender.Server.Infrastructure.GitHubApi.GetJsonAsync(
                $"https://api.github.com/repos/{approved.RepoPath}/releases/tags/{Uri.EscapeDataString(approved.Tag)}"));
            if (doc.RootElement.TryGetProperty("body", out var body)) info.ReleaseNotes = body.GetString() ?? "";
            if (doc.RootElement.TryGetProperty("published_at", out var at)) info.PublishedAt = at.GetString();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No release notes for {Tag}", approved.Tag);
        }
    }

    // CheckUpdate: the approved release of a listed plugin, or GitHub's latest for one the user installed themselves
    public async Task<PluginUpdateInfo> CheckUpdateAsync(string pluginId)
    {
        var manifest = LoadManifest(pluginId);
        if (manifest is null)
            return new PluginUpdateInfo { CurrentVersion = "", LatestVersion = "" };

        var result = new PluginUpdateInfo { CurrentVersion = manifest.Version };

        if (string.IsNullOrEmpty(manifest.Repository)) return result;

        try
        {
            var repoPath = ExtractGitHubRepoPath(manifest.Repository);
            if (repoPath is null) return result;

            // Stable channel: GitHub's "latest" release, which never includes a
            // pre-release, so plugin betas can't reach it. Beta channel: the
            // newest release of any kind, betas included.
            // The beta channel is stored as "development".
            var channel = _settingsManager.GetSetting<string>("updateChannel", "stable") ?? "stable";
            var beta = channel.Equals("development", StringComparison.OrdinalIgnoreCase)
                || channel.Equals("beta", StringComparison.OrdinalIgnoreCase);

            // A plugin from the registry is only ever offered its approved release.
            var approvals = await PluginApprovals.GetAsync();
            if (approvals is null) return result;
            if (PluginApprovals.IsListed(approvals, manifest.Id, repoPath))
            {
                if (PluginApprovals.Find(approvals, manifest.Id, repoPath, beta) is not { } approved) return result;
                result.LatestVersion = approved.Version;
                result.UpdateAvailable = NcSender.Server.Updates.UpdateService.CompareVersions(approved.Version, manifest.Version) > 0;
                result.ReleaseUrl = $"https://github.com/{approved.RepoPath}/releases/tag/{approved.Tag}";
                if (result.UpdateAvailable)
                {
                    result.DownloadUrl = approved.Url;
                    result.Approval = approved;
                }
                await AddReleaseNotesAsync(result, approved);
                return result;
            }

                using var doc = JsonDocument.Parse(await NcSender.Server.Infrastructure.GitHubApi.GetJsonAsync(beta
                ? $"https://api.github.com/repos/{repoPath}/releases?per_page=20"
                : $"https://api.github.com/repos/{repoPath}/releases/latest"));
            var release = doc.RootElement;
            if (beta)
            {
                JsonElement? best = null;
                foreach (var r in doc.RootElement.EnumerateArray())
                {
                    if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
                    if (best is null || NcSender.Server.Updates.UpdateService.CompareVersions(
                            (r.GetProperty("tag_name").GetString() ?? "").TrimStart('v'),
                            (best.Value.GetProperty("tag_name").GetString() ?? "").TrimStart('v')) > 0)
                        best = r;
                }
                if (best is null) return result;
                release = best.Value;
            }
            var tagName = release.GetProperty("tag_name").GetString() ?? "";
            var latestVersion = tagName.TrimStart('v');
            result.LatestVersion = latestVersion;
            // Only ever offer something newer: a beta tester on a plugin beta
            // must not be "updated" back to the older stable release.
            result.UpdateAvailable = NcSender.Server.Updates.UpdateService.CompareVersions(latestVersion, manifest.Version) > 0;

            if (release.TryGetProperty("html_url", out var htmlUrl))
                result.ReleaseUrl = htmlUrl.GetString() ?? "";

            if (release.TryGetProperty("published_at", out var publishedAt))
                result.PublishedAt = publishedAt.GetString();

            if (release.TryGetProperty("body", out var body))
                result.ReleaseNotes = body.GetString() ?? "";

            if (result.UpdateAvailable && release.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        result.DownloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check updates for plugin {PluginId}", pluginId);
        }

        return result;
    }

    // Update: download latest release ZIP, extract over existing, preserve settings
    public async Task UpdateAsync(string pluginId)
    {
        var updateInfo = await CheckUpdateAsync(pluginId);
        if (!updateInfo.UpdateAvailable || string.IsNullOrEmpty(updateInfo.DownloadUrl))
            throw new InvalidOperationException("No update available");

        // Preserve settings
        var settingsPath = Path.Combine(PluginsDir, pluginId, "settings.json");
        string? savedSettings = File.Exists(settingsPath) ? await File.ReadAllTextAsync(settingsPath) : null;

        if (updateInfo.Approval is PluginApproval approved) await InstallApprovedAsync(approved);
        else await InstallFromUrlAsync(updateInfo.DownloadUrl);

        // Restore settings
        if (savedSettings is not null)
        {
            settingsPath = Path.Combine(PluginsDir, pluginId, "settings.json");
            await File.WriteAllTextAsync(settingsPath, savedSettings);
        }

        _logger.LogInformation("Plugin {PluginId} updated to {Version}", pluginId, updateInfo.LatestVersion);
    }

    // --- Plugin message dialog ---

    public PluginDialogInfo? GetPluginMessageDialog(string normalizedName, string messageCode)
    {
        try
        {
            var plugins = ListLoaded();
            var plugin = plugins.Find(p =>
                NormalizePluginId(p.Id).Equals(normalizedName, StringComparison.OrdinalIgnoreCase));

            if (plugin?.Manifest?.Messages is null || plugin.Manifest.Messages.Count == 0)
                return null;

            if (!plugin.Manifest.Messages.TryGetValue(messageCode, out var config))
            {
                // Strip the tool number suffix (LOAD_MESSAGE_MANUAL_5 → LOAD_MESSAGE_MANUAL,
                // MANUAL_SWAP_TOOL_13_TO_5 → MANUAL_SWAP_TOOL)
                var parts = PluginMessageCode.Split(messageCode);
                if (parts.Tool is null || !plugin.Manifest.Messages.TryGetValue(parts.Base, out config))
                    return null;
            }

            var settings = GetSettings(plugin.Id);
            var abortEventGcode = settings.TryGetValue("abortEventGcode", out var abort)
                ? abort.ToString() ?? ""
                : "";

            int? holdMs = null;
            int? countdownSec = null;
            bool? chainSteps = null;
            // Generic dialog-timing overrides. Any plugin can add a
            // `dialogBehavior` object to its settings:
            //   { holdMs: 1000, countdownSec: 5, chainSteps: false }
            if (settings.TryGetValue("dialogBehavior", out var mdRaw)
                && mdRaw is System.Text.Json.JsonElement mdEl
                && mdEl.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (mdEl.TryGetProperty("holdMs", out var hMs) && hMs.TryGetInt32(out var hv)) holdMs = hv;
                if (mdEl.TryGetProperty("countdownSec", out var cSec) && cSec.TryGetInt32(out var cv)) countdownSec = cv;
                if (mdEl.TryGetProperty("chainSteps", out var ch)
                    && (ch.ValueKind == System.Text.Json.JsonValueKind.True
                        || ch.ValueKind == System.Text.Json.JsonValueKind.False))
                    chainSteps = ch.GetBoolean();
            }

            return new PluginDialogInfo
            {
                PluginId = plugin.Id,
                Title = config.Title,
                Message = config.Message,
                ContinueLabel = config.ContinueLabel,
                AbortEventGcode = abortEventGcode,
                Heading = config.Heading,
                ContinueTask = config.ContinueTask,
                ContinueNote = config.ContinueNote,
                Buttons = config.Buttons,
                HoldMs = holdMs,
                CountdownSec = countdownSec,
                ChainSteps = chainSteps
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get plugin message dialog for {Name}:{Code}", normalizedName, messageCode);
            return null;
        }
    }

    private static string NormalizePluginId(string pluginId)
    {
        var lastDot = pluginId.LastIndexOf('.');
        return lastDot >= 0 ? pluginId[(lastDot + 1)..] : pluginId;
    }

    public string ApplyOnGcodeProgramLoad(string content, IReadOnlyDictionary<string, object?> context)
    {
        // A plugin that should have prepared the program but didn't (not
        // running, or it threw) leaves the program without its lines, e.g.
        // AutoDustBoot's retracts. The program still loads, but jobs are
        // refused until it is loaded again with the plugin working.
        var current = content;
        var missed = new List<string>();
        foreach (var plugin in ListLoaded())
        {
            if (plugin.Manifest?.Events is null) continue;
            if (!plugin.Manifest.Events.Any(e => string.Equals(e, "onGcodeProgramLoad", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (!_jsEngine.HasPlugin(plugin.Id))
            {
                missed.Add($"{plugin.Id}	{plugin.Name} (not running)");
                continue;
            }

            try
            {
                _logger.LogInformation("Running onGcodeProgramLoad for plugin {PluginId}", plugin.Id);
                current = _jsEngine.ProcessOnGcodeProgramLoad(plugin.Id, current, context);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "onGcodeProgramLoad failed for {PluginId}", plugin.Id);
                missed.Add($"{plugin.Id}	{plugin.Name} ({ex.Message})");
            }
        }

        SetProgramMissedBy(missed);
        return current;
    }

    // --- Plugins that must run ---

    private readonly ConcurrentDictionary<string, PluginRunStatus> _runState = new();
    // Plugins that should have prepared the loaded program but didn't, as
    // "<id>	<what happened>" lines.
    private List<string> _programMissedBy = ReadProgramMissedBy();

    private sealed record PluginRunStatus(string State, string? Error);

    // Plugins that change what is sent to the machine: if one is enabled but
    // not running, motion it should have shaped goes out without it.
    private static bool ChangesCommands(PluginManifest m) =>
        !string.IsNullOrEmpty(m.Commands)
        && m.Events.Any(e => string.Equals(e, "onBeforeCommand", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(e, "onGcodeProgramLoad", StringComparison.OrdinalIgnoreCase));

    public string? GetMotionBlocker() =>
        MotionBlocker(ListLoaded(), _jsEngine.HasPlugin, _programMissedBy);

    internal static string? MotionBlocker(List<PluginInfo> enabled, Func<string, bool> isRunning, List<string> programMissedBy)
    {
        foreach (var plugin in enabled)
        {
            if (plugin.Manifest is null || !ChangesCommands(plugin.Manifest) || isRunning(plugin.Id))
                continue;
            var why = plugin.RunState switch
            {
                "quarantined" => "quarantined after ncSender stopped twice while loading it",
                "failed" => $"failed to load: {plugin.RunError}",
                _ => "not loaded",
            };
            return $"{plugin.Name} is enabled but not running ({why}). Retry or disable it in Settings > Plugins";
        }

        // Only plugins still enabled count: disabling one is a choice to run without it.
        var enabledIds = enabled.Select(p => p.Id).ToHashSet();
        var missed = programMissedBy
            .Select(l => l.Split('	', 2))
            .Where(f => f.Length == 2 && enabledIds.Contains(f[0]))
            .Select(f => f[1])
            .ToList();
        return missed.Count == 0 ? null
            : $"The loaded program was not prepared by {string.Join(", ", missed)}. Load it again once the plugin is running";
    }

    public void Retry(string pluginId)
    {
        ClearLoadingMarker(pluginId);
        var manifest = LoadManifest(pluginId);
        var enabled = LoadRegistry().Find(r => r.Id == pluginId)?.Enabled == true;
        if (manifest is not null && enabled)
        {
            try
            {
                TryLoadCommandPlugin(pluginId, manifest);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Retry of plugin {PluginId} failed", pluginId);
            }
        }
        _ = _broadcaster.Broadcast("plugins:tools-changed",
            new WsPluginToolsChanged(pluginId, enabled), NcSenderJsonContext.Default.WsPluginToolsChanged);
        _logger.LogInformation("Plugin {PluginId} retried: {State}", pluginId,
            _runState.TryGetValue(pluginId, out var s) ? s.State : "nothing to run");
    }

    // Kept on disk: after a restart the program comes back from the cache
    // without plugins running on it, so the flag has to survive too.
    private static string ProgramMissedByPath =>
        Path.Combine(PathUtils.GetUserDataDir(), "program-not-prepared.txt");

    private static List<string> ReadProgramMissedBy()
    {
        try { return File.Exists(ProgramMissedByPath) ? File.ReadAllLines(ProgramMissedByPath).Where(l => l.Length > 0).ToList() : []; }
        catch { return []; }
    }

    private void SetProgramMissedBy(List<string> missed)
    {
        _programMissedBy = missed;
        try
        {
            if (missed.Count == 0) File.Delete(ProgramMissedByPath);
            else File.WriteAllLines(ProgramMissedByPath, missed);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record the program's plugin preparation");
        }
    }

    // --- Command plugin helpers ---

    private void LoadEnabledCommandPlugins()
    {
        try
        {
            var loaded = ListLoaded();
            _logger.LogInformation("Startup: {Count} enabled plugins found", loaded.Count);
            foreach (var plugin in loaded)
            {
                _logger.LogInformation("Startup: plugin {Id}, hasManifest={HasManifest}, events=[{Events}], commands={Commands}",
                    plugin.Id,
                    plugin.Manifest is not null,
                    plugin.Manifest is not null ? string.Join(",", plugin.Manifest.Events) : "",
                    plugin.Manifest?.Commands ?? "");

                if (plugin.Manifest is not null)
                {
                    try
                    {
                        TryLoadCommandPlugin(plugin.Id, plugin.Manifest);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to load command plugin {PluginId}", plugin.Id);
                    }
                }

                // Re-sync tool settings from enabled tool-changer plugins on startup
                SyncToolSettingsOnEnable(plugin.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to auto-load command plugins on startup");
        }
    }

    // Plugins that must not run any more, whatever version is installed. They
    // stay installed (the user disables or uninstalls them) but never load; an
    // enabled one blocks jobs through GetMotionBlocker with the reason below.
    internal static readonly IReadOnlyDictionary<string, string> Retired = new Dictionary<string, string>
    {
        // Rewrites M6 T<Tool ID> to its slot number. With Tool ID numbering that
        // slot number is read as another Tool ID; with Slot numbering it looks
        // tools up in the slot-shaped list. Either way it can load the wrong tool.
        ["com.ncsender.dynamic-tool-slot-mapper"] =
            "retired: Tool ID numbering (Settings > Tool Changer) replaces it, and it can load the wrong tool. Disable or uninstall it",
    };

    private void TryLoadCommandPlugin(string pluginId, PluginManifest manifest)
    {
        if (Retired.TryGetValue(pluginId, out var retired))
        {
            _logger.LogWarning("Plugin {PluginId} is retired and will not load: {Reason}", pluginId, retired);
            _jsEngine.UnloadPlugin(pluginId);
            _runState[pluginId] = new("failed", retired);
            return;
        }

        // Load the commands module if any JS-driven event OR the "background"
        // marker is declared. Accessory plugins that only need setInterval
        // (e.g. status-driven LED accessories) use ["background"] alone.
        var hasJsEvent = manifest.Events.Contains("onBeforeCommand")
            || manifest.Events.Contains("onGcodeProgramLoad")
            || manifest.Events.Contains("onAfterJobEnd")
            || manifest.Events.Contains("onToolChangeStart")
            || manifest.Events.Contains("onToolChangeEnd")
            || manifest.Events.Contains("onControllerError")
            || manifest.Events.Contains("background");
        if (!hasJsEvent || string.IsNullOrEmpty(manifest.Commands))
        {
            _runState.TryRemove(pluginId, out _);
            _logger.LogInformation("Plugin {PluginId}: skipping load (events={Events}, commands={Commands})",
                pluginId, string.Join(",", manifest.Events), manifest.Commands);
            return;
        }

        var commandsPath = Path.Combine(PluginsDir, pluginId, manifest.Commands);
        _logger.LogInformation("Plugin {PluginId}: loading commands from {Path} (exists={Exists})",
            pluginId, commandsPath, File.Exists(commandsPath));

        if (!File.Exists(commandsPath))
        {
            _logger.LogWarning("Commands file not found for plugin {PluginId}: {Path}", pluginId, commandsPath);
            _runState[pluginId] = new("failed", $"{manifest.Commands} not found");
            return;
        }

        // Quarantine gate. A plugin whose engine.Execute(source) SIGABRTs
        // the .NET AOT runtime is uncatchable — the whole server dies and
        // systemd restarts it into the same crash on the same plugin,
        // forever. To survive that, we drop a marker on disk BEFORE the
        // load and remove it after a successful load. If the same marker
        // is still there on the next startup, that plugin@version killed
        // us last boot; skip it and warn.
        //
        // The marker records the version so a fixed upgrade automatically
        // clears quarantine; a re-install of the same broken version does
        // not. Manual recovery: delete the file under plugin-quarantine/.
        var version = manifest.Version;
        if (IsQuarantined(pluginId, version))
        {
            _logger.LogWarning(
                "Plugin {PluginId}@{Version} is QUARANTINED — the previous startup died while loading it. Skipping. Delete {Path} to retry.",
                pluginId, version, GetQuarantineMarkerPath(pluginId));
            _runState[pluginId] = new("quarantined", null);
            return;
        }

        var settings = GetSettings(pluginId);
        _logger.LogInformation("Plugin {PluginId}: settings keys = [{Keys}]",
            pluginId, string.Join(", ", settings.Keys));

        MarkLoading(pluginId, version);
        try
        {
            _jsEngine.SetPermissions(pluginId, manifest.Permissions);
            _jsEngine.LoadPlugin(pluginId, commandsPath, settings, manifest.Priority);
            ClearLoadingMarker(pluginId);
            _runState[pluginId] = new("running", null);
        }
        catch (Exception ex)
        {
            _runState[pluginId] = new("failed", ex.Message);
            // Managed exception — the load failed, but we know it wasn't a
            // native crash (or we wouldn't be here). Clear the marker so
            // the next boot retries. Native SIGABRT bypasses this catch,
            // which is exactly what leaves the marker in place.
            ClearLoadingMarker(pluginId);
            throw;
        }
    }

    private static string GetQuarantineDir()
        => Path.Combine(PathUtils.GetUserDataDir(), "plugin-quarantine");

    private static string GetQuarantineMarkerPath(string pluginId)
        => Path.Combine(GetQuarantineDir(), pluginId);

    private bool IsQuarantined(string pluginId, string version)
    {
        try
        {
            return IsQuarantinedMarker(GetQuarantineMarkerPath(pluginId), version);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read quarantine marker for {PluginId}", pluginId);
            return false;
        }
    }

    private void MarkLoading(string pluginId, string version)
    {
        try
        {
            var dir = GetQuarantineDir();
            Directory.CreateDirectory(dir);
            WriteLoadingMarker(GetQuarantineMarkerPath(pluginId), version);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write quarantine marker for {PluginId}", pluginId);
        }
    }

    // Quarantined only after the same version died while loading on two
    // startups in a row. One interrupted startup (power cut, the app killed
    // while starting) gets another try; a plugin that really crashes the
    // runtime fails again and is caught. A new plugin version clears it.
    internal static bool IsQuarantinedMarker(string path, string version)
    {
        if (!File.Exists(path)) return false;
        var (markedVersion, failures) = ReadMarker(path);
        return markedVersion == version && failures >= 2;
    }

    // Written just before loading; counts consecutive startups that died
    // while loading this version.
    internal static void WriteLoadingMarker(string path, string version)
    {
        var (markedVersion, failures) = File.Exists(path) ? ReadMarker(path) : ("", 0);
        var count = (markedVersion == version ? failures : 0) + 1;
        // WriteThrough + Flush(true) forces the write past OS buffers
        // so the marker survives a SIGABRT in the very next moment.
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write,
            FileShare.None, 4096, FileOptions.WriteThrough);
        var bytes = System.Text.Encoding.UTF8.GetBytes($"{version}\n{count}");
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    // Marker: "<version>\n<failed startups>". A marker from before the count
    // was kept holds only the version and counts as one failed startup.
    internal static (string Version, int Failures) ReadMarker(string path)
    {
        var lines = File.ReadAllText(path).Split('\n', StringSplitOptions.TrimEntries);
        var failures = lines.Length > 1 && int.TryParse(lines[1], out var n) ? n : 1;
        return (lines[0], failures);
    }

    private void ClearLoadingMarker(string pluginId)
    {
        try
        {
            var path = GetQuarantineMarkerPath(pluginId);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clear quarantine marker for {PluginId}", pluginId);
        }
    }

    private void SyncToolSettingsOnEnable(string pluginId)
    {
        try
        {
            var settings = GetSettings(pluginId);

            // A tool changer still being set up (e.g. a wizard drilling its
            // locator pins before the magazine and tool setter are mounted)
            // says so with "toolChangerReady": false. It then claims no tool
            // settings, and gives back the ones it holds, so no $TLS runs at
            // a tool setter that is not there. Missing or true: as before.
            if (settings.TryGetValue("toolChangerReady", out var ready) && ready.ValueKind == JsonValueKind.False)
            {
                _logger.LogInformation("Plugin {PluginId} reports its tool changer is not ready, not claiming tool settings", pluginId);
                SyncToolSettingsOnDisable(pluginId);
                return;
            }

            // Only sync if this plugin has tool-changer settings.
            // Field aliases across shipped plugins:
            //   ManualToolChange  → numberOfTools
            //   RapidChangeATC    → pockets
            //   Pneumatic ATC     → slots
            var isManual = settings.ContainsKey("numberOfTools")
                || pluginId.Contains("manualtoolchange", StringComparison.OrdinalIgnoreCase);
            var hasToolChanger = isManual
                || settings.ContainsKey("pockets")
                || settings.ContainsKey("slots");
            if (!hasToolChanger)
            {
                _logger.LogDebug("Plugin {PluginId} has no tool-changer settings, skipping tool sync", pluginId);
                return;
            }

            var toolSettings = new JsonObject();

            if (isManual)
            {
                // ManualToolChange: manual + tls always on; a magazine only
                // with RapidChangeSolo (see ManualToolChangerSlots).
                toolSettings["count"] = ManualToolChangerSlots(settings);
                toolSettings["manual"] = true;
                toolSettings["tls"] = true;
                toolSettings["probe"] = settings.TryGetValue("addProbe", out var addProbe)
                    && addProbe.ValueKind == JsonValueKind.True;
            }
            else
            {
                // ATC-style: RapidChange uses `pockets`, Pneumatic uses `slots`.
                // Read either — first found wins.
                if (settings.TryGetValue("pockets", out var pockets))
                    toolSettings["count"] = JsonValue.Create(Convert.ToInt32(pockets.ToString()));
                else if (settings.TryGetValue("slots", out var slots))
                    toolSettings["count"] = JsonValue.Create(Convert.ToInt32(slots.ToString()));

                if (settings.TryGetValue("toolSensor", out var toolSensor))
                {
                    // RapidChange convention: single dropdown enumerates
                    // "TLS" / "Probe" / etc; parse the string.
                    var sensorStr = toolSensor.ToString() ?? "";
                    toolSettings["tls"] = sensorStr.Contains("TLS", StringComparison.OrdinalIgnoreCase)
                        || sensorStr.Contains("Probe", StringComparison.OrdinalIgnoreCase);
                    toolSettings["probe"] = sensorStr.Contains("Probe", StringComparison.OrdinalIgnoreCase);
                }
                else if (settings.ContainsKey("tlsMode"))
                {
                    // Pneumatic-style: no toolSensor key; TLS presence is
                    // implicit — plugin always defines a toolsetter routine
                    // gated by `tlsMode` (library/always). Surface the TLS
                    // button; probe stays default (not exposed by Pneumatic).
                    toolSettings["tls"] = true;
                }

                // Explicit addProbe setting takes precedence over sensor-derived default
                if (settings.TryGetValue("probe", out var probeCfg) && probeCfg.ValueKind == JsonValueKind.Object)
                {
                    toolSettings["probe"] = probeCfg.TryGetProperty("enabled", out var probeEnabled)
                        && probeEnabled.ValueKind == JsonValueKind.True;
                    if (probeCfg.TryGetProperty("toolNumber", out var probeTool)
                        && probeTool.TryGetInt32(out var probeToolNumber) && probeToolNumber > 0)
                        toolSettings["probeToolNumber"] = probeToolNumber;
                }

                if (settings.TryGetValue("addProbe", out var addProbe))
                    toolSettings["probe"] = addProbe.ValueKind == JsonValueKind.True;

                toolSettings["manual"] = true;
            }

            toolSettings["source"] = pluginId;

            var patch = new JsonObject { ["tool"] = toolSettings };
            _settingsManager.SaveSettings(patch).GetAwaiter().GetResult();
            BroadcastSettingsDelta(patch);
            _logger.LogInformation("Synced tool settings from plugin {PluginId}", pluginId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to sync tool settings on enable for plugin {PluginId}", pluginId);
        }
    }

    private void SyncToolSettingsOnDisable(string pluginId)
    {
        try
        {
            // Only reset if this plugin is the current tool source
            var currentSettings = _settingsManager.ReadAll();
            var currentSource = currentSettings["tool"]?["source"]?.GetValue<string>() ?? "";
            if (currentSource != pluginId)
            {
                _logger.LogDebug("Plugin {PluginId} is not the tool source ({Source}), skipping tool reset", pluginId, currentSource);
                return;
            }

            // Reset source to null (matches the default state used by
            // SettingsManager). Using "" here would leave the client's
            // toolCountDisabled gate (toolSource !== null) stuck in the
            // disabled state, so the tool-library footer controls stayed
            // greyed out even with no plugin tool-changer active.
            var toolSettings = new JsonObject
            {
                ["count"] = 0,
                ["manual"] = false,
                ["tls"] = false,
                ["probe"] = false,
                ["source"] = null
            };
            var patch = new JsonObject { ["tool"] = toolSettings };
            _settingsManager.SaveSettings(patch).GetAwaiter().GetResult();
            BroadcastSettingsDelta(patch);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to reset tool settings on disable");
        }
    }

    private void BroadcastSettingsDelta(JsonObject patch)
    {
        using var doc = JsonDocument.Parse(patch.ToJsonString());
        _ = _broadcaster.Broadcast("settings-changed", doc.RootElement.Clone());
    }

    // --- Helpers ---

    private List<PluginManifest> LoadManifests()
    {
        var result = new List<PluginManifest>();
        if (!Directory.Exists(PluginsDir)) return result;

        foreach (var dir in Directory.GetDirectories(PluginsDir))
        {
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) continue;

            try
            {
                var json = File.ReadAllText(manifestPath);
                var manifest = JsonSerializer.Deserialize(json, NcSenderJsonContext.Default.PluginManifest);
                if (manifest is not null && manifest.Platforms.ContainsKey("pro-v2"))
                    result.Add(manifest);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load manifest from {Dir}", dir);
            }
        }

        return result;
    }

    private PluginManifest? LoadManifest(string pluginId)
    {
        var manifestPath = Path.Combine(PluginsDir, pluginId, "manifest.json");
        if (!File.Exists(manifestPath)) return null;

        try
        {
            var json = File.ReadAllText(manifestPath);
            return JsonSerializer.Deserialize(json, NcSenderJsonContext.Default.PluginManifest);
        }
        catch
        {
            return null;
        }
    }

    private List<PluginRegistryEntry> LoadRegistry()
    {
        if (!File.Exists(RegistryPath))
            return [];

        try
        {
            var json = File.ReadAllText(RegistryPath);
            return JsonSerializer.Deserialize(json, NcSenderJsonContext.Default.ListPluginRegistryEntry) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void SaveRegistry(List<PluginRegistryEntry> registry)
    {
        Directory.CreateDirectory(PluginsDir);
        var json = JsonSerializer.Serialize(registry, NcSenderJsonContext.Default.ListPluginRegistryEntry);
        File.WriteAllText(RegistryPath, json);
    }

    private static readonly HashSet<string> ExclusiveCategories = new(StringComparer.OrdinalIgnoreCase) { "tool-changer" };

    private static bool IsExclusiveCategory(string? category) =>
        !string.IsNullOrEmpty(category) && ExclusiveCategories.Contains(category);

    private static string? FindManifest(string directory)
    {
        var directManifest = Path.Combine(directory, "manifest.json");
        if (File.Exists(directManifest)) return directManifest;

        // Check one level deep (common with GitHub release zips)
        foreach (var subDir in Directory.GetDirectories(directory))
        {
            var subManifest = Path.Combine(subDir, "manifest.json");
            if (File.Exists(subManifest)) return subManifest;
        }

        return null;
    }

    /// Move a directory, falling back to recursive copy + delete when source and
    /// target are on different filesystems (EXDEV / "Invalid cross-device link").
    private static void MoveDirectory(string source, string target)
    {
        try
        {
            Directory.Move(source, target);
        }
        catch (IOException)
        {
            CopyDirectoryRecursive(source, target);
            Directory.Delete(source, true);
        }
    }

    private static void CopyDirectoryRecursive(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectoryRecursive(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    private static string? ExtractGitHubRepoPath(string url)
    {
        // Extract "owner/repo" from GitHub URL
        try
        {
            var uri = new Uri(url);
            if (uri.Host != "github.com") return null;
            var segments = uri.AbsolutePath.Trim('/').Split('/');
            return segments.Length >= 2 ? $"{segments[0]}/{segments[1]}" : null;
        }
        catch
        {
            return null;
        }
    }
}
