using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>The tag <c>GRAMPS_CREATED_TAG</c> puts on new records, in a real tree.</summary>
[Collection(GrampsWebCollection.Name)]
public sealed class CreatedTagTests(GrampsWebFixture gramps)
{
    [IntegrationFact]
    public async Task NewRecords_GetTheTag_AndUndoingTheFirstOnesKeepsIt()
    {
        var name = TestNames.Unique("MCP");
        await using var session = await gramps.StartSessionAsync(gramps.Config with { CreatedTag = name });

        var surname = TestNames.Surname();
        var reply = await session.CallAsync("create_records", new
        {
            events = new[] { new { key = "birth", eventType = "Birth", date = "1890" } },
            people = new[]
            {
                new { key = "ivan", primaryName = new { first = "Ivan", surname }, gender = "male", eventRefs = new[] { "#birth" } }
            },
            families = new[] { new { fatherHandle = "#ivan" } }
        });
        var first = await LatestTransactionAsync(session);
        var tag = Regex.Match(reply, @"the tag ""[^""]+"" \[handle: (\S+)\]").Groups[1].Value;

        Assert.Contains("so it was created first, in a transaction of its own", reply);
        var handles = Regex.Matches(reply, @"^(?:Event|Person|Family): .* — handle: (\S+)", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(3, handles.Count);
        foreach (var (collection, handle) in new[] { "events", "people", "families" }.Zip(handles))
            Assert.Equal([tag], await TagsAsync(session, collection, handle));

        var note = await session.CreateAsync("notes", new { text = TestNames.Unique("note") });
        Assert.DoesNotContain("created first", note.Text);
        Assert.Equal([tag], await TagsAsync(session, "notes", note.Handle));

        var undone = await session.CallAsync("undo_change", new { transactionId = first });

        Assert.Equal("undone", McpSession.Header(undone, "action"));
        Assert.Equal([tag], await TagsAsync(session, "notes", note.Handle));
        Assert.Contains(name, await session.CallAsync("list_records", new { objectType = "tags" }));
    }

    [IntegrationFact]
    public async Task Updates_NeverAddTheTag_AndMergingPutsItOnTheRecordKept()
    {
        var surname = TestNames.Surname();
        var keep = await gramps.Session.CreateAsync("people", new { primaryName = new { first = "Anna", surname }, gender = "female" });
        await using var session = await gramps.StartSessionAsync(gramps.Config with { CreatedTag = TestNames.Unique("MCP") });

        await session.CallAsync("update_person", new { identifier = keep.Handle, gender = "unknown" });
        Assert.Empty(await TagsAsync(session, "people", keep.Handle));

        var duplicate = await session.CreateAsync("people", new
        {
            primaryName = new { first = "Anya", surname }, gender = "female", notDuplicateOf = new[] { keep.Handle }
        });
        var tag = Assert.Single(await TagsAsync(session, "people", duplicate.Handle));

        await session.CallAsync("merge_records", new { objectType = "person", keep = keep.Handle, duplicate = duplicate.Handle });

        Assert.Equal([tag], await TagsAsync(session, "people", keep.Handle));
    }

    [IntegrationTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UploadedMedia_GetsTheTag_AndAStoredFileKeepsItsTags(bool isPrivate)
    {
        var bytes = TestImages.Png();
        await using var session = await gramps.StartSessionAsync(gramps.Config with { CreatedTag = TestNames.Unique("MCP") });
        await using var other = await gramps.StartSessionAsync(gramps.Config with { CreatedTag = TestNames.Unique("Other") });

        var media = await session.UploadAsync(new { filePath = gramps.WriteUpload(".png", bytes), isPrivate });
        var again = await other.UploadAsync(new { filePath = gramps.WriteUpload(".png", bytes), isPrivate });

        Assert.Equal("created", media.Action);
        Assert.Equal("existing", again.Action);
        var tag = Regex.Match(media.Text, @"the tag ""[^""]+"" \[handle: (\S+)\]").Groups[1].Value;
        Assert.Equal([tag], await TagsAsync(session, "media", media.Handle));
    }

    /// <summary>The tag handles stored on a record.</summary>
    private static async Task<string[]> TagsAsync(McpSession session, string collection, string handle)
    {
        var record = await session.GrampsApi.GetAsync<JsonElement>($"/api/{collection}/{handle}");
        return record.GetProperty("tag_list").EnumerateArray().Select(tag => tag.GetString()!).ToArray();
    }

    private static async Task<int> LatestTransactionAsync(McpSession session)
    {
        var changes = await session.CallAsync("get_recent_changes", new { limit = 1 });
        return int.Parse(Regex.Match(changes, @"\[transaction: (\d+)\]").Groups[1].Value);
    }
}
