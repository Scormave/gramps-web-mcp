using System.Text;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Renders lists of Gramps handles as bullet lines for <c>get_*</c> tool output.
/// </summary>
public static class HandleListFormatter
{
    /// <summary>
    /// Appends a blank line, a titled header with count, then <c>  • [handle: …]</c> per non-empty entry,
    /// named from <paramref name="labels"/> (<see cref="LinkedObjectLabels"/>) when it has the handle.
    /// </summary>
    public static void AppendHandleBulletSection(
        StringBuilder sb,
        string title,
        string[]? handles,
        IReadOnlyDictionary<string, string>? labels = null)
    {
        if (handles == null || handles.Length == 0)
            return;

        var items = handles.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).ToList();
        if (items.Count == 0)
            return;

        sb.AppendLine();
        sb.AppendLine($"{title} ({items.Count}):");
        foreach (var h in items)
            sb.AppendLine(FormatBullet(h, labels));
    }

    /// <summary>
    /// The handles on one line, <c>label [handle: …]; [handle: …]</c>, each named where <paramref name="labels"/> has
    /// it; null when there are none.
    /// </summary>
    internal static string? FormatInline(string[]? handles, IReadOnlyDictionary<string, string>? labels = null)
    {
        var items = handles?.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).ToList() ?? [];
        return items.Count == 0
            ? null
            : string.Join("; ", items.Select(h => labels?.GetValueOrDefault(h) is { } label ? $"{label} [handle: {h}]" : $"[handle: {h}]"));
    }

    /// <summary>
    /// Appends the citations and notes of a link, such as a child's link to a family or a person's link to an event,
    /// each list on its own indented line under the link's line and named by <paramref name="labels"/> where it has them.
    /// </summary>
    internal static void AppendLinkLists(StringBuilder sb, string[]? citations, string[]? notes,
        IReadOnlyDictionary<string, string>? labels = null)
    {
        if (FormatInline(citations, labels) is { } cited)
            sb.AppendLine($"    Citations on link: {cited}");
        if (FormatInline(notes, labels) is { } explained)
            sb.AppendLine($"    Notes on link: {explained}");
    }

    /// <summary><c>  • label [handle: …]</c>, or <c>  • [handle: …]</c> when <paramref name="labels"/> does not name it.</summary>
    internal static string FormatBullet(string handle, IReadOnlyDictionary<string, string>? labels) =>
        labels?.GetValueOrDefault(handle) is { } label
            ? $"  • {label} [handle: {handle}]"
            : $"  • [handle: {handle}]";
}
