using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;

namespace GrampsWeb.Mcp.Serialization;

/// <summary>The kind of JSON value an input field takes; JSON null is accepted for every kind and means the field is absent.</summary>
internal enum InputValueKind
{
    /// <summary>A string.</summary>
    Text,

    /// <summary>A string, or a Gramps type object such as <c>{"string": "Primary"}</c>.</summary>
    TypeName,

    /// <summary>true or false.</summary>
    Flag,

    /// <summary>An array of handle or Gramps ID strings; the reader skips any other entry.</summary>
    Handles,

    /// <summary>An array of handle or Gramps ID strings, or of objects with <c>ref</c> / <c>handle</c>.</summary>
    HandleRefs,

    /// <summary>An attribute list: an array of attribute objects and <c>"Type: Value"</c> strings, or a string.</summary>
    Attributes,

    /// <summary>A date as text, such as <c>"1890-01-24"</c>, a year as a number, or a date object.</summary>
    Date,

    /// <summary>Any value; the reader checks it, as with dates and media regions.</summary>
    Any
}

/// <summary>One field of an <see cref="InputShape"/>: its names, matched case-insensitively, and its kind.</summary>
internal sealed record InputField(InputValueKind Kind, params string[] Names)
{
    /// <summary>Set when an object without this field, or with a blank string in it, is refused.</summary>
    public bool Required { get; init; }
}

/// <summary>
/// The fields an input object, such as a media link in a tool argument, takes. <see cref="Check"/> refuses a field
/// the reader would drop without a word: an unknown one, or one with a value of the wrong kind. Names match
/// case-insensitively, and <c>_class</c> is always accepted. Only tool arguments are checked: Gramps Web responses
/// are read without a shape, so a field a later Gramps version adds does not break reading.
/// </summary>
internal sealed class InputShape
{
    private readonly InputField[] _fields;
    private readonly string _accepted;
    private readonly Func<string, string, string?>? _unknownFieldMessage;

    /// <param name="accepted">The accepted fields as the error lists them, such as "ref, role and note_list (noteList)".</param>
    /// <param name="fields">The fields.</param>
    /// <param name="unknownFieldMessage">
    /// Optional: for an unknown field name and the object's description, a message of its own, or null for the
    /// usual one.
    /// </param>
    public InputShape(string accepted, InputField[] fields, Func<string, string, string?>? unknownFieldMessage = null)
    {
        _accepted = accepted;
        _fields = fields;
        _unknownFieldMessage = unknownFieldMessage;
    }

    /// <summary>The object in a handle list: a handle or Gramps ID under <c>ref</c> or <c>handle</c>.</summary>
    public static readonly InputShape HandleEntry = new(
        "ref (handle); the entry can also be the handle or Gramps ID itself as a string",
        [new InputField(InputValueKind.Text, "ref", "handle") { Required = true }]);

    /// <summary>A Gramps attribute: the objects of an attribute list, such as the attributes of a person or link.</summary>
    public static readonly InputShape Attribute = new(
        "type, value, citation_list, note_list and private",
        [
            new InputField(InputValueKind.TypeName, "type"),
            new InputField(InputValueKind.Text, "value"),
            new InputField(InputValueKind.HandleRefs, "citation_list"),
            new InputField(InputValueKind.HandleRefs, "note_list"),
            new InputField(InputValueKind.Flag, "private")
        ]);

