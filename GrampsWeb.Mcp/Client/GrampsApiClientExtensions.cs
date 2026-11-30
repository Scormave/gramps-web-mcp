using System.Globalization;
using System.Net;
using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;

namespace GrampsWeb.Mcp.Client;

/// <summary>
/// Helpers for API version checks and nullable reads of missing records.
/// </summary>
public static class GrampsApiClientExtensions
{
    /// <summary>Major and minor of a version such as "3.22.1" or "3.23.0rc1"; null when it has none.</summary>
    internal static Version? ParseVersion(string? version)
    {
        if (version is null)
            return null;
        var parts = version.Trim().TrimStart('v').Split('.');
        return parts.Length >= 2
               && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
               && int.TryParse(new string(parts[1].TakeWhile(char.IsAsciiDigit).ToArray()), NumberStyles.None,
                   CultureInfo.InvariantCulture, out var minor)
            ? new Version(major, minor)
            : null;
    }

    /// <summary>
    /// Like <see cref="GrampsApiClient.GetAsync{T}"/>, but returns <c>null</c> on HTTP 404 instead of throwing.
    /// </summary>
    public static async Task<T?> GetOrNullIfNotFoundAsync<T>(this GrampsApiClient client, string path,
        CancellationToken cancellationToken = default)
        where T : class
    {
        try
        {
            return await client.GetAsync<T>(path, cancellationToken);
        }
        catch (GrampsApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// Like <see cref="GrampsApiClient.GetAsync{T}"/> for <see cref="JsonElement"/>, but returns <c>null</c> on HTTP 404.
    /// </summary>
    public static async Task<JsonElement?> GetJsonOrNullIfNotFoundAsync(this GrampsApiClient client, string path)
    {
        try
        {
            return await client.GetAsync<JsonElement>(path);
        }
        catch (GrampsApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

}
