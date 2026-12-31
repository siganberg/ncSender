using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Alarms;
using NcSender.Server.Errors;
using NcSender.Server.SystemApi;
using NcSender.Server.CommandHistory;
using NcSender.Server.CommandProcessor;
using NcSender.Server.Config;
using NcSender.Server.Configuration;
using NcSender.Server.Connection;
using NcSender.Server.Protocols.Grbl;
using NcSender.Server.Protocols.GrblHal;
using NcSender.Server.Protocols.FluidNc;
using NcSender.Server.Firmware;
using NcSender.Server.MachineProfiles;
using NcSender.Server.GcodeFiles;
using NcSender.Server.Infrastructure;
using NcSender.Server.Job;
using NcSender.Server.Jogging;
using NcSender.Server.Logs;
using NcSender.Server.Macros;
using NcSender.Server.Models;
using NcSender.Server.ControllerFiles;
using NcSender.Server.GcodeAnalysis;
using NcSender.Server.Pendant;
using NcSender.Server.Dongle;
using NcSender.Server.Plugins;
using NcSender.Server.Probing;
using NcSender.Server.Tools;
using NcSender.Server.Updates;
using NcSender.Server.WebSocket;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace NcSender.Server;

[UnconditionalSuppressMessage("AOT", "IL2026:RequiresUnreferencedCode", Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
[UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode", Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
public static class ServerBuilder
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var settingsManager = new SettingsManager();
        var serverPort = settingsManager.GetSetting<int>("connection.serverPort", 8090);
        var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var envPort)
            ? envPort
            : serverPort;

        // V1-compatible log format: [2026-02-21T15:30:45.123Z] [INFO] [ModuleName] message
        const string outputTemplate = "[{Timestamp:yyyy-MM-ddTHH:mm:ss.fffZ}] [{Level:u4}] [{SourceContext}] {Message:lj}{NewLine}{Exception}";

        var logsDir = PathUtils.GetLogsDir();
        Directory.CreateDirectory(logsDir);

        var logConfig = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.With(new ShortSourceContextEnricher());

        // Only enable Console sink when not running under Electron.
        // In packaged mode, stdout goes to /dev/null and Console output causes
        // unnecessary overhead that correlates with server crashes during G-code streaming.
        if (Environment.GetEnvironmentVariable("NCSENDER_PACKAGED") is null)
        {
            logConfig = logConfig.WriteTo.Console(
                outputTemplate: outputTemplate,
                theme: Serilog.Sinks.SystemConsole.Themes.AnsiConsoleTheme.Literate);
        }

        Log.Logger = logConfig
            .WriteTo.Sink(new NcSender.Server.Logs.ResilientRollingFileSink(
                Path.Combine(logsDir, ".log"),
                new MessageTemplateTextFormatter(outputTemplate),
                retainedFileCountLimit: 30))
            .CreateLogger();

        var builder = WebApplication.CreateBuilder(args);

        builder.Host.UseSerilog();

        // Fast shutdown — don't wait 30s for WebSocket connections to close
        builder.Services.Configure<HostOptions>(opts => opts.ShutdownTimeout = TimeSpan.FromMilliseconds(100));

        // Kestrel: listen on all interfaces, allow 200MB uploads
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 200 * 1024 * 1024);
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.MultipartBodyLengthLimit = 200 * 1024 * 1024);

        // Phase 1 DI registrations
        builder.Services.AddSingleton<ISettingsManager>(settingsManager);
        builder.Services.AddSingleton<WebSocketLayer>();
        builder.Services.AddSingleton<IBroadcaster>(sp => sp.GetRequiredService<WebSocketLayer>());

        // Phase 2 DI registrations
        builder.Services.AddSingleton<IServerContext, ServerContext>();
        // Classic Grbl first: grblHAL's greeting match also accepts its greeting.
        builder.Services.AddSingleton<IProtocolHandler, GrblProtocol>();
        builder.Services.AddSingleton<IProtocolHandler, GrblHalProtocol>();
        builder.Services.AddSingleton<IProtocolHandler, FluidNcProtocol>();
        builder.Services.AddSingleton<ICncController, CncController>();
        builder.Services.AddSingleton<CncEventBridge>();
        builder.Services.AddSingleton<AutoConnectService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<AutoConnectService>());

        // Phase 3 DI registrations
        builder.Services.AddSingleton<IToolProjection, NcSender.Server.CommandProcessor.ToolProjection>();
        builder.Services.AddSingleton<IToolChangeTracker, NcSender.Server.CommandProcessor.ToolChangeTracker>();
        builder.Services.AddSingleton<IControllerErrorFeed, NcSender.Server.Connection.ControllerErrorFeed>();
        builder.Services.AddSingleton<NcSender.Server.CommandProcessor.CommandProcessor>();
        builder.Services.AddSingleton<IGcodeFileService, GcodeFileService>();
        builder.Services.AddSingleton<IJobManager, JobManager>();
        builder.Services.AddSingleton<NcSender.Server.Job.HomeToolMeasure>();

        // Phase 4 DI registrations
        builder.Services.AddSingleton<ICommandHistoryService, CommandHistoryService>();
        builder.Services.AddSingleton<IMacroService, MacroService>();
        builder.Services.AddSingleton<ToolService>();
        builder.Services.AddSingleton<IToolService>(sp => sp.GetRequiredService<ToolService>());
        builder.Services.AddHostedService<NcSender.Server.Tools.ToolLibraryDefault>();
        // Auto-writeback of TLS probe results into the tool library, gated
        // by a per-tool "arm" flag set from the plugin via
        // pluginContext.armTlsWriteback(toolNumber).
        builder.Services.AddSingleton<NcSender.Server.Tools.IPendingToolTloWriteback,
            NcSender.Server.Tools.PendingToolTloWriteback>();
        builder.Services.AddHostedService<NcSender.Server.Tools.TloWritebackListener>();
        builder.Services.AddHostedService<NcSender.Server.Tools.ToolLengthOnAbort>();
        builder.Services.AddSingleton<IFirmwareService, FirmwareService>();
        builder.Services.AddSingleton<MachineProfileService>();
        builder.Services.AddSingleton<IConfigService, ConfigService>();
        builder.Services.AddSingleton<IAlarmService, AlarmService>();
        builder.Services.AddSingleton<IErrorService, ErrorService>();
        builder.Services.AddSingleton<ILogService, LogService>();
        builder.Services.AddSingleton<IProbeService, ProbeService>();
        builder.Services.AddSingleton<NcSender.Server.Probing.BacklashCompensation>();
        builder.Services.AddSingleton<IJogManager, JogManager>();
        builder.Services.AddSingleton<IBackupService>(sp =>
            new NcSender.Server.Backup.BackupService(
                sp.GetRequiredService<ILogger<NcSender.Server.Backup.BackupService>>(),
                edition: "community"));
        builder.Services.AddSingleton<IExternalDriveService, NcSender.Server.ExternalDrives.ExternalDriveService>();

        // Phase 5 DI registrations
        builder.Services.AddSingleton<NcSender.Server.Plugins.PluginDialogDispatcher>();
        builder.Services.AddSingleton<IGateService, NcSender.Server.GateDialog.GateDialogService>();
        builder.Services.AddSingleton<PluginOutputRegistry>();
        builder.Services.AddSingleton<IJsPluginEngine, JsPluginEngine>();
        builder.Services.AddSingleton<ICommandProcessor>(sp =>
        {
            var inner = sp.GetRequiredService<NcSender.Server.CommandProcessor.CommandProcessor>();
            var pipeline = new NcSender.Server.CommandProcessor.PluginCommandProcessor(
                inner,
                sp.GetRequiredService<IJsPluginEngine>(),
                sp.GetRequiredService<IToolService>(),
                sp.GetRequiredService<IServerContext>(),
                sp.GetRequiredService<IBroadcaster>(),
                sp.GetRequiredService<ISettingsManager>(),
                sp.GetRequiredService<IToolProjection>(),
                sp.GetRequiredService<ILogger<NcSender.Server.CommandProcessor.PluginCommandProcessor>>(),
                sp.GetRequiredService<IToolChangeTracker>(),
                sp.GetRequiredService<IPluginManager>()
            );

            // Close the loop: M98 expansion lives in the inner processor but
            // must dispatch body lines through the full pipeline, otherwise
            // macro lines skip every plugin onBeforeCommand hook.
            inner.Pipeline = pipeline;
            pipeline.RapidChangeInUse = () => sp.GetRequiredService<NcSender.Server.Accessories.RapidChangePower>().InUse;
            return pipeline;
        });
        builder.Services.AddSingleton<IPluginManager, PluginManager>();
        builder.Services.AddSingleton<IGcodeAnalyzer, GcodeStateAnalyzer>();
        builder.Services.AddSingleton<IControllerFileService, ControllerFileService>();
        builder.Services.AddSingleton<IPendantManager, PendantManager>();
        builder.Services.AddSingleton<IDongleDeviceService, DongleDeviceService>();
        builder.Services.AddSingleton<NcSender.Server.Dongle.InputInvertStore>();
        builder.Services.AddSingleton<NcSender.Server.Dongle.DongleOtaService>();
        builder.Services.AddSingleton<NcSender.Server.Accessories.AccessoryService>();
        builder.Services.AddSingleton<NcSender.Server.Accessories.RapidChangePower>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<NcSender.Server.Accessories.RapidChangePower>());
        // NCPROBE: NcProbeRouter arbitrates between the wireless (ESP-NOW dongle)
        // source and a wired USB source; wired wins when present. It feeds
        // status only (battery, connection). The probe signal itself never goes
        // through ncSender: probe -> transmitter -> receiver -> controller input,
        // wired. The virtual-input translator (0xA5-0xA8 realtime bytes) was
        // removed 2026-10-28 so ncSender can never drive the probe pin.
        builder.Services.AddSingleton<INcSenderUsbCatalog, NcSender.Server.Usb.NcSenderUsbCatalog>();
        // Arbitrates who owns a USB serial port, so a firmware flash can take the
        // cable off the long-lived readers instead of opening a second handle
        // beside them. Depends on nothing, so it cannot form a cycle.
        builder.Services.AddSingleton<NcSender.Server.Usb.UsbPortLeases>();
        builder.Services.AddSingleton<NcSender.Server.Usb.UsbAccessoryLink>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<NcSender.Server.Usb.UsbAccessoryLink>());
        builder.Services.AddSingleton<NcSender.Server.Dongle.NcProbeRouter>();
        builder.Services.AddSingleton<INcProbeSource>(sp => sp.GetRequiredService<NcSender.Server.Dongle.NcProbeRouter>());
        // The router filters candidate ports through INcSenderUsbCatalog, so it
        // only ever opens a device whose USB descriptors identify it as an
        // NcProbe — no resets or lock-ups on unrelated USB serial peripherals.
        // That is what the old `ncprobe.enabled` opt-in existed to prevent, so
        // the gate is gone: its only remaining effect was leaving a cabled
        // NcProbe silently unconnected. See docs/ncprobe.md.
        builder.Services.AddHostedService(sp => sp.GetRequiredService<NcSender.Server.Dongle.NcProbeRouter>());
        builder.Services.AddSingleton<IUpdateService, UpdateService>();
        builder.Services.AddSingleton<ITipsService>(sp =>
            new Tips.TipsService(sp.GetRequiredService<ILogger<Tips.TipsService>>(), "community"));
        builder.Services.AddSingleton<NcSender.Server.Devices.IPluginSerialService,
                                     NcSender.Server.Devices.PluginSerialService>();
        // For plugin-serial's server-side firmware download (bypasses browser CORS).
        builder.Services.AddHttpClient();

        // Register source-gen JSON context for AOT-compatible serialization.
        // In dev (JIT) mode the default reflection resolver is already present;
        // in AOT builds (/p:PublishAot=true) only source-gen types work.
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, NcSenderJsonContext.Default);
        });

        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.AllowAnyOrigin()
                      .AllowAnyMethod()
                      .AllowAnyHeader();
            });
        });

        configure?.Invoke(builder);

        var app = builder.Build();

        var version = BuildVersion.Value.Contains("-dev", StringComparison.Ordinal) ? "dev" : BuildVersion.Value;
        Log.Information("ncSender v{Version} on {OS}",
            version, $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        Log.Information("Listening on port {Port}", port);
        Log.Information("Data directory: {DataDir}", PathUtils.GetUserDataDir());

        // Ensure data directories exist
        PathUtils.EnsureDirectories();

        // Eagerly create CncEventBridge to wire controller events → WebSocket broadcasts
        _ = app.Services.GetRequiredService<CncEventBridge>();

        // Inject controller and job manager into WebSocketLayer for message routing
        var wsLayer = app.Services.GetRequiredService<WebSocketLayer>();
        var controller = app.Services.GetRequiredService<ICncController>();
        wsLayer.SetController(controller);
        var jobManager = app.Services.GetRequiredService<IJobManager>();
        wsLayer.SetJobManager(jobManager);
        var jogManager = app.Services.GetRequiredService<IJogManager>();
        wsLayer.SetJogManager(jogManager);
        var commandProcessor = app.Services.GetRequiredService<ICommandProcessor>();
        wsLayer.SetCommandProcessor(commandProcessor);
        var dialogDispatcher = app.Services.GetRequiredService<NcSender.Server.Plugins.PluginDialogDispatcher>();
        wsLayer.SetDialogDispatcher(dialogDispatcher);
        var gateService = app.Services.GetRequiredService<IGateService>();
        wsLayer.SetGateService(gateService);

        // Eagerly create PluginManager to load enabled command plugins into JsPluginEngine
        _ = app.Services.GetRequiredService<IPluginManager>();

        // Measures the loaded tool after the first home since power-up.
        _ = app.Services.GetRequiredService<NcSender.Server.Job.HomeToolMeasure>();

        app.UseCors();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api")
                && !context.Request.Path.StartsWithSegments("/api/pendant/status")
                && !context.Request.Path.StartsWithSegments("/api/dongle/license")
                && !context.Request.Path.StartsWithSegments("/api/dongle/devices")
                && !IsAccessoryPoll(context.Request))
            {
                var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ApiRequest");

                // Capture request body for mutation methods (skip binary uploads)
                string? body = null;
                var method = context.Request.Method;
                var contentType = context.Request.ContentType ?? "";
                var isBinary = contentType.Contains("octet-stream") || contentType.Contains("multipart/form-data");
                var isLargePayload = context.Request.ContentLength > 1024
                    || context.Request.Path.StartsWithSegments("/api/gcode-files");
                if (method is "POST" or "PATCH" or "PUT" && context.Request.ContentLength > 0 && !isBinary && !isLargePayload)
                {
                    context.Request.EnableBuffering();
                    using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
                    body = await reader.ReadToEndAsync();
                    context.Request.Body.Position = 0;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                await next();
                sw.Stop();

                // A command the sender asked to keep out of the log shouldn't
                // reappear here as an API request line quoting its body.
                var quietHeader = context.Request.Headers.ContainsKey("X-NcSender-Quiet-Log");
                if (quietHeader || (body is not null && RequestOptsOutOfLog(body)))
                {
                    // nothing — caller opted out
                }
                else if (body is not null)
                    logger.LogInformation("API {Method} {Path} {Body} responded {StatusCode} in {Elapsed}ms",
                        method, context.Request.Path, RequestLogRedactor.Redact(body), context.Response.StatusCode, sw.ElapsedMilliseconds);
                else
                    logger.LogInformation("API {Method} {Path} responded {StatusCode} in {Elapsed}ms",
                        method, context.Request.Path, context.Response.StatusCode, sw.ElapsedMilliseconds);
            }
            else
            {
                // Poll endpoints stay out of the log on success — they'd bury
                // everything else. A *failure* on one still needs to be visible:
                // /api/dongle/license returning 400 is exactly how a wedged
                // Wireless USB dongle presents, and it used to leave no trace at
                // all. Throttled per path so a dialog polling every 3s doesn't
                // flood the log while the user looks at the error.
                await next();
                if (context.Response.StatusCode >= 400 && ShouldLogQuietFailure(context.Request.Path))
                {
                    context.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("ApiRequest")
                        .LogWarning("API {Method} {Path} responded {StatusCode}",
                            context.Request.Method, context.Request.Path, context.Response.StatusCode);
                }
            }
        });
        app.UseWebSockets();

        // WebSocket endpoint at root path
        app.Map("/", async (HttpContext context, WebSocketLayer ws) =>
        {
            if (context.WebSockets.IsWebSocketRequest)
            {
                await ws.HandleConnection(context);
                return;
            }

            // SPA fallback: serve index.html for non-API, non-file requests
            var clientDist = FindClientDist();
            if (clientDist is not null)
            {
                var indexPath = Path.Combine(clientDist, "index.html");
                if (File.Exists(indexPath))
                {
                    context.Response.ContentType = "text/html";
                    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                    await context.Response.SendFileAsync(indexPath);
                    return;
                }
            }

            await context.Response.WriteAsync("ncSender Server v2 running. No client dist found.");
        });

        // Static files from client/dist
        var clientDistPath = FindClientDist();
        if (clientDistPath is not null)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(clientDistPath),
                RequestPath = "",
                ServeUnknownFileTypes = true,
                OnPrepareResponse = ctx =>
                {
                    ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                }
            });
        }

        // SPA fallback for deep-linked routes (non-API, non-file paths)
        app.MapFallback(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = 404;
                return;
            }

            var dist = FindClientDist();
            if (dist is not null)
            {
                var indexPath = Path.Combine(dist, "index.html");
                if (File.Exists(indexPath))
                {
                    context.Response.ContentType = "text/html";
                    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                    await context.Response.SendFileAsync(indexPath);
                    return;
                }
            }

            context.Response.StatusCode = 404;
        });

        // API endpoints
        MapApiEndpoints(app);

        // Phase 3 endpoints
        GcodeFileEndpoints.Map(app);
        JobEndpoints.Map(app);

        // Phase 4 endpoints
        CommandHistoryEndpoints.Map(app);
        MacroEndpoints.Map(app);
        ToolEndpoints.Map(app);
        FirmwareEndpoints.Map(app);
        MachineProfileEndpoints.Map(app);
        ConfigEndpoints.Map(app);
        AlarmEndpoints.Map(app);
        LogEndpoints.Map(app);
        ProbeEndpoints.Map(app);

        // Phase 5 endpoints
        PluginEndpoints.Map(app);
        GcodeAnalysisEndpoints.Map(app);
        ControllerFileEndpoints.Map(app);
        PendantEndpoints.Map(app);
        DongleEndpoints.Map(app);
        NcSender.Server.Accessories.AccessoryEndpoints.Map(app);
        UpdateEndpoints.Map(app);
        Tips.TipsEndpoints.Map(app);
        NcSender.Server.Devices.PluginSerialEndpoints.Map(app);
        NcSender.Server.Devices.PluginLicenseEndpoints.Map(app);
        NcSender.Server.Backup.BackupEndpoints.Map(app);
        NcSender.Server.ExternalDrives.ExternalDriveEndpoints.Map(app);
        NcSender.Server.GateDialog.GateEndpoints.Map(app);
        SystemApi.SystemEndpoints.Map(app);

        // Eagerly resolve PendantManager so its constructor subscribes to
        // CncController.ConnectionStatusChanged before the controller connects.
        // Auto-connect will fire automatically when the CNC connection is established.
        app.Services.GetRequiredService<IPendantManager>();

        // Eagerly resolve the dongle device service so its disconnect watchdog starts and the
        // PendantManager (dongle reader) has it wired for "@name" addressed-device traffic.
        var dongleDevices = app.Services.GetRequiredService<IDongleDeviceService>();
        // For the drawbar interlock: no release to a drawbar output while the spindle turns.
        var serverContextForDongle = app.Services.GetRequiredService<IServerContext>();
        dongleDevices.SpindleActive = () => serverContextForDongle.State.MachineState.SpindleActive;
        // Per-input Invert for accessories that report raw input states (Wireless I/O).
        if (dongleDevices is NcSender.Server.Dongle.DongleDeviceService dongleDeviceService)
        {
            var inputInvert = app.Services.GetRequiredService<NcSender.Server.Dongle.InputInvertStore>();
            dongleDeviceService.InputInvertMask = inputInvert.Mask;
        }

        // Restore last loaded program from previous session
        RestoreLastLoadedFile(app.Services);

        return app;
    }

    private static void RestoreLastLoadedFile(IServiceProvider services)
    {
        var settingsManager = services.GetRequiredService<ISettingsManager>();
        var lastLoadedFile = settingsManager.GetSetting<string>("lastLoadedFile");
        if (string.IsNullOrEmpty(lastLoadedFile))
            return;

        var gcodeService = services.GetRequiredService<IGcodeFileService>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("ServerBuilder");

        try
        {
            // Skip plugin transforms on startup-restore: no clients are connected yet,
            // so a plugin that calls showDialog would block the server boot indefinitely.
            gcodeService.LoadFileAsync(lastLoadedFile, applyPluginTransforms: false).GetAwaiter().GetResult();
            logger.LogInformation("Restored last loaded file: {Path}", lastLoadedFile);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to restore last loaded file: {Path}", lastLoadedFile);
            settingsManager.SaveSettings(new System.Text.Json.Nodes.JsonObject { ["lastLoadedFile"] = null })
                .GetAwaiter().GetResult();
        }
    }

    private static void MapApiEndpoints(WebApplication app)
    {
        app.MapGet("/api/health", () => Results.Ok(new HealthResponse("ok", DateTime.UtcNow.ToString("o"))));

        // Plugins call this to detect the core edition and gate Pro-only
        // features. Community always returns "community".
        app.MapGet("/api/app-info", () => Results.Ok(new AppInfoResponse("community", NcSender.Server.Plugins.JsPluginEngine.IsKiosk)));

        app.MapGet("/api/server-state", (IServerContext ctx) =>
        {
            ctx.UpdateSenderStatus();
            return Results.Ok(ctx.State);
        });

        // V1 client bootstrap endpoint — returns all init data in one call
        app.MapGet("/api/init", async (
            HttpContext context,
            IServerContext ctx,
            ISettingsManager sm,
            ICommandHistoryService cmdHistory,
            IMacroService macros,
            IToolService tools,
            IFirmwareService firmware,
            IPluginManager pluginManager) =>
        {
            ctx.UpdateSenderStatus();
            var toolList = await tools.GetAllAsync();
            var firmwareData = await firmware.GetCachedAsync();
            var loadedPlugins = pluginManager.ListLoaded();
            var isKiosk = File.Exists("/etc/ncsender/rotation");
            var rotationFile = "/etc/ncsender/rotation";
            var rotation = File.Exists(rotationFile) ? (await File.ReadAllTextAsync(rotationFile)).Trim() : "normal";
            var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var isLocal = remoteIp is "127.0.0.1" or "::1" or "::ffff:127.0.0.1" or "localhost";

            return Results.Ok(new InitResponse(
                sm.ReadAll(),
                macros.ListMacros(),
                firmwareData,
                loadedPlugins,
                cmdHistory.GetHistory(),
                toolList,
                ctx.State,
                isKiosk,
                rotation,
                isLocal));
        });

        app.MapGet("/api/serial-ports", () =>
        {
            try
            {
                var ports = System.IO.Ports.SerialPort.GetPortNames()
                    .Where(p => !SerialPortFilter.IsExcluded(p))
                    .Where(p => !OperatingSystem.IsMacOS() || !p.StartsWith("/dev/tty.", StringComparison.Ordinal))
                    .Select(p => new SerialPortItem(p, SystemEndpoints.GetSerialPortManufacturer(p)))
                    .ToArray();
                return Results.Ok(ports);
            }
            catch
            {
                return Results.Ok(Array.Empty<string>());
            }
        });

        app.MapGet("/api/settings", (ISettingsManager sm) =>
        {
            return Results.Ok(sm.ReadAll());
        });

        app.MapPost("/api/settings", async (HttpContext context, ISettingsManager sm, IBroadcaster broadcaster) =>
        {
            var body = await context.Request.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
            if (body is null) return Results.BadRequest("Invalid JSON");
            await sm.SaveSettings(body);
            if (body.ContainsKey("remoteControl"))
                await broadcaster.Broadcast("remote-control-state",
                    new WsRemoteControlState(sm.GetSetting<bool>("remoteControl.enabled", false)),
                    NcSenderJsonContext.Default.WsRemoteControlState);
            return Results.Ok(new SettingsSaveResponse(true, "Settings saved successfully", sm.ReadAll()));
        });

        app.MapGet("/api/settings/{name}", (string name, ISettingsManager sm) =>
        {
            var value = sm.GetSetting(name);
            return value is not null
                ? Results.Ok(new SettingResponse(name, value))
                : Results.NotFound(new ApiError($"Setting '{name}' not found"));
        });

        app.MapPatch("/api/settings", async (HttpContext context, ISettingsManager sm, IBroadcaster broadcaster, IPendantManager pendant,
            ICncController cnc, IServerContext serverContext, IToolService toolService, ILogger<Program> logger) =>
        {
            var body = await context.Request.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
            if (body is null) return Results.BadRequest("Invalid JSON");

            // Tool Numbering with a tool in the spindle: translate the current
            // tool number to the new scheme, or refuse (ToolNumberingSwitch).
            ToolNumberingSwitch.Plan? numberingPlan = null;
            if (body["tool"] is System.Text.Json.Nodes.JsonObject toolPatch
                && toolPatch["numbering"] is System.Text.Json.Nodes.JsonValue numberingValue
                && numberingValue.TryGetValue<string>(out var newNumbering))
            {
                var (plan, refusal) = ToolNumberingSwitch.Check(
                    ToolNumberingSwitch.Normalize(sm.GetSetting<string>(ToolNumbering.Setting, ToolNumbering.Slot)),
                    ToolNumberingSwitch.Normalize(newNumbering),
                    serverContext.State.MachineState, serverContext.State.JobLoaded?.Status,
                    await toolService.GetLibraryAsync());
                if (refusal is not null)
                {
                    logger.LogInformation("Tool Numbering change refused: {Reason}", refusal.Message);
                    return Results.Json(new ToolNumberingRefusalResponse(refusal.Message, refusal.Code, refusal.Tool, refusal.Name),
                        NcSenderJsonContext.Default.ToolNumberingRefusalResponse, statusCode: 409);
                }
                numberingPlan = plan;
            }

            await sm.SaveSettings(body);
            using var settingsDoc = System.Text.Json.JsonDocument.Parse(body.ToJsonString());
            await broadcaster.Broadcast("settings-changed", settingsDoc.RootElement.Clone());
            if (body.ContainsKey("remoteControl"))
                await broadcaster.Broadcast("remote-control-state",
                    new WsRemoteControlState(sm.GetSetting<bool>("remoteControl.enabled", false)),
                    NcSenderJsonContext.Default.WsRemoteControlState);
            pendant.NotifySettingsChanged();

            if (numberingPlan is not null && cnc.IsConnected)
            {
                logger.LogInformation("Tool Numbering changed with T{From} loaded: now T{To}", numberingPlan.From, numberingPlan.To);
                await cnc.SendCommandAsync($"M61 Q{numberingPlan.To}",
                    new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });
            }

            return Results.Ok(new SettingsSaveResponse(true, "Settings updated successfully", sm.ReadAll()));
        });

        // Phase 2: CNC endpoints
        app.MapGet("/api/cnc/status", (ICncController cnc) =>
        {
            return Results.Ok(new CncStatusResponse(cnc.IsConnected, cnc.ConnectionStatus));
        });

        app.MapPost("/api/cnc/connect", async (ICncController cnc, ISettingsManager sm) =>
        {
            var settings = new ConnectionSettings
            {
                Type = sm.GetSetting<string>("connection.type") ?? "usb",
                UsbPort = sm.GetSetting<string>("connection.usbPort") ?? "",
                BaudRate = sm.GetSetting<int>("connection.baudRate", 115200),
                Ip = sm.GetSetting<string>("connection.ip") ?? "192.168.5.1",
                Port = sm.GetSetting<int>("connection.port", 23),
                Protocol = sm.GetSetting<string>("connection.protocol") ?? "telnet",
            };

            try
            {
                await cnc.ConnectAsync(settings);
                return Results.Ok(new ConnectSuccessResponse(true, cnc.ConnectionStatus));
            }
            catch (Exception ex)
            {
                return Results.Ok(new ConnectFailResponse(false, ex.Message));
            }
        });

        app.MapPost("/api/cnc/disconnect", (ICncController cnc) =>
        {
            cnc.Disconnect();
            return Results.Ok(new ApiSuccess(true));
        });

        app.MapPost("/api/send-command", async (HttpContext context,
            ICncController cnc, ICommandProcessor processor, IServerContext serverContext,
            IBroadcaster broadcaster, ILoggerFactory loggerFactory) =>
        {
            var request = await context.Request.ReadFromJsonAsync<SendCommandRequest>();
            if (request is null || string.IsNullOrWhiteSpace(request.Command))
                return Results.BadRequest("Command is required");

            try
            {
                // Support both flat sourceId and nested meta.sourceId (V1 client sends nested)
                var sourceId = request.Meta?.SourceId ?? request.SourceId;
                var quiet = ToCommandQuiet(request.Meta?.Quiet);
                // Quiet settings must survive even when the caller didn't name
                // itself — noise control is independent of source attribution.
                var meta = sourceId is not null || quiet is not null
                    ? new CommandMeta
                    {
                        SourceId = sourceId,
                        Silent = request.Meta?.Silent ?? false,
                        Continuous = request.Meta?.Continuous ?? false,
                        Quiet = quiet
                    }
                    : null;

                // Translate hex byte input (0xHH or \xHH) to actual byte — V1: translateCommandInput
                var command = request.Command.Trim();
                string? hexDisplay = null;
                if (command.Length == 4
                    && (command.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        || command.StartsWith("\\x", StringComparison.OrdinalIgnoreCase)))
                {
                    var hexPart = command[2..];
                    if (byte.TryParse(hexPart, System.Globalization.NumberStyles.HexNumber, null, out var b))
                    {
                        hexDisplay = $"0x{hexPart.ToUpperInvariant()}";
                        command = ((char)b).ToString();
                    }
                }

                var processorContext = new CommandProcessorContext
                {
                    CommandId = request.CommandId,
                    Meta = meta,
                    MachineState = serverContext.State.MachineState,
                    LineNumber = 0
                };

                var result = await processor.ProcessAsync(command, processorContext);

                if (!result.ShouldContinue)
                    return Results.Ok(new SendSkippedResponse("skipped", result.SkipReason));

                // Send each processed command — V1 parity: unique ID per command,
                // display falls back to actual command text, not the original request
                // Stops at the first rejected line of an expansion (see ExpandedCommandSender).
                var lastResult = await NcSender.Server.CommandProcessor.ExpandedCommandSender.SendAsync(
                    cnc, broadcaster, loggerFactory.CreateLogger("SendCommand"), result.Commands,
                    cmd => new CommandOptions
                    {
                        CommandId = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24],
                        DisplayCommand = cmd.DisplayCommand ?? hexDisplay ?? cmd.Command,
                        Meta = cmd.Meta ?? meta
                    });
                return Results.Ok(lastResult);
            }
            catch (Exception ex)
            {
                return Results.Ok(new SendErrorResponse("error", ex.Message));
            }
        });
    }

    /// <summary>
    /// Revert spindle to the default defined in firmware setting $395.
    /// Queries $spindlesh to map the firmware spindle id to the M104Q spindle index.
    /// </summary>
    /// <summary>
    /// Send a command to the CNC controller and broadcast it to all clients so it appears in the terminal.
    /// </summary>
    private static async Task SendAndBroadcastCommand(ICncController cnc, IBroadcaster broadcaster, string cmd)
    {
        var id = Guid.NewGuid().ToString();
        var ts = DateTime.UtcNow.ToString("o");

        await broadcaster.Broadcast("cnc-command", new WsCncCommandStatus(
            id, cmd, cmd, "pending", ts, "system"
        ), NcSenderJsonContext.Default.WsCncCommandStatus);

        await cnc.SendCommandAsync(cmd, new CommandOptions { Meta = new CommandMeta { SourceId = "system" } });

        await broadcaster.Broadcast("cnc-command-result", new WsCncCommandStatus(
            id, cmd, cmd, "success", DateTime.UtcNow.ToString("o"), "system"
        ), NcSenderJsonContext.Default.WsCncCommandStatus);
    }

    /// <summary>Wire shape -> core model. Null when nothing was opted out of.</summary>
    private static CommandQuiet? ToCommandQuiet(SendCommandQuiet? wire)
    {
        if (wire is null) return null;
        var quiet = new CommandQuiet
        {
            TerminalCommand = wire.TerminalCommand ?? false,
            TerminalResponse = wire.TerminalResponse ?? false,
            LogCommand = wire.LogCommand ?? false,
            LogResponse = wire.LogResponse ?? false
        };
        if (!quiet.TerminalCommand && !quiet.TerminalResponse
            && !quiet.LogCommand && !quiet.LogResponse) return null;
        return quiet;
    }

    /// <summary>
    /// True when a captured request body carries meta.quiet.logCommand. Callers
    /// can also send the X-NcSender-Quiet-Log header, which is what the dev
    /// proxy keys off (it can't read bodies). Parsed
    /// rather than string-matched so a command that happens to contain the same
    /// text can't silence its own API log line. Any parse failure means "log it"
    /// — the noisy default is the safe one.
    /// </summary>
    // Last time a failure on a given quiet path was logged, so a 3s poll against
    // a broken endpoint yields one line a minute instead of twenty.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _quietFailureLogged = new();
    private const long QuietFailureLogIntervalMs = 60_000;


    // An open Accessories page reads its live inputs and sensor states twice a
    // second: GET /api/accessories/{id}/inputs and .../state.
    internal static bool IsAccessoryPoll(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method)) return false;
        var path = request.Path.Value ?? "";
        return path.StartsWith("/api/accessories/", StringComparison.OrdinalIgnoreCase)
            && (path.EndsWith("/inputs", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/state", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ShouldLogQuietFailure(PathString path)
    {
        var key = path.Value ?? "";
        var now = Environment.TickCount64;
        var last = _quietFailureLogged.GetOrAdd(key, _ => long.MinValue);
        if (last != long.MinValue && now - last < QuietFailureLogIntervalMs) return false;
        return _quietFailureLogged.TryUpdate(key, now, last);
    }

    private static bool RequestOptsOutOfLog(string body)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("meta", out var meta)
                && meta.ValueKind == System.Text.Json.JsonValueKind.Object
                && meta.TryGetProperty("quiet", out var quiet)
                && quiet.ValueKind == System.Text.Json.JsonValueKind.Object
                && quiet.TryGetProperty("logCommand", out var flag)
                && flag.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindClientDist()
    {
        // Look for client/dist relative to the application root
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "client", "dist"),
            Path.Combine(AppContext.BaseDirectory, "..", "client", "dist"),
            Path.Combine(AppContext.BaseDirectory, "resources", "client", "dist"), // Electron packaged
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "client", "dist"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "NcSender.Server", "client", "dist"),
            Path.Combine(Directory.GetCurrentDirectory(), "client", "dist")
        };

        return candidates.FirstOrDefault(Directory.Exists);
    }
}
