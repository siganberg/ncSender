using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Pendant;
using NcSender.Server.Plugins;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace NcSender.Server.Tests;

// pluginContext.outputs: outputs a plugin adds (a Wi-Fi relay), switched by
// "(PLUGIN:<pluginId>:out <id> <0|1>)" instead of borrowing a controller pin.
public class PluginOutputsTests : IDisposable
{
    private const string Id = "com.example.shelly";
    private readonly PluginOutputRegistry _outputs = new();
    private readonly JsPluginEngine _engine;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();

    public PluginOutputsTests()
    {
        var serverContext = new Mock<IServerContext>();
        serverContext.Setup(c => c.State).Returns(new ServerState());
        _engine = new JsPluginEngine(
            NullLogger<JsPluginEngine>.Instance,
            new PluginDialogDispatcher(new Mock<IBroadcaster>().Object, NullLogger<PluginDialogDispatcher>.Instance),
            new Mock<IGateService>().Object, new Mock<IToolService>().Object, new Mock<IDongleDeviceService>().Object,
            new Mock<NcSender.Server.Tools.IPendingToolTloWriteback>().Object, serverContext.Object,
            new Mock<IFirmwareService>().Object, new Mock<ICncController>().Object, new Mock<IServiceProvider>().Object,
            outputs: _outputs);
    }

    public void Dispose()
    {
        _engine.UnloadPlugin(Id);
        _dir.Delete(true);
    }

    private void Load(string body)
    {
        var file = Path.Combine(_dir.FullName, "commands.js");
        File.WriteAllText(file, "function buildInitialConfig(raw) { return raw; }\nvar calls = [];\n" + body);
        _engine.LoadPlugin(Id, file, new());
    }

    private const string Dust = "pluginContext.outputs.register({ id: 'dust', name: 'Dust collector', onSet: (on) => { calls.push(on); } });";

    [Theory]
    [InlineData("(PLUGIN:com.example.shelly:out dust 1)", "com.example.shelly", "dust", true)]
    [InlineData("(plugin:COM.EXAMPLE.SHELLY:OUT DUST 0)", "COM.EXAMPLE.SHELLY", "DUST", false)]
    public void Reads_a_plugin_output_line(string line, string pluginId, string id, bool on)
    {
        Assert.True(PluginOutputRegistry.TryReadCommand(line, out var p, out var i, out var o));
        Assert.Equal((pluginId, id, on), (p, i, o));
    }

    [Theory]
    [InlineData("M64 P1")]
    [InlineData("(DONGLE:xio:out 1 1)")]
    [InlineData("(PLUGIN:a:out dust 2)")]
    [InlineData("(PLUGIN:a:out dust 1) G0 X1")]
    public void Leaves_other_lines_alone(string line) =>
        Assert.False(PluginOutputRegistry.TryReadCommand(line, out _, out _, out _));

    [Fact]
    public async Task A_registered_output_is_listed_and_switched_by_its_command()
    {
        Load(Dust);
        Assert.Equal(new PluginOutputInfo(Id, "dust", "Dust collector", false), Assert.Single(_outputs.List()));

        // Commands may arrive upper-cased.
        Assert.True(_outputs.Request(Id.ToUpperInvariant(), "DUST", true));
        await _engine.ToolChangeHooksIdle;

        Assert.Equal("true", _engine.EvaluateForTest(Id, "calls.join(',')"));
        Assert.True(Assert.Single(_outputs.List()).On);
        Assert.True(PendantManager.IsAuxOn(PluginOutputRegistry.Command(Id, "dust", true), new MachineState(), null, _outputs));
    }

    [Fact]
    public async Task Returning_false_or_throwing_leaves_the_state_alone()
    {
        Load("""
            pluginContext.outputs.register({ id: 'later', onSet: (on) => false });
            pluginContext.outputs.register({ id: 'broken', onSet: (on) => { throw new Error('no answer'); } });
            """);
        _outputs.Request(Id, "later", true);
        _outputs.Request(Id, "broken", true);
        await _engine.ToolChangeHooksIdle;
        Assert.All(_outputs.List(), o => Assert.False(o.On));

        // The plugin reports it once the device answered.
        _engine.EvaluateForTest(Id, "pluginContext.outputs.setState('later', true)");
        Assert.True(_outputs.List().Single(o => o.Id == "later").On);
    }

    [Fact]
    public void Register_needs_a_plain_id_and_a_function()
    {
        Load("""
            var bad = [
              pluginContext.outputs.register({ id: 'has space', onSet: () => {} }),
              pluginContext.outputs.register({ id: 'nofn' }),
              pluginContext.outputs.register({ id: 'a:b', onSet: () => {} })
            ].join(',');
            """);
        Assert.Equal("false,false,false", _engine.EvaluateForTest(Id, "bad"));
        Assert.Empty(_outputs.List());
    }

    [Fact]
    public void Command_gives_the_line_for_macros() =>
        Assert.Equal("(PLUGIN:com.example.shelly:out dust 1)|(PLUGIN:com.example.shelly:out dust 0)",
            LoadAnd(Dust, "pluginContext.outputs.command('dust') + '|' + pluginContext.outputs.command('dust', false)"));

    private string? LoadAnd(string body, string script)
    {
        Load(body);
        return _engine.EvaluateForTest(Id, script);
    }

    [Fact]
    public void Unloading_or_reloading_the_plugin_drops_its_outputs()
    {
        Load(Dust);
        Load("pluginContext.outputs.register({ id: 'light', onSet: () => {} });");
        Assert.Equal("light", Assert.Single(_outputs.List()).Id);

        _engine.UnloadPlugin(Id);
        Assert.Empty(_outputs.List());
        Assert.False(_outputs.Request(Id, "light", true));
    }

    [Fact]
    public void Off_command_matches_the_on_command()
    {
        Assert.Equal("(PLUGIN:a.b:out dust 0)", PendantManager.DeriveOffFromOn("(PLUGIN:a.b:out dust 1)"));
        Assert.Null(PluginOutputRegistry.OffCommand("(PLUGIN:a.b:out dust 0)"));
    }
}
