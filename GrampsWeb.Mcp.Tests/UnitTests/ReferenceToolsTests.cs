using System.Net;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Resources;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class ReferenceToolsTests
{
    [Theory]
    [InlineData("dates", "\"dates\"", "structured_fields")]
    [InlineData("structured_fields", "\"structured_fields\"", "\"name_schema\"")]
    [InlineData("name_schema", "\"name_schema\"", "\"dates\"")]
    [InlineData("link_updates", "\"link_updates\"", "\"structured_fields\"")]
    public async Task GetReference_InputGuideSection_ReturnsOnlyRequestedSection(
        string section,
        string expected,
        string absent)
    {
        var result = await ReferenceTools.GetReference("input-guide", section);

        Assert.Contains(expected, result);
        Assert.DoesNotContain(absent, result);
    }

    [Fact]
    public async Task GetReference_RejectsUnknownTopic()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("unknown"));

        Assert.Equal("Invalid topic. Must be one of: input-guide, types, metadata, name-settings, filter-rules.", ex.Message);
    }

    [Fact]
    public async Task GetReference_RejectsUnknownInputGuideSection()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("input-guide", "unknown"));

        Assert.Contains("Unknown input-guide section 'unknown'", ex.Message);
    }

    [Fact]
    public async Task GetReference_RejectsSectionsForMetadata()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("metadata", "anything"));

        Assert.Equal("section is not supported for topic metadata.", ex.Message);
    }

    [Fact]
    public void Metadata_NamesTheTreeOwner_WithoutContactDetails()
    {
        var text = FormatMetadataWithResearcher(
            """
            {
              "name": "Ivan Petrov", "addr": "1 Example Street", "street": "1 Example Street", "locality": "Old Town",
              "city": "Exampletown", "county": "Exampleshire", "state": "Example State", "country": "Exampleland",
              "postal": "00000", "phone": "+0 000 000", "email": "ivan@example.org"
            }
            """);

        Assert.Matches(@"Researcher\r?\n  Name +Ivan Petrov\r?\n", text);
        Assert.Contains("tree-1", text);
        Assert.DoesNotContain("Example", text);
        Assert.DoesNotContain("Old Town", text);
        Assert.DoesNotContain("00", text);
        Assert.DoesNotContain("@", text);
    }

    [Theory]
    [InlineData("""{"name": "", "email": "ivan@example.org"}""")]
    [InlineData("""{"email": "ivan@example.org"}""")]
    [InlineData("null")]
    public void Metadata_LeavesOutATreeOwnerWithoutAName(string researcher)
    {
        var text = FormatMetadataWithResearcher(researcher);

        Assert.Contains("tree-1", text);
        Assert.DoesNotContain("Researcher", text);
        Assert.DoesNotContain("@", text);
    }

    private static string FormatMetadataWithResearcher(string researcher) => SystemFormatter.FormatMetadata(
        JsonDocument.Parse($$"""{"database": {"id": "tree-1"}, "researcher": {{researcher}}}""").RootElement);

    [Fact]
    public async Task GetReference_RejectsUnknownNameSettingsSection()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("name-settings", "anything"));

        Assert.Contains("Unknown name-settings section 'anything'", ex.Message);
    }

    [Fact]
    public void BuildInputGuideText_WithoutSection_PreservesAllSections()
    {
        var result = GrampsResources.BuildInputGuideText();

        Assert.Contains("\"dates\"", result);
        Assert.Contains("\"structured_fields\"", result);
        Assert.Contains("\"name_schema\"", result);
        Assert.Contains("\"link_updates\"", result);
    }

    [Fact]
    public async Task LinkUpdatesGuide_ExplainsSafeSingleLinkChanges()
    {
        var result = await ReferenceTools.GetReference("input-guide", "link_updates");

        Assert.Contains("update_person(identifier:", result);
        Assert.Contains("linkMode:", result);
        Assert.Contains("add", result);
        Assert.Contains("A reference already stored takes the fields the call sends", result);
        Assert.Contains("[] clears it", result);
        Assert.DoesNotContain("\"dates\"", result);
    }

    [Fact]
    public async Task GetReference_StructuredFieldsSubsection_ReturnsOnlyRequestedGuide()
    {
        var result = await ReferenceTools.GetReference("input-guide", "structured_fields.addresses");

        Assert.Contains("\"addresses\"", result);
        Assert.DoesNotContain("\"repository_refs\"", result);
        Assert.DoesNotContain("\"person_associations\"", result);
    }

    [Fact]
    public async Task GetReference_TypesSection_ReturnsOnlyRequestedCategory()
    {
        using var handler = new TypesHandler();
        using var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);

        var result = await ReferenceTools.GetReference("types", "EVENT_TYPES", client);

        Assert.Contains("Event types:", result);
        Assert.Contains("Birth", result);
        Assert.Contains("Custom Event", result);
        Assert.DoesNotContain("Place types:", result);
    }

    [Fact]
    public async Task GetReference_RejectsUnknownTypesSection()
    {
        using var handler = new TypesHandler();
        using var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);

        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("types", "unknown_types", client));

        Assert.Contains("Unknown types section 'unknown_types'", ex.Message);
        Assert.Contains("event_types", ex.Message);
    }

    [Theory]
    [InlineData(null, "/api/filters/", "FILTER RULES")]
    [InlineData("people", "/api/filters/people", "FILTER RULES: people (1)")]
    [InlineData(" Event ", "/api/filters/events", "FILTER RULES: events (1)")]
    public async Task GetReference_FilterRules_ReadsTheOverviewOrOneType(string? section, string path, string heading)
    {
        using var handler = new FiltersHandler();
        using var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);

        var result = await ReferenceTools.GetReference("filter-rules", section, client);

        Assert.StartsWith(heading, result);
        Assert.Equal([path], handler.Paths);
    }

    [Fact]
    public async Task GetReference_RejectsUnknownFilterRulesSection()
    {
        var ex = await Assert.ThrowsAsync<McpException>(
            () => ReferenceTools.GetReference("filter-rules", "tags"));

        Assert.Equal(
            "Unknown filter-rules section 'tags'. Available sections: people, families, events, places, citations, sources, repositories, media, notes.",
            ex.Message);
    }

    private sealed class FiltersHandler : HttpMessageHandler
    {
        private const string Catalog = """{"filters": [], "rules": [{"category": "General filters", "description": "Matches everyone", "labels": [], "rule": "Everyone"}]}""";

        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path == "/api/token/")
                return Task.FromResult(JsonResponse("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""));

            Paths.Add(path);
            return Task.FromResult(JsonResponse(path == "/api/filters/" ? $$"""{"people": {{Catalog}}}""" : Catalog));
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class TypesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            return path switch
            {
                "/api/token/" => Task.FromResult(JsonResponse("""{"access_token":"token","refresh_token":"refresh","expires_in":900}""")),
                "/api/types/default/" => Task.FromResult(JsonResponse("""{"event_types":["Birth"],"place_types":["City"]}""")),
                "/api/types/custom/" => Task.FromResult(JsonResponse("""{"event_types":["Custom Event"]}""")),
                _ => throw new Xunit.Sdk.XunitException($"Unexpected request: {path}")
            };
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
