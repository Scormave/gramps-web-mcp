using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleUrlList"/> from a JSON array, a string of <c>Type: URL</c> lines, or null. A URL
/// object with another field or a field of the wrong kind is refused, as is an entry that is neither a string nor an
/// object.
/// </summary>
public sealed class FlexibleUrlListJsonConverter : JsonConverter<FlexibleUrlList?>
{
    private static readonly InputShape UrlShape = new(
        "type, path, desc and private",
        [
            new InputField(InputValueKind.TypeName, "type"),
            new InputField(InputValueKind.Text, "path"),
            new InputField(InputValueKind.Text, "desc"),
            new InputField(InputValueKind.Flag, "private")
        ]);

    private static readonly char[] LineDelimiters = ['|', '\n', '\r'];

    private const string WebHome = "Web Home";

    public override FlexibleUrlList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return ParseFromString(reader.GetString(), options);
            case JsonTokenType.StartArray:
            {
                using var doc = JsonDocument.ParseValue(ref reader);
                return ReadFromJsonArray(doc.RootElement, options);
            }
            default:
                throw new JsonException(
                    $"Unexpected token {reader.TokenType} for URL list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleUrlList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexibleUrlList? ParseFromString(string? s, JsonSerializerOptions options)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;

        s = s.Trim();
        if (s.Length > 0 && s[0] == '[')
        {
            try
            {
                using var doc = JsonDocument.Parse(s);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return null;
                return ReadFromJsonArray(doc.RootElement, options);
            }
            // Refuse the text instead of treating it as no list at all.
            catch (JsonException ex) when (ex is not JsonInputException)
            {
                throw new JsonInputException($"Invalid JSON for URL list: {ex.Message}", ex);
            }
        }

        var list = new List<GrampsUrl>();
        foreach (var seg in SplitSegments(s))
        {
            var u = ParseUrlLine(seg);
            if (u != null)
                list.Add(u);
        }

        return new FlexibleUrlList { Items = list.ToArray() };
    }

    private static IEnumerable<string> SplitSegments(string s) =>
        s.Split(LineDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p));

    /// <summary>
    /// First <c>:</c> separates type from path; path may be followed by <c> — </c> or <c> - </c> and description.
    /// A bare link such as <c>https://example.org</c> has no type and is a Web Home link.
    /// </summary>
    internal static GrampsUrl? ParseUrlLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var idx = line.IndexOf(':');
        if (idx < 0)
            throw new JsonInputException($"URL entry must use \"Type: URL\" (colon). Got: \"{line}\"");

        var bare = line.AsSpan(idx + 1).StartsWith("//", StringComparison.Ordinal);
        var type = bare ? WebHome : line[..idx].Trim();
        var rest = bare ? line : line[(idx + 1)..].Trim();
        if (string.IsNullOrEmpty(type))
            throw new JsonInputException($"URL type cannot be empty. Line: \"{line}\"");

        string path;
        string? desc = null;

        var em = rest.IndexOf(" — ", StringComparison.Ordinal);
        if (em >= 0)
        {
            path = rest[..em].Trim();
            desc = rest[(em + 3)..].Trim();
        }
        else
        {
            var asc = rest.IndexOf(" - ", StringComparison.Ordinal);
            if (asc >= 0)
            {
                path = rest[..asc].Trim();
                desc = rest[(asc + 3)..].Trim();
            }
            else
                path = rest;
        }

        if (string.IsNullOrEmpty(path))
            throw new JsonInputException($"URL path cannot be empty. Line: \"{line}\"");

        return new GrampsUrl { Type = type, Path = path, Description = string.IsNullOrEmpty(desc) ? null : desc };
    }

    private static FlexibleUrlList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<GrampsUrl>();
        var position = 0;
        foreach (var el in array.EnumerateArray())
        {
            position++;
            var where = $"URL {position}";
            InputShape.CheckEntry(el.ValueKind, where);
            if (el.ValueKind == JsonValueKind.String)
            {
                var seg = el.GetString();
                if (string.IsNullOrWhiteSpace(seg))
                    continue;
                list.Add(ParseUrlLine(seg)!);
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                UrlShape.Check(el, where);
                var u = el.Deserialize<GrampsUrl>(options);
                if (u != null)
                    list.Add(u);
            }
        }

        return new FlexibleUrlList { Items = list.ToArray() };
    }
}
