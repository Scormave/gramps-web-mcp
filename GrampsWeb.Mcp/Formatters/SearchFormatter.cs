using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// Formats search hits and generic object list results. Per-item lines are shared so <c>search</c> and <c>list_records</c> match.
/// </summary>
public static class SearchFormatter
{
    private const int ResultSeparatorWidth = 60;

    /// <summary>
    /// Profile sections the summary lines read: names, birth and death, event places and citation sources.
    /// Added to search and list reads of people, families, events and citations.
    /// </summary>
    public const string ProfileQuery = "profile=self";

    /// <summary>
    /// <see cref="ProfileQuery"/> with the names in <see cref="GrampsNameFormat"/> order, for reads of people and
    /// families, whose summaries show names.
    /// </summary>
    public const string NamedProfileQuery = ProfileQuery + "&" + GrampsNameFormat.Query;

    /// <summary>Formats one page of search hits; the header shows the page count when <paramref name="totalCount"/> is known.</summary>
    public static async Task<string> FormatSearchResults(
        GrampsSearchHit[] hits,
        GrampsApiClient client,
        int page = 1,
        int pageSize = 0,
        int totalCount = -1)
    {
        if (hits == null || hits.Length == 0)
            return "No results found";

        var tablesTask = GrampsDefaultTypeLabels.PrefetchForSearchAsync(
            hits.Select(hit => hit.ObjectType), client);
        var objectsTask = LoadSearchObjectsAsync(hits, client);
        await Task.WhenAll(tablesTask, objectsTask);
        var tables = await tablesTask;
        var objects = await objectsTask;

        var sb = new StringBuilder();
        if (totalCount >= 0 && pageSize > 0)
        {
            var totalPages = Math.Max(1, (int)(((long)totalCount + pageSize - 1) / pageSize));
            sb.AppendLine($"Search Results (Page {page} of {totalPages}, Total: {totalCount}):");
        }
        else
            sb.AppendLine($"Search Results ({hits.Length}):");
        sb.AppendLine(new string('=', ResultSeparatorWidth));

        for (var i = 0; i < hits.Length; i++)
        {
            var hit = hits[i];
            var item = objects[i];
            // Gramps Web search hits carry the Gramps ID only inside the object.
            var grampsId = string.IsNullOrWhiteSpace(hit.GrampsId) && item != null ? GetGrampsId(item) : hit.GrampsId;
            var suffix = FormatHandleGrampsSuffix(hit.Handle, grampsId);
            if (CollectionOf(hit.ObjectType) == null)
                sb.AppendLine($"{hit.ObjectType}: {hit.GrampsId}{suffix}");
            else if (item != null && FormatLine(item, tables) is { Length: > 0 } line)
                sb.AppendLine($"{line}{suffix}");
            else
                sb.AppendLine($"{hit.ObjectType}: {hit.GrampsId}{suffix} (error loading details)");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Fetches a paged list and formats each row the same way as <see cref="FormatSearchResults"/>.
    /// Lists of events and citations need <see cref="ProfileQuery"/> in <paramref name="queryString"/>, lists of people
    /// and families <see cref="NamedProfileQuery"/>.
    /// <paramref name="emptyNote"/> follows "No … found." when nothing is returned, unless <paramref name="whenEmpty"/>
    /// gives a reply to return instead.
    /// </summary>
    public static async Task<string> FetchAndFormatObjects<T>(
        string queryString,
        GrampsApiClient client,
        string objectType,
        int pageSize,
        string? emptyNote = null,
        Func<Task<string?>>? whenEmpty = null) where T : class
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var result = await client.GetPagedListAsync<T>(queryString);

        if (result?.Objects == null || result.Objects.Length == 0)
        {
            // A reply that replaces "No … found.", such as a not-found message for a filter's missing record.
            if (whenEmpty is not null && await whenEmpty() is { } replacement)
                return replacement;
            return emptyNote == null ? $"No {objectType} found." : $"No {objectType} found. {emptyNote}";
        }

        int totalPages = result.Total >= 0
            ? (int)(((long)result.Total + pageSize - 1) / pageSize)
            : -1;
        return await FormatObjectListResultsAsync(result.Objects, result.Page, totalPages, result.Total, objectType, client, pageSize);
    }

    public static async Task<string> FormatObjectListResultsAsync<T>(
        T[] objects,
        int page,
        int totalPages,
        int totalCount,
        string objectType,
        GrampsApiClient client,
        int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var sb = new StringBuilder();

        if (totalCount >= 0 && totalPages > 0)
            sb.AppendLine($"{objectType.ToUpperInvariant()} (Page {page} of {totalPages}, Total: {totalCount})");
        else
            sb.AppendLine($"{objectType.ToUpperInvariant()} (Page {page}, Total: unknown)");
        sb.AppendLine(new string('=', ResultSeparatorWidth));
        sb.AppendLine();

        var typeKey = objectType.ToLowerInvariant();
        var tables = await GrampsDefaultTypeLabels.PrefetchForObjectListAsync(typeKey, client);

        for (int i = 0; i < objects.Length; i++)
        {
            var item = objects[i];
            if (item == null)
                continue;

            long itemNumber = ((long)page - 1) * pageSize + i + 1;
            var suffix = FormatHandleGrampsSuffix(GetHandle(item), GetGrampsId(item));
            var line = FormatLine(item, tables);
            sb.AppendLine(string.IsNullOrEmpty(line)
                ? $"{itemNumber}. {typeKey}: (error loading details){suffix}"
                : $"{itemNumber}. {line}{suffix}");
        }

        sb.AppendLine();
        if (totalPages > 1)
            sb.AppendLine($"(Page {page} of {totalPages})");

        return sb.ToString();
    }

    /// <summary>Appends <c> — handle: …</c> and optional <c> | gramps_id: …</c>.</summary>
    private static string FormatHandleGrampsSuffix(string? handle, string? grampsId)
    {
        var h = string.IsNullOrEmpty(handle) ? "—" : handle;
        if (string.IsNullOrWhiteSpace(grampsId))
            return $" — handle: {h}";
        return $" — handle: {h} | gramps_id: {grampsId.Trim()}";
    }

    private static string? GetHandle(object item)
    {
        return item switch
        {
            GrampsPerson p => p.Handle,
            GrampsFamily f => f.Handle,
            GrampsEvent e => e.Handle,
            GrampsPlace pl => pl.Handle,
            GrampsSource s => s.Handle,
            GrampsCitation c => c.Handle,
            GrampsRepository r => r.Handle,
            GrampsNote n => n.Handle,
            GrampsMedia m => m.Handle,
            GrampsTag t => t.Handle,
            _ => null
        };
    }

    internal static string? GetGrampsId(object item)
    {
        return item switch
        {
            GrampsPerson p => p.GrampsId,
            GrampsFamily f => f.GrampsId,
            GrampsEvent e => e.GrampsId,
            GrampsPlace pl => pl.GrampsId,
            GrampsSource s => s.GrampsId,
            GrampsCitation c => c.GrampsId,
            GrampsRepository r => r.GrampsId,
            GrampsNote n => n.GrampsId,
            GrampsMedia m => m.GrampsId,
            GrampsTag t => t.GrampsId,
            _ => null
        };
    }

    /// <summary>The collection of a search hit's object type, singular or plural; null for unknown types.</summary>
    internal static string? CollectionOf(string? objectType) => objectType?.ToLowerInvariant() switch
    {
        "person" or "people" => "people",
        "family" or "families" => "families",
        "event" or "events" => "events",
        "place" or "places" => "places",
        "source" or "sources" => "sources",
        "citation" or "citations" => "citations",
        "note" or "notes" => "notes",
        "media" => "media",
        "tag" or "tags" => "tags",
        "repository" or "repositories" => "repositories",
        _ => null
    };

    /// <summary>
    /// The object of each hit: the one embedded in the search reply when it carries everything its line
    /// reads, otherwise read with the other hits of its type in one batch. Null when it could not be loaded.
    /// </summary>
    private static async Task<object?[]> LoadSearchObjectsAsync(GrampsSearchHit[] hits, GrampsApiClient client)
    {
        var objects = new object?[hits.Length];
        var missing = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < hits.Length; i++)
        {
            if (CollectionOf(hits[i].ObjectType) is not { } collection)
                continue;
            objects[i] = TryReadSearchObject(hits[i], collection);
            if (objects[i] == null && !string.IsNullOrWhiteSpace(hits[i].Handle))
            {
                if (!missing.TryGetValue(collection, out var indexes))
                    missing[collection] = indexes = [];
                indexes.Add(i);
            }
        }

        await Task.WhenAll(missing.Select(async group =>
        {
            IReadOnlyDictionary<string, object> found;
            try
            {
                found = await FetchByHandlesAsync(group.Key, group.Value.Select(i => hits[i].Handle!), client);
            }
            catch
            {
                return; // These hits get an error line.
            }

            foreach (var i in group.Value)
                objects[i] = found.GetValueOrDefault(hits[i].Handle!.Trim());
        }));
        return objects;
    }

