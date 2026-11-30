using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Serialization;
using Microsoft.Extensions.Logging;

namespace GrampsWeb.Mcp.Client;

/// <summary>
/// Shared JWT token cache for Gramps API clients.
/// </summary>
public sealed class GrampsAuthTokenProvider
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RefreshSkew = TimeSpan.FromMinutes(2);

    private readonly HttpClient _httpClient;
    private readonly GrampsConfig _config;
    private readonly ILogger<GrampsAuthTokenProvider> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private string? _accessToken;
    private string? _refreshToken;
    private DateTime _tokenExpiration = DateTime.MinValue;

    public GrampsAuthTokenProvider(
        HttpClient httpClient,
        GrampsConfig config,
        ILogger<GrampsAuthTokenProvider> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _httpClient.BaseAddress = new Uri(_config.ApiUrl);
        _httpClient.Timeout = RequestTimeout;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (HasUsableAccessToken())
            return _accessToken!;

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (HasUsableAccessToken())
                return _accessToken!;

            await EnsureFreshTokenAsync(cancellationToken);

            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    public async Task<string> GetTokenAsync()
    {
        await _tokenLock.WaitAsync();
        try
        {
            await RequestNewTokenAsync(CancellationToken.None);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    public async Task<string> RefreshTokenAsync()
    {
        await _tokenLock.WaitAsync();
        try
        {
            if (string.IsNullOrEmpty(_accessToken) && string.IsNullOrEmpty(_refreshToken))
                throw new InvalidOperationException("No token to refresh; call GetTokenAsync() first");

            await EnsureFreshTokenAsync(CancellationToken.None);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>
    /// Replaces an access token the API rejected, e.g. after the server's SECRET_KEY changed: refreshes
    /// it, or logs in again when the refresh token is rejected too. When another request has already
    /// replaced <paramref name="rejectedToken"/>, returns the current token, so requests rejected
    /// together re-authenticate once.
    /// </summary>
    public async Task<string> ReplaceRejectedAccessTokenAsync(string rejectedToken, CancellationToken cancellationToken = default)
    {
        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrEmpty(_accessToken) && _accessToken != rejectedToken)
                return _accessToken;

            await EnsureFreshTokenAsync(cancellationToken);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>
    /// Whether flask-jwt-extended rejected the request's access token: HTTP 401 for an expired or
    /// missing token, 422 for one it cannot verify, both with a <c>{"message": …}</c> body (Gramps Web
    /// sets <c>JWT_ERROR_MESSAGE_KEY</c>; <c>"msg"</c> is the flask-jwt-extended default). It checks the
    /// token before the endpoint runs, so a rejected write has not happened. Gramps Web's own errors,
    /// including argument validation failures with HTTP 422, are <c>{"error": {…}}</c>.
    /// </summary>
    public static async Task<bool> IsRejectedAccessTokenAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        if (response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && (GetString(doc.RootElement, "message") ?? GetString(doc.RootElement, "msg")) is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool HasUsableAccessToken()
    {
        return !string.IsNullOrEmpty(_accessToken)
               && _tokenExpiration - DateTime.UtcNow >= RefreshSkew;
    }

    private async Task EnsureFreshTokenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_accessToken))
        {
            await RequestNewTokenAsync(cancellationToken);
            return;
        }

        try
        {
            await RefreshCurrentTokenAsync(cancellationToken);
        }
        // Gramps Web (flask-jwt-extended) answers 401 for an expired refresh token and 422 for
        // one it cannot verify, e.g. after the server's SECRET_KEY changed.
        catch (GrampsApiException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized
                                                or HttpStatusCode.UnprocessableEntity)
        {
            _logger.LogWarning(
                "Token refresh rejected with {StatusCode}; clearing cached tokens and re-authenticating",
                (int)ex.StatusCode);
            ClearCachedTokens();
            await RequestNewTokenAsync(cancellationToken);
        }
    }

    private void ClearCachedTokens()
    {
        _accessToken = null;
        _refreshToken = null;
        _tokenExpiration = DateTime.MinValue;
    }

    private async Task RequestNewTokenAsync(CancellationToken cancellationToken)
    {
        if (_config.UsesRefreshToken)
        {
            // No password login: exchange the configured refresh token for an access token.
            _logger.LogDebug("Exchanging configured refresh token at {Url}", _config.ApiUrl);
            await ExchangeRefreshTokenAsync(_config.RefreshToken!, cancellationToken);
            return;
        }

        _logger.LogDebug("Requesting new JWT token from {Url}", _config.ApiUrl);

        var tokenRequest = new { username = _config.Username, password = _config.Password };
        var json = JsonSerializer.Serialize(tokenRequest, GrampsJson.Options);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        try
        {
            using var response = await SendTokenRequestAsync(HttpMethod.Post, "/api/token/", content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new GrampsApiException(response.StatusCode, body,
                    $"Failed to obtain token: {response.StatusCode}");
            }

            StoreToken(ParseTokenResponse(body));
            _logger.LogDebug("Token obtained, expires at {Expiration}", _tokenExpiration);
        }
        catch (HttpRequestException ex)
        {
            throw new GrampsApiException(HttpStatusCode.BadGateway,
                ex.Message, $"Failed to connect to Gramps API: {ex.Message}");
        }
    }

    private async Task RefreshCurrentTokenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_refreshToken))
        {
            await RequestNewTokenAsync(cancellationToken);
            return;
        }

        _logger.LogDebug("Refreshing JWT token");
        await ExchangeRefreshTokenAsync(_refreshToken, cancellationToken);
    }

    /// <summary>
    /// Gramps Web reads JWTs from the Authorization header only, so the refresh
    /// token is sent as a Bearer token rather than in the request body.
    /// </summary>
    private async Task ExchangeRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendTokenRequestAsync(
                HttpMethod.Post, "/api/token/refresh/", content: null, cancellationToken, bearerToken: refreshToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new GrampsApiException(response.StatusCode, body,
                    $"Failed to refresh token: {response.StatusCode}");
            }

            StoreToken(ParseTokenResponse(body), keepExistingRefreshToken: true);
            _refreshToken ??= refreshToken;
            _logger.LogDebug("Token refreshed, expires at {Expiration}", _tokenExpiration);
        }
        catch (HttpRequestException ex)
        {
            throw new GrampsApiException(HttpStatusCode.BadGateway,
                ex.Message, $"Failed to refresh token: {ex.Message}");
        }
    }

    private async Task<HttpResponseMessage> SendTokenRequestAsync(
        HttpMethod method,
        string path,
        HttpContent? content,
        CancellationToken cancellationToken,
        string? bearerToken = null)
    {
        _logger.LogInformation("Gramps API auth request: {Method} {Path}", method.Method, path);

        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (bearerToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        var startedAt = DateTime.UtcNow;
        var response = await _httpClient.SendAsync(request, cancellationToken);
        var elapsedMs = (DateTime.UtcNow - startedAt).TotalMilliseconds;

        _logger.LogInformation(
            "Gramps API auth response: {Method} {Path} Status={StatusCode} DurationMs={DurationMs}",
            method.Method,
            path,
            (int)response.StatusCode,
            elapsedMs);

        return response;
    }

    private void StoreToken(TokenResponse tokenResponse, bool keepExistingRefreshToken = false)
    {
        _accessToken = tokenResponse.AccessToken;
        _refreshToken = tokenResponse.RefreshToken
                        ?? (keepExistingRefreshToken ? _refreshToken : null);
        _tokenExpiration = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn ?? 900);
    }

    private static TokenResponse ParseTokenResponse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var accessToken = GetString(root, "access_token")
                          ?? GetString(root, "access");
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("Token response does not contain access token");

        var refreshToken = GetString(root, "refresh_token")
                           ?? GetString(root, "refresh");
        var expiresIn = GetInt(root, "expires_in");

        return new TokenResponse(accessToken, refreshToken, expiresIn);
    }

    private static string? GetString(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static int? GetInt(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number
            ? prop.GetInt32()
            : null;
    }

    private sealed record TokenResponse(string AccessToken, string? RefreshToken, int? ExpiresIn);
}
