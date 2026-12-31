using System.Net;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>A private record is marked in its card and on the lines that name it, so an agent can tell it apart.</summary>
[Collection("HandleCache")]
public class PrivateMarkTests
{
    private const string Handle = "record-handle-0001";

    /// <summary>A place that does not come with its event, so it is read by itself.</summary>
    private const string PrivatePlace = """{"handle":"pl2","name":{"value":"Kashin"},"private":true}""";

    /// <summary>The types Gramps can mark private, with the fields of a record and its line in lists and links.</summary>
    public static TheoryData<string, string, string, string> Records => new()
    {
        { "person", "people", """ "profile":{"name_display":"Ivan Obraztsov","birth":{},"death":{}} """, "Ivan Obraztsov" },
        { "family", "families", """ "type":"Married","profile":{"father":{"name_display":"Ivan Obraztsov"},"mother":{}} """, "Ivan Obraztsov (Married)" },
        { "event", "events", """ "type":"Birth","date":null,"profile":{"place_name":"Tver"} """, "Birth — Tver" },
        { "place", "places", """ "name":{"value":"Tver"},"place_type":"City" """, "Tver (City)" },
        { "source", "sources", """ "title":"Register" """, "Register" },
        { "citation", "citations", """ "page":"42","confidence":2,"profile":{"source":{"title":"Register"}} """, "Register — p. 42 (confidence: Normal)" },
        { "repository", "repositories", """ "name":"Archive","type":"Library" """, "Archive (Library)" },
        { "note", "notes", """ "text":{"string":"Born at home"},"type":"General" """, "[General] Born at home" },
        { "media", "media", """ "path":"photo.jpg","mime":"image/jpeg","desc":"Photo" """, "[image] Photo (photo.jpg)" },
    };

    [Theory]
    [MemberData(nameof(Records))]
    public async Task PrivateRecord_IsMarkedInItsCardAndOnEachLineThatNamesIt(string type, string collection, string fields, string label)
    {
        foreach (var isPrivate in new[] { true, false })
        {
            HandleCache.Invalidate();
            var record = Record(fields, isPrivate);
            var client = Client((collection, record));
            var expected = isPrivate ? $"{label} ⚠ private" : label;
            var hit = new GrampsSearchHit { Handle = Handle, ObjectType = type };

            var card = await ObjectTools.GetRecords([Handle], type, client: client);
            Assert.Equal(isPrivate, card.TrimEnd().EndsWith("\n⚠ Private record", StringComparison.Ordinal));
            Assert.Equal(isPrivate, card.Contains('⚠'));

            // A search hit read on its own, and as /api/search/ returns it with the record.
            Assert.Contains($": {expected} — handle: {Handle}", await SearchFormatter.FormatSearchResults([hit], client));
            hit.Object = JsonSerializer.Deserialize<JsonElement>(record);
            Assert.Contains($": {expected} — handle: {Handle}", await SearchFormatter.FormatSearchResults([hit], client));
            Assert.Equal(expected, (await LinkedObjectLabels.LoadAsync(client, [(collection, [Handle])]))[Handle]);
        }
    }

    [Fact]
    public async Task RecordWithoutASummary_IsNotNamedByTheMark()
    {
        var evt = new GrampsEvent { Handle = Handle, Private = true };
        var tables = await GrampsDefaultTypeLabels.PrefetchForSearchAsync(["events"], Client());
        var hit = new GrampsSearchHit { Handle = Handle, ObjectType = "event" };

        // A reply that asks before a deletion then names the event by its Gramps ID or handle.
        Assert.Null(SearchFormatter.FormatSummary(evt, tables));
        Assert.Contains($"Event ⚠ private — handle: {Handle}",
            await SearchFormatter.FormatSearchResults([hit], Client(("events", Record(""" "type":"","date":null,"profile":{} """, isPrivate: true)))));
    }

