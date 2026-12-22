using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// Keeps the settings form of the Claude Desktop extension in step with the environment variables it fills and
/// with the settings table of mcpb/README.md.
/// </summary>
public partial class ExtensionManifestTests
{
    private const string ManifestPath = "mcpb/manifest.template.json";

    private const string ReadmePath = "mcpb/README.md";

    /// <summary>Every setting of the form fills one variable, and no variable names a setting the form lacks.</summary>
    [Fact]
    public void Every_Setting_Fills_One_Variable()
    {
        var (titles, variables) = ReadManifest();

        Assert.Equal(titles.Keys.Order(), variables.Select(variable => variable.Setting).Order());
    }

    /// <summary>The README table lists the settings by their titles in the form, in the form's order.</summary>
    [Fact]
    public void Readme_Table_Lists_The_Settings_Of_The_Form()
    {
        var (titles, variables) = ReadManifest();
        var expected = titles.Select(setting =>
            $"{setting.Value} -> {variables.Single(variable => variable.Setting == setting.Key).Name}");

        var documented = SettingRow().Matches(ReadText(ReadmePath))
            .Select(row => $"{row.Groups[1].Value} -> {row.Groups[2].Value}");

        Assert.Equal(expected, documented);
    }

    /// <summary>Reads the form's setting titles by key, in order, and the variables that take a setting.</summary>
    private static (Dictionary<string, string> Titles, List<(string Name, string Setting)> Variables) ReadManifest()
    {
        // The packaging script fills this placeholder, the only one outside a string.
        using var manifest = JsonDocument.Parse(ReadText(ManifestPath).Replace("__PLATFORMS__", "[]"));
        var titles = manifest.RootElement.GetProperty("user_config").EnumerateObject()
            .ToDictionary(setting => setting.Name, setting => setting.Value.GetProperty("title").GetString()!);
        var variables = manifest.RootElement.GetProperty("server").GetProperty("mcp_config").GetProperty("env")
            .EnumerateObject()
            .Select(variable => (variable.Name, Setting: SettingReference().Match(variable.Value.GetString()!)))
            .Where(variable => variable.Setting.Success)
            .Select(variable => (variable.Name, variable.Setting.Groups[1].Value))
            .ToList();
        return (titles, variables);
    }

    private static string ReadText(string relativePath) =>
        File.ReadAllText(Path.Combine(FindRepositoryRoot(), relativePath)).Replace("\r\n", "\n");

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "gramps-web-mcp.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Repository root with gramps-web-mcp.sln not found.");
    }

    [GeneratedRegex(@"^\$\{user_config\.([^}]+)\}$")]
    private static partial Regex SettingReference();

    [GeneratedRegex(@"^\| ([^|]+) \| `(GRAMPS_\w+)` \|$", RegexOptions.Multiline)]
    private static partial Regex SettingRow();
}
