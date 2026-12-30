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
        var records = Regex.Matches(created, @"— handle: (\S+) \| gramps_id: (\S+) \| key: (\w+)")
            .ToDictionary(match => match.Groups[3].Value, match => (Handle: match.Groups[1].Value, Id: match.Groups[2].Value));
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
}
