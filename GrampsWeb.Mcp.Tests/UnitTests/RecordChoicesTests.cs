using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol;
using Xunit;
using Entry = GrampsWeb.Mcp.Tools.RecordBatchTools.Entry;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// The choices of the create_records card: how records depend on one another, how links to left-out records are
/// taken out, which fields the user may correct and how corrections are checked.
/// </summary>
public class RecordChoicesTests
{
    // Only the kind of record matters here: the Gramps JSON of each test holds its values.
    private static readonly PersonRecord PersonKind = new() { PrimaryName = new FlexibleGrampsName { Name = new GrampsName() } };
    private static readonly EventRecord EventKind = new() { EventType = "Birth" };
    private static readonly CitationRecord CitationKind = new() { SourceHandle = "#book" };
    private static readonly NoteRecord NoteKind = new() { Text = "Note" };
    private static readonly SourceRecord SourceKind = new() { Title = "Metric book" };
    private static readonly PlaceRecord PlaceKind = new() { Name = "Village" };
    private static readonly RepositoryRecord RepositoryKind = new() { Name = "Archive" };
    private static readonly FamilyRecord FamilyKind = new();

    private static Entry Make(BatchRecord record, string path, string handle, string json, string? key = null) =>
        new(record, path, key) { Handle = handle, Json = JsonNode.Parse(json)!.AsObject(), Label = path };

    private static Entry Person(string handle, string json = """{ "primary_name": { "first_name": "Ivan" } }""") =>
        Make(PersonKind, $"people[{handle}]", handle, json);