    /// <summary>
    /// Objects of one <paramref name="collection"/> by handle, with what their summaries read; handles that
    /// do not exist are left out.
    /// </summary>
    internal static Task<IReadOnlyDictionary<string, object>> FetchByHandlesAsync(
        string collection,
        IEnumerable<string> handles,
        GrampsApiClient client)
    {
        return collection switch
        {
            "people" => FetchAsync<GrampsPerson>(NamedProfileQuery),
            "families" => FetchAsync<GrampsFamily>(NamedProfileQuery),
            "events" => FetchAsync<GrampsEvent>(ProfileQuery),
            "citations" => FetchAsync<GrampsCitation>(ProfileQuery),
            "places" => FetchAsync<GrampsPlace>(),
            "sources" => FetchAsync<GrampsSource>(),
            "notes" => FetchAsync<GrampsNote>(),
            "media" => FetchAsync<GrampsMedia>(),
            "tags" => FetchAsync<GrampsTag>(),
            "repositories" => FetchAsync<GrampsRepository>(),
            _ => throw new ArgumentOutOfRangeException(nameof(collection), collection, null)
        };

        async Task<IReadOnlyDictionary<string, object>> FetchAsync<T>(string? query = null) where T : class
        {
            var found = await client.GetByHandlesAsync<T>(collection, handles, item => GetHandle(item), query);
            return found.ToDictionary(pair => pair.Key, pair => (object)pair.Value, StringComparer.Ordinal);
        }
    }

