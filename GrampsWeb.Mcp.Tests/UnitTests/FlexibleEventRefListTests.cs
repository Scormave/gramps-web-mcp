using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleEventRefListTests
{
    private static FlexibleEventRefList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleEventRefList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void Single_Handle_String_Is_A_Bare_Handle()
    {
        var v = Deserialize("\"h1\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Null(v.Items[0].Role);
        Assert.True(v.Items[0].BareHandle);
    }

    [Fact]
    public void Handle_With_Empty_Role_Is_A_Bare_Handle()
    {
        var v = Deserialize("\"h1::\"");
        Assert.NotNull(v);
        Assert.Null(Assert.Single(v!.Items).Role);
        Assert.True(v.Items[0].BareHandle);
    }

    [Fact]
    public void Handle_With_Role_Parses()
    {
        var v = Deserialize("\"h1::Witness\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Witness", v.Items[0].Role);
    }

    [Fact]
    public void Delimited_String_Parses_Multiple()
    {
        var v = Deserialize("\"h1::Primary, h2::Witness\"");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Primary", v.Items[0].Role);
        Assert.Equal("h2", v.Items[1].Ref);
        Assert.Equal("Witness", v.Items[1].Role);
    }

    [Fact]
    public void Json_String_Array_Parses()
    {
        var v = Deserialize("""["h1","h2::Witness"]""");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Null(v.Items[0].Role);
        Assert.True(v.Items[0].BareHandle);
        Assert.Equal("h2", v.Items[1].Ref);
        Assert.Equal("Witness", v.Items[1].Role);
        Assert.False(v.Items[1].BareHandle);
    }

    [Fact]
    public void Json_Object_Array_Parses()
    {
        var v = Deserialize("""[{"ref":"h1","role":"Primary"},{"ref":"h2","role":"Witness"}]""");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Primary", v.Items[0].Role);
        Assert.Equal("h2", v.Items[1].Ref);
        Assert.Equal("Witness", v.Items[1].Role);
    }

    [Fact]
    public void Json_Object_Without_Role_Is_Not_A_Bare_Handle()
    {
        var v = Deserialize("""[{"ref":"h1"}]""");
        Assert.NotNull(v);
        Assert.Null(Assert.Single(v!.Items).Role);
        Assert.False(v.Items[0].BareHandle);
    }

    [Fact]
    public void Json_Object_Array_CamelCase_NoteList()
    {
        var v = Deserialize("""[{"ref":"h1","noteList":["n1"]}]""");
        Assert.NotNull(v);
        Assert.Equal(new[] { "n1" }, v!.Items[0].NoteList);
    }

    [Theory]
    [InlineData("""[{"ref":"h1","role":"Witness","citation_list":["c1"],"note_list":["n1"]}]""")]
    [InlineData("""[{"ref":"h1","role":"Witness","citationList":["c1"],"noteList":["n1"]}]""")]
    public void Json_Object_Reads_Citations_And_Notes_Of_The_Link(string json)
    {
        var link = Assert.Single(Deserialize(json)!.Items);
        Assert.Equal(["c1"], link.CitationList!);
        Assert.Equal(["n1"], link.NoteList!);
    }

    [Fact]
    public void An_Empty_Citation_Or_Note_List_Stays_Empty_And_A_Missing_One_Stays_Null()
    {
        var link = Assert.Single(Deserialize("""[{"ref":"h1","citation_list":[]}]""")!.Items);
        Assert.Equal([], link.CitationList!);
        Assert.Null(link.NoteList);
    }

    [Fact]
    public void Writes_An_Empty_Citation_Or_Note_List_And_Leaves_Out_A_Missing_One()
    {
        var link = Assert.Single(Deserialize("""[{"ref":"h1","role":"Witness","citation_list":[]}]""")!.Items);

        var json = JsonSerializer.Serialize(link);

        Assert.Contains("\"citation_list\":[]", json);
        Assert.DoesNotContain("note_list", json);
    }

    [Fact]
    public void A_Stored_Event_Link_Keeps_Its_Citations_And_Notes_Through_The_Model()
    {
        var link = JsonSerializer.Deserialize<GrampsEventRef>(
            """{"ref":"h1","role":"Witness","citation_list":["c1"],"note_list":["n1"]}""")!;

        Assert.Equal(["c1"], link.CitationList!);
        Assert.Equal(
            """{"ref":"h1","role":"Witness","citation_list":["c1"],"note_list":["n1"]}""",
            JsonSerializer.Serialize(link));
    }

    [Fact]
    public void Empty_String_Yields_Null()
    {
        Assert.Null(Deserialize("\"   \""));
    }

    [Theory]
    [InlineData("""[{"ref":"e1","rol":"Primary"}]""", "Unknown field \"rol\" in event link 1. Accepted fields: ref (handle), role,")]
    [InlineData("""[{"ref":"e1","citation_list":"c1"}]""", "Field \"citation_list\" in event link 1 must be a JSON array")]
    [InlineData("""[{"role":"Primary"}]""", "Event link 1 has no \"ref\".")]
    [InlineData("""["e1", 3]""", "Event link 2 must be a string or an object, not a number.")]
    [InlineData("""[{"ref":"e1","role":7}]""", "Field \"role\" in event link 1 must be a string, not a number.")]
    [InlineData("""[{"ref":"e1","note_list":"n1"}]""", "Field \"note_list\" in event link 1 must be a JSON array")]
    [InlineData("""[{"ref":"e1","attributes":[{"type":"Age","valeu":"35"}]}]""", "Unknown field \"valeu\" in attribute 1 of event link 1.")]
    public void A_Link_It_Would_Read_Only_In_Part_Is_Refused(string json, string message) => AssertRefused(json, message);

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""
            [{"_class":"EventRef","Handle":"e1","Role":{"_class":"EventRoleType","string":"Witness"},"NoteList":["n1"],
              "Attribute_List":[{"_class":"Attribute","type":"Age","value":"35"}]}]
            """)!;

        Assert.Equal("e1", v.Items[0].Ref);
        Assert.Equal("Witness", v.Items[0].Role);
        Assert.Equal(new[] { "n1" }, v.Items[0].NoteList);
        Assert.Equal("35", Assert.Single(v.Items[0].AttributeList!).Value);
    }

    [Fact]
    public void A_Stored_Event_Link_With_Unexpected_Fields_Still_Reads()
    {
        // Only tool input is checked: an event link read from Gramps Web keeps the fields the tools know.
        var person = JsonSerializer.Deserialize<GrampsPerson>("""
            {"event_ref_list":[{"_class":"EventRef","ref":"e1","role":"Primary","citation_list":["c1"],"extra":1,
              "attribute_list":[{"_class":"Attribute","type":"Age","value":"35","extra":true}]}]}
            """)!;

        Assert.Equal("e1", person.EventRefList![0].Ref);
        Assert.Equal("35", Assert.Single(person.EventRefList[0].AttributeList!).Value);
    }

    private static void AssertRefused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }
}
