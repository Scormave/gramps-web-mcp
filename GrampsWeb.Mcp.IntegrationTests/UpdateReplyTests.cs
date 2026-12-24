using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>Update tools answer with each changed field before and after, read from Gramps Web's own answer.</summary>
[Collection(GrampsWebCollection.Name)]
public sealed class UpdateReplyTests(GrampsWebFixture gramps)
{
    private const string NothingChanged = "Nothing changed: the record already had the values that arrived.";

    private McpSession Session => gramps.Session;

    /// <summary>Runs an update twice: the first reply shows <paramref name="lines"/>, the second that nothing changed.</summary>
    private async Task AssertChanges(string tool, object arguments, params string[] lines)
    {
        var first = await Session.CallAsync(tool, arguments);
        Assert.Contains("Changed:", first);
        foreach (var line in lines)
            Assert.Contains("- " + line, first);
        Assert.Equal(lines.Length, first.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal)));

        var second = await Session.CallAsync(tool, arguments);
        Assert.Contains(NothingChanged, second);
        Assert.DoesNotContain("Changed:", second);
    }

    [IntegrationFact]
    public async Task TagNoteRepositorySourceCitationPlace_ShowWhatChanged()
    {
        var tag = await Session.CreateAsync("tags", new { name = TestNames.Unique("tag"), color = "#112233" });
        var note = await Session.CreateAsync("notes", new { text = "First line.", noteType = "Research" });
        var archive = TestNames.Surname();
        var repository = await Session.CreateAsync("repositories", new { name = archive, repoType = "Archive" });
        var source = await Session.CreateAsync("sources", new { title = "Register", author = "Church" });
        var citation = await Session.CreateAsync("citations", new { sourceHandle = source.Handle, page = "f. 12", date = "1890", confidence = "High" });
        var town = TestNames.Surname();
        var place = await Session.CreateAsync("places", new { name = town, placeType = "Town", lat = "57.6", lon = "39.8" });

        await AssertChanges("update_tag", new { identifier = tag.Handle, color = "#445566", priority = 3 },
            "color: \"#112233\" → \"#445566\"", "priority: ");
        await AssertChanges("update_note", new { identifier = note.Handle, text = "Second line.", noteType = "Transcript" },
            "text: \"First line.\" → \"Second line.\"", "type: Research → Transcript");
        await AssertChanges("update_repository", new { identifier = repository.Handle, repoType = "Library" },
            "type: Archive → Library");
        await AssertChanges("update_source",
            new { identifier = source.Handle, title = "Parish register", author = "", repositoryHandles = new[] { repository.Handle } },
            "title: \"Register\" → \"Parish register\"", "author: \"Church\" → (empty)", $"repositories: added {archive}");
        await AssertChanges("update_citation",
            new { identifier = citation.Handle, page = "f. 13", date = "1891", confidence = "Low", noteHandles = new[] { note.Handle } },
            "page: \"f. 12\" → \"f. 13\"", "date: 1890 → 1891", "confidence: High → Low", "notes: added ");
        await AssertChanges("update_place", new { identifier = place.Handle, name = town + " am See", placeType = "City", lat = "57.7" },
            $"name: \"{town}\" → \"{town} am See\"", "type: Town → City", "lat: \"57.6\" → \"57.7\"");
    }

    [IntegrationFact]
    public async Task EventPersonFamilyMedia_ShowWhatChanged()
    {
        var birth = await Session.CreateAsync("events", new { eventType = "Birth", date = "about 1890", description = "At home" });
        var census = await Session.CreateAsync("events", new { eventType = "Census", date = "1901" });
        var surname = TestNames.Surname();
        var person = await Session.CreateAsync("people", new { primaryName = $"Anna {surname}", gender = "Female", eventRefs = new[] { census.Handle } });
        var child = await Session.CreateAsync("people", new { primaryName = $"Otto {surname}", gender = "Male" });
        var family = await Session.CreateAsync("families", new { motherHandle = person.Handle, relationshipType = "Married" });
        var media = await Session.UploadAsync(new { filePath = gramps.WriteUpload(".png", TestImages.Png()), description = "Scan" });

        await AssertChanges("update_event", new { identifier = birth.Handle, date = "1890-05-03", description = "In church" },
            "date: about 1890 → 1890-05-03", "description: \"At home\" → \"In church\"");
        await AssertChanges("update_person",
            new { identifier = person.Handle, primaryName = $"Anna {surname}er", eventRefs = new[] { birth.Handle }, sort = "Events" },
            $"surname: \"{surname}\" → \"{surname}er\"", "events: added Birth — 1890-05-03",
            "birth event: (none) → Birth — 1890-05-03");
        await AssertChanges("update_person",
            new { identifier = person.Handle, eventRefs = new[] { new { @ref = census.Handle, role = "Witness" } } },
            "events[Census — 1901].role: Primary → Witness");
        await AssertChanges("update_family",
            new { identifier = family.Handle, relationshipType = "Unmarried", childRefs = new[] { child.Handle } },
            "type: Married → Unmarried", $"children: added Otto {surname}");

        await AssertChanges("update_media", new { identifier = media.Handle, description = "Scan of f. 12" },
            "description: \"Scan\" → \"Scan of f. 12\"");
        var attached = await Session.CallAsync("update_media", new { identifier = media.Handle, attachTo = new[] { person.GrampsId } });
        Assert.Contains("attached_to:", attached);
        Assert.DoesNotContain(NothingChanged, attached);
        var replaced = await Session.CallAsync("update_media",
            new { identifier = media.Handle, filePath = gramps.WriteUpload(".png", TestImages.Png(80, 50)), isPrivate = false });
        Assert.Contains("file: replaced", replaced);
        Assert.DoesNotContain(NothingChanged, replaced);
    }
}
