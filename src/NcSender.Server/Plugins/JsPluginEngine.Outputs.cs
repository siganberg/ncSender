using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime.Interop;

namespace NcSender.Server.Plugins;

/// <summary>
/// pluginContext.outputs: outputs the plugin adds to ncSender, listed with the
/// controller's own in Settings > Auxiliary Outputs (see PluginOutputRegistry).
///
///   outputs.register({ id, name, onSet })  add one; onSet(on, settings) switches it
///   outputs.setState(id, on)               say what it is now (it changed by itself, or a web call came back)
///   outputs.remove(id)                     take it away
///   outputs.command(id, on)                the G-code line that switches it, for macros
///
/// After onSet returns, the output is taken to be in the state asked for.
/// Return false (or throw) when it was not switched, or when the answer comes
/// later: call setState once it is known.
/// </summary>
public partial class JsPluginEngine
{
    private const int MaxOutputNameLength = 40;

    private readonly PluginOutputRegistry _outputs;

    private JsObject BuildOutputs(Engine engine, string pluginId)
    {
        var outputs = new JsObject(engine);

        outputs.Set("register", new ClrFunction(engine, "register", (_, args) =>
        {
            if (args.Length == 0 || args[0] is not ObjectInstance options) return JsBoolean.False;
            var id = options.Get("id");
            var name = options.Get("name");
            var onSet = options.Get("onSet");
            if (!id.IsString() || !PluginOutputRegistry.IsValidId(id.AsString()) || onSet is not Jint.Native.Function.Function)
            {
                _logger.LogWarning("pluginContext.outputs.register from {PluginId} needs an id (letters, digits, - and _) and an onSet function", pluginId);
                return JsBoolean.False;
            }
            var outputId = id.AsString();
            var label = name.IsString() && name.AsString().Trim().Length > 0 ? name.AsString().ReplaceLineEndings(" ").Trim() : outputId;
            if (label.Length > MaxOutputNameLength) label = label[..MaxOutputNameLength];
            // Switched off the controller's write loop and one at a time, like
            // the tool change hooks: a plugin may be slow, and on must reach it
            // before the off that follows.
            _outputs.Register(pluginId, outputId, label,
                on => QueueHook(() => RunOutputSet(pluginId, engine, outputId, onSet, on)));
            return JsBoolean.True;
        }));

        outputs.Set("setState", new ClrFunction(engine, "setState", (_, args) =>
        {
            if (args.Length > 0 && args[0].IsString())
                _outputs.SetState(pluginId, args[0].AsString(), args.Length > 1 && Jint.Runtime.TypeConverter.ToBoolean(args[1]));
            return JsValue.Undefined;
        }));

        outputs.Set("remove", new ClrFunction(engine, "remove", (_, args) =>
        {
            if (args.Length > 0 && args[0].IsString()) _outputs.Remove(pluginId, args[0].AsString());
            return JsValue.Undefined;
        }));

        outputs.Set("command", new ClrFunction(engine, "command", (_, args) =>
        {
            if (args.Length == 0 || !args[0].IsString()) return JsValue.Undefined;
            var on = args.Length < 2 || Jint.Runtime.TypeConverter.ToBoolean(args[1]);
            return PluginOutputRegistry.Command(pluginId, args[0].AsString(), on);
        }));

        return outputs;
    }

    private void RunOutputSet(string pluginId, Engine engine, string outputId, JsValue onSet, bool on)
    {
        lock (_lock)
        {
            // A reload replaced the engine this function belongs to.
            if (!_plugins.TryGetValue(pluginId, out var state) || !ReferenceEquals(state.JintEngine, engine)) return;
            try
            {
                var result = onSet.Call(on ? JsBoolean.True : JsBoolean.False, state.CachedSettings);
                // Not switched (or not yet): screens that already showed the
                // new state go back to what the output really is.
                if (result.IsBoolean() && !result.AsBoolean()) { _outputs.Refresh(); return; }
                _outputs.SetState(pluginId, outputId, on);
            }
            catch (Exception ex)
            {
                _outputs.Refresh();
                _logger.LogWarning(ex, "Plugin {PluginId} could not switch its output {Output} {State}", pluginId, outputId, on ? "on" : "off");
            }
        }
    }
}
