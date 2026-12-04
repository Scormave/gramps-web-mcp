using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexiblePlaceRefListTests
{
    private static FlexiblePlaceRefList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexiblePlaceRefList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void Single_Handle_String_Parses()
    {
        var v = Deserialize("\"h1\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Null(v.Items[0].Date);
    }

    [Fact]
    public void Handle_With_Date_Parses()
    {
        var v = Deserialize("\"h1::1920-1950\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.NotNull(v.Items[0].Date);
        Assert.Equal(1920, v.Items[0].Date!.Year);
        Assert.Equal(1950, v.Items[0].Date!.EndYear);
        Assert.Equal(5, v.Items[0].Date!.Modifier);
    }

    [Fact]
    public void Json_Object_Array_With_Date_Parses()
    {
        var v = Deserialize("""[{"ref":"h1","date":"1920"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal(1920, v.Items[0].Date!.Year);
    }

    [Fact]
    public void Json_Object_Array_With_Number_Date_Parses_As_Year()
    {
        var v = Deserialize("""[{"ref":"h1","date":1920}]""");
        Assert.NotNull(v);
        Assert.Equal(0, v!.Items[0].Date!.Modifier);
        Assert.Equal(1920, v.Items[0].Date!.Year);
    }

    [Fact]
    public void Empty_Array_Yields_Empty_Items()
    {
        var v = Deserialize("[]");
        Assert.NotNull(v);
        Assert.Empty(v!.Items);
    }

    [Fact]
    public void Json_Object_With_OpenEnded_Date_Parses()
    {
        var v = Deserialize("""[{"ref":"h1","date":"1991-"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("h1", v.Items[0].Ref);
        Assert.Equal(7, v.Items[0].Date!.Modifier);
        Assert.Equal(1991, v.Items[0].Date!.Year);
    }

    [Fact]
    public void Shorthand_With_OpenEnded_Date_Parses()
    {
        var v = Deserialize("\"h1::1991-\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal(7, v.Items[0].Date!.Modifier);
        Assert.Equal(1991, v.Items[0].Date!.Year);
    }

    [Theory]
    [InlineData("""[{"ref":"p1","from":"1900"}]""", "Unknown field \"from\" in place reference 1. Accepted fields: ref (handle) and date.")]
    [InlineData("""[{"date":"1900"}]""", "Place reference 1 has no \"ref\".")]
    [InlineData("""["p1", 1]""", "Place reference 2 must be a string or an object, not a number.")]
    [InlineData("""[{"ref":"p1","date":false}]""", "Field \"date\" in place reference 1 must be a date such as")]
    public void A_Reference_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""[{"_class":"PlaceRef","Handle":"p1","DATE":1900}]""")!;

        Assert.Equal("p1", v.Items[0].Ref);
        Assert.NotNull(v.Items[0].Date);
    }
}
