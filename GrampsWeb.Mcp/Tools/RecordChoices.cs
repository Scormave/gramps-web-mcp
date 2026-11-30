using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using Entry = GrampsWeb.Mcp.Tools.RecordBatchTools.Entry;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// What the user may choose in the change card of create_records before saving: which records to leave out, and
/// corrections to names and texts. The card offers the links and fields read here, and confirm_change applies the
/// choices to the Gramps JSON of the records.
/// </summary>
internal static class RecordChoices
{
    /// <summary>Longest corrected value, except a note's text.</summary>
    internal const int MaxValueLength = 500;

    /// <summary>Longest corrected note text.</summary>
    internal const int MaxNoteLength = 100_000;

    /// <summary>
    /// How one record of the call depends on the others, by index in the call.
    /// </summary>
    /// <param name="Needs">Records it cannot be saved without, such as a citation's new source.</param>
    /// <param name="From">
    /// Records it is there for, such as the people listing an event or the citations of a source: when the user
    /// leaves out all of them, the card leaves this one out too. Empty for a record that stands on its own.
    /// </param>
    internal sealed record Links(IReadOnlyList<int> Needs, IReadOnlyList<int> From);

    /// <summary>A field the user may correct in the card.</summary>
    /// <param name="Id">How the card and confirm_change name it, such as <c>firstName</c> or <c>surnames.0</c>.</param>
    /// <param name="Label">What the card calls it: an identifier it translates, such as <c>patronymic</c>.</param>
    /// <param name="Value">The value now.</param>
    /// <param name="Max">The longest value allowed.</param>
    /// <param name="Multiline">Whether the value may span lines, as a note's text does.</param>
    /// <param name="Path">Where the value is in the record's Gramps JSON; numbers index lists.</param>
    internal sealed record EditableField(string Id, string Label, string Value, int Max, bool Multiline, string[] Path);

    /// <summary>The links between the records of the call, by index.</summary>
    internal static Links[] Dependencies(IReadOnlyList<Entry> entries)
    {
        var byHandle = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < entries.Count; i++)
            byHandle[entries[i].Handle] = i;

        var needs = entries.Select(_ => new SortedSet<int>()).ToArray();
        var from = entries.Select(_ => new SortedSet<int>()).ToArray();
        for (var i = 0; i < entries.Count; i++)
        {
            var source = i;
            Visit(entries[i].Json, null, (field, handle) =>
            {
                if (!byHandle.TryGetValue(handle, out var target) || target == source)
                    return;
                switch (field)
                {
                    case "source_handle":
                        needs[source].Add(target);
                        from[target].Add(source);
                        break;
                    case "event_ref_list" or "citation_list" or "note_list" or "place" or "placeref_list"
                        or "reporef_list" or "tag_list":
                        from[target].Add(source);
                        break;
                    // People link one another and their families only as members: leaving one out takes nobody
                    // else along. Media are never new records here.
                }
            });
        }

