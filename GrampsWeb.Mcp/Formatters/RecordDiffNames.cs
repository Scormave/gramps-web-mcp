using GrampsWeb.Mcp.Client;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>What the differences of a record are shown with: the labels of the records it links to and type names.</summary>
/// <param name="Labels">Labels of linked records by handle; one that could not be read is missing.</param>
/// <param name="TypeLabels">Type names by category, such as <c>event_role_types</c>.</param>
internal sealed record RecordDiffNames(
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, IReadOnlyList<string>?> TypeLabels)
{
    public static readonly RecordDiffNames Empty =
        new(new Dictionary<string, string>(), new Dictionary<string, IReadOnlyList<string>?>());

    /// <summary>
    /// Reads the names <paramref name="diffs"/> need, one request per collection and one per type category not
    /// read before; <paramref name="record"/> is another record to label, such as the one that changed.
    /// </summary>
    public static async Task<RecordDiffNames> LoadAsync(GrampsApiClient client,
        IReadOnlyCollection<RecordHistoryFormatter.FieldDiff> diffs, (string Collection, string Handle)? record = null)
    {
        var linked = RecordHistoryFormatter.LinkedRecords(diffs)
            .Concat(record is { } r ? [r] : [])
            .GroupBy(link => link.Collection, StringComparer.Ordinal)
            .Select(group => (group.Key, (IEnumerable<string>?)group.Select(link => link.Handle).ToList()));
        var labels = LinkedObjectLabels.LoadAsync(client, linked);
        var types = Task.WhenAll(RecordHistoryFormatter.TypeCategoriesOf(diffs).ToList().Select(async category =>
            (Category: category, Labels: await GrampsDefaultTypeLabels.FetchLabelsAsync(client, category))));
        await Task.WhenAll(labels, types);
        return new RecordDiffNames(await labels,
            (await types).ToDictionary(t => t.Category, t => t.Labels, StringComparer.Ordinal));
    }
}
