using GrampsWeb.Mcp.Config;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class GrampsConfigTests
{
    private static readonly object EnvironmentLock = new();

    [Fact]
    public void FromEnvironment_Defaults_To_ReadWrite()
    {
        var config = LoadConfig(readOnlyEnv: null);

        Assert.False(config.ReadOnly);
        Assert.False(config.MediaResourcesEnabled);
        Assert.Equal(5 * 1024 * 1024, config.MediaMaxBytes);
        Assert.False(config.MediaAllowPrivate);
        Assert.True(config.MutationSerialize);
        Assert.Equal(0, config.MutationMinIntervalMs);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("true", true)]
    [InlineData(" TRUE ", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData(" FaLsE ", false)]
    [InlineData("0", false)]
    public void FromEnvironment_Reads_ReadOnly(string value, bool expected)
    {
        var config = LoadConfig(readOnlyEnv: value);

        Assert.Equal(expected, config.ReadOnly);
    }

    [Theory]
    [InlineData("treu")]
    [InlineData("2")]
    [InlineData("${user_config.gramps_read_only}")]
    public void FromEnvironment_Rejects_Invalid_ReadOnly(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => LoadConfig(readOnlyEnv: value));

        Assert.Contains("GRAMPS_READ_ONLY", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Parses_Media_Resource_Settings()
    {
        var config = LoadConfig(
            readOnlyEnv: null,
            mediaResourcesEnabled: "true",
            mediaMaxBytes: "12345",
            mediaAllowPrivate: "1");

        Assert.True(config.MediaResourcesEnabled);
        Assert.Equal(12345, config.MediaMaxBytes);
        Assert.True(config.MediaAllowPrivate);
    }

    [Fact]
    public void FromEnvironment_Ignores_Retired_Media_Mime_Allowlist()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaAllowedMimeTypes: "image/jpeg");

        Assert.Equal(GrampsConfig.DefaultMediaMaxBytes, config.MediaMaxBytes);
    }

    [Theory]
    [InlineData("image/jpeg,application/pdf", true)]
    [InlineData("${user_config.gramps_media_allowed_mime_types}", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void FindRetiredEnvironmentVariables_Reports_Media_Mime_Allowlist_When_Set(string? value, bool expected)
    {
        var retired = WithEnvironment(
            () => GrampsConfig.FindRetiredEnvironmentVariables(),
            mediaAllowedMimeTypes: value);

        Assert.Equal(expected, retired.Contains("GRAMPS_MEDIA_ALLOWED_MIME_TYPES"));
    }

    [Fact]
    public void FromEnvironment_Rejects_Non_Positive_Media_Max_Bytes()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mediaMaxBytes: "0"));

        Assert.Contains("must be a positive integer", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Rejects_Unparseable_Media_Max_Bytes()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mediaMaxBytes: "not-a-number"));

        Assert.Contains("must be a valid integer", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Parses_Mutation_Write_Policy()
    {
        var config = LoadConfig(
            readOnlyEnv: null,
            mutationSerialize: "false",
            mutationMinIntervalMs: "250");

        Assert.False(config.MutationSerialize);
        Assert.Equal(250, config.MutationMinIntervalMs);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("1")]
    public void FromEnvironment_Enables_Mutation_Serialize_From_Environment(string value)
    {
        var config = LoadConfig(readOnlyEnv: null, mutationSerialize: value);
        Assert.True(config.MutationSerialize);
    }

    [Fact]
    public void FromEnvironment_Rejects_Negative_Mutation_Min_Interval()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mutationMinIntervalMs: "-1"));

        Assert.Contains("must be a non-negative integer", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Rejects_Unparseable_Mutation_Min_Interval()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mutationMinIntervalMs: "fast"));

        Assert.Contains("must be a valid integer", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Accepts_RefreshToken_Without_Username_Or_Password()
    {
        var config = LoadConfig(readOnlyEnv: null, username: null, password: null, refreshToken: " refresh ");

        Assert.True(config.UsesRefreshToken);
        Assert.Equal("refresh", config.RefreshToken);
        Assert.Equal(string.Empty, config.Password);
    }

    [Fact]
    public void FromEnvironment_Requires_Password_Without_RefreshToken()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, password: null));

        Assert.Contains("GRAMPS_PASSWORD is not set or empty", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Ignores_Unresolved_RefreshToken_Placeholder()
    {
        var config = LoadConfig(readOnlyEnv: null, refreshToken: "${user_config.gramps_refresh_token}");

        Assert.False(config.UsesRefreshToken);
        Assert.Null(config.RefreshToken);
        Assert.Equal("user", config.Username);
    }

    [Fact]
    public void FromEnvironment_Requires_Password_When_Placeholders_Are_Unresolved()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(
                readOnlyEnv: null,
                password: "${user_config.gramps_password}",
                refreshToken: "${user_config.gramps_refresh_token}"));

        Assert.Contains("GRAMPS_PASSWORD is not set or empty", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Defaults_To_Password_Login()
    {
        var config = LoadConfig(readOnlyEnv: null);

        Assert.False(config.UsesRefreshToken);
        Assert.Null(config.RefreshToken);
    }

    [Fact]
    public void FromEnvironment_Leaves_Upload_Off_By_Default()
    {
        var config = LoadConfig(readOnlyEnv: null);

        Assert.False(config.MediaUploadEnabled);
        Assert.Null(config.MediaUploadDirs);
        Assert.Equal(GrampsConfig.DefaultMediaUploadMaxBytes, config.MediaUploadMaxBytes);
    }

    [Fact]
    public void FromEnvironment_Parses_Upload_Directories()
    {
        var first = Path.Combine(Path.GetTempPath(), "gramps-upload-a");
        var second = Path.Combine(Path.GetTempPath(), "gramps-upload-b");
        var value = string.Join(Path.PathSeparator, $" {first}{Path.DirectorySeparatorChar} ", "", second, first);

        var config = LoadConfig(readOnlyEnv: null, mediaResourcesEnabled: "true", mediaUploadDirs: value);

        Assert.True(config.MediaUploadEnabled);
        Assert.Equal([Path.GetFullPath(first), Path.GetFullPath(second)], config.MediaUploadDirs);
    }

    [Fact]
    public void FromEnvironment_Leaves_Upload_Off_Without_Media_Access()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gramps-upload-a");

        var config = LoadConfig(readOnlyEnv: null, mediaUploadDirs: folder);

        Assert.False(config.MediaUploadEnabled);
        Assert.Equal([Path.GetFullPath(folder)], config.MediaUploadDirs);
    }

    [Theory]
    [InlineData("~/Downloads")]
    [InlineData("${HOME}/Downloads")]
    public void FromEnvironment_Expands_Home_In_Upload_Directories(string value)
    {
        var config = LoadConfig(readOnlyEnv: null, mediaUploadDirs: value);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal([Path.Combine(home, "Downloads")], config.MediaUploadDirs);
    }

    [Theory]
    [InlineData("~", "")]
    [InlineData("${HOME}", "")]
    [InlineData("~/scans/2026", "scans/2026")]
    [InlineData("${HOME}/scans", "scans")]
    public void ExpandHome_Replaces_A_Leading_Home_Prefix(string path, string rest)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal(rest.Length == 0 ? home : Path.Combine(home, rest), GrampsConfig.ExpandHome(path));
    }

    [Theory]
    [InlineData("~scans")]
    [InlineData("${HOME}scans")]
    [InlineData("/data/${HOME}/scans")]
    [InlineData("${DOWNLOADS}/scans")]
    public void ExpandHome_Keeps_Other_Paths(string path)
    {
        Assert.Equal(path, GrampsConfig.ExpandHome(path));
    }

    [Fact]
    public void FromEnvironment_Rejects_Relative_Upload_Directories()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mediaUploadDirs: "scans"));

        Assert.Contains("GRAMPS_MEDIA_UPLOAD_DIRS entries must be absolute paths", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Ignores_Unresolved_Upload_Directory_Placeholder()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaUploadDirs: "${user_config.gramps_media_upload_dir}");

        Assert.False(config.MediaUploadEnabled);
    }

    [Fact]
    public void FromEnvironment_Parses_Upload_Hosts()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaResourcesEnabled: "true",
            mediaUploadHosts: " Files.Example.com , *.cdn.example.org,, files.example.com., files.example.com");

        Assert.Equal(["files.example.com", "cdn.example.org"], config.MediaUploadHosts);
        Assert.True(config.MediaUploadEnabled);
        Assert.True(config.MediaUploadFromLinksEnabled);
        Assert.False(config.MediaUploadFromFoldersEnabled);
    }

    [Fact]
    public void FromEnvironment_Parses_Upload_Host_Patterns()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaResourcesEnabled: "true",
            mediaUploadHosts: "oaiusercontent.com, OAISDMNTPR*.blob.core.windows.net, *-files.example.org.");

        Assert.Equal(["oaiusercontent.com", "oaisdmntpr*.blob.core.windows.net", "*-files.example.org"],
            config.MediaUploadHosts);
    }

    [Fact]
    public void FromEnvironment_Leaves_Upload_From_Links_Off_Without_Media_Access()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaUploadHosts: "files.example.com");

        Assert.Equal(["files.example.com"], config.MediaUploadHosts);
        Assert.False(config.MediaUploadFromLinksEnabled);
        Assert.False(config.MediaUploadEnabled);
    }

    [Fact]
    public void FromEnvironment_Leaves_Upload_Hosts_Unset_When_Empty()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaResourcesEnabled: "true", mediaUploadHosts: " , ");

        Assert.Null(config.MediaUploadHosts);
        Assert.False(config.MediaUploadFromLinksEnabled);
    }

    [Theory]
    [InlineData("https://files.example.com")]
    [InlineData("files.example.com/path")]
    [InlineData("localhost")]
    [InlineData("192.168.1.10")]
    [InlineData("files.example.com:443")]
    [InlineData("*")]
    [InlineData("*.com")]
    [InlineData("*.*.example.com")]
    [InlineData("**.example.com")]
    [InlineData("files-*.com")]
    [InlineData("files-*")]
    [InlineData("files.*.example.com")]
    [InlineData("a*b*.example.com")]
    [InlineData("files-*.example.com/path")]
    public void FromEnvironment_Rejects_Upload_Hosts_That_Are_Not_Host_Names(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mediaUploadHosts: value));

        Assert.Contains("GRAMPS_MEDIA_UPLOAD_HOSTS entries must be host names", ex.Message);
        Assert.Contains(value, ex.Message);
    }

    [Theory]
    [InlineData("0", "must be a positive integer")]
    [InlineData("big", "must be a valid integer")]
    public void FromEnvironment_Rejects_Invalid_Upload_Size_Limit(string value, string message)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, mediaUploadMaxBytes: value));

        Assert.Contains("GRAMPS_MEDIA_UPLOAD_MAX_BYTES", ex.Message);
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void FromEnvironment_Reads_Upload_Size_Limit()
    {
        var config = LoadConfig(readOnlyEnv: null, mediaUploadMaxBytes: "1048576");

        Assert.Equal(1048576, config.MediaUploadMaxBytes);
    }

    [Theory]
    [InlineData(null, ConfirmationMode.WhenSupported)]
    [InlineData("", ConfirmationMode.WhenSupported)]
    [InlineData("${user_config.gramps_confirmation}", ConfirmationMode.WhenSupported)]
    [InlineData("when-supported", ConfirmationMode.WhenSupported)]
    [InlineData("Required", ConfirmationMode.Required)]
    [InlineData(" off ", ConfirmationMode.Off)]
    [InlineData("true", ConfirmationMode.WhenSupported)]
    [InlineData("1", ConfirmationMode.WhenSupported)]
    [InlineData("False", ConfirmationMode.Off)]
    [InlineData("0", ConfirmationMode.Off)]
    public void FromEnvironment_Reads_Confirmation_Mode(string? value, ConfirmationMode expected)
    {
        var config = LoadConfig(readOnlyEnv: null, confirmation: value);

        Assert.Equal(expected, config.Confirmation);
    }

    [Fact]
    public void FromEnvironment_Rejects_Unknown_Confirmation_Mode()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, confirmation: "always"));

        Assert.Contains("GRAMPS_CONFIRMATION must be when-supported, required or off", ex.Message);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("${user_config.gramps_require_user_interaction}", true)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData(" False ", false)]
    [InlineData("0", false)]
    public void FromEnvironment_Reads_Require_User_Interaction(string? value, bool expected)
    {
        var config = LoadConfig(readOnlyEnv: null, requireUserInteraction: value);

        Assert.Equal(expected, config.RequireUserInteraction);
    }

    [Fact]
    public void FromEnvironment_Rejects_A_Mistyped_Require_User_Interaction()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, requireUserInteraction: "flase"));

        Assert.Contains("GRAMPS_REQUIRE_USER_INTERACTION must be true or false", ex.Message);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("${user_config.gramps_card_language}", null)]
    [InlineData(" Auto ", null)]
    [InlineData("ru", "ru")]
    [InlineData("de-AT", "de")]
    [InlineData("pt_br", "pt-BR")]
    [InlineData("Russian", "ru")]
    [InlineData("русский", "ru")]
    public void FromEnvironment_Reads_Card_Language(string? value, string? expected)
    {
        var config = LoadConfig(readOnlyEnv: null, cardLanguage: value);

        Assert.Equal(expected, config.CardLanguage);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("${user_config.gramps_created_tag}", null)]
    [InlineData(" Entered by MCP ", "Entered by MCP")]
    public void FromEnvironment_Reads_The_Tag_For_New_Records(string? value, string? expected)
    {
        var config = LoadConfig(readOnlyEnv: null, createdTag: value);

        Assert.Equal(expected, config.CreatedTag);
    }

    [Fact]
    public void FromEnvironment_Rejects_A_Language_The_Card_Lacks()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, cardLanguage: "tlh"));

        Assert.Contains("GRAMPS_CARD_LANGUAGE must be auto or one of German (de), English (en), Spanish (es), " +
            "French (fr), Portuguese (pt-BR), Russian (ru); \"tlh\" is not",
            ex.Message);
    }

    [Theory]
    [InlineData("https://gramps.example.com", "https://gramps.example.com")]
    [InlineData(" http://localhost:5000/ ", "http://localhost:5000")]
    [InlineData("HTTPS://gramps.example.com/", "HTTPS://gramps.example.com")]
    public void FromEnvironment_Reads_Api_Url(string value, string expected)
    {
        var config = LoadConfig(readOnlyEnv: null, apiUrl: value);

        Assert.Equal(expected, config.ApiUrl);
    }

    [Theory]
    [InlineData("gramps.example.com")]
    [InlineData("localhost:5000")]
    [InlineData("192.168.1.10:5000")]
    [InlineData("//gramps.example.com")]
    [InlineData("/gramps")]
    [InlineData("ftp://gramps.example.com")]
    [InlineData("https://")]
    [InlineData("\"https://gramps.example.com\"")]
    public void FromEnvironment_Rejects_An_Api_Url_That_Is_Not_A_Web_Address(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, apiUrl: value));

        Assert.Contains("GRAMPS_API_URL must be a web address that starts with http:// or https://", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("${user_config.gramps_api_url}")]
    public void FromEnvironment_Requires_An_Api_Url(string? value)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => LoadConfig(readOnlyEnv: null, apiUrl: value));

        Assert.Contains("GRAMPS_API_URL is not set or empty", ex.Message);
        Assert.DoesNotContain("must be a web address", ex.Message);
    }

    [Fact]
    public void FromEnvironment_Trims_The_Tree_Id()
    {
        var config = LoadConfig(readOnlyEnv: null, treeId: " 1f0c-tree\n");

        Assert.Equal("1f0c-tree", config.TreeId);
    }

    private static GrampsConfig LoadConfig(
        string? readOnlyEnv,
        string? username = "user",
        string? password = "pass",
        string? refreshToken = null,
        string? mediaResourcesEnabled = null,
        string? mediaMaxBytes = null,
        string? mediaAllowedMimeTypes = null,
        string? mediaAllowPrivate = null,
        string? mutationSerialize = null,
        string? mutationMinIntervalMs = null,
        string? mediaUploadDirs = null,
        string? mediaUploadMaxBytes = null,
        string? confirmation = null,
        string? requireUserInteraction = null,
        string? mediaUploadHosts = null,
        string? cardLanguage = null,
        string? createdTag = null,
        string? apiUrl = "https://gramps-web.test/",
        string? treeId = "tree") =>
        WithEnvironment(
            GrampsConfig.FromEnvironment,
            readOnlyEnv,
            username,
            password,
            refreshToken,
            mediaResourcesEnabled,
            mediaMaxBytes,
            mediaAllowedMimeTypes,
            mediaAllowPrivate,
            mutationSerialize,
            mutationMinIntervalMs,
            mediaUploadDirs,
            mediaUploadMaxBytes,
            confirmation,
            requireUserInteraction,
            mediaUploadHosts,
            cardLanguage,
            createdTag,
            apiUrl,
            treeId);

    private static T WithEnvironment<T>(
        Func<T> action,
        string? readOnlyEnv = null,
        string? username = "user",
        string? password = "pass",
        string? refreshToken = null,
        string? mediaResourcesEnabled = null,
        string? mediaMaxBytes = null,
        string? mediaAllowedMimeTypes = null,
        string? mediaAllowPrivate = null,
        string? mutationSerialize = null,
        string? mutationMinIntervalMs = null,
        string? mediaUploadDirs = null,
        string? mediaUploadMaxBytes = null,
        string? confirmation = null,
        string? requireUserInteraction = null,
        string? mediaUploadHosts = null,
        string? cardLanguage = null,
        string? createdTag = null,
        string? apiUrl = "https://gramps-web.test/",
        string? treeId = "tree")
    {
        lock (EnvironmentLock)
        {
            var previous = CaptureEnvironment();
            try
            {
                Environment.SetEnvironmentVariable("GRAMPS_API_URL", apiUrl);
                Environment.SetEnvironmentVariable("GRAMPS_USERNAME", username);
                Environment.SetEnvironmentVariable("GRAMPS_PASSWORD", password);
                Environment.SetEnvironmentVariable("GRAMPS_REFRESH_TOKEN", refreshToken);
                Environment.SetEnvironmentVariable("GRAMPS_TREE_ID", treeId);
                Environment.SetEnvironmentVariable("GRAMPS_READ_ONLY", readOnlyEnv);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_RESOURCES_ENABLED", mediaResourcesEnabled);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_MAX_BYTES", mediaMaxBytes);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_ALLOWED_MIME_TYPES", mediaAllowedMimeTypes);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_ALLOW_PRIVATE", mediaAllowPrivate);
                Environment.SetEnvironmentVariable("GRAMPS_MUTATION_SERIALIZE", mutationSerialize);
                Environment.SetEnvironmentVariable("GRAMPS_MUTATION_MIN_INTERVAL_MS", mutationMinIntervalMs);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_DIRS", mediaUploadDirs);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_MAX_BYTES", mediaUploadMaxBytes);
                Environment.SetEnvironmentVariable("GRAMPS_CONFIRMATION", confirmation);
                Environment.SetEnvironmentVariable("GRAMPS_REQUIRE_USER_INTERACTION", requireUserInteraction);
                Environment.SetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_HOSTS", mediaUploadHosts);
                Environment.SetEnvironmentVariable("GRAMPS_CARD_LANGUAGE", cardLanguage);
                Environment.SetEnvironmentVariable("GRAMPS_CREATED_TAG", createdTag);

                return action();
            }
            finally
            {
                RestoreEnvironment(previous);
            }
        }
    }

    private static Dictionary<string, string?> CaptureEnvironment()
    {
        return new Dictionary<string, string?>
        {
            ["GRAMPS_API_URL"] = Environment.GetEnvironmentVariable("GRAMPS_API_URL"),
            ["GRAMPS_USERNAME"] = Environment.GetEnvironmentVariable("GRAMPS_USERNAME"),
            ["GRAMPS_PASSWORD"] = Environment.GetEnvironmentVariable("GRAMPS_PASSWORD"),
            ["GRAMPS_REFRESH_TOKEN"] = Environment.GetEnvironmentVariable("GRAMPS_REFRESH_TOKEN"),
            ["GRAMPS_TREE_ID"] = Environment.GetEnvironmentVariable("GRAMPS_TREE_ID"),
            ["GRAMPS_READ_ONLY"] = Environment.GetEnvironmentVariable("GRAMPS_READ_ONLY"),
            ["GRAMPS_MEDIA_RESOURCES_ENABLED"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_RESOURCES_ENABLED"),
            ["GRAMPS_MEDIA_MAX_BYTES"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_MAX_BYTES"),
            ["GRAMPS_MEDIA_ALLOWED_MIME_TYPES"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_ALLOWED_MIME_TYPES"),
            ["GRAMPS_MEDIA_ALLOW_PRIVATE"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_ALLOW_PRIVATE"),
            ["GRAMPS_MUTATION_SERIALIZE"] = Environment.GetEnvironmentVariable("GRAMPS_MUTATION_SERIALIZE"),
            ["GRAMPS_MUTATION_MIN_INTERVAL_MS"] = Environment.GetEnvironmentVariable("GRAMPS_MUTATION_MIN_INTERVAL_MS"),
            ["GRAMPS_MEDIA_UPLOAD_DIRS"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_DIRS"),
            ["GRAMPS_MEDIA_UPLOAD_MAX_BYTES"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_MAX_BYTES"),
            ["GRAMPS_CONFIRMATION"] = Environment.GetEnvironmentVariable("GRAMPS_CONFIRMATION"),
            ["GRAMPS_REQUIRE_USER_INTERACTION"] = Environment.GetEnvironmentVariable("GRAMPS_REQUIRE_USER_INTERACTION"),
            ["GRAMPS_MEDIA_UPLOAD_HOSTS"] = Environment.GetEnvironmentVariable("GRAMPS_MEDIA_UPLOAD_HOSTS"),
            ["GRAMPS_CARD_LANGUAGE"] = Environment.GetEnvironmentVariable("GRAMPS_CARD_LANGUAGE"),
            ["GRAMPS_CREATED_TAG"] = Environment.GetEnvironmentVariable("GRAMPS_CREATED_TAG")
        };
    }

    private static void RestoreEnvironment(Dictionary<string, string?> previous)
    {
        foreach (var (name, value) in previous)
            Environment.SetEnvironmentVariable(name, value);
    }
}
