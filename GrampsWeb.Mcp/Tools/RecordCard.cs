using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using Entry = GrampsWeb.Mcp.Tools.RecordBatchTools.Entry;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// What the change card shows of records: each record with its title and main fields, links named by the
/// linked record (new records of the call, or existing ones read from the tree) instead of handles. The
/// records of create_records are new; those of delete_records and merge_records are in the tree.
/// </summary>
internal static class RecordCard
{
    /// <summary>The order records are shown in: the people and families the user checks first.</summary>
    private static readonly string[] ShownOrder =
        ["Person", "Family", "Event", "Citation", "Source", "Repository", "Place", "Media", "Note", "Tag"];

    /// <summary>A record in the tree that the card shows, such as one to delete or one of two to merge.</summary>
    /// <param name="Collection">Its collection, such as <c>people</c>.</param>
    /// <param name="Group">The card's section for it, such as <c>keep</c>; null groups it by class.</param>
    /// <param name="Data">Its Gramps JSON when already read; otherwise it is read here.</param>
    internal sealed record StoredItem(
        string Collection,
        string Handle,
        string? GrampsId,
        string? Group = null,
        JsonElement? Data = null);

    private const int NotePreviewLength = 300;
    private const int NoteLinkLength = 40;

    /// <summary>
    /// <c>[{index, class, title, key, path, details: [{field, text} or {field, links: [{label, new, index}]}],
    /// needs, from, fields}]</c>; <c>index</c> is the record's place in <paramref name="entries"/> (a link has
    /// it when it names a new record) and <c>field</c> an identifier the card translates, such as <c>events</c>
    /// or <c>father</c>. For the user's choices:
    /// <c>needs</c> and <c>from</c> list the indexes of the records it needs and is there for
    /// (<see cref="RecordChoices.Links"/>), and <c>fields</c> the values the user may correct,
    /// <c>[{id, label, value, max, multiline}]</c>; each is left out when empty.
    /// </summary>
    public static async Task<JsonArray> BuildAsync(GrampsApiClient client, List<Entry> entries)
    {
        var records = entries.Select((e, i) => (Entry: e, Model: Read(e), Index: i)).ToList();
        var dependencies = RecordChoices.Dependencies(entries);
        var byHandle = entries.ToDictionary(e => e.Handle, StringComparer.Ordinal);
        var indexes = entries.Select((e, i) => KeyValuePair.Create(e.Handle, i)).ToDictionary(StringComparer.Ordinal);

        // First pass collects the existing records linked, so they are read in one batch per collection.
        var wanted = new List<(string Collection, IEnumerable<string>? Handles)>();
        foreach (var (entry, model, _) in records)
        {
            await DetailsAsync(client, entry.Label, model, (collection, handle) =>
            {
                if (!byHandle.ContainsKey(handle))
                    wanted.Add((collection, [handle]));
                return null!;
            });
        }

        var labels = await LinkedObjectLabels.LoadAsync(client, wanted);
        var models = records.ToDictionary(r => r.Entry.Handle, r => r.Model, StringComparer.Ordinal);
        JsonObject Link(string collection, string handle) => byHandle.TryGetValue(handle, out var linked)
            ? new JsonObject
            {
                ["label"] = NewLabel(linked, models[handle]), ["new"] = true, ["index"] = indexes[handle]
            }
            : new JsonObject { ["label"] = labels.TryGetValue(handle, out var label) ? label : handle, ["new"] = false };

        var shown = new JsonArray();
        foreach (var (entry, model, index) in records.OrderBy(r => Array.IndexOf(ShownOrder, r.Entry.Record.GrampsClass)))
        {
            var details = new JsonArray();
            foreach (var detail in await DetailsAsync(client, entry.Label, model, Link))
                details.Add(detail);
            var record = new JsonObject
            {
                ["index"] = index,
                ["class"] = entry.Record.GrampsClass,
                ["title"] = Title(entry.Label, model, Link),
                ["key"] = entry.Key,
                ["path"] = entry.Path,
                ["details"] = details
            };
            if (dependencies[index].Needs.Count > 0)
                record["needs"] = new JsonArray(dependencies[index].Needs.Select(n => (JsonNode)n).ToArray());
            if (dependencies[index].From.Count > 0)
                record["from"] = new JsonArray(dependencies[index].From.Select(n => (JsonNode)n).ToArray());
            var fields = RecordChoices.Fields(entry);
            if (fields.Count > 0)
                record["fields"] = new JsonArray(fields.Select(f => (JsonNode)new JsonObject
                {
                    ["id"] = f.Id,
                    ["label"] = f.Label,
                    ["value"] = f.Value,
                    ["max"] = f.Max,
                    ["multiline"] = f.Multiline
                }).ToArray());
            shown.Add(record);
        }

        return shown;
    }

