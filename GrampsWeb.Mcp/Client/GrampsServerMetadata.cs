using System.Text.Json;

namespace GrampsWeb.Mcp.Client;

/// <summary>The fields of <c>GET /api/metadata/</c> that the tree check and the version lookup use.</summary>
internal sealed record GrampsServerMetadata(
    string? DatabaseId,
    string? DatabaseName,
    string? GrampsVersion,
    string? ApiVersion)
{
    /// <exception cref="JsonException">The body is not JSON.</exception>
    public static GrampsServerMetadata Parse(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return new(
            ReadString(root, "database", "id"),
            ReadString(root, "database", "name"),
            ReadString(root, "gramps", "version"),
            ReadString(root, "gramps_webapi", "version"));
    }

    private static string? ReadString(JsonElement root, string parent, string key)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(parent, out var obj) || obj.ValueKind != JsonValueKind.Object)
            return null;
        return obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}

/// <summary>
/// Metadata for the current access token, shared by the write tree check, the API version lookup and the
/// health check. The token selects the tree, so one metadata request per token is enough; a new token,
/// after a refresh or a rejection, reads it again.
/// </summary>
public sealed class GrampsMetadataCache
{
    private sealed record Entry(string AccessToken, GrampsServerMetadata Metadata);

    private volatile Entry? _entry;

    internal GrampsServerMetadata? Get(string? accessToken)
    {
        var entry = _entry;
        return entry is not null && accessToken is not null
               && string.Equals(entry.AccessToken, accessToken, StringComparison.Ordinal)
            ? entry.Metadata
            : null;
    }

    internal void Set(string accessToken, GrampsServerMetadata metadata) => _entry = new(accessToken, metadata);
}
