using System.Text.Json;
using ModelContextProtocol;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class FlexibleUrlListTests
{
    private static FlexibleUrlList? Deserialize(string json)
        => JsonSerializer.Deserialize<FlexibleUrlList?>(json);

    [Fact]
    public void Null_Yields_Null() => Assert.Null(Deserialize("null"));

    [Fact]
    public void String_Type_Path()
    {
        var v = Deserialize("\"Web Home: http://test.com\"");
        Assert.NotNull(v);
        Assert.Single(v!.Items);
        Assert.Equal("Web Home", v.Items[0].Type);
        Assert.Equal("http://test.com", v.Items[0].Path);
        Assert.Null(v.Items[0].Description);
    }

    [Fact]
    public void String_With_EmDash_Description()
    {
        var v = Deserialize("\"Web Home: https://x.org — my site\"");
        Assert.NotNull(v);
        Assert.Equal("https://x.org", v!.Items[0].Path);
        Assert.Equal("my site", v.Items[0].Description);
    }

    [Fact]
    public void String_With_Ascii_Dash_Description()
    {
        var v = Deserialize("\"H: https://a.com - note here\"");
        Assert.NotNull(v);
        Assert.Equal("https://a.com", v!.Items[0].Path);
        Assert.Equal("note here", v.Items[0].Description);
    }

    [Theory]
    [InlineData("https://archive.example.org", "https://archive.example.org", null)]
    [InlineData("http://archive.example.org/fonds — reading room", "http://archive.example.org/fonds", "reading room")]
    public void Bare_Link_Is_A_Web_Home_Link(string line, string path, string? description)
    {
        var v = Deserialize(JsonSerializer.Serialize(line));
        Assert.Equal("Web Home", v!.Items[0].Type);
        Assert.Equal(path, v.Items[0].Path);
        Assert.Equal(description, v.Items[0].Description);
    }

    [Fact]
    public void Bare_Link_Mixes_With_Typed_Lines()
    {
        var v = Deserialize("\"https://archive.example.org\\nE-mail: info@archive.example.org\"");
        Assert.Equal(["Web Home", "E-mail"], v!.Items.Select(u => u.Type));
        Assert.Equal("info@archive.example.org", v.Items[1].Path);
    }

    [Fact]
    public void Json_Objects()
    {
        var v = Deserialize("""[{"type":"T","path":"http://p","desc":"D"}]""");
        Assert.Equal("D", v!.Items[0].Description);
    }

    [Fact]
    public void Missing_Colon_Throws()
    {
        Assert.Throws<JsonInputException>(() => Deserialize("\"bad\""));
    }

    [Theory]
    [InlineData("""[{"type":"Web Home","url":"https://example.org"}]""", "Unknown field \"url\" in URL 1. Accepted fields: type, path, desc and private.")]
    [InlineData("""["Web Home: https://example.org", 1]""", "URL 2 must be a string or an object, not a number.")]
    [InlineData("""[{"type":3,"path":"https://example.org"}]""", "Field \"type\" in URL 1 must be a string, not a number.")]
    [InlineData("""[{"path":"https://example.org","private":"no"}]""", "Field \"private\" in URL 1 must be true or false, not a string.")]
    public void A_Url_It_Would_Read_Only_In_Part_Is_Refused(string json, string message)
    {
        var ex = Assert.Throws<JsonInputException>(() => Deserialize(json));
        Assert.StartsWith(message, ex.Message);
        ex = Assert.Throws<JsonInputException>(() => Deserialize(JsonSerializer.Serialize(json)));
        Assert.StartsWith(message, ex.Message);
    }

    [Fact]
    public void Known_Fields_In_Any_Case_And_The_Class_Are_Accepted_As_Tool_Arguments()
    {
        var v = JsonSerializer.Deserialize<FlexibleUrlList?>(
            """[{"_class":"Url","Type":{"_class":"UrlType","string":"Web Search"},"PATH":"https://example.org","Desc":"index"}]""",
            McpJsonUtilities.DefaultOptions)!;

        Assert.Equal("Web Search", v.Items[0].Type);
        Assert.Equal("https://example.org", v.Items[0].Path);
        Assert.Equal("index", v.Items[0].Description);
    }
}
