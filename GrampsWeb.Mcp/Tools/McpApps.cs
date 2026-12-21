using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// MCP Apps (extension <c>io.modelcontextprotocol/ui</c>): a client that advertises it shows a tool's
/// HTML card in the chat. The tools in <see cref="CardTools"/> then prepare their change and show it in
/// a card, where the user confirms or cancels it; confirm_change makes the change. Other clients, and
/// <c>GRAMPS_CONFIRMATION=off</c>, go on as before: create_records saves at once, and delete_records,
/// merge_records and undo_change ask through elicitation where <see cref="UserConfirmation"/> does.
/// </summary>
internal static class McpApps
{
    /// <summary>The extension identifier clients advertise in <c>capabilities.extensions</c>.</summary>
    internal const string Extension = "io.modelcontextprotocol/ui";

    /// <summary>The MIME type of an MCP Apps HTML card.</summary>
    internal const string MimeType = "text/html;profile=mcp-app";

    /// <summary>The tool <c>_meta</c> key of the card, as the spec names it.</summary>
    internal const string UiMeta = "ui";

    /// <summary>The flat tool <c>_meta</c> key older hosts read.</summary>
    internal const string LegacyResourceUriMeta = "ui/resourceUri";

    /// <summary>The tool that applies or drops a change waiting in a card.</summary>
    internal const string ConfirmTool = "confirm_change";

    /// <summary>The tools that show their change in the card before making it.</summary>
    internal static readonly IReadOnlySet<string> CardTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "create_records",
        "delete_records",
        "merge_records",
        "undo_change"
    };

    /// <summary>The card's HTML, embedded in the assembly.</summary>
    internal static string ChangeCardHtml => Html.Value;

    /// <summary>
    /// The card's URI, which ends in a hash of its HTML: hosts may keep a card they read once, so a changed
    /// card gets a new URI.
    /// </summary>
    internal static string ChangeCardUri => Uri.Value;

    private static readonly Lazy<string> Html = new(() =>
    {
        using var stream = typeof(McpApps).Assembly.GetManifestResourceStream("GrampsWeb.Mcp.ChangeCard.html")
            ?? throw new InvalidOperationException("The change card is missing from the assembly.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private static readonly Lazy<string> Uri = new(() =>
        "ui://gramps/change-card/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Html.Value)))[..12]);

    /// <summary>Clients whose MCP Apps support was already logged, so each is logged once.</summary>
    private static readonly ConcurrentDictionary<string, byte> LoggedClients = new();

    /// <summary>Whether the client advertises MCP Apps with HTML cards.</summary>
    public static bool Supports(ClientCapabilities? capabilities)
    {
        if (capabilities?.Extensions is not { } extensions || !extensions.TryGetValue(Extension, out var settings))
            return false;

        JsonElement element;
        try
        {
            element = settings as JsonElement? ?? JsonSerializer.SerializeToElement(settings, McpJsonUtilities.DefaultOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return false;
        }

        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty("mimeTypes", out var mimeTypes)
               && mimeTypes.ValueKind == JsonValueKind.Array
               && mimeTypes.EnumerateArray().Any(m =>
                   m.ValueKind == JsonValueKind.String && string.Equals(m.GetString(), MimeType, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the tools in <see cref="CardTools"/> show cards to a client with <paramref name="capabilities"/>.</summary>
    public static bool ShowsCards(GrampsConfig? config, ClientCapabilities? capabilities) =>
        (config?.Confirmation ?? ConfirmationMode.WhenSupported) != ConfirmationMode.Off && Supports(capabilities);

    /// <summary>
    /// The capabilities the client declared for <paramref name="request"/>: in the request's <c>_meta</c> under
    /// protocol 2026-07-28, which stateless HTTP does not copy to the server, otherwise once at initialize.
    /// </summary>
    public static ClientCapabilities? CapabilitiesOf<TParams>(RequestContext<TParams> request) =>
        request.JsonRpcRequest.Context?.ClientCapabilities ?? request.Server.ClientCapabilities;

    /// <summary>
    /// Whether the tool call <paramref name="request"/>, which the SDK passes to the tool, shows a card; logged
    /// once per client. Without a request (direct calls in tests) it does not.
    /// </summary>
    public static bool ShowsCards(RequestContext<CallToolRequestParams>? request)
    {
        if (request is null)
            return false;
        // A change another copy of the server showed in a card, prepared again to make it here.
        if (CardPreparation.Active is not null)
            return true;

        var server = request.Server;
        var capabilities = CapabilitiesOf(request);
        var config = server.Services?.GetService<GrampsConfig>();
        var supported = Supports(capabilities);
        var shows = ShowsCards(config, capabilities);
        var mode = config?.Confirmation ?? ConfirmationMode.WhenSupported;
        var client = $"{server.ClientInfo?.Name ?? "unknown client"} {server.ClientInfo?.Version}".Trim();

        if (LoggedClients.TryAdd($"{client}|{mode}|{supported}", 0))
        {
            var logger = server.Services?.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpApps).FullName!)
                ?? NullLogger.Instance;
            logger.LogInformation(
                "Client {Client} {Support} MCP Apps; {Tools} {Behaviour} (GRAMPS_CONFIRMATION={Mode})",
                client, supported ? "supports" : "does not support", string.Join(", ", CardTools.Order()),
                shows ? "show the change in a card to confirm or cancel" : "show no card",
                UserConfirmation.ModeName(mode));
        }

        return shows;
    }

    /// <summary>
    /// <paramref name="tool"/> as listed to a client that shows cards: a tool in <see cref="CardTools"/> names the
    /// card in <c>_meta</c> and loses <c>anthropic/requiresUserInteraction</c>, since the user confirms in the card
    /// and the tool itself only prepares. Other tools are returned as they are; the registered tool is not changed.
    /// </summary>
    public static Tool WithCard(Tool tool, string requiresUserInteractionMeta)
    {
        if (!CardTools.Contains(tool.Name))
            return tool;

        var node = JsonSerializer.SerializeToNode(tool, McpJsonUtilities.DefaultOptions)!.AsObject();
        if (node["_meta"] is not JsonObject meta)
            node["_meta"] = meta = new JsonObject();
        meta.Remove(requiresUserInteractionMeta);
        meta[UiMeta] = new JsonObject { ["resourceUri"] = ChangeCardUri };
        meta[LegacyResourceUriMeta] = ChangeCardUri;
        return node.Deserialize<Tool>(McpJsonUtilities.DefaultOptions)!;
    }
}
