using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// Gramps Web replaces the whole object on PUT, so every update tool must send back what it was not asked to change,
/// including fields the typed models do not carry (GitHub issue #5).
/// </summary>
public class UpdateToolsPreserveStoredDataTests
{
    [Fact]
    public async Task UpdatePerson_Sends_Back_Everything_It_Was_Not_Asked_To_Change()
    {
        const string stored = """
            {
              "_class": "Person", "handle": "h-person", "gramps_id": "I0100", "gender": 2,
              "primary_name": {
                "_class": "Name", "first_name": "Ivan", "citation_list": ["c-name"], "future_field": 1,
                "surname_list": [{ "_class": "Surname", "surname": "Petrov", "primary": true }]
              },
              "attribute_list": [{
                "_class": "Attribute", "type": { "_class": "AttributeType", "string": "Occupation" }, "value": "Smith",
                "citation_list": ["c-attr"], "note_list": ["n-attr"], "private": true
              }],
              "event_ref_list": [{ "_class": "EventRef", "ref": "e-birth", "role": "Primary", "private": true, "citation_list": ["c-ref"] }],
              "lds_ord_list": [{ "_class": "LdsOrd", "type": 1, "status": 0, "temple": "SLAKE", "citation_list": ["c-lds"] }],
              "media_list": [{ "_class": "MediaRef", "ref": "m-photo", "rect": [10.5, 20, 30.25, 40], "private": true }],
              "future_field": { "kept": true },
              "change": 1700000000,
              "profile": { "name_given": "Ivan" },
              "backlinks": { "family": [] }
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await PersonTools.UpdatePerson("h-person", gender: "male", client: CreateClient(handler));

        var expected = Parse(stored);
        expected.Remove("profile");
        expected.Remove("backlinks");
        expected["gender"] = JsonNode.Parse("1");
        AssertJsonEqual(expected, handler.Body);
        Assert.Equal("/api/people/h-person", handler.PutPath);
    }

    [Fact]
    public async Task UpdatePerson_Replace_Keeps_Metadata_Of_Links_It_Keeps_And_Matches_Duplicates_In_Order()
    {
        const string stored = """
            {
              "handle": "h-person", "gramps_id": "I0100",
              "event_ref_list": [
                { "_class": "EventRef", "ref": "e1", "role": "Primary", "private": true, "citation_list": ["c1"] },
                { "_class": "EventRef", "ref": "e1", "role": "Witness", "note_list": ["n1"] },
                { "_class": "EventRef", "ref": "e2", "role": "Primary" }
              ]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await PersonTools.UpdatePerson("h-person",
            eventRefs: Deserialize<FlexibleEventRefList>("""["e1::Primary", "e1::Witness", "e3"]"""),
            client: CreateClient(handler), linkMode: "replace");

        var refs = handler.Body!["event_ref_list"]!.AsArray();
        Assert.Equal(3, refs.Count);
        AssertJsonEqual(Parse("""{ "_class": "EventRef", "ref": "e1", "role": "Primary", "private": true, "citation_list": ["c1"] }"""), refs[0]);
        AssertJsonEqual(Parse("""{ "_class": "EventRef", "ref": "e1", "role": "Witness", "note_list": ["n1"] }"""), refs[1]);
        Assert.Equal("e3", refs[2]!["ref"]!.GetValue<string>());
        Assert.Equal("Primary", refs[2]!["role"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("add", new[] { "m-photo", "m-scan", "m-new" })]
    [InlineData("remove", new[] { "m-photo" })]
    public async Task UpdatePerson_Add_And_Remove_Leave_Other_Stored_Links_Untouched(string mode, string[] expectedRefs)
    {
        const string stored = """
            {
              "handle": "h-person", "gramps_id": "I0100",
              "media_list": [
                { "_class": "MediaRef", "ref": "m-photo", "rect": [10.5, 20, 30.25, 40], "private": true, "citation_list": ["c1"] },
                { "_class": "MediaRef", "ref": "m-scan" }
              ]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await PersonTools.UpdatePerson("h-person",
            mediaHandles: new FlexibleMediaLinkList { Items = [new MediaLink(mode == "add" ? "m-new" : "m-scan")] },
            client: CreateClient(handler), linkMode: mode);

        var media = handler.Body!["media_list"]!.AsArray();
        Assert.Equal(expectedRefs, media.Select(m => m!["ref"]!.GetValue<string>()));
        AssertJsonEqual(Parse(stored)["media_list"]![0], media[0]);
    }

    private const string StoredScanLinks = """
        {
          "handle": "h-person", "gramps_id": "I0100",
          "media_list": [
            { "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] },
            { "_class": "MediaRef", "ref": "m-photo", "rect": null }
          ]
        }
        """;

    [Theory]
    [InlineData("""["m-photo", "m-scan"]""", """[{ "_class": "MediaRef", "ref": "m-photo", "rect": null }, { "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] }]""")]
    [InlineData("""[{ "ref": "m-scan", "region": [5, 50, 95, 75] }]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": [5, 50, 95, 75], "private": true, "citation_list": ["c1"] }]""")]
    [InlineData("""[{ "ref": "m-scan", "region": [0, 0, 100, 100] }, "m-new"]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": null, "private": true, "citation_list": ["c1"] }, { "_class": "MediaRef", "ref": "m-new" }]""")]
    public async Task UpdatePerson_Replace_Sets_Or_Keeps_Regions_And_Keeps_Link_Metadata(string mediaHandles, string expected)
    {
        var handler = new StoredObjectHandler(StoredScanLinks);

        await PersonTools.UpdatePerson("h-person", mediaHandles: MediaLinks(mediaHandles), client: CreateClient(handler),
            linkMode: "replace");

        AssertJsonEqual(JsonNode.Parse(expected), handler.Body!["media_list"]);
    }

    [Theory]
    [InlineData("""["m-scan"]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] }, { "_class": "MediaRef", "ref": "m-photo", "rect": null }]""")]
    [InlineData("""[{ "ref": "m-scan", "region": [10, 20, 60, 45] }]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] }, { "_class": "MediaRef", "ref": "m-photo", "rect": null }]""")]
    [InlineData("""[{ "ref": "m-photo", "region": "30,0,70,50" }]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] }, { "_class": "MediaRef", "ref": "m-photo", "rect": [30, 0, 70, 50] }]""")]
    [InlineData("""[{ "ref": "m-scan", "region": [5, 50, 95, 75] }, { "ref": "m-scan", "region": [10, 20, 60, 45] }]""", """[{ "_class": "MediaRef", "ref": "m-scan", "rect": [10, 20, 60, 45], "private": true, "citation_list": ["c1"] }, { "_class": "MediaRef", "ref": "m-photo", "rect": null }, { "_class": "MediaRef", "ref": "m-scan", "rect": [5, 50, 95, 75] }]""")]
    public async Task UpdatePerson_Add_Gives_A_Shown_Media_Its_Region_Or_Shows_Another_Region(string mediaHandles, string expected)
    {
        var handler = new StoredObjectHandler(StoredScanLinks);

        await PersonTools.UpdatePerson("h-person", mediaHandles: MediaLinks(mediaHandles), client: CreateClient(handler), linkMode: "add");

        AssertJsonEqual(JsonNode.Parse(expected), handler.Body!["media_list"]);
    }

    [Fact]
    public async Task UpdatePerson_Rejects_An_Unreadable_Region_Before_Saving()
    {
        var handler = new StoredObjectHandler(StoredScanLinks);

        var ex = await Assert.ThrowsAsync<McpException>(() => PersonTools.UpdatePerson("h-person",
            mediaHandles: MediaLinks("""[{ "ref": "m-scan", "region": [10, 20, 160, 45] }]"""), client: CreateClient(handler), linkMode: "add"));

        Assert.Contains("mediaHandles: m-scan: region edges are percent of the image, 0 to 100; 160 is outside that.", ex.Message);
        Assert.Null(handler.Body);
    }

    private static FlexibleMediaLinkList MediaLinks(string json) => JsonSerializer.Deserialize<FlexibleMediaLinkList>(json)!;

    [Fact]
    public async Task UpdatePerson_Attributes_Keep_Citations_Notes_And_Privacy_Of_Unchanged_Entries()
    {
        const string stored = """
            {
              "handle": "h-person", "gramps_id": "I0100",
              "attribute_list": [
                { "_class": "Attribute", "type": { "_class": "AttributeType", "string": "Occupation" }, "value": "Smith",
                  "citation_list": ["c1"], "note_list": ["n1"], "private": true },
                { "_class": "Attribute", "type": "Nickname", "value": "Vanya", "citation_list": ["c2"] }
              ]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await PersonTools.UpdatePerson("h-person",
            attributes: Deserialize<FlexibleAttributeList>("""[{ "type": "Occupation", "value": "Smith" }, { "type": "Caste", "value": "Peasant" }]"""),
            client: CreateClient(handler));

        var attributes = handler.Body!["attribute_list"]!.AsArray();
        Assert.Equal(2, attributes.Count);
        AssertJsonEqual(Parse(stored)["attribute_list"]![0], attributes[0]);
        AssertJsonEqual(Parse("""{ "type": "Caste", "value": "Peasant" }"""), attributes[1]);
    }

    [Fact]
    public async Task UpdateFamily_Keeps_Child_Ref_Citations_Notes_And_Privacy()
    {
        const string stored = """
            {
              "_class": "Family", "handle": "h-family", "gramps_id": "F0100", "father_handle": "i-father", "type": "Married",
              "child_ref_list": [{
                "_class": "ChildRef", "ref": "i-child", "frel": "Birth", "mrel": "Birth",
                "citation_list": ["c1"], "note_list": ["n1"], "private": true
              }],
              "event_ref_list": [{ "_class": "EventRef", "ref": "e-marriage", "role": "Family", "private": true }],
              "lds_ord_list": [{ "_class": "LdsOrd", "type": 4, "status": 0 }]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await FamilyTools.UpdateFamily("h-family",
            childRefs: Deserialize<FlexibleChildRefList>("""["i-child", "i-second"]"""),
            client: CreateClient(handler));

        var expected = Parse(stored);
        expected["child_ref_list"]!.AsArray().Add(Parse("""{ "ref": "i-second", "frel": "Birth", "mrel": "Birth" }"""));
        AssertJsonEqual(expected, handler.Body);
    }

    private const string StoredFamilyWithCitedChild = """
        {
          "_class": "Family", "handle": "h-family", "gramps_id": "F0100",
          "child_ref_list": [
            { "_class": "ChildRef", "ref": "i-adopted", "frel": "Adopted", "mrel": "Birth",
              "citation_list": ["c-old"], "note_list": ["n-old"] },
            { "_class": "ChildRef", "ref": "i-second", "frel": "Birth", "mrel": "Birth" }
          ]
        }
        """;

    [Fact]
    public async Task UpdateFamily_Add_Cites_Stored_And_New_Child_Links_And_Keeps_Unsent_Fields()
    {
        var handler = new StoredObjectHandler(StoredFamilyWithCitedChild);

        await FamilyTools.UpdateFamily("h-family",
            childRefs: Deserialize<FlexibleChildRefList>("""
                [{ "ref": "i-adopted", "frel": "Birth", "citation_list": ["c-old", "c-new"], "note_list": ["n-new"] },
                 { "ref": "i-third", "frel": "Adopted", "mrel": "Adopted", "citationList": ["c-third"] }]
                """),
            client: CreateClient(handler), linkMode: "add");

        // Add mode updates a stored link with the fields it sends: frel changes, mrel stays.
        AssertJsonEqual(JsonNode.Parse("""
            [{ "_class": "ChildRef", "ref": "i-adopted", "frel": "Birth", "mrel": "Birth",
               "citation_list": ["c-old", "c-new"], "note_list": ["n-old", "n-new"] },
             { "_class": "ChildRef", "ref": "i-second", "frel": "Birth", "mrel": "Birth" },
             { "ref": "i-third", "frel": "Adopted", "mrel": "Adopted", "citation_list": ["c-third"] }]
            """), handler.Body!["child_ref_list"]);
    }

    [Theory]
    [InlineData("""{ "ref": "i-adopted", "frel": "Adopted" }""", """["c-old"]""", """["n-old"]""")]
    [InlineData("""{ "ref": "i-adopted", "frel": "Adopted", "citation_list": [] }""", "[]", """["n-old"]""")]
    [InlineData("""{ "ref": "i-adopted", "frel": "Adopted", "citationList": ["c-new"], "noteList": [] }""", """["c-new"]""", "[]")]
    public async Task UpdateFamily_Replace_Keeps_Child_Link_Citations_And_Notes_Unless_The_Link_Sends_Its_Own(
        string child, string citations, string notes)
    {
        var handler = new StoredObjectHandler(StoredFamilyWithCitedChild);

        await FamilyTools.UpdateFamily("h-family",
            childRefs: Deserialize<FlexibleChildRefList>($"""[{child}, "i-second"]"""),
            client: CreateClient(handler), linkMode: "replace");

        var link = handler.Body!["child_ref_list"]![0]!;
        Assert.Equal("Birth", link["mrel"]!.GetValue<string>());
        AssertJsonEqual(JsonNode.Parse(citations), link["citation_list"]);
        AssertJsonEqual(JsonNode.Parse(notes), link["note_list"]);
    }

    private const string StoredPersonWithCitedWitness = """
        {
          "_class": "Person", "handle": "h-person", "gramps_id": "I0100",
          "event_ref_list": [
            { "_class": "EventRef", "ref": "e-wedding", "role": "Witness",
              "citation_list": ["c-old"], "note_list": ["n-old"], "private": true },
            { "_class": "EventRef", "ref": "e-birth", "role": "Primary" }
          ],
          "birth_ref_index": 1, "death_ref_index": -1
        }
        """;

    [Fact]
    public async Task UpdatePerson_Add_Cites_Stored_And_New_Event_Links_And_Keeps_The_Rest()
    {
        var handler = new StoredObjectHandler(StoredPersonWithCitedWitness);

        await PersonTools.UpdatePerson("h-person",
            eventRefs: Deserialize<FlexibleEventRefList>("""
                [{ "ref": "e-wedding", "role": "Witness", "citation_list": ["c-old", "c-new"], "note_list": ["n-new"] },
                 { "ref": "e-baptism", "role": "Godparent", "citationList": ["c-third"] }]
                """),
            client: CreateClient(handler), linkMode: "add");

        var refs = handler.Body!["event_ref_list"]!.AsArray();
        Assert.Equal(3, refs.Count);
        AssertJsonEqual(Parse("""
            { "_class": "EventRef", "ref": "e-wedding", "role": "Witness",
              "citation_list": ["c-old", "c-new"], "note_list": ["n-old", "n-new"], "private": true }
            """), refs[0]);
        AssertJsonEqual(Parse("""{ "_class": "EventRef", "ref": "e-birth", "role": "Primary" }"""), refs[1]);
        Assert.Equal("e-baptism", refs[2]!["ref"]!.GetValue<string>());
        Assert.Equal("Godparent", refs[2]!["role"]!.GetValue<string>());
        AssertJsonEqual(JsonNode.Parse("""["c-third"]"""), refs[2]!["citation_list"]);
    }

    [Theory]
    [InlineData("""{ "ref": "e-wedding", "role": "Witness" }""", """["c-old"]""", """["n-old"]""")]
    [InlineData("""{ "ref": "e-wedding", "role": "Witness", "citation_list": [] }""", "[]", """["n-old"]""")]
    [InlineData("""{ "ref": "e-wedding", "role": "Witness", "citationList": ["c-new"], "noteList": [] }""", """["c-new"]""", "[]")]
    public async Task UpdatePerson_Replace_Keeps_Event_Link_Citations_And_Notes_Unless_The_Link_Sends_Its_Own(
        string link, string citations, string notes)
    {
        var handler = new StoredObjectHandler(StoredPersonWithCitedWitness);

        await PersonTools.UpdatePerson("h-person",
            eventRefs: Deserialize<FlexibleEventRefList>($"""[{link}, "e-birth"]"""),
            client: CreateClient(handler), linkMode: "replace");

        var stored = handler.Body!["event_ref_list"]![0]!;
        Assert.True(stored["private"]!.GetValue<bool>());
        AssertJsonEqual(JsonNode.Parse(citations), stored["citation_list"]);
        AssertJsonEqual(JsonNode.Parse(notes), stored["note_list"]);
    }

    [Fact]
    public async Task UpdateFamily_Add_Cites_A_Stored_Event_Link()
    {
        var handler = new StoredObjectHandler("""
            {
              "_class": "Family", "handle": "h-family", "gramps_id": "F0100",
              "event_ref_list": [{ "_class": "EventRef", "ref": "e-marriage", "role": "Family", "note_list": ["n-old"] }]
            }
            """);

        await FamilyTools.UpdateFamily("h-family",
            eventRefs: Deserialize<FlexibleEventRefList>("""[{ "ref": "e-marriage", "citation_list": ["c-banns"] }]"""),
            client: CreateClient(handler), linkMode: "add");

        AssertJsonEqual(JsonNode.Parse("""
            [{ "_class": "EventRef", "ref": "e-marriage", "role": "Family", "note_list": ["n-old"], "citation_list": ["c-banns"] }]
            """), handler.Body!["event_ref_list"]);
    }

    [Fact]
    public async Task UpdateNote_Same_Text_Keeps_Styling_And_Links()
    {
        var handler = new StoredObjectHandler(StoredNote);

        await NoteTools.UpdateNote("h-note", text: "See the 1858 census", tagHandles: new FlexibleHandleList { Handles = ["t2"] },
            client: CreateClient(handler), linkMode: "add");

        var expected = Parse(StoredNote);
        expected["tag_list"]!.AsArray().Add("t2");
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateNote_New_Text_Replaces_The_Styled_Text_And_Keeps_The_Rest()
    {
        var handler = new StoredObjectHandler(StoredNote);

        await NoteTools.UpdateNote("h-note", text: "See the 1858 revision list", client: CreateClient(handler));

        var text = handler.Body!["text"]!;
        Assert.Equal("See the 1858 revision list", text["string"]!.GetValue<string>());
        Assert.Empty(text["tags"]!.AsArray());
        var expected = Parse(StoredNote);
        expected["text"] = text.DeepClone();
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateNote_AppendText_Adds_A_Line_And_Keeps_Styling_And_Links()
    {
        var handler = new StoredObjectHandler(StoredNote);

        await NoteTools.UpdateNote("h-note", appendText: "Also the 1850 revision", client: CreateClient(handler));

        var expected = Parse(StoredNote);
        expected["text"]!["string"] = "See the 1858 census\nAlso the 1850 revision";
        AssertJsonEqual(expected, handler.Body);
    }

    [Theory]
    [InlineData("Item 1.\n", "Item 2.", "Item 1.\nItem 2.")]
    [InlineData("Item 1.", "\nItem 2.", "Item 1.\n\nItem 2.")]
    [InlineData("", "Item 1.", "Item 1.")]
    public async Task UpdateNote_AppendText_Adds_A_Line_Break_Only_When_Needed(string stored, string appended, string expected)
    {
        var note = Parse(StoredNote);
        note["text"]!["string"] = stored;
        note["text"]!["tags"] = new JsonArray();
        var handler = new StoredObjectHandler(note.ToJsonString());

        await NoteTools.UpdateNote("h-note", appendText: appended, client: CreateClient(handler));

        Assert.Equal(expected, handler.Body!["text"]!["string"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("New body", "More", "cannot be combined")]
    [InlineData(null, " \n", "appendText is empty")]
    public async Task UpdateNote_AppendText_Rejects_Text_Too_Or_Blank_Before_Any_Request(string? text, string appended, string message)
    {
        var handler = new StoredObjectHandler(StoredNote);

        var ex = await Assert.ThrowsAsync<McpException>(
            () => NoteTools.UpdateNote("h-note", text: text, appendText: appended, client: CreateClient(handler)));

        Assert.Contains(message, ex.Message);
        Assert.Null(handler.PutPath);
    }

    [Fact]
    public async Task UpdateNote_ReplaceText_Changes_One_Fragment_And_Moves_Styling_And_Links_With_It()
    {
        var handler = new StoredObjectHandler(StoredNote);

        await NoteTools.UpdateNote("h-note", replaceText: "See", withText: "Look at", client: CreateClient(handler));

        var expected = Parse(StoredNote);
        expected["text"]!["string"] = "Look at the 1858 census";
        expected["text"]!["tags"]![0]!["ranges"] = JsonNode.Parse("[[8, 23]]");
        expected["text"]!["tags"]![1]!["ranges"] = JsonNode.Parse("[[0, 7]]");
        AssertJsonEqual(expected, handler.Body);
    }

    [Theory]
    [InlineData("XY", "abcXYghij", "[[0, 3], [5, 9], [2, 6], [1, 3], [5, 7], [3, 5]]")]
    [InlineData("", "abcghij", "[[0, 3], [3, 7], [2, 4], [1, 3], [3, 5]]")]
    public async Task UpdateNote_ReplaceText_Moves_Each_Kind_Of_Range_And_Drops_What_Was_Inside(string with, string expectedText, string expectedRanges)
    {
        // Ranges before, after, around, running into, running out of, equal to and inside the replaced "def".
        var note = Parse(StoredNote);
        note["text"] = JsonNode.Parse("""
            {
              "_class": "StyledText", "string": "abcdefghij",
              "tags": [{ "_class": "StyledTextTag", "name": "Bold", "value": null,
                         "ranges": [[0, 3], [6, 10], [2, 7], [1, 4], [5, 8], [3, 6], [4, 5]] },
                       { "_class": "StyledTextTag", "name": "Italic", "value": null, "ranges": [[4, 5]] }]
            }
            """);
        var handler = new StoredObjectHandler(note.ToJsonString());

        await NoteTools.UpdateNote("h-note", replaceText: "def", withText: with, client: CreateClient(handler));

        var text = handler.Body!["text"]!;
        Assert.Equal(expectedText, text["string"]!.GetValue<string>());
        var tags = text["tags"]!.AsArray();
        Assert.Equal("Bold", Assert.Single(tags)!["name"]!.GetValue<string>());
        AssertJsonEqual(JsonNode.Parse(expectedRanges), tags[0]!["ranges"]);
    }

    [Fact]
    public async Task UpdateNote_ReplaceText_Counts_Range_Positions_In_Code_Points_Like_Gramps()
    {
        var note = Parse(StoredNote);
        note["text"] = JsonNode.Parse("""
            { "_class": "StyledText", "string": "😀abc",
              "tags": [{ "_class": "StyledTextTag", "name": "Bold", "value": null, "ranges": [[3, 4]] }] }
            """);
        var handler = new StoredObjectHandler(note.ToJsonString());

        await NoteTools.UpdateNote("h-note", replaceText: "c", withText: "cde", client: CreateClient(handler));

        Assert.Equal("😀abcde", handler.Body!["text"]!["string"]!.GetValue<string>());
        AssertJsonEqual(JsonNode.Parse("[[3, 6]]"), handler.Body!["text"]!["tags"]![0]!["ranges"]);
    }

    [Fact]
    public async Task UpdateNote_ReplaceText_Then_AppendText_In_One_Call()
    {
        var handler = new StoredObjectHandler(StoredNote);

        await NoteTools.UpdateNote("h-note", replaceText: "1858", withText: "1850", appendText: "Also the 1858 census",
            client: CreateClient(handler));

        Assert.Equal("See the 1850 census\nAlso the 1858 census", handler.Body!["text"]!["string"]!.GetValue<string>());
        AssertJsonEqual(Parse(StoredNote)["text"]!["tags"], handler.Body!["text"]!["tags"]);
    }

    [Theory]
    [InlineData("New body", "See", "Look", "cannot be combined")]
    [InlineData(null, "", "x", "replaceText is empty")]
    [InlineData(null, "See", null, "withText is missing")]
    [InlineData(null, null, "x", "withText needs replaceText")]
    [InlineData(null, "1858 Census", "x", "was not found")]
    [InlineData(null, "e", "x", "occurs 4 times")]
    public async Task UpdateNote_ReplaceText_Rejects_A_Bad_Or_Ambiguous_Fragment_Without_Saving(
        string? text, string? replace, string? with, string message)
    {
        var handler = new StoredObjectHandler(StoredNote);

        var ex = await Assert.ThrowsAsync<McpException>(
            () => NoteTools.UpdateNote("h-note", text: text, replaceText: replace, withText: with, client: CreateClient(handler)));

        Assert.Contains(message, ex.Message);
        Assert.Null(handler.PutPath);
    }

    [Fact]
    public async Task UpdateEvent_Empty_Date_Removes_Only_The_Date()
    {
        const string stored = """
            {
              "_class": "Event", "handle": "h-event", "gramps_id": "E0100", "type": "Birth", "place": "p1", "description": "d",
              "date": { "_class": "Date", "modifier": 0, "quality": 0, "dateval": [1, 2, 1858, false], "sortval": 2399000 },
              "attribute_list": [{ "_class": "Attribute", "type": "Age", "value": "30", "citation_list": ["c1"], "private": true }],
              "citation_list": ["c2"], "media_list": [{ "_class": "MediaRef", "ref": "m1", "rect": [1, 2, 3, 4] }]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await EventTools.UpdateEvent("h-event", date: "", client: CreateClient(handler));

        var expected = Parse(stored);
        expected.Remove("date");
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateCitation_Without_Confidence_Keeps_The_Stored_Confidence()
    {
        const string stored = """
            {
              "_class": "Citation", "handle": "h-citation", "gramps_id": "C0100", "source_handle": "s1", "page": "f. 1, l. 2",
              "confidence": 4, "date": { "_class": "Date", "modifier": 0, "dateval": [0, 0, 1858, false], "sortval": 2399000 },
              "attribute_list": [{ "_class": "SrcAttribute", "type": "Page", "value": "2", "private": true }],
              "note_list": ["n1"]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await CitationTools.UpdateCitation("h-citation", page: new FlexibleString { Value = "f. 1, l. 3" }, client: CreateClient(handler));

        var expected = Parse(stored);
        expected["page"] = "f. 1, l. 3";
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateMedia_Keeps_Path_Mime_And_Checksum()
    {
        const string stored = """
            {
              "_class": "Media", "handle": "h-media", "gramps_id": "O0100", "path": "scans/page-1.jpg", "mime": "image/jpeg",
              "checksum": "0123456789abcdef", "desc": "old", "attribute_list": [{ "type": "Page", "value": "1", "note_list": ["n1"] }]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await MediaTools.UpdateMedia("h-media", description: "Page 1", client: CreateClient(handler));

        var expected = Parse(stored);
        expected["desc"] = "Page 1";
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateSource_Keeps_Repository_Ref_Metadata_For_Kept_Repositories()
    {
        const string stored = """
            {
              "_class": "Source", "handle": "h-source", "gramps_id": "S0100", "title": "Metric book",
              "reporef_list": [{ "_class": "RepoRef", "ref": "r1", "call_number": "f. 1, inv. 1, file 1", "media_type": "Book",
                                 "private": true, "note_list": ["n1"] }],
              "attribute_list": [{ "_class": "SrcAttribute", "type": "Language", "value": "ru", "private": true }]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await SourceTools.UpdateSource("h-source",
            repositoryHandles: Deserialize<FlexibleRepositoryRefList>("""["r1", "r2 : file 5"]"""),
            client: CreateClient(handler));

        var expected = Parse(stored);
        expected["reporef_list"]!.AsArray().Add(Parse("""{ "ref": "r2", "call_number": "file 5" }"""));
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdatePlace_Keeps_Urls_Title_Alt_Loc_And_Enclosing_Dates()
    {
        const string stored = """
            {
              "_class": "Place", "handle": "h-place", "gramps_id": "P0100", "title": "Old title", "place_type": "Village",
              "name": { "_class": "PlaceName", "value": "Springfield", "lang": "en",
                        "date": { "_class": "Date", "modifier": 5, "dateval": [0, 0, 1795, false, 0, 0, 1917, false], "sortval": 2376672 } },
              "placeref_list": [{ "_class": "PlaceRef", "ref": "p-parent",
                                  "date": { "_class": "Date", "modifier": 3, "dateval": [0, 0, 1923, false], "sortval": 2423421 } }],
              "urls": [{ "_class": "Url", "path": "https://example.org/springfield", "desc": "", "type": "Web Home" }],
              "alt_loc": [{ "_class": "Location", "street": "", "city": "Springfield", "county": "Old county" }],
              "alt_names": [{ "_class": "PlaceName", "value": "Old Springfield", "lang": "en" }]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await PlaceTools.UpdatePlace("h-place", name: "Springfield Town",
            enclosedBy: Deserialize<FlexiblePlaceRefList>("""["p-parent"]"""), client: CreateClient(handler));

        var expected = Parse(stored);
        expected["name"]!["value"] = "Springfield Town";
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task UpdateRepository_Notes_Change_Keeps_Address_And_Urls()
    {
        const string stored = """
            {
              "_class": "Repository", "handle": "h-repo", "gramps_id": "R0100", "name": "City Archive", "type": "Archive",
              "address_list": [{ "_class": "Address", "street": "Main St 1", "city": "Springfield", "private": true,
                                 "citation_list": ["c1"] }],
              "urls": [{ "_class": "Url", "path": "mailto:archive@example.org", "desc": "", "type": "E-mail" }],
              "note_list": ["n1"]
            }
            """;
        var handler = new StoredObjectHandler(stored);

        await RepositoryTools.UpdateRepository("h-repo", noteHandles: new FlexibleHandleList { Handles = ["n2"] },
            client: CreateClient(handler), linkMode: "add");

        var expected = Parse(stored);
        expected["note_list"]!.AsArray().Add("n2");
        AssertJsonEqual(expected, handler.Body);
    }

    [Fact]
    public async Task Update_Refuses_A_Stored_Object_That_Is_Not_An_Object()
    {
        var handler = new StoredObjectHandler("[]");

        await Assert.ThrowsAsync<McpException>(() => EventTools.UpdateEvent("h-event", description: "d", client: CreateClient(handler)));

        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task Update_Reports412_WithoutRetryingThePut()
    {
        var handler = new StoredObjectHandler(StoredNote)
        {
            ETag = "\"original\"",
            PutStatus = HttpStatusCode.PreconditionFailed
        };

        var error = await Assert.ThrowsAsync<McpException>(() =>
            NoteTools.UpdateNote("h-note", appendText: "My edit", client: CreateClient(handler)));

        Assert.Contains("HTTP 412", error.Message);
        Assert.Contains("get_records", error.Message);
        Assert.Equal(["\"original\""], handler.PutConditions);
    }

    [Theory]
    [InlineData("\"5f1d3c:gzip\"", "\"5f1d3c\"")]
    [InlineData("\"5f1d3c:br\"", "\"5f1d3c\"")]
    [InlineData("\"5f1d3c-gzip\"", "\"5f1d3c\"")]
    [InlineData("\"5f1d3c\"", "\"5f1d3c\"")]
    public async Task Update_SendsTheTagWithoutTheContentCodingOfACompressedRead(string etag, string ifMatch)
    {
        var handler = new StoredObjectHandler(StoredNote) { ETag = etag };

        await NoteTools.UpdateNote("h-note", appendText: "My edit", client: CreateClient(handler));

        Assert.Equal([ifMatch], handler.PutConditions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"original\"")]
    public async Task Update_WithoutAStrongETag_RechecksTheOriginalRecord(string? etag)
    {
        var handler = new StoredObjectHandler(StoredNote) { ETag = etag };
        var client = CreateClient(handler);
        var patch = await GrampsObjectPatch.LoadAsync(client, "/api/notes/h-note");
        Assert.NotNull(patch);
        patch.Set("private", true);
        handler.Stored = StoredNote.Replace("1858", "1859");

        var conflict = await Assert.ThrowsAsync<GrampsApiException>(() => patch.SaveAsync(client));

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("get_records", conflict.Message);
        Assert.Null(handler.Body);
    }

    private const string StoredNote = """
        {
          "_class": "Note", "handle": "h-note", "gramps_id": "N0100", "type": "General", "format": 0, "tag_list": ["t1"],
          "text": {
            "_class": "StyledText", "string": "See the 1858 census",
            "tags": [{ "_class": "StyledTextTag", "name": { "_class": "StyledTextTagType", "string": "Link" },
                       "value": "gramps://Person/handle/h-person", "ranges": [[4, 19]] },
                     { "_class": "StyledTextTag", "name": { "_class": "StyledTextTagType", "string": "Bold" },
                       "value": null, "ranges": [[0, 3]] }]
          }
        }
        """;

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json)!;

    private static void AssertJsonEqual(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected:\n{expected}\nActual:\n{actual}");

    private static GrampsApiClient CreateClient(HttpMessageHandler handler)
    {
        var config = new GrampsConfig("https://update-preserve.test", "user", "pass", "tree");
        var http = new HttpClient(handler);
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        return new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);
    }

    /// <summary>Serves one record and captures the PUT body and its precondition.</summary>
    private sealed class StoredObjectHandler(string stored) : HttpMessageHandler
    {
        public string Stored { get; set; } = stored;
        public string? ETag { get; init; }
        public HttpStatusCode PutStatus { get; init; } = HttpStatusCode.OK;
        public List<string?> PutConditions { get; } = [];
        public JsonNode? Body { get; private set; }

        public string? PutPath { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string json;
            if (request.RequestUri!.AbsolutePath.StartsWith("/api/token/"))
                json = """{"access_token":"token","refresh_token":"refresh","expires_in":900}""";
            else if (request.RequestUri.AbsolutePath == "/api/metadata/")
                json = """{"gramps_webapi":{"version":"3.26.0"}}""";
            else if (request.Method == HttpMethod.Get)
                json = Stored;
            else
            {
                Assert.Equal(HttpMethod.Put, request.Method);
                PutConditions.Add(request.Headers.IfMatch.SingleOrDefault()?.ToString());
                PutPath = request.RequestUri.AbsolutePath;
                Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                json = "{}";
            }

            var status = request.Method == HttpMethod.Put ? PutStatus : HttpStatusCode.OK;
            var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (request.Method == HttpMethod.Get && ETag is not null)
                response.Headers.ETag = EntityTagHeaderValue.Parse(ETag);
            return response;
        }
    }
}