        // A family of new people only is there for them: without all of them it would be empty.
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Record is not FamilyRecord)
                continue;
            var members = Members(entries[i].Json).ToList();
            if (members.Count > 0 && members.All(byHandle.ContainsKey))
                from[i].UnionWith(members.Select(m => byHandle[m]).Where(m => m != i));
        }

        return needs.Select((n, i) => new Links(n.ToList(), from[i].ToList())).ToArray();
    }

    /// <summary>The handles of a family's father, mother and children in its Gramps JSON.</summary>
    internal static IEnumerable<string> Members(JsonObject family)
    {
        foreach (var name in new[] { "father_handle", "mother_handle" })
        {
            if (Text(family[name]) is { Length: > 0 } handle)
                yield return handle;
        }

        foreach (var child in (family["child_ref_list"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Text(child["ref"]) is { Length: > 0 } handle)
                yield return handle;
        }
    }

    /// <summary>
    /// Calls <paramref name="link"/> with each handle in a record's Gramps JSON and the field that holds it: the
    /// field's name, such as <c>place</c> or <c>citation_list</c>, or for a <c>{ref}</c> the list's name, such as
    /// <c>event_ref_list</c>. It reads the same fields create_records takes <c>"#key"</c> in.
    /// </summary>
    internal static void Visit(JsonNode? node, string? owner, Action<string, string> link)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj)
                {
                    if (value is JsonValue && RecordBatchTools.HandleFields.ContainsKey(name))
                    {
                        if (Text(value) is { Length: > 0 } handle)
                            link(name, handle);
                    }
                    else if (name == "ref" && value is JsonValue && owner != null
                             && RecordBatchTools.RefLists.ContainsKey(owner))
                    {
                        if (Text(value) is { Length: > 0 } handle)
                            link(owner, handle);
                    }
                    else if (value is JsonArray list && RecordBatchTools.HandleLists.ContainsKey(name))
                    {
                        foreach (var item in list)
                        {
                            if (Text(item) is { Length: > 0 } handle)
                                link(name, handle);
                        }
                    }
                    else
                    {
                        Visit(value, name, link);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                    Visit(item, owner, link);
                break;
        }
    }

    /// <summary>
    /// Takes the links to <paramref name="skipped"/> handles out of a record's Gramps JSON: a field holding one is
    /// removed, and so is a list item naming one, such as an event reference or a child.
    /// </summary>
    internal static void Strip(JsonNode? node, string? owner, IReadOnlySet<string> skipped)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToList())
                {
                    if (value is JsonValue && RecordBatchTools.HandleFields.ContainsKey(name))
                    {
                        if (Text(value) is { } handle && skipped.Contains(handle))
                            obj.Remove(name);
                    }
                    else if (value is JsonArray refs && RecordBatchTools.RefLists.ContainsKey(name))
                    {
                        for (var i = refs.Count - 1; i >= 0; i--)
                        {
                            if (refs[i] is JsonObject item && Text(item["ref"]) is { } handle && skipped.Contains(handle))
                                refs.RemoveAt(i);
                        }

                        Strip(refs, name, skipped);
                    }
                    else if (value is JsonArray list && RecordBatchTools.HandleLists.ContainsKey(name))
                    {
                        for (var i = list.Count - 1; i >= 0; i--)
                        {
                            if (Text(list[i]) is { } handle && skipped.Contains(handle))
                                list.RemoveAt(i);
                        }
                    }
                    else
                    {
                        Strip(value, name, skipped);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                    Strip(item, owner, skipped);
                break;
        }
    }

    /// <summary>
    /// The fields of a record the user may correct in the card, those with a value: a person's given name and
    /// surnames (patronymic and matronymic first), an event's description, a place's name, a note's text, a
    /// source's title, a citation's page and a repository's name.
    /// </summary>
    internal static List<EditableField> Fields(Entry entry)
    {
        var json = entry.Json;
        var fields = new List<EditableField>();

        void Add(string id, string label, bool multiline, params string[] path)
        {
            if (Get(json, path) is { } value && !string.IsNullOrWhiteSpace(value))
                fields.Add(new EditableField(id, label, value, multiline ? MaxNoteLength : MaxValueLength, multiline, path));
        }

        switch (entry.Record.GrampsClass)
        {
            case "Person":
                Add("firstName", "firstName", false, "primary_name", "first_name");
                var surnames = (json["primary_name"]?["surname_list"] as JsonArray ?? [])
                    .Select((s, i) => (Origin: Text(s?["origintype"]), Index: i))
                    .OrderBy(s => GrampsSurname.IsParentName(s.Origin) ? 0 : 1)
                    .ThenBy(s => s.Index);
                foreach (var (origin, index) in surnames)
                {
                    var label = GrampsSurname.IsParentName(origin, patronymicOnly: true) ? "patronymic"
                        : GrampsSurname.IsParentName(origin) ? "matronymic"
                        : "surname";
                    var at = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    Add($"surnames.{at}", label, false, "primary_name", "surname_list", at, "surname");
                }

                break;
            case "Event":
                Add("description", "description", false, "description");
                break;
            case "Place":
                Add("name", "name", false, "name", "value");
                break;
            case "Note":
                Add("text", "text", true, "text", "string");
                break;
            case "Source":
                Add("title", "title", false, "title");
                break;
            case "Citation":
                Add("page", "page", false, "page");
                break;
            case "Repository":
                Add("name", "name", false, "name");
                break;
        }

        return fields;
    }

    /// <summary>
    /// The corrected value to store, or a validation error: a value is trimmed and may not be empty, longer than
    /// the field allows, or hold control characters; a note's text keeps its line breaks, tabs and spacing.
    /// </summary>
    internal static string CheckValue(Entry entry, EditableField field, string? value)
    {
        var where = $"{entry.Where} {field.Id}";
        var text = field.Multiline ? value ?? "" : (value ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text))
            throw McpToolErrors.ValidationError(
                $"Error: edits leave {where} empty; give a value, or leave the field as it was.");
        if (text.Length > field.Max)
            throw McpToolErrors.ValidationError(
                $"Error: edits give {where} {text.Length} characters, and it takes up to {field.Max}.");
        if (text.Any(c => char.IsControl(c) && !(field.Multiline && c is '\n' or '\r' or '\t')))
            throw McpToolErrors.ValidationError(
                field.Multiline
                    ? $"Error: edits give {where} control characters; only line breaks and tabs are allowed."
                    : $"Error: edits give {where} line breaks or other control characters; it takes one line.");
        return text;
    }

    /// <summary>The value at <paramref name="path"/> in <paramref name="json"/>, or null.</summary>
    internal static string? Get(JsonNode? json, IEnumerable<string> path)
    {
        var node = json;
        foreach (var step in path)
            node = Step(node, step);
        return Text(node);
    }

    /// <summary>Sets the value at <paramref name="path"/>, which <see cref="Fields"/> found in place.</summary>
    internal static void Set(JsonNode json, string[] path, string value)
    {
        var node = json;
        foreach (var step in path[..^1])
            node = Step(node, step) ?? throw new InvalidOperationException($"No {step} in the record.");
        if (node is not JsonObject parent)
            throw new InvalidOperationException($"No {path[^1]} in the record.");
        parent[path[^1]] = value;
    }

    /// <summary>
    /// How create_records names a record after the user corrected it, as it names a new record: a person by their
    /// name, a place, source or repository by its name or title, a citation by its page; other records keep
    /// <paramref name="label"/>.
    /// </summary>
    internal static string Label(Entry entry, JsonObject json, string label)
    {
        switch (entry.Record.GrampsClass)
        {
            case "Person":
                try
                {
                    return json["primary_name"]?.Deserialize<GrampsName>(GrampsJson.Options) is { } name
                        ? GrampsValueFormatter.FormatName(name)
                        : label;
                }
                catch (JsonException)
                {
                    return label;
                }
            case "Place":
                return Get(json, ["name", "value"]) ?? label;
            case "Source":
                return Get(json, ["title"]) ?? label;
            case "Citation":
                return Get(json, ["page"]) ?? label;
            case "Repository":
                return Get(json, ["name"]) ?? label;
            default:
                return label;
        }
    }

    /// <summary>A short line for the reply on what a correction changed.</summary>
    internal static string Describe(Entry entry, EditableField field, string value) =>
        field.Multiline
            ? $"{entry.Where} {field.Id}: text changed (now {value.Length} characters)"
            : $"{entry.Where} {field.Id}: \"{field.Value}\" → \"{value}\"";

    /// <summary>The edits of one call, checked: each names a record that is kept and one of its fields, once.</summary>
    internal static IEnumerable<(int Record, EditableField Field, string Value)> CheckEdits(
        IReadOnlyList<Entry> entries, IReadOnlySet<int> skipped, IReadOnlyList<CardEdit?> edits)
    {
        var seen = new HashSet<(int, string)>();
        foreach (var edit in edits)
        {
            if (edit is null)
                throw McpToolErrors.ValidationError("Error: edits has an empty item; give each as {record, field, value}.");
            if (edit.Record < 0 || edit.Record >= entries.Count)
                throw McpToolErrors.ValidationError(
                    $"Error: edits name record {edit.Record}, but the card has records 0 to {entries.Count - 1}.");
            var entry = entries[edit.Record];
            if (skipped.Contains(edit.Record))
                throw McpToolErrors.ValidationError(
                    $"Error: edits change {entry.Where}, which skip leaves out; keep the record or drop the edit.");

            var fields = Fields(entry);
            var id = edit.Field?.Trim() ?? "";
            var field = fields.FirstOrDefault(f => f.Id == id)
                        ?? throw McpToolErrors.ValidationError(fields.Count == 0
                            ? $"Error: edits change {entry.Where} \"{id}\", but the card offers no field of it to correct."
                            : $"Error: edits change {entry.Where} \"{id}\", which the card does not offer; it offers " +
                              $"{string.Join(", ", fields.Select(f => f.Id))}.");
            if (!seen.Add((edit.Record, field.Id)))
                throw McpToolErrors.ValidationError($"Error: edits change {entry.Where} {field.Id} twice; give it once.");
            yield return (edit.Record, field, CheckValue(entry, field, edit.Value));
        }
    }

    private static JsonNode? Step(JsonNode? node, string step) =>
        node switch
        {
            JsonObject obj => obj[step],
            JsonArray array when int.TryParse(step, System.Globalization.NumberStyles.None,
                                     System.Globalization.CultureInfo.InvariantCulture, out var index)
                                 && index < array.Count => array[index],
            _ => null
        };

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
