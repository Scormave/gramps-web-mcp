using System.Text;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Formats event API responses.
/// </summary>
public static class EventFormatter
{
    public static async Task<string> FormatEventFull(
        GrampsEvent evt,
        GrampsApiClient client,
        IReadOnlyList<(string Handle, string? DisplayName, string Role, string? LinkAttributes, string[]? LinkCitations, string[]? LinkNotes)>? linkedPeople = null)
    {
        var labelsTask = LinkedObjectLabels.LoadAsync(client,
            [
                ("citations", evt.CitationList),
                ("notes", evt.NoteList),
                ("media", GrampsMediaRef.ToHandleStrings(evt.MediaList)),
                ("citations", GrampsMediaRef.CitationHandles(evt.MediaList)),
                ("notes", GrampsMediaRef.NoteHandles(evt.MediaList)),
                ("tags", evt.TagList),
                ("citations", linkedPeople?.SelectMany(p => p.LinkCitations ?? [])),
                ("notes", linkedPeople?.SelectMany(p => p.LinkNotes ?? [])),
            ]);
        var typeDisplay = await GrampsDefaultTypeLabels.FormatEventTypeAsync(client, evt.Type);
        var sb = new StringBuilder();
        sb.AppendLine($"EVENT: {typeDisplay} [handle: {evt.Handle}] (gramps_id: {evt.GrampsId})");
        sb.AppendLine(new string('=', 60));

        if (evt.Date != null)
            sb.AppendLine($"Date:  {GrampsValueFormatter.FormatDate(evt.Date)}");

        if (!string.IsNullOrEmpty(evt.Place))
        {
            try
            {
                var place = await client.GetAsync<GrampsPlace>($"/api/places/{evt.Place}");
                if (place != null)
                    sb.AppendLine($"Place: {GrampsValueFormatter.FormatPlace(place)}{GrampsValueFormatter.PrivateMark(place.Private)} [handle: {evt.Place}]");
            }
            catch { }
        }

        if (!string.IsNullOrEmpty(evt.Description))
            sb.AppendLine($"\nDescription:\n{evt.Description}");

        if (evt.AttributeList?.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Attributes:");
            foreach (var attr in evt.AttributeList)
                sb.AppendLine($"  • {attr.Type}: {attr.Value}{GrampsValueFormatter.PrivateMark(attr.Private)}");
        }

        var labels = await labelsTask;
        HandleListFormatter.AppendHandleBulletSection(sb, "Citations", evt.CitationList, labels);
        HandleListFormatter.AppendHandleBulletSection(sb, "Notes", evt.NoteList, labels);
        MediaFormatter.AppendMediaLinkSection(sb, "Media", evt.MediaList, labels);
        HandleListFormatter.AppendHandleBulletSection(sb, "Tags", evt.TagList, labels);

        if (linkedPeople is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine($"Linked people ({linkedPeople.Count}) [READ-ONLY backlinks — to add/remove this person-event link, use update_person(eventRefs: [...], linkMode: \"add\"/\"remove\")]:");
            foreach (var p in linkedPeople)
            {
                var linkAttributes = string.IsNullOrEmpty(p.LinkAttributes) ? "" : $" | link attributes: {p.LinkAttributes}";
                if (!string.IsNullOrWhiteSpace(p.DisplayName))
                    sb.AppendLine($"  • {p.DisplayName.Trim()} [handle: {p.Handle}] role: {p.Role}{linkAttributes}");
                else
                    sb.AppendLine($"  • [handle: {p.Handle}] role: {p.Role}{linkAttributes}");
                HandleListFormatter.AppendLinkLists(sb, p.LinkCitations, p.LinkNotes, labels);
            }
        }

        if (evt.Private)
            sb.AppendLine("⚠ Private record");

        return sb.ToString();
    }
}