    [Fact]
    public void Dependencies_CitationNeedsItsSource_AndTheSourceIsThereForIt()
    {
        var entries = new[]
        {
            Make(SourceKind, "sources[0]", "s", """{ "title": "Metric book" }"""),
            Make(CitationKind, "citations[0]", "c", """{ "source_handle": "s", "page": "f. 12" }"""),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.Empty(links[0].Needs);
        Assert.Equal([1], links[0].From);
        Assert.Equal([0], links[1].Needs);
        Assert.Empty(links[1].From);
    }

    [Fact]
    public void Dependencies_AnEventIsThereForItsPerson_AndAPlaceForItsEvent()
    {
        var entries = new[]
        {
            Person("p", """{ "event_ref_list": [{ "ref": "e", "role": "Primary" }] }"""),
            Make(EventKind, "events[0]", "e", """{ "place": "pl", "citation_list": ["c"] }"""),
            Make(PlaceKind, "places[0]", "pl", """{ "name": { "value": "Village" } }"""),
            Make(CitationKind, "citations[0]", "c", """{ "page": "f. 1", "note_list": ["n"] }"""),
            Make(NoteKind, "notes[0]", "n", """{ "text": { "string": "Note" } }"""),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.Equal([0], links[1].From);
        Assert.Equal([1], links[2].From);
        Assert.Equal([1], links[3].From);
        Assert.Equal([3], links[4].From);
        Assert.Empty(links[0].From);
        Assert.All(links, l => Assert.Empty(l.Needs));
    }

    [Fact]
    public void Dependencies_HandlesOutsideTheCallAreIgnored()
    {
        var entries = new[]
        {
            Person("p", """{ "event_ref_list": [{ "ref": "old-event" }], "citation_list": ["old-citation"] }"""),
            Make(CitationKind, "citations[0]", "c", """{ "source_handle": "old-source" }"""),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.All(links, l => Assert.Empty(l.Needs));
        Assert.All(links, l => Assert.Empty(l.From));
    }

    [Fact]
    public void Dependencies_PeopleDoNotDependOnOneAnother()
    {
        var entries = new[]
        {
            Person("p", """{ "person_ref_list": [{ "ref": "q", "rel": "Godfather" }] }"""),
            Person("q"),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.All(links, l => Assert.Empty(l.From));
    }

    [Fact]
    public void Dependencies_AFamilyOfNewPeopleOnlyIsThereForThem()
    {
        var entries = new[]
        {
            Person("f"),
            Person("m"),
            Person("k"),
            Make(FamilyKind, "families[0]", "fam",
                """{ "father_handle": "f", "mother_handle": "m", "child_ref_list": [{ "ref": "k" }] }"""),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.Equal([0, 1, 2], links[3].From);
        Assert.Empty(links[3].Needs);
        Assert.All(links.Take(3), l => Assert.Empty(l.From));
    }

    [Fact]
    public void Dependencies_AFamilyWithAPersonFromTheTreeStandsOnItsOwn()
    {
        var entries = new[]
        {
            Person("k"),
            Make(FamilyKind, "families[0]", "fam",
                """{ "father_handle": "old-father", "child_ref_list": [{ "ref": "k" }] }"""),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.Empty(links[1].From);
    }

    [Fact]
    public void Dependencies_AFamilyIsThereForTheEventsAndCitationsItLists()
    {
        var entries = new[]
        {
            Make(FamilyKind, "families[0]", "fam",
                """{ "father_handle": "old", "event_ref_list": [{ "ref": "e" }], "citation_list": ["c"] }"""),
            Make(EventKind, "events[0]", "e", "{}"),
            Make(CitationKind, "citations[0]", "c", "{}"),
        };

        var links = RecordChoices.Dependencies(entries);

        Assert.Equal([0], links[1].From);
        Assert.Equal([0], links[2].From);
    }

    [Fact]
    public void Strip_TakesOutEveryLinkToALeftOutRecord()
    {
        var json = JsonNode.Parse("""
            {
              "father_handle": "gone",
              "mother_handle": "kept",
              "child_ref_list": [{ "ref": "gone" }, { "ref": "kept", "citation_list": ["gone", "kept"] }],
              "event_ref_list": [{ "ref": "kept", "note_list": ["gone"] }, { "ref": "gone" }],
              "citation_list": ["gone", "kept"],
              "note_list": ["gone"],
              "tag_list": ["kept"],
              "place": "gone"
            }
            """)!;

        RecordChoices.Strip(json, null, new HashSet<string> { "gone" });

        Assert.Equal(JsonNode.Parse("""
            {
              "mother_handle": "kept",
              "child_ref_list": [{ "ref": "kept", "citation_list": ["kept"] }],
              "event_ref_list": [{ "ref": "kept", "note_list": [] }],
              "citation_list": ["kept"],
              "note_list": [],
              "tag_list": ["kept"]
            }
            """)!.ToJsonString(), json.ToJsonString());
    }

    [Fact]
    public void Strip_LeavesTextThatOnlyLooksLikeAHandle()
    {
        var json = JsonNode.Parse("""{ "description": "gone", "page": "gone" }""")!;

        RecordChoices.Strip(json, null, new HashSet<string> { "gone" });

        Assert.Equal("""{"description":"gone","page":"gone"}""", json.ToJsonString());
    }

    [Fact]
    public void Fields_PersonParentNamesComeFirst()
    {
        var entry = Person("p", """
            {
              "primary_name": {
                "first_name": "Ivan",
                "surname_list": [
                  { "surname": "Obraztsov", "origintype": "Inherited" },
                  { "surname": "Petrov", "origintype": "Patronymic" },
                  { "surname": "Obraztsova", "origintype": "6" },
                  { "surname": " ", "origintype": "Taken" }
                ]
              }
            }
            """);

        var fields = RecordChoices.Fields(entry);

        Assert.Equal(["firstName", "surnames.1", "surnames.2", "surnames.0"], fields.Select(f => f.Id));
        Assert.Equal(["firstName", "patronymic", "matronymic", "surname"], fields.Select(f => f.Label));
        Assert.Equal(["Ivan", "Petrov", "Obraztsova", "Obraztsov"], fields.Select(f => f.Value));
        Assert.All(fields, f => Assert.False(f.Multiline));
        Assert.All(fields, f => Assert.Equal(RecordChoices.MaxValueLength, f.Max));
    }

    [Fact]
    public void Fields_NoteTextIsMultiline()
    {
        var entry = Make(NoteKind, "notes[0]", "n", """{ "text": { "string": "Line 1\nLine 2" } }""");

        var field = Assert.Single(RecordChoices.Fields(entry));

        Assert.Equal("text", field.Id);
        Assert.True(field.Multiline);
        Assert.Equal(RecordChoices.MaxNoteLength, field.Max);
        Assert.Equal(["text", "string"], field.Path);
    }

    [Theory]
    [InlineData("Event", """{ "description": "Baptism" }""", "description", "Baptism")]
    [InlineData("Place", """{ "name": { "value": "Village" } }""", "name", "Village")]
    [InlineData("Source", """{ "title": "Metric book" }""", "title", "Metric book")]
    [InlineData("Citation", """{ "page": "f. 12" }""", "page", "f. 12")]
    [InlineData("Repository", """{ "name": "Archive" }""", "name", "Archive")]
    public void Fields_OneFieldPerOtherRecord(string kind, string json, string id, string value)
    {
        BatchRecord record = kind switch
        {
            "Event" => EventKind,
            "Place" => PlaceKind,
            "Source" => SourceKind,
            "Citation" => CitationKind,
            _ => RepositoryKind,
        };

        var field = Assert.Single(RecordChoices.Fields(Make(record, "x[0]", "x", json)));

        Assert.Equal(id, field.Id);
        Assert.Equal(value, field.Value);
    }

    [Fact]
    public void Fields_EmptyValuesAndFamiliesOfferNothing()
    {
        Assert.Empty(RecordChoices.Fields(Make(EventKind, "events[0]", "e", """{ "description": "" }""")));
        Assert.Empty(RecordChoices.Fields(Person("p", "{}")));
        Assert.Empty(RecordChoices.Fields(Make(FamilyKind, "families[0]", "f", """{ "father_handle": "p" }""")));
    }

    [Fact]
    public void SetAndGet_FollowTheFieldPath()
    {
        var entry = Person("p", """
            { "primary_name": { "first_name": "Ivan", "surname_list": [{ "surname": "Petrov", "origintype": "Patronymic" }] } }
            """);
        var field = RecordChoices.Fields(entry).Single(f => f.Id == "surnames.0");

        RecordChoices.Set(entry.Json, field.Path, "Petrovich");

        Assert.Equal("Petrovich", RecordChoices.Get(entry.Json, field.Path));
        Assert.Equal("Ivan", RecordChoices.Get(entry.Json, ["primary_name", "first_name"]));
    }

    [Fact]
    public void CheckValue_TrimsOneLineValues_AndKeepsNoteSpacing()
    {
        var person = Person("p");
        var name = RecordChoices.Fields(person).Single();
        var note = Make(NoteKind, "notes[0]", "n", """{ "text": { "string": "x" } }""");
        var text = RecordChoices.Fields(note).Single();

        Assert.Equal("Ioann", RecordChoices.CheckValue(person, name, "  Ioann \t"));
        Assert.Equal("  a\n\tb\r\n", RecordChoices.CheckValue(note, text, "  a\n\tb\r\n"));
    }

    [Theory]
    [InlineData("   ", "empty")]
    [InlineData(null, "empty")]
    [InlineData("Ivan\nPetrov", "line breaks or other control characters")]
    [InlineData("Ivan\u0007", "line breaks or other control characters")]
    public void CheckValue_RefusesBadOneLineValues(string? value, string message)
    {
        var person = Person("p");
        var field = RecordChoices.Fields(person).Single();

        var error = Assert.Throws<McpException>(() => RecordChoices.CheckValue(person, field, value));

        Assert.Contains(message, error.Message);
        Assert.Contains("people[p] firstName", error.Message);
    }

    [Fact]
    public void CheckValue_RefusesTooLongValues_AndControlCharactersInNotes()
    {
        var person = Person("p");
        var name = RecordChoices.Fields(person).Single();
        var note = Make(NoteKind, "notes[0]", "n", """{ "text": { "string": "x" } }""");
        var text = RecordChoices.Fields(note).Single();

        var tooLong = Assert.Throws<McpException>(() =>
            RecordChoices.CheckValue(person, name, new string('a', RecordChoices.MaxValueLength + 1)));
        var control = Assert.Throws<McpException>(() => RecordChoices.CheckValue(note, text, "a\u0000b"));

        Assert.Contains($"{RecordChoices.MaxValueLength + 1} characters, and it takes up to 500", tooLong.Message);
        Assert.Contains("only line breaks and tabs are allowed", control.Message);
        Assert.Equal(new string('a', 500), RecordChoices.CheckValue(person, name, new string('a', 500)));
    }

    [Fact]
    public void CheckEdits_ReturnsTheCheckedValues()
    {
        var entries = new[] { Person("p"), Make(CitationKind, "citations[0]", "c", """{ "page": "f. 1" }""") };

        var checkedEdits = RecordChoices.CheckEdits(entries, new HashSet<int>(),
            [new CardEdit { Record = 1, Field = " page ", Value = " f. 2 " }, new CardEdit { Record = 0, Field = "firstName", Value = "Ioann" }]).ToList();

        Assert.Equal([(1, "page", "f. 2"), (0, "firstName", "Ioann")],
            checkedEdits.Select(e => (e.Record, e.Field.Id, e.Value)));
    }

    [Theory]
    [InlineData(5, "firstName", "the card has records 0 to 1")]
    [InlineData(-1, "firstName", "the card has records 0 to 1")]
    [InlineData(1, "page", "which skip leaves out")]
    [InlineData(0, "surnames.0", "which the card does not offer; it offers firstName")]
    public void CheckEdits_RefusesEditsTheCardDoesNotOffer(int record, string field, string message)
    {
        var entries = new[] { Person("p"), Make(CitationKind, "citations[0]", "c", """{ "page": "f. 1" }""") };

        var error = Assert.Throws<McpException>(() => RecordChoices.CheckEdits(entries, new HashSet<int> { 1 },
            [new CardEdit { Record = record, Field = field, Value = "x" }]).ToList());

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void CheckEdits_RefusesAFieldlessRecord_ATwiceEditedField_AndAnEmptyItem()
    {
        var entries = new[] { Person("p"), Make(FamilyKind, "families[0]", "f", """{ "father_handle": "p" }""") };

        var fieldless = Assert.Throws<McpException>(() => RecordChoices.CheckEdits(entries, new HashSet<int>(),
            [new CardEdit { Record = 1, Field = "name", Value = "x" }]).ToList());
        var twice = Assert.Throws<McpException>(() => RecordChoices.CheckEdits(entries, new HashSet<int>(),
            [new CardEdit { Record = 0, Field = "firstName", Value = "a" }, new CardEdit { Record = 0, Field = "firstName", Value = "b" }]).ToList());
        var empty = Assert.Throws<McpException>(() => RecordChoices.CheckEdits(entries, new HashSet<int>(), [null]).ToList());

        Assert.Contains("offers no field of it to correct", fieldless.Message);
        Assert.Contains("twice; give it once", twice.Message);
        Assert.Contains("empty item", empty.Message);
    }
}
