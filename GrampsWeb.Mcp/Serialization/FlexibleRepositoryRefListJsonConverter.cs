using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleRepositoryRefList"/> from a JSON string, array, or null. A link object with
/// another field, a field of the wrong kind or no handle is refused, as is an entry that is neither a string nor an
/// object.
/// </summary>
public sealed class FlexibleRepositoryRefListJsonConverter : JsonConverter<FlexibleRepositoryRefList?>
{
    private static readonly char[] LineDelimiters = ['|', '\n', '\r'];

    private static readonly InputShape LinkShape = new(
        "ref (handle), call_number (callNumber), media_type (mediaType), note_list (noteList) and private",
        [
            new InputField(InputValueKind.Text, "ref", "handle") { Required = true },
            new InputField(InputValueKind.Text, "call_number", "callNumber"),
            new InputField(InputValueKind.Text, "media_type", "mediaType"),
            new InputField(InputValueKind.Handles, "note_list", "noteList"),
            new InputField(InputValueKind.Flag, "private")
        ]);

    public override FlexibleRepositoryRefList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                    $"Unexpected token {reader.TokenType} for repository ref list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleRepositoryRefList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexibleRepositoryRefList? ParseFromString(string? s, JsonSerializerOptions options)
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
                throw new JsonInputException($"Invalid JSON for repository reference list: {ex.Message}", ex);
            }
        }

        var list = new List<GrampsRepositoryRef>();
        foreach (var seg in SplitSegments(s))
        {
            var rr = ParseRepositoryRefLine(seg);
            if (rr != null)
                list.Add(rr);
        }

        return new FlexibleRepositoryRefList { Items = list.ToArray() };
    }

    private static IEnumerable<string> SplitSegments(string s) =>
        s.Split(LineDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p));

    internal static GrampsRepositoryRef? ParseRepositoryRefLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var parts = line.Split(':', 3, StringSplitOptions.None);
        var @ref = parts[0].Trim();
        if (string.IsNullOrEmpty(@ref))
            throw new JsonInputException($"Repository ref handle cannot be empty. Line: \"{line}\"");

        var callNumber = parts.Length > 1 ? parts[1].Trim() : null;
        var mediaType = parts.Length > 2 ? parts[2].Trim() : null;

        return new GrampsRepositoryRef
        {
            Ref = @ref,
            CallNumber = string.IsNullOrEmpty(callNumber) ? null : callNumber,
            MediaType = string.IsNullOrEmpty(mediaType) ? null : mediaType
        };
    }

    private static FlexibleRepositoryRefList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<GrampsRepositoryRef>();
        var position = 0;
        foreach (var el in array.EnumerateArray())
        {
            position++;
            var where = $"repository link {position}";
            InputShape.CheckEntry(el.ValueKind, where);
            if (el.ValueKind == JsonValueKind.String)
            {
                var seg = el.GetString();
                if (string.IsNullOrWhiteSpace(seg))
                    continue;
                list.Add(ParseRepositoryRefLine(seg)!);
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                LinkShape.Check(el, where);
                var rr = el.Deserialize<GrampsRepositoryRef>(options);
                if (rr != null)
                    list.Add(rr);
            }
        }

        return new FlexibleRepositoryRefList { Items = list.ToArray() };
    }
}
