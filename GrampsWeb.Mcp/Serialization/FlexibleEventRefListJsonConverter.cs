using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Requests;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleEventRefList"/> from a JSON string, array, or null. A link object with another
/// field, a field of the wrong kind or no handle is refused, as is an entry that is neither a string nor an object.
/// </summary>
public sealed class FlexibleEventRefListJsonConverter : JsonConverter<FlexibleEventRefList?>
{
    private static readonly char[] Delimiters = [',', '|', '\n', '\r'];

    private static readonly InputShape LinkShape = new(
        "ref (handle), role, note_list (noteList) and attributes (attribute_list)",
        [
            new InputField(InputValueKind.Text, "ref", "handle") { Required = true },
            new InputField(InputValueKind.TypeName, "role"),
            new InputField(InputValueKind.Handles, "note_list", "noteList"),
            new InputField(InputValueKind.Attributes, "attributes", "attribute_list", "attributeList")
        ],
        CitationFieldMessage);

    public override FlexibleEventRefList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                    $"Unexpected token {reader.TokenType} for event reference list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleEventRefList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexibleEventRefList? ParseFromString(string? s, JsonSerializerOptions options)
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
            // Report a refused link instead of treating the text as no list at all.
            catch (JsonException ex) when (ex is not JsonInputException)
            {
                return null;
            }
        }

        var list = new List<EventRefRequest>();
        foreach (var segment in SplitSegments(s))
        {
            var item = ParseEventRefLine(segment);
            if (item != null)
                list.Add(item);
        }

        return new FlexibleEventRefList { Items = list.ToArray() };
    }

    private static IEnumerable<string> SplitSegments(string s) =>
        s.Split(Delimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => !string.IsNullOrWhiteSpace(part));

    internal static EventRefRequest? ParseEventRefLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var idx = line.IndexOf("::", StringComparison.Ordinal);
        var href = idx < 0 ? line : line[..idx];
        var role = idx < 0 ? "" : line[(idx + 2)..];
        href = href.Trim();
        role = role.Trim();

        if (string.IsNullOrEmpty(href))
            throw new JsonException($"Event handle cannot be empty. Line: \"{line}\"");

        // The person and family tools give a bare handle their own default role (see EventRoles.CheckAsync).
        return string.IsNullOrEmpty(role)
            ? new EventRefRequest { Ref = href, BareHandle = true }
            : new EventRefRequest { Ref = href, Role = role };
    }

    /// <summary>The MCP keeps no citations on an event link, so a citation list there gets its own message.</summary>
    private static string? CitationFieldMessage(string name, string where) =>
        name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant() is "citationlist" or "citations"
            or "citationhandles"
            ? $"Field \"{name}\" in {where}: a link to an event takes no citations here. " +
              "Cite the event through its own citationHandles instead."
            : null;

    private static FlexibleEventRefList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<EventRefRequest>();
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            position++;
            var where = $"event link {position}";
            InputShape.CheckEntry(element.ValueKind, where);
            if (element.ValueKind == JsonValueKind.String)
            {
                var segment = element.GetString();
                if (string.IsNullOrWhiteSpace(segment))
                    continue;
                list.Add(ParseEventRefLine(segment)!);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                LinkShape.Check(element, where);
                var item = element.Deserialize<EventRefRequest>(options);
                if (item != null)
                    list.Add(item);
            }
        }

        return new FlexibleEventRefList { Items = list.ToArray() };
    }
}
