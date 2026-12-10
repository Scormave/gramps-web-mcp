using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleMediaLinkList"/> from a JSON string, array, or null. Strings are read as
/// handle lists (<see cref="FlexibleHandleListJsonConverter"/>); array entries may be handles or objects with
/// <c>ref</c> / <c>handle</c> / <c>id</c>, <c>region</c> / <c>rect</c> and the link's <c>attributes</c>,
/// <c>citation_list</c> and <c>note_list</c>. An empty citation or note list stays empty, so replace mode can clear one.
/// A link object with another field, a field of the wrong kind or no handle is refused, as is an entry that is
/// neither a string nor an object.
/// </summary>
public sealed class FlexibleMediaLinkListJsonConverter : JsonConverter<FlexibleMediaLinkList?>
{
    private static readonly string[] CitationKeys = ["citation_list", "citationList"];
    private static readonly string[] NoteKeys = ["note_list", "noteList"];

    private static readonly InputShape LinkShape = new(
        "ref (handle, id), region (rect), attributes (attribute_list), citation_list (citationList) and " +
        "note_list (noteList)",
        [
            new InputField(InputValueKind.Text, "ref", "handle", "id") { Required = true },
            new InputField(InputValueKind.Any, "region", "rect"),
            new InputField(InputValueKind.Attributes, "attributes", "attribute_list", "attributeList"),
            new InputField(InputValueKind.Handles, CitationKeys),
            new InputField(InputValueKind.Handles, NoteKeys)
        ]);

    public override FlexibleMediaLinkList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                return FromArray(doc.RootElement, options);
            }
            default:
                throw new JsonException(
                    $"Unexpected token {reader.TokenType} for media link list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleMediaLinkList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var link in value.Items)
        {
            if (link.Region is null && link.Attributes is null && link.Citations is null && link.Notes is null)
            {
                writer.WriteStringValue(link.Ref);
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("ref", link.Ref);
            if (link.Region is not null)
            {
                writer.WritePropertyName("region");
                writer.WriteStartArray();
                foreach (var edge in link.Region.ToArray())
                    writer.WriteNumberValue(edge);
                writer.WriteEndArray();
            }

            if (link.Attributes is not null)
            {
                writer.WritePropertyName("attributes");
                GrampsAttributeJson.ToNode(link.Attributes).WriteTo(writer);
            }

            WriteHandles(writer, "citation_list", link.Citations);
            WriteHandles(writer, "note_list", link.Notes);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteHandles(Utf8JsonWriter writer, string name, string[]? handles)
    {
        if (handles is null)
            return;
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var handle in handles)
            writer.WriteStringValue(handle);
        writer.WriteEndArray();
    }

    /// <summary>
    /// Whitespace-only → null (omit). Leading <c>[</c> → JSON array, refused when it is not valid JSON. Otherwise a
    /// delimiter-separated handle list.
    /// </summary>
    private static FlexibleMediaLinkList? ParseFromString(string? s, JsonSerializerOptions options)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;

        s = s.Trim();
        if (s[0] == '[')
        {
            try
            {
                using var doc = JsonDocument.Parse(s);
                return doc.RootElement.ValueKind == JsonValueKind.Array ? FromArray(doc.RootElement, options) : null;
            }
            // Refuse the text instead of treating it as no list at all.
            catch (JsonException ex) when (ex is not JsonInputException)
            {
                throw new JsonInputException($"Invalid JSON for media link list: {ex.Message}", ex);
            }
        }

        var handles = FlexibleHandleListJsonConverter.ParseFromString(s);
        return handles is null ? null : new FlexibleMediaLinkList { Items = handles.Select(h => new MediaLink(h)).ToArray() };
    }

    private static FlexibleMediaLinkList FromArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<MediaLink>();
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            position++;
            if (ReadLink(element, position, options) is { } link)
                list.Add(link);
        }

        return new FlexibleMediaLinkList { Items = list.ToArray() };
    }

    private static MediaLink? ReadLink(JsonElement element, int position, JsonSerializerOptions options)
    {
        var where = $"media link {position}";
        InputShape.CheckEntry(element.ValueKind, where);
        if (element.ValueKind == JsonValueKind.String)
            return string.IsNullOrWhiteSpace(element.GetString()) ? null : new MediaLink(element.GetString()!.Trim());
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        LinkShape.Check(element, where);
        var handle = JsonElementPropertyReader.GetString(element, "ref", "handle", "id")!;
        var link = new MediaLink(
            handle.Trim(),
            Attributes: GrampsAttributeJson.ReadProperty(element, options),
            Citations: ReadHandles(element, CitationKeys),
            Notes: ReadHandles(element, NoteKeys));
        var regionElement = FindProperty(element, "region", "rect");
        if (regionElement is null)
            return link;
        return MediaRegion.TryRead(regionElement.Value, out var region, out var error)
            ? link with { Region = region }
            : link with { RegionError = error };
    }

    /// <summary>The trimmed, non-empty handles of a list property; an empty list when it is sent as [], null when absent.</summary>
    private static string[]? ReadHandles(JsonElement element, string[] names) =>
        JsonElementPropertyReader.GetStringArrayOrEmpty(element, names)
            ?.Select(handle => handle.Trim())
            .Where(handle => handle.Length > 0)
            .ToArray();

    private static JsonElement? FindProperty(JsonElement element, params string[] names)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (names.Any(name => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return property.Value;
        }

        return null;
    }
}
