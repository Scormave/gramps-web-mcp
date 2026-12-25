using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;
using GrampsWeb.Mcp.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// MCP tool that creates many linked records in one Gramps Web transaction (POST <c>/api/objects/</c>).
/// </summary>
[McpServerToolType]
public static class RecordBatchTools
{
    /// <summary>Most records one call may create.</summary>
    internal const int MaxRecords = 50;

    private const int MaxKeyLength = 64;

    /// <summary>Fields holding one handle, by Gramps JSON name: the class they link to and the argument name.</summary>
    internal static readonly Dictionary<string, (string Class, string Argument)> HandleFields = new()
    {
        ["place"] = ("Place", "placeHandle"),
        ["source_handle"] = ("Source", "sourceHandle"),
        ["father_handle"] = ("Person", "fatherHandle"),
        ["mother_handle"] = ("Person", "motherHandle"),
    };

    /// <summary>Lists of <c>{ref, …}</c> objects, by Gramps JSON name.</summary>
    internal static readonly Dictionary<string, (string Class, string Argument)> RefLists = new()
    {
        ["event_ref_list"] = ("Event", "eventRefs"),
        ["child_ref_list"] = ("Person", "childRefs"),
        ["person_ref_list"] = ("Person", "personAssociations"),
        ["reporef_list"] = ("Repository", "repositoryHandles"),
        ["placeref_list"] = ("Place", "enclosedBy"),
        ["media_list"] = ("Media", "mediaHandles"),
    };

    /// <summary>Lists of handle strings, by Gramps JSON name.</summary>
    internal static readonly Dictionary<string, (string Class, string Argument)> HandleLists = new()
    {
        ["citation_list"] = ("Citation", "citationHandles"),
        ["note_list"] = ("Note", "noteHandles"),
        ["tag_list"] = ("Tag", "tagHandles"),
    };

