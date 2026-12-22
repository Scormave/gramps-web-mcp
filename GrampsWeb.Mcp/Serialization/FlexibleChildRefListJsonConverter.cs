using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleChildRefList"/> from a JSON array, a string of <c>HANDLE::relationship</c>
/// segments, or null. A child reference object with another field, a field of the wrong kind or no handle is
/// refused, as is an entry that is neither a string nor an object.
/// </summary>
public sealed class FlexibleChildRefListJsonConverter : JsonConverter<FlexibleChildRefList?>
{
    private static readonly char[] Delimiters = [',', '|', '\n', '\r'];

    private static readonly InputShape ChildShape = new(
        "ref, frel (fatherRel), mrel (motherRel), citation_list (citationList), note_list (noteList) and private",
        [
            new InputField(InputValueKind.Text, GrampsChildRefJsonConverter.RefKeys) { Required = true },
            new InputField(InputValueKind.Text, GrampsChildRefJsonConverter.FatherRelKeys),
            new InputField(InputValueKind.Text, GrampsChildRefJsonConverter.MotherRelKeys),
            new InputField(InputValueKind.Handles, GrampsChildRefJsonConverter.CitationKeys),
            new InputField(InputValueKind.Handles, GrampsChildRefJsonConverter.NoteKeys),
            new InputField(InputValueKind.Flag, GrampsChildRefJsonConverter.PrivateKeys)
        ],
        TagFieldMessage);

    public override FlexibleChildRefList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                    $"Unexpected token {reader.TokenType} for child reference list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleChildRefList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexibleChildRefList? ParseFromString(string? s, JsonSerializerOptions options)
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
                throw new JsonInputException($"Invalid JSON for child reference list: {ex.Message}", ex);
            }
        }

        var list = new List<GrampsChildRef>();
        foreach (var segment in SplitSegments(s))
        {
            var item = ParseChildRefLine(segment);
            if (item != null)
                list.Add(item);
        }

        return new FlexibleChildRefList { Items = list.ToArray() };
    }

    private static IEnumerable<string> SplitSegments(string s) =>
        s.Split(Delimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => !string.IsNullOrWhiteSpace(part));

    internal static GrampsChildRef? ParseChildRefLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var idx = line.IndexOf("::", StringComparison.Ordinal);
        var href = idx < 0 ? line : line[..idx];
        var relType = idx < 0 ? "" : line[(idx + 2)..];
        href = href.Trim();
        relType = relType.Trim();

        if (string.IsNullOrEmpty(href))
            throw new JsonInputException($"Child handle cannot be empty. Line: \"{line}\"");

        // A bare handle takes Birth for a new link; an update leaves a stored link to the child as it is.
        var bare = string.IsNullOrEmpty(relType);
        relType = bare ? "Birth" : relType;

        return new GrampsChildRef
        {
            Ref = href,
            FatherRelType = relType,
            MotherRelType = relType,
            BareHandle = bare
        };
    }

    private static FlexibleChildRefList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<GrampsChildRef>();
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            position++;
            var where = $"child reference {position}";
            InputShape.CheckEntry(element.ValueKind, where);
            if (element.ValueKind == JsonValueKind.String)
            {
                var segment = element.GetString();
                if (string.IsNullOrWhiteSpace(segment))
                    continue;
                list.Add(ParseChildRefLine(segment)!);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                ChildShape.Check(element, where);
                var item = element.Deserialize<GrampsChildRef>(options);
                if (item != null)
                    list.Add(item);
            }
        }

        return new FlexibleChildRefList { Items = list.ToArray() };
    }

    /// <summary>Gramps child references have no tags, so a tag field gets a message of its own.</summary>
    private static string? TagFieldMessage(string name, string where) =>
        IsTagField(name)
            ? $"Field \"{name}\" in {where}: a child's link to a family has no tags in Gramps. " +
              "Tag the child or the family through its own tagHandles instead."
            : null;

    private static bool IsTagField(string name) =>
        name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant() is "taglist" or "tags" or "taghandles";
}
