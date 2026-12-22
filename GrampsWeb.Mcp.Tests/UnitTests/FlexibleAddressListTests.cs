using System.Text.Json;
using GrampsWeb.Mcp.Models;
using ModelContextProtocol;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Serialization;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleAddressListTests
{
    private static FlexibleAddressList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleAddressList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void Single_Plain_Line_Is_Street()
    {
        var v = Deserialize("\"123 Main St\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("123 Main St", v.Items[0].Street);
    }

    [Fact]
    public void Keyed_Block()
    {
        var json = JsonSerializer.Serialize("street: 1 Oak\nCity: Boston\nstate: MA\npostal: 02101");
        var v = Deserialize(json);
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("1 Oak", v.Items[0].Street);
        Assert.Equal("Boston", v.Items[0].City);
        Assert.Equal("MA", v.Items[0].State);
        Assert.Equal("02101", v.Items[0].Postal);
    }

    [Fact]
    public void Two_Blocks_Separated_By_Blank_Line()
    {
        var s = "street: A\n\ncity: B";
        var json = JsonSerializer.Serialize(s);
        var v = Deserialize(json);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("A", v.Items[0].Street);
        Assert.Equal("B", v.Items[1].City);
    }

    [Fact]
    public void SplitAddressBlocks_Respects_Triple_Dash_Line()
    {
        var blocks = FlexibleAddressListJsonConverter.SplitAddressBlocks("street: x\n---\ncity: y");
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Unknown_Key_Throws()
    {
        var json = JsonSerializer.Serialize("foo: bar");
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith("Unknown address field \"foo\".", ex.Message);
    }

    [Theory]
    [InlineData("""[{"street":"Main St","town":"Novi Sad"}]""", "Unknown field \"town\" in address 1. Accepted fields: street, locality, city,")]
    [InlineData("""["street: Main St", 4]""", "Address 2 must be a string or an object, not a number.")]
    [InlineData("""[{"street":"Main St","postal":21000}]""", "Field \"postal\" in address 1 must be a string, not a number.")]
    [InlineData("""[{"city":"Novi Sad","citation_list":[7]}]""", "Entry 1 in field \"citation_list\" of address 1 must be a handle or Gramps ID string, not a number.")]
    public void An_Address_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted_As_Tool_Arguments()
    {
        var v = JsonSerializer.Deserialize<FlexibleAddressList?>(
            """[{"_class":"Address","Street":"Main St","CITY":"Novi Sad","citation_list":[{"ref":"c1"}],"private":false}]""",
            McpJsonUtilities.DefaultOptions)!;

        Assert.Equal("Main St", v.Items[0].Street);
        Assert.Equal("Novi Sad", v.Items[0].City);
    }

    [Fact]
    public void A_Stored_Address_With_An_Unexpected_Field_Still_Reads()
    {
        // Only tool input is checked: an address read from Gramps Web keeps the fields the tools know.
        var person = JsonSerializer.Deserialize<GrampsPerson>(
            """{"address_list":[{"_class":"Address","city":"Novi Sad","extra":1}],"urls":[{"_class":"Url","path":"https://example.org","extra":1}]}""")!;

        Assert.Equal("Novi Sad", person.AddressList![0].City);
        Assert.Equal("https://example.org", person.UrlList![0].Path);
    }
}