    [McpServerTool(Title = "Create Records", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Create new records, one or many linked ones in one call: tags, repositories, places, sources, notes, " +
        "citations, events, people and families. Gramps Web saves them in one transaction, so either all are created " +
        "or none, and undo_change on that transaction (get_recent_changes) removes them all again. Give a record that " +
        "others link to a key and write \"#key\" wherever a handle is taken: a citation's sourceHandle \"#src\", an " +
        "event's citationHandles [\"#cit\"], a person's eventRefs [\"#birth\"] and tagHandles [\"#todo\"], a family's " +
        "fatherHandle \"#ivan\" and childRefs [\"#petr\"]. Existing records are linked by handle, or by Gramps ID where " +
        "a field says so. People join families only through families: a new family's father, mother and children get " +
        "the link back. Links from existing records to new ones, such as a new child of an existing family, are made " +
        "afterwards with update_* and linkMode \"add\"; an existing record is changed with its update tool. Media is " +
        "not created here: upload the file first with upload_media. Each new person is checked for duplicates in the " +
        "tree: someone with the same given name and surname (spelling variants, old letters, Cyrillic and Latin " +
        "letters, and male, female and daughter's forms such as Novák, Nováková and Новак count as one), not the " +
        "other gender, without another patronymic, and born within two years, or a child of the same parents when " +
        "there are no two years to compare, stops the whole call with action \"refused\" and the possible duplicates; " +
        "notDuplicateOf on that person lets it through. Namesakes born up to five years apart, or without a year, are " +
        "listed after creating. A tag whose name another tag has stops the call with an error; other record types are " +
        "not checked, so search first. Up to 50 records per call; every record is checked before anything is saved, " +
        "and an error names the record, e.g. people[1]. Returns each record's handle and Gramps ID. In clients that " +
        "show MCP Apps cards nothing is saved at once: the user checks the records in a card, may leave some out " +
        "and correct names and texts, and presses Save or Cancel; the reply says how to go on. " +
        ToolDescriptionFragments.WriteAccess + " " + ToolDescriptionFragments.InputGuide)]
    public static async Task<CallToolResult> CreateRecords(
        [Description("New tags, colored labels such as \"To check\" for grouping records: name, color, priority. Other " +
                     "records of the call carry them through tagHandles [\"#key\"]; existing records get them with " +
                     "update_* and linkMode \"add\". Look through list_records(objectType: \"tags\") first.")]
        TagRecord[]? tags = null,
        [Description("New repositories: archives, libraries, churches, websites or other holders of sources. Look " +
                     "through list_records(objectType: \"repositories\") first so one holder is not entered twice. " +
                     "Sources link them through repositoryHandles with the call number.")]
        RepositoryRecord[]? repositories = null,
        [Description("New places, such as a village, parish or county. enclosedBy links the larger places, existing or " +
                     "of this call by \"#key\", each with optional dates for when the place belonged there. name, " +
                     "nameLang and nameDate make the primary name, alternateNames the historical or other-language " +
                     "ones. Events link a place through placeHandle.")]
        PlaceRecord[]? places = null,
        [Description("New sources: a book, register, archive unit or website that facts come from. The fields split " +
                     "a reference: title names the document, such as a parish register for one year; author is who " +
                     "made it; pubinfo is for a published work; abbrev is a short title; the archive's shelf mark is " +
                     "the call number on repositoryHandles; the page, frame or entry goes on the citation. Notes and " +
                     "media here describe the whole source; the scan of one entry belongs on its citation.")]
        SourceRecord[]? sources = null,
        [Description("New notes: research notes, transcriptions, comments. Other records link them through " +
                     "noteHandles; the transcript of a cited entry is a Transcript note on that citation.")]
        NoteRecord[]? notes = null,
        [Description("New citations: one spot in a source, existing or of this call, such as a page, act or entry " +
                     "number. The transcript goes in a Transcript note in noteHandles and the scan in mediaHandles, or " +
                     "later through upload_media attachTo, which can mark the entry's region on the page. A citation " +
                     "supports nothing until people, families, events or places link it through citationHandles.")]
        CitationRecord[]? citations = null,
        [Description("New events: Birth, Marriage, Residence, Census, …. People and families link them through " +
                     "eventRefs; several people can share one event, each with their own role. A dated range such as " +
                     "1890-1900 means the event happened once, some time within it; for something that lasted, such " +
                     "as a Residence or Occupation, write from 1890 to 1900. A register that gives both birth and " +
                     "baptism makes two events, Birth and Baptism. Citations, notes, media and attributes here show " +
                     "for everyone who shares the event; one participant's own details, such as their age or the " +
                     "citation of the entry that names a witness, go on that person's eventRefs entry.")]
        EventRecord[]? events = null,
        [Description("New people, checked for duplicates as described above. A person joins a family only as a " +
                     "family's fatherHandle, motherHandle or childRefs, in this call or later with update_family.")]
        PersonRecord[]? people = null,
        [Description("New families: a couple, each optional, with relationship type, children and family events. " +
                     "They are saved after the people, which get the link back. relationshipType stays Unknown " +
                     "unless a source records the marriage: then pass Married and link the Marriage event in " +
                     "eventRefs. Citations, notes and media here belong to the family itself, not to its members or " +
                     "events. Not checked for duplicates: look at the parents' families first.")]
        FamilyRecord[]? families = null,
        GrampsApiClient client = null!,
        RequestContext<CallToolRequestParams> context = null!)
    {
        try
        {
            var entries = Collect(("tags", tags), ("repositories", repositories), ("places", places),
                ("sources", sources), ("notes", notes), ("citations", citations), ("events", events),
                ("people", people), ("families", families));
            var keys = CheckKeys(entries);

            foreach (var entry in entries)
            {
                try
                {
                    (entry.Request, entry.Label) = await entry.Record.BuildAsync(client);
                }
                catch (McpException ex)
                {
                    throw RecordError(entry, ex);
                }
            }

            await CheckTagNamesAsync(entries, client);

            var handles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                entry.Handle = NewHandle(handles);
                if (entry.Key != null)
                    keys[entry.Key].Handle = entry.Handle;
            }

            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                entry.Json = JsonSerializer.SerializeToNode(entry.Request, entry.Request.GetType(), GrampsJson.Options)!
                    .AsObject();
                entry.Json["handle"] = entry.Handle;
                SubstituteKeys(entry.Json, null, entry, keys, used);
            }

            var newEvents = entries.Where(e => e.Key != null && e.Request is CreateEventRequest)
                .ToDictionary(e => "#" + e.Key, e => (CreateEventRequest)e.Request, StringComparer.Ordinal);
            client.EnsureWritable();
            var checks = new List<DuplicatePeople.BatchCheck>();
            foreach (var entry in entries.Where(e => e.Request is CreatePersonRequest))
            {
                var person = (CreatePersonRequest)entry.Request;
                var birthYear = await PersonTools.SetVitalEventIndexesAsync(client, person, newEvents);
                entry.Json["birth_ref_index"] = person.BirthRefIndex;
                entry.Json["death_ref_index"] = person.DeathRefIndex;
                var newPerson = DuplicatePeople.Describe(person, birthYear, ExistingParents(entry.Key, entries),
                    ((PersonRecord)entry.Record).NotDuplicateOf?.Handles);
                checks.Add(new DuplicatePeople.BatchCheck(entry.Where, entry.Label, entry.Handle,
                    await DuplicatePeople.CheckAsync(client, newPerson)));
            }

            if (checks.Any(c => c.Result.Strong.Count > 0))
                return Text(DuplicatePeople.BatchRefusal(checks));

            var batch = new Batch(entries, used, checks) { FamilyNames = await FamilyNamesAsync(client, entries) };
            if (!McpApps.ShowsCards(context))
                return Text((await SaveAsync(client, batch)).Text);

