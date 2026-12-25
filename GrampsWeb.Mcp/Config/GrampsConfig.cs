namespace GrampsWeb.Mcp.Config;

/// <summary>
/// Configuration for Gramps Web API connection.
/// Loaded from environment variables.
/// </summary>
public record GrampsConfig(
    string ApiUrl,
    string Username,
    string Password,
    string TreeId,
    bool ReadOnly = false,
    bool MediaResourcesEnabled = false,
    long MediaMaxBytes = GrampsConfig.DefaultMediaMaxBytes,
    bool MediaAllowPrivate = false,
    bool MutationSerialize = true,
    int MutationMinIntervalMs = 0,
    string? RefreshToken = null,
    IReadOnlyList<string>? MediaUploadDirs = null,
    long MediaUploadMaxBytes = GrampsConfig.DefaultMediaUploadMaxBytes,
    ConfirmationMode Confirmation = ConfirmationMode.WhenSupported,
    bool RequireUserInteraction = true,
    IReadOnlyList<string>? MediaUploadHosts = null,
    string? CardLanguage = null,
    string? CreatedTag = null)
{
    public const long DefaultMediaMaxBytes = 5 * 1024 * 1024;

    public const long DefaultMediaUploadMaxBytes = 50 * 1024 * 1024;

    /// <summary>
    /// Variables that earlier versions read. They are ignored now; startup warns when one is still set.
    /// </summary>
    private static readonly string[] RetiredEnvironmentVariables =
    [
        "GRAMPS_MEDIA_ALLOWED_MIME_TYPES"
    ];

    /// <summary>
    /// True when the server authenticates with a long-lived refresh token instead of
    /// a username and password, for Gramps Web instances with local login disabled.
    /// </summary>
    public bool UsesRefreshToken => !string.IsNullOrWhiteSpace(RefreshToken);

    /// <summary>
    /// True when media file access is enabled and upload_media has somewhere to take files from:
    /// <c>GRAMPS_MEDIA_UPLOAD_DIRS</c> names a folder, or <c>GRAMPS_MEDIA_UPLOAD_HOSTS</c> a host that
    /// attached files may be downloaded from. Media file access is the one switch for every file the
    /// server handles, read, uploaded or downloaded.
    /// </summary>
    public bool MediaUploadEnabled => MediaUploadFromFoldersEnabled || MediaUploadFromLinksEnabled;

    /// <summary>True when upload_media and update_media take filePath, a file in an upload folder.</summary>
    public bool MediaUploadFromFoldersEnabled => MediaResourcesEnabled && MediaUploadDirs is { Count: > 0 };

    /// <summary>
    /// True when upload_media and update_media take file, a file attached in the chat that the server
    /// downloads from a host <c>GRAMPS_MEDIA_UPLOAD_HOSTS</c> allows.
    /// </summary>
    public bool MediaUploadFromLinksEnabled => MediaResourcesEnabled && MediaUploadHosts is { Count: > 0 };

    /// <summary>
    /// Loads configuration from environment variables.
    /// Throws if any required variable is missing or empty.
    /// </summary>
    public static GrampsConfig FromEnvironment()
    {
        var apiUrl = ReadEnvironmentVariable("GRAMPS_API_URL")?.Trim();
        var username = ReadEnvironmentVariable("GRAMPS_USERNAME");
        var password = ReadEnvironmentVariable("GRAMPS_PASSWORD");
        var refreshToken = ReadEnvironmentVariable("GRAMPS_REFRESH_TOKEN");
        // Compared with database.id exactly, so a space pasted along with the ID would block every write.
        var treeId = ReadEnvironmentVariable("GRAMPS_TREE_ID")?.Trim();
        var mediaResourcesEnabled = ParseBoolOrDefault(
            ReadEnvironmentVariable("GRAMPS_MEDIA_RESOURCES_ENABLED"),
            defaultValue: false);
        var rawMediaMaxBytes = ReadEnvironmentVariable("GRAMPS_MEDIA_MAX_BYTES");
        var mediaMaxBytes = ParseLongOrDefault(rawMediaMaxBytes, DefaultMediaMaxBytes);
        var mediaAllowPrivate = ParseBoolOrDefault(
            ReadEnvironmentVariable("GRAMPS_MEDIA_ALLOW_PRIVATE"),
            defaultValue: false);
        var mutationSerialize = ParseBoolOrDefault(
            ReadEnvironmentVariable("GRAMPS_MUTATION_SERIALIZE"),
            defaultValue: true);
        var rawMutationMinIntervalMs = ReadEnvironmentVariable("GRAMPS_MUTATION_MIN_INTERVAL_MS");
        var mutationMinIntervalMs = ParseIntOrDefault(rawMutationMinIntervalMs, 0);
        var rawMediaUploadMaxBytes = ReadEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_MAX_BYTES");
        var mediaUploadMaxBytes = ParseLongOrDefault(rawMediaUploadMaxBytes, DefaultMediaUploadMaxBytes);

        var errors = new List<string>();
        // An unresolved read-only setting must not silently grant write access.
        const string readOnlyVariable = "GRAMPS_READ_ONLY";
        var readOnly = ParseStrictBool(Environment.GetEnvironmentVariable(readOnlyVariable), readOnlyVariable,
            defaultValue: false, errors);
        var mediaUploadDirs = ParseDirectoryList(ReadEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_DIRS"),
            "GRAMPS_MEDIA_UPLOAD_DIRS", errors);
        var mediaUploadHosts = ParseHostList(ReadEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_HOSTS"),
            "GRAMPS_MEDIA_UPLOAD_HOSTS", errors);
        var confirmation = ParseConfirmationMode(ReadEnvironmentVariable("GRAMPS_CONFIRMATION"), errors);
        var cardLanguage = ParseCardLanguage(ReadEnvironmentVariable("GRAMPS_CARD_LANGUAGE"), errors);
        var createdTag = ReadEnvironmentVariable("GRAMPS_CREATED_TAG")?.Trim();
        const string interactionVariable = "GRAMPS_REQUIRE_USER_INTERACTION";
        var requireUserInteraction = ParseStrictBool(ReadEnvironmentVariable(interactionVariable),
            interactionVariable, defaultValue: true, errors);

        if (string.IsNullOrWhiteSpace(apiUrl))
            errors.Add("GRAMPS_API_URL is not set or empty");
        else if (!IsHttpUrl(apiUrl))
            errors.Add("GRAMPS_API_URL must be a web address that starts with http:// or https://, " +
                       "such as https://gramps.example.com");
        // A refresh token replaces the username and password entirely.
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            if (string.IsNullOrWhiteSpace(username))
                errors.Add("GRAMPS_USERNAME is not set or empty (or set GRAMPS_REFRESH_TOKEN)");
            if (string.IsNullOrWhiteSpace(password))
                errors.Add("GRAMPS_PASSWORD is not set or empty (or set GRAMPS_REFRESH_TOKEN)");
        }
        if (string.IsNullOrWhiteSpace(treeId))
            errors.Add("GRAMPS_TREE_ID is not set or empty");
        if (!string.IsNullOrWhiteSpace(rawMediaMaxBytes) && !long.TryParse(rawMediaMaxBytes, out _))
            errors.Add("GRAMPS_MEDIA_MAX_BYTES must be a valid integer");
        else if (mediaMaxBytes <= 0)
            errors.Add("GRAMPS_MEDIA_MAX_BYTES must be a positive integer");
        if (!string.IsNullOrWhiteSpace(rawMutationMinIntervalMs) && !int.TryParse(rawMutationMinIntervalMs, out _))
            errors.Add("GRAMPS_MUTATION_MIN_INTERVAL_MS must be a valid integer");
        else if (mutationMinIntervalMs < 0)
            errors.Add("GRAMPS_MUTATION_MIN_INTERVAL_MS must be a non-negative integer");
        if (!string.IsNullOrWhiteSpace(rawMediaUploadMaxBytes) && !long.TryParse(rawMediaUploadMaxBytes, out _))
            errors.Add("GRAMPS_MEDIA_UPLOAD_MAX_BYTES must be a valid integer");
        else if (mediaUploadMaxBytes <= 0)
            errors.Add("GRAMPS_MEDIA_UPLOAD_MAX_BYTES must be a positive integer");

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Configuration validation failed:\n" +
                string.Join("\n", errors.Select(e => "  • " + e)));
        }

        return new GrampsConfig(
            ApiUrl: apiUrl!.TrimEnd('/'),
            Username: username ?? string.Empty,
            Password: password ?? string.Empty,
            TreeId: treeId!,
            ReadOnly: readOnly,
            MediaResourcesEnabled: mediaResourcesEnabled,
            MediaMaxBytes: mediaMaxBytes,
            MediaAllowPrivate: mediaAllowPrivate,
            MutationSerialize: mutationSerialize,
            MutationMinIntervalMs: mutationMinIntervalMs,
            RefreshToken: string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken.Trim(),
            MediaUploadDirs: mediaUploadDirs,
            MediaUploadMaxBytes: mediaUploadMaxBytes,
            Confirmation: confirmation,
            RequireUserInteraction: requireUserInteraction,
            MediaUploadHosts: mediaUploadHosts,
            CardLanguage: cardLanguage,
            CreatedTag: string.IsNullOrEmpty(createdTag) ? null : createdTag);
    }

    /// <summary>
    /// Returns the retired variables that are still set, so startup can tell the user to remove them.
    /// </summary>
    public static IReadOnlyList<string> FindRetiredEnvironmentVariables() =>
        RetiredEnvironmentVariables
            .Where(name => !string.IsNullOrWhiteSpace(ReadEnvironmentVariable(name)))
            .ToArray();

    /// <summary>
    /// Reads an environment variable, treating an unresolved <c>${...}</c> placeholder as unset.
    /// Claude Desktop passes optional MCPB <c>user_config</c> fields the user left blank
    /// through literally (e.g. <c>${user_config.gramps_refresh_token}</c>).
    /// </summary>
    private static string? ReadEnvironmentVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null)
            return null;

        var trimmed = value.Trim();
        return trimmed.StartsWith("${", StringComparison.Ordinal) && trimmed.EndsWith('}')
            ? null
            : value;
    }

    /// <summary>
    /// Whether <paramref name="value"/> is an absolute http or https address. An address without its scheme,
    /// such as <c>gramps.example.com</c> or <c>localhost:5000</c>, would fail only at the first request.
    /// </summary>
    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// Splits a folder list on the platform's path-list separator (<c>:</c>, or <c>;</c> on Windows),
    /// expanding a leading <c>~</c> or <c>${HOME}</c> to the home folder. Each folder must be an absolute
    /// path; whether it exists is checked when a file is uploaded, so a folder created later still works.
    /// </summary>
    private static IReadOnlyList<string>? ParseDirectoryList(string? value, string name, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var directories = new List<string>();
        foreach (var entry in value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var expanded = ExpandHome(entry);
            if (!Path.IsPathFullyQualified(expanded))
            {
                errors.Add($"{name} entries must be absolute paths; \"{entry}\" is not");
                continue;
            }

            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
            if (!directories.Contains(full))
                directories.Add(full);
        }

        return directories.Count > 0 ? directories : null;
    }

    /// <summary>
    /// Splits a comma-separated list of host names, lowercased; a leading <c>*.</c> is dropped, since every
    /// entry also covers its subdomains. Entries must be DNS names: no scheme, port, path or IP address. The
    /// first label may hold one <c>*</c> beside other characters, such as <c>files-*.example.com</c>, for hosts
    /// that differ only there; the rest must still name a domain with a dot, so <c>files-*.com</c> is refused.
    /// </summary>
    private static IReadOnlyList<string>? ParseHostList(string? value, string name, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var hosts = new List<string>();
        foreach (var entry in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var host = entry.StartsWith("*.", StringComparison.Ordinal) ? entry[2..] : entry;
            host = host.TrimEnd('.').ToLowerInvariant();
            if (!IsHostNameOrPattern(host))
            {
                errors.Add($"{name} entries must be host names such as files.example.com, or names with one * in " +
                           $"the first label such as files-*.example.com; \"{entry}\" is not");
                continue;
            }

            if (!hosts.Contains(host))
                hosts.Add(host);
        }

        return hosts.Count > 0 ? hosts : null;
    }

    /// <summary>
    /// Whether <paramref name="host"/> is a DNS name with a dot, or one whose first label holds a single
    /// <c>*</c> beside other characters, followed by a DNS name with a dot.
    /// </summary>
    private static bool IsHostNameOrPattern(string host)
    {
        var star = host.IndexOf('*');
        if (star < 0)
            return Uri.CheckHostName(host) == UriHostNameType.Dns && host.Contains('.');

        var dot = host.IndexOf('.');
        if (dot < 0 || star > dot || host.IndexOf('*', star + 1) >= 0 || dot == 1)
            return false;
        var rest = host[(dot + 1)..];
        return Uri.CheckHostName(host.Replace('*', 'x')) == UriHostNameType.Dns
               && Uri.CheckHostName(rest) == UriHostNameType.Dns && rest.Contains('.');
    }

    /// <summary>
    /// Replaces a leading <c>~</c> or <c>${HOME}</c> (alone or before a separator) with the user's home folder.
    /// Claude Desktop passes the MCPB default of the upload folder, <c>${HOME}/Downloads</c>, through
    /// without expanding it while the user has not saved the setting.
    /// </summary>
    internal static string ExpandHome(string path)
    {
        foreach (var prefix in HomePrefixes)
        {
            if (path == prefix)
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (path.Length > prefix.Length
                && path.StartsWith(prefix, StringComparison.Ordinal)
                && (path[prefix.Length] == '/' || path[prefix.Length] == Path.DirectorySeparatorChar))
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    path[(prefix.Length + 1)..]);
        }

        return path;
    }

    private static readonly string[] HomePrefixes = ["~", "${HOME}"];

    /// <summary>
    /// Reads the confirmation mode. <c>true</c> and <c>false</c> stand for when-supported and off: the settings
    /// form of the Claude Desktop extension has a switch, since it cannot offer a list of values.
    /// </summary>
    private static ConfirmationMode ParseConfirmationMode(string? value, List<string> errors)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "":
            case "when-supported" or "true" or "1":
                return ConfirmationMode.WhenSupported;
            case "required":
                return ConfirmationMode.Required;
            case "off" or "false" or "0":
                return ConfirmationMode.Off;
            default:
                errors.Add("GRAMPS_CONFIRMATION must be when-supported, required or off " +
                           "(true and false are also accepted, for when-supported and off)");
                return ConfirmationMode.WhenSupported;
        }
    }

    /// <summary>
    /// The change card's language, one of <see cref="CardLanguages.Codes"/>, or null for <c>auto</c>: the card
    /// then follows the app that shows it.
    /// </summary>
    private static string? ParseCardLanguage(string? value, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
            return null;
        if (CardLanguages.Match(value) is { } language)
            return language;

        errors.Add($"GRAMPS_CARD_LANGUAGE must be auto or one of {CardLanguages.Listed}; " +
                   $"\"{value.Trim()}\" is not");
        return null;
    }

    private static bool ParseStrictBool(string? value, string name, bool defaultValue, List<string> errors)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "":
                return defaultValue;
            case "true" or "1":
                return true;
            case "false" or "0":
                return false;
            default:
                errors.Add($"{name} must be true or false (1 or 0 are also accepted)");
                return defaultValue;
        }
    }

    private static bool ParseBoolOrDefault(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
            return defaultValue;
        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
               || value.Equals("1", StringComparison.OrdinalIgnoreCase);
    }

    private static long ParseLongOrDefault(string? value, long defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
            return defaultValue;

        return long.TryParse(value, out var parsed)
            ? parsed
            : defaultValue;
    }

    private static int ParseIntOrDefault(string? value, int defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
            return defaultValue;

        return int.TryParse(value, out var parsed)
            ? parsed
            : defaultValue;
    }
}
