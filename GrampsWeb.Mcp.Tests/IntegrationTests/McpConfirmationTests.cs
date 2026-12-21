using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.IntegrationTests;

/// <summary>
/// delete_records over a stdio-like session, or over Streamable HTTP, with the SDK's own client: the
/// confirmation reaches the client's elicitation handler, and only a ticked accept deletes. A decline without
/// content that comes back at once was never shown to the user, so the client is treated like one without
/// elicitation, and so is a client the transport cannot send the question to.
/// </summary>
public class McpConfirmationTests
{
    /// <summary>Longer than <c>UserConfirmation.NotShownWithin</c>, as a person takes to answer.</summary>
    private static readonly TimeSpan PersonAnswers = TimeSpan.FromMilliseconds(400);

    private const string ApiKey = "0123456789abcdef";

    /// <summary>
    /// The last revision with the initialize handshake. Without a revision the SDK's client speaks the latest one,
    /// which sends the client's capabilities with every request.
    /// </summary>
    private const string HandshakeRevision = "2025-11-25";

    /// <summary>How the client reaches the server.</summary>
    public enum Transport
    {
        /// <summary>A stdio-like stream pair.</summary>
        Stream,

        /// <summary>Stateless Streamable HTTP (MCP_STATELESS=true, the default).</summary>
        StatelessHttp,

        /// <summary>Stateful Streamable HTTP (MCP_STATELESS=false).</summary>
        StatefulHttp
    }

