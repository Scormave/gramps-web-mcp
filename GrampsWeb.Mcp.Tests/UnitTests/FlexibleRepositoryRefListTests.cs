using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleRepositoryRefListTests
{
    private static FlexibleRepositoryRefList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleRepositoryRefList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void String_Ref_Only()
    {
        var v = Deserialize("\"REPO1\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("REPO1", v.Items[0].Ref);
        Assert.Null(v.Items[0].CallNumber);
        Assert.Null(v.Items[0].MediaType);
    }

    [Fact]
    public void String_Ref_CallNumber_And_MediaType()
    {
        var v = Deserialize("\"REPO1 : A-1 : Book\"");
        Assert.NotNull(v);
        Assert.Equal("REPO1", v!.Items[0].Ref);
        Assert.Equal("A-1", v.Items[0].CallNumber);
        Assert.Equal("Book", v.Items[0].MediaType);
    }

    [Fact]
    public void String_Ref_DoubleColon_MediaType_Only()
    {
        var v = Deserialize("\"REPO1 :: Microfilm\"");
        Assert.NotNull(v);
        Assert.Equal("REPO1", v!.Items[0].Ref);
        Assert.Null(v.Items[0].CallNumber);
        Assert.Equal("Microfilm", v.Items[0].MediaType);
    }

    [Fact]
    public void String_Ref_CallNumber_Only()
    {
        var v = Deserialize("\"REPO1 : A-1\"");
        Assert.NotNull(v);
        Assert.Equal("REPO1", v!.Items[0].Ref);
        Assert.Equal("A-1", v.Items[0].CallNumber);
        Assert.Null(v.Items[0].MediaType);
    }

    [Fact]
    public void Json_Array_Of_Objects_And_Strings()
    {
        var v = Deserialize("""[{"ref":"R1","call_number":"C1"},"R2 :: Journal"]""");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("R1", v.Items[0].Ref);
        Assert.Equal("C1", v.Items[0].CallNumber);
        Assert.Equal("R2", v.Items[1].Ref);
        Assert.Equal("Journal", v.Items[1].MediaType);
    }

    [Fact]
    public void Json_Array_CamelCase_CallNumber()
    {
        var v = Deserialize("""[{"ref":"R1","callNumber":"C1"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("R1", v.Items[0].Ref);
        Assert.Equal("C1", v.Items[0].CallNumber);
    }

    [Fact]
    public void Json_Array_CamelCase_MediaType()
    {
        var v = Deserialize("""[{"ref":"R1","mediaType":"Book"}]""");
        Assert.NotNull(v);
        Assert.Equal("Book", v!.Items[0].MediaType);
    }

    [Fact]
    public void Json_Array_Handle_Alias()
    {
        var v = Deserialize("""[{"handle":"R1","callNumber":"C1"}]""");
        Assert.NotNull(v);
        Assert.Equal("R1", v!.Items[0].Ref);
        Assert.Equal("C1", v.Items[0].CallNumber);
    }

    [Fact]
    public void CamelCase_Read_Serializes_To_SnakeCase()
    {
        var v = Deserialize("""[{"ref":"R1","callNumber":"C1"}]""");
        Assert.NotNull(v);
        var json = JsonSerializer.Serialize(v!.Items[0], GrampsJson.Options);
        Assert.Contains("\"call_number\":\"C1\"", json);
    }

    [Theory]
    [InlineData("""[{"ref":"r1","callnr":"F.1"}]""", "Unknown field \"callnr\" in repository link 1. Accepted fields:")]
    [InlineData("""[{"call_number":"F.1"}]""", "Repository link 1 has no \"ref\".")]
    [InlineData("""["r1", true]""", "Repository link 2 must be a string or an object, not a boolean.")]
    [InlineData("""[{"ref":"r1","media_type":{"string":"Book"}}]""", "Field \"media_type\" in repository link 1 must be a string, not an object.")]
    public void A_Link_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }
}
