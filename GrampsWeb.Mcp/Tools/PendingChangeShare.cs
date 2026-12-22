using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// A change waiting in a card as another copy of the server may read it: the tool and arguments that prepared it,
/// never a way to make it. The copy that takes it prepares the change again and makes it only when the
/// <see cref="Fingerprint"/> comes out the same.
/// </summary>
/// <param name="Tool">The tool that prepared the change, such as <c>delete_records</c>.</param>
/// <param name="Count">How many records the change makes or touches.</param>
/// <param name="CancelledText">The reply when the user cancels.</param>
/// <param name="Arguments">The arguments of the call that prepared the change.</param>
/// <param name="Fingerprint">The SHA-256, in hex, of the change's <see cref="PendingChange.Fingerprint"/>.</param>
/// <param name="Expires">When the token stops working.</param>
internal sealed record SharedChange(
    string Tool,
    int Count,
    string CancelledText,
    JsonObject Arguments,
    string Fingerprint,
    DateTimeOffset Expires)
{
    public static string Hash(string fingerprint) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
}

/// <summary>
/// The changes waiting in cards, as files that other copies of this server for the same user, Gramps Web server,
/// tree and Gramps Web user can read. Claude Desktop starts two copies of a stdio server, one for the chat and one
/// for the cards, so a card's Save may reach the copy that did not prepare the change. A file is named by the
/// SHA-256 of its token, readable only by the user, and deleted when a copy takes the change or it expires; taking
/// renames it, so of two copies at most one makes the change.
/// </summary>
internal sealed class PendingChangeShare
{
    private const int FormatVersion = 1;
    private const string Extension = ".json";
    private const long MaxUnixMilliseconds = 253_402_300_799_999;

    private const UnixFileMode PrivateDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode OpenToOthers =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private readonly string _scope;
    private readonly ILogger _logger;
    private readonly Lock _checking = new();
    private bool? _usable;