    [Fact]
    public async Task DeleteRecords_AsksTheClient_AndDeletesOnATickedAccept()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer("accept", ticked: true));

        var question = Assert.Single(call.Questions);
        Assert.StartsWith("Delete Note N0001: [General] A new note?", question.Message);
        var field = Assert.IsType<ElicitRequestParams.BooleanSchema>(
            Assert.Single(question.RequestedSchema!.Properties, p => p.Key == "confirm").Value);
        Assert.False(field.Default);
        Assert.Equal(["confirm"], question.RequestedSchema.Required);
        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Theory]
    [InlineData("accept", false, false, "not_confirmed")]
    [InlineData("accept", false, true, "not_confirmed")]
    [InlineData("accept", null, false, "not_confirmed")]
    [InlineData("decline", null, true, "declined")]
    [InlineData("decline", false, false, "declined")]
    [InlineData("cancel", null, false, "cancelled")]
    [InlineData("cancel", null, true, "cancelled")]
    public async Task DeleteRecords_DeletesNothing_WithoutATickedAccept(string action, bool? ticked, bool slow, string reply)
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer(action, ticked, slow));

        Assert.Single(call.Questions);
        Assert.Contains($"action: {reply}", call.Text);
        Assert.False(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WhenTheClientDeclinesAtOnce_DeletesAsWithoutElicitation()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer("decline", ticked: null));

        Assert.Single(call.Questions);
        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WhenConfirmationIsRequired_RefusesAClientThatDeclinesAtOnce()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.Required, Answer("decline", ticked: null));

        Assert.Single(call.Questions);
        Assert.Contains("action: not_confirmed", call.Text);
        Assert.Contains("without showing it to the user", call.Text);
        Assert.False(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WhenConfirmationIsRequired_DeletesNothingOnADecline()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.Required, Answer("decline", ticked: null, slow: true));

        Assert.Contains("action: declined", call.Text);
        Assert.False(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WithoutElicitation_DeletesAsBefore()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, answer: null);

        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WhenConfirmationIsRequired_RefusesAClientWithoutElicitation()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.Required, answer: null);

        Assert.Contains("action: not_confirmed", call.Text);
        Assert.Contains("GRAMPS_CONFIRMATION=required", call.Text);
        Assert.False(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_WhenConfirmationIsOff_DoesNotAsk()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.Off, Answer("decline", ticked: null));

        Assert.Empty(call.Questions);
        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_OverStatefulHttpWithAnApiKey_AsksTheClient()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer("accept", ticked: true),
            Transport.StatefulHttp, HandshakeRevision);

        Assert.Single(call.Questions);
        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Fact]
    public async Task DeleteRecords_OverStatefulHttp_DeletesNothingOnADecline()
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer("decline", ticked: null, slow: true),
            Transport.StatefulHttp, HandshakeRevision);

        Assert.Single(call.Questions);
        Assert.Contains("action: declined", call.Text);
        Assert.False(call.Deleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HandshakeRevision)]
    public async Task DeleteRecords_OverStatelessHttp_DeletesWithoutAsking(string? revision)
    {
        var call = await DeleteNoteAsync(ConfirmationMode.WhenSupported, Answer("decline", ticked: null, slow: true),
            Transport.StatelessHttp, revision);

        Assert.Empty(call.Questions);
        Assert.Contains("action: deleted", call.Text);
        Assert.True(call.Deleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HandshakeRevision)]
    public async Task DeleteRecords_OverStatelessHttp_WhenConfirmationIsRequired_RefusesAndNamesTheTransport(
        string? revision)
    {
        var call = await DeleteNoteAsync(ConfirmationMode.Required, Answer("accept", ticked: true),
            Transport.StatelessHttp, revision);

        Assert.Empty(call.Questions);
        Assert.Contains("action: not_confirmed", call.Text);
        Assert.Contains("stateless HTTP", call.Text);
        Assert.Contains("MCP_STATELESS=false", call.Text);
        Assert.False(call.Deleted);
    }

    private sealed record DeleteCall(string Text, List<ElicitRequestParams> Questions, bool Deleted);

    /// <summary>
    /// A client answer: <paramref name="action"/>, with the box set to <paramref name="ticked"/> or no content
    /// when it is null, at once or after <see cref="PersonAnswers"/> when <paramref name="slow"/>.
    /// </summary>
    private static Func<ElicitRequestParams, CancellationToken, Task<ElicitResult>> Answer(
        string action, bool? ticked, bool slow = false) => async (_, cancellationToken) =>
    {
        if (slow)
            await Task.Delay(PersonAnswers, cancellationToken);

        return new ElicitResult
        {
            Action = action,
            Content = ticked is { } value
                ? new Dictionary<string, JsonElement> { ["confirm"] = JsonSerializer.SerializeToElement(value) }
                : null
        };
    };

    /// <summary>
    /// Deletes note N0001 through a client that answers confirmations with <paramref name="answer"/>,
    /// or that does not support them when it is null. Over HTTP the client sends an API key and speaks
    /// <paramref name="protocolVersion"/>, or the latest revision when it is null.
    /// </summary>
    private static async Task<DeleteCall> DeleteNoteAsync(
        ConfirmationMode mode, Func<ElicitRequestParams, CancellationToken, Task<ElicitResult>>? answer,
        Transport transport = Transport.Stream, string? protocolVersion = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var gramps = new NoteServer();
        var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", Confirmation: mode);
        var toServer = new Pipe();
        var toClient = new Pipe();

        IHost host;
        IClientTransport clientTransport;
        if (transport == Transport.Stream)
        {
            var builder = Host.CreateEmptyApplicationBuilder(settings: null);
            builder.Services.AddGrampsMcpCore(config);
            builder.Services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => gramps));
            builder.Services.AddMcpServer()
                .WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream())
                .WithGrampsToolProfile(config);
            host = builder.Build();
            await host.StartAsync(timeout.Token);
            clientTransport = new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream());
        }
        else
        {
            var app = await StartHttpServerAsync(config, gramps, transport == Transport.StatelessHttp, timeout.Token);
            host = app;
            var http = app.GetTestClient();
            clientTransport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {ApiKey}" }
            }, http, ownsHttpClient: true);
        }

        var questions = new List<ElicitRequestParams>();
        var options = new McpClientOptions { ProtocolVersion = protocolVersion };
        if (answer is not null)
        {
            options.Handlers.ElicitationHandler = async (request, cancellationToken) =>
            {
                questions.Add(request!);
                return await answer(request!, cancellationToken);
            };
        }

        string text;
        await using (var client = await McpClient.CreateAsync(clientTransport, options, cancellationToken: timeout.Token))
        {
            var result = await client.CallToolAsync("delete_records",
                new Dictionary<string, object?> { ["identifiers"] = new[] { "N0001" } },
                cancellationToken: timeout.Token);
            text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            Assert.False(result.IsError == true, text);
        }

        await toServer.Writer.CompleteAsync();
        await host.StopAsync(timeout.Token);
        if (host is IAsyncDisposable disposable)
            await disposable.DisposeAsync();
        else
            host.Dispose();
        return new DeleteCall(text, questions, gramps.Deleted);
    }

    /// <summary>The server as Program.cs starts it for MCP_TRANSPORT=http with MCP_API_KEY set.</summary>
    private static async Task<WebApplication> StartHttpServerAsync(
        GrampsConfig config, NoteServer gramps, bool stateless, CancellationToken cancellationToken)
    {
        var transport = new McpTransportConfig(McpListenMode.Http, "/mcp", stateless, EnableLegacySse: false);
        var auth = new McpAuthConfig([ApiKey], WarnAboutAnonymousAccess: false);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services
            .AddGrampsMcpCore(config)
            .AddGrampsMcpAuth(auth)
            .AddSingleton(transport);
        builder.Services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => gramps));
        builder.Services.AddMcpServer()
            .WithHttpTransport(options => options.Stateless = transport.Stateless)
            .WithGrampsToolProfile(config);

        var app = builder.Build();
        app.MapGrampsMcpEndpoints(transport, auth, McpOriginConfig.Create(null, McpListenMode.Http));
        await app.StartAsync(cancellationToken);
        return app;
    }

    /// <summary>Gramps Web with note N0001 and no backlinks to it.</summary>
    private sealed class NoteServer : HttpMessageHandler
    {
        public bool Deleted { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Post && path == "/api/objects/delete-by-handle/")
            {
                Deleted = true;
                return Task.FromResult(Json("""[{"_class": "Note", "handle": "n1", "type": "delete", "old": {}, "new": null}]"""));
            }

            return Task.FromResult(path switch
            {
                "/api/token/" => Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""),
                "/api/metadata/" => Json("""{"database":{"id":"tree"}}"""),
                "/api/notes/?gramps_id=N0001&pagesize=1" => Json("""[{"handle": "n1"}]"""),
                "/api/notes/n1?keys=handle,gramps_id,change,backlinks&backlinks=true" => Json("""{"handle": "n1", "gramps_id": "N0001", "change": 1, "backlinks": {}}"""),
                "/api/notes/n1" => Json("""{"handle": "n1", "gramps_id": "N0001", "text": "A new note", "type": "General"}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent("""{"error": {"code": 404, "message": "Not found"}}""", Encoding.UTF8, "application/json")
                }
            });
        }

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
