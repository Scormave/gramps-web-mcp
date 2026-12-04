using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleChildRefListTests
{
    private static FlexibleChildRefList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleChildRefList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void Single_Handle_Defaults_Birth()
    {
        var v = Deserialize("\"h1\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Birth", v.Items[0].FatherRelType);
        Assert.Equal("Birth", v.Items[0].MotherRelType);
    }

    [Fact]
    public void Handle_With_Relation_Parses()
    {
        var v = Deserialize("\"h1::Adopted\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Adopted", v.Items[0].FatherRelType);
        Assert.Equal("Adopted", v.Items[0].MotherRelType);
    }

    [Fact]
    public void Delimited_String_Parses_Multiple()
    {
        var v = Deserialize("\"h1::Birth, h2::Stepchild\"");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Birth", v.Items[0].FatherRelType);
        Assert.Equal("h2", v.Items[1].Ref);
        Assert.Equal("Stepchild", v.Items[1].FatherRelType);
        Assert.Equal("Stepchild", v.Items[1].MotherRelType);
    }

    [Fact]
    public void Json_String_Array_Parses()
    {
        var v = Deserialize("""["h1","h2::Adopted"]""");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Birth", v.Items[0].FatherRelType);
        Assert.Equal("h2", v.Items[1].Ref);
        Assert.Equal("Adopted", v.Items[1].FatherRelType);
        Assert.Equal("Adopted", v.Items[1].MotherRelType);
    }

    [Fact]
    public void Json_Object_Array_Parses()
    {
        var v = Deserialize("""[{"ref":"h1","frel":"Birth","mrel":"Birth"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Birth", v.Items[0].FatherRelType);
        Assert.Equal("Birth", v.Items[0].MotherRelType);
    }

    [Fact]
    public void Json_Object_Array_CamelCase_FatherRel()
    {
        var v = Deserialize("""[{"ref":"h1","fatherRel":"Adopted"}]""");
        Assert.NotNull(v);
        Assert.Equal("Adopted", v!.Items[0].FatherRelType);
        Assert.Null(v.Items[0].MotherRelType);
    }

    [Theory]
    [InlineData("""[{"ref":"h1","tag_list":["t1"]}]""", "tag_list", 1, false)]
    [InlineData("""["h0", {"ref":"h1","tagList":[]}]""", "tagList", 2, false)]
    [InlineData("""[{"ref":"h1","tag_list":["t1"]}]""", "tag_list", 1, true)]
    public void Tags_On_A_Child_Link_Are_Refused(string json, string field, int position, bool asString)
    {
        // asString: the array arrives as a JSON string, as some clients send it.
        var input = asString ? JsonSerializer.Serialize(json) : json;
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(input));
        Assert.StartsWith($"Field \"{field}\" in child reference {position}: a child's link to a family has no tags",
            ex.Message);
    }

    [Theory]
    [InlineData("""[{"ref":"h1","frel":"Birth","relation":"Adopted"}]""", "Unknown field \"relation\" in child reference 1.", false)]
    [InlineData("""[{"ref":"h1","date":"1900","place":"p1"}]""", "Unknown fields \"date\", \"place\" in child reference 1.", false)]
    [InlineData("""["h0", {"ref":"h1","type":"Birth"}]""", "Unknown field \"type\" in child reference 2.", true)]
    public void Unknown_Fields_Are_Refused_With_The_Accepted_Ones(string json, string start, bool asString)
    {
        var input = asString ? JsonSerializer.Serialize(json) : json;
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(input));
        Assert.StartsWith(start, ex.Message);
        Assert.Contains("Accepted fields: ref, frel (fatherRel), mrel (motherRel)", ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""
            [{"_class":"ChildRef","Handle":"h1","FRel":"Adopted","mother_rel":"Birth","Private":true,
              "CitationList":["c1"],"NOTE_LIST":["n1"]}]
            """)!;

        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Adopted", v.Items[0].FatherRelType);
        Assert.Equal("Birth", v.Items[0].MotherRelType);
        Assert.True(v.Items[0].Private);
        Assert.Equal(new[] { "c1" }, v.Items[0].CitationList);
        Assert.Equal(new[] { "n1" }, v.Items[0].NoteList);
    }

    [Fact]
    public void A_Stored_Family_With_An_Unexpected_Child_Ref_Field_Still_Reads()
    {
        // Only tool input is checked: a family read from Gramps Web keeps the fields the tools know.
        var family = JsonSerializer.Deserialize<GrampsFamily>(
            """{"child_ref_list":[{"_class":"ChildRef","ref":"h1","frel":"Birth","mrel":"Birth","extra":1}]}""")!;

        Assert.Equal("h1", family.ChildRefList![0].Ref);
        Assert.Equal("""{"ref":"h1","frel":"Birth","mrel":"Birth"}""", JsonSerializer.Serialize(family.ChildRefList[0]));
    }

    [Fact]
    public void Json_Object_Citations_And_Notes_Read_In_Both_Spellings_And_Write_Empty_Lists_But_Not_Missing_Ones()
    {
        var v = Deserialize("""
            [{"ref":"h1","frel":"Adopted","citationList":["c1"],"noteList":["n1"]},
             {"ref":"h2","citation_list":[],"note_list":["n2"]},
             "h3"]
            """)!;

        Assert.Equal(new[] { "c1" }, v.Items[0].CitationList);
        Assert.Equal(new[] { "n1" }, v.Items[0].NoteList);
        Assert.Equal("""{"ref":"h1","frel":"Adopted","citation_list":["c1"],"note_list":["n1"]}""",
            JsonSerializer.Serialize(v.Items[0]));
        Assert.Equal("""{"ref":"h2","citation_list":[],"note_list":["n2"]}""", JsonSerializer.Serialize(v.Items[1]));
        Assert.Equal("""{"ref":"h3","frel":"Birth","mrel":"Birth"}""", JsonSerializer.Serialize(v.Items[2]));
    }

    [Theory]
    [InlineData("""[{"frel":"Birth"}]""", "Child reference 1 has no \"ref\".")]
    [InlineData("""["h0", 5]""", "Child reference 2 must be a string or an object, not a number.")]
    [InlineData("""[{"ref":"h1","frel":{"string":"Adopted"}}]""", "Field \"frel\" in child reference 1 must be a string, not an object.")]
    [InlineData("""[{"ref":"h1","citation_list":"c1"}]""", "Field \"citation_list\" in child reference 1 must be a JSON array")]
    public void A_Child_Reference_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }
}