    /// <param name="directory">Where the files go; created, readable only by the user, when first needed.</param>
    /// <param name="config">The Gramps Web server, tree and user whose changes this copy shares.</param>
    /// <param name="logger">Where a directory that cannot be used is reported.</param>
    public PendingChangeShare(string directory, GrampsConfig config, ILogger? logger = null)
    {
        Directory = directory;
        _scope = SharedChange.Hash($"{config.ApiUrl}\n{config.TreeId}\n{config.Username}");
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The directory of the files.</summary>
    public string Directory { get; }

    /// <summary>
    /// The user's directory for them: under <c>~/Library/Caches</c> on macOS, the local application data folder
    /// on Windows, and <c>$XDG_CACHE_HOME</c> or <c>~/.cache</c> elsewhere. Null without a home directory.
    /// </summary>
    public static string? DefaultDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "gramps-web-mcp", "cards");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home))
            return null;
        if (OperatingSystem.IsMacOS())
            return Path.Combine(home, "Library", "Caches", "gramps-web-mcp", "cards");
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        return Path.Combine(Path.IsPathRooted(cache) ? cache : Path.Combine(home, ".cache"), "gramps-web-mcp", "cards");
    }

    /// <summary>Writes <paramref name="change"/> under <paramref name="token"/>; false when it could not.</summary>
    public bool Write(string token, SharedChange change, DateTimeOffset now)
    {
        if (!Usable())
            return false;

        var path = PathOf(token);
        var temporary = $"{path}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}.tmp";
        try
        {
            Sweep(now);
            var json = new JsonObject
            {
                ["version"] = FormatVersion,
                ["scope"] = _scope,
                ["tool"] = change.Tool,
                ["count"] = change.Count,
                ["cancelledText"] = change.CancelledText,
                ["arguments"] = change.Arguments.DeepClone(),
                ["fingerprint"] = change.Fingerprint,
                ["expires"] = change.Expires.ToUnixTimeMilliseconds()
            };
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temporary, options))
                JsonSerializer.Serialize(stream, json);
            File.Move(temporary, path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Could not share a change waiting in a card with other copies of this server: {Error}",
                ex.Message);
            TryDelete(temporary);
            return false;
        }
    }

    /// <summary>
    /// The change of <paramref name="token"/>; null when there is none, it expired, or another Gramps Web server,
    /// tree or user wrote it.
    /// </summary>
    public SharedChange? Read(string token, DateTimeOffset now)
    {
        if (!Usable())
            return null;

        var path = PathOf(token);
        JsonNode? node;
        try
        {
            using var stream = File.OpenRead(path);
            node = JsonNode.Parse(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }

        if (node is not JsonObject json
            || Number(json, "version") != FormatVersion
            || Text(json, "scope") != _scope
            || Text(json, "tool") is not { } tool || !McpApps.CardTools.Contains(tool)
            || Number(json, "count") is not { } count || count is < 0 or > int.MaxValue
            || Text(json, "cancelledText") is not { } cancelled
            || json["arguments"] is not JsonObject arguments
            || Text(json, "fingerprint") is not { Length: 64 } fingerprint
            || Number(json, "expires") is not { } expires || expires is < 0 or > MaxUnixMilliseconds)
            return null;

        var expiry = DateTimeOffset.FromUnixTimeMilliseconds(expires);
        if (expiry <= now)
        {
            TryDelete(path);
            return null;
        }

        return new SharedChange(tool, (int)count, cancelled, (JsonObject)arguments.DeepClone(), fingerprint, expiry);
    }

    /// <summary>Whether the change of <paramref name="token"/> still waits for a copy to take it.</summary>
    public bool Exists(string token) => Usable() && File.Exists(PathOf(token));

    /// <summary>
    /// Takes the change of <paramref name="token"/>: true for the one call, in any copy, that finds it waiting.
    /// </summary>
    public bool Claim(string token)
    {
        if (!Usable())
            return false;

        var path = PathOf(token);
        var taken = $"{path}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}.taken";
        try
        {
            File.Move(path, taken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        TryDelete(taken);
        return true;
    }

    private string PathOf(string token) => Path.Combine(Directory, SharedChange.Hash(token) + Extension);

    /// <summary>Deletes the files of changes past their lifetime, and those left behind by a copy that stopped.</summary>
    private void Sweep(DateTimeOffset now)
    {
        var before = (now - PendingChanges.Lifetime - TimeSpan.FromMinutes(1)).UtcDateTime;
        foreach (var file in new DirectoryInfo(Directory).EnumerateFiles())
        {
            if (file.LastWriteTimeUtc < before)
                TryDelete(file.FullName);
        }
    }

    /// <summary>
    /// Creates the directory once. A directory that others may open, or a link, is not used, and the changes then
    /// wait in this copy alone.
    /// </summary>
    private bool Usable()
    {
        lock (_checking)
        {
            if (_usable is { } known)
                return known;

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    System.IO.Directory.CreateDirectory(Directory);
                }
                else
                {
                    System.IO.Directory.CreateDirectory(Directory, PrivateDirectory);
                    if ((File.GetUnixFileMode(Directory) & OpenToOthers) != 0)
                    {
                        _logger.LogWarning(
                            "Changes waiting in cards stay in this copy of the server: {Directory} is open to other " +
                            "users. Restrict it to your user (chmod 700) to share them with other copies.", Directory);
                        return Decide(false);
                    }
                }

                if (new DirectoryInfo(Directory).LinkTarget is not null)
                {
                    _logger.LogWarning("Changes waiting in cards stay in this copy of the server: {Directory} is a link.",
                        Directory);
                    return Decide(false);
                }

                return Decide(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    "Changes waiting in cards stay in this copy of the server: {Directory} cannot be used ({Error}).",
                    Directory, ex.Message);
                return Decide(false);
            }
        }
    }

    private bool Decide(bool usable)
    {
        _usable = usable;
        return usable;
    }

    private static string? Text(JsonObject json, string name) =>
        json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static long? Number(JsonObject json, string name) =>
        json[name] is JsonValue value && value.TryGetValue<long>(out var number) ? number : null;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Swept later.
        }
    }
}
