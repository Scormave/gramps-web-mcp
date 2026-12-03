using System.Text.Json;
using GrampsWeb.Mcp.Input;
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

    [Fact]
    public void Json_Object_Array_CamelCase_TagList()
    {
        var v = Deserialize("""[{"ref":"h1","tagList":["t1"]}]""");
        Assert.NotNull(v);
        Assert.Equal(new[] { "t1" }, v!.Items[0].TagList);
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
}
