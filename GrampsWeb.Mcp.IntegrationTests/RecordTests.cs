using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>Places, sources, citations, repositories, notes, tags and dates.</summary>
[Collection(GrampsWebCollection.Name)]
public sealed class RecordTests(GrampsWebFixture gramps)
{
    private McpSession Session => gramps.Session;

    [IntegrationFact]
    public async Task Place_IsEnclosedByAnotherPlace()
    {
        var townName = TestNames.Surname();
        var town = await Session.CreateAsync("places", new { name = townName, placeType = "Town" });

        var village = await Session.CreateAsync("places", new
        {
            name = TestNames.Surname(),
            placeType = "Village",
            enclosedBy = town.Handle,
            lat = "57.6261",
            lon = "39.8845"
        });

        var stored = await Session.CallAsync("get_records", new { identifiers = new[] { village.GrampsId } });
        Assert.Contains("Village", stored);
        Assert.Contains(townName, stored);
        Assert.Contains(town.Handle, stored);
        Assert.Contains("57.6261", stored);
    }

    [IntegrationFact]
    public async Task SourceChain_RepositorySourceCitationEvent()
    {
        var archive = await Session.CreateAsync("repositories", new { name = TestNames.Surname() + " archive", repoType = "Archive" });
        var title = TestNames.Surname() + " metric book";
        var source = await Session.CreateAsync("sources", new
        {
            title,
            author = "Church",
            repositoryHandles = new[] { archive.Handle }
        });
        var citation = await Session.CreateAsync("citations", new
        {
            sourceHandle = source.Handle,
            page = "f. 12, No. 34",
            date = "1890",
            confidence = "High"
        });
        var birth = await Session.CreateAsync("events", new
        {
            eventType = "Birth",
            date = "1890-05-03",
            citationHandles = new[] { citation.Handle }
        });

        var storedCitation = await Session.CallAsync("get_records", new { identifiers = new[] { citation.GrampsId } });
        Assert.Contains($"Source: {title} [handle: {source.Handle}]", storedCitation);
        Assert.Contains("Page/Location: f. 12, No. 34", storedCitation);
        Assert.Contains("Confidence: High", storedCitation);
        Assert.Contains("Date: 1890", storedCitation);

        var storedSource = await Session.CallAsync("get_records", new { identifiers = new[] { source.GrampsId } });
        Assert.Contains(archive.Handle, storedSource);

        var storedEvent = await Session.CallAsync("get_records", new { identifiers = new[] { birth.GrampsId } });
        Assert.Contains(citation.Handle, storedEvent);

        var citations = await Session.CallAsync("list_records", new { objectType = "citations", sourceHandle = source.Handle });
        Assert.Contains("Total: 1", citations);
        Assert.Contains(citation.Handle, citations);
    }