    private static object? TryReadSearchObject(GrampsSearchHit hit, string collection)
    {
        if (hit.Object is not { ValueKind: JsonValueKind.Object } obj
            || !obj.TryGetProperty("handle", out var handle)
            || handle.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(hit.Handle)
            || handle.GetString() != hit.Handle)
            return null;

        // /api/search/ does not take name_format, so the names in its profiles follow the tree's format:
        // people and families are read again with NamedProfileQuery.
        if (collection is "people" or "families")
            return null;

        // A deserializable partial object is not necessarily enough for the summary.
        // Require all fields used by that summary, even when their values are null/empty;
        // the profile is there only when the server applied ProfileQuery.
        (Type Model, string[] Fields) schema = collection switch
        {
            "events" => (typeof(GrampsEvent), ["profile", "type", "date", "private"]),
            "places" => (typeof(GrampsPlace), ["name", "place_type", "private"]),
            "sources" => (typeof(GrampsSource), ["title", "private"]),
            "citations" => (typeof(GrampsCitation), ["profile", "page", "confidence", "private"]),
            "notes" => (typeof(GrampsNote), ["text", "type", "private"]),
            "media" => (typeof(GrampsMedia), ["path", "mime", "desc", "private"]),
            "tags" => (typeof(GrampsTag), ["name"]),
            _ => (typeof(GrampsRepository), ["name", "type", "private"])
        };
        var (model, fields) = schema;
        foreach (var field in fields)
        {
            if (!obj.TryGetProperty(field, out var value)
                || (field == "profile" && value.ValueKind != JsonValueKind.Object))
                return null;
        }

