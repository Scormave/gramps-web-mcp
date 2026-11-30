using System.Text.Json;
using GrampsWeb.Mcp.Config;

namespace GrampsWeb.Mcp.Health;

/// <summary>
/// Result of checking reachability, authentication and the selected Gramps Web tree.
/// </summary>
public sealed record GrampsConnectivityStatus(
    bool IsHealthy,
    string ApiUrl,
    string ConfiguredTreeId,
    string? TreeName = null,
    string? TreeDatabaseId = null,
    string? GrampsVersion = null,
    string? Error = null)
{
    internal static GrampsConnectivityStatus FromMetadata(GrampsConfig config, string body)
    {
        using var document = JsonDocument.Parse(body);
        var metadata = document.RootElement;
        var databaseId = ReadString(metadata, "database", "id");
        string? error = null;
        if (string.IsNullOrWhiteSpace(databaseId))
            error = $"Writes are blocked. Gramps Web did not report database.id for GRAMPS_TREE_ID '{config.TreeId}'.";
        else if (!string.Equals(databaseId, config.TreeId, StringComparison.Ordinal))
            error = $"Writes are blocked. GRAMPS_TREE_ID '{config.TreeId}' differs from Gramps Web database.id '{databaseId}'. Check the configured tree and credentials.";

        return new(error is null, config.ApiUrl, config.TreeId, ReadString(metadata, "database", "name"),
            databaseId, ReadString(metadata, "gramps", "version"), error);
    }

    private static string? ReadString(JsonElement root, string parent, string key)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(parent, out var obj) || obj.ValueKind != JsonValueKind.Object)
            return null;
        return obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
