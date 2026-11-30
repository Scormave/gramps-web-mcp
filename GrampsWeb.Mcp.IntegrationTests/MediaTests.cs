using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>Uploading media files from the upload folder and reading them back.</summary>
[Collection(GrampsWebCollection.Name)]
public sealed class MediaTests(GrampsWebFixture gramps)
{
    private McpSession Session => gramps.Session;

    [IntegrationFact]
    public async Task CreateMedia_UploadsFileAndAttachesIt()
    {
        var person = await Session.CreateAsync("create_person", new { primaryName = new { first = "Ivan", surname = TestNames.Surname() } });
        var file = gramps.WriteUpload(".png", TestImages.Png());

        var media = await Session.CreateAsync("create_media", new
        {
            filePath = file,
            description = "Birth record",
            attachTo = new[] { person.GrampsId }
        });

        Assert.Equal("created", media.Action);
        Assert.Equal("\"image/png\"", McpSession.Header(media.Text, "mime"));
        Assert.Equal($"[\"{person.GrampsId}\"]", McpSession.Header(media.Text, "attached_to"));
        var stored = await Session.CallAsync("get_object", new { identifier = person.GrampsId });
        Assert.Contains($"[image] Birth record", stored);
        Assert.Contains(media.Handle, stored);
    }

    [IntegrationFact]
    public async Task CreateMedia_SameFileAgain_ReusesTheRecord()
    {
        var bytes = TestImages.Png();
        var first = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", bytes) });

        var second = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", bytes) });

        Assert.Equal("existing", second.Action);
        Assert.Equal(first.Handle, second.Handle);
        Assert.Contains("same MD5 checksum", second.Text);
    }

    [IntegrationFact]
    public async Task PrivateUpload_RejectsAnExistingPublicFileBeforeAttachingOrReplacing()
    {
        var person = await Session.CreateAsync("create_person", new { primaryName = new { surname = TestNames.Surname() } });
        var bytes = TestImages.Png();
        var path = gramps.WriteUpload(".png", bytes);
        var existing = await Session.CreateAsync("create_media", new { filePath = path, description = "Public scan" });
        var original = TestImages.Png();
        var target = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", original) });

        var create = await Session.CallErrorAsync("create_media", new { filePath = path, isPrivate = true, attachTo = new[] { person.Handle } });
        var update = await Session.CallErrorAsync("update_media", new { handle = target.Handle, filePath = path, isPrivate = true });

        Assert.Contains("public", create);
        Assert.Contains(existing.GrampsId, create);
        Assert.Contains("public", update);
        var owner = await Session.CallAsync("get_object", new { identifier = person.GrampsId });
        Assert.DoesNotContain(existing.Handle, owner);
        // read_media itself refuses private records, even for the tree owner.
        Assert.Equal(bytes, (await ReadImageAsync(new { handle = existing.Handle, mode = "file" })).DecodedData.ToArray());
        Assert.Equal(original, (await ReadImageAsync(new { handle = target.Handle, mode = "file" })).DecodedData.ToArray());

        // Imported trees can also have a private alias that sorts before the public record.
        using var http = await SignInAsync(GrampsWebFixture.OwnerName, gramps.OwnerPassword);
        var record = await http.GetFromJsonAsync<JsonElement>($"/api/media/{existing.Handle}");
        var alias = new
        {
            _class = "Media", handle = Guid.NewGuid().ToString("N"), gramps_id = "A" + existing.GrampsId,
            @private = true, path = record.GetProperty("path").GetString(), mime = "image/png",
            checksum = record.GetProperty("checksum").GetString()
        };
        using var imported = await http.PostAsJsonAsync("/api/objects/", new[] { alias });
        imported.EnsureSuccessStatusCode();
        var conflict = await Session.CallErrorAsync("create_media", new { filePath = path, isPrivate = true });
        Assert.Contains($"public media {existing.GrampsId}", conflict);
    }

    [IntegrationFact]
    public async Task CreatePrivateMedia_ResumesAnInterruptedUpload() => await CheckPrivateTransferAsync(replace: false);

    [IntegrationFact]
    public async Task UpdateMedia_MakesTheOldFilePrivateBeforeSendingItsReplacement() => await CheckPrivateTransferAsync(replace: true);