    [IntegrationFact]
    public async Task GrampsIdInACustomFormat_ResolvesInArgumentsOfItsType()
    {
        var title = TestNames.Surname() + " census";
        var source = await Session.CreateAsync("sources", new { title });
        // A tree can set its own ID format in the Gramps preferences; the MCP tools cannot, so set it as Gramps does.
        var customId = "S_" + TestNames.Surname().ToUpperInvariant();
        Task<string> ListCitations() => Session.CallAsync("list_records", new { objectType = "citations", sourceHandle = customId });
        var missing = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ListCitations()));
        Assert.All(missing, result => Assert.StartsWith($"Source not found: {customId}", result));
        await SetGrampsIdAsync("sources", source.Handle, customId);

        var citation = await Session.CreateAsync("citations", new { sourceHandle = customId, page = "f. 3" });

        var citations = await ListCitations();
        Assert.Contains("Total: 1", citations);
        Assert.Contains(citation.Handle, citations);
        var read = await Session.CallAsync("get_records", new { identifiers = new[] { customId }, objectType = "source" });
        Assert.Contains(title, read);
        Assert.Contains(source.Handle, read);
    }

    [IntegrationFact]
    public async Task UpdateSource_ChangesOnlyTheSourceWithTheExactGrampsId()
    {
        var originalTitle = TestNames.Unique("register");
        var mixedCase = await Session.CreateAsync("sources", new { title = originalTitle });
        var upperCase = await Session.CreateAsync("sources", new { title = TestNames.Unique("census") });
        await SetGrampsIdAsync("sources", mixedCase.Handle, "S_Abc");
        await SetGrampsIdAsync("sources", upperCase.Handle, "S_ABC");

        Task<string> ReadSource(string identifier) => Session.CallAsync("get_records", new { identifiers = new[] { identifier }, objectType = "source" });
        Assert.Contains(mixedCase.Handle, await ReadSource("S_Abc"));
        var newTitle = TestNames.Unique("revised");
        await Session.CallAsync("update_source", new { identifier = "S_ABC", title = newTitle });

        Assert.Contains(originalTitle, await ReadSource(mixedCase.Handle));
        Assert.Contains(newTitle, await ReadSource(upperCase.Handle));
        Assert.Contains(upperCase.Handle, await ReadSource("S_ABC"));
    }

    /// <summary>Gives a record another Gramps ID through the Gramps Web API, as the Gramps Web front end saves it.</summary>
    private async Task SetGrampsIdAsync(string collection, string handle, string grampsId)
    {
        using var http = new HttpClient(new TokenRoutePacer(new TokenRequestLog(), new HttpClientHandler()))
        {
            BaseAddress = new Uri(gramps.ApiUrl)
        };
        using var signIn = await http.PostAsJsonAsync(
            "/api/token/",
            new { username = GrampsWebFixture.OwnerName, password = gramps.OwnerPassword });
        signIn.EnsureSuccessStatusCode();
        var tokens = await signIn.Content.ReadFromJsonAsync<JsonElement>();
        var bearer = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());

        using var get = new HttpRequestMessage(HttpMethod.Get, $"/api/{collection}/{handle}");
        get.Headers.Authorization = bearer;
        using var stored = await http.SendAsync(get);
        stored.EnsureSuccessStatusCode();
        var record = (await stored.Content.ReadFromJsonAsync<JsonObject>())!;
        record["gramps_id"] = grampsId;

        using var put = new HttpRequestMessage(HttpMethod.Put, $"/api/{collection}/{handle}") { Content = JsonContent.Create(record) };
        put.Headers.Authorization = bearer;
        using var saved = await http.SendAsync(put);
        saved.EnsureSuccessStatusCode();
    }

    [IntegrationFact]
    public async Task UpdateNote_AppendsAndReplacesText()
    {
        var note = await Session.CreateAsync("notes", new { text = "First line. Fixme here.", noteType = "Research" });

        await Session.CallAsync("update_note", new { identifier = note.Handle, appendText = "Second line." });
        await Session.CallAsync("update_note", new { identifier = note.Handle, replaceText = "Fixme", withText = "Fixed" });

        var stored = await Session.CallAsync("get_records", new { identifiers = new[] { note.GrampsId } });
        Assert.Contains("Type:   Research", stored);
        Assert.Contains("First line. Fixed here.\nSecond line.", stored.ReplaceLineEndings("\n"));
    }

    [IntegrationFact]
    public async Task UpdateNote_ReplaceTextNotFound_LeavesNoteAlone()
    {
        var note = await Session.CreateAsync("notes", new { text = "Original text." });

        var error = await Session.CallErrorAsync("update_note", new { identifier = note.Handle, replaceText = "Missing", withText = "x" });

        Assert.Contains("replaceText was not found in the note", error);
        var stored = await Session.CallAsync("get_records", new { identifiers = new[] { note.GrampsId } });
        Assert.Contains("Original text.", stored);
    }

    [IntegrationFact]
    public async Task Tag_IsAttachedToPerson()
    {
        var tagName = TestNames.Unique("tag");
        var tag = await Session.CreateAsync("tags", new { name = tagName, color = "#ff0000" });
        var person = await Session.CreateAsync("people", new { primaryName = new { first = "Anna", surname = TestNames.Surname() } });

        await Session.CallAsync("update_person", new { identifier = person.Handle, tagHandles = new[] { tag.Handle }, linkMode = "add" });

        var stored = await Session.CallAsync("get_records", new { identifiers = new[] { person.GrampsId } });
        Assert.Contains(tagName, stored);
    }

    [IntegrationFact]
    public async Task Tag_IsRenamedAndRecoloredOnEveryRecordCarryingIt()
    {
        var oldName = TestNames.Unique("tag");
        var tag = await Session.CreateAsync("tags", new { name = oldName, color = "FF0000" });
        var person = await Session.CreateAsync("people", new { primaryName = new { first = "Anna", surname = TestNames.Surname() } });
        await Session.CallAsync("update_person", new { identifier = person.Handle, tagHandles = new[] { tag.Handle }, linkMode = "add" });
        var newName = TestNames.Unique("tag");

        var updated = await Session.CallAsync("update_tag", new { identifier = oldName, name = newName, color = "#00AA55", priority = 2 });

        Assert.Equal(tag.Handle, McpSession.Header(updated, "handle"));
        Assert.Equal("\"#00aa55\"", McpSession.Header(updated, "color"));
        var storedTag = await Session.CallAsync("get_records", new { identifiers = new[] { tag.Handle }, objectType = "tag" });
        Assert.Contains($"TAG: {newName}", storedTag);
        Assert.Contains("Color: #00aa55", storedTag);
        Assert.Contains("Priority: 2", storedTag);
        var storedPerson = await Session.CallAsync("get_records", new { identifiers = new[] { person.GrampsId }, extended = true });
        Assert.Contains(newName, storedPerson);
        Assert.DoesNotContain(oldName, storedPerson);
    }

    [IntegrationFact]
    public async Task Tag_CannotTakeTheNameOfAnotherTag()
    {
        var taken = TestNames.Unique("tag");
        await Session.CreateAsync("tags", new { name = taken });
        var tag = await Session.CreateAsync("tags", new { name = TestNames.Unique("tag") });

        var error = await Session.CallErrorAsync("update_tag", new { identifier = tag.Handle, name = taken.ToUpperInvariant() });

        Assert.Contains("another tag is already named", error);
    }

    [IntegrationTheory]
    [InlineData("1890-05-03", "1890-05-03")]
    [InlineData("1890-05", "1890-05")]
    [InlineData("about 1884", "about 1884")]
    [InlineData("between 1850 and 1860", "between 1850 and 1860")]
    [InlineData("before 1 Apr 1920", "before 1920-04-01")]
    [InlineData("estimated about 1930-08", "estimated about 1930-08")]
    [InlineData("1856-07-20 (Julian)", "1856-07-20 (Julian)")]
    [InlineData("1735-03-10 (Julian, Mar25)", "1735-03-10 (Julian, Mar25)")]
    public async Task EventDate_IsStoredAndShownAsGrampsWebShowsIt(string date, string shown)
    {
        var description = TestNames.Unique("date");

        var created = await Session.CreateAsync("events", new { eventType = "Birth", date, description });

        var stored = await Session.CallAsync("get_records", new { identifiers = new[] { created.GrampsId } });
        Assert.Contains(shown, stored);
    }

    [IntegrationFact]
    public async Task EventDate_ThatDoesNotExist_IsRejected()
    {
        var error = await Session.CallErrorAsync("create_records", new
        {
            events = new[] { new { eventType = "Birth", date = "1900-02-29" } }
        });

        Assert.Contains("1900-02-29", error);
    }
}
