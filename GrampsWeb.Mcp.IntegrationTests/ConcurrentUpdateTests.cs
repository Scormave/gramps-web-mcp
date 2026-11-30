using System.Net;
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