    private async Task CheckPrivateTransferAsync(bool replace)
    {
        using var owner = await SignInAsync(GrampsWebFixture.OwnerName, gramps.OwnerPassword);
        var guestName = TestNames.Unique("guest");
        var password = Guid.NewGuid().ToString();
        using var created = await owner.PostAsJsonAsync($"/api/users/{guestName}/",
            new { password, email = $"{guestName}@example.com", full_name = "Test guest", role = 0, tree = gramps.TreeId });
        created.EnsureSuccessStatusCode();
        using var guest = await SignInAsync(guestName, password);
        var oldFile = TestImages.Png();
        var original = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", oldFile) });
        Assert.Equal(oldFile, await guest.GetByteArrayAsync($"/api/media/{original.Handle}/file"));

        var bytes = TestImages.Png();
        var path = gramps.WriteUpload(".png", bytes);
        var caption = TestNames.Unique("private");
        var tool = replace ? "update_media" : "create_media";
        object args = replace
            ? new { handle = original.Handle, filePath = path, isPrivate = true, description = caption }
            : new { filePath = path, isPrivate = true, description = caption, date = "1890" };
        var interruption = new InterruptFileUpload();
        await using var interrupted = await McpSession.StartAsync(gramps.Config, apiHandler: () => interruption);
        var error = await interrupted.CallErrorAsync(tool, args);
        Assert.Contains("test interruption", error);
        var fileUrl = Assert.IsType<string>(interruption.FileUrl);
        var recordUrl = fileUrl[..^"/file".Length];
        if (replace)
            Assert.Equal($"/api/media/{original.Handle}", recordUrl);
        var pending = await owner.GetFromJsonAsync<JsonElement>(recordUrl);
        Assert.True(pending.GetProperty("private").GetBoolean());
        if (replace)
            Assert.Equal(oldFile, await owner.GetByteArrayAsync(fileUrl));
        else
        {
            Assert.Equal(caption, pending.GetProperty("desc").GetString());
            using var missing = await owner.GetAsync(fileUrl);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        await AssertHiddenFromGuestAsync(guest, fileUrl, pending.GetProperty("handle").GetString()!);

        var retry = await Session.CallAsync(tool, args);
        Assert.Equal(pending.GetProperty("handle").GetString(), McpSession.Header(retry, "handle"));
        Assert.Equal(bytes, await owner.GetByteArrayAsync(fileUrl));
        await AssertHiddenFromGuestAsync(guest, fileUrl, pending.GetProperty("handle").GetString()!);
        var saved = await owner.GetFromJsonAsync<JsonElement>(recordUrl);
        Assert.True(saved.GetProperty("private").GetBoolean());
        Assert.Equal(caption, saved.GetProperty("desc").GetString());
        if (!replace)
        {
            Assert.Equal(1890, saved.GetProperty("date").GetProperty("dateval")[2].GetInt32());
            var repeated = await Session.CreateAsync(tool, args);
            Assert.Equal("existing", repeated.Action);
            Assert.Equal(pending.GetProperty("handle").GetString(), repeated.Handle);
            var records = await owner.GetFromJsonAsync<JsonElement>("/api/media/?keys=handle,checksum");
            Assert.Single(records.EnumerateArray(), m => m.GetProperty("checksum").GetString() == saved.GetProperty("checksum").GetString());
        }
    }

    private async Task AssertHiddenFromGuestAsync(HttpClient guest, string fileUrl, string handle)
    {
        var visible = await guest.GetFromJsonAsync<JsonElement>("/api/media/?keys=handle");
        Assert.DoesNotContain(visible.EnumerateArray(), m => m.GetProperty("handle").GetString() == handle);
        using var response = await guest.GetAsync(fileUrl);
        // Older file endpoints can return 500 when the privacy filter hides their media object.
        if (gramps.ApiVersion < new Version(3, 26) && response.StatusCode == HttpStatusCode.InternalServerError)
            Assert.Contains("Internal Server Error", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        else
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual("image/png", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(-1, body.AsSpan().IndexOf("PNG\r\n\u001a\n"u8));
    }

    private async Task<HttpClient> SignInAsync(string username, string password)
    {
        var http = new HttpClient(new TokenRoutePacer(new TokenRequestLog(), new HttpClientHandler())) { BaseAddress = new Uri(gramps.ApiUrl) };
        using var response = await http.PostAsJsonAsync("/api/token/", new { username, password });
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());
        return http;
    }

    private sealed class InterruptFileUpload : DelegatingHandler
    {
        public string? FileUrl { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Put && request.RequestUri!.AbsolutePath.EndsWith("/file", StringComparison.Ordinal))
            {
                FileUrl = request.RequestUri.AbsolutePath;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("test interruption") });
            }
            return base.SendAsync(request, cancellationToken);
        }
    }

    [IntegrationFact]
    public async Task ReadMedia_TimesOutWhenOnlyTheFilePrefixArrives()
    {
        var bytes = TestImages.Png();
        var media = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", bytes) });
        var stall = new StallFirstFileRead();
        await using var session = await McpSession.StartAsync(gramps.Config, apiHandler: () => stall);
        var args = new { handle = media.GrampsId, mode = "file" };

        var error = await session.CallErrorAsync("read_media", args);
        Assert.Contains("Reading media from Gramps Web timed out after 30 seconds", error);
        Assert.Equal(bytes[..8], stall.Prefix);
        var retry = await session.CallToolAsync("read_media", args);
        Assert.Equal(bytes, Assert.IsType<ImageContentBlock>(Assert.Single(retry.Content)).DecodedData.ToArray());
    }

    [IntegrationFact]
    public async Task ReadMedia_McpCancellationStopsTheStalledDownload()
    {
        var media = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", TestImages.Png()) });
        var stall = new StallFirstFileRead();
        await using var session = await McpSession.StartAsync(gramps.Config, apiHandler: () => stall);
        using var caller = new CancellationTokenSource();
        var read = session.Client.CallToolAsync("read_media",
            new Dictionary<string, object?> { ["handle"] = media.Handle, ["mode"] = "thumbnail" }, cancellationToken: caller.Token);

        await stall.WaitingForBytes.Task.WaitAsync(TimeSpan.FromSeconds(10));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.AsTask());
        await stall.StreamCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // Deliver the real response headers and the first eight bytes, then withhold the rest until cancellation.
    private sealed class StallFirstFileRead : DelegatingHandler
    {
        public byte[]? Prefix { get; private set; }
        public TaskCompletionSource WaitingForBytes { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StreamCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (Prefix == null && request.RequestUri!.AbsolutePath.EndsWith("/file", StringComparison.Ordinal))
            {
                response.EnsureSuccessStatusCode();
                using var original = response.Content;
                var stream = await original.ReadAsStreamAsync(cancellationToken);
                var prefix = new byte[8];
                await stream.ReadExactlyAsync(prefix, cancellationToken);
                var partial = new StreamContent(new StalledStream(prefix, this));
                foreach (var header in original.Headers)
                    partial.Headers.TryAddWithoutValidation(header.Key, header.Value);
                response.Content = partial;
                Prefix = prefix;
            }
            return response;
        }
    }

    private sealed class StalledStream(byte[] prefix, StallFirstFileRead stall) : MemoryStream(prefix)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length)
            {
                stall.WaitingForBytes.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    stall.StreamCancelled.TrySetResult();
                    throw;
                }
            }
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    [IntegrationFact]
    public async Task CreateMedia_AttachesRegion()
    {
        var person = await Session.CreateAsync("create_person", new { primaryName = new { first = "Anna", surname = TestNames.Surname() } });

        var media = await Session.CreateAsync("create_media", new
        {
            filePath = gramps.WriteUpload(".png", TestImages.Png()),
            attachTo = new object[] { new { @ref = person.GrampsId, region = new[] { 10, 20, 60, 80 } } }
        });

        var stored = await Session.CallAsync("get_object", new { identifier = person.GrampsId });
        Assert.Contains(media.Handle, stored);
        Assert.Contains("10, 20, 60, 80", stored);
    }

    [IntegrationFact]
    public async Task CreateMedia_OutsideUploadFolder_IsRefused()
    {
        var outside = Path.Combine(Path.GetTempPath(), TestNames.Unique("outside") + ".png");
        await File.WriteAllBytesAsync(outside, TestImages.Png());
        try
        {
            var error = await Session.CallErrorAsync("create_media", new { filePath = outside });

            Assert.Contains("is outside the upload folders", error);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [IntegrationFact]
    public async Task ReadMedia_ReturnsThumbnailFileAndRegion()
    {
        var bytes = TestImages.Png(width: 200, height: 120);
        var media = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", bytes) });

        var thumbnail = await ReadImageAsync(new { handle = media.Handle });
        Assert.Equal("image/jpeg", thumbnail.MimeType);

        var file = await ReadImageAsync(new { handle = media.Handle, mode = "file" });
        Assert.Equal("image/png", file.MimeType);
        Assert.Equal(bytes, file.DecodedData.ToArray());

        var region = await ReadImageAsync(new { handle = media.Handle, region = new[] { 0, 0, 50, 50 } });
        Assert.Equal("image/jpeg", region.MimeType);
    }

    [IntegrationFact]
    public async Task MediaFileResource_ReturnsOriginalBytes()
    {
        var bytes = TestImages.Png();
        var media = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", bytes) });

        var resource = await Session.Client.ReadResourceAsync($"gramps://media/{media.Handle}/file");

        var blob = Assert.IsType<BlobResourceContents>(Assert.Single(resource.Contents));
        Assert.Equal("image/png", blob.MimeType);
        Assert.Equal(bytes, blob.DecodedData.ToArray());
    }

    [IntegrationFact]
    public async Task UpdateMedia_ReplacesTheFile()
    {
        var media = await Session.CreateAsync("create_media", new { filePath = gramps.WriteUpload(".png", TestImages.Png()), description = "Scan" });
        var replacement = TestImages.Png(width: 32, height: 32);

        await Session.CallAsync("update_media", new { handle = media.Handle, filePath = gramps.WriteUpload(".png", replacement) });

        var file = await ReadImageAsync(new { handle = media.Handle, mode = "file" });
        Assert.Equal(replacement, file.DecodedData.ToArray());
        var stored = await Session.CallAsync("get_object", new { identifier = media.GrampsId });
        Assert.Contains("Scan", stored);
    }

    private async Task<ImageContentBlock> ReadImageAsync(object arguments)
    {
        var result = await Session.CallToolAsync("read_media", arguments);
        Assert.False(result.IsError == true, McpSession.TextOf(result));
        return Assert.Single(result.Content.OfType<ImageContentBlock>());
    }
}
