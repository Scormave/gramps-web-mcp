using System.Text.Json;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleAttributeListTests
{
    private static FlexibleAttributeList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleAttributeList?>(json);

    [Fact]
    public void Null_Yields_Null()
    {
        Assert.Null(Deserialize("null"));
    }

    [Fact]
    public void Empty_Array_Yields_Empty_Items()
    {
        var v = Deserialize("[]");
        Assert.NotNull(v);
        Assert.Empty(v!.Items);
    }

    [Fact]
    public void Json_Objects_Array()
    {
        var v = Deserialize("""[{"type":"Nick","value":"Joe"},{"type":"Occupation","value":"Smith"}]""");
        Assert.NotNull(v);
        Assert.Equal(2, v!.Items.Length);
        Assert.Equal("Nick", v.Items[0].Type);
        Assert.Equal("Joe", v.Items[0].Value);
    }

    [Fact]
    public void Json_Strings_Type_Value()
    {
        var v = Deserialize("""["Nickname: Test Nickname","Role: Witness"]""");
        Assert.NotNull(v);
        Assert.Equal("Nickname", v.Items[0].Type);
        Assert.Equal("Test Nickname", v.Items[0].Value);
        Assert.Equal("Witness", v.Items[1].Value);
    }

    [Fact]
    public void Single_String_Multiline()
    {
        var v = Deserialize("\"Occupation: Farmer\\nNote: extra: colons\"");
        Assert.NotNull(v);
        Assert.Equal(2, v.Items.Length);
        Assert.Equal("extra: colons", v.Items[1].Value);
    }

    [Fact]
    public void Single_String_Pipe_Separated()
    {
        var v = Deserialize("\"A: 1|B: 2\"");
        Assert.NotNull(v);
        Assert.Equal("1", v.Items[0].Value);
        Assert.Equal("B", v.Items[1].Type);
    }

    [Fact]
    public void Embedded_Json_Array_String()
    {
        var v = Deserialize("\"[{\\\"type\\\":\\\"T\\\",\\\"value\\\":\\\"V\\\"}]\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("T", v.Items[0].Type);
    }

    [Fact]
    public void Whitespace_String_Yields_Null()
    {
        Assert.Null(Deserialize("\"   \""));
    }

    [Fact]
    public void Missing_Colon_Throws()
    {
        Assert.Throws<JsonInputException>(() => Deserialize("""["no colon here"]"""));
    }

    [Theory]
    [InlineData("""[{"type":"Age","valeu":"35"}]""", "Unknown field \"valeu\" in attribute 1. Accepted fields: type, value,")]
    [InlineData("""["Age: 35", 35]""", "Attribute 2 must be a string or an object, not a number.")]
    [InlineData("""[{"type":"Age","value":35}]""", "Field \"value\" in attribute 1 must be a string, not a number.")]
    [InlineData("""[{"type":"Age","value":"35","citation_list":"c1"}]""", "Field \"citation_list\" in attribute 1 must be a JSON array")]
    [InlineData("""[{"type":"Age","value":"35","note_list":[{"handel":"n1"}]}]""", "Unknown field \"handel\" in entry 1 in field \"note_list\" of attribute 1.")]
    [InlineData("""[{"type":"Age","value":"35","private":"yes"}]""", "Field \"private\" in attribute 1 must be true or false, not a string.")]
    public void An_Attribute_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted_As_Tool_Arguments()
    {
        // Tool arguments are read with the MCP SDK's options, which match the fields in any case.
        var v = JsonSerializer.Deserialize<FlexibleAttributeList?>("""
            [{"_class":"Attribute","Type":{"_class":"AttributeType","string":"Age"},"VALUE":"35",
              "citation_list":["c1",{"ref":"c2"}],"note_list":[],"private":false}]
            """, McpJsonUtilities.DefaultOptions)!;

        Assert.Equal("Age", v.Items[0].Type);
        Assert.Equal("35", v.Items[0].Value);
    }

    [Fact]
    public void Stored_Attributes_With_Unexpected_Fields_Still_Read()
    {
        // Only tool input is checked: attributes read from Gramps Web keep the fields the tools know.
        var person = JsonSerializer.Deserialize<GrampsPerson>("""
            {"attribute_list":[{"_class":"Attribute","type":"Age","value":"35","extra":1}],
             "media_list":[{"_class":"MediaRef","ref":"m1","attribute_list":[{"type":"Description","value":"x","extra":1}]}]}
            """)!;

        Assert.Equal("35", Assert.Single(person.AttributeList!).Value);
        Assert.Equal("x", Assert.Single(person.MediaList![0].AttributeList!).Value);
    }
}