    /// <summary>
    /// Refuses <paramref name="item"/> when it has an unknown field, a field with a value of the wrong kind or lacks
    /// a required one. Attribute lists inside it are checked as well.
    /// </summary>
    /// <param name="item">The object.</param>
    /// <param name="where">The object for the error, such as "media link 2".</param>
    public void Check(JsonElement item, string where)
    {
        var unknown = item.EnumerateObject()
            .Select(property => property.Name)
            .Where(name => name != "_class" && Find(name) is null)
            .ToList();
        if (unknown.Count > 0)
        {
            foreach (var name in unknown)
            {
                if (_unknownFieldMessage?.Invoke(name, where) is { } message)
                    throw new JsonInputException(message);
            }

            throw new JsonInputException(
                $"Unknown {(unknown.Count == 1 ? "field" : "fields")} " +
                $"{string.Join(", ", unknown.Select(name => $"\"{name}\""))} in {where}. Accepted fields: {_accepted}.");
        }

        foreach (var property in item.EnumerateObject())
        {
            if (property.Name != "_class")
                CheckValue(Find(property.Name)!, property, where);
        }

        foreach (var field in _fields.Where(field => field.Required))
        {
            // The first string under one of the names, which is the one the readers take.
            var value = item.EnumerateObject()
                .Where(property => Matches(field, property.Name) && property.Value.ValueKind == JsonValueKind.String)
                .Select(property => property.Value.GetString())
                .FirstOrDefault();
            if (string.IsNullOrWhiteSpace(value))
                throw new JsonInputException($"{Capitalize(where)} has no \"{field.Names[0]}\".");
        }
    }

    /// <summary>
    /// Refuses a list entry that is neither a string nor an object, such as a number, which the list readers
    /// would skip.
    /// </summary>
    /// <param name="kind">The entry's kind; null entries are skipped and not refused.</param>
    /// <param name="where">The entry for the error, such as "media link 2".</param>
    public static void CheckEntry(JsonValueKind kind, string where)
    {
        if (kind is not (JsonValueKind.String or JsonValueKind.Object or JsonValueKind.Null))
            throw new JsonInputException($"{Capitalize(where)} must be a string or an object, not {Describe(kind)}.");
    }

    /// <inheritdoc cref="CheckEntry(JsonValueKind, string)"/>
    public static void CheckEntry(JsonTokenType token, string where) =>
        CheckEntry(token switch
        {
            JsonTokenType.String => JsonValueKind.String,
            JsonTokenType.StartObject => JsonValueKind.Object,
            JsonTokenType.StartArray => JsonValueKind.Array,
            JsonTokenType.Number => JsonValueKind.Number,
            JsonTokenType.True => JsonValueKind.True,
            JsonTokenType.False => JsonValueKind.False,
            _ => JsonValueKind.Null
        }, where);

    /// <summary>
    /// Checks the entries of an attribute list: objects against <see cref="Attribute"/>, and no entry other than a
    /// string or an object. A string holding a JSON array is checked the same way.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <param name="where">The list's owner for the error, such as "media link 2", or null for a list argument.</param>
    public static void CheckAttributes(JsonElement list, string? where)
    {
        if (list.ValueKind == JsonValueKind.String)
        {
            if (list.GetString()?.TrimStart() is not ['[', ..] text)
                return;
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                return;
            }

            using (doc)
                CheckAttributes(doc.RootElement, where);
            return;
        }

        if (list.ValueKind != JsonValueKind.Array)
            return;
        var position = 0;
        foreach (var entry in list.EnumerateArray())
        {
            position++;
            var name = where is null ? $"attribute {position}" : $"attribute {position} of {where}";
            CheckEntry(entry.ValueKind, name);
            if (entry.ValueKind == JsonValueKind.Object)
                Attribute.Check(entry, name);
        }
    }

    /// <summary>"a string", "a number", … for an error message.</summary>
    public static string Describe(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        _ => "null"
    };

    private InputField? Find(string name) => _fields.FirstOrDefault(field => Matches(field, name));

    private static bool Matches(InputField field, string name) =>
        field.Names.Any(known => known.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static void CheckValue(InputField field, JsonProperty property, string where)
    {
        var value = property.Value;
        if (value.ValueKind == JsonValueKind.Null)
            return;

        var expected = field.Kind switch
        {
            InputValueKind.Text when value.ValueKind != JsonValueKind.String => "a string",
            InputValueKind.TypeName when value.ValueKind is not (JsonValueKind.String or JsonValueKind.Object) =>
                "a string",
            InputValueKind.Flag when value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) =>
                "true or false",
            InputValueKind.Handles or InputValueKind.HandleRefs when value.ValueKind != JsonValueKind.Array =>
                "a JSON array of handles or Gramps IDs, such as [\"C0001\"]",
            InputValueKind.Attributes when value.ValueKind is not (JsonValueKind.Array or JsonValueKind.String) =>
                "a JSON array of attributes, such as [{\"type\": \"Age\", \"value\": \"35\"}]",
            InputValueKind.Date
                when value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Object) =>
                "a date such as \"1890-01-24\" or \"from 1920 to 1950\"",
            _ => null
        };
        if (expected is not null)
            throw new JsonInputException(
                $"Field \"{property.Name}\" in {where} must be {expected}, not {Describe(value.ValueKind)}.");

        switch (field.Kind)
        {
            case InputValueKind.Handles or InputValueKind.HandleRefs:
                CheckHandles(value, field.Kind == InputValueKind.HandleRefs, $"field \"{property.Name}\" of {where}");
                break;
            case InputValueKind.Attributes:
                CheckAttributes(value, where);
                break;
        }
    }

    private static void CheckHandles(JsonElement list, bool objects, string where)
    {
        var position = 0;
        foreach (var entry in list.EnumerateArray())
        {
            position++;
            if (entry.ValueKind == JsonValueKind.String)
                continue;
            var name = $"entry {position} in {where}";
            if (objects && entry.ValueKind == JsonValueKind.Object)
            {
                HandleEntry.Check(entry, name);
                continue;
            }

            throw new JsonInputException(
                $"{Capitalize(name)} must be a handle or Gramps ID string, not {Describe(entry.ValueKind)}.");
        }
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
