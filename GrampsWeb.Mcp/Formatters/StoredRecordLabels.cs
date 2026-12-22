using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Names records from their stored data, such as the old record of a transaction's deletion, which has no
/// record left to read.
/// </summary>
internal static class StoredRecordLabels
{
    /// <summary>
    /// The search summary line of the stored <paramref name="data"/> of a record of
    /// <paramref name="collection"/>; null when it has none, such as for a family.
    /// </summary>
    public static string? Label(string collection, JsonElement data, GrampsTypeLabelTables tables) =>
        ReadModel(collection, data) is { } model && SearchFormatter.FormatSummary(model, tables)?.Trim() is
            { Length: > 0 } summary
            ? summary
            : null;

    /// <summary>
    /// Labels of the stored families among <paramref name="records"/> by handle, "Ivan Petrov and Maria Petrova
    /// (Married)" as for a family in the tree. A stored family links its partners by handle only: they are named
    /// from the stored people among <paramref name="records"/>, such as the people an undo restores with it, and
    /// the others from the tree. A family with a partner named in neither gets no label.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> FamilyLabelsAsync(GrampsApiClient client,
        IEnumerable<(string Collection, string Handle, JsonElement Data)> records, GrampsTypeLabelTables tables)
    {
        var list = records.Where(r => r.Data.ValueKind == JsonValueKind.Object).ToList();
        var families = list
            .Where(r => r.Collection == "families")
            .Select(r => (r.Handle, Family: Read<GrampsFamily>(r.Data)))
            .Where(f => f.Family is not null)
            .Select(f => (f.Handle, Family: f.Family!))
            .ToList();
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (families.Count == 0)
            return labels;

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var record in list.Where(r => r.Collection == "people"))
        {
            // As in the tree, a partner with an empty name is shown by Gramps ID.
            if (Read<GrampsPerson>(record.Data) is { } person
                && (person.PrimaryName is { } primary && GrampsValueFormatter.FormatName(primary) is { Length: > 0 } name
                    ? name
                    : person.GrampsId?.Trim()) is { Length: > 0 } label)
                names[record.Handle] = label;
        }

        var missing = families.SelectMany(f => Partners(f.Family)).Where(h => !names.ContainsKey(h)).Distinct().ToList();
        if (missing.Count > 0)
        {
            try
            {
                foreach (var (handle, item) in await SearchFormatter.FetchByHandlesAsync("people", missing, client))
                {
                    if (item is GrampsPerson { Profile: var profile } && PersonFormatter.NameOrGrampsId(profile) is { } name)
                        names[handle] = name;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Families with partners not named here keep their bare IDs.
            }
        }

        foreach (var (handle, family) in families)
        {
            if (Partners(family).Any(h => !names.ContainsKey(h)))
                continue;
            family.Profile = new GrampsFamilyProfile
            {
                Father = Profile(family.FatherHandle),
                Mother = Profile(family.MotherHandle)
            };
            if (SearchFormatter.FormatSummary(family, tables)?.Trim() is { Length: > 0 } label)
                labels[handle] = label;
        }

        return labels;

        GrampsPersonProfile? Profile(string? partner) =>
            partner?.Trim() is { Length: > 0 } h ? new GrampsPersonProfile { NameDisplay = names[h] } : null;
    }

    private static IEnumerable<string> Partners(GrampsFamily family) =>
        new[] { family.FatherHandle, family.MotherHandle }
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h!.Trim());

    private static T? Read<T>(JsonElement data) where T : class
    {
        try
        {
            return data.Deserialize<T>(GrampsJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The stored record as the model its summary line needs. A family is left out: its summary names the
    /// partners from data the stored record does not carry (<see cref="FamilyLabelsAsync"/> names them).
    /// </summary>
    public static object? ReadModel(string collection, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
            return null;
        try
        {
            return collection switch
            {
                "people" => data.Deserialize<GrampsPerson>(GrampsJson.Options),
                "events" => data.Deserialize<GrampsEvent>(GrampsJson.Options),
                "places" => data.Deserialize<GrampsPlace>(GrampsJson.Options),
                "sources" => data.Deserialize<GrampsSource>(GrampsJson.Options),
                "citations" => data.Deserialize<GrampsCitation>(GrampsJson.Options),
                "notes" => data.Deserialize<GrampsNote>(GrampsJson.Options),
                "media" => data.Deserialize<GrampsMedia>(GrampsJson.Options),
                "repositories" => data.Deserialize<GrampsRepository>(GrampsJson.Options),
                "tags" => data.Deserialize<GrampsTag>(GrampsJson.Options),
                _ => null
            };
        }
        catch (JsonException)
        {
            return null; // The record keeps its bare handle.
        }
    }
}
