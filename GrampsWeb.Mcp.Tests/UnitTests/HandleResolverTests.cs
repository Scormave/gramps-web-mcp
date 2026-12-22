using System.Net;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

[Collection("HandleCache")]
public class HandleResolverTests
{
    public HandleResolverTests()
    {
        HandleCache.Invalidate();
    }

    [Theory]
    [InlineData("I0001", true)]
    [InlineData("F23", true)]
    [InlineData("P0005", true)]
    [InlineData("E1", true)]
    [InlineData("S999", true)]
    [InlineData("C0001", true)]
    [InlineData("R0001", true)]
    [InlineData("N0001", true)]
    [InlineData("M0001", true)]
    [InlineData("T0001", true)]
    [InlineData("abc123def456789012345678", false)]
    [InlineData("", false)]
    [InlineData("0001", false)]
    [InlineData("II001", false)]
    [InlineData("i0001", false)]
    [InlineData("A", false)]
    [InlineData("I", false)]
    [InlineData("I000000001", true)] // a custom number of digits, such as I%09d
    [InlineData("I000000000000001", false)] // 16 chars
    [InlineData("S_ABC", false)] // a custom format
    public void LooksLikeGrampsId_DetectsCorrectly(string value, bool expected)
    {
        Assert.Equal(expected, HandleResolver.LooksLikeGrampsId(value));
    }

    [Theory]
    [InlineData("102a49c11b31375183b9ad45a991", true)]
    [InlineData("9d11cde4-53e4-4248-a627-ba38e55f051f", true)]
    [InlineData("GNUJQCL9MD64AM56OH", true)]
    [InlineData("0123456789abcde", false)] // 15 chars
    [InlineData("Konstantynopolis", false)] // no digit
    [InlineData("St. Petersburg 1918", false)]
    [InlineData("Warszawa-Śródmieście", false)]
    [InlineData("P0001", false)]
    [InlineData("", false)]
    public void LooksLikeHandle_DetectsCorrectly(string value, bool expected)
    {
        Assert.Equal(expected, HandleResolver.LooksLikeHandle(value));
    }

    [Theory]
    [InlineData("I0001", true)]
    [InlineData("S_ABC", true)]
    [InlineData("SRC-12", true)]
    [InlineData("0044", true)]
    [InlineData("I000000001", true)]
    [InlineData("102a49c11b31375183b9ad45a991", false)]
    [InlineData("GNUJQCL9MD64AM56OH", false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    public void MayBeGrampsId_DetectsCorrectly(string value, bool expected)
    {
        Assert.Equal(expected, HandleResolver.MayBeGrampsId(value));
    }

    [Theory]
    [InlineData('I', "people")]
    [InlineData('F', "families")]
    [InlineData('E', "events")]
    [InlineData('P', "places")]
    [InlineData('S', "sources")]
    [InlineData('C', "citations")]
    [InlineData('R', "repositories")]
    [InlineData('N', "notes")]
    [InlineData('O', "media")]
    [InlineData('M', null)]
    [InlineData('T', null)]
    [InlineData('Z', null)]
    [InlineData('X', null)]
    [InlineData('i', null)]
    public void PrefixToObjectType_MapsCorrectly(char prefix, string? expected)
    {
        Assert.Equal(expected, HandleResolver.PrefixToObjectType(prefix));
    }

    [Fact]
    public async Task ResolveToHandleAsync_ResolvesFromArrayResponse_AndCachesSecondCall()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """
                    [{"handle": "person-handle-abc", "gramps_id": "I0001"}]
                    """
            }
        };
        var client = CreateClient(handler);

        var first = await HandleResolver.ResolveToHandleAsync("I0001", client);
        var second = await HandleResolver.ResolveToHandleAsync("I0001", client);

