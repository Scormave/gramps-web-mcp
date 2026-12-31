using System.Text;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Dates;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Formats place API responses and simple hierarchy display.
/// </summary>
public static class PlaceFormatter
{
    private sealed record HierarchyLevel(
        string Name,
        string? Handle,
        string TypeLabel,
        GrampsDate? EnclosureDate);

    /// <summary>
    /// Place name with type when available (reserved for future parent traversal).
    /// </summary>
    public static async Task<string> FormatPlaceHierarchy(GrampsPlace place, GrampsApiClient? client, int maxLevels = 6)
    {
        if (place == null)
            return "Unknown place";

        var result = place.Name ?? "Unknown";
        if (!string.IsNullOrEmpty(place.Type))
        {
            var typeLabel = client != null
                ? await PlaceTypeDisplayFormatter.FormatStoredPlaceTypeAsync(client, place.Type).ConfigureAwait(false)
                : place.Type.Trim();
            result += $" ({typeLabel})";
        }

        return result;
    }

    /// <summary>
    /// Full place card. With <see cref="GrampsPlace.Profile"/> (<c>?profile=self</c>) the hierarchy and
    /// enclosing places are named from the same response; without it, parents are fetched one by one.
    /// </summary>
    public static async Task<string> FormatPlaceFull(GrampsPlace place, GrampsApiClient client)
    {
        var labelsTask = LinkedObjectLabels.LoadAsync(client,
            [
                ("citations", place.CitationList),
                ("notes", place.NoteList),
                ("media", GrampsMediaRef.ToHandleStrings(place.MediaList)),
                ("citations", GrampsMediaRef.CitationHandles(place.MediaList)),
                ("notes", GrampsMediaRef.NoteHandles(place.MediaList)),
                ("tags", place.TagList),
            ]);
        var sb = new StringBuilder();
        sb.AppendLine($"PLACE: {place.Name} [handle: {place.Handle}] (gramps_id: {place.GrampsId})");
        sb.AppendLine(new string('=', 60));

        var typeLabel = await PlaceTypeDisplayFormatter.FormatStoredPlaceTypeAsync(client, place.Type);
        sb.AppendLine($"Type: {typeLabel}");
        AppendPrimaryNameDetails(sb, place);

        var hierarchy = place.Profile?.ParentPlaces is { } parentPlaces
            ? string.Join(", ", parentPlaces.Select(FormatProfilePlace))
            : await BuildPlaceHierarchy(place, client);
        if (!string.IsNullOrEmpty(hierarchy))
            sb.AppendLine($"Hierarchy: {hierarchy}");

        AppendEnclosedBySection(sb, place);

        if (!string.IsNullOrEmpty(place.Latitude) || !string.IsNullOrEmpty(place.Longitude))
        {
            sb.AppendLine($"Coordinates: {place.Latitude ?? "—"}, {place.Longitude ?? "—"}");
        }

        AppendAlternateNamesSection(sb, place);

        var labels = await labelsTask;
        HandleListFormatter.AppendHandleBulletSection(sb, "Citations", place.CitationList, labels);
        HandleListFormatter.AppendHandleBulletSection(sb, "Notes", place.NoteList, labels);
        MediaFormatter.AppendMediaLinkSection(sb, "Media", place.MediaList, labels);
        HandleListFormatter.AppendHandleBulletSection(sb, "Tags", place.TagList, labels);

        if (place.Private)
            sb.AppendLine("⚠ Private record");

        return sb.ToString();
    }

    private static async Task<string> BuildPlaceHierarchy(GrampsPlace place, GrampsApiClient client, int maxLevels = 6)
    {
        var levels = await CollectHierarchyLevels(place, client, maxLevels).ConfigureAwait(false);
        if (levels.Count == 0)
            return string.Empty;

        return string.Join(", ", levels.Select(FormatHierarchyLevel));
    }

    /// <summary>
    /// Walks parent enclosure chain only (subject place is already shown in the PLACE header).
    /// </summary>
    private static async Task<List<HierarchyLevel>> CollectHierarchyLevels(
        GrampsPlace place,
        GrampsApiClient client,
        int maxLevels)
    {
        var levels = new List<HierarchyLevel>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(place.Handle))
            visited.Add(place.Handle);