    [Fact]
    public async Task ExtendedPerson_MarksPrivateLinkedRecords()
    {
        var person = Read<GrampsPersonExtended>("""
            {"handle":"p1","gramps_id":"I0001","event_ref_list":[{"ref":"e1","role":"Primary"}],"media_list":[{"ref":"m1"}],
             "extended":{
               "events":[{"handle":"e1","type":"Residence","private":true},
                 {"handle":"e2","type":"Census","place":"pl1","extended":{"place":{"handle":"pl1","name":{"value":"Tver"},"private":true}}},
                 {"handle":"e3","type":"Burial","place":"pl2"}],
               "families":[{"handle":"f1","gramps_id":"F0001","father_handle":"p1","private":true}],
               "parent_families":[{"handle":"f2","private":true}],
               "notes":[{"handle":"n1","type":"General","text":"Born at home","private":true}],
               "media":[{"handle":"m1","desc":"Photo","private":true}],
               "citations":[{"handle":"c1","page":"42","source_handle":"s1","private":true,
                 "extended":{"source":{"handle":"s1","title":"Register","private":true}}}]}}
            """);

        var card = Lines(await PersonFormatter.FormatPersonExtended(person, Client(("places", PrivatePlace))));

        Assert.Contains(card, line => line.StartsWith("  • Residence: ") && line.EndsWith("[Primary] ⚠ private [handle: e1]"));
        Assert.Contains(card, line => line.StartsWith("  • Census: ") && line.EndsWith(" — Tver [Primary] [place: pl1 ⚠ private] [handle: e2]"));
        Assert.Contains(card, line => line.StartsWith("  • Burial: ") && line.EndsWith(" — Kashin [Primary] [place: pl2 ⚠ private] [handle: e3]"));
        Assert.Contains("  • [Married] F0001 ⚠ private [handle: f1]", card);
        Assert.Contains("  • [handle: f2] ⚠ private", card);
        Assert.Contains("  • [General] Born at home ⚠ private [handle: n1]", card);
        Assert.Contains("  • Photo ⚠ private [handle: m1]", card);
        Assert.Contains(card, line => line.EndsWith(" ⚠ private [handle: c1] source ⚠ private [handle: s1]"));
        Assert.DoesNotContain("⚠ Private record", card);
    }

    [Fact]
    public async Task ExtendedFamily_MarksPrivateMembersAndLinkedRecords()
    {
        var family = Read<GrampsFamilyExtended>("""
            {"handle":"f1","gramps_id":"F0001","father_handle":"p1","mother_handle":"p2","child_ref_list":[{"ref":"p3"}],
             "event_ref_list":[{"ref":"e1","role":"Family"}],
             "extended":{
               "father":{"handle":"p1","gramps_id":"I0001","primary_name":{"first_name":"Ivan"},"private":true},
               "mother":{"handle":"p2","gramps_id":"I0002","primary_name":{"first_name":"Anna"}},
               "children":[{"handle":"p3","gramps_id":"I0003","primary_name":{"first_name":"Petr"},"private":true}],
               "events":[{"handle":"e1","type":"Marriage","place":"pl2","private":true},
                 {"handle":"e2","type":"Census","place":"pl1","extended":{"place":{"handle":"pl1","name":{"value":"Tver"},"private":true}}}],
               "notes":[{"handle":"n1","type":"General","text":"Second marriage","private":true}]}}
            """);

        var card = Lines(await FamilyFormatter.FormatFamilyExtended(family, Client(("places", PrivatePlace))));

        Assert.Contains("Father: Ivan [I0001] ⚠ private [handle: p1]", card);
        Assert.Contains("Mother: Anna [I0002] [handle: p2]", card);
        Assert.Contains("  • Petr [I0003] ⚠ private [handle: p3] (frel: Birth, mrel: Birth)", card);
        Assert.Contains(card, line => line.StartsWith("  • Marriage: ")
            && line.EndsWith(" — Kashin [Family] ⚠ private [place: pl2 ⚠ private] [handle: e1]"));
        Assert.Contains(card, line => line.StartsWith("  • Census: ") && line.EndsWith(" — Tver [Primary] [place: pl1 ⚠ private] [handle: e2]"));
        Assert.Contains("  • [General] Second marriage ⚠ private [handle: n1]", card);
    }

    [Fact]
    public async Task PersonTree_MarksPrivatePeople()
    {
        HandleCache.Invalidate();
        var client = Client(
            ("people", """
                {"handle":"record-handle-0001","gramps_id":"I0001","parent_family_list":["f1"],
                 "profile":{"name_display":"Petr Obraztsov","birth":{},"death":{}}}
                """),
            ("families", """{"handle":"f1","father_handle":"p1","child_ref_list":[{"ref":"record-handle-0001"}]}"""),
            ("people", """
                {"handle":"p1","gramps_id":"I0002","private":true,
                 "profile":{"name_display":"Ivan Obraztsov","birth":{"type":"Birth","date":"1880"},"death":{}}}
                """));

        var tree = Lines(await PersonTools.GetPersonTree(Handle, "ancestors", generations: 1, client: client));

        Assert.Contains($"Root: Petr Obraztsov [I0001] [handle: {Handle}]", tree);
        Assert.Contains("     Ivan Obraztsov, b. 1880 [I0002] ⚠ private", tree);
    }

