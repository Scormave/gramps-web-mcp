using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>Shared event-ref object parsing for model and request types.</summary>
internal static class EventRefJsonParsing
{
    /// <summary>
    /// The fields of an event reference object. A citation or note list sent as <c>[]</c> stays an empty list, apart
    /// from a missing one, so that replacing a stored link with it removes them.
    /// </summary>
    internal static (string? Ref, string? Role, string[]? CitationList, string[]? NoteList, GrampsAttribute[]? AttributeList)
        ReadFields(JsonElement root, JsonSerializerOptions options) =>
        (
            JsonElementPropertyReader.GetString(root, "ref", "handle"),
            ReadRole(root),
            JsonElementPropertyReader.GetStringArrayOrEmpty(root, "citation_list", "citationList"),
            JsonElementPropertyReader.GetStringArrayOrEmpty(root, "note_list", "noteList"),
            GrampsAttributeJson.ReadProperty(root, options));

    /// <summary>Writes a handle list, an empty one too; nothing for null.</summary>
    internal static void WriteHandles(Utf8JsonWriter writer, string name, string[]? handles)
    {
        if (handles is null)
            return;
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var handle in handles)
            writer.WriteStringValue(handle);
        writer.WriteEndArray();
    }

    private static string? ReadRole(JsonElement root)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (!prop.Name.Equals("role", StringComparison.OrdinalIgnoreCase))
                continue;

            return prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.Object => GrampsWireTypeObject.TryReadPreferredString(prop.Value),
                _ => null
            };
        }

        return null;
    }
}

/// <summary>
/// Event refs accept Gramps snake_case and common AI camelCase aliases on read.
/// </summary>
public sealed class GrampsEventRefJsonConverter : JsonConverter<GrampsEventRef?>
{
    public override GrampsEventRef? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.String)
            return new GrampsEventRef { Ref = reader.GetString() };

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var (refVal, role, citationList, noteList, attributeList) = EventRefJsonParsing.ReadFields(doc.RootElement, options);
            return new GrampsEventRef
            {
                Ref = refVal,
                Role = role,
                CitationList = citationList,
                NoteList = noteList,
                AttributeList = attributeList
            };
        }

        throw new JsonException($"Unexpected token {reader.TokenType} for {nameof(GrampsEventRef)}");
    }

    public override void Write(Utf8JsonWriter writer, GrampsEventRef? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        if (!string.IsNullOrEmpty(value.Ref))
            writer.WriteString("ref", value.Ref);
        if (!string.IsNullOrEmpty(value.Role))
            writer.WriteString("role", value.Role);
        // An empty citation or note list is written, so replacing a stored link with one removes them.
        EventRefJsonParsing.WriteHandles(writer, "citation_list", value.CitationList);
        EventRefJsonParsing.WriteHandles(writer, "note_list", value.NoteList);

        if (value.AttributeList is { Length: > 0 })
            GrampsAttributeJson.WriteProperty(writer, value.AttributeList);

        writer.WriteEndObject();
    }
}

/// <summary>
/// Event ref request bodies accept the same aliases as <see cref="GrampsEventRefJsonConverter"/>.
/// </summary>
public sealed class EventRefRequestJsonConverter : JsonConverter<EventRefRequest?>
{
    public override EventRefRequest? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.String)
            return new EventRefRequest { Ref = reader.GetString() };

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var (refVal, role, citationList, noteList, attributeList) = EventRefJsonParsing.ReadFields(doc.RootElement, options);
            return new EventRefRequest
            {
                Ref = refVal,
                Role = role,
                CitationList = citationList,
                NoteList = noteList,
                AttributeList = attributeList
            };
        }

        throw new JsonException($"Unexpected token {reader.TokenType} for {nameof(EventRefRequest)}");
    }

    public override void Write(Utf8JsonWriter writer, EventRefRequest? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        if (!string.IsNullOrEmpty(value.Ref))
            writer.WriteString("ref", value.Ref);
        if (!string.IsNullOrEmpty(value.Role))
            writer.WriteString("role", value.Role);
        // An empty citation or note list is written, so replacing a stored link with one removes them.
        EventRefJsonParsing.WriteHandles(writer, "citation_list", value.CitationList);
        EventRefJsonParsing.WriteHandles(writer, "note_list", value.NoteList);

        // An empty list is sent too, so that on update it removes the stored attributes.
        GrampsAttributeJson.WriteProperty(writer, value.AttributeList);

        writer.WriteEndObject();
    }
}