    /// <summary>
    /// <c>[{index, class, group, title, grampsId, details}]</c> for records already in the tree, in the order
    /// given: <c>index</c> is the record's place in <paramref name="items"/>, and links are named by the linked
    /// record and are never new. A record that cannot be read is shown by its title alone.
    /// </summary>
    public static async Task<JsonArray> BuildStoredAsync(GrampsApiClient client, IReadOnlyList<StoredItem> items)
    {
        var read = await Task.WhenAll(items
            .Where(i => i.Data is null)
            .GroupBy(i => i.Collection)
            .Select(async group =>
            {
                try
                {
                    return await client.GetByHandlesAsync<JsonObject>(group.Key, group.Select(i => i.Handle),
                        o => o["handle"] is JsonValue h && h.TryGetValue<string>(out var handle) ? handle : null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return (IReadOnlyDictionary<string, JsonObject>)new Dictionary<string, JsonObject>();
                }
            }));
        var fetched = read.SelectMany(r => r).GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First().Value);

        var records = items.Select((item, index) =>
        {
            var type = TypeOf(DeleteHelper.ClassOf(item.Collection));
            object? model = null;
            try
            {
                if (type != null && item.Data is { } data)
                    model = data.Deserialize(type, GrampsJson.Options);
                else if (type != null && fetched.TryGetValue(item.Handle, out var json))
                    model = json.Deserialize(type, GrampsJson.Options);
            }
            catch (JsonException)
            {
                // Shown by its title alone.
            }

            return (Item: item, Index: index, Model: model);
        }).ToList();

        var wanted = items
            .GroupBy(i => i.Collection)
            .Select(g => (g.Key, (IEnumerable<string>?)g.Select(i => i.Handle).ToList()))
            .ToList();
        foreach (var (_, _, model) in records)
        {
            await DetailsAsync(client, (model as GrampsFamily)?.Relationship, model, (collection, handle) =>
            {
                wanted.Add((collection, [handle]));
                return null!;
            });
        }

        IReadOnlyDictionary<string, string> labels;
        try
        {
            labels = await LinkedObjectLabels.LoadAsync(client, wanted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            labels = new Dictionary<string, string>();
        }

        JsonObject Link(string collection, string handle) =>
            new() { ["label"] = labels.TryGetValue(handle, out var label) ? label : handle, ["new"] = false };

        var shown = new JsonArray();
        foreach (var (item, index, model) in records)
        {
            var details = new JsonArray();
            foreach (var detail in await DetailsAsync(client, (model as GrampsFamily)?.Relationship, model, Link))
                details.Add(detail);
            shown.Add(new JsonObject
            {
                ["index"] = index,
                ["class"] = DeleteHelper.ClassOf(item.Collection),
                ["group"] = item.Group,
                ["title"] = Title(labels.GetValueOrDefault(item.Handle), model, Link),
                ["grampsId"] = item.GrampsId,
                ["details"] = details
            });
        }

        return shown;
    }

    /// <summary>The record's Gramps JSON read back as the model the tree's records are read into.</summary>
    private static object? Read(Entry entry)
    {
        var type = TypeOf(entry.Record.GrampsClass);
        try
        {
            return type == null ? null : entry.Json.Deserialize(type, GrampsJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Type? TypeOf(string grampsClass) =>
        grampsClass switch
        {
            "Person" => typeof(GrampsPerson),
            "Family" => typeof(GrampsFamily),
            "Event" => typeof(GrampsEvent),
            "Citation" => typeof(GrampsCitation),
            "Source" => typeof(GrampsSource),
            "Repository" => typeof(GrampsRepository),
            "Place" => typeof(GrampsPlace),
            "Media" => typeof(GrampsMedia),
            "Note" => typeof(GrampsNote),
            "Tag" => typeof(GrampsTag),
            _ => null
        };

    private static string Title(string? label, object? model, Func<string, string, JsonObject> link)
    {
        if (model is GrampsFamily family)
        {
            var partners = new[] { family.FatherHandle, family.MotherHandle }
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Select(h => link("people", h!)["label"]!.GetValue<string>())
                .ToList();
            if (partners.Count > 0)
                return string.Join(" & ", partners);
        }

        return string.IsNullOrWhiteSpace(label) ? "" : label.Trim();
    }

    /// <summary>How a new record of the call is named where another record links to it.</summary>
    private static string NewLabel(Entry entry, object? model)
    {
        var label = string.IsNullOrWhiteSpace(entry.Label) ? "" : entry.Label.Trim();
        var extra = model switch
        {
            GrampsEvent e when e.Date != null && Date(e.Date) is { } date => date,
            GrampsNote n => Preview(n.Text, NoteLinkLength),
            _ => null
        };
        return extra == null ? label : label.Length == 0 ? extra : $"{label}, {extra}";
    }

    /// <param name="relationship">A family's relationship type, as the card names it.</param>
    private static async Task<List<JsonObject>> DetailsAsync(GrampsApiClient client, string? relationship,
        object? model, Func<string, string, JsonObject> link)
    {
        var details = new List<JsonObject>();

        void Text(string field, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                details.Add(new JsonObject { ["field"] = field, ["text"] = text.Trim() });
        }

        void Links(string field, string collection, IEnumerable<(string? Handle, string? Note)>? handles)
        {
            var links = new JsonArray();
            foreach (var (handle, note) in handles ?? [])
            {
                if (string.IsNullOrWhiteSpace(handle))
                    continue;
                var linked = link(collection, handle.Trim());
                if (linked != null && !string.IsNullOrWhiteSpace(note))
                    linked["role"] = note.Trim();
                links.Add(linked);
            }

            if (links.Count > 0)
                details.Add(new JsonObject { ["field"] = field, ["links"] = links });
        }

        void Handles(string field, string collection, IEnumerable<string?>? handles) =>
            Links(field, collection, handles?.Select(h => (h, (string?)null)));

        switch (model)
        {
            case GrampsPerson person:
                Text("gender", person.Gender switch { 0 => "Female", 1 => "Male", _ => "Unknown" });
                Handles("parents", "families", person.ParentFamilyList?.Select(f => f.Ref));
                Handles("families", "families", person.FamilyList);
                Links("events", "events", person.EventRefList?.Select(r => (r.Ref, r.Role is null or "Primary" ? null : r.Role)));
                Links("associations", "people", person.PersonRefList?.Select(r => (r.Ref, r.Relationship)));
                Attributes(person.AttributeList);
                Handles("citations", "citations", person.CitationList);
                Handles("notes", "notes", person.NoteList);
                Handles("media", "media", person.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", person.TagList);
                break;
            case GrampsFamily family:
                Text("relationship", relationship);
                Handles("father", "people", [family.FatherHandle]);
                Handles("mother", "people", [family.MotherHandle]);
                Handles("children", "people", family.ChildRefList?.Select(c => c.Ref));
                Links("events", "events", family.EventRefList?.Select(r => (r.Ref, r.Role is null or "Family" ? null : r.Role)));
                Attributes(family.AttributeList);
                Handles("citations", "citations", family.CitationList);
                Handles("notes", "notes", family.NoteList);
                Handles("media", "media", family.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", family.TagList);
                break;
            case GrampsEvent e:
                Text("date", e.Date == null ? null : Date(e.Date));
                Handles("place", "places", [e.Place]);
                Text("description", e.Description);
                Attributes(e.AttributeList);
                Handles("citations", "citations", e.CitationList);
                Handles("notes", "notes", e.NoteList);
                Handles("media", "media", e.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", e.TagList);
                break;
            case GrampsCitation citation:
                Handles("source", "sources", [citation.Source]);
                Text("page", citation.Page);
                Text("date", citation.Date == null ? null : Date(citation.Date));
                Text("confidence", CitationFormatter.ConfidenceLabels[Math.Clamp(citation.Confidence, 0, 4)]);
                Attributes(citation.AttributeList);
                Handles("notes", "notes", citation.NoteList);
                Handles("media", "media", citation.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", citation.TagList);
                break;
            case GrampsSource source:
                Text("author", source.Author);
                Text("pubinfo", source.PubInfo);
                Text("abbrev", source.Abbrev);
                Handles("repositories", "repositories", source.RepositoryRefList?.Select(r => r.Ref));
                Attributes(source.AttributeList);
                Handles("notes", "notes", source.NoteList);
                Handles("media", "media", source.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", source.TagList);
                break;
            case GrampsRepository repository:
                Text("type", await GrampsDefaultTypeLabels.FormatRepositoryTypeAsync(client, repository.Type));
                Handles("notes", "notes", repository.NoteList);
                Handles("tags", "tags", repository.TagList);
                break;
            case GrampsPlace place:
                Text("type", place.Type);
                Handles("enclosedBy", "places", place.PlaceRefList?.Select(r => r.Ref));
                Text("code", place.Code);
                Text("coordinates", string.IsNullOrWhiteSpace(place.Latitude) || string.IsNullOrWhiteSpace(place.Longitude)
                    ? null : $"{place.Latitude}, {place.Longitude}");
                Handles("citations", "citations", place.CitationList);
                Handles("notes", "notes", place.NoteList);
                Handles("media", "media", place.MediaList?.Select(m => m.Ref));
                Handles("tags", "tags", place.TagList);
                break;
            case GrampsMedia media:
                Text("description", media.Description);
                Text("file", media.Path);
                Text("date", media.Date == null ? null : Date(media.Date));
                Attributes(media.AttributeList);
                Handles("citations", "citations", media.CitationList);
                Handles("notes", "notes", media.NoteList);
                Handles("tags", "tags", media.TagList);
                break;
            case GrampsNote note:
                Text("text", Preview(note.Text, NotePreviewLength));
                Handles("tags", "tags", note.TagList);
                break;
            case GrampsTag tag:
                Text("color", tag.Color);
                Text("priority", tag.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture));
                break;
        }

        return details;

        void Attributes(IEnumerable<GrampsAttribute>? attributes)
        {
            var list = attributes?.Where(a => !string.IsNullOrWhiteSpace(a.Value))
                .Select(a => string.IsNullOrWhiteSpace(a.Type) ? a.Value!.Trim() : $"{a.Type.Trim()}: {a.Value!.Trim()}")
                .ToList();
            if (list is { Count: > 0 })
                Text("attributes", string.Join("; ", list));
        }
    }

    private static string? Date(GrampsDate date)
    {
        var text = GrampsValueFormatter.FormatDate(date);
        return text == "Unknown date" ? null : text;
    }

    private static string? Preview(string? text, int length)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= length ? flat : flat[..(length - 1)].TrimEnd() + "…";
    }
}
