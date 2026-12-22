using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

[Collection(GrampsWebCollection.Name)]
public sealed class ConcurrentUpdateTests(GrampsWebFixture gramps)
{
    [IntegrationFact]
    public async Task UpdateNote_RejectsAStaleAppendFromAnotherServer()
    {
        var other = gramps.Session;
        var note = await other.CreateAsync("notes", new { text = "Initial finding" });
        var pause = new PauseAfterRead($"/api/notes/{note.Handle}");
        await using var first = await McpSession.StartAsync(gramps.Config, apiHandler: () => pause);

        var pending = first.CallToolAsync("update_note", new { identifier = note.Handle, appendText = "First edit" });
        try
        {
            await pause.Read.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await other.CallAsync("update_note", new { identifier = note.Handle, appendText = "Second edit" });
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        var reply = await pending;
        var stored = await other.CallAsync("get_records", new { identifiers = new[] { note.Handle }, objectType = "note" });
        Assert.Contains("Second edit", stored);
        Assert.DoesNotContain("First edit", stored);
        Assert.True(reply.IsError, McpSession.TextOf(reply));
        Assert.Contains("get_records", McpSession.TextOf(reply));
        if (gramps.ApiVersion >= new Version(3, 26))
        {
            Assert.Equal(1, pause.PutCount);
            Assert.NotNull(pause.ReadETag);
            Assert.Equal(pause.ReadETag, pause.IfMatch);
            Assert.Equal(HttpStatusCode.PreconditionFailed, pause.PutStatus);
        }
        else
            Assert.Equal(0, pause.PutCount);

        // An explicit retry reads the new version and appends to the second client's edit.
        await first.CallAsync("update_note", new { identifier = note.Handle, appendText = "First edit" });
        var retried = await other.CallAsync("get_records", new { identifiers = new[] { note.Handle }, objectType = "note" });
        Assert.Contains("Initial finding\nSecond edit\nFirst edit", retried.ReplaceLineEndings("\n"));
    }

    [IntegrationFact]
    public async Task UpdatePersonAndFamily_SaveWhenAProxyAsksForCompressedReads()
    {
        var other = gramps.Session;
        var surname = TestNames.Surname();
        var father = await other.CreateAsync("people", new { primaryName = new { first = "Ivan", surname }, gender = "male" });
        // Gramps Web compresses a response from 500 bytes; a family with only a father is shorter.
        var family = await other.CreateAsync("families", new
        {
            fatherHandle = father.Handle,
            attributes = new[] { "Description: " + new string('x', 500) }
        });
        var proxy = new CompressingProxy();
        await using var session = await McpSession.StartAsync(gramps.Config, apiHandler: () => proxy);

        await session.CallAsync("update_person", new { identifier = father.Handle, gender = "unknown" });
        await session.CallAsync("update_family", new { identifier = family.Handle, relationshipType = "Married" });

        Assert.Contains("Gender:    Unknown", await other.CallAsync("get_records", new { identifiers = new[] { father.GrampsId } }));
        Assert.Contains("Married", await other.CallAsync("get_records", new { identifiers = new[] { family.GrampsId } }));
        if (gramps.ApiVersion >= new Version(3, 26))
        {
            // The reads were compressed, so their tags carried the coding; the saves sent the bare hash.
            Assert.Equal(2, proxy.Saves.Count);
            Assert.All(proxy.Saves, save =>
            {
                Assert.EndsWith(":gzip\"", save.ReadETag);
                Assert.Equal(save.ReadETag.Replace(":gzip", ""), save.IfMatch);
            });
        }
    }

    /// <summary>
    /// Stands in for a proxy or CDN that asks Gramps Web for gzip and passes the response on decompressed,
    /// keeping its ETag; records each PUT's If-Match with the tag of the last compressed read of that path.
    /// </summary>
    private sealed class CompressingProxy : DelegatingHandler
    {
        private readonly Dictionary<string, string> _readETags = [];

        public List<(string ReadETag, string? IfMatch)> Saves { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            var response = await base.SendAsync(request, token);
            if (response.Content.Headers.ContentEncoding.Contains("gzip"))
            {
                await using var gzip = new GZipStream(await response.Content.ReadAsStreamAsync(token), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                await gzip.CopyToAsync(plain, token);
                var content = new ByteArrayContent(plain.ToArray());
                content.Headers.ContentType = response.Content.Headers.ContentType;
                response.Content = content;
                if (request.Method == HttpMethod.Get && response.Headers.ETag is { } etag)
                    _readETags[request.RequestUri!.PathAndQuery] = etag.ToString();
            }
            if (request.Method == HttpMethod.Put && _readETags.TryGetValue(request.RequestUri!.PathAndQuery, out var read))
                Saves.Add((read, request.Headers.IfMatch.SingleOrDefault()?.ToString()));
            return response;
        }
    }

    private sealed class PauseAfterRead(string path) : DelegatingHandler
    {
        public TaskCompletionSource Read { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? ReadETag { get; private set; }
        public string? IfMatch { get; private set; }
        public HttpStatusCode? PutStatus { get; private set; }
        public int PutCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = await base.SendAsync(request, token);
            if (request.RequestUri!.AbsolutePath == path)
            {
                if (request.Method == HttpMethod.Get && !Read.Task.IsCompleted)
                {
                    ReadETag = response.Headers.ETag?.ToString();
                    Read.SetResult();
                    await Resume.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
                }
                if (request.Method == HttpMethod.Put)
                {
                    PutCount++;
                    IfMatch = request.Headers.IfMatch.SingleOrDefault()?.ToString();
                    PutStatus = response.StatusCode;
                }
            }
            return response;
        }
    }
}
