using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>
/// What an agent gets with the Gramps Web account its server works as. <c>docs/AI_SAFETY.md</c> tells users to
/// rely on this, so a real Gramps Web is held to it here.
/// </summary>
[Collection(GrampsWebCollection.Name)]
public sealed class AccountAccessTests(GrampsWebFixture gramps)
{
    private McpSession Session => gramps.Session;

    [IntegrationFact]
    public async Task GuestAccount_GetsNothingPrivateFromTheReadTools()
    {
        var surname = TestNames.Surname();
        var (noteText, eventText, nickname) = (TestNames.Unique("note"), TestNames.Unique("event"), TestNames.Unique("nickname"));
        var created = await Session.CallAsync("create_records", new
        {
            notes = new[] { new { key = "note", text = noteText, isPrivate = true } },
            events = new object[]
            {
                new { key = "birth", eventType = "Birth", date = "1890" },
                new { key = "residence", eventType = "Residence", date = "1901", description = eventText, isPrivate = true }
            },
            people = new object[]
            {
                new
                {
                    key = "mother", primaryName = new { first = "Anna", surname }, gender = "female",
                    eventRefs = new[] { "#birth", "#residence" }, noteHandles = new[] { "#note" },
                    attributes = new[] { new { type = "Nickname", value = nickname, @private = true } }
                },
                new { key = "son", primaryName = new { first = "Petr", surname }, gender = "male", isPrivate = true }
            },
            families = new[] { new { key = "family", motherHandle = "#mother", childRefs = new[] { "#son" } } }
        });
        var records = ByKey(created);
        // A public namesake of the private son gives find_duplicates a pair to report.
        await Session.CreateAsync("people", new
        {
            primaryName = new { first = "Petr", surname }, gender = "male", notDuplicateOf = new[] { records["son"].Handle }
        });
        string[] secrets = [noteText, eventText, nickname, records["note"].Handle, records["residence"].Handle, records["son"].Handle];
        (string Tool, object Arguments)[] calls =
        [
            ("search", new { query = surname }),
            ("search", new { query = noteText }),
            ("list_records", new { objectType = "people", query = $"any(primary_name.surname_list, surname == '{surname}')" }),
            ("list_records", new { objectType = "events", query = $"description == '{eventText}'" }),
            ("list_records", new { objectType = "notes", grampsId = records["note"].Id }),
            ("get_records", new { identifiers = new[] { records["mother"].Id } }),
            ("get_records", new { identifiers = new[] { records["mother"].Id, records["family"].Id }, extended = true }),
            ("get_records", new { identifiers = new[] { records["son"].Id, records["note"].Id, records["residence"].Id } }),
            ("get_person_tree", new { person = records["mother"].Id, direction = "descendants" }),
            ("get_timeline", new { objectType = "person", identifier = records["mother"].Id }),
            ("find_duplicates", new { surname })
        ];
        await using var guest = await gramps.StartSessionAsync(await gramps.CreateAccountAsync(role: 0) with { ReadOnly = true });

        foreach (var (tool, arguments) in calls)
        {
            // A reply may repeat what the call itself named.
            var sent = JsonSerializer.Serialize(arguments);
            var expected = secrets.Where(secret => !sent.Contains(secret)).ToList();
            var toOwner = McpSession.TextOf(await Session.CallToolAsync(tool, arguments));
            var toGuest = McpSession.TextOf(await guest.CallToolAsync(tool, arguments));

            Assert.True(expected.Any(toOwner.Contains), $"{tool} {sent} shows even the owner nothing private:\n{toOwner}");
            Assert.False(expected.Any(toGuest.Contains), $"{tool} {sent} shows a guest private data:\n{toGuest}");
        }

        Assert.Contains($"Anna {surname}", await guest.CallAsync("search", new { query = surname }));
        // The edit history needs the right to see private records.
        Assert.Contains("403", await guest.CallErrorAsync("get_recent_changes"));
    }

