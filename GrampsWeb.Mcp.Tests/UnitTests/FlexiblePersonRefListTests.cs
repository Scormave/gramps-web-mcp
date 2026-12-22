using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexiblePersonRefListTests
{
    private static FlexiblePersonRefList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexiblePersonRefList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void String_Double_Colon()
    {
        var v = Deserialize("\"abc123def:: Godfather\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("abc123def", v.Items[0].Ref);
        Assert.Equal("Godfather", v.Items[0].Relationship);
    }

    [Fact]
    public void Relationship_With_Spaces_And_Words()
    {
        var v = Deserialize("\"H:: Best friend of the family\"");
        Assert.Equal("Best friend of the family", v!.Items[0].Relationship);
    }

    [Fact]
    public void Json_Objects()
    {
        var v = Deserialize("""[{"ref":"r1","rel":"Witness"}]""");
        Assert.Equal("r1", v!.Items[0].Ref);
        Assert.Equal("Witness", v.Items[0].Relationship);
    }

    [Fact]
    public void Json_Objects_Relationship_Alias()
    {
        var v = Deserialize("""[{"ref":"r1","relationship":"Witness"}]""");
        Assert.Equal("r1", v!.Items[0].Ref);
        Assert.Equal("Witness", v.Items[0].Relationship);
    }

    [Fact]
    public void Json_Objects_CamelCase_NoteList()
    {
        var v = Deserialize("""[{"ref":"r1","rel":"Friend","noteList":["n1"]}]""");
        Assert.Equal(new[] { "n1" }, v!.Items[0].NoteList);
    }

    [Fact]
    public void Missing_Double_Colon_Throws()
    {
        Assert.Throws<JsonInputException>(() => Deserialize("\"handle: only single colon\""));
    }

    [Theory]
    [InlineData("""[{"ref":"h1","rel":"Godfather","role":"Witness"}]""", "Unknown field \"role\" in association 1. Accepted fields: ref (handle), rel (relationship),")]
    [InlineData("""[{"rel":"Godfather"}]""", "Association 1 has no \"ref\".")]
    [InlineData("""["h1::Godfather", 2]""", "Association 2 must be a string or an object, not a number.")]
    [InlineData("""[{"ref":"h1","citation_list":[3]}]""", "Entry 1 in field \"citation_list\" of association 1 must be a handle or Gramps ID string, not a number.")]
    [InlineData("""[{"ref":"h1","private":1}]""", "Field \"private\" in association 1 must be true or false, not a number.")]
    public void An_Association_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""[{"_class":"PersonRef","Handle":"h1","Relationship":"Godfather","CitationList":["c1"],"Private":false}]""")!;

        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal("Godfather", v.Items[0].Relationship);
        Assert.Equal(new[] { "c1" }, v.Items[0].CitationList);
    }
}