        Assert.Equal("person-handle-abc", first);
        Assert.Equal("person-handle-abc", second);
        Assert.Equal(1, handler.ListRequestCount("/api/people/"));
    }

    [Theory]
    [InlineData("S_Abc", "S_ABC")]
    [InlineData("S_ABC", "S_Abc")]
    public async Task ResolveToHandleAsync_CachesGrampsIdsThatDifferOnlyByCaseSeparately(string firstId, string secondId)
    {
        var handler = new ResolverRecordingHandler();
        var client = CreateClient(handler);
        Task<string> Resolve(string id) => HandleResolver.ResolveToHandleAsync(id, client, "sources");

        foreach (var id in new[] { firstId, secondId })
        {
            var handle = $"handle-{id}";
            handler.ListResponses["/api/sources/"] = JsonSerializer.Serialize(new[] { new { gramps_id = id, handle } });
            Assert.Equal(handle, await Resolve(id));
        }

        Assert.Equal($"handle-{firstId}", await Resolve(firstId));
        Assert.Equal($"handle-{secondId}", await Resolve(secondId));
        Assert.Equal(2, handler.ListRequestCount("/api/sources/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_IgnoresARecordWithAnotherGrampsId()
    {
        // A server that does not narrow the list by gramps_id returns other records first.
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/sources/"] = """
                    [{"handle": "source-handle-abc", "gramps_id": "S0001"}]
                    """
            }
        };
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync("S_ABC", client, "sources");

        Assert.Equal("S_ABC", result);
    }

    [Fact]
    public async Task ResolveToHandleAsync_ResolvesFromObjectsWrapperResponse()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/families/"] = """
                    {"objects": [{"handle": "family-handle-xyz", "gramps_id": "F0023"}]}
                    """
            }
        };
        var client = CreateClient(handler);

        var handle = await HandleResolver.ResolveToHandleAsync("F0023", client);

        Assert.Equal("family-handle-xyz", handle);
        Assert.Equal(1, handler.ListRequestCount("/api/families/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_PassesThroughOpaqueHandle_WithoutHttp()
    {
        var handler = new ResolverRecordingHandler();
        var client = CreateClient(handler);
        var opaqueHandle = "abc123def456789012345678";

        var result = await HandleResolver.ResolveToHandleAsync(opaqueHandle, client);

        Assert.Equal(opaqueHandle, result);
        Assert.Empty(handler.ListRequests);
    }

    [Fact]
    public async Task ResolveToHandleAsync_ReturnsOriginalId_WhenNotFound_AndDoesNotCache()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = "[]"
            }
        };
        var client = CreateClient(handler);

        var first = await HandleResolver.ResolveToHandleAsync("I0099", client);
        var second = await HandleResolver.ResolveToHandleAsync("I0099", client);

        Assert.Equal("I0099", first);
        Assert.Equal("I0099", second);
        Assert.Equal(2, handler.ListRequestCount("/api/people/"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolveToHandleAsync_ConcurrentRequestsShareOneLookup(bool exists)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ResolverRecordingHandler { ListResponseGate = release.Task };
        const string path = "/api/people/";
        const string record = """[{"gramps_id":"I0099","handle":"person-handle"}]""";
        if (exists)
            handler.ListResponses[path] = record;
        var clients = new[] { CreateClient(handler), CreateClient(handler) };

        var lookups = Enumerable.Range(0, 32)
            .Select(i => HandleResolver.ResolveToHandleAsync("I0099", clients[i % clients.Length]))
            .ToArray();
        release.SetResult();

        var results = await Task.WhenAll(lookups).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.All(results, result => Assert.Equal(exists ? "person-handle" : "I0099", result));
        Assert.Equal(1, handler.ListRequestCount(path));

        handler.ListResponses[path] = record;
        Assert.Equal("person-handle", await HandleResolver.ResolveToHandleAsync("I0099", clients[0]));
        Assert.Equal(exists ? 1 : 2, handler.ListRequestCount(path));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task ResolveToHandleAsync_ReturnsOriginalId_WhenLookupIsRejected_AndDoesNotCache(HttpStatusCode statusCode)
    {
        var handler = new ResolverRecordingHandler
        {
            ListStatusCodes =
            {
                ["/api/events/"] = statusCode
            }
        };
        var client = CreateClient(handler);

        var first = await HandleResolver.ResolveToHandleAsync("E0005", client);
        var second = await HandleResolver.ResolveToHandleAsync("E0005", client);

        Assert.Equal("E0005", first);
        Assert.Equal("E0005", second);
        Assert.Equal(2, handler.ListRequestCount("/api/events/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_PropagatesServerError_AndDoesNotCache()
    {
        var handler = new ResolverRecordingHandler
        {
            ListStatusCodes =
            {
                ["/api/events/"] = HttpStatusCode.InternalServerError
            }
        };
        var client = CreateClient(handler);

        var first = await Assert.ThrowsAsync<GrampsApiException>(
            () => HandleResolver.ResolveToHandleAsync("E0005", client));
        await Assert.ThrowsAsync<GrampsApiException>(
            () => HandleResolver.ResolveToHandleAsync("E0005", client));

        Assert.Equal(HttpStatusCode.InternalServerError, first.StatusCode);
        Assert.Equal(2, handler.ListRequestCount("/api/events/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_PropagatesNetworkError()
    {
        var handler = new ResolverRecordingHandler
        {
            ListExceptions =
            {
                ["/api/people/"] = new HttpRequestException("Connection refused")
            }
        };
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GrampsApiException>(
            () => HandleResolver.ResolveToHandleAsync("I0001", client));

        Assert.Equal(HttpStatusCode.BadGateway, ex.StatusCode);
    }

    [Fact]
    public async Task ResolveToHandleAsync_PropagatesTimeout()
    {
        var handler = new ResolverRecordingHandler
        {
            ListExceptions =
            {
                ["/api/people/"] = new TaskCanceledException("The request timed out.")
            }
        };
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<TaskCanceledException>(
            () => HandleResolver.ResolveToHandleAsync("I0001", client));
    }

    [Fact]
    public async Task ResolveToHandleAsync_ResolvesMediaIdWithOPrefix()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/media/"] = """
                    [{"handle": "media-handle-abc", "gramps_id": "O0001"}]
                    """
            }
        };
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync("O0001", client, "media");

        Assert.Equal("media-handle-abc", result);
        Assert.Equal(1, handler.ListRequestCount("/api/media/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_IsolatesCacheByTreeId()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """
                    [{"handle": "person-handle-tree-a", "gramps_id": "I0001"}]
                    """
            }
        };
        var clientA = CreateClient(handler, treeId: "tree-a");
        var clientB = CreateClient(handler, treeId: "tree-b");

        var handleA = await HandleResolver.ResolveToHandleAsync("I0001", clientA);
        var handleB = await HandleResolver.ResolveToHandleAsync("I0001", clientB);

        Assert.Equal("person-handle-tree-a", handleA);
        Assert.Equal("person-handle-tree-a", handleB);
        Assert.Equal(2, handler.ListRequestCount("/api/people/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_IsolatesCacheByApiUrl()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """
                    [{"handle": "person-handle-server", "gramps_id": "I0001"}]
                    """
            }
        };
        var clientA = CreateClient(handler, apiUrl: "https://gramps-a.test");
        var clientB = CreateClient(handler, apiUrl: "https://gramps-b.test");

        await HandleResolver.ResolveToHandleAsync("I0001", clientA);
        await HandleResolver.ResolveToHandleAsync("I0001", clientB);

        Assert.Equal(2, handler.ListRequestCount("/api/people/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_LooksUpInExpectedType_WhateverThePrefix()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """
                    [{"handle": "person-handle-abc", "gramps_id": "I0001"}]
                    """,
                ["/api/families/"] = "[]"
            }
        };
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync("I0001", client, "families");

        Assert.Equal("I0001", result);
        Assert.Equal(1, handler.ListRequestCount("/api/families/"));
        Assert.Equal(0, handler.ListRequestCount("/api/people/"));
    }

    [Fact]
    public async Task ResolveToHandleAsync_ResolvesCustomFormatId_InExpectedType()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/sources/"] = """
                    [{"handle": "source-handle-abc", "gramps_id": "S_ABC"}]
                    """
            }
        };
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync("S_ABC", client, "sources");

        Assert.Equal("source-handle-abc", result);
        var request = Assert.Single(handler.ListRequests);
        Assert.Contains("gramps_id=S_ABC", request.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveToHandleAsync_DoesNotLookUpCustomFormatId_WithoutExpectedType()
    {
        var handler = new ResolverRecordingHandler();
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync("S_ABC", client);

        Assert.Equal("S_ABC", result);
        Assert.Empty(handler.ListRequests);
    }

    [Fact]
    public async Task ResolveToHandleAsync_CachesEachTypeSeparately()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """
                    [{"handle": "person-handle-abc", "gramps_id": "X1"}]
                    """,
                ["/api/families/"] = """
                    [{"handle": "family-handle-xyz", "gramps_id": "X1"}]
                    """
            }
        };
        var client = CreateClient(handler);

        for (var round = 0; round < 2; round++)
        {
            Assert.Equal("person-handle-abc", await HandleResolver.ResolveToHandleAsync("X1", client, "people"));
            Assert.Equal("family-handle-xyz", await HandleResolver.ResolveToHandleAsync("X1", client, "families"));
        }

        Assert.Equal(1, handler.ListRequestCount("/api/people/"));
        Assert.Equal(1, handler.ListRequestCount("/api/families/"));
    }

    [Theory]
    [InlineData("102a49c11b31375183b9ad45a991", "sources")]
    [InlineData("T0001", "tags")]
    [InlineData("my-tag", "tags")]
    [InlineData("T0001", null)]
    public async Task ResolveToHandleAsync_DoesNotLookUpHandlesOrTags(string value, string? expectedObjectType)
    {
        var handler = new ResolverRecordingHandler();
        var client = CreateClient(handler);

        var result = await HandleResolver.ResolveToHandleAsync(value, client, expectedObjectType);

        Assert.Equal(value, result);
        Assert.Empty(handler.ListRequests);
    }

    [Fact]
    public async Task FindHandleAsync_Looks_Up_The_Id_Among_Records_Of_The_Given_Type_Whatever_Its_Prefix()
    {
        var handler = new ResolverRecordingHandler
        {
            ListResponses =
            {
                ["/api/people/"] = """[{"handle": "person-handle", "gramps_id": "I0001"}]""",
                ["/api/notes/"] = """[{"handle": "note-handle", "gramps_id": "I0001"}]"""
            }
        };
        var client = CreateClient(handler);

        Assert.Equal("note-handle", await HandleResolver.FindHandleAsync("I0001", "notes", client));
        Assert.Equal("person-handle", await HandleResolver.FindHandleAsync("I0001", "people", client));
        Assert.Equal("note-handle", await HandleResolver.FindHandleAsync("I0001", "notes", client));

        Assert.Equal(1, handler.ListRequestCount("/api/notes/"));
        Assert.Equal(1, handler.ListRequestCount("/api/people/"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task FindHandleAsync_Returns_Null_When_No_Record_Has_The_Id(HttpStatusCode? statusCode)
    {
        var handler = new ResolverRecordingHandler();
        if (statusCode is { } code)
            handler.ListStatusCodes["/api/events/"] = code;
        var client = CreateClient(handler);

        Assert.Null(await HandleResolver.FindHandleAsync("E0099", "events", client));
        Assert.Null(await HandleResolver.FindHandleAsync("E0099", "events", client));
        Assert.Equal(2, handler.ListRequestCount("/api/events/"));
    }

    [Fact]
    public async Task FindHandleAsync_Returns_Null_For_A_Tag_Without_A_Request()
    {
        var handler = new ResolverRecordingHandler();
        var client = CreateClient(handler);

        Assert.Null(await HandleResolver.FindHandleAsync("T0001", "tags", client));
        Assert.Empty(handler.ListRequests);
    }

    private static GrampsApiClient CreateClient(
        ResolverRecordingHandler handler,
        string apiUrl = "https://gramps-web.test",
        string treeId = "tree")
    {
        var config = new GrampsConfig(
            ApiUrl: apiUrl,
            Username: "user",
            Password: "pass",
            TreeId: treeId);

        var tokenProvider = new GrampsAuthTokenProvider(
            new HttpClient(handler),
            config,
            NullLogger<GrampsAuthTokenProvider>.Instance);

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(apiUrl)
        };

        return new GrampsApiClient(
            httpClient,
            config,
            NullLogger<GrampsApiClient>.Instance,
            tokenProvider);
    }

    private sealed class ResolverRecordingHandler : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<RecordedRequest> _requests = [];

        public Dictionary<string, string> ListResponses { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HttpStatusCode> ListStatusCodes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Exception> ListExceptions { get; } = new(StringComparer.Ordinal);

        public Task ListResponseGate { get; init; } = Task.CompletedTask;

        public IReadOnlyList<RecordedRequest> ListRequests
        {
            get
            {
                lock (_gate)
                {
                    return _requests
                        .Where(r => r.Method == HttpMethod.Get && r.Path.Contains("gramps_id=", StringComparison.Ordinal))
                        .ToList();
                }
            }
        }

        public int ListRequestCount(string pathPrefix)
        {
            lock (_gate)
            {
                return _requests.Count(r =>
                    r.Method == HttpMethod.Get &&
                    r.Path.StartsWith(pathPrefix, StringComparison.Ordinal) &&
                    r.Path.Contains("gramps_id=", StringComparison.Ordinal));
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            lock (_gate)
            {
                _requests.Add(new RecordedRequest(request.Method, path, body));
            }

            if (request.Method == HttpMethod.Post && path.StartsWith("/api/token/", StringComparison.Ordinal))
            {
                return JsonResponse("""
                    {
                      "access_token": "token",
                      "refresh_token": "refresh",
                      "expires_in": 900
                    }
                    """);
            }

            if (request.Method == HttpMethod.Get && path.Contains("gramps_id=", StringComparison.Ordinal))
            {
                await ListResponseGate.WaitAsync(cancellationToken);
                var listPath = path.Split('?')[0];
                if (ListExceptions.TryGetValue(listPath, out var exception))
                    throw exception;

                if (ListStatusCodes.TryGetValue(listPath, out var statusCode))
                {
                    return new HttpResponseMessage(statusCode)
                    {
                        Content = new StringContent("error", Encoding.UTF8, "text/plain")
                    };
                }

                if (ListResponses.TryGetValue(listPath, out var json))
                    return JsonResponse(json);

                return JsonResponse("[]");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("not found", Encoding.UTF8, "text/plain")
            };
        }

        private static HttpResponseMessage JsonResponse(string json)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Path, string? Body);
}