    [IntegrationFact]
    public async Task PrivateRecords_ReachAnAgentWhoSeesThemWithAMark()
    {
        // One word in every record, so that one search finds them.
        var word = TestNames.Surname();
        var media = await Session.UploadAsync(new
        {
            filePath = gramps.WriteUpload(".png", TestImages.Png()), description = $"Photo {word}", isPrivate = true
        });
        var records = ByKey(await Session.CallAsync("create_records", new
        {
            repositories = new[] { new { key = "repository", name = $"Archive {word}", isPrivate = true } },
            places = new[] { new { key = "place", name = $"Village {word}", isPrivate = true } },
            sources = new[] { new { key = "source", title = $"Register {word}", repositoryHandles = new[] { "#repository" }, isPrivate = true } },
            notes = new[] { new { key = "note", text = $"Note {word}", isPrivate = true } },
            citations = new[] { new { key = "citation", sourceHandle = "#source", page = $"Page {word}", isPrivate = true } },
            events = new[] { new { key = "event", eventType = "Birth", date = "1890", description = $"Event {word}", placeHandle = "#place", isPrivate = true } },
            people = new object[]
            {
                new
                {
                    key = "person", primaryName = new { first = "Ivan", surname = word }, gender = "male", eventRefs = new[] { "#event" },
                    noteHandles = new[] { "#note" }, citationHandles = new[] { "#citation" }, mediaHandles = new[] { media.Handle }, isPrivate = true
                },
                new { key = "son", primaryName = new { first = "Petr", surname = word }, gender = "male", isPrivate = true }
            },
            families = new[] { new { key = "family", fatherHandle = "#person", childRefs = new[] { "#son" }, isPrivate = true } }
        }));
        records["media"] = (media.Handle, media.GrampsId);
        (string Type, string List)[] types =
        [
            ("repository", "repositories"), ("place", "places"), ("source", "sources"), ("note", "notes"), ("citation", "citations"),
            ("event", "events"), ("person", "people"), ("family", "families"), ("media", "media")
        ];

        var found = await Session.CallAsync("search", new { query = word, pagesize = 50 });
        foreach (var (type, list) in types)
        {
            var (handle, id) = records[type];
            Assert.EndsWith("⚠ Private record", (await Session.CallAsync("get_records", new { identifiers = new[] { id } })).TrimEnd());
            Assert.Contains($" ⚠ private — handle: {handle}", await Session.CallAsync("list_records", new { objectType = list, grampsId = id }));
            Assert.Contains($" ⚠ private — handle: {handle}", found);
        }

        var card = await Session.CallAsync("get_records", new { identifiers = new[] { records["person"].Id } });
        var extended = await Session.CallAsync("get_records",
            new { identifiers = new[] { records["person"].Id, records["family"].Id }, extended = true });
        foreach (var linked in new[] { "note", "citation", "media", "family" })
        {
            Assert.Contains($" ⚠ private [handle: {records[linked].Handle}]", card);
            Assert.Contains($" ⚠ private [handle: {records[linked].Handle}]", extended);
        }
        Assert.Contains($" ⚠ private [handle: {records["event"].Handle}]", card);
        Assert.Contains($" ⚠ private [place: {records["place"].Handle} ⚠ private] [handle: {records["event"].Handle}]", extended);
        Assert.Contains($" source ⚠ private [handle: {records["source"].Handle}]", extended);
        Assert.Contains($"[{records["person"].Id}] ⚠ private [handle: {records["person"].Handle}]", extended);

        var tree = await Session.CallAsync("get_person_tree", new { person = records["person"].Id, direction = "descendants" });
        Assert.Contains($"[{records["person"].Id}] ⚠ private", tree);
        Assert.Contains($"[{records["son"].Id}] ⚠ private", tree);
    }

    [IntegrationFact]
    public async Task Metadata_NamesTheTreeOwner_WithoutContactDetails()
    {
        var name = $"Ivan {TestNames.Surname()}";
        var (street, city, email) = (TestNames.Unique("street"), TestNames.Unique("city"), $"{TestNames.Unique("mail")}@example.com");
        using var owner = await gramps.SignInAsync(GrampsWebFixture.OwnerName, gramps.OwnerPassword);
        using var saved = await owner.PutAsJsonAsync("/api/metadata/researcher/", new { name, street, city, phone = "+0 555 0100", email });
        saved.EnsureSuccessStatusCode();
        Assert.Contains(email, await owner.GetStringAsync("/api/metadata/"));

        var metadata = await Session.CallAsync("get_reference", new { topic = "metadata" });

        Assert.Contains(name, metadata);
        foreach (var detail in new[] { street, city, "555", email })
            Assert.DoesNotContain(detail, metadata);
    }

    /// <summary>The handle and Gramps ID of each record a create_records reply names, by its key.</summary>
    private static Dictionary<string, (string Handle, string Id)> ByKey(string created) =>
        Regex.Matches(created, @"— handle: (\S+) \| gramps_id: (\S+) \| key: (\w+)")
            .ToDictionary(match => match.Groups[3].Value, match => (Handle: match.Groups[1].Value, Id: match.Groups[2].Value));
}
