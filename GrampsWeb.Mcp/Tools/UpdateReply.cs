using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Formatters;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// Saves what an update tool changed and replies with it: the header of the record, then each field before and
/// after the save. Gramps Web answers the save with the record as stored on both sides of it, so the reply shows
/// what the tree holds, not what was sent, and takes no further read of the record.
/// </summary>
internal static class UpdateReply
{
    /// <summary>A person's vital events, stored as a position in the event list, and the field that shows each.</summary>
    private static readonly (string Index, string Event)[] VitalEvents =
        [("birth_ref_index", "birth_event"), ("death_ref_index", "death_event")];

    /// <summary>Saves <paramref name="patch"/> and formats the reply.</summary>
    /// <param name="stored">Header lines with values the record now holds.</param>
    public static async Task<string> SaveAsync(GrampsApiClient client, string objectType, GrampsObjectPatch patch,
        IEnumerable<KeyValuePair<string, string>>? stored = null)
    {
        var change = await patch.SaveAsync(client);
        return await FormatAsync(client, objectType, patch.Handle, patch.GrampsId, [change], stored);
    }

    /// <summary>
    /// The reply to an update that was saved in <paramref name="saves"/>, none when the record was not saved at all.
    /// A save whose answer did not carry the record (null) leaves out that nothing changed, since that is not known;
    /// so does <paramref name="otherChanges"/>, a change the header names, such as a replaced file.
    /// </summary>
    public static async Task<string> FormatAsync(GrampsApiClient client, string objectType, string? handle,
        string? grampsId, IReadOnlyList<RecordChange?> saves, IEnumerable<KeyValuePair<string, string>>? stored = null,
        bool otherChanges = false)
    {
        var diffs = saves.OfType<RecordChange>()
            .SelectMany(change => RecordHistoryFormatter.Compare(NameVitalEvents(change.Old), NameVitalEvents(change.New)))
            .ToList();
        string? changes = null;
        if (diffs.Count > 0 || (!otherChanges && saves.All(change => change is not null)))
            changes = RecordHistoryFormatter.FormatUpdate(diffs, await LoadNamesAsync(client, diffs));
        return ResponseEnvelope.UpdateSuccess(objectType, handle, grampsId, stored, changes);
    }

    /// <summary>The update is saved by now: names that cannot be read leave bare handles, never an error.</summary>
    private static async Task<RecordDiffNames> LoadNamesAsync(GrampsApiClient client,
        IReadOnlyCollection<RecordHistoryFormatter.FieldDiff> diffs)
    {
        try
        {
            return await RecordDiffNames.LoadAsync(client, diffs);
        }
        catch (Exception)
        {
            return RecordDiffNames.Empty;
        }
    }

    /// <summary>
    /// The record with the events its birth and death indexes point to instead of the indexes, which also move when
    /// another event joins, leaves or changes places.
    /// </summary>
    private static JsonElement NameVitalEvents(JsonElement record)
    {
        if (!VitalEvents.Any(vital => record.TryGetProperty(vital.Index, out _)))
            return record;
        var copy = JsonObject.Create(record)!;
        var events = copy["event_ref_list"] as JsonArray;
        foreach (var (index, vital) in VitalEvents)
        {
            if (copy[index] is JsonValue value && value.TryGetValue<int>(out var position)
                && position >= 0 && position < events?.Count)
                copy[vital] = GrampsObjectPatch.StringValue(events[position]?["ref"]);
            copy.Remove(index);
        }

        return JsonSerializer.SerializeToElement(copy);
    }
}
