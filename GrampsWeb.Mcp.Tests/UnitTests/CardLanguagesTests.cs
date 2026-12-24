using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Tools;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// The texts of the change card in <c>Resources/CardLanguages</c>: every language must have what the card reads
/// from the English file, since the card shows a missing text as nothing or as "undefined".
/// </summary>
public partial class CardLanguagesTests
{
    /// <summary>
    /// The plural forms (CLDR categories, as Intl.PluralRules names them) each language needs. Spanish, French and
    /// Portuguese also have "many", for whole millions; the card then takes "other".
    /// </summary>
    private static readonly Dictionary<string, string[]> PluralForms = new()
    {
        ["de"] = ["one", "other"],
        ["en"] = ["one", "other"],
        ["es"] = ["one", "other"],
        ["fr"] = ["one", "other"],
        ["pt-BR"] = ["one", "other"],
        ["ru"] = ["one", "few", "many", "other"],
    };

    private static readonly HashSet<string> Categories = ["zero", "one", "two", "few", "many", "other"];

    public static TheoryData<string> Languages => new(CardLanguages.Codes);

    [Fact]
    public void Codes_Are_The_Embedded_Languages()
    {
        Assert.Equal(PluralForms.Keys.Order(StringComparer.Ordinal), CardLanguages.Codes);
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData(" RU ", "ru")]
    [InlineData("de-AT", "de")]
    [InlineData("en_GB", "en")]
    [InlineData("pt-br", "pt-BR")]
    [InlineData("pt_BR", "pt-BR")]
    [InlineData("pt", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("it", null)]
    [InlineData("rum", null)]
    [InlineData("", null)]
    public void Match_Finds_The_Language_Or_Another_Variant_Of_It(string value, string? expected)
    {
        Assert.Equal(expected, CardLanguages.Match(value));
    }

    [Theory]
    [InlineData("English", "en")]
    [InlineData("german", "de")]
    [InlineData(" Deutsch ", "de")]
    [InlineData("ESPAÑOL", "es")]
    [InlineData("espanol", "es")]
    [InlineData("Français", "fr")]
    [InlineData("francais", "fr")]
    [InlineData("Portuguese", "pt-BR")]
    [InlineData("Português brasileiro", "pt-BR")]
    [InlineData("Русский", "ru")]
    [InlineData("Klingon", null)]
    [InlineData("Russ", null)]
    public void Match_Finds_The_Language_By_Its_Name(string value, string? expected)
    {
        Assert.Equal(expected, CardLanguages.Match(value));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Names_Are_Not_Texts_Of_The_Card(string code)
    {
        Assert.False(CardLanguages.Read(code).ContainsKey("names"));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_Language_Has_The_Texts_Of_The_English_File(string code)
    {
        Assert.Equal(Texts("en").Keys.Order(StringComparer.Ordinal), Texts(code).Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each text keeps the placeholders of the English one, in every plural form, the names the assistant acts on,
    /// and a space at its start or end, which joins it to another text.
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_Text_Keeps_The_Placeholders_And_Names_Of_The_English_One(string code)
    {
        var english = Texts("en");
        foreach (var (path, forms) in Texts(code))
        {
            var original = english[path]["other"];
            foreach (var (form, text) in forms)
            {
                var at = $"{code}.json {path} ({form})";
                Assert.False(string.IsNullOrWhiteSpace(text), $"{at} is empty");
                Assert.True(Kept(original).SequenceEqual(Kept(text)),
                    $"{at} has {string.Join(", ", Kept(text))}; expected {string.Join(", ", Kept(original))}");
                Assert.True(original.StartsWith(' ') == text.StartsWith(' ') && original.EndsWith(' ') == text.EndsWith(' '),
                    $"{at} differs from English in the space at its start or end");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Texts_With_Plural_Forms_Have_Those_Of_The_Language(string code)
    {
        var counted = Texts(code).Where(text => text.Value.Count > 1).ToList();

        Assert.NotEmpty(counted);
        foreach (var (path, forms) in counted)
            Assert.True(forms.Keys.Order(StringComparer.Ordinal).SequenceEqual(PluralForms[code].Order(StringComparer.Ordinal)),
                $"{code}.json {path} has the forms {string.Join(", ", forms.Keys)}; expected {string.Join(", ", PluralForms[code])}");
    }

    /// <summary>
    /// The two buttons of a card differ, also where a language has one word for "undo" and "cancel", as French
    /// does, and the texts that name a button use its label.
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Buttons_Differ_And_Are_Named_As_Labelled(string code)
    {
        var texts = Texts(code).ToDictionary(text => text.Key, text => text.Value["other"]);
        var cancel = texts["cancel"];

        foreach (var kind in new[] { "create", "delete", "merge", "undo" })
        {
            var primary = texts[$"kinds.{kind}.primary"];
            Assert.NotEqual(cancel, primary);
            Assert.Contains(primary, texts[$"kinds.{kind}.intro"], StringComparison.Ordinal);
            Assert.Contains(cancel, texts[$"kinds.{kind}.intro"], StringComparison.Ordinal);
        }

        Assert.Contains(cancel, texts["noneKept"], StringComparison.Ordinal);
        Assert.Contains(texts["edit.open"], texts["kinds.create.hintEdit"], StringComparison.Ordinal);
    }

    /// <summary>The served card holds every language, and the one set, if any; another setting gets another URI.</summary>
    [Fact]
    public void Card_Holds_The_Texts_And_The_Language_Set()
    {
        var auto = McpApps.ChangeCard(null);
        var russian = McpApps.ChangeCard("ru");

        Assert.Contains("const FIXED_LANGUAGE = null;", auto.Html);
        Assert.Contains("const FIXED_LANGUAGE = \"ru\";", russian.Html);
        foreach (var card in new[] { auto, russian })
        {
            Assert.Matches("^ui://gramps/change-card/[0-9a-f]{12}$", card.Uri);
            Assert.DoesNotContain("__CARD_LANGUAGE", card.Html);
            var line = StringsLine().Match(card.Html);
            Assert.True(line.Success, "The card does not define STRINGS on one line");
            Assert.DoesNotContain("<", line.Groups[1].Value);
            var strings = JsonNode.Parse(line.Groups[1].Value)!.AsObject();
            Assert.Equal(CardLanguages.Codes, strings.Select(language => language.Key));
            Assert.All(strings, language =>
                Assert.True(JsonNode.DeepEquals(CardLanguages.Read(language.Key), language.Value)));
        }

        Assert.NotEqual(auto.Uri, russian.Uri);
        Assert.Same(auto, McpApps.ChangeCard(null));
    }

    /// <summary>The settings and their documentation list the languages the card has.</summary>
    [Theory]
    [InlineData(".env.example")]
    [InlineData("docker-compose.example.yml")]
    [InlineData("server.json")]
    [InlineData("GrampsWeb.Mcp/docs/CONFIGURATION.md")]
    public void Settings_List_The_Languages(string path)
    {
        var others = CardLanguages.Codes.Where(code => code != "en").ToList();
        var expected = $"en, {string.Join(", ", others.SkipLast(1))} or {others[^1]}";

        Assert.Contains(expected, ReadText(path).Replace("`", ""), StringComparison.Ordinal);
    }

    /// <summary>The extension's form names the languages in words, each of which the setting accepts.</summary>
    [Fact]
    public void Extension_Form_Names_The_Languages()
    {
        // The packaging script fills this placeholder, the only one outside a string.
        var manifest = JsonNode.Parse(ReadText("mcpb/manifest.template.json").Replace("__PLATFORMS__", "[]"))!;
        var description = manifest["user_config"]!["gramps_card_language"]!["description"]!.GetValue<string>();
        var named = description[(description.IndexOf("), ", StringComparison.Ordinal) + 3)..]
            .Split([", ", " or "], StringSplitOptions.None);

        Assert.Equal(CardLanguages.Codes, named.Select(CardLanguages.Match).Order(StringComparer.Ordinal));
    }

    private static string ReadText(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "gramps-web-mcp.sln")))
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
        }

        throw new InvalidOperationException("Repository root with gramps-web-mcp.sln not found.");
    }

    /// <summary>The texts of a language by path, such as <c>kinds.create.done</c>, each with its plural forms.</summary>
    private static Dictionary<string, Dictionary<string, string>> Texts(string code)
    {
        var texts = new Dictionary<string, Dictionary<string, string>>();
        Collect(CardLanguages.Read(code), "");
        return texts;

        void Collect(JsonObject node, string prefix)
        {
            foreach (var (name, value) in node)
            {
                var path = prefix + name;
                if (value is not JsonObject inner)
                    texts[path] = new() { ["other"] = value!.GetValue<string>() };
                else if (inner.All(form => Categories.Contains(form.Key)))
                    texts[path] = inner.ToDictionary(form => form.Key, form => form.Value!.GetValue<string>());
                else
                    Collect(inner, path + ".");
            }
        }
    }

    private static IEnumerable<string> Kept(string text) =>
        KeptPart().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\w+\}|confirm_change|token:|GRAMPS_CONFIRMATION=off")]
    private static partial Regex KeptPart();

    [GeneratedRegex(@"^  const STRINGS = (\{.*\});\r?$", RegexOptions.Multiline)]
    private static partial Regex StringsLine();
}
