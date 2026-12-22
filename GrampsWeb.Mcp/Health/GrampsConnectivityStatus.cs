using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;

namespace GrampsWeb.Mcp.Health;

/// <summary>
/// Result of checking reachability, authentication and the selected Gramps Web tree. A server older than
/// <see cref="GrampsServerVersion.Minimum"/> is reachable but not healthy; <see cref="Error"/> says why.
/// </summary>
public sealed record GrampsConnectivityStatus(
    bool IsHealthy,
    string ApiUrl,
    string ConfiguredTreeId,
    string? TreeName = null,
    string? TreeDatabaseId = null,
    string? GrampsVersion = null,
    string? Error = null,
    string? ApiVersion = null)
{
    internal static GrampsConnectivityStatus FromMetadata(GrampsConfig config, GrampsServerMetadata metadata)
    {
        var databaseId = metadata.DatabaseId;
        var error = GrampsServerVersion.UnsupportedMessage(metadata.ApiVersion) ?? TreeError(config, databaseId);
        return new(error is null, config.ApiUrl, config.TreeId, metadata.DatabaseName,
            databaseId, metadata.GrampsVersion, error, metadata.ApiVersion);
    }

    private static string? TreeError(GrampsConfig config, string? databaseId)
    {
        if (string.IsNullOrWhiteSpace(databaseId))
            return $"Writes are blocked. Gramps Web did not report database.id for GRAMPS_TREE_ID '{config.TreeId}'.";
        if (!string.Equals(databaseId, config.TreeId, StringComparison.Ordinal))
            return $"Writes are blocked. GRAMPS_TREE_ID '{config.TreeId}' differs from Gramps Web database.id '{databaseId}'. Check the configured tree and credentials.";
        return null;
    }
}
