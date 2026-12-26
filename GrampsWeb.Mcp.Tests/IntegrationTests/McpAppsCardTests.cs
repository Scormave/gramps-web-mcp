using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Formatters;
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
/// The change card over a stdio-like session, and over stateless HTTP, with the SDK's own client: a client that
/// shows MCP Apps cards gets the change of create_records, delete_records, merge_records or undo_change back in the
/// card, and it is made only through confirm_change with the token the card reads from the result's <c>_meta</c>;
/// other clients get the change made at once.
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
        Assert.False(status.TryGetProperty("repeated", out _));

        // A card shown again as it first was, such as after a page reload, may send either button again.
        foreach (var cancel in new[] { false, true })
        {
            var again = await session.CallAsync("confirm_change",
                new JsonObject { ["token"] = token, ["cancel"] = cancel });
            AssertRepeated("saved", saved.Text, again);
            Assert.Equal(["S0001", "C0002"],
                again.Structured!.Value.GetProperty("grampsIds").EnumerateArray().Select(id => id.GetString()));
            Assert.StartsWith(cancel
                ? "Nothing was cancelled: the change was already made with this token."
                : "This token was already used, and nothing was changed now.", again.Text, StringComparison.Ordinal);
            Assert.Single(session.Gramps.Posts);
        }
    }

    /// <summary>The first reply given again to a used token, marked as repeated.</summary>
    private static void AssertRepeated(string status, string first, ToolCall again)
    {
        var outcome = again.Structured!.Value;
        Assert.Equal(status, outcome.GetProperty("status").GetString());
        Assert.True(outcome.GetProperty("repeated").GetBoolean());
        Assert.EndsWith("confirm_change replied then:\n\n" + first, again.Text, StringComparison.Ordinal);
        Assert.Equal(again.Text, outcome.GetProperty("message").GetString());
        Assert.Null(again.Token);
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
        foreach (var cancel in new[] { false, true })
        {
            AssertRepeated("cancelled", cancelled.Text, await session.CallAsync("confirm_change",
                new JsonObject { ["token"] = token, ["cancel"] = cancel }));
        }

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

    /// <summary>
    /// A save without an answer, or answered with a server error, may be in the tree all the same. The card's error
    /// says so once, with where to look, and the token is used up.
    /// </summary>
    [Theory]
    [InlineData(true, "Gramps Web did not answer within")]
    [InlineData(false, "Gramps API error 502")]
    public async Task SaveWithoutAnAnswer_IsAnError_AndUsesUpTheToken(bool timesOut, string reason)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        session.Gramps.LoseTheAnswer = timesOut ? AnswerLoss.Timeout : AnswerLoss.BadGateway;

        var created = await session.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var failed = await session.FailAsync("confirm_change", new JsonObject { ["token"] = created.Token });

        Assert.Contains(reason, failed);
        Assert.Contains("token of this card is used up", failed);
        Assert.Single(Regex.Matches(failed, "get_recent_changes"));
        var again = await session.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        Assert.Equal("gone", again.Structured!.Value.GetProperty("status").GetString());
        Assert.Single(session.Gramps.Posts);
    }

    /// <summary>Without a card the error of the tool itself says where to look before calling again.</summary>
    [Theory]
    [InlineData(true, "Gramps Web did not answer within")]
    [InlineData(false, "Gramps API error 502")]
    public async Task SaveWithoutAnAnswer_WithoutACard_SaysWhereToLook(bool timesOut, string reason)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: false);
        session.Gramps.LoseTheAnswer = timesOut ? AnswerLoss.Timeout : AnswerLoss.BadGateway;

        var failed = await session.FailAsync("create_records", JsonNode.Parse(Records)!.AsObject());

        Assert.Contains(reason, failed);
        Assert.Contains("may have saved the change all the same", failed);
        Assert.Contains("get_recent_changes", failed);
        Assert.Single(session.Gramps.Posts);
    }

    /// <summary>
    /// Copies of the server that share no changes, such as two servers over HTTP, do not know each other's tokens.
    /// </summary>
    [Fact]
    public async Task Token_IsGone_InACopyOfTheServerThatSharesNothing()
    {
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var created = await shown.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var gone = await other.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        var saved = await shown.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });

        Assert.Equal("gone", gone.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Empty(other.Gramps.Posts);
        Assert.Equal(["/api/objects/"], shown.Gramps.Posts);
    }

    /// <summary>
    /// Claude Desktop runs one copy of a stdio server for the chat and another for the cards, so a card's button
    /// may reach the copy that did not prepare the change. Sharing changes, that copy prepares it again from the
    /// same arguments and makes it; the change is then used up in both.
    /// </summary>
    [Theory]
    [InlineData("create", "saved")]
    [InlineData("delete", "deleted")]
    [InlineData("merge", "merged")]
    [InlineData("undo", "undone")]
    public async Task Token_Works_InAnotherCopyOfTheServer_ThatSharesChanges(string kind, string status)
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: false, share: share.Path);
        var (tool, arguments, post) = ArrangeBoth(shown, other, kind);

        var card = await shown.CallAsync(tool, arguments);
        var file = Assert.Single(Directory.GetFiles(share.Path));
        Assert.DoesNotContain(card.Token!, file);
        Assert.DoesNotContain(card.Token!, await File.ReadAllTextAsync(file, other.Token));
        var made = await other.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });

        Assert.Equal(status, made.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(tool, made.Structured.Value.GetProperty("tool").GetString());
        Assert.Empty(shown.Gramps.Posts);
        Assert.Equal([post], other.Gramps.Posts);
        // Only the copy that made the change knows how it ended.
        AssertRepeated(status, made.Text,
            await other.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token }));
        var unknown = await shown.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });
        Assert.Equal("gone", unknown.Structured!.Value.GetProperty("status").GetString());

        Assert.Empty(shown.Gramps.Posts);
        Assert.Single(other.Gramps.Posts);
        Assert.Empty(Directory.GetFiles(share.Path));
    }

    /// <summary>The copy that prepared the change and the other copy take it once between them.</summary>
    [Fact]
    public async Task TheCopyThatShowedTheCard_MakesTheChange_AndTheOtherCopyThenFindsNothing()
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);

        var created = await shown.CallAsync("create_records", JsonNode.Parse(Records)!.AsObject());
        var saved = await shown.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        var gone = await other.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });

        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal("gone", gone.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(["/api/objects/"], shown.Gramps.Posts);
        Assert.Empty(other.Gramps.Posts);
    }

    [Fact]
    public async Task AnotherCopy_Cancels_WithoutReadingTheTree()
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        var (tool, arguments, _) = Arrange(shown.Gramps, "delete");

        var card = await shown.CallAsync(tool, arguments);
        var cancelled = await other.CallAsync("confirm_change",
            new JsonObject { ["token"] = card.Token, ["cancel"] = true });
        var gone = await shown.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });

        Assert.Equal("cancelled", cancelled.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal("delete_records", cancelled.Structured.Value.GetProperty("tool").GetString());
        Assert.Contains("the record was not deleted", cancelled.Text);
        Assert.Equal("gone", gone.Structured!.Value.GetProperty("status").GetString());
        Assert.Empty(shown.Gramps.Posts);
        Assert.Empty(other.Gramps.Posts);
    }

    /// <summary>
    /// The other copy makes the change only as the card showed it: records changed while the card was open refuse
    /// it, in that copy as in the one that prepared it, and the token is used up.
    /// </summary>
    [Theory]
    [InlineData("delete", "no longer the one the card showed")]
    [InlineData("merge", "no longer the one the card showed")]
    [InlineData("undo", "conflict")]
    public async Task AnotherCopy_RefusesTheChange_WhenTheRecordsChangedWhileTheCardWasOpen(string kind, string reply)
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        var (tool, arguments, _) = ArrangeBoth(shown, other, kind);

        var card = await shown.CallAsync(tool, arguments);
        ChangeMeanwhile(other.Gramps, kind);
        var refused = await other.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });
        var gone = await shown.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });

        Assert.Equal("refused", refused.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(tool, refused.Structured.Value.GetProperty("tool").GetString());
        Assert.Contains(reply, refused.Text);
        Assert.Equal("gone", gone.Structured!.Value.GetProperty("status").GetString());
        Assert.Empty(shown.Gramps.Posts);
        Assert.Empty(other.Gramps.Posts);
    }

    [Fact]
    public async Task AnotherCopy_SavesTheRecordsAsTheUserChose()
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        var created = await shown.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());

        var saved = await other.CallAsync("confirm_change", new JsonObject
        {
            ["token"] = created.Token,
            ["skip"] = new JsonArray(1),
            ["edits"] = new JsonArray(new JsonObject { ["record"] = 3, ["field"] = "page", ["value"] = "f. 13" })
        });

        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Contains("Left out by the user in the card, not saved (1): notes[0] (key note).", saved.Text);
        var body = Assert.Single(other.Gramps.Saved);
        Assert.Equal(["Source", "Note", "Citation"], body.Select(o => o!["_class"]!.GetValue<string>()));
        Assert.Equal("f. 13", body[2]!["page"]!.GetValue<string>());
        Assert.Empty(shown.Gramps.Posts);
    }

    /// <summary>
    /// An error preparing the change again, such as Gramps Web failing, changes nothing and leaves the token
    /// working, in either copy; so do choices that do not fit.
    /// </summary>
    [Fact]
    public async Task AnotherCopy_KeepsTheToken_WhenPreparingAgainFails()
    {
        using var share = new ShareDirectory();
        await using var shown = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        await using var other = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, share: share.Path);
        var (tool, arguments, post) = ArrangeBoth(shown, other, "delete");
        var card = await shown.CallAsync(tool, arguments);

        const string probe = "GET /api/notes/n1?keys=handle,gramps_id,change,backlinks&backlinks=true";
        other.Gramps.Route(probe, """{"error": {"code": 500, "message": "Internal error"}}""",
            HttpStatusCode.InternalServerError);
        var failed = await other.FailAsync("confirm_change", new JsonObject { ["token"] = card.Token });
        Assert.Contains("Nothing was changed, and the token still works", failed);
        Assert.Empty(other.Gramps.Posts);

        other.Gramps.Route(probe, """{"handle": "n1", "gramps_id": "N0001", "change": 1, "backlinks": {}}""");
        var deleted = await other.CallAsync("confirm_change", new JsonObject { ["token"] = card.Token });
        Assert.Equal("deleted", deleted.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal([post], other.Gramps.Posts);
        Assert.Empty(shown.Gramps.Posts);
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
        Assert.Contains("the user sees 1 record in a card with Save and Cancel, and may correct names and texts first",
            created.Text);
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

    /// <summary>The card is served in the language of <c>GRAMPS_CARD_LANGUAGE</c>, or in the app's language.</summary>
    [Theory]
    [InlineData(null, "const FIXED_LANGUAGE = null;")]
    [InlineData("ru", "const FIXED_LANGUAGE = \"ru\";")]
    public async Task Card_IsReadable_ButNotListed(string? language, string expectedLanguage)
    {
        await using var session = await Session.StartAsync(
            ConfirmationMode.WhenSupported, cards: true, cardLanguage: language);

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
        Assert.Contains(expectedLanguage, html.Text);
    }

    [Theory]
    [InlineData("delete", "deleted", "action: deleted")]
    [InlineData("merge", "merged", "action: merged")]
    [InlineData("undo", "undone", "action: undone")]
    public async Task CardClient_MakesTheChange_OnlyWhenTheCardConfirms(string kind, string status, string action)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, post) = Arrange(session.Gramps, kind);

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        var meta = Assert.Single(tools, t => t.Name == tool).ProtocolTool.Meta!;
        Assert.StartsWith("ui://gramps/change-card/", meta["ui"]!["resourceUri"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(meta["anthropic/requiresUserInteraction"]);

        var shown = await session.CallAsync(tool, arguments);
        Assert.Empty(session.Gramps.Posts);
        Assert.Contains("action: pending", shown.Text);
        Assert.DoesNotContain("task:", shown.Text);
        Assert.Matches("^[0-9a-f]{32}$", shown.Token);
        var card = shown.Structured!.Value;
        Assert.DoesNotContain(shown.Token!, card.GetRawText());
        Assert.Equal("pending", card.GetProperty("status").GetString());
        Assert.Equal(tool, card.GetProperty("tool").GetString());
        Assert.Equal(kind, card.GetProperty("kind").GetString());
        Assert.Equal(shown.Text, card.GetProperty("message").GetString());
        var records = card.GetProperty("records").EnumerateArray().ToList();
        Assert.All(records, r => Assert.Equal("Note", r.GetProperty("class").GetString()));
        if (kind == "undo")
        {
            var added = Assert.Single(records);
            Assert.Equal("undoAdded", added.GetProperty("group").GetString());
            Assert.Equal("N0001", added.GetProperty("grampsId").GetString());
            Assert.Contains("Born in Tver", added.GetProperty("title").GetString());
            Assert.Equal(5, card.GetProperty("transaction").GetProperty("id").GetInt32());
        }
        else
        {
            Assert.Equal(kind == "merge" ? ["N0001", "N0002"] : ["N0001"],
                records.Select(r => r.GetProperty("grampsId").GetString()));
            Assert.Contains("Born in Tver", records[0].GetRawText());
        }

        var made = await session.CallAsync("confirm_change", new JsonObject { ["token"] = shown.Token });
        var outcome = made.Structured!.Value;
        Assert.Equal(status, outcome.GetProperty("status").GetString());
        Assert.Equal(tool, outcome.GetProperty("tool").GetString());
        Assert.Equal(card.GetProperty("count").GetInt32(), outcome.GetProperty("count").GetInt32());
        Assert.Contains(action, made.Text);
        Assert.Equal(made.Text, outcome.GetProperty("message").GetString());
        Assert.Null(made.Token);
        Assert.Equal([post], session.Gramps.Posts);

        AssertRepeated(status, made.Text,
            await session.CallAsync("confirm_change", new JsonObject { ["token"] = shown.Token }));
        Assert.Single(session.Gramps.Posts);
    }

    [Fact]
    public async Task MergeCard_ShowsTheFamiliesOfBothPeople()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        session.Gramps.Route("GET /api/people/p1", Person("p1", "I0001", parents: "f1", family: null));
        session.Gramps.Route("GET /api/people/p2", Person("p2", "I0002", parents: null, family: "f2"));
        session.Gramps.Route($"GET /api/families/?handles=f1,f2&profile=self&{GrampsNameFormat.Query}&page=1&pagesize=2",
            """
            [{"handle": "f1", "gramps_id": "F0001", "type": "Married",
              "profile": {"father": {"name_display": "Petr Obraztsov"}, "mother": {"name_display": "Anna Obraztsova"}}},
             {"handle": "f2", "gramps_id": "F0002", "type": "Unknown",
              "profile": {"father": {"name_display": "Ivan Obraztsov"}, "mother": {}}}]
            """);

        var shown = await session.CallAsync("merge_records",
            new JsonObject { ["objectType"] = "person", ["keep"] = "p1", ["duplicate"] = "p2" });

        var records = shown.Structured!.Value.GetProperty("records").EnumerateArray().ToList();
        Assert.Equal(["keep", "duplicate"], records.Select(r => r.GetProperty("group").GetString()));
        Assert.Equal(["Petr Obraztsov and Anna Obraztsova (Married)"], Row(records[0], "parents"));
        Assert.Null(Row(records[0], "families"));
        Assert.Null(Row(records[1], "parents"));
        Assert.Equal(["Ivan Obraztsov"], Row(records[1], "families"));

        static string Person(string handle, string grampsId, string? parents, string? family) => new JsonObject
        {
            ["handle"] = handle, ["gramps_id"] = grampsId, ["change"] = 1, ["gender"] = 1,
            ["parent_family_list"] = parents == null ? new JsonArray() : new JsonArray(parents),
            ["family_list"] = family == null ? new JsonArray() : new JsonArray(family)
        }.ToJsonString();

        static IEnumerable<string?>? Row(JsonElement record, string field) => record.GetProperty("details")
            .EnumerateArray()
            .Where(d => d.GetProperty("field").GetString() == field)
            .Select(d => d.GetProperty("links").EnumerateArray().Select(l => l.GetProperty("label").GetString()))
            .SingleOrDefault();
    }

    [Theory]
    [InlineData("delete", "the record was not deleted")]
    [InlineData("merge", "nothing was merged")]
    [InlineData("undo", "transaction 5 was not undone")]
    public async Task CardClient_ChangesNothing_WhenTheCardCancels(string kind, string reply)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, _) = Arrange(session.Gramps, kind);

        var shown = await session.CallAsync(tool, arguments);
        var cancelled = await session.CallAsync("confirm_change",
            new JsonObject { ["token"] = shown.Token, ["cancel"] = true });

        Assert.Equal("cancelled", cancelled.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(tool, cancelled.Structured.Value.GetProperty("tool").GetString());
        Assert.Contains(reply, cancelled.Text);
        Assert.Empty(session.Gramps.Posts);
    }

    /// <summary>
    /// A delete, merge or undo reads the records again when the card confirms it: when they changed while the card
    /// was open, nothing is changed and the status is <c>refused</c>.
    /// </summary>
    [Theory]
    [InlineData("delete", "action: refused")]
    [InlineData("merge", "action: refused")]
    [InlineData("undo", "conflict")]
    public async Task CardClient_RefusesTheChange_WhenTheRecordsChangedWhileTheCardWasOpen(string kind, string reply)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, _) = Arrange(session.Gramps, kind);

        var shown = await session.CallAsync(tool, arguments);
        ChangeMeanwhile(session.Gramps, kind);
        var refused = await session.CallAsync("confirm_change", new JsonObject { ["token"] = shown.Token });

        Assert.Equal("refused", refused.Structured!.Value.GetProperty("status").GetString());
        Assert.Contains(reply, refused.Text);
        Assert.Empty(session.Gramps.Posts);
    }

    /// <summary>
    /// Gramps Web may undo in the background: when it answers 202 without a task to follow, the undo is
    /// <c>running</c>, not done.
    /// </summary>
    [Fact]
    public async Task CardClient_ReportsAnUndoStillRunning()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, post) = Arrange(session.Gramps, "undo");
        session.Gramps.Route($"POST {post}", "{}", HttpStatusCode.Accepted);

        var shown = await session.CallAsync(tool, arguments);
        var running = await session.CallAsync("confirm_change", new JsonObject { ["token"] = shown.Token });

        Assert.Equal("running", running.Structured!.Value.GetProperty("status").GetString());
        Assert.Contains("action: pending", running.Text);
        Assert.Equal([post], session.Gramps.Posts);
    }

    [Fact]
    public async Task UndoDryRun_RepliesAtOnce_WithoutACard()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, _) = Arrange(session.Gramps, "undo");
        arguments["dryRun"] = true;

        var checkedOnly = await session.CallAsync(tool, arguments);

        Assert.Contains("action: checked", checkedOnly.Text);
        Assert.Null(checkedOnly.Structured);
        Assert.Null(checkedOnly.Token);
        Assert.Empty(session.Gramps.Posts);
    }

    /// <summary>A delete that cannot be made comes back as text at once, with no card to confirm.</summary>
    [Fact]
    public async Task CardClient_GetsARefusalAsText_WhenNothingCanBeDeleted()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var missing = await session.CallAsync("delete_records",
            new JsonObject { ["identifiers"] = new JsonArray("n9"), ["objectType"] = "note" });

        Assert.Null(missing.Structured);
        Assert.Null(missing.Token);
        Assert.Empty(session.Gramps.Posts);
    }

    [Theory]
    [InlineData("delete", false, ConfirmationMode.WhenSupported)]
    [InlineData("delete", true, ConfirmationMode.Off)]
    [InlineData("merge", false, ConfirmationMode.WhenSupported)]
    [InlineData("merge", true, ConfirmationMode.Off)]
    [InlineData("undo", false, ConfirmationMode.WhenSupported)]
    [InlineData("undo", true, ConfirmationMode.Off)]
    public async Task WithoutCards_TheToolChangesTheTreeAtOnce(string kind, bool cards, ConfirmationMode mode)
    {
        await using var session = await Session.StartAsync(mode, cards);
        var (tool, arguments, post) = Arrange(session.Gramps, kind);

        var tools = await session.Client.ListToolsAsync(cancellationToken: session.Token);
        Assert.Null(Assert.Single(tools, t => t.Name == tool).ProtocolTool.Meta?["ui"]);

        var made = await session.CallAsync(tool, arguments);
        Assert.Null(made.Structured);
        Assert.Null(made.Token);
        Assert.DoesNotContain("action: pending", made.Text);
        Assert.Equal([post], session.Gramps.Posts);
    }

    /// <summary>
    /// Records for choosing in the card: the source (0) a citation (3) needs, a note (1) only the citation links,
    /// and a note (2) on its own.
    /// </summary>
    private const string ChoiceRecords = """
        {
          "sources": [{ "key": "book", "title": "Metric book 1877" }],
          "notes": [{ "key": "note", "text": "Born in Tver" }, { "text": "Second note" }],
          "citations": [{ "key": "cit", "sourceHandle": "#book", "page": "f. 12", "noteHandles": ["#note"] }]
        }
        """;

    [Fact]
    public async Task Card_ShowsWhatEachRecordNeeds_AndWhatTheUserMayCorrect()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);

        var created = await session.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());

        Assert.Contains("may leave out records and correct names and texts first", created.Text);
        Assert.Contains("with skip and edits when the user changed anything", created.Text);
        var records = created.Structured!.Value.GetProperty("records").EnumerateArray()
            .ToDictionary(r => r.GetProperty("index").GetInt32());
        Assert.Equal([0, 1, 2, 3], records.Keys.Order());
        Assert.Equal([3], records[0].GetProperty("from").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal([3], records[1].GetProperty("from").EnumerateArray().Select(i => i.GetInt32()));
        Assert.False(records[2].TryGetProperty("from", out _));
        Assert.False(records[2].TryGetProperty("needs", out _));
        Assert.Equal([0], records[3].GetProperty("needs").EnumerateArray().Select(i => i.GetInt32()));

        var page = Assert.Single(records[3].GetProperty("fields").EnumerateArray());
        Assert.Equal("page", page.GetProperty("id").GetString());
        Assert.Equal("f. 12", page.GetProperty("value").GetString());
        Assert.Equal(500, page.GetProperty("max").GetInt32());
        Assert.False(page.GetProperty("multiline").GetBoolean());
        var text = Assert.Single(records[1].GetProperty("fields").EnumerateArray());
        Assert.Equal("text", text.GetProperty("id").GetString());
        Assert.True(text.GetProperty("multiline").GetBoolean());

        var source = Assert.Single(records[3].GetProperty("details").EnumerateArray(),
            d => d.GetProperty("field").GetString() == "source");
        Assert.Equal(0, Assert.Single(source.GetProperty("links").EnumerateArray()).GetProperty("index").GetInt32());
    }

    /// <summary>The card names the tag for new records, and the tree gets it only with the records.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CardClient_CreatesTheTagForNewRecords_OnlyWhenTheUserSaves(bool leaveOut)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true, createdTag: "MCP");
        session.Gramps.Route("GET /api/tags/", "[]");
        session.Gramps.Route("POST /api/tags/",
            """[{"_class":"Tag","handle":"h-mcp","type":"add","old":null,"new":{"_class":"Tag","handle":"h-mcp","name":"MCP"}}]""",
            HttpStatusCode.Created);

        var created = await session.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());

        Assert.Empty(session.Gramps.Posts);
        Assert.Equal("MCP", created.Structured!.Value.GetProperty("createdTag").GetString());
        Assert.Contains("Saving also puts the tag \"MCP\" on them", created.Text);

        var choices = new JsonObject { ["token"] = created.Token };
        if (leaveOut)
            choices["skip"] = new JsonArray(1);
        var saved = await session.CallAsync("confirm_change", choices);

        Assert.Equal(["/api/tags/", "/api/objects/"], session.Gramps.Posts);
        var body = Assert.Single(session.Gramps.Saved);
        Assert.Equal(leaveOut ? 3 : 4, body.Count);
        Assert.All(body, record => Assert.Equal("h-mcp", Assert.Single(record!["tag_list"]!.AsArray())!.GetValue<string>()));
        Assert.Contains("created_tag: \"MCP\"", saved.Text);
    }

    [Fact]
    public async Task CardClient_SavesTheRecordsAsTheUserChose()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var created = await session.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());

        var saved = await session.CallAsync("confirm_change", new JsonObject
        {
            ["token"] = created.Token,
            ["skip"] = new JsonArray(1),
            ["edits"] = new JsonArray(
                new JsonObject { ["record"] = 0, ["field"] = "title", ["value"] = " Metric book 1878 " },
                new JsonObject { ["record"] = 3, ["field"] = "page", ["value"] = "f. 13" },
                new JsonObject { ["record"] = 2, ["field"] = "text", ["value"] = "Second note\nline 2" })
        });

        var status = saved.Structured!.Value;
        Assert.Equal("saved", status.GetProperty("status").GetString());
        Assert.Equal(3, status.GetProperty("count").GetInt32());
        Assert.Equal(["S0001", null, "N0002", "C0003"],
            status.GetProperty("grampsIds").EnumerateArray().Select(id => id.ValueKind == JsonValueKind.Null ? null : id.GetString()));
        Assert.Contains("Created 3 records", saved.Text);
        Assert.Contains("Left out by the user in the card, not saved (1): notes[0] (key note).", saved.Text);
        Assert.Contains("Corrected by the user in the card (3):", saved.Text);
        Assert.Contains("sources[0] (key book) title: \"Metric book 1877\" → \"Metric book 1878\"", saved.Text);
        Assert.Contains("notes[1] text: text changed (now 18 characters)", saved.Text);
        Assert.Contains("citations[0] (key cit) page: \"f. 12\" → \"f. 13\"", saved.Text);

        var body = Assert.Single(session.Gramps.Saved);
        Assert.Equal(["Source", "Note", "Citation"], body.Select(o => o!["_class"]!.GetValue<string>()));
        Assert.Equal("Metric book 1878", body[0]!["title"]!.GetValue<string>());
        Assert.Equal("Second note\nline 2", body[1]!["text"]!["string"]!.GetValue<string>());
        Assert.Equal("f. 13", body[2]!["page"]!.GetValue<string>());
        Assert.Equal(body[0]!["handle"]!.GetValue<string>(), body[2]!["source_handle"]!.GetValue<string>());
        Assert.Empty(body[2]!["note_list"] as JsonArray ?? []);
        Assert.DoesNotContain("Born in Tver", body.ToJsonString());

        // A card shown again without the user's choices gets them back with the first reply.
        var again = await session.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        AssertRepeated("saved", saved.Text, again);
        var repeated = again.Structured!.Value;
        Assert.Equal([1], repeated.GetProperty("skip").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal([(0, "title", " Metric book 1878 "), (3, "page", "f. 13"), (2, "text", "Second note\nline 2")],
            repeated.GetProperty("edits").EnumerateArray().Select(e => (e.GetProperty("record").GetInt32(),
                e.GetProperty("field").GetString(), e.GetProperty("value").GetString())));
        Assert.Single(session.Gramps.Saved);
    }

    /// <summary>The model reads the new family's partners before and after the user corrects a name in the card.</summary>
    [Fact]
    public async Task CardClient_NamesNewFamiliesByTheirPartners()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        session.Gramps.Route("GET /api/types/default/",
            """{ "family_relation_types": ["Married", "Unmarried", "Civil Union", "Unknown"], "name_types": ["Unknown", "Birth Name"] }""");
        var created = await session.CallAsync("create_records", JsonNode.Parse("""
            {
              "people": [
                { "key": "ivan", "primaryName": "Ivan Petrov" },
                { "key": "anna", "primaryName": "Anna Petrova" }
              ],
              "families": [{ "fatherHandle": "#ivan", "motherHandle": "#anna", "relationshipType": "Married" }]
            }
            """)!.AsObject());
        Assert.Contains("Family: Ivan Petrov and Anna Petrova (Married)", created.Text);

        var saved = await session.CallAsync("confirm_change", new JsonObject
        {
            ["token"] = created.Token,
            ["edits"] = new JsonArray(new JsonObject { ["record"] = 0, ["field"] = "firstName", ["value"] = "Pyotr" })
        });

        Assert.Contains("Family: Pyotr Petrov and Anna Petrova (Married)", saved.Text);
    }

    /// <summary>Choices that do not fit are errors that save nothing, and the card can send corrected ones.</summary>
    [Theory]
    [InlineData("[0]", null, "skip leaves out sources[0] (key book), which citations[0] (key cit) needs")]
    [InlineData("[0, 1, 2, 3]", null, "skip leaves out every record of the card")]
    [InlineData("[4]", null, "skip has 4, but the card has records 0 to 3")]
    [InlineData(null, """[{ "record": 1, "field": "page", "value": "f. 1" }]""", "which the card does not offer; it offers text")]
    [InlineData("[1]", """[{ "record": 1, "field": "text", "value": "Born" }]""", "which skip leaves out")]
    [InlineData(null, """[{ "record": 3, "field": "page", "value": " " }]""", "edits leave citations[0] (key cit) page empty")]
    [InlineData(null, """[{ "record": 0, "field": "title", "value": "a\nb" }]""", "it takes one line")]
    [InlineData(null, """[{ "record": 3, "field": "page", "value": "a" }, { "record": 3, "field": "page", "value": "b" }]""",
        "page twice; give it once")]
    public async Task ChoicesThatDoNotFit_AreErrors_AndKeepTheToken(string? skip, string? edits, string message)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var created = await session.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());
        var arguments = new JsonObject { ["token"] = created.Token };
        if (skip != null)
            arguments["skip"] = JsonNode.Parse(skip);
        if (edits != null)
            arguments["edits"] = JsonNode.Parse(edits);

        var text = await session.FailAsync("confirm_change", arguments);

        Assert.Contains(message, text);
        Assert.Contains("Nothing was saved, and the token still works", text);
        Assert.Empty(session.Gramps.Posts);
        var saved = await session.CallAsync("confirm_change", new JsonObject { ["token"] = created.Token });
        Assert.Equal("saved", saved.Structured!.Value.GetProperty("status").GetString());
        Assert.Equal(4, Assert.Single(session.Gramps.Saved).Count);
    }

    [Fact]
    public async Task Choices_WithNothingLeftOutOrChanged_SaveEveryRecord()
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var created = await session.CallAsync("create_records", JsonNode.Parse(ChoiceRecords)!.AsObject());

        var saved = await session.CallAsync("confirm_change", new JsonObject
        {
            ["token"] = created.Token,
            ["skip"] = new JsonArray(),
            ["edits"] = new JsonArray(new JsonObject { ["record"] = 3, ["field"] = "page", ["value"] = " f. 12 " })
        });

        Assert.Equal(["S0001", "N0002", "N0003", "C0004"],
            saved.Structured!.Value.GetProperty("grampsIds").EnumerateArray().Select(id => id.GetString()));
        Assert.DoesNotContain("Left out by the user", saved.Text);
        Assert.DoesNotContain("Corrected by the user", saved.Text);
        Assert.Equal("f. 12", Assert.Single(session.Gramps.Saved)[3]!["page"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("merge")]
    [InlineData("undo")]
    public async Task Choices_ApplyToCreateRecordsOnly(string kind)
    {
        await using var session = await Session.StartAsync(ConfirmationMode.WhenSupported, cards: true);
        var (tool, arguments, post) = Arrange(session.Gramps, kind);
        var shown = await session.CallAsync(tool, arguments);

        var text = await session.FailAsync("confirm_change",
            new JsonObject { ["token"] = shown.Token, ["skip"] = new JsonArray(0) });

        Assert.Contains($"apply to the card of create_records only, and this token is of {tool}", text);
        Assert.Empty(session.Gramps.Posts);
        await session.CallAsync("confirm_change", new JsonObject { ["token"] = shown.Token });
        Assert.Equal([post], session.Gramps.Posts);
    }

    private sealed record ToolCall(string Text, JsonElement? Structured, string? Token);

    /// <summary>
    /// Sets up the records <paramref name="kind"/> changes on <paramref name="gramps"/>: deleting note N0001
    /// (<c>delete</c>), merging note N0002 into N0001 (<c>merge</c>), or undoing transaction 5, which added note
    /// N0001 (<c>undo</c>). Returns the tool call and the path of the POST that makes the change.
    /// </summary>
    private static (string Tool, JsonObject Arguments, string Post) Arrange(RecordsServer gramps, string kind)
    {
        gramps.Route("GET /api/notes/n1", Note("n1", "N0001", "Born in Tver"));
        switch (kind)
        {
            case "delete":
                gramps.Route("GET /api/notes/?gramps_id=N0001&pagesize=1", """[{"handle": "n1"}]""");
                gramps.Route("GET /api/notes/n1?keys=handle,gramps_id,change,backlinks&backlinks=true",
                    """{"handle": "n1", "gramps_id": "N0001", "change": 1, "backlinks": {}}""");
                gramps.Route("POST /api/objects/delete-by-handle/",
                    """[{"_class": "Note", "handle": "n1", "type": "delete", "old": {}, "new": null}]""");
                return ("delete_records", new JsonObject { ["identifiers"] = new JsonArray("N0001") },
                    "/api/objects/delete-by-handle/");
            case "merge":
                gramps.Route("GET /api/notes/n2", Note("n2", "N0002", "Born at Tver"));
                gramps.Route("POST /api/notes/n1/merge/n2", "{}");
                gramps.Route("GET /api/transactions/history/?page=1&pagesize=10&sort=-id",
                    """[{"id": 41, "description": "Merge Notes", "changes": [""" +
                    """{"obj_class": "Note", "trans_type": 2, "obj_handle": "n2"},""" +
                    """{"obj_class": "Note", "trans_type": 1, "obj_handle": "n1"}]}]""");
                return ("merge_records",
                    new JsonObject { ["objectType"] = "note", ["keep"] = "n1", ["duplicate"] = "n2" },
                    "/api/notes/n1/merge/n2");
            case "undo":
                gramps.Route("GET /api/transactions/history/5?old=true",
                    """
                    {
                      "id": 5, "description": "Add Note", "undo": false, "timestamp": 1759242125.5,
                      "changes": [{"id": 1, "obj_class": "Note", "trans_type": 0, "obj_handle": "n1",
                                   "ref_handle": null, "old_data": null}]
                    }
                    """);
                gramps.Route("GET /api/transactions/history/5/undo",
                    """{"transaction_id": 5, "can_undo_without_force": true, "total_changes": 1, "conflicts_count": 0, "conflicts": []}""");
                gramps.Route("GET /api/notes/n1?keys=handle,backlinks&backlinks=true", """{"handle": "n1", "backlinks": {}}""");
                gramps.Route("POST /api/transactions/history/5/undo", "[]");
                gramps.Route("GET /api/transactions/history/?page=1&pagesize=10&sort=-id",
                    """[{"id": 6, "description": "Undo transaction 5: Add Note", "changes": []}]""");
                return ("undo_change", new JsonObject { ["transactionId"] = 5 }, "/api/transactions/history/5/undo");
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    /// <summary>
    /// Sets up <paramref name="kind"/> on the Gramps Web of both copies of the server, which read the same tree;
    /// <c>create</c> needs nothing set up.
    /// </summary>
    private static (string Tool, JsonObject Arguments, string Post) ArrangeBoth(Session shown, Session other,
        string kind)
    {
        if (kind == "create")
            return ("create_records", JsonNode.Parse(Records)!.AsObject(), "/api/objects/");
        Arrange(other.Gramps, kind);
        return Arrange(shown.Gramps, kind);
    }

    /// <summary>A directory for the changes copies of the server share, deleted with what is in it.</summary>
    private sealed class ShareDirectory : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gramps-web-mcp-tests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }

    /// <summary>
    /// Changes the records of <paramref name="kind"/> on <paramref name="gramps"/>, as another user would.
    /// </summary>
    private static void ChangeMeanwhile(RecordsServer gramps, string kind)
    {
        switch (kind)
        {
            case "delete":
                gramps.Route("GET /api/notes/n1?keys=handle,gramps_id,change,backlinks&backlinks=true",
                    """{"handle": "n1", "gramps_id": "N0001", "change": 2, "backlinks": {}}""");
                break;
            case "merge":
                gramps.Route("GET /api/notes/n2", Note("n2", "N0002", "Born at Tver", change: 2));
                break;
            case "undo":
                gramps.Route("GET /api/transactions/history/5/undo",
                    """
                    {"transaction_id": 5, "can_undo_without_force": false, "total_changes": 1, "conflicts_count": 1,
                     "conflicts": [{"change_index": 0, "object_class": "Note", "handle": "n1", "conflict_type": "object_changed",
                                    "description": "Object has been modified since this transaction"}]}
                    """);
                break;
        }
    }

    private static string Note(string handle, string grampsId, string text, long change = 1) =>
        $$$"""{"handle": "{{{handle}}}", "gramps_id": "{{{grampsId}}}", "change": {{{change}}}, "type": "General", "text": {"string": "{{{text}}}"}}""";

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

        /// <param name="share">The directory of the changes this copy of the server shares with others, if any.</param>
        public static async Task<Session> StartAsync(
            ConfirmationMode mode, bool cards, bool readOnly = false, string? protocolVersion = null,
            string? share = null, string? cardLanguage = null, string? createdTag = null)
        {
            var session = new Session();
            var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", ReadOnly: readOnly,
                Confirmation: mode, CardLanguage: cardLanguage, CreatedTag: createdTag);
            var builder = Host.CreateEmptyApplicationBuilder(settings: null);
            builder.Services.AddGrampsMcpCore(config);
            if (share != null)
                builder.Services.AddPendingChangeShare(config, share);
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

        /// <summary>Calls <paramref name="tool"/>, which must fail, and returns its error text.</summary>
        public async Task<string> FailAsync(string tool, JsonObject arguments)
        {
            var result = await Client.CallToolAsync(tool,
                arguments.Deserialize<Dictionary<string, object?>>(), cancellationToken: Token);
            var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            Assert.True(result.IsError == true, text);
            return text;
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

    private enum AnswerLoss { None, Timeout, BadGateway }

    /// <summary>
    /// Gramps Web that answers a POST to /api/objects/ with an "add" change and the next Gramps ID per object, and
    /// other requests from the routes a test sets: "GET path?query" or "POST path", 404 when there is none.
    /// </summary>
    private sealed class RecordsServer : HttpMessageHandler
    {
        private static readonly Dictionary<string, string> Prefixes =
            new() { ["Source"] = "S", ["Citation"] = "C", ["Note"] = "N", ["Person"] = "I", ["Family"] = "F" };

        private readonly ConcurrentQueue<string> _posts = new();
        private readonly ConcurrentQueue<JsonArray> _saved = new();
        private readonly ConcurrentDictionary<string, (HttpStatusCode Status, string Body)> _routes = new(StringComparer.Ordinal);

        /// <summary>The paths of the POSTs that change the tree, without their query.</summary>
        public IReadOnlyList<string> Posts => [.. _posts];

        /// <summary>The objects of each POST to /api/objects/.</summary>
        public IReadOnlyList<JsonArray> Saved => [.. _saved];

        /// <summary>
        /// Answers <paramref name="request"/>, such as "GET /api/notes/n1", with <paramref name="body"/>.
        /// </summary>
        public void Route(string request, string body, HttpStatusCode status = HttpStatusCode.OK) =>
            _routes[request] = (status, body);

        /// <summary>Answer the POST with 400, as Gramps Web does when it refuses the objects.</summary>
        public bool RefuseSaving { get; set; }

        /// <summary>Receive the POST but lose the answer: a timeout, or 502 from a proxy.</summary>
        public AnswerLoss LoseTheAnswer { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Post && path != "/api/token/")
                _posts.Enqueue(request.RequestUri.AbsolutePath);
            if (request.Method == HttpMethod.Post && path == "/api/objects/")
            {
                if (LoseTheAnswer == AnswerLoss.Timeout)
                    throw new TaskCanceledException("timeout", new TimeoutException());
                if (LoseTheAnswer == AnswerLoss.BadGateway)
                    return Json("<html>Bad Gateway</html>", HttpStatusCode.BadGateway);
                if (RefuseSaving)
                {
                    return Json("""{"error": {"code": 400, "message": "Bad request"}}""", HttpStatusCode.BadRequest);
                }

                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsArray();
                _saved.Enqueue(body);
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

            var key = request.Method == HttpMethod.Post ? $"POST {request.RequestUri.AbsolutePath}" : $"{request.Method} {path}";
            if (_routes.TryGetValue(key, out var route))
                return Json(route.Body, route.Status);

            return path switch
            {
                "/api/token/" => Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""),
                "/api/metadata/" => Json("""{"database":{"id":"tree"}}"""),
                "/api/types/default/" => Json("""{"source_media_types": ["Unknown", "Book"], "note_types": ["General"]}"""),
                "/api/types/custom/" => Json("{}"),
                _ => Json($$$"""{"error": {"code": 404, "message": "Not found: {{{key}}}"}}""", HttpStatusCode.NotFound)
            };
        }

        private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