        try
        {
            return obj.Deserialize(model, GrampsJson.Options);
        }
        catch (JsonException)
        {
            return null; // Older/incompatible search payload: read the object again.
        }
    }

    /// <summary>The summary line of a loaded object, such as "Note: [General] Born at home"; reads nothing from the server.</summary>
    private static string? FormatLine(object item, GrampsTypeLabelTables tables)
    {
        var kind = item switch
        {
            GrampsPerson => "Person",
            GrampsFamily => "Family",
            GrampsEvent => "Event",
            GrampsPlace => "Place",
            GrampsSource => "Source",
            GrampsCitation => "Citation",
            GrampsRepository => "Repository",
            GrampsNote => "Note",
            GrampsMedia => "Media",
            GrampsTag => "Tag",
            _ => null
        };
        if (kind == null)
            return null;
        var line = BuildSummary(item, tables) is { } summary ? $"{kind}: {summary}" : kind;
        return line + GrampsValueFormatter.PrivateMark(IsPrivate(item));
    }

    /// <summary>
    /// The summary line without its kind, such as "[General] Born at home", with the mark of a private record;
    /// null for an event with no type, date or place. Reads nothing from the server.
    /// </summary>
    internal static string? FormatSummary(object item, GrampsTypeLabelTables tables)
    {
        var summary = BuildSummary(item, tables);
        // Without a summary a record is named by its ID or handle, so the mark does not stand in for a name.
        return string.IsNullOrWhiteSpace(summary) ? summary : summary + GrampsValueFormatter.PrivateMark(IsPrivate(item));
    }

    /// <summary>Whether the record is marked private in Gramps, which tags cannot be.</summary>
    private static bool IsPrivate(object item)
    {
        return item switch
        {
            GrampsPerson p => p.Private,
            GrampsFamily f => f.Private,
            GrampsEvent e => e.Private,
            GrampsPlace pl => pl.Private,
            GrampsSource s => s.Private,
            GrampsCitation c => c.Private,
            GrampsRepository r => r.Private,
            GrampsNote n => n.Private,
            GrampsMedia m => m.Private,
            _ => false
        };
    }

    private static string? BuildSummary(object item, GrampsTypeLabelTables tables)
    {
        return item switch
        {
            GrampsPerson p => BuildPersonSummary(p),
            GrampsFamily f => BuildFamilySummary(f, tables.FamilyRelationTypes),
            GrampsEvent e => BuildEventSummary(e, tables.EventTypes),
            GrampsPlace pl => BuildPlaceSummary(pl, tables.PlaceTypes),
            GrampsSource s => s.Title ?? "",
            GrampsCitation c => BuildCitationSummary(c),
            GrampsRepository r => BuildRepositorySummary(r, tables.RepositoryTypes),
            GrampsNote n => BuildNoteSummary(n, tables.NoteTypes),
            GrampsMedia m => BuildMediaSummary(m),
            GrampsTag tag => tag.Name ?? "",
            _ => null
        };
    }

    /// <summary>"Pyotr Ivanov, b. 1880 in Tver, d. 1950", the name as the profile read with <see cref="NamedProfileQuery"/> gives it.</summary>
    private static string BuildPersonSummary(GrampsPerson person)
    {
        return person.Profile is { } profile
            ? PersonFormatter.FormatProfileSummary(profile, grampsId: null)
            : GrampsValueFormatter.FormatName(person.PrimaryName);
    }

    /// <summary>
    /// "Ivan Petrov and Maria Petrova (Married)"; a partner with an empty name is shown by Gramps ID. The
    /// relationship type Unknown is left out: next to a single partner it reads as the other one's name.
    /// </summary>
    private static string BuildFamilySummary(GrampsFamily family, IReadOnlyList<string>? familyRelationTypes)
    {
        var names = new[] { family.Profile?.Father, family.Profile?.Mother }
            .Select(PersonFormatter.NameOrGrampsId)
            .OfType<string>()
            .ToArray();
        var partners = names.Length == 0 ? "Unknown partners" : string.Join(" and ", names);

        var rel = family.Relationship?.Trim();
        if (string.IsNullOrEmpty(rel))
            return partners;
        var relLabel = GrampsDefaultTypeLabels.ResolveStored(rel, familyRelationTypes);
        return string.Equals(relLabel, "Unknown", StringComparison.OrdinalIgnoreCase)
            ? partners
            : $"{partners} ({relLabel})";
    }

