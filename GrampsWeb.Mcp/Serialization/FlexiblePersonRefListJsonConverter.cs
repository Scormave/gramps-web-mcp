using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexiblePersonRefList"/> from a JSON string, array, or null. An association object with
/// another field, a field of the wrong kind or no handle is refused, as is an entry that is neither a string nor an
/// object.
/// </summary>
public sealed class FlexiblePersonRefListJsonConverter : JsonConverter<FlexiblePersonRefList?>
{
    private static readonly char[] LineDelimiters = ['|', '\n', '\r'];

    private static readonly InputShape AssociationShape = new(
        "ref (handle), rel (relationship), citation_list (citationList), note_list (noteList) and private",
        [
            new InputField(InputValueKind.Text, "ref", "handle") { Required = true },
            new InputField(InputValueKind.Text, "rel", "relationship"),
            new InputField(InputValueKind.Handles, "citation_list", "citationList"),
            new InputField(InputValueKind.Handles, "note_list", "noteList"),
            new InputField(InputValueKind.Flag, "private")
        ]);

    public override FlexiblePersonRefList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                    $"Unexpected token {reader.TokenType} for person association list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexiblePersonRefList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexiblePersonRefList? ParseFromString(string? s, JsonSerializerOptions options)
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
                throw new JsonInputException($"Invalid JSON for person association list: {ex.Message}", ex);
            }
        }

        var list = new List<GrampsPersonRef>();
        foreach (var seg in SplitSegments(s))
        {
            var p = ParseAssociationLine(seg);
            if (p != null)
                list.Add(p);
        }

        return new FlexiblePersonRefList { Items = list.ToArray() };
    }

    private static IEnumerable<string> SplitSegments(string s) =>
        s.Split(LineDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p));

    /// <summary>Split on first <c>::</c>; left is person handle, right is relationship (trimmed).</summary>
    internal static GrampsPersonRef? ParseAssociationLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var idx = line.IndexOf("::", StringComparison.Ordinal);
        if (idx < 0)
            throw new JsonInputException(
                $"Person association must use \"HANDLE:: relationship\" (double colon). Got: \"{line}\"");

        var href = line[..idx].Trim();
        var rel = line[(idx + 2)..].Trim();
        if (string.IsNullOrEmpty(href))
            throw new JsonInputException($"Person handle cannot be empty. Line: \"{line}\"");

        return new GrampsPersonRef { Ref = href, Relationship = string.IsNullOrEmpty(rel) ? null : rel };
    }

    private static FlexiblePersonRefList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<GrampsPersonRef>();
        var position = 0;
        foreach (var el in array.EnumerateArray())
        {
            position++;
            var where = $"association {position}";
            InputShape.CheckEntry(el.ValueKind, where);
            if (el.ValueKind == JsonValueKind.String)
            {
                var seg = el.GetString();
                if (string.IsNullOrWhiteSpace(seg))
                    continue;
                list.Add(ParseAssociationLine(seg)!);
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                AssociationShape.Check(el, where);
                var p = el.Deserialize<GrampsPersonRef>(options);
                if (p != null)
                    list.Add(p);
            }
        }

        return new FlexiblePersonRefList { Items = list.ToArray() };
    }
}
