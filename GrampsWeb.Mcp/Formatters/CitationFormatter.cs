using System.Text;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Dates;
using GrampsWeb.Mcp.Models;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Formats citation API responses.
/// </summary>
public static class CitationFormatter
{
    public static readonly string[] ConfidenceLabels = { "Very Low", "Low", "Normal", "High", "Very High" };

    /// <summary>Single-line bullet for citations listed under person/family <c>extended</c> (includes resolved source title when present).</summary>
    public static string FormatEmbeddedCitationExtendedLine(GrampsCitationExtended c)
    {
        var ch = string.IsNullOrWhiteSpace(c.Handle) ? "—" : c.Handle.Trim();
        var sh = string.IsNullOrWhiteSpace(c.Source)
            ? ""
            : $" source{GrampsValueFormatter.PrivateMark(c.Extended?.Source?.Private == true)} [handle: {c.Source.Trim()}]";
        var parts = new List<string>();
        if (c.Extended?.Source is { Title: { } t } && !string.IsNullOrWhiteSpace(t))
            parts.Add(t.Trim());
        if (!string.IsNullOrWhiteSpace(c.Page))
            parts.Add($"p. {c.Page.Trim()}");
        var label = parts.Count > 0 ? string.Join(" — ", parts) : "—";
        return $"  • {label}{GrampsValueFormatter.PrivateMark(c.Private)} [handle: {ch}]{sh}";
    }

    public static async Task<string> FormatCitationFull(
        GrampsCitation citation,
        GrampsApiClient client,
        IReadOnlyList<BacklinkGroup>? backlinks = null)
    {
        var labelsTask = LinkedObjectLabels.LoadAsync(client,
            [
                ("notes", citation.NoteList),
                ("media", GrampsMediaRef.ToHandleStrings(citation.MediaList)),
                ("citations", GrampsMediaRef.CitationHandles(citation.MediaList)),
                ("notes", GrampsMediaRef.NoteHandles(citation.MediaList)),
                ("tags", citation.TagList),
            ],
            backlinks);
        var sb = new StringBuilder();
        sb.AppendLine($"CITATION [handle: {citation.Handle}] (gramps_id: {citation.GrampsId})");
        sb.AppendLine(new string('=', 60));

        if (!string.IsNullOrEmpty(citation.Source))
        {
            try
            {
                var source = await client.GetAsync<GrampsSource>($"/api/sources/{citation.Source}");
                if (source?.Title != null)
                    sb.AppendLine($"Source: {source.Title}{GrampsValueFormatter.PrivateMark(source.Private)} [handle: {citation.Source}]");
            }
            catch { }
        }

        if (!string.IsNullOrEmpty(citation.Page))
            sb.AppendLine($"Page/Location: {citation.Page}");

        var confidenceLabel = ConfidenceLabels[Math.Clamp(citation.Confidence, 0, 4)];
        sb.AppendLine($"Confidence: {confidenceLabel} ({citation.Confidence})");

        if (!GrampsDateHelpers.IsEmpty(citation.Date))
            sb.AppendLine($"Date: {GrampsValueFormatter.FormatDate(citation.Date!)}");

        var labels = await labelsTask;
        HandleListFormatter.AppendHandleBulletSection(sb, "Notes", citation.NoteList, labels);
        MediaFormatter.AppendMediaLinkSection(sb, "Media", citation.MediaList, labels);
        HandleListFormatter.AppendHandleBulletSection(sb, "Tags", citation.TagList, labels);

        BacklinkFormatter.AppendReferencedBySections(sb, backlinks, labels);
        if (citation.Private)
            sb.AppendLine("⚠ Private record");

        return sb.ToString();
    }
}