    private static string? BuildEventSummary(GrampsEvent evt, IReadOnlyList<string>? eventTypes)
    {
        var dateStr = evt.Date != null ? GrampsValueFormatter.FormatDate(evt.Date) : null;
        var typeLabel = GrampsDefaultTypeLabels.ResolveStored(evt.Type, eventTypes);
        // Missing parts are left out rather than shown as "— — —".
        var segments = new[] { typeLabel, dateStr, evt.Profile?.PlaceName }
            .Where(s => !string.IsNullOrWhiteSpace(s) && s.Trim() is not ("—" or "Unknown" or "Unknown date"))
            .Select(s => s!.Trim())
            .ToArray();
        return segments.Length == 0 ? null : string.Join(" — ", segments);
    }

    private static string BuildPlaceSummary(GrampsPlace place, IReadOnlyList<string>? placeTypes)
    {
        if (string.IsNullOrWhiteSpace(place.Type))
            return place.Name ?? "";
        var typeLabel = GrampsDefaultTypeLabels.ResolveStored(place.Type.Trim(), placeTypes);
        return $"{place.Name} ({typeLabel})";
    }

    private static string BuildCitationSummary(GrampsCitation citation)
    {
        var pageStr = string.IsNullOrWhiteSpace(citation.Page) ? null : citation.Page.Trim();
        var sourceTitle = citation.Profile?.Source?.Title?.Trim();
        string core;
        if (!string.IsNullOrEmpty(sourceTitle) && !string.IsNullOrEmpty(pageStr))
            core = $"{sourceTitle} — p. {pageStr}";
        else if (!string.IsNullOrEmpty(sourceTitle))
            core = sourceTitle;
        else if (!string.IsNullOrEmpty(pageStr))
            core = $"p. {pageStr}";
        else
            core = "—";

        var confLabel = CitationFormatter.ConfidenceLabels[Math.Clamp(citation.Confidence, 0, 4)];
        return $"{core} (confidence: {confLabel})";
    }

    private static string BuildNoteSummary(GrampsNote note, IReadOnlyList<string>? noteTypes)
    {
        // A multi-line note keeps to one line.
        var text = note.Text?.ReplaceLineEndings(" ").Trim();
        string preview;
        if (string.IsNullOrEmpty(text))
            preview = "—";
        else if (text.Length <= 50)
            preview = text;
        else
            preview = text.Substring(0, 50) + "…";
        var typeLabel = string.IsNullOrWhiteSpace(note.Type)
            ? "General"
            : GrampsDefaultTypeLabels.ResolveStored(note.Type.Trim(), noteTypes);
        return $"[{typeLabel}] {preview}";
    }

    private static string BuildMediaSummary(GrampsMedia media)
    {
        var mimeShort = string.IsNullOrEmpty(media.Mime) ? "unknown" : media.Mime.Split('/')[0];
        var fileName = Path.GetFileName(media.Path ?? "");
        var description = media.Description?.Trim();

        string label;
        if (!string.IsNullOrEmpty(description) && !string.IsNullOrEmpty(fileName))
            label = $"{description} ({fileName})";
        else if (!string.IsNullOrEmpty(description))
            label = description;
        else if (!string.IsNullOrEmpty(fileName))
            label = fileName;
        else
            label = "(unnamed)";

        return $"[{mimeShort}] {label}";
    }

    private static string BuildRepositorySummary(GrampsRepository repo, IReadOnlyList<string>? repositoryTypes)
    {
        if (string.IsNullOrWhiteSpace(repo.Type))
            return repo.Name ?? "";
        var typeLabel = GrampsDefaultTypeLabels.ResolveStored(repo.Type.Trim(), repositoryTypes);
        return $"{repo.Name} ({typeLabel})";
    }
}
