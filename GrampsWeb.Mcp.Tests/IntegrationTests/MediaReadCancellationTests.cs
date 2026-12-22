using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Resources;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GrampsWeb.Mcp.Tests.IntegrationTests;

public class MediaReadCancellationTests
{
    private const string Handle = "0123456789abcdef";
    private const string FilePath = "/api/media/" + Handle + "/file";

    [Theory]
    [InlineData(200)]
    [InlineData(401)]
    [InlineData(500)]
    public Task DeadlineStopsAResponseThatStallsAfterTheFirstBytes(int status) =>
        CheckStalledReadAsync(status, cancel: false, (client, _, token) => client.GetBytesAsync(FilePath, 1024, token));

    [Theory]
    [InlineData("tool", "file")]
    [InlineData("tool", "thumbnail")]
    [InlineData("resource", "file")]
    [InlineData("resource", "thumbnail")]
    public Task CallerCanCancelAfterTheFirstBytes(string entryPoint, string mode) =>
        CheckStalledReadAsync(200, cancel: true, (client, config, token) => (entryPoint, mode) switch
        {
            ("resource", "file") => GrampsResources.GetMediaFile(Handle, client, config, token),
            ("resource", "thumbnail") => GrampsResources.GetMediaThumbnail(Handle, 64, client, config, token),
            _ => MediaTools.GetMediaImage(Handle, mode, client: client, config: config, cancellationToken: token)
        });

    [Fact]
    public async Task MetadataAndFileShareOneDeadline()
    {
        var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree", MediaResourcesEnabled: true);
        var handler = new SlowMediaHandler();
        using var http = new HttpClient(handler);
        var auth = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
        var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, auth);
        http.Timeout = TimeSpan.FromSeconds(2);

        var error = await Assert.ThrowsAsync<McpException>(() => GrampsResources.GetMediaFile(Handle, client, config));
        Assert.Contains("timed out after 2 seconds", error.Message);
        Assert.True(handler.FileRequested);
    }

    private sealed class SlowMediaHandler : HttpMessageHandler
    {
        public bool FileRequested { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/token/")
                return new() { Content = new StringContent("""{"access_token":"token","expires_in":900}""") };

            FileRequested = request.RequestUri.AbsolutePath == FilePath;
            // Each request fits within two seconds. The metadata and file together do not.
            await Task.Delay(TimeSpan.FromMilliseconds(1300), cancellationToken);
            return new() { Content = FileRequested ? new ByteArrayContent([1, 2, 3])
                : new StringContent("""{"handle":"0123456789abcdef","mime":"image/png"}""") };
        }
    }

    private static async Task CheckStalledReadAsync(int status, bool cancel,
        Func<GrampsApiClient, GrampsConfig, CancellationToken, Task> startRead)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        await using var server = builder.Build();
        server.Urls.Add("http://127.0.0.1:0");
        var sentPrefix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MapPost("/api/token/", () => Results.Json(new { access_token = "token", expires_in = 900 }));
        server.MapGet("/api/media/" + Handle, () => Results.Json(new { handle = Handle, mime = "image/png" }));
        server.MapGet(FilePath, async context =>
        {
            context.Response.StatusCode = status;
            context.Response.ContentLength = 100;
            await context.Response.Body.WriteAsync(new byte[] { 1, 2, 3 });
            await context.Response.Body.FlushAsync();
            sentPrefix.SetResult();
            using var registration = context.RequestAborted.Register(() => disconnected.TrySetResult());
            await finish.Task;
        });
        await server.StartAsync();
        try
        {
            var config = new GrampsConfig(server.Urls.Single(), "user", "pass", "tree", MediaResourcesEnabled: true);
            using var authHttp = new HttpClient();
            using var http = new HttpClient();
            var auth = new GrampsAuthTokenProvider(authHttp, config, NullLogger<GrampsAuthTokenProvider>.Instance);
            var client = new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, auth);
            if (!cancel)
                http.Timeout = TimeSpan.FromSeconds(1);
            using var caller = new CancellationTokenSource();
            var read = startRead(client, config, caller.Token);

            await sentPrefix.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cancel)
            {
                caller.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            else
            {
                var error = await Assert.ThrowsAsync<TimeoutException>(() => read.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Contains("Reading media from Gramps Web timed out", error.Message);
            }
            await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            finish.TrySetResult();
            await server.StopAsync();
        }
    }
}
