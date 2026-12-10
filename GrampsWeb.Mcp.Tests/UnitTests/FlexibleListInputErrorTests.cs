using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// A list argument the converter cannot read must fail with <see cref="JsonInputException"/>, whose message the tool
/// filter passes on to the agent, and a list sent as JSON text must never turn into no list at all.
/// </summary>
public class FlexibleListInputErrorTests
{
    [Theory]
    [InlineData(typeof(FlexibleAttributeList), "no colon", "Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"")]
    [InlineData(typeof(FlexibleAttributeList), ": 5", "Attribute type cannot be empty. Line: \": 5\"")]
    [InlineData(typeof(FlexibleAddressList), "foo: bar", "Unknown address field \"foo\".")]
    [InlineData(typeof(FlexibleAddressList), "street: Main\nnot keyed", "Expected \"field: value\" address line, got: \"not keyed\"")]
    [InlineData(typeof(FlexibleChildRefList), "::Birth", "Child handle cannot be empty. Line: \"::Birth\"")]
    [InlineData(typeof(FlexibleEventRefList), "::Primary", "Event handle cannot be empty. Line: \"::Primary\"")]
    [InlineData(typeof(FlexiblePersonRefList), "h1: Godfather", "Person association must use \"HANDLE:: relationship\" (double colon). Got: \"h1: Godfather\"")]
    [InlineData(typeof(FlexiblePersonRefList), ":: Godfather", "Person handle cannot be empty. Line: \":: Godfather\"")]
    [InlineData(typeof(FlexiblePlaceNameList), "::ru", "Place name value cannot be empty. Line: \"::ru\"")]
    [InlineData(typeof(FlexiblePlaceRefList), "::1900", "Place handle cannot be empty. Line: \"::1900\"")]
    [InlineData(typeof(FlexibleRepositoryRefList), ": 123", "Repository ref handle cannot be empty. Line: \": 123\"")]
    [InlineData(typeof(FlexibleUrlList), "bad", "URL entry must use \"Type: URL\" (colon). Got: \"bad\"")]
    [InlineData(typeof(FlexibleUrlList), ": http://example.com", "URL type cannot be empty.")]
    [InlineData(typeof(FlexibleUrlList), "Web Home:", "URL path cannot be empty.")]
    public void Text_Entry_Error_Is_Reported(Type type, string text, string start)
    {
        var ex = Assert.Throws<JsonInputException>(() => JsonSerializer.Deserialize(JsonSerializer.Serialize(text), type));

        Assert.StartsWith(start, ex.Message);
    }

    [Theory]
    [InlineData(typeof(FlexibleAttributeList), """["no colon"]""", "Attribute entry must use \"Type: Value\" (colon).")]
    [InlineData(typeof(FlexibleChildRefList), """["::Birth"]""", "Child handle cannot be empty.")]
    [InlineData(typeof(FlexibleEventRefList), """["::Primary"]""", "Event handle cannot be empty.")]
    [InlineData(typeof(FlexiblePlaceRefList), """["::1900"]""", "Place handle cannot be empty.")]
    public void Array_Entry_Error_Is_Reported(Type type, string json, string start)
    {
        var ex = Assert.Throws<JsonInputException>(() => JsonSerializer.Deserialize(json, type));

        Assert.StartsWith(start, ex.Message);
    }

    [Theory]
    // A bad entry inside the text used to drop the whole list without a word.
    [InlineData(typeof(FlexibleAttributeList), """["no colon"]""", "Attribute entry must use \"Type: Value\" (colon).")]
    [InlineData(typeof(FlexibleChildRefList), """["::Birth"]""", "Child handle cannot be empty.")]
    [InlineData(typeof(FlexibleEventRefList), """["::Primary"]""", "Event handle cannot be empty.")]
    // So did text that is not valid JSON.
    [InlineData(typeof(FlexibleAttributeList), """["Age: 5" """, "Invalid JSON for attribute list: ")]
    [InlineData(typeof(FlexibleAddressList), """[{"street": "Main" """, "Invalid JSON for address list: ")]
    [InlineData(typeof(FlexibleChildRefList), """["h1" """, "Invalid JSON for child reference list: ")]
    [InlineData(typeof(FlexibleEventRefList), """["h1" """, "Invalid JSON for event reference list: ")]
    [InlineData(typeof(FlexibleHandleList), """["h1" """, "Invalid JSON for list: ")]
    [InlineData(typeof(FlexibleSortList), """["surname" """, "Invalid JSON for list: ")]
    [InlineData(typeof(FlexibleMediaLinkList), """["m1" """, "Invalid JSON for media link list: ")]
    [InlineData(typeof(FlexiblePersonRefList), """["h1:: Godfather" """, "Invalid JSON for person association list: ")]
    [InlineData(typeof(FlexiblePlaceNameList), """["Old Name" """, "Invalid JSON for place name list: ")]
    [InlineData(typeof(FlexiblePlaceRefList), """["h1" """, "Invalid JSON for place reference list: ")]
    [InlineData(typeof(FlexibleRepositoryRefList), """["r1" """, "Invalid JSON for repository reference list: ")]
    [InlineData(typeof(FlexibleUrlList), """["Web Home: http://example.com" """, "Invalid JSON for URL list: ")]
    public void List_Sent_As_Json_Text_Is_Refused(Type type, string text, string start)
    {
        var ex = Assert.Throws<JsonInputException>(() => JsonSerializer.Deserialize(JsonSerializer.Serialize(text), type));

        Assert.StartsWith(start, ex.Message);
    }
}
