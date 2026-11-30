using System.Text.RegularExpressions;
using NcSender.Core.Interfaces;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Plugins;

/// <summary>One output a plugin registered, as the client sees it.</summary>
public sealed record PluginOutputInfo(string PluginId, string Id, string Name, bool On);

/// <summary>
/// Outputs that plugins add to ncSender (pluginContext.outputs): a Wi-Fi
/// relay, a smart plug, anything the plugin can switch itself. They are not
/// controller pins. One is switched by the G-code comment
///
///   (PLUGIN:&lt;pluginId&gt;:out &lt;id&gt; 1)      and … 0) for off
///
/// which works from an Auxiliary Output switch, a macro or a job; the
/// controller only ever sees a comment.
/// </summary>
public sealed partial class PluginOutputRegistry
{
    private sealed class Entry
    {
        public required string PluginId { get; init; }
        public required string Id { get; init; }
        public required string Name { get; set; }
        public required Action<bool> Set { get; set; }
        public bool On { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly List<Entry> _entries = new();
    private readonly IServiceProvider? _services;

    public PluginOutputRegistry(IServiceProvider? services = null) => _services = services;

    [GeneratedRegex(@"^\(PLUGIN:([^:()\s]+):out\s+([A-Za-z0-9_-]+)\s+([01])\)$", RegexOptions.IgnoreCase)]
    private static partial Regex CommandPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    public static string Command(string pluginId, string id, bool on) => $"(PLUGIN:{pluginId}:out {id} {(on ? 1 : 0)})";

    /// <summary>Reads a plugin-output line; false for anything else.</summary>
    public static bool TryReadCommand(string? command, out string pluginId, out string id, out bool on)
    {
        pluginId = id = "";
        on = false;
        var m = CommandPattern().Match((command ?? "").Trim());
        if (!m.Success) return false;
        pluginId = m.Groups[1].Value;
        id = m.Groups[2].Value;
        on = m.Groups[3].Value == "1";
        return true;
    }

    /// <summary>The "off" line for an "on" line, or null when it isn't one.</summary>
    public static string? OffCommand(string? onCommand) =>
        TryReadCommand(onCommand, out var pluginId, out var id, out var on) && on ? Command(pluginId, id, false) : null;

    public List<PluginOutputInfo> List()
    {
        lock (_lock) return _entries.Select(e => new PluginOutputInfo(e.PluginId, e.Id, e.Name, e.On)).ToList();
    }

    /// <summary>Adds an output, or renames/rewires one registered before (its state is kept).</summary>
    public void Register(string pluginId, string id, string name, Action<bool> set)
    {
        lock (_lock)
        {
            if (Find(pluginId, id) is { } existing)
            {
                existing.Name = name;
                existing.Set = set;
            }
            else
            {
                _entries.Add(new Entry { PluginId = pluginId, Id = id, Name = name, Set = set });
            }
        }
        Announce();
    }

    public void Remove(string pluginId, string id)
    {
        lock (_lock)
        {
            if (Find(pluginId, id) is not { } entry) return;
            _entries.Remove(entry);
        }
        Announce();
    }

    public void RemovePlugin(string pluginId)
    {
        lock (_lock)
        {
            if (_entries.RemoveAll(e => Same(e.PluginId, pluginId)) == 0) return;
        }
        Announce();
    }

    /// <summary>
    /// Asks the plugin to switch an output. False when no such output is
    /// registered (its plugin is off or removed): nothing happens then.
    /// </summary>
    public bool Request(string pluginId, string id, bool on)
    {
        Action<bool> set;
        lock (_lock)
        {
            if (Find(pluginId, id) is not { } entry) return false;
            set = entry.Set;
        }
        set(on);
        return true;
    }

    /// <summary>What the output is now, as the plugin last said.</summary>
    public void SetState(string pluginId, string id, bool on)
    {
        lock (_lock)
        {
            if (Find(pluginId, id) is not { } entry || entry.On == on) return;
            entry.On = on;
        }
        Announce();
    }

    /// <summary>State of the output an "on" line names; null when it isn't registered.</summary>
    public bool? IsOn(string? onCommand)
    {
        if (!TryReadCommand(onCommand, out var pluginId, out var id, out _)) return null;
        lock (_lock) return Find(pluginId, id)?.On;
    }

    private Entry? Find(string pluginId, string id) =>
        _entries.Find(e => Same(e.PluginId, pluginId) && Same(e.Id, id));

    // Commands are upper-cased on some paths before they are matched.
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Sends the list again, e.g. after a switch the plugin refused.</summary>
    public void Refresh() => Announce();

    private void Announce()
    {
        if (_services?.GetService(typeof(IBroadcaster)) is IBroadcaster broadcaster)
            _ = broadcaster.Broadcast("plugin:outputs", List(), NcSenderJsonContext.Default.ListPluginOutputInfo);
    }
}
