using System.Text.Json;
using GrampsWeb.Mcp.Hosting;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class BatchKeyArgumentsTests
{
    [Theory]
    [InlineData("update_source", """{"noteHandles":"existing, #footnote"}""", "noteHandles[1]")]
    [InlineData("update_source", """{"noteHandles":[{"handle":"\u0023footnote"}]}""", "noteHandles[0]")]
    [InlineData("update_source", """{"noteHandles":"[\"\\u0023footnote\"]"}""", "noteHandles[0]")]
    [InlineData("update_citation", """{"sourceHandle":" #footnote "}""", "sourceHandle")]
    [InlineData("update_person", """{"eventRefs":"event::Primary|#footnote::Witness"}""", "eventRefs[1].ref")]
    [InlineData("update_person", """{"eventRefs":[{"ref":"event","noteList":["#footnote"]}]}""", "eventRefs[0].note_list[0]")]
    [InlineData("upload_media", """{"attachTo":[{"id":"#footnote"}]}""", "attachTo[0]")]
    [InlineData("update_person", """{"mediaHandles":[{"ref":"media","citation_list":["#footnote"]}]}""", "mediaHandles[0].citation_list[0]")]
    [InlineData("update_media", """{"attachTo":[{"ref":"I0001","noteList":["#footnote"]}]}""", "attachTo[0].note_list[0]")]
    [InlineData("update_media", """{"attributes":[{"type":"Age","value":"25","citation_list":["#footnote"]}]}""", "attributes[0].citation_list[0]")]
    [InlineData("update_person", """{"primaryName":{"given":"Alice","noteList":["#footnote"]}}""", "primaryName.note_list[0]")]
    [InlineData("merge_records", """{"keep":"#footnote","duplicate":"existing"}""", "keep")]
    [InlineData("update_family", """{"childRefs":[{"ref":"child","citationList":["#footnote"]}]}""", "childRefs[0].citation_list[0]")]
    [InlineData("update_family", """{"childRefs":[{"ref":"child","note_list":["#footnote"]}]}""", "childRefs[0].note_list[0]")]
    public void RejectsOnlyTheReferenceAndNamesItsField(string tool, string json, string path)
    {
        var error = Assert.Throws<McpException>(() => BatchKeyArguments.Validate(tool, Arguments(json)));
        Assert.Contains($"{path} contains \"#footnote\"", error.Message);
        Assert.Contains("create_records", error.Message);
    }

    [Theory]
    [InlineData("create_records", """{"sources":[{"noteHandles":["#footnote"]}]}""")]
    [InlineData("create_records", """{"families":[{"childRefs":[{"ref":"#kid","citation_list":["#footnote"]}]}]}""")]
    [InlineData("update_note", """{"text":"#footnote"}""")]
    [InlineData("update_tag", """{"color":"#ff0000"}""")]
    [InlineData("update_source", """{"repositoryHandles":"repo : #footnote","title":"#footnote"}""")]
    [InlineData("update_repository", """{"urls":[{"path":"https://example.org/#footnote"}],"addresses":[{"street":"#footnote"}]}""")]
    [InlineData("update_person", """{"attributes":[{"type":"Description","value":"#footnote"}],"primaryName":{"given":"#footnote"}}""")]
    public void AcceptsBatchKeysAndOrdinaryHashText(string tool, string json) =>
        BatchKeyArguments.Validate(tool, Arguments(json));

    private static Dictionary<string, JsonElement> Arguments(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
}
