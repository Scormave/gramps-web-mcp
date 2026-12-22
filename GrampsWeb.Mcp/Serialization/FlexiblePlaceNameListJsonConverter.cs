using System.Text.Json;
using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Dates;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>
/// Deserializes <see cref="FlexiblePlaceNameList"/> from a JSON array, a string of <c>Name::lang</c> lines, or null.
/// A name object with another field, a field of the wrong kind or no value is refused, as is an entry that is
/// neither a string nor an object.
/// </summary>
public sealed class FlexiblePlaceNameListJsonConverter : JsonConverter<FlexiblePlaceNameList?>
{
    private static readonly char[] LineDelimiters = ['\n', '\r'];

    private static readonly InputShape Shape = new(
        "value, lang and date",
        [
            new InputField(InputValueKind.Text, "value") { Required = true },
            new InputField(InputValueKind.Text, "lang"),
            new InputField(InputValueKind.Date, "date")
        ]);

    public override FlexiblePlaceNameList? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
                    $"Unexpected token {reader.TokenType} for place name list; use JSON array, string, or null.");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexiblePlaceNameList? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Items, options);
    }

    private static FlexiblePlaceNameList? ParseFromString(string? s, JsonSerializerOptions options)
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
                throw new JsonInputException($"Invalid JSON for place name list: {ex.Message}", ex);
            }
        }

        var list = new List<PlaceNameRequest>();
        foreach (var line in s.Split(LineDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var item = ParsePlaceNameLine(line, options);
            if (item != null)
                list.Add(item);
        }

        return new FlexiblePlaceNameList { Items = list.ToArray() };
    }

    internal static PlaceNameRequest? ParsePlaceNameLine(string line, JsonSerializerOptions options)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line))
            return null;

        var idx = line.IndexOf("::", StringComparison.Ordinal);
        var value = idx < 0 ? line : line[..idx];
        var lang = idx < 0 ? null : line[(idx + 2)..];
        value = value.Trim();
        lang = lang?.Trim();

        if (string.IsNullOrEmpty(value))
            throw new JsonInputException($"Place name value cannot be empty. Line: \"{line}\"");

        return new PlaceNameRequest
        {
            Value = value,
            Lang = string.IsNullOrWhiteSpace(lang) ? null : lang
        };
    }

    private static FlexiblePlaceNameList ReadFromJsonArray(JsonElement array, JsonSerializerOptions options)
    {
        var list = new List<PlaceNameRequest>();
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            position++;
            var where = $"place name {position}";
            InputShape.CheckEntry(element.ValueKind, where);
            if (element.ValueKind == JsonValueKind.String)
            {
                var segment = element.GetString();
                if (string.IsNullOrWhiteSpace(segment))
                    continue;
                list.Add(ParsePlaceNameLine(segment, options)!);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                Shape.Check(element, where);
                var item = ReadPlaceNameFromElement(element, options);
                if (item != null)
                    list.Add(item);
            }
        }

        return new FlexiblePlaceNameList { Items = list.ToArray() };
    }

    internal static PlaceNameRequest? ReadPlaceNameFromElement(JsonElement element, JsonSerializerOptions options)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var value = JsonElementPropertyReader.GetString(element, "value");
        if (string.IsNullOrWhiteSpace(value))
            return null;

        DateRequest? date = null;
        if (JsonElementPropertyReader.FindProperty(element, "date") is { } dateEl)
        {
            if (dateEl.ValueKind == JsonValueKind.String)
                date = AgentDateParser.ToDateRequestOrNull(dateEl.GetString(), DateComponentOrder.Iso);
            else if (dateEl.ValueKind == JsonValueKind.Number)
                date = AgentDateParser.ToDateRequestOrNull(dateEl.GetRawText(), DateComponentOrder.Iso);
            else if (dateEl.ValueKind == JsonValueKind.Object)
                date = dateEl.Deserialize<DateRequest>(options);
        }

        return new PlaceNameRequest
        {
            Value = value.Trim(),
            Lang = JsonElementPropertyReader.GetString(element, "lang"),
            Date = date
        };
    }
}
