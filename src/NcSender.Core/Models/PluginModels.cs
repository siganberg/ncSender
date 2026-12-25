using System.Text.Json;
using System.Text.Json.Serialization;

namespace NcSender.Core.Models;

public class PlatformsConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) { }
            return new Dictionary<string, string>();
        }

        var dict = new Dictionary<string, string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            reader.Read();
            dict[key] = reader.GetString()!;
        }
        return dict;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var kvp in value)
        {
            writer.WriteString(kvp.Key, kvp.Value);
        }
        writer.WriteEndObject();
    }
}

public class PluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string MinAppVersion { get; set; } = "";
    public string Entry { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Repository { get; set; } = "";
    [JsonConverter(typeof(PlatformsConverter))]
    public Dictionary<string, string> Platforms { get; set; } = new();
    public List<string> Events { get; set; } = [];
    public List<string> Permissions { get; set; } = [];
    public string Commands { get; set; } = "";
    public string ConfigUi { get; set; } = "";
    public int Priority { get; set; }
    public List<PluginToolMenuEntry> ToolMenu { get; set; } = [];
    public Dictionary<string, PluginMessageConfig> Messages { get; set; } = new();
}

public class PluginMessageConfig
{
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string ContinueLabel { get; set; } = "Continue";
    // With a heading the app draws the prompt as a step list: the title
    // becomes the line above the heading, each button a row with its own
    // Task (and Done once it has run), and Continue the last row
    // (ContinueTask, with ContinueNote under it when it is its turn).
    // {toolNumber} in these reads as "T5". Without a heading the prompt
    // keeps its sentence (Message), which the pendant always shows.
    public string? Heading { get; set; }
    public string? ContinueTask { get; set; }
    public string? ContinueNote { get; set; }
    // Optional in-sequence action buttons rendered between Abort and
    // Continue. Buttons render sequentially — clicking one enables the
    // next. Null / empty preserves the legacy Abort + Continue layout,
    // so plugins that don't opt in aren't affected.
    public List<PluginDialogButton>? Buttons { get; set; }
}

public class PluginDialogButton
{
    public string Label { get; set; } = "";
    // G-code lines to send when the button is clicked. Typically `["~"]`
    // to advance past an M0 pause; can be any string ncSender accepts.
    public List<string> Gcode { get; set; } = new();
    // The step's line in a step list: what to do, and what it did.
    public string? Task { get; set; }
    public string? Done { get; set; }
}

public class PluginDialogInfo
{
    public string PluginId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string ContinueLabel { get; set; } = "Continue";
    public string AbortEventGcode { get; set; } = "";
    public string? Heading { get; set; }
    public string? ContinueTask { get; set; }
    public string? ContinueNote { get; set; }
    public List<PluginDialogButton>? Buttons { get; set; }
    // Long-press → arm hold duration (milliseconds).
    public int? HoldMs { get; set; }
    // Countdown length after arm before auto-execute (seconds).
    public int? CountdownSec { get; set; }
    // When true, a single arm cascades through every remaining step
    // without another user interaction.
    public bool? ChainSteps { get; set; }
}

public class PluginToolMenuEntry
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool ClientOnly { get; set; }
}

public class PluginRegistryEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Category { get; set; } = "";
    public bool Enabled { get; set; }
    public string InstalledAt { get; set; } = "";
    public int Priority { get; set; }
    public string Repository { get; set; } = "";
}

public class PluginToolMenuItem
{
    public string Id { get; set; } = "";
    public string PluginId { get; set; } = "";
    public string Label { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool ClientOnly { get; set; }
    // The plugin's version: the client puts it on the icon's URL (?v=), so a new release's icon is fetched
    public string Version { get; set; } = "";
}

public class PluginInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public bool Enabled { get; set; }
    public int Priority { get; set; }
    public string Icon { get; set; } = "";
    public bool HasIcon { get; set; }
    public string Repository { get; set; } = "";
    public string ConfigUi { get; set; } = "";
    public DateTime InstalledAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Enabled plugins with server-side code: "running", "quarantined" or
    // "failed" (RunError says why). Null for plugins with nothing to run.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RunState { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RunError { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PluginManifest? Manifest { get; set; }
}

public class PluginUpdateInfo
{
    [JsonPropertyName("hasUpdate")]
    public bool UpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string ReleaseNotes { get; set; } = "";
    public string ReleaseUrl { get; set; } = "";
    public string? PublishedAt { get; set; }
    /// <summary>The approved release this is (PluginApproval); null for a plugin outside the registry.</summary>
    [JsonIgnore]
    public object? Approval { get; set; }
}
