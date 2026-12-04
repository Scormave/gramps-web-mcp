using System.Text.Json;
using GrampsWeb.Mcp.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleHandleListTests
{
    private static FlexibleHandleList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleHandleList?>(json);

    [Fact]
    public void Deserializes_JsonArray_OfStrings()
    {
        var v = Deserialize("""["h1","h2"]""");
        Assert.NotNull(v);
        Assert.Equal(new[] { "h1", "h2" }, v!.Handles);
    }

    [Fact]
    public void Deserializes_JsonArray_OfRefObjects()
    {
        var v = Deserialize("""[{"ref":"a1"},{"handle":"b2"}]""");
        Assert.NotNull(v);
        Assert.Equal(new[] { "a1", "b2" }, v!.Handles);
    }

    [Fact]
    public void Deserializes_SinglePlainHandle_AsJsonString()
    {
        var v = Deserialize("\"GNUJQCL9MD64AM56OH\"");
        Assert.NotNull(v);
        Assert.Equal(new[] { "GNUJQCL9MD64AM56OH" }, v!.Handles);
    }

    [Fact]
    public void Deserializes_CommaSeparated_String()
    {
        var v = Deserialize("\"  a , b ; c \"");
        Assert.NotNull(v);
        Assert.Equal(new[] { "a", "b", "c" }, v!.Handles);
    }

    [Fact]
    public void Deserializes_JsonArrayString_AsSingleStringArgument()
    {
        var v = Deserialize("\"[\\\"x\\\",\\\"y\\\"]\"");
        Assert.NotNull(v);
        Assert.Equal(new[] { "x", "y" }, v!.Handles);
    }

    [Fact]
    public void Null_Json_Yields_Null()
    {
        Assert.Null(Deserialize("null"));
    }

    [Fact]
    public void Whitespace_String_Yields_Null()
    {
        Assert.Null(Deserialize("\"   \""));
    }

    [Fact]
    public void Empty_JsonArray_Yields_EmptyHandles()
    {
        var v = Deserialize("[]");
        Assert.NotNull(v);
        Assert.Empty(v!.Handles);
    }

    [Fact]
    public void Serializes_AsJsonArray()
    {
        var json = JsonSerializer.Serialize(new FlexibleHandleList { Handles = ["p", "q"] });
        Assert.Equal("""["p","q"]""", json);
    }

    [Theory]
    [InlineData("""["h1", 1]""", "Handle list entry 2 must be a string or an object, not a number.")]
    [InlineData("""[["h1"]]""", "Handle list entry 1 must be a string or an object, not an array.")]
    [InlineData("""[{"ref":"h1","role":"Primary"}]""", "Unknown field \"role\" in handle list entry 1. Accepted fields: ref (handle);")]
    [InlineData("""[{"handle":" "}]""", "Handle list entry 1 has no \"ref\".")]
    [InlineData("""[{"ref":5}]""", "Field \"ref\" in handle list entry 1 must be a string, not a number.")]
    public void An_Entry_It_Would_Skip_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""[{"_class":"Ref","Handle":"h1"}, {"REF":"h2"}, null, "h3"]""");
        Assert.Equal(new[] { "h1", "h2", "h3" }, v!.Handles);
    }

    [Fact]
    public void A_Sort_List_Is_Not_Checked_As_Handles()
    {
        // Sort keys share the string reader; only handle list arguments are checked.
        Assert.Null(Record.Exception(() => FlexibleHandleListJsonConverter.ParseFromString("""[1, {"key": "name"}]""")));
    }
}
