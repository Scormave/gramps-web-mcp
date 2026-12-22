using System.Net.Http.Headers;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Exceptions;
using Microsoft.Extensions.Logging;

namespace GrampsWeb.Mcp.Health;

/// <summary>
/// Verifies that the configured Gramps Web API is reachable, accepts credentials and is not older than
/// <see cref="GrampsServerVersion.Minimum"/>. The token comes from
/// the shared <see cref="GrampsAuthTokenProvider"/>, so a check logs in only when the cached token is
/// missing, expiring, or rejected; Gramps Web rate-limits its token route. The metadata it reads seeds
/// <see cref="GrampsMetadataCache"/>, so the first write with the same token needs no tree check request.
/// </summary>
public sealed class GrampsHealthService
{
    private readonly HttpClient _httpClient;
    private readonly GrampsConfig _config;
    private readonly GrampsAuthTokenProvider _tokenProvider;
    private readonly ILogger<GrampsHealthService> _logger;
    private readonly GrampsMetadataCache? _metadataCache;

    public GrampsHealthService(
        HttpClient httpClient,
        GrampsConfig config,
        GrampsAuthTokenProvider tokenProvider,
        ILogger<GrampsHealthService> logger,
        GrampsMetadataCache? metadataCache = null)
    {
        _httpClient = httpClient;
        _config = config;
        _tokenProvider = tokenProvider;
        _logger = logger;
        _metadataCache = metadataCache;

        _httpClient.BaseAddress = new Uri(_config.ApiUrl);
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<GrampsConnectivityStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (accessToken, body) = await GetMetadataAsync(cancellationToken);
            var metadata = GrampsServerMetadata.Parse(body);
            _metadataCache?.Set(accessToken, metadata);
            return GrampsConnectivityStatus.FromMetadata(_config, metadata);
        }
        catch (Exception ex) when (ex is GrampsApiException or HttpRequestException or TaskCanceledException
                                       or JsonException or InvalidOperationException)
        {
            _logger.LogDebug(ex, "Gramps Web connectivity check failed for {ApiUrl}", _config.ApiUrl);

            return new GrampsConnectivityStatus(
                IsHealthy: false,
                ApiUrl: _config.ApiUrl,
                ConfiguredTreeId: _config.TreeId,
                Error: ex.Message);
        }
    }

    /// <summary>The metadata body and the access token that read it.</summary>
    private async Task<(string AccessToken, string Body)> GetMetadataAsync(CancellationToken cancellationToken)
    {
        var accessToken = await _tokenProvider.GetAccessTokenAsync();
        if (await ReadMetadataAsync(accessToken, cancellationToken) is { } body)
            return (accessToken, body);

        // The server rejected the cached token, e.g. after its SECRET_KEY changed: replace it once.
        accessToken = await _tokenProvider.ReplaceRejectedAccessTokenAsync(accessToken);
        return (accessToken, await ReadMetadataAsync(accessToken, cancellationToken)
                             ?? throw new InvalidOperationException("Failed to read metadata: the access token was rejected"));
    }

    /// <summary>
    /// The metadata body, or null when the server rejects the token; see
    /// <see cref="GrampsAuthTokenProvider.IsRejectedAccessTokenAsync"/>.
    /// </summary>
    private async Task<string?> ReadMetadataAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/metadata/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (await GrampsAuthTokenProvider.IsRejectedAccessTokenAsync(response))
            return null;
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Failed to read metadata: {response.StatusCode}");

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
