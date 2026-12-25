using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>The tag <c>GRAMPS_CREATED_TAG</c> names, which create_records puts on every new record.</summary>
public class CreatedTagTests
{
    private const string SourceAndCitation = """
        {
          "sources": [{ "key": "book", "title": "Metric book 1877" }],
          "citations": [{ "sourceHandle": "#book", "page": "f. 12", "tagHandles": ["h-todo-000000001"] }]
        }
        """;

    [Fact]
    public async Task Every_New_Record_Gets_The_Tag_Of_The_Tree_Next_To_Its_Own()
    {
        var server = new TagServer { Tags = """[{ "handle": "h-other", "name": "Other" }, { "handle": "h-mcp", "name": " mcp " }]""" };

        var result = await CreateAsync(SourceAndCitation, server, "MCP");

        Assert.Equal(["/api/objects/"], server.Posts);
        Assert.Equal(["h-mcp"], TagsOf(server.Objects![0]));
        Assert.Equal(["h-todo-000000001", "h-mcp"], TagsOf(server.Objects[1]));
        Assert.Contains("created_tag: \"mcp\"", result);
        Assert.Contains("The new records carry the tag \"mcp\" [handle: h-mcp]", result);
        Assert.DoesNotContain("created first", result);
    }

    [Fact]
    public async Task A_Missing_Tag_Is_Created_In_A_Call_Of_Its_Own_Before_The_Records()
    {
        var server = new TagServer();

        var result = await CreateAsync("""{ "notes": [{ "text": "Read in 2026" }] }""", server, "MCP");

        Assert.Equal(["/api/tags/", "/api/objects/"], server.Posts);
        Assert.Equal("MCP", server.NewTag!["name"]!.GetValue<string>());
        Assert.Matches("^#[0-9a-f]{6}$", server.NewTag["color"]!.GetValue<string>());
        Assert.Equal(["h-created"], TagsOf(Assert.Single(server.Objects!)));
        Assert.Contains("It carries the tag \"MCP\" [handle: h-created]", result);
        Assert.Contains("so it was created first, in a transaction of its own", result);
    }

    [Fact]
    public async Task A_Tag_With_The_Exact_Name_Goes_Before_One_In_Another_Case()
    {
        var server = new TagServer { Tags = """[{ "handle": "h-lower", "name": "mcp" }, { "handle": "h-exact", "name": "MCP" }]""" };

        await CreateAsync("""{ "notes": [{ "text": "x" }] }""", server, "MCP");

        Assert.Equal(["h-exact"], TagsOf(Assert.Single(server.Objects!)));
    }

    [Fact]
    public async Task A_Tag_The_Record_Already_Has_Is_Not_Added_Twice()
    {
        var server = new TagServer { Tags = """[{ "handle": "h-mcp-0000000001", "name": "MCP" }]""" };

        await CreateAsync("""{ "notes": [{ "text": "x", "tagHandles": ["h-mcp-0000000001"] }] }""", server, "MCP");

        Assert.Equal(["h-mcp-0000000001"], TagsOf(Assert.Single(server.Objects!)));
    }

    [Fact]
    public async Task A_Call_That_Creates_The_Tag_Itself_Uses_That_One()
    {
        var server = new TagServer();

        var result = await CreateAsync("""{ "tags": [{ "name": "mcp" }], "notes": [{ "text": "x" }] }""", server, "MCP");

        Assert.Equal(["/api/objects/"], server.Posts);
        var (tag, note) = (server.Objects![0]!, server.Objects[1]);
        Assert.Null(tag["tag_list"]);
        Assert.Equal([tag["handle"]!.GetValue<string>()], TagsOf(note));
        Assert.Contains("Not linked from any record of this call (1): notes[0].", result);
    }

    [Fact]
    public async Task A_Call_With_Only_Tags_Gets_No_Tag()
    {
        var server = new TagServer();

        var result = await CreateAsync("""{ "tags": [{ "name": "To check" }] }""", server, "MCP");

        Assert.Equal(["/api/objects/"], server.Posts);
        Assert.DoesNotContain("created_tag", result);
    }

