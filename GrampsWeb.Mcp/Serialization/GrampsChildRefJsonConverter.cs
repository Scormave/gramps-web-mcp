using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Child refs are usually objects; some API payloads use a plain handle string.
/// </summary>
public sealed class GrampsChildRefJsonConverter : JsonConverter<GrampsChildRef?>
{
    internal static readonly string[] RefKeys = ["ref", "handle"];
    internal static readonly string[] FatherRelKeys = ["frel", "fatherRel", "father_rel", "fatherRelationship"];
    internal static readonly string[] MotherRelKeys = ["mrel", "motherRel", "mother_rel", "motherRelationship"];
    internal static readonly string[] PrivateKeys = ["private"];
    internal static readonly string[] CitationKeys = ["citation_list", "citationList"];
    internal static readonly string[] NoteKeys = ["note_list", "noteList"];

    /// <summary>Every key <see cref="Read"/> takes from a child reference object; matched case-insensitively.</summary>
    internal static readonly IReadOnlySet<string> KnownKeys = new HashSet<string>(
        [.. RefKeys, .. FatherRelKeys, .. MotherRelKeys, .. PrivateKeys, .. CitationKeys, .. NoteKeys],
        StringComparer.OrdinalIgnoreCase);

    public override GrampsChildRef? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.String)
            return new GrampsChildRef { Ref = reader.GetString() };

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            return new GrampsChildRef
            {
                Ref = JsonElementPropertyReader.GetString(root, RefKeys),
                FatherRelType = JsonElementPropertyReader.GetString(root, FatherRelKeys),
                MotherRelType = JsonElementPropertyReader.GetString(root, MotherRelKeys),
                Private = JsonElementPropertyReader.GetBool(root, PrivateKeys),
                CitationList = JsonElementPropertyReader.GetStringArrayOrEmpty(root, CitationKeys),
                NoteList = JsonElementPropertyReader.GetStringArrayOrEmpty(root, NoteKeys)
            };
        }

        throw new JsonException($"Unexpected token {reader.TokenType} for {nameof(GrampsChildRef)}");
    }

    public override void Write(Utf8JsonWriter writer, GrampsChildRef? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        if (!string.IsNullOrEmpty(value.Ref))
            writer.WriteString("ref", value.Ref);
        if (!string.IsNullOrEmpty(value.FatherRelType))
            writer.WriteString("frel", value.FatherRelType);
        if (!string.IsNullOrEmpty(value.MotherRelType))
            writer.WriteString("mrel", value.MotherRelType);
        if (value.Private)
            writer.WriteBoolean("private", true);
        // An empty citation or note list is written, so replacing a stored child link with one removes them.
        // Gramps child references have no tag_list: Gramps Web refuses an object with one.
        WriteHandles(writer, "citation_list", value.CitationList);
        WriteHandles(writer, "note_list", value.NoteList);

        writer.WriteEndObject();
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
}