            return ChangeCardTools.PendingResult(context,
                new PendingChange(ToolName, "create", entries.Count, (c, _) => SavedResultAsync(c, batch),
                    entries.Count == 1
                        ? "The user pressed Cancel in the card, so the record was not saved. Do not create it again " +
                          "unless the user asks."
                        : $"The user pressed Cancel in the card, so none of the {entries.Count} records was saved. " +
                          "Do not create them again unless the user asks.")
                {
                    Choose = (c, choices) => ChooseAsync(c, batch, choices),
                    Fingerprint = Fingerprint(batch)
                },
                FormatPending(batch, TagNameFor(client, batch)),
                new JsonObject
                {
                    ["records"] = await RecordCard.BuildAsync(client, entries),
                    ["createdTag"] = TagNameFor(client, batch)
                });
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    private const string ToolName = "create_records";

    /// <summary>The records of one call, checked and ready to save.</summary>
    private sealed record Batch(List<Entry> Entries, HashSet<string> Used, List<DuplicatePeople.BatchCheck> Checks)
    {
        /// <summary>
        /// After the user's choices in the card: each entry's index in the call; null when every record is saved.
        /// </summary>
        public int[]? Indexes { get; init; }

        /// <summary>How many records the call had, those the user left out included.</summary>
        public int Total
        {
            get => _total ?? Entries.Count;
            init => _total = value;
        }

        private readonly int? _total;

        /// <summary>The new families by handle, named by their partners; one that cannot be named is left out.</summary>
        public required IReadOnlyDictionary<string, string> FamilyNames { get; init; }

        /// <summary>
        /// What names a record in the reply. A family has no name of its own, and its
        /// <see cref="Entry.Label"/> is only the relationship type.
        /// </summary>
        public string Label(Entry entry) => FamilyNames.GetValueOrDefault(entry.Handle, entry.Label);

        /// <summary>The records the user left out in the card, such as <c>events[0]</c>.</summary>
        public List<string> LeftOut { get; init; } = [];

        /// <summary>The user's corrections in the card, one line each.</summary>
        public List<string> Changed { get; init; } = [];
    }

