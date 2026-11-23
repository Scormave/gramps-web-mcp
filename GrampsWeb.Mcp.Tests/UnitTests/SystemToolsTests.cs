using System.Net;
using System.Text;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class SystemToolsTests
{
    [Fact]
    public async Task GetRecentChanges_RequestsFirstPage_SoPageSizeIsApplied()
    {
        using var handler = new HistoryHandler();
        using var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);

        var result = await SystemTools.GetRecentChanges(limit: 5, client: client);

        Assert.Equal("/api/transactions/history/?page=1&pagesize=5&sort=-id", handler.HistoryPath);
        Assert.Contains("Edit Person", result);
    }

    [Fact]
    public async Task GetRecentChanges_Shows_Time_User_And_Changed_Objects()
    {
        var changes = string.Join(",", Enumerable.Range(1, SystemFormatter.MaxChangesShownPerTransaction + 2)
            .Select(i => $$"""{"id":{{i}},"obj_class":"Event","trans_type":0,"obj_handle":"e{{i}}","timestamp":1759242125.0}"""));
        var history = $$"""
            [
              {
                "id": 42, "description": "Edit Person", "first": 7, "last": 8, "undo": false, "timestamp": 1759242125.5,
                "connection": { "id": 3, "timestamp": 1759242120.0, "user": { "name": "jdoe", "full_name": "Jane Doe" } },
                "changes": [
                  { "id": 7, "obj_class": "Person", "trans_type": 1, "obj_handle": "p1", "ref_handle": null, "timestamp": 1759242125.5 },
                  { "id": 8, "obj_class": "Note", "trans_type": 2, "obj_handle": "n1", "ref_handle": null, "timestamp": 1759242125.5 }
                ]
              },
              {
                "id": 41, "description": "Import", "first": null, "last": null, "undo": true, "timestamp": 1759242000,
                "connection": { "id": 2, "timestamp": 1759242000, "user": null },
                "changes": [{{changes}}]
              }
            ]
            """;
        using var handler = new HistoryHandler(history, total: 345);
        using var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);

        var result = (await SystemTools.GetRecentChanges(limit: 2, client: client)).Replace("\r\n", "\n");

        Assert.StartsWith("RECENT CHANGES (2 of 345, newest first)\n", result);
        Assert.Contains("1. 2025-09-30 14:22:05 UTC — Edit Person — by Jane Doe [transaction: 42]\n" +
                        "   Updated Person [handle: p1]\n" +
                        "   Deleted Note [handle: n1]\n", result);
        Assert.Contains("2. 2025-09-30 14:20:00 UTC — Import (undo) [transaction: 41]\n   Added Event [handle: e1]\n", result);
        Assert.Contains("   … (+2 more changes)", result);
        Assert.DoesNotContain("[handle: e11]", result);
    }

    [Fact]
    public void RecentChanges_Show_Reference_Changes_As_Links()
    {
        GrampsTransactionChange Change(string objClass, int transType, string? objHandle, string? refHandle = null) =>
            new() { ObjClass = objClass, TransType = transType, ObjHandle = objHandle, RefHandle = refHandle };
        GrampsTransaction[] transactions =
        [
            new()
            {
                Id = 4567, Description = "Edit Person",
                Changes =
                [
                    Change("7", 0, "p1", "e1"), Change("7", 2, "p1", "c1"), Change("7", 0, null, "e2"),
                    Change("7", 0, "p1"), Change("Person", 1, "p1"),
                ]
            }
        ];

        var result = SystemFormatter.FormatRecentChanges(transactions).Replace("\r\n", "\n");

        Assert.Contains("1. Edit Person [transaction: 4567]\n" +
                        "   Added Reference from [handle: p1] to [handle: e1]\n" +
                        "   Deleted Reference from [handle: p1] to [handle: c1]\n" +
                        "   Added Reference to [handle: e2]\n" +
                        "   Added Reference from [handle: p1]\n" +
                        "   Updated Person [handle: p1]\n", result);
    }

    [Fact]
    public async Task GetBookmarks_Lists_Each_Type_With_The_Names_Of_Its_Records()
    {
        using var handler = new BookmarksHandler("""
            {
              "citations": [], "events": [], "families": ["f1"], "media": [], "notes": [],
              "people": ["p1", "p2"], "places": [], "repositories": [], "sources": ["gone"], "tags": ["t1"]
            }
            """);

        var result = (await SystemTools.GetBookmarks(CreateClient(handler))).Replace("\r\n", "\n");

        Assert.Equal(
            "BOOKMARKS (5)\n" + new string('=', 60) + "\n" +
            "\nPeople (2):\n  • Smith, John [handle: p1]\n  • Brown, Mary [handle: p2]\n" +
            "\nFamilies (1):\n  • Smith, John and Brown, Mary [handle: f1]\n" +
            "\nSources (1):\n  • [handle: gone]\n" +
            "\nTags (1):\n  • To do [handle: t1]\n",
            result);
    }

    [Fact]
    public async Task GetBookmarks_Says_So_When_The_Tree_Has_None()
    {
        using var handler = new BookmarksHandler("""{"people": [], "families": [], "events": []}""");

        var result = (await SystemTools.GetBookmarks(CreateClient(handler))).Replace("\r\n", "\n");

        Assert.Equal("BOOKMARKS\n" + new string('=', 60) + "\n\nNo bookmarks in this tree.\n", result);
        Assert.Equal(["/api/bookmarks/"], handler.Paths);
    }

    [Fact]
    public async Task GetBookmarks_Reports_A_Reply_It_Cannot_Read()
    {
        using var handler = new BookmarksHandler("""[{"handle": "p1"}]""");

        await Assert.ThrowsAsync<McpException>(() => SystemTools.GetBookmarks(CreateClient(handler)));
    }

    private static GrampsApiClient CreateClient(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler);
        var config = new GrampsConfig("https://gramps-web.test", "user", "pass", "tree");
        var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        return new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);
    }

    /// <summary>Answers the bookmarks and the records they name, and records every GET path.</summary>
    private sealed class BookmarksHandler(string bookmarks) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path == "/api/token/")
                return Task.FromResult(JsonResponse("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""));

            Paths.Add(path);
            return Task.FromResult(path switch
            {
                "/api/bookmarks/" => JsonResponse(bookmarks),
                $"/api/people/?handles=p1,p2&profile=self&{GrampsNameFormat.Query}&page=1&pagesize=2" => JsonResponse("""
                    [
                      {"handle": "p1", "gramps_id": "I0001", "profile": {"handle": "p1", "name_display": "Smith, John"}},
                      {"handle": "p2", "gramps_id": "I0002", "profile": {"handle": "p2", "name_display": "Brown, Mary"}}
                    ]
                    """),
                $"/api/families/f1?profile=self&{GrampsNameFormat.Query}" => JsonResponse("""
                    {"handle": "f1", "gramps_id": "F0001",
                     "profile": {"father": {"name_display": "Smith, John"}, "mother": {"name_display": "Brown, Mary"}}}
                    """),
                "/api/tags/t1" => JsonResponse("""{"handle": "t1", "name": "To do"}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class HistoryHandler(string body = """[{"id":1,"description":"Edit Person"}]""", int? total = null) : HttpMessageHandler
    {
        public string? HistoryPath { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path == "/api/token/")
                return Task.FromResult(JsonResponse("""{"access_token":"token","refresh_token":"refresh","expires_in":900}"""));

            if (request.RequestUri.AbsolutePath == "/api/transactions/history/")
            {
                HistoryPath = path;
                var response = JsonResponse(body);
                if (total.HasValue)
                    response.Headers.Add("X-Total-Count", total.Value.ToString());
                return Task.FromResult(response);
            }

            throw new Xunit.Sdk.XunitException($"Unexpected request: {path}");
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
