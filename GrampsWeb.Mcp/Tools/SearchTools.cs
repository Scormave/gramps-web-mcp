using System.ComponentModel;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// MCP Server tools for searching and listing Gramps objects with pagination support.
/// </summary>
[McpServerToolType]
public static class SearchTools
{
    [McpServerTool(Title = "Search", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Find records by words in them: one query across people, families, events, places, sources, citations, repositories, " +
        "notes, media and tags. Start here when you have a name, place, title or other text but no Gramps ID; " +
        "to browse or filter one type by its fields (all people, citations of one source, sorted by change) use list_records, " +
        "and to read a hit in full pass its Gramps ID or handle to get_records. " +
        "Add * to a word to match any ending (Smith* also finds Smithson). There is no type filter: hits of all types come " +
        "ranked by relevance, and page and pagesize (up to 100) step through them. " +
        "Returns one line per hit (type, Gramps ID, summary, handle) with the page and total count; a page past the end " +
        "says so with the total. Very long queries can fail on the server (HTTP 500): retry with one shorter term.")]
    public static async Task<string> Search(
        [Description("Words to find; * matches any ending. Examples: Smith*, John, Dublin*, a register title.")]
        string query,
        [Description("Page number, from 1 (default 1).")]
        int page = 1,
        [Description("Hits per page, 1–100 (default 20).")]
        int pagesize = 20,
        GrampsApiClient client = null!)
    {
        try
        {
            if (page < 1) page = 1;
            if (pagesize < 1) pagesize = 20;
            if (pagesize > 100) pagesize = 100;

            // The profile gives each hit's summary line without a read per hit; people and families are read
            // again for names in GrampsNameFormat order, which this endpoint does not take.
            var queryString = $"/api/search/?query={Uri.EscapeDataString(query)}&page={page}&pagesize={pagesize}" +
                              $"&{SearchFormatter.ProfileQuery}";

            GrampsPagedResult<GrampsSearchHit> result;
            try
            {
                // Paged list read: the hit array comes with the X-Total-Count header.
                result = await client.GetPagedListAsync<GrampsSearchHit>(queryString);
            }
            catch (GrampsApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.InternalServerError)
            {
                throw new McpException(
                    "Gramps Web search returned HTTP 500 for this query. " +
                    "Try a shorter term (for example, one archive number or file number) or search the relevant object list. " +
                    "If short queries also fail, check the Gramps Web server logs and search index.", ex);
            }
            var hits = result.Objects ?? [];

            if (hits.Length == 0)
                return result.Total > 0
                    ? $"No results on page {page} for '{query}' (Total: {result.Total}); try a lower page."
                    : $"No results found for '{query}'";

            return await SearchFormatter.FormatSearchResults(hits, client, page, pagesize, result.Total);
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerTool(Title = "List Records", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description(
        "List the records of one type a page at a time, optionally filtered and sorted: one line per record " +
        "(Gramps ID, summary, handle) with the page and total count. Use it to browse a type, fetch one Gramps ID, " +
        "list a source's citations (sourceHandle), filter by field values with a GOQL expression (query), or select " +
        "with Gramps filter rules (rules), such as a person's ancestors or people with no family links. To find records " +
        "by text use search; to read one record in full use get_records. A record must match query, rules and " +
        "sourceHandle together; grampsId cannot be combined with query or rules. Filtering runs on the Gramps Web " +
        "server: an invalid query or invalid rules are explained, and an ID, tag or saved filter the tree lacks " +
        "matches nothing instead of failing.")]
    public static async Task<string> ListRecords(
        [Description("Which records to list: people, families, events, places, sources, citations, repositories, notes, media or tags.")]
        string objectType,
        [Description("Page number, from 1 (default 1).")]
        int page = 1,
        [Description("Records per page, 1–100 (default 20).")]
        int pagesize = 20,
        [Description("Only the record with this Gramps ID, e.g. I0001 (not a handle; optional).")]
        string? grampsId = null,
        [Description("With objectType citations only: list just the citations of this source; combined with query and rules by and (optional). " + ToolDescriptionFragments.HandleDiscovery)]
        string? sourceHandle = null,
        [Description(
            "Filter by field values with a GOQL expression, which Gramps Web runs as its MatchesQuery rule. It is " +
            "Python-like: == for equals, also !=, <, <=, >, >=, in, and, or, not and parentheses; text in single quotes; " +
            "'Ann' in field for contains; like(field, 'Ann%'); len(list) for a list's length; any(list, condition) for " +
            "a list item that matches. Types are names: type.value == EventType.BIRTH, gender == Person.FEMALE. Fields " +
            "are those of the Gramps record, and an unknown field's error lists them. Examples: " +
            "primary_name.first_name == 'Anna' and len(media_list) >= 1; any(primary_name.surname_list, surname == 'Smith'); " +
            "birth.date.sortval > 0 for people with a dated birth. Not for tags (optional).")]
        string? query = null,
        [Description(
            "Gramps filter rules, run on the server: " +
            "{\"function\": \"and\" (default), \"or\" or \"one\", \"invert\": true to keep the records that do not match, " +
            "\"rules\": [{\"name\": rule, \"values\": [one per label of the rule, in order]}]}, or just the array of rules. " +
            "Values are Gramps IDs (I0001), text, numbers or true/false. An item of rules can be a nested filter of the same form; " +
            "with \"namespace\" (Event, Family, Person, Place, Source or Repository) it matches the records each listed one links to, " +
            "e.g. people by their events. Examples: people with no family links {\"rules\": [{\"name\": \"Disconnected\"}]}; " +
            "people not related to I0001 {\"invert\": true, \"rules\": [{\"name\": \"IsRelatedWith\", \"values\": [\"I0001\"]}]}; " +
            "a saved filter {\"name\": \"MatchesFilter\", \"values\": [\"its name\"]}. For field values use query. " +
            "Rules of each type and their values: get_reference(topic: \"filter-rules\", section: type). Not for tags (optional).")]
        FlexibleFilterRules? rules = null,
        [Description("Field to sort by, e.g. gramps_id; a leading - sorts descending, e.g. -change for latest edits first (optional).")]
        string? sort = null,
        GrampsApiClient client = null!)
    {
        try
        {
            var validTypes = new[]
            {
                "people", "families", "events", "places", "sources",
                "citations", "repositories", "notes", "media", "tags"
            };

            var type = objectType.ToLowerInvariant();
            if (!validTypes.Contains(type))
                throw McpToolErrors.ValidationError(
                    $"Invalid objectType. Must be one of: {string.Join(", ", validTypes)}");

            if (page < 1) page = 1;
            if (pagesize < 1) pagesize = 20;
            if (pagesize > 100) pagesize = 100;

            var queryParams = new List<string>
            {
                $"page={page}",
                $"pagesize={pagesize}"
            };

            if (!string.IsNullOrWhiteSpace(query) && !FilterRules.Namespaces.ContainsKey(type))
                throw McpToolErrors.ValidationError(
                    $"query is not available for {type}; it works with {string.Join(", ", FilterRules.Namespaces.Keys)}.");

            if (!string.IsNullOrEmpty(grampsId))
            {
                // Gramps Web returns the record with this ID without applying rules.
                if (rules != null || !string.IsNullOrWhiteSpace(query))
                    throw McpToolErrors.ValidationError(
                        "Pass grampsId or a filter (query, rules), not both; to test one record, add gramps_id == 'its ID' " +
                        "to query or {\"name\": \"HasIdOf\", \"values\": [\"its ID\"]} to rules.");
                queryParams.Add($"gramps_id={Uri.EscapeDataString(grampsId)}");
            }

            var filter = rules == null ? null : FilterRules.Build(rules, type);
            // The rules sent: the caller's, with the GOQL expressions of query and sourceHandle as MatchesQuery rules.
            var sentRules = filter;
            if (!string.IsNullOrWhiteSpace(query))
                sentRules = FilterRules.WithMatchesQuery(sentRules, type, query.Trim());

            // An empty page of a source's citations: whether the source itself is missing.
            Func<Task<string?>>? whenEmpty = null;
            if (type == "citations" && !string.IsNullOrEmpty(sourceHandle))
            {
                // /api/citations/ has no source_handle query parameter: filter with the MatchesQuery rule.
                var resolvedSourceHandle = await HandleResolver.ResolveToHandleAsync(sourceHandle, client, "sources");
                if (!resolvedSourceHandle.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                    throw McpToolErrors.ValidationError(
                        "sourceHandle must be a source handle or Gramps ID (letters, digits, '-' or '_').");
                whenEmpty = () => MissingSourceAsync(sourceHandle, resolvedSourceHandle, client);
                sentRules = FilterRules.WithMatchesQuery(sentRules, type, $"source_handle == '{resolvedSourceHandle}'");
            }

            if (sentRules != null)
                queryParams.Add($"rules={Uri.EscapeDataString(sentRules.Json)}");

            if (!string.IsNullOrEmpty(sort))
                queryParams.Add($"sort={Uri.EscapeDataString(sort)}");

            // Match search formatting: names, vitals, event places and citation sources come from the profile.
            if (type is "people" or "families")
                queryParams.Add(SearchFormatter.NamedProfileQuery);
            else if (type is "events" or "citations")
                queryParams.Add(SearchFormatter.ProfileQuery);

            var queryString = $"/api/{type}/?{string.Join("&", queryParams)}";
            // Rules naming an ID, tag or saved filter that does not exist match nothing, without an error.
            var emptyNote = filter == null
                ? null
                : "A Gramps ID, tag or saved filter name in the rules that the tree does not have matches nothing; check those values.";

            try
            {
                return type switch
                {
                    "people" => await SearchFormatter.FetchAndFormatObjects<GrampsPerson>(queryString, client, objectType, pagesize, emptyNote),
                    "families" => await SearchFormatter.FetchAndFormatObjects<GrampsFamily>(queryString, client, objectType, pagesize, emptyNote),
                    "events" => await SearchFormatter.FetchAndFormatObjects<GrampsEvent>(queryString, client, objectType, pagesize, emptyNote),
                    "places" => await SearchFormatter.FetchAndFormatObjects<GrampsPlace>(queryString, client, objectType, pagesize, emptyNote),
                    "sources" => await SearchFormatter.FetchAndFormatObjects<GrampsSource>(queryString, client, objectType, pagesize, emptyNote),
                    "citations" => await SearchFormatter.FetchAndFormatObjects<GrampsCitation>(queryString, client, objectType, pagesize, emptyNote, whenEmpty),
                    "repositories" => await SearchFormatter.FetchAndFormatObjects<GrampsRepository>(queryString, client, objectType, pagesize, emptyNote),
                    "notes" => await SearchFormatter.FetchAndFormatObjects<GrampsNote>(queryString, client, objectType, pagesize, emptyNote),
                    "media" => await SearchFormatter.FetchAndFormatObjects<GrampsMedia>(queryString, client, objectType, pagesize, emptyNote),
                    "tags" => await SearchFormatter.FetchAndFormatObjects<GrampsTag>(queryString, client, objectType, pagesize),
                    _ => throw new McpException("Invalid object type")
                };
            }
            catch (GrampsApiException ex) when (sentRules != null)
            {
                var explanation = await FilterRules.ExplainFailureAsync(ex, sentRules, client);
                if (explanation == null)
                    throw;
                throw new McpException(explanation, ex);
            }
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    /// <summary>
    /// The not-found message for <paramref name="sourceHandle"/> when the tree has no source with the handle it
    /// resolved to, such as a Gramps ID no source has; null when the source exists and just has no citations.
    /// </summary>
    private static async Task<string?> MissingSourceAsync(string sourceHandle, string resolvedHandle,
        GrampsApiClient client)
    {
        var source = await client.GetJsonOrNullIfNotFoundAsync(
            $"/api/sources/{Uri.EscapeDataString(resolvedHandle)}?keys=handle");
        return source is null ? NotFoundHelper.NotFoundMessage("Source", sourceHandle) : null;
    }
}