    /// <summary>
    /// The new families of <paramref name="entries"/> named by their partners, such as "Ivan Petrov and Maria
    /// Petrova (Married)": people of the call under the names they are saved with, and people in the tree.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> FamilyNamesAsync(GrampsApiClient client,
        List<Entry> entries)
    {
        if (!entries.Any(e => e.Request is CreateFamilyRequest))
            return new Dictionary<string, string>();

        var records = entries
            .Where(e => e.Request is CreateFamilyRequest or CreatePersonRequest)
            .Select(e => (e.Request is CreateFamilyRequest ? "families" : "people", e.Handle,
                JsonSerializer.SerializeToElement(e.Json)));
        return await StoredRecordLabels.FamilyLabelsAsync(client, records,
            await GrampsDefaultTypeLabels.PrefetchForSearchAsync(["families"], client));
    }

    private static CallToolResult Text(string text) => new() { Content = [new TextContentBlock { Text = text }] };

    private static string Records(int count) => count == 1 ? "1 record" : $"{count} records";

    /// <summary>Saves <paramref name="batch"/> in one transaction; returns the reply and the Gramps ID per entry.</summary>
    private static async Task<(string Text, JsonArray GrampsIds)> SaveAsync(GrampsApiClient client, Batch batch)
    {
        var tag = await CreatedTagAsync(client, batch);
        string body;
        try
        {
            // Copies, so the batch stays as it was if the call fails.
            body = await client.PostObjectsAsync(
                new JsonArray(batch.Entries.Select(e => (JsonNode)WithTag(e, tag)).ToArray()));
        }
        catch (GrampsApiException ex) when ((int)ex.StatusCode is >= 400 and < 500)
        {
            // One transaction: a refused call leaves the tree as it was.
            throw new McpException($"Gramps Web refused the call and saved none of the records. {ex.Message}", ex);
        }

        var changes = ParseChanges(body);
        var ids = new JsonArray(batch.Entries
            .Select(e => (JsonNode?)(changes.TryGetValue(e.Handle, out var change)
                ? StringValue(change.New?["gramps_id"]) : null))
            .ToArray());
        return (FormatResult(batch, changes, tag), ids);
    }

    /// <summary>The name of the tag the new records of <paramref name="batch"/> get, or null: a tag carries none.</summary>
    private static string? TagNameFor(GrampsApiClient client, Batch batch) =>
        batch.Entries.Any(e => e.Request is not CreateTagRequest) ? client.CreatedTagName : null;

    /// <summary>
    /// The tag <c>GRAMPS_CREATED_TAG</c> puts on the new records. When the call itself creates the tag of that name,
    /// it is that one, since the tree must not get two.
    /// </summary>
    private static async Task<CreatedTag?> CreatedTagAsync(GrampsApiClient client, Batch batch)
    {
        if (TagNameFor(client, batch) is not { } name)
            return null;
        var own = batch.Entries.FirstOrDefault(e =>
            e.Request is CreateTagRequest && CreatedTag.IsNamed(StringValue(e.Json["name"]), name));
        return own is null ? await CreatedTag.GetAsync(client) : new CreatedTag(StringValue(own.Json["name"])!, own.Handle);
    }

    /// <summary>A copy of what is sent for <paramref name="entry"/>, with <paramref name="tag"/> among its tags.</summary>
    private static JsonObject WithTag(Entry entry, CreatedTag? tag)
    {
        var json = entry.Json.DeepClone().AsObject();
        if (tag is null || entry.Request is CreateTagRequest)
            return json;
        if (json["tag_list"] is not JsonArray tags)
            json["tag_list"] = tags = [];
        if (!tags.Any(t => StringValue(t) == tag.Handle))
            tags.Add(tag.Handle);
        return json;
    }

    /// <summary>
    /// The reply of confirm_change after the user saved the records in the card: <c>grampsIds</c> holds one ID per
    /// record of the call, by its index in the card, and null for a record the user left out.
    /// </summary>
    private static async Task<CallToolResult> SavedResultAsync(GrampsApiClient client, Batch batch)
    {
        var (text, ids) = await SaveAsync(client, batch);
        if (batch.Indexes is { } indexes)
        {
            var byIndex = new JsonNode?[batch.Total];
            for (var i = 0; i < indexes.Length; i++)
                byIndex[indexes[i]] = ids[i]?.DeepClone();
            ids = new JsonArray(byIndex);
        }

        return ChangeCardTools.Result(text, new JsonObject
        {
            ["status"] = "saved",
            ["tool"] = ToolName,
            ["count"] = batch.Entries.Count,
            ["grampsIds"] = ids
        });
    }

    /// <summary>
    /// The batch as the user chose it in the card of <paramref name="batch"/>: records left out, with the links to
    /// them, and names and texts corrected. The people are checked for duplicates again, since a corrected name or
    /// a left-out family can make one match a person in the tree. Throws a validation error for choices that do not
    /// fit, and the batch stays as it was.
    /// </summary>
    private static async Task<PendingChange> ChooseAsync(GrampsApiClient client, Batch batch, ChangeChoices choices)
    {
        var entries = batch.Entries;
        var skipped = new SortedSet<int>();
        foreach (var index in choices.Skip)
        {
            if (index < 0 || index >= entries.Count)
                throw McpToolErrors.ValidationError(
                    $"Error: skip has {index}, but the card has records 0 to {entries.Count - 1}.");
            skipped.Add(index);
        }

        if (skipped.Count == entries.Count)
            throw McpToolErrors.ValidationError(
                "Error: skip leaves out every record of the card. To save nothing, call confirm_change with the token " +
                "and cancel: true.");

        var links = RecordChoices.Dependencies(entries);
        for (var i = 0; i < entries.Count; i++)
        {
            if (skipped.Contains(i))
                continue;
            foreach (var needed in links[i].Needs.Where(skipped.Contains))
                throw McpToolErrors.ValidationError(
                    $"Error: skip leaves out {entries[needed].Where}, which {entries[i].Where} needs; keep both or " +
                    "leave out both.");
        }

        var edits = RecordChoices.CheckEdits(entries, skipped, choices.Edits).ToList();

        var skippedHandles = skipped.Select(i => entries[i].Handle).ToHashSet(StringComparer.Ordinal);
        var kept = new List<Entry>();
        var indexes = new List<int>();
        var changed = new List<string>();
        var editedPeople = false;
        for (var i = 0; i < entries.Count; i++)
        {
            if (skipped.Contains(i))
                continue;
            var entry = entries[i];
            var json = entry.Json.DeepClone().AsObject();
            RecordChoices.Strip(json, null, skippedHandles);
            var label = entry.Label;
            var own = edits.Where(e => e.Record == i).ToList();
            foreach (var (_, field, value) in own.Where(e => e.Value != e.Field.Value))
            {
                RecordChoices.Set(json, field.Path, value);
                changed.Add(RecordChoices.Describe(entry, field, value));
            }

            if (own.Any(e => e.Value != e.Field.Value))
            {
                label = RecordChoices.Label(entry, json, label);
                editedPeople |= entry.Request is CreatePersonRequest;
            }

            kept.Add(new Entry(entry.Record, entry.Path, entry.Key)
            {
                Request = entry.Request, Label = label, Handle = entry.Handle, Json = json
            });
            indexes.Add(i);
        }

        var keyOf = kept.Where(e => e.Key != null).ToDictionary(e => e.Handle, e => e.Key!, StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in kept)
        {
            RecordChoices.Visit(entry.Json, null, (_, handle) =>
            {
                if (keyOf.TryGetValue(handle, out var key))
                    used.Add(key);
            });
        }

        var checks = skipped.Count == 0 && !editedPeople
            ? batch.Checks
            : await CheckAgainAsync(client, kept, entries.Select(e => e.Handle).ToHashSet(StringComparer.Ordinal));
        var refused = checks.Where(c => c.Result.Strong.Count > 0).ToList();
        if (refused.Count > 0)
            throw McpToolErrors.ValidationError(
                "Error: with the user's choices in the card, the tree may already have " +
                string.Join("; ", refused.Select(c =>
                    $"{c.Where}, {c.Label}: {string.Join(", ", c.Result.Strong.Select(DuplicatePeople.FormatCandidate))}")) +
                ". Leave that person out in the card and link the one in the tree afterwards, or press Cancel.");

        var chosen = new Batch(kept, used, checks)
        {
            FamilyNames = await FamilyNamesAsync(client, kept),
            Indexes = indexes.ToArray(),
            Total = entries.Count,
            LeftOut = skipped.Select(i => entries[i].Where).ToList(),
            Changed = changed
        };
        return new PendingChange(ToolName, "create", kept.Count, (c, _) => SavedResultAsync(c, chosen), "");
    }

    /// <summary>
    /// Sets the birth and death of each kept person again, as left-out events no longer count, and checks the people
    /// for duplicates with their names and families as the user left them.
    /// </summary>
    /// <param name="newHandles">The handles of every new record of the call, those left out included.</param>
    private static async Task<List<DuplicatePeople.BatchCheck>> CheckAgainAsync(GrampsApiClient client,
        List<Entry> kept, IReadOnlySet<string> newHandles)
    {
        var newEvents = kept.Where(e => e.Request is CreateEventRequest)
            .ToDictionary(e => e.Handle, e => (CreateEventRequest)e.Request, StringComparer.Ordinal);
        var families = kept.Where(e => e.Request is CreateFamilyRequest).Select(e => e.Json).ToList();
        var checks = new List<DuplicatePeople.BatchCheck>();
        foreach (var entry in kept.Where(e => e.Request is CreatePersonRequest))
        {
            var request = (CreatePersonRequest)entry.Request;
            var person = new CreatePersonRequest
            {
                Gender = request.Gender,
                PrimaryName = entry.Json["primary_name"]?.Deserialize<GrampsNameRequest>(GrampsJson.Options),
                AlternateNames = request.AlternateNames,
                ParentFamilyList = request.ParentFamilyList,
                EventRefList = entry.Json["event_ref_list"]?.Deserialize<EventRefRequest[]>(GrampsJson.Options)
            };
            var birthYear = await PersonTools.SetVitalEventIndexesAsync(client, person, newEvents);
            entry.Json["birth_ref_index"] = person.BirthRefIndex;
            entry.Json["death_ref_index"] = person.DeathRefIndex;

            // The existing fathers and mothers of the kept new families that list the person as a child.
            var parents = families
                .Where(f => (f["child_ref_list"] as JsonArray ?? []).OfType<JsonObject>()
                    .Any(c => StringValue(c["ref"]) == entry.Handle))
                .SelectMany(f => new[] { StringValue(f["father_handle"]), StringValue(f["mother_handle"]) })
                .Where(h => h != null && !newHandles.Contains(h));
            var newPerson = DuplicatePeople.Describe(person, birthYear, parents,
                ((PersonRecord)entry.Record).NotDuplicateOf?.Handles);
            checks.Add(new DuplicatePeople.BatchCheck(entry.Where, entry.Label, entry.Handle,
                await DuplicatePeople.CheckAsync(client, newPerson)));
        }

        return checks;
    }

    private static string FormatPending(Batch batch, string? createdTag)
    {
        var entries = batch.Entries;
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("type: Transaction");
        sb.AppendLine("action: pending");
        sb.AppendLine($"records: {entries.Count}");
        sb.AppendLine("---");
        sb.AppendLine();
        var them = entries.Count == 1 ? "it" : "them";
        var leaveOut = entries.Count > 1;
        var correct = entries.Any(e => RecordChoices.Fields(e).Count > 0);
        var choices = (leaveOut, correct) switch
        {
            (true, true) => ", and may leave out records and correct names and texts first",
            (true, false) => ", and may leave out records first",
            (false, true) => ", and may correct names and texts first",
            _ => ""
        };
        var withChoices = leaveOut || correct
            ? ", with skip and edits when the user changed anything; then call confirm_change with exactly those"
            : "; then call confirm_change with that token";
        sb.AppendLine($"Nothing is saved yet: the user sees {Records(entries.Count)} in a card with Save and " +
                      $"Cancel{choices}. When the user presses Save, the card either saves {them} itself and " +
                      $"reports the Gramps IDs, or sends a message with a token{withChoices}. Call confirm_change " +
                      "only with the token from the user's message, never on your own. Do not create " +
                      $"{them} again: if the user asks for other changes, call create_records again with the whole " +
                      "corrected set for a new card. If no card appears, tell the user; the server " +
                      "administrator can set GRAMPS_CONFIRMATION=off to save without a card.");
        if (createdTag != null)
            sb.AppendLine($"Saving also puts the tag \"{createdTag}\" on {them}, as the server does with every new record.");
        sb.AppendLine();
        foreach (var entry in entries)
        {
            var label = batch.Label(entry) is var name && string.IsNullOrWhiteSpace(name) ? "(no title)" : name.Trim();
            sb.AppendLine(entry.Key == null
                ? $"{entry.Record.GrampsClass}: {label} — {entry.Path}"
                : $"{entry.Record.GrampsClass}: {label} — {entry.Path} | key: {entry.Key}");
        }

        sb.Append(DuplicatePeople.BatchNotes(batch.Checks));
        return sb.ToString();
    }

    /// <summary>One record of the call, where it was given, and what is sent for it.</summary>
    internal sealed class Entry(BatchRecord record, string path, string? key)
    {
        public BatchRecord Record { get; } = record;

        /// <summary>Where the record was given, e.g. <c>people[1]</c>.</summary>
        public string Path { get; } = path;

        /// <summary>The key without its leading <c>#</c>, or null.</summary>
        public string? Key { get; } = key;

        public object Request { get; set; } = null!;
        public string Label { get; set; } = "";
        public string Handle { get; set; } = "";
        public JsonObject Json { get; set; } = null!;

        /// <summary><c>people[1]</c>, or <c>people[1] (key ivan)</c>.</summary>
        public string Where => Key == null ? Path : $"{Path} (key {Key})";
    }

    /// <summary>A key of the call: the record it names and, once generated, that record's handle.</summary>
    private sealed class KeyTarget(Entry entry)
    {
        public Entry Entry { get; } = entry;
        public string Handle { get; set; } = "";
    }

    /// <summary>The records in saving order: every family after the people it links.</summary>
    private static List<Entry> Collect(params (string Name, BatchRecord?[]? Records)[] groups)
    {
        var entries = new List<Entry>();
        foreach (var (name, records) in groups)
        {
            for (var i = 0; records != null && i < records.Length; i++)
            {
                var path = $"{name}[{i}]";
                var record = records[i] ?? throw McpToolErrors.ValidationError(
                    $"Error: {path} is empty; give each record as an object, or leave it out.");
                var key = record.Key?.Trim().TrimStart('#');
                entries.Add(new Entry(record, path, string.IsNullOrEmpty(key) ? null : key));
            }
        }

        if (entries.Count == 0)
            throw McpToolErrors.ValidationError(
                "Error: nothing to create. Give at least one record in tags, repositories, places, sources, notes, " +
                "citations, events, people or families.");
        if (entries.Count > MaxRecords)
            throw McpToolErrors.ValidationError(
                $"Error: create_records takes up to {MaxRecords} records per call, and this call has {entries.Count}. " +
                "Split it: create the first part, then link to it from the next call by the handles it returns.");
        return entries;
    }

    private static Dictionary<string, KeyTarget> CheckKeys(List<Entry> entries)
    {
        var keys = new Dictionary<string, KeyTarget>(StringComparer.Ordinal);
        foreach (var entry in entries.Where(e => e.Key != null))
        {
            var key = entry.Key!;
            if (key.Length > MaxKeyLength || !key.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
                throw McpToolErrors.ValidationError(
                    $"Error: {entry.Path}: key \"{key}\" may hold only letters, digits, _ and -, up to {MaxKeyLength}.");
            if (keys.TryGetValue(key, out var first))
                throw McpToolErrors.ValidationError(
                    $"Error: {entry.Path}: key \"{key}\" is already used by {first.Entry.Path}; keys must be unique in the call.");
            keys[key] = new KeyTarget(entry);
        }

        return keys;
    }

    /// <summary>
    /// Refuses a new tag whose name, ignoring case, another tag of the tree or of the call already has: Gramps
    /// filters find a tag by its name, and update_tag refuses such a name too.
    /// </summary>
    private static async Task CheckTagNamesAsync(List<Entry> entries, GrampsApiClient client)
    {
        var newTags = entries.Where(e => e.Request is CreateTagRequest).ToList();
        if (newTags.Count == 0)
            return;

        var stored = (await client.GetPagedListAsync<GrampsTag>("/api/tags/")).Objects ?? [];
        var seen = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in newTags)
        {
            var name = ((CreateTagRequest)entry.Request).Name!;
            var taken = stored.FirstOrDefault(t => string.Equals(t.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (taken != null)
                throw McpToolErrors.ValidationError(
                    $"Error: {entry.Where}: the tree already has a tag named \"{taken.Name}\" (handle {taken.Handle}); " +
                    "give that handle in tagHandles instead of creating the tag again.");
            if (seen.TryGetValue(name, out var first))
                throw McpToolErrors.ValidationError(
                    $"Error: {entry.Where}: {first.Path} already creates a tag named \"{name}\"; tag names must differ.");
            seen[name] = entry;
        }
    }

    /// <summary>A check of one record that failed, prefixed with the record; server errors pass unchanged.</summary>
    private static McpException RecordError(Entry entry, McpException ex)
    {
        var message = ex.Message.StartsWith("Error: ", StringComparison.Ordinal) ? ex.Message["Error: ".Length..] : ex.Message;
        return new McpException($"Error: {entry.Where}: {message}", ex);
    }

    /// <summary>
    /// What saving <paramref name="batch"/> sends to Gramps Web, with each new record's handle, drawn at random,
    /// replaced by its place in the batch, so the same records prepared again give the same text.
    /// </summary>
    private static string Fingerprint(Batch batch)
    {
        var text = new StringBuilder(new JsonArray(batch.Entries.Select(e => e.Json.DeepClone()).ToArray())
            .ToJsonString());
        for (var i = 0; i < batch.Entries.Count; i++)
            text.Replace(batch.Entries[i].Handle, $"#{i}");
        return text.ToString();
    }

    /// <summary>A handle as Gramps creates one: time in 1/10 ms, then a random number, both hex.</summary>
    private static string NewHandle(HashSet<string> taken)
    {
        string handle;
        do
        {
            handle = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 10:x8}{Random.Shared.NextInt64():x8}";
        } while (!taken.Add(handle));

        return handle;
    }

    /// <summary>
    /// Replaces every <c>"#key"</c> in the record's Gramps JSON by the handle of the record the key names,
    /// checking the record is of the class the field links to; other strings stay as they are.
    /// </summary>
    private static void SubstituteKeys(JsonNode? node, string? owner, Entry entry,
        Dictionary<string, KeyTarget> keys, HashSet<string> used)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToList())
                {
                    if (value is JsonValue && HandleFields.TryGetValue(name, out var field)
                        || name == "ref" && value is JsonValue && owner != null && RefLists.TryGetValue(owner, out field))
                    {
                        if (Resolve(value, field, entry, keys, used) is { } handle)
                            obj[name] = handle;
                    }
                    else if (value is JsonArray list && HandleLists.TryGetValue(name, out field))
                    {
                        for (var i = 0; i < list.Count; i++)
                        {
                            if (Resolve(list[i], field, entry, keys, used) is { } handle)
                                list[i] = handle;
                        }
                    }
                    else
                    {
                        SubstituteKeys(value, name, entry, keys, used);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                    SubstituteKeys(item, owner, entry, keys, used);
                break;
        }
    }

    /// <summary>The handle a <c>"#key"</c> stands for, or null for any other value.</summary>
    private static string? Resolve(JsonNode? value, (string Class, string Argument) field, Entry entry,
        Dictionary<string, KeyTarget> keys, HashSet<string> used)
    {
        if (StringValue(value) is not { } text || !text.StartsWith('#'))
            return null;

        if (field.Class == "Media")
            throw McpToolErrors.ValidationError(
                $"Error: {entry.Where}: {field.Argument} has \"{text}\", but create_records does not create media: " +
                "upload the file first with upload_media and give its handle.");

        var key = text[1..];
        if (!keys.TryGetValue(key, out var target))
        {
            var known = keys.Where(k => k.Value.Entry.Record.GrampsClass == field.Class).Select(k => "#" + k.Key).ToList();
            var hint = known.Count == 0
                ? $"No {field.Class.ToLowerInvariant()} of this call has a key."
                : $"Keys of {field.Class.ToLowerInvariant()} records in this call: {string.Join(", ", known)}.";
            throw McpToolErrors.ValidationError(
                $"Error: {entry.Where}: {field.Argument} has \"{text}\", which is not a key of this call. {hint}");
        }

        var targetClass = target.Entry.Record.GrampsClass;
        if (targetClass != field.Class)
            throw McpToolErrors.ValidationError(
                $"Error: {entry.Where}: {field.Argument} takes {Article(field.Class)}, but \"{text}\" is " +
                $"{target.Entry.Path}, {Article(targetClass)}.");

        used.Add(key);
        return target.Handle;
    }

    /// <summary>"a person", "an event".</summary>
    private static string Article(string grampsClass) =>
        $"{(grampsClass[0] is 'A' or 'E' or 'I' or 'O' or 'U' ? "an" : "a")} {grampsClass.ToLowerInvariant()}";

    /// <summary>A change of the transaction: what was done to a record and the record as stored.</summary>
    private sealed record Change(string GrampsClass, string Type, JsonObject? New);

    /// <summary>The last change per handle; an unexpected body gives none, and the IDs are then left out.</summary>
    private static Dictionary<string, Change> ParseChanges(string body)
    {
        var changes = new Dictionary<string, Change>(StringComparer.Ordinal);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return changes;
        }

        if (root is not JsonArray array)
            return changes;
        foreach (var item in array.OfType<JsonObject>())
        {
            if (item["handle"]?.GetValueKind() != JsonValueKind.String)
                continue;
            changes[item["handle"]!.GetValue<string>()] = new Change(
                StringValue(item["_class"]) ?? "", StringValue(item["type"]) ?? "", item["new"] as JsonObject);
        }

        return changes;
    }

    private static string? StringValue(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string FormatResult(Batch batch, Dictionary<string, Change> changes, CreatedTag? tag)
    {
        var (entries, used, checks) = batch;
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("type: Transaction");
        sb.AppendLine("action: created");
        sb.AppendLine($"records: {entries.Count}");
        if (tag != null)
            sb.AppendLine($"{tag.HeaderLine.Key}: {tag.HeaderLine.Value}");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine($"Created {Records(entries.Count)} in one transaction: get_recent_changes lists it as " +
                      $"\"Add multiple objects\", and undo_change on it removes {(entries.Count == 1 ? "it" : "them all")}.");
        if (tag != null)
            sb.AppendLine(tag.Describe(entries.Count == 1 ? "It carries" : "The new records carry"));
        sb.AppendLine();

        foreach (var entry in entries)
        {
            var grampsId = changes.TryGetValue(entry.Handle, out var change) ? StringValue(change.New?["gramps_id"]) : null;
            sb.AppendLine(Line(entry.Record.GrampsClass, batch.Label(entry), entry.Handle, grampsId, entry.Key));
        }

        var handles = entries.Select(e => e.Handle).ToHashSet(StringComparer.Ordinal);
        var updated = changes.Where(c => c.Value.Type == "update" && !handles.Contains(c.Key)).ToList();
        if (updated.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Existing records that now link back to a new family ({updated.Count}):");
            foreach (var (handle, change) in updated)
                sb.AppendLine(Line(change.GrampsClass, ExistingLabel(change), handle, StringValue(change.New?["gramps_id"]), null));
        }

        if (batch.LeftOut.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Left out by the user in the card, not saved ({batch.LeftOut.Count}): " +
                          string.Join(", ", batch.LeftOut) + ". Links to them from the saved records were left out too.");
        }

        if (batch.Changed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Corrected by the user in the card ({batch.Changed.Count}):");
            foreach (var line in batch.Changed)
                sb.AppendLine($"  {line}");
        }

        var unlinked = entries.Where(e => e.Record is EventRecord or CitationRecord or NoteRecord or TagRecord
                                          && (e.Key == null || !used.Contains(e.Key)) && e.Handle != tag?.Handle)
            .ToList();
        if (unlinked.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Not linked from any record of this call ({unlinked.Count}): " +
                          string.Join(", ", unlinked.Select(e => e.Where)) + ".");
        }

        sb.Append(DuplicatePeople.BatchNotes(checks));

        var unplaced = entries.Where(e => e.Record is PersonRecord && (e.Key == null || !InNewFamily(e.Key, entries)))
            .ToList();

        sb.AppendLine();
        sb.AppendLine("Next steps:");
        if (unlinked.Count > 0)
            sb.AppendLine("  • Link the records above from existing ones with update_* and linkMode \"add\" " +
                          "(eventRefs, citationHandles, noteHandles, tagHandles), or remove them with delete_records.");
        if (unplaced.Count > 0)
            sb.AppendLine($"  • {string.Join(", ", unplaced.Select(e => e.Where))} " +
                          $"{(unplaced.Count == 1 ? "is" : "are")} in no new family: add to an existing family with " +
                          "update_family (fatherHandle, motherHandle, or childRefs with linkMode \"add\").");
        sb.AppendLine("  • Read a new record with get_records, or a new family's people with get_person_tree.");
        sb.AppendLine("  • To take the whole call back, undo_change on its transaction from get_recent_changes, " +
                      "after the user confirms.");
        return sb.ToString();
    }

    private static string Line(string grampsClass, string label, string handle, string? grampsId, string? key)
    {
        var sb = new StringBuilder($"{grampsClass}: {(string.IsNullOrWhiteSpace(label) ? "(no title)" : label.Trim())}");
        sb.Append($" — handle: {handle}");
        if (!string.IsNullOrWhiteSpace(grampsId))
            sb.Append($" | gramps_id: {grampsId}");
        if (key != null)
            sb.Append($" | key: {key}");
        return sb.ToString();
    }

    private static string ExistingLabel(Change change)
    {
        if (change.GrampsClass != "Person" || change.New == null)
            return "";
        try
        {
            return GrampsValueFormatter.FormatName(change.New.Deserialize<GrampsPerson>(GrampsJson.Options)?.PrimaryName);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>The existing fathers and mothers of the new families that list the person as a child.</summary>
    private static IEnumerable<string?> ExistingParents(string? key, List<Entry> entries) =>
        key == null
            ? []
            : entries.Where(e => e.Request is CreateFamilyRequest).Select(e => (CreateFamilyRequest)e.Request)
                .Where(f => f.ChildRefList?.Any(c => c.Ref?.Trim() == "#" + key) == true)
                .SelectMany(f => new[] { f.FatherHandle, f.MotherHandle })
                .Where(h => h?.StartsWith('#') == false);

    /// <summary>Whether a family of the call names the person as father, mother or child.</summary>
    private static bool InNewFamily(string key, List<Entry> entries) =>
        entries.Where(e => e.Request is CreateFamilyRequest).Select(e => (CreateFamilyRequest)e.Request)
            .Any(f => f.FatherHandle == "#" + key || f.MotherHandle == "#" + key
                      || f.ChildRefList?.Any(c => c.Ref?.Trim() == "#" + key) == true);
}
