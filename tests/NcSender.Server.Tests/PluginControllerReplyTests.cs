using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Plugins;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace NcSender.Server.Tests;

// pluginContext.sendCommand with a callback: the Pneumatic ATC reads the
// startup lines ($N) this way before it clears Sienci's.
public class PluginControllerReplyTests
{
    [Fact]
    public async Task A_plugin_reads_the_reply_and_acts_on_it()
    {
        var cnc = new Mock<ICncController>();
        var sent = new List<(string Command, bool Silent)>();
        var acted = new TaskCompletionSource();
        cnc.Setup(c => c.SendCommandAsync(It.IsAny<string>(), It.IsAny<CommandOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string command, CommandOptions? options, CancellationToken _) =>
            {
                lock (sent) sent.Add((command, options?.Meta?.Silent == true));
                if (command == "$N")
                {
                    cnc.Raise(c => c.DataReceived += null, "$N0=G65P200", "system");
                    cnc.Raise(c => c.DataReceived += null, "$N1=", "system");
                }
                else acted.TrySetResult();
                return Task.FromResult(new CommandResult { Status = "success" });
            });
        var serverContext = new Mock<IServerContext>();
        serverContext.Setup(c => c.State).Returns(new ServerState());
        var engine = new JsPluginEngine(
            NullLogger<JsPluginEngine>.Instance,
            new PluginDialogDispatcher(new Mock<IBroadcaster>().Object, NullLogger<PluginDialogDispatcher>.Instance),
            new Mock<IGateService>().Object, new Mock<IToolService>().Object, new Mock<IDongleDeviceService>().Object,
            new Mock<NcSender.Server.Tools.IPendingToolTloWriteback>().Object, serverContext.Object,
            new Mock<IFirmwareService>().Object, cnc.Object, new Mock<IServiceProvider>().Object);
        var dir = Directory.CreateTempSubdirectory();
        var file = Path.Combine(dir.FullName, "commands.js");
        File.WriteAllText(file, """
            function buildInitialConfig(raw) { return raw; }
            function onSettingsApplied() {
              pluginContext.sendCommand('$N', '$N', function (reply) {
                var lines = Array.from(reply.lines);
                if (reply.ok && lines.length === 2 && lines[0] === '$N0=G65P200') pluginContext.sendCommand('$N0=');
              });
            }
            """);
        try
        {
            engine.LoadPlugin("reply", file, new());
            await acted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            lock (sent) Assert.Equal([("$N", true), ("$N0=", false)], sent);
        }
        finally
        {
            engine.UnloadPlugin("reply");
            dir.Delete(true);
        }
    }
}
