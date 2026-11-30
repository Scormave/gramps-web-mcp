using GrampsWeb.Mcp.Client;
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
    internal static GrampsConnectivityStatus FromMetadata(GrampsConfig config, GrampsServerMetadata metadata)
    {
        var databaseId = metadata.DatabaseId;
        string? error = null;
        if (string.IsNullOrWhiteSpace(databaseId))
            error = $"Writes are blocked. Gramps Web did not report database.id for GRAMPS_TREE_ID '{config.TreeId}'.";
        else if (!string.Equals(databaseId, config.TreeId, StringComparison.Ordinal))
            error = $"Writes are blocked. GRAMPS_TREE_ID '{config.TreeId}' differs from Gramps Web database.id '{databaseId}'. Check the configured tree and credentials.";

        return new(error is null, config.ApiUrl, config.TreeId, metadata.DatabaseName,
            databaseId, metadata.GrampsVersion, error);
    }
}
