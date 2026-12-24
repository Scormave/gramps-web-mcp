using System.Text;
using System.Text.Json.Nodes;

namespace GrampsWeb.Mcp.Config;

/// <summary>
/// The languages of the change card: one file per language in <c>Resources/CardLanguages</c>, embedded in the
/// assembly and named by its language code, such as <c>de.json</c> or <c>pt-BR.json</c>. A new file adds a
/// language to the card and to <c>GRAMPS_CARD_LANGUAGE</c>.
/// </summary>
internal static class CardLanguages
{
    private const string Prefix = "GrampsWeb.Mcp.CardLanguages.";

    private const string Suffix = ".json";

    /// <summary>The names of the language in its file; not a text of the card.</summary>
    private const string NamesKey = "names";

    /// <summary>The language codes, sorted.</summary>
    public static IReadOnlyList<string> Codes { get; } = typeof(CardLanguages).Assembly
        .GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(Suffix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..^Suffix.Length])
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>What people call each language: its English name first, then its own name.</summary>
    private static readonly Dictionary<string, string[]> Names = Codes.ToDictionary(
        code => code,
        code => Load(code)[NamesKey]!.AsArray().Select(name => name!.GetValue<string>()).ToArray(),
        StringComparer.Ordinal);

    /// <summary>The languages for an error message, such as <c>German (de), English (en)</c>.</summary>
    public static string Listed => string.Join(", ", Codes.Select(code => $"{Names[code][0]} ({code})"));

    /// <summary>
    /// The language for <paramref name="value"/>, a code such as <c>de</c>, <c>de-AT</c> or <c>pt_BR</c> or a name
    /// such as <c>German</c> or <c>Deutsch</c>: that language, else another variant of it, else null. The card picks
    /// its language from the app's locale, always a code, in the same way.
    /// </summary>
    public static string? Match(string value)
    {
        var wanted = value.Trim().Replace('_', '-');
        return Codes.FirstOrDefault(code => string.Equals(code, wanted, StringComparison.OrdinalIgnoreCase))
               ?? Codes.FirstOrDefault(code => Names[code].Contains(wanted, StringComparer.OrdinalIgnoreCase))
               ?? Codes.FirstOrDefault(code => string.Equals(Base(code), Base(wanted), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The texts of the language <paramref name="code"/>, one of <see cref="Codes"/>.</summary>
    public static JsonObject Read(string code)
    {
        var texts = Load(code);
        texts.Remove(NamesKey);
        return texts;
    }

    private static JsonObject Load(string code)
    {
        using var stream = typeof(CardLanguages).Assembly.GetManifestResourceStream(Prefix + code + Suffix)
            ?? throw new InvalidOperationException($"The change card has no language \"{code}\".");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return JsonNode.Parse(reader.ReadToEnd())!.AsObject();
    }

    private static string Base(string code) => code.Split('-')[0];
}
