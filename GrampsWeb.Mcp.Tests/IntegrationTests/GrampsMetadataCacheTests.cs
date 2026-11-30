using System.Net;
using System.Text;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Health;
using GrampsWeb.Mcp.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GrampsWeb.Mcp.Tests.IntegrationTests;

public class GrampsMetadataCacheTests
{
    [Fact]
    public async Task The_Health_Check_The_Version_Lookup_And_Writes_Share_One_Metadata_Request()
    {
        var requests = new List<(string Method, string Path)>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGrampsMcpCore(new GrampsConfig(
            ApiUrl: "https://gramps.example", Username: "user", Password: "secret", TreeId: "tree"));
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(requests)));
        using var provider = services.BuildServiceProvider();

        Assert.True((await provider.GetRequiredService<GrampsHealthService>().CheckAsync()).IsHealthy);
        Assert.Equal("3.25.2", await provider.GetRequiredService<GrampsApiClient>().ReadServerVersionAsync());
        await provider.GetRequiredService<GrampsApiClient>().PostMutationAsync("/api/people/", new { }, "Person");
        await provider.GetRequiredService<GrampsApiClient>().PutMutationAsync("/api/people/handle", new { });

        Assert.Equal(new[]
        {
            ("POST", "/api/token/"),
            ("GET", "/api/metadata/"),
            ("POST", "/api/people/"),
            ("PUT", "/api/people/handle")
        }, requests);
    }

    private sealed class RecordingHandler(List<(string Method, string Path)> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add((request.Method.Method, path));
            var json = path switch
            {
                "/api/token/" => """{"access_token":"access","refresh_token":"refresh","expires_in":900}""",
                "/api/metadata/" => """{"database":{"id":"tree"},"gramps_webapi":{"version":"3.25.2"}}""",
                _ => "{}"
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
