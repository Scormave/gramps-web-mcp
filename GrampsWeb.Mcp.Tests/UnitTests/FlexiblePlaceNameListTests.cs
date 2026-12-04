using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexiblePlaceNameListTests
{
    private static FlexiblePlaceNameList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexiblePlaceNameList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void Single_String_Parses()
    {
        var v = Deserialize("\"Old Name\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("Old Name", v.Items[0].Value);
    }

    [Fact]
    public void String_With_Lang_Parses()
    {
        var v = Deserialize("\"Old Name::de\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("Old Name", v.Items[0].Value);
        Assert.Equal("de", v.Items[0].Lang);
    }

    [Fact]
    public void Json_Object_With_Date_Parses()
    {
        var v = Deserialize("""[{"value":"St. Petersburg","lang":"ru","date":"1914-1924"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("St. Petersburg", v.Items[0].Value);
        Assert.Equal("ru", v.Items[0].Lang);
        Assert.NotNull(v.Items[0].Date);
        Assert.Equal(5, v.Items[0].Date!.Modifier);
        Assert.Equal(1914, v.Items[0].Date!.Year);
        Assert.Equal(1924, v.Items[0].Date!.EndYear);
    }

    [Fact]
    public void Json_Object_With_Number_Date_Parses_As_Year()
    {
        var v = Deserialize("""[{"value":"St. Petersburg","date":1914}]""");
        Assert.NotNull(v);
        Assert.Equal(0, v!.Items[0].Date!.Modifier);
        Assert.Equal(1914, v.Items[0].Date!.Year);
    }

    [Fact]
    public void Multiline_String_Parses_Multiple()
    {
        var v = Deserialize("\"Name One\\nName Two::de\"");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("Name One", v.Items[0].Value);
        Assert.Equal("Name Two", v.Items[1].Value);
        Assert.Equal("de", v.Items[1].Lang);
    }

    [Fact]
    public void Json_Object_With_IsoFullRange_Date_Parses()
    {
        var v = Deserialize("""[{"value":"New York","date":"1914-08-31-1924-01-26"}]""");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("New York", v.Items[0].Value);
        Assert.Equal(5, v.Items[0].Date!.Modifier);
        Assert.Equal(1914, v.Items[0].Date!.Year);
        Assert.Equal(8, v.Items[0].Date!.Month);
        Assert.Equal(31, v.Items[0].Date!.Day);
        Assert.Equal(1924, v.Items[0].Date!.EndYear);
    }

    [Theory]
    [InlineData("""[{"value":"Novi Sad","language":"sr"}]""", "Unknown field \"language\" in place name 1. Accepted fields: value, lang and date.")]
    [InlineData("""[{"lang":"sr"}]""", "Place name 1 has no \"value\".")]
    [InlineData("""["Novi Sad", 1]""", "Place name 2 must be a string or an object, not a number.")]
    [InlineData("""[{"value":"Novi Sad","date":true}]""", "Field \"date\" in place name 1 must be a date such as")]
    [InlineData("""[{"value":"Novi Sad","date":["1920","1950"]}]""", "Field \"date\" in place name 1 must be a date such as")]
    public void A_Name_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted()
    {
        var v = Deserialize("""[{"_class":"PlaceName","Value":"Újvidék","LANG":"hu","Date":"from 1867 to 1918"}]""")!;

        Assert.Equal("Újvidék", v.Items[0].Value);
        Assert.Equal("hu", v.Items[0].Lang);
        Assert.NotNull(v.Items[0].Date);
    }
}
