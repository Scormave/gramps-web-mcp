using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

public sealed class FlexibleChildRefListJsonConverter : JsonConverter<FlexibleChildRefList?>
{
    private static readonly char[] Delimiters = [',', '|', '\n', '\r'];

    public override FlexibleChildRefList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return ParseFromString(reader.GetString(), options);
            case JsonTokenType.StartArray:
                return ReadArray(ref reader, options);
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
            // Report an unknown field instead of treating the text as no list at all.
            catch (JsonException ex) when (ex is not JsonInputException)
            {
                return null;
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
            throw new JsonException($"Child handle cannot be empty. Line: \"{line}\"");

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

    private static FlexibleChildRefList ReadArray(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var list = new List<GrampsChildRef>();
        var position = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            position++;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                {
                    var seg = reader.GetString();
                    if (string.IsNullOrWhiteSpace(seg))
                        break;
                    list.Add(ParseChildRefLine(seg)!);
                    break;
                }
                case JsonTokenType.StartObject:
                {
                    using var doc = JsonDocument.ParseValue(ref reader);
                    CheckFields(doc.RootElement, position);
                    var item = doc.RootElement.Deserialize<GrampsChildRef>(options);
                    if (item != null)
                        list.Add(item);
                    break;
                }
                default:
                    reader.Skip();
                    break;
            }
        }

        return new FlexibleChildRefList { Items = list.ToArray() };
    }

    private static FlexibleChildRefList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<GrampsChildRef>();
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            position++;
            if (element.ValueKind == JsonValueKind.String)
            {
                var segment = element.GetString();
                if (string.IsNullOrWhiteSpace(segment))
                    continue;
                list.Add(ParseChildRefLine(segment)!);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                CheckFields(element, position);
                var item = element.Deserialize<GrampsChildRef>(options);
                if (item != null)
                    list.Add(item);
            }
        }

        return new FlexibleChildRefList { Items = list.ToArray() };
    }

    /// <summary>
    /// Refuses a child reference object with a field the converter would drop without a word. Gramps child
    /// references have no tags, so <c>tag_list</c> gets its own message.
    /// </summary>
    /// <param name="item">The child reference object.</param>
    /// <param name="position">The object's 1-based position in the list.</param>
    private static void CheckFields(JsonElement item, int position)
    {
        var unknown = item.EnumerateObject()
            .Select(property => property.Name)
            .Where(name => name != "_class" && !GrampsChildRefJsonConverter.KnownKeys.Contains(name))
            .ToList();
        if (unknown.Count == 0)
            return;

        var where = $"child reference {position}";
        if (unknown.FirstOrDefault(IsTagField) is { } tagField)
            throw new JsonInputException(
                $"Field \"{tagField}\" in {where}: a child's link to a family has no tags in Gramps. " +
                "Tag the child or the family through its own tagHandles instead.");
        throw new JsonInputException(
            $"Unknown {(unknown.Count == 1 ? "field" : "fields")} " +
            $"{string.Join(", ", unknown.Select(name => $"\"{name}\""))} in {where}. " +
            "Accepted fields: ref, frel (fatherRel), mrel (motherRel), citation_list (citationList), " +
            "note_list (noteList) and private.");
    }

    private static bool IsTagField(string name) =>
        name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant() is "taglist" or "tags" or "taghandles";
}