    [Fact]
    public async Task PersonCard_MarksPrivateAttributesWebLinksAndAssociations()
    {
        var person = Read<GrampsPerson>("""
            {"handle":"p1","gramps_id":"I0001",
             "attribute_list":[{"type":"Nickname","value":"Vanya","private":true}],
             "urls":[{"type":"Web Home","path":"https://example.com/ivan","private":true}],
             "person_ref_list":[{"ref":"p2","rel":"Godfather","private":true}]}
            """);

        var card = Lines(await PersonFormatter.FormatPersonFull(person, Client()));

        Assert.Contains("  • Nickname: Vanya ⚠ private", card);
        Assert.Contains(card, line => line.Contains("https://example.com/ivan") && line.EndsWith(" ⚠ private"));
        Assert.Contains(card, line => line.Contains("Godfather") && line.Contains(" ⚠ private"));
    }

    [Fact]
    public async Task EventCard_MarksItsPrivateAttributesAndPlace()
    {
        var evt = Read<GrampsEvent>("""
            {"handle":"e1","type":"Death","place":"pl2",
             "attribute_list":[{"type":"Cause","value":"Typhus","private":true},{"type":"Age","value":"65"}]}
            """);

        var card = Lines(await EventFormatter.FormatEventFull(evt,
            Client(("places", PrivatePlace))));

        Assert.Contains("  • Cause: Typhus ⚠ private", card);
        Assert.Contains("  • Age: 65", card);
        Assert.Contains("Place: Kashin ⚠ private [handle: pl2]", card);
    }

    [Fact]
    public async Task CitationCard_MarksItsPrivateSource()
    {
        var citation = Read<GrampsCitation>("""{"handle":"c1","source_handle":"s1","page":"42","confidence":2}""");

        var card = Lines(await CitationFormatter.FormatCitationFull(citation,
            Client(("sources", """{"handle":"s1","title":"Register","private":true}"""))));

        Assert.Contains("Source: Register ⚠ private [handle: s1]", card);
        Assert.DoesNotContain("⚠ Private record", card);
    }

    [Fact]
    public void Name_ShowsThatItIsPrivate()
    {
        var name = new GrampsName { FirstName = "Ivan", Private = true };

        Assert.Equal(["  first:   Ivan", "  ⚠ private"], Lines(GrampsValueFormatter.FormatNameDetailed(name, "  ")));
        name.Private = false;
        Assert.Equal(["  first:   Ivan"], Lines(GrampsValueFormatter.FormatNameDetailed(name, "  ")));
    }

    private static string Record(string fields, bool isPrivate) =>
        $$"""{"handle":"{{Handle}}","gramps_id":"X0001","private":{{(isPrivate ? "true" : "false")}},{{fields}}}""";

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, GrampsJson.Options)!;

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static GrampsApiClient Client(params (string Collection, string Json)[] records)
    {
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var http = new HttpClient(new TreeHandler(records));
        return new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance,
            new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance));
    }

    /// <summary>Serves the given records by handle, one by one or in a batch, empty type lists, and 404 otherwise.</summary>
    private sealed class TreeHandler((string Collection, string Json)[] records) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path.StartsWith("/api/token/", StringComparison.Ordinal))
                return Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}""");
            if (path.StartsWith("/api/types/", StringComparison.Ordinal))
                return Json("[]");
            if (query["handles"] is { } handles)
                return Json($"[{string.Join(",", handles.Split(',').Select(handle => Find(path.Trim('/'), handle)).OfType<string>())}]");

            var slash = path.LastIndexOf('/');
            return Find(path[1..slash], path[(slash + 1)..]) is { } record
                ? Json(record)
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private string? Find(string path, string handle) =>
            records.FirstOrDefault(r => path == $"api/{r.Collection}" && r.Json.Contains($"\"handle\":\"{handle}\"")).Json;

        private static Task<HttpResponseMessage> Json(string json) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }
}
