using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Hosting;
using GrampsWeb.Mcp.Logging;
using GrampsWeb.Mcp.Prompts;
using GrampsWeb.Mcp.Resources;
using Microsoft.AspNetCore.Builder;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

if (HealthCheckCommand.IsRequested(args))
{
    Environment.ExitCode = await HealthCheckCommand.RunAsync(args, Console.Out);
    return;
}

try
{
    var config = GrampsConfig.FromEnvironment();
    var transport = McpTransportConfig.FromEnvironment();
    var auth = McpAuthConfig.FromEnvironment(transport.Mode);
    var origins = McpOriginConfig.FromEnvironment(transport.Mode);

    if (transport.Mode == McpListenMode.Stdio)
    {
        await RunStdioAsync(config, auth);
    }
    else
    {
        await RunHttpAsync(args, config, transport, auth, origins);
    }
}
catch (InvalidOperationException ex) when (ex.Message.Contains("Configuration validation failed"))
{
    await Console.Error.WriteLineAsync($"Configuration Error:\n{ex.Message}");
    Environment.Exit(1);
}
catch (Exception ex)
{
    await Console.Error.WriteLineAsync($"Fatal Error: {ex.Message}\n{ex.StackTrace}");
    Environment.Exit(1);
}

static async Task RunStdioAsync(GrampsConfig config, McpAuthConfig auth)
{
    var builder = Host.CreateEmptyApplicationBuilder(settings: null);

    ConfigureLogging(builder.Logging);

    // A client may start several copies of a stdio server, as Claude Desktop does for the chat and for the cards.
    builder.Services
        .AddGrampsMcpCore(config)
        .AddPendingChangeShare(config);

    builder.Services
        .AddMcpServer(options => options.ServerInstructions = GrampsServerInstructions.For(config))
        .WithStdioServerTransport()
        .WithGrampsToolProfile(config)
        .WithResources<GrampsResources>()
        .WithPrompts<GrampsPrompts>();

    var host = builder.Build();

    if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MCP_API_KEY")))
    {
        host.LogIgnoredApiKeyInStdio();
    }
    host.LogRetiredEnvironmentVariables();
    host.LogUploadWithoutMediaAccess(config);
    host.LogUserInteractionNotRequired(config);

    await host.RunAsync();
}

static async Task RunHttpAsync(
    string[] args,
    GrampsConfig config,
    McpTransportConfig transport,
    McpAuthConfig auth,
    McpOriginConfig origins)
{
    var builder = WebApplication.CreateBuilder(args);

    ConfigureLogging(builder.Logging);

    builder.Services
        .AddGrampsMcpCore(config)
        .AddGrampsStartupCheck(transport)
        .AddGrampsMcpAuth(auth);

    builder.Services
        .AddMcpServer(options => options.ServerInstructions = GrampsServerInstructions.For(config))
        .WithHttpTransport(options =>
        {
            options.Stateless = transport.Stateless;
            if (transport.EnableLegacySse)
            {
#pragma warning disable MCP9004 // EnableLegacySse: intentional for legacy SSE clients
                options.EnableLegacySse = true;
#pragma warning restore MCP9004
            }
        })
        .WithGrampsToolProfile(config)
        .WithResources<GrampsResources>()
        .WithPrompts<GrampsPrompts>();

    var app = builder.Build();
    app.MapGrampsMcpEndpoints(transport, auth, origins);
    app.LogAuthStartupStatus(auth);
    app.LogRetiredEnvironmentVariables();
    app.LogUploadWithoutMediaAccess(config);
    app.LogUserInteractionNotRequired(config);
    await app.RunAsync();
}

static void ConfigureLogging(ILoggingBuilder logging)
{
    logging
        .ClearProviders()
        .SetMinimumLevel(LogLevel.Information)
        .AddFilter("GrampsWeb.Mcp", GrampsLogLevel.FromEnvironment())
        .AddFilter("Microsoft", LogLevel.Warning)
        .AddFilter("System", LogLevel.Warning)
        .AddFilter("System.Net.Http.HttpClient.GrampsHealthService", LogLevel.Warning)
        .AddConsole(options => options.FormatterName = MinimalConsoleFormatter.FormatterName)
        .AddConsoleFormatter<MinimalConsoleFormatter, ConsoleFormatterOptions>();

    logging.Services.Configure<ConsoleLoggerOptions>(options =>
    {
        // Stdio MCP clients use stdout for the protocol; keep all logs on stderr.
        options.LogToStandardErrorThreshold = LogLevel.Trace;
    });
}