    [Fact]
    public async Task Without_The_Setting_The_Records_And_The_Reply_Stay_As_They_Were()
    {
        var server = new TagServer { Tags = """[{ "handle": "h-mcp", "name": "MCP" }]""" };

        var result = await CreateAsync(SourceAndCitation, server, createdTag: null);

        Assert.DoesNotContain("GET /api/tags/", server.Requests);
        Assert.Empty(TagsOf(server.Objects![0]));
        Assert.Equal(["h-todo-000000001"], TagsOf(server.Objects[1]));
        Assert.DoesNotContain("created_tag", result);
        Assert.DoesNotContain("carry the tag", result);
    }

    [Fact]
    public async Task A_Tag_That_Cannot_Be_Created_Stops_The_Call_Before_Any_Record()
    {
        var server = new TagServer { RefuseTag = true };

        var error = await Assert.ThrowsAsync<McpException>(
            () => CreateAsync("""{ "notes": [{ "text": "x" }] }""", server, "MCP"));

        Assert.StartsWith("No record was sent to Gramps Web: the tag \"MCP\"", error.Message);
        Assert.Contains("GRAMPS_CREATED_TAG", error.Message);
        Assert.Contains("Not allowed", error.Message);
        Assert.Null(server.Objects);
    }

    [Fact]
    public async Task Two_Calls_At_Once_Create_One_Tag()
    {
        var server = new TagServer();
        var client = server.Client("MCP");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            CreateRecordsCall.RunAsync($$"""{ "notes": [{ "text": "Note {{i}}" }] }""", client)));

        Assert.Single(server.Posts, "/api/tags/");
        Assert.Equal(4, server.Posts.Count(path => path == "/api/objects/"));
    }

    private static Task<string> CreateAsync(string json, TagServer server, string? createdTag) =>
        CreateRecordsCall.RunAsync(json, server.Client(createdTag));

    private static IEnumerable<string> TagsOf(JsonNode? record) =>
        (record!["tag_list"] as JsonArray ?? []).Select(tag => tag!.GetValue<string>());

    /// <summary>Gramps Web with the tags of <see cref="Tags"/>, to which a POST to /api/tags/ adds one.</summary>
    private sealed class TagServer : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _requests = new();

        public string Tags { get; set; } = "[]";

        public bool RefuseTag { get; init; }

        public IReadOnlyList<string> Requests => [.. _requests];

        public IEnumerable<string> Posts => Requests.Where(r => r.StartsWith("POST ", StringComparison.Ordinal)).Select(r => r[5..]);

        public JsonObject? NewTag { get; private set; }

        /// <summary>The records of the last POST to /api/objects/.</summary>
        public JsonArray? Objects { get; private set; }

        public GrampsApiClient Client(string? createdTag)
        {
            var config = new GrampsConfig("https://created-tag.test", "user", "pass", "tree", CreatedTag: createdTag);
            var http = new HttpClient(this);
            var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
            return new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path.StartsWith("/api/token/", StringComparison.Ordinal))
                return Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}""");
            _requests.Enqueue($"{request.Method} {path}");
            if (request.Method == HttpMethod.Post)
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                if (path == "/api/objects/")
                {
                    Objects = body.AsArray();
                    return Json(CreateRecordsCall.Changes(body).ToJsonString(), HttpStatusCode.Created);
                }

                Assert.Equal("/api/tags/", path);
                if (RefuseTag)
                    return Json("""{"error":{"code":403,"message":"Not allowed"}}""", HttpStatusCode.Forbidden);
                NewTag = body.AsObject();
                NewTag["handle"] = "h-created";
                Tags = new JsonArray(NewTag.DeepClone()).ToJsonString();
                return Json(new JsonArray(new JsonObject
                {
                    ["_class"] = "Tag", ["handle"] = "h-created", ["type"] = "add", ["old"] = null, ["new"] = NewTag.DeepClone()
                }).ToJsonString(), HttpStatusCode.Created);
            }

            if (path == "/api/tags/")
            {
                // The answer holds the tags as they were when asked, so calls that do not wait for each other miss a new one.
                var tags = Tags;
                await Task.Delay(50, cancellationToken);
                return Json(tags);
            }

            return path switch
            {
                "/api/types/default/" => Json("""{ "note_types": ["General"], "source_media_types": ["Unknown", "Book"] }"""),
                "/api/types/custom/" => Json("{}"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }

        private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
