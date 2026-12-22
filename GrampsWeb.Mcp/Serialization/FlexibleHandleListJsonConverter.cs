using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexibleHandleList"/> from a JSON string, array, or null. An array entry that is neither a
/// string nor an object, or an object with another field than <c>ref</c> / <c>handle</c> or without one, is refused.
/// </summary>
public sealed class FlexibleHandleListJsonConverter : JsonConverter<FlexibleHandleList?>
{
    private static readonly char[] Delimiters = [',', ';', '|', '\n', '\r', '\t'];

    public override FlexibleHandleList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
            {
                var s = reader.GetString();
                var handles = ParseFromString(s, check: true);
                return handles is null ? null : new FlexibleHandleList { Handles = handles };
            }
            case JsonTokenType.StartArray:
            {
                using var doc = JsonDocument.ParseValue(ref reader);
                return new FlexibleHandleList { Handles = ParseJsonArray(doc.RootElement, check: true) };
            }
            default:
                throw new JsonException(
                    $"Unexpected token {reader.TokenType} for handle list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleHandleList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var h in value.Handles)
            writer.WriteStringValue(h);
        writer.WriteEndArray();
    }

    /// <summary>
    /// Whitespace-only → null (omit). Leading <c>[</c> → JSON array, refused when it is not valid JSON. Otherwise
    /// delimiter-split (one handle with no delimiters → one element).
    /// </summary>
    /// <param name="s">The text.</param>
    /// <param name="check">
    /// Set for a handle list argument: refuse array entries as <see cref="FlexibleHandleListJsonConverter"/> does.
    /// Other lists read this way, such as sort keys, are not checked.
    /// </param>
    internal static string[]? ParseFromString(string? s, bool check = false)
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
                return ParseJsonArray(doc.RootElement, check);
            }
            // Refuse the text instead of treating it as no list at all.
            catch (JsonException ex) when (ex is not JsonInputException)
            {
                throw new JsonInputException($"Invalid JSON for list: {ex.Message}", ex);
            }
        }

        var parts = s.Split(Delimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : parts;
    }

    private static string[] ParseJsonArray(JsonElement array, bool check)
    {
        var list = new List<string>();
        var position = 0;
        foreach (var el in array.EnumerateArray())
        {
            position++;
            if (check)
            {
                var where = $"handle list entry {position}";
                InputShape.CheckEntry(el.ValueKind, where);
                if (el.ValueKind == JsonValueKind.Object)
                    InputShape.HandleEntry.Check(el, where);
            }

            var h = HandleElementReader.ReadHandleFromElement(el);
            if (!string.IsNullOrWhiteSpace(h))
                list.Add(h.Trim());
        }

        return list.ToArray();
    }
}