        var parentRef = place.PlaceRefList?
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Ref));
        if (parentRef?.Ref == null)
            return levels;

        GrampsDate? enclosureDate = parentRef.Date;
        GrampsPlace? current;
        try
        {
            current = await client.GetAsync<GrampsPlace>(
                $"/api/places/{Uri.EscapeDataString(parentRef.Ref)}").ConfigureAwait(false);
        }
        catch
        {
            return levels;
        }

        for (var depth = 0; depth < maxLevels && current != null; depth++)
        {
            if (!string.IsNullOrEmpty(current.Handle) && !visited.Add(current.Handle))
                break;

            var typeLabel = await PlaceTypeDisplayFormatter.FormatStoredPlaceTypeAsync(client, current.Type)
                .ConfigureAwait(false);
            levels.Add(new HierarchyLevel(
                current.Name ?? "Unknown",
                current.Handle,
                typeLabel,
                enclosureDate));

            var nextRef = current.PlaceRefList?
                .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Ref));
            if (nextRef?.Ref == null)
                break;

            enclosureDate = nextRef.Date;
            try
            {
                current = await client.GetAsync<GrampsPlace>(
                    $"/api/places/{Uri.EscapeDataString(nextRef.Ref)}").ConfigureAwait(false);
            }
            catch
            {
                break;
            }
        }

        return levels;
    }

    private static string FormatHierarchyLevel(HierarchyLevel level)
    {
        var parts = new List<string> { level.Name };
        if (!string.IsNullOrEmpty(level.Handle))
            parts.Add($"[{level.Handle}]");
        if (!string.IsNullOrWhiteSpace(level.TypeLabel))
            parts.Add($"({level.TypeLabel})");

        var dateText = FormatOptionalDate(level.EnclosureDate);
        if (dateText != null)
            parts.Add($"[{dateText}]");

        return string.Join(" ", parts);
    }

    private static void AppendEnclosedBySection(StringBuilder sb, GrampsPlace place)
    {
        if (place.PlaceRefList is not { Length: > 0 })
            return;

        var refs = place.PlaceRefList.Where(r => !string.IsNullOrWhiteSpace(r.Ref)).ToArray();
        // The profile lists parents in placeref order but skips missing ones; names line up only when none are missing.
        var direct = place.Profile?.DirectParentPlaces;
        var named = direct?.Length == refs.Length ? direct : null;

        sb.AppendLine("Enclosed by:");
        for (var i = 0; i < refs.Length; i++)
        {
            var pref = refs[i];
            var line = named?[i].Place is { } parent
                ? $"  - {FormatProfilePlace(parent)} [handle: {pref.Ref!.Trim()}]"
                : $"  - {pref.Ref}";
            var dateText = FormatOptionalDate(pref.Date);
            if (dateText != null)
                line += $" [{dateText}]";
            sb.AppendLine(line);
        }
    }

    /// <summary>"Idaho (State, P0002)".</summary>
    private static string FormatProfilePlace(GrampsPlaceProfile profile)
    {
        var name = string.IsNullOrWhiteSpace(profile.Name) ? "Unknown" : profile.Name.Trim();
        var details = new[] { profile.Type, profile.GrampsId }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToArray();
        return details.Length == 0 ? name : $"{name} ({string.Join(", ", details)})";
    }

    /// <summary>The header names the place; its language and date get a line only when set.</summary>
    private static void AppendPrimaryNameDetails(StringBuilder sb, GrampsPlace place)
    {
        var name = place.PrimaryName;
        if (name == null || (string.IsNullOrWhiteSpace(name.Lang) && FormatOptionalDate(name.Date) == null))
            return;

        sb.AppendLine($"Primary name: {FormatPlaceName(name)}");
    }

    private static void AppendAlternateNamesSection(StringBuilder sb, GrampsPlace place)
    {
        if (place.AlternateNames is not { Length: > 0 })
            return;

        sb.AppendLine($"Alternate names ({place.AlternateNames.Length}):");
        foreach (var alt in place.AlternateNames)
            sb.AppendLine($"  - {FormatPlaceName(alt)}");
    }

    /// <summary>"Leningrad (ru) [from 1924-01-26 to 1991-09-06]".</summary>
    private static string FormatPlaceName(GrampsPlaceName name)
    {
        var text = name.Value ?? "—";
        if (!string.IsNullOrWhiteSpace(name.Lang))
            text += $" ({name.Lang})";
        var dateText = FormatOptionalDate(name.Date);
        if (dateText != null)
            text += $" [{dateText}]";
        return text;
    }

    private static string? FormatOptionalDate(GrampsDate? date)
    {
        if (GrampsDateHelpers.IsEmpty(date))
            return null;

        var formatted = GrampsValueFormatter.FormatDate(date!);
        return string.IsNullOrWhiteSpace(formatted) ? null : formatted;
    }
}
