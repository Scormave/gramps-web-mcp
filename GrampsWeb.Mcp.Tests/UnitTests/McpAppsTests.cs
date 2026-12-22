using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol.Protocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class McpAppsTests
{
    private static ClientCapabilities WithUi(object? settings) => new()
    {
        Extensions = new Dictionary<string, object> { ["io.modelcontextprotocol/ui"] = settings! }
    };

    public static TheoryData<object?, bool> UiSettings => new()
    {
        { new JsonObject { ["mimeTypes"] = new JsonArray("text/html;profile=mcp-app") }, true },
        { JsonDocument.Parse("""{"mimeTypes": ["text/plain", "TEXT/HTML;PROFILE=MCP-APP"]}""").RootElement, true },
        { new JsonObject { ["mimeTypes"] = new JsonArray("text/html") }, false },
        { new JsonObject { ["mimeTypes"] = "text/html;profile=mcp-app" }, false },
        { new JsonObject(), false },
        { "text/html;profile=mcp-app", false },
        { null, false },
    };

    /// <summary>A client shows cards only when its MCP Apps extension lists the card MIME type.</summary>
    [Theory]
    [MemberData(nameof(UiSettings))]
    public void Supports_Needs_The_Card_Mime_Type(object? settings, bool expected)
    {
        Assert.Equal(expected, McpApps.Supports(WithUi(settings)));
    }

    [Fact]
    public void Supports_Is_False_Without_The_Extension()
    {
        Assert.False(McpApps.Supports(null));
        Assert.False(McpApps.Supports(new ClientCapabilities()));
        Assert.False(McpApps.Supports(new ClientCapabilities
        {
            Extensions = new Dictionary<string, object> { ["io.modelcontextprotocol/other"] = new JsonObject() }
        }));
    }

    [Theory]
    [InlineData(ConfirmationMode.WhenSupported, true)]
    [InlineData(ConfirmationMode.Required, true)]
    [InlineData(ConfirmationMode.Off, false)]
    public void ShowsCards_Unless_Confirmation_Is_Off(ConfirmationMode mode, bool expected)
    {
        var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", Confirmation: mode);
        var capabilities = WithUi(new JsonObject { ["mimeTypes"] = new JsonArray("text/html;profile=mcp-app") });

        Assert.Equal(expected, McpApps.ShowsCards(config, capabilities));
        Assert.False(McpApps.ShowsCards(config, new ClientCapabilities()));
    }

    /// <summary>Without the tool call's request context, as in direct calls, create_records saves at once.</summary>
    [Fact]
    public void ShowsCards_Is_False_Without_A_Request()
    {
        Assert.False(McpApps.ShowsCards(request: null));
    }
}

public class PendingChangesTests
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static PendingChange Change(string name) => new(
        "create_records", "create", 1, (_, _) => Task.FromResult(new CallToolResult()), name);

    [Fact]
    public void A_Change_Is_Taken_Once()
    {
        var changes = new PendingChanges(new ManualTime());
        var token = changes.Add(Change("change"));

        Assert.Matches("^[0-9a-f]{32}$", token);
        Assert.Equal("change", changes.Take(token)?.CancelledText);
        Assert.Null(changes.Take(token));
    }

    /// <summary>Some clients open an MCP session per call, so the token alone, not the session, takes the change.</summary>
    [Fact]
    public void A_Token_Is_Trimmed_And_Needs_Nothing_Else()
    {
        var changes = new PendingChanges(new ManualTime());
        var token = changes.Add(Change("change"));

        Assert.Null(changes.Take(null));
        Assert.Null(changes.Take(" "));
        Assert.Null(changes.Take(token.ToUpperInvariant()));
        Assert.Equal("change", changes.Take($" {token}\n")?.CancelledText);
    }

    [Fact]
    public void A_Change_Expires_After_Its_Lifetime()
    {
        var time = new ManualTime();
        var changes = new PendingChanges(time);
        var kept = changes.Add(Change("kept"));
        var expired = changes.Add(Change("expired"));

        time.Advance(PendingChanges.Lifetime - TimeSpan.FromSeconds(1));
        Assert.Equal("kept", changes.Take(kept)?.CancelledText);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(changes.Take(expired));
        Assert.Null(changes.Take("unknown"));
    }

    [Fact]
    public void Expired_Changes_Are_Dropped_When_Another_Is_Added()
    {
        var time = new ManualTime();
        var changes = new PendingChanges(time);
        changes.Add(Change("expired"));

        time.Advance(PendingChanges.Lifetime);
        changes.Add(Change("new"));

        Assert.Equal(1, changes.Count);
    }

    [Fact]
    public void The_Oldest_Changes_Are_Dropped_Beyond_Capacity()
    {
        var time = new ManualTime();
        var changes = new PendingChanges(time);
        var tokens = new List<string>();
        for (var i = 0; i <= PendingChanges.Capacity; i++)
        {
            tokens.Add(changes.Add(Change($"change {i}")));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(PendingChanges.Capacity, changes.Count);
        Assert.Null(changes.Take(tokens[0]));
        Assert.Equal("change 1", changes.Take(tokens[1])?.CancelledText);
        Assert.Equal($"change {PendingChanges.Capacity}", changes.Take(tokens[^1])?.CancelledText);
    }

    private static UsedToken Used() => new(new CallToolResult(), new ChangeChoices([], []));

    [Fact]
    public void The_Reply_To_A_Used_Token_Is_Found_Until_It_Expires()
    {
        var time = new ManualTime();
        var changes = new PendingChanges(time);
        var token = changes.Add(Change("change"));
        var used = Used();

        Assert.Null(changes.FindUsed(token));
        changes.Take(token);
        changes.Remember(token, used);

        Assert.Same(used, changes.FindUsed($" {token}\n"));
        Assert.Null(changes.FindUsed(null));
        Assert.Null(changes.FindUsed(" "));
        Assert.Null(changes.FindUsed("unknown"));
        Assert.Null(changes.Take(token));
        time.Advance(PendingChanges.ReplyLifetime - TimeSpan.FromSeconds(1));
        Assert.Same(used, changes.FindUsed(token));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(changes.FindUsed(token));
    }

    [Fact]
    public void The_Oldest_Replies_Are_Dropped_Beyond_Capacity_And_Leave_Waiting_Changes_Alone()
    {
        var time = new ManualTime();
        var changes = new PendingChanges(time);
        var waiting = changes.Add(Change("waiting"));
        for (var i = 0; i <= PendingChanges.Capacity; i++)
        {
            changes.Remember($"token {i}", Used());
            time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Null(changes.FindUsed("token 0"));
        Assert.NotNull(changes.FindUsed("token 1"));
        Assert.NotNull(changes.FindUsed($"token {PendingChanges.Capacity}"));
        Assert.Equal("waiting", changes.Take(waiting)?.CancelledText);
    }
}
