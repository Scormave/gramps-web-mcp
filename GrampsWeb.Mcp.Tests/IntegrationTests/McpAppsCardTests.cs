using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Hosting;
using GrampsWeb.Mcp.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.IntegrationTests;

/// <summary>
/// create_records over a stdio-like session, and over stateless HTTP, with the SDK's own client: a client that
/// shows MCP Apps cards gets the records back in the change card and saves them only through confirm_change with the
/// token the card reads from the result's <c>_meta</c>; other clients save at once.
/// </summary>
public class McpAppsCardTests
{
    private const string TokenMeta = "gramps-web-mcp/token";

    private const string Records = """
        {
          "sources": [{ "key": "book", "title": "Metric book 1877" }],
          "citations": [{ "key": "cit", "sourceHandle": "#book", "page": "f. 12" }]
        }
        """;

    [Theory]
    [InlineData(null)]
    [InlineData("2026-07-28")]
    public async Task CardClient_SavesTheRecords_OnlyWhenTheCardConfirms(string? protocolVersion)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, protocolVersion: protocolVersion);

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        Assert.Contains(tools, tool => tool.Name == "confirm_change");
        var create = Assert.Single(tools, tool => tool.Name == "create_records").ProtocolTool.Meta!;
        var cardUri = create["ui"]!["resourceUri"]!.GetValue<string>();
        Assert.StartsWith("ui://gramps/change-card/", cardUri, StringComparison.Ordinal);
        Assert.Equal(cardUri, create["ui/resourceUri"]!.GetValue<string>());
        Assert.Null(create["anthropic/requiresUserInteraction"]);

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        Assert.Empty(session.Gramps.Posts);
        Assert.Contains("action: pending", created.Text);
        Assert.Contains("Nothing is saved yet", created.Text);
        var token = created.Token!;
        Assert.Matches("^[0-9a-f]{32}$", token);
        Assert.DoesNotContain(token, created.Text);
        var card = created.Structured!.Value;
        Assert.DoesNotContain(token, card.GetRawText());
        Assert.Equal("pending", card.GetProperty("status").GetString());
        Assert.Equal("create_records", card.GetProperty("tool").GetString());
        Assert.Equal("create", card.GetProperty("kind").GetString());
        Assert.Equal(2, card.GetProperty("count").GetInt32());
        Assert.Equal(created.Text, card.GetProperty("message").GetString());
        var shown = card.GetProperty("records").EnumerateArray().ToList();
        Assert.Equal(["Citation", "Source"], shown.Select(r => r.GetProperty("class").GetString()));
        Assert.Equal([1, 0], shown.Select(r => r.GetProperty("index").GetInt32()));
        var source = Assert.Single(shown[0].GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "source");
        var link = Assert.Single(source.GetProperty("links").EnumerateArray());
        Assert.Equal("Metric book 1877", link.GetProperty("label").GetString());
        Assert.True(link.GetProperty("new").GetBoolean());

        var saved = await session.CallAsync("confirm_change", new JsonObject { ["token"] = token });
        var status = saved.Structured!.Value;
        Assert.Equal("saved", status.GetProperty("status").GetString());
        Assert.Equal("create_records", status.GetProperty("tool").GetString());
        Assert.Equal(2, status.GetProperty("count").GetInt32());
        Assert.Equal(["S0001", "C0002"], status.GetProperty("grampsIds").EnumerateArray().Select(id => id.GetString()));
        Assert.Contains("action: created", saved.Text);
        Assert.Equal(saved.Text, status.GetProperty("message").GetString());
        Assert.Null(saved.Token);
        Assert.Equal(["/api/objects/"], session.Gramps.Posts);

        var again = await session.CallAsync("confirm_change", new JsonObject { ["token"] = token });
        Assert.Equal("gone", again.Structured!.Value.GetProperty("status").GetString());
        Assert.Single(session.Gramps.Posts);
    }

    [Fact]
    public async Task CardClient_SavesNothing_WhenTheCardCancels()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var token = created.Token!;
        var cancelled = await session.CallAsync("confirm_change", new JsonObject { ["token"] = token, ["cancel"] = true });

        Assert.Equal("cancelled", cancelled.Structured!.Value.GetProperty("status").GetString());
        Assert.Contains("none of the 2 records was saved", cancelled.Text);
        Assert.Equal(cancelled.Text, cancelled.Structured.Value.GetProperty("message").GetString());
        Assert.Empty(session.Gramps.Posts);
        var again = await session.CallAsync("confirm_change", new JsonObject { ["token"] = token });
        Assert.Equal("gone", again.Structured!.Value.GetProperty("status").GetString());
        Assert.Empty(session.Gramps.Posts);
    }

    /// <summary>
    /// A save Gramps Web refuses is an error that says the token is used up, since a call that timed out may still
    /// have saved; the same token then finds nothing.
    /// </summary>
    [Fact]
    public async Task RefusedSave_IsAnError_AndUsesUpTheToken()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        session.Gramps.RefuseSaving = true;

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var failed = await session.Client.CallToolAsync("confirm_change",
            new Dictionary<string, object?> { ["token"] = created.Token }, cancellationToken: session.Token);

        Assert.True(failed.IsError);
        var text = string.Join("\n", failed.Content.OfType<TextContentBlock>().Select(block => block.Text));
        Assert.Contains("saved none of the records", text);
        Assert.Contains("token of this card is used up", text);
        var again = await session.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        Assert.Equal("gone", again.Structured!.Value.GetProperty("status").GetString());
        Assert.Single(session.Gramps.Posts);
    }

    /// <summary>A token is not tied to the session that showed the card: some clients open a session per call.</summary>
    [Fact]
    public async Task Token_Works_From_Another_Session()
    {
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        await using var confirming = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var created = await shown.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var saved = await confirming.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });

        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Empty(shown.Gramps.Posts);
        Assert.Equal(["/api/objects/"], confirming.Gramps.Posts);
    }

    [Fact]
    public async Task UnknownToken_IsGone()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var gone = await session.CallAsync("confirm_change", new JsonObject { ["token"] = new string('0', 32) });

        Assert.Equal("gone", gone.Structured!.Value.GetProperty("status").GetString());
        Assert.Contains("Nothing was changed now", gone.Text);
        Assert.Equal(gone.Text, gone.Structured.Value.GetProperty("message").GetString());
        Assert.Empty(session.Gramps.Posts);
    }

    [Fact]
    public async Task OneRecord_IsNamedInTheSingular()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var one = new JsonObject { ["sources"] = new JsonArray(new JsonObject { ["title"] = "Census 1897" }) };

        var created = await session.CallAsync("create_records", one);
        Assert.Contains("the user sees 1 record in a card", created.Text);
        var cancelled = await session.CallAsync("confirm_change",
            new JsonObject { ["token"] = created.Token!, ["cancel"] = true });
        Assert.Contains("the record was not saved", cancelled.Text);

        var saved = await session.CallAsync("create_records", one);
        var confirmed = await session.CallAsync("confirm_change", new JsonObject { ["token"] = saved.Token! });
        Assert.Contains("Created 1 record in one transaction", confirmed.Text);
        Assert.Contains("undo_change on it removes it.", confirmed.Text);
    }

    [Theory]
    [InlineData(false, ConfirmationMode.WhenSupported)]
    [InlineData(true, ConfirmationMode.Off)]
    public async Task WithoutCards_CreateRecordsSavesAtOnce_AndConfirmChangeIsHidden(bool cards, ConfirmationMode mode)
    {
        await using var session = await Session.StartAsync(mode, cards);

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        Assert.DoesNotContain(tools, tool => tool.Name == "confirm_change");
        var create = Assert.Single(tools, tool => tool.Name == "create_records");
        Assert.Null(create.ProtocolTool.Meta?["ui"]);

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        Assert.Null(created.Structured);
        Assert.Null(created.Token);
        Assert.Contains("action: created", created.Text);
        Assert.Equal(["/api/objects/"], session.Gramps.Posts);
    }

    /// <summary>
    /// Stateless HTTP keeps no session: a 2026-07-28 client declares its capabilities in every request's _meta and
    /// gets the card, while a 2025-06-18 client declares them only at initialize, which the server does not keep.
    /// </summary>
    [Theory]
    [InlineData("2026-07-28", true)]
    [InlineData("2025-06-18", false)]
    public async Task StatelessHttp_ShowsTheCard_ToClientsDeclaringCapabilitiesPerRequest(string protocolVersion, bool card)
    {
        await using var session = await Session.StartStatelessHttpAsync(protocolVersion);
        Assert.Equal(protocolVersion, session.Client.NegotiatedProtocolVersion);

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        Assert.Equal(card, tools.Any(tool => tool.Name == "confirm_change"));

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        if (!card)
        {
            Assert.Null(created.Structured);
            Assert.Contains("action: created", created.Text);
            Assert.Equal(["/api/objects/"], session.Gramps.Posts);
            return;
        }

        Assert.Empty(session.Gramps.Posts);
        var saved = await session.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(["/api/objects/"], session.Gramps.Posts);
    }

    [Fact]
    public async Task ReadOnlyServer_RefusesTheCard_BeforeShowingIt()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, readOnly: true);

        var result = await session.Client.CallToolAsync("create_records",
            JsonSerializer.Deserialize<Dictionary<string, object?>>(Records), cancellationToken: session.Token);

        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Empty(session.Gramps.Posts);
    }

    [Fact]
    public async Task Card_IsReadable_ButNotListed()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var resources = await session.Client.ListResourcesAsync(cancellationToken: session.Token);
        Assert.DoesNotContain(resources, resource => resource.Uri.StartsWith("ui://", StringComparison.Ordinal));
        Assert.Contains(resources, resource => resource.Uri == "gramps://types");

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        var cardUri = tools.Single(tool => tool.Name == "create_records").ProtocolTool.Meta!["ui"]!["resourceUri"]!
            .GetValue<string>();
        var read = await session.Client.ReadResourceAsync(cardUri, cancellationToken: session.Token);
        var html = Assert.IsType<TextResourceContents>(Assert.Single(read.Contents));
        Assert.Equal(cardUri, html.Uri);
        Assert.Equal("text/html;profile=mcp-app", html.MimeType);
        Assert.StartsWith("<!doctype html>", html.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("confirm_change", html.Text);
        Assert.Contains(TokenMeta, html.Text);
        Assert.Contains("ui/initialize", html.Text);
    }

    private sealed record ToolCall(string Text, JsonElement? Structured, string? Token);

    /// <summary>The server with a fake Gramps Web, and the SDK client connected to it.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(30));
        private readonly Pipe _toServer = new();
        private readonly Pipe _toClient = new();
        private IHost _host = null!;
        private HttpClient? _http;

        public RecordsServer Gramps { get; } = new();

        public McpClient Client { get; private set; } = null!;

        public CancellationToken Token => _timeout.Token;

        public static async Task<Session> StartAsync(
            ConfirmationMode mode, bool cards, bool readOnly = false, string? protocolVersion = null)
        {
            var session = new Session();
            var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", ReadOnly: readOnly, Confirmation: mode);
            var builder = Host.CreateEmptyApplicationBuilder(settings: null);
            builder.Services.AddGrampsMcpCore(config);
            builder.Services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => session.Gramps));
            builder.Services.AddMcpServer()
                .WithStreamServerTransport(session._toServer.Reader.AsStream(), session._toClient.Writer.AsStream())
                .WithGrampsToolProfile(config)
                .WithResources<GrampsResources>();
            session._host = builder.Build();
            await session._host.StartAsync(session.Token);

            var options = new McpClientOptions { ProtocolVersion = protocolVersion };
            if (cards)
                options.Capabilities = CardCapabilities();

            session.Client = await McpClient.CreateAsync(
                new StreamClientTransport(session._toServer.Writer.AsStream(), session._toClient.Reader.AsStream()),
                options, cancellationToken: session.Token);
            return session;
        }

        /// <summary>The server over stateless Streamable HTTP, and a card client speaking <paramref name="protocolVersion"/>.</summary>
        public static async Task<Session> StartStatelessHttpAsync(string protocolVersion)
        {
            var session = new Session();
            var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", Confirmation: ConfirmationMode.WhenSupported);
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddGrampsMcpCore(config);
            builder.Services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => session.Gramps));
            builder.Services.AddMcpServer()
                .WithHttpTransport(options => options.Stateless = true)
                .WithGrampsToolProfile(config);
            var app = builder.Build();
            app.MapMcp("/mcp");
            session._host = app;
            await app.StartAsync(session.Token);
            session._http = app.GetTestClient();

            session.Client = await McpClient.CreateAsync(
                new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = new Uri(session._http.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp
                }, session._http),
                new McpClientOptions { ProtocolVersion = protocolVersion, Capabilities = CardCapabilities() },
                cancellationToken: session.Token);
            return session;
        }

        private static ClientCapabilities CardCapabilities() => new()
        {
            Extensions = new Dictionary<string, object>
            {
                ["io.modelcontextprotocol/ui"] = new JsonObject { ["mimeTypes"] = new JsonArray("text/html;profile=mcp-app") }
            }
        };

        public async Task<ToolCall> CallAsync(string tool, JsonObject arguments)
        {
            var result = await Client.CallToolAsync(tool,
                arguments.Deserialize<Dictionary<string, object?>>(), cancellationToken: Token);
            var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            Assert.False(result.IsError == true, text);
            return new ToolCall(text, result.StructuredContent, result.Meta?[TokenMeta]?.GetValue<string>());
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await _toServer.Writer.CompleteAsync();
            await _host.StopAsync(Token);
            _host.Dispose();
            _http?.Dispose();
            _timeout.Dispose();
        }
    }

    /// <summary>Gramps Web that answers a POST to /api/objects/ with an "add" change and the next Gramps ID per object.</summary>
    private sealed class RecordsServer : HttpMessageHandler
    {
        private static readonly Dictionary<string, string> Prefixes = new() { ["Source"] = "S", ["Citation"] = "C" };

        private readonly ConcurrentQueue<string> _posts = new();

        public IReadOnlyList<string> Posts => [.. _posts];

        /// <summary>Answer the POST with 400, as Gramps Web does when it refuses the objects.</summary>
        public bool RefuseSaving { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Post && path == "/api/objects/")
            {
                _posts.Enqueue(path);
                if (RefuseSaving)
                {
                    return Json("""{"error": {"code": 400, "message": "Bad request"}}""", HttpStatusCode.BadRequest);
                }

                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsArray();
                var changes = new JsonArray(body.Select((o, i) =>
                {
                    var grampsClass = o!["_class"]!.GetValue<string>();
                    var handle = o["handle"]!.GetValue<string>();
                    return (JsonNode)new JsonObject
                    {
                        ["_class"] = grampsClass, ["handle"] = handle, ["type"] = "add", ["old"] = null,
                        ["new"] = new JsonObject
                        {
                            ["_class"] = grampsClass, ["handle"] = handle, ["gramps_id"] = $"{Prefixes[grampsClass]}{i + 1:D4}"
                        }
                    };
                }).ToArray());
                return Json(changes.ToJsonString(), HttpStatusCode.Created);
            }

            return path switch
            {
                "/api/token/" => Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""),
                "/api/types/default/" => Json("""{"source_media_types": ["Unknown", "Book"], "note_types": ["General"]}"""),
                "/api/types/custom/" => Json("{}"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent("""{"error": {"code": 404, "message": "Not found"}}""", Encoding.UTF8, "application/json")
                }
            };
        }

        private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
