using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// Replaces the Gramps IDs in a tool's link fields by handles before anything is saved. Each field links one type,
/// so every value that is not shaped like a handle is looked up by Gramps ID in that type's collection, whatever its
/// format or prefix, such as I0001 or S_ABC; a value no record has as its ID stays if a record has it as its handle.
/// A field that links tags takes only handles, since tags have no Gramps ID. Handle-shaped values and <c>#key</c>
/// values stay as they are; in the citation and note lists of an object inside an argument, such as a child link,
/// an event link, a media link, a name or an attribute, a handle is looked up as well, since nothing else would show
/// that it names no record. Collect the fields, then call <see cref="ResolveAsync"/>, which reports every value it
/// could not resolve in one error.
/// </summary>
internal sealed class LinkIds
{
    private readonly List<Pending> _pending = [];

    /// <summary>A value to look up; a handle that is only checked has no <see cref="SetHandle"/>.</summary>
    private sealed record Pending(string Field, string Collection, string Id, Action<string>? SetHandle);

    /// <summary>A field holding one link: the value is replaced through <paramref name="setHandle"/>.</summary>
    public LinkIds One(string field, string? value, string collection, Action<string> setHandle)
    {
        var id = value?.Trim();
        if (id is not null && !id.StartsWith('#') && HandleResolver.MayBeGrampsId(id))
            _pending.Add(new Pending(field, collection, id, setHandle));
        return this;
    }

    /// <summary>A list of links, replaced in place.</summary>
    public LinkIds Handles(string field, string[]? values, string collection)
    {
        if (values is null)
            return this;
        for (var i = 0; i < values.Length; i++)
        {
            var index = i;
            One(field, values[i], collection, handle => values[index] = handle);
        }

        return this;
    }

    /// <summary>The citations and notes of each attribute.</summary>
    public LinkIds Attributes(string field, GrampsAttribute[]? attributes)
    {
        for (var i = 0; i < (attributes?.Length ?? 0); i++)
            CitationsAndNotes($"{field}[{i}]", attributes![i].CitationList, attributes[i].NoteList);
        return this;
    }

    /// <summary>The citations and notes of a name.</summary>
    public LinkIds Name(string field, GrampsName? name) =>
        name is null ? this : CitationsAndNotes(field, name.CitationList, name.NoteList);

    /// <summary>The citations and notes of each name.</summary>
    public LinkIds Names(string field, GrampsName[]? names)
    {
        for (var i = 0; i < (names?.Length ?? 0); i++)
            Name($"{field}[{i}]", names![i]);
        return this;
    }

    /// <summary>The citations and notes of each address.</summary>
    public LinkIds Addresses(string field, GrampsAddress[]? addresses)
    {
        for (var i = 0; i < (addresses?.Length ?? 0); i++)
            CitationsAndNotes($"{field}[{i}]", addresses![i].CitationList, addresses[i].NoteList);
        return this;
    }

    /// <summary>Events with the citations, notes and attributes of each part.</summary>
    public LinkIds EventRefs(string field, EventRefRequest[]? refs)
    {
        for (var i = 0; i < (refs?.Length ?? 0); i++)
        {
            var eventRef = refs![i];
            One(field, eventRef.Ref, "events", handle => eventRef.Ref = handle);
            CitationsAndNotes($"{field}[{i}]", eventRef.CitationList, eventRef.NoteList);
            Attributes($"{field}[{i}].attributes", eventRef.AttributeList);
        }

        return this;
    }

    /// <summary>Children with the citations and notes of each child link.</summary>
    public LinkIds ChildRefs(string field, GrampsChildRef[]? refs)
    {
        for (var i = 0; i < (refs?.Length ?? 0); i++)
        {
            var childRef = refs![i];
            One(field, childRef.Ref, "people", handle => childRef.Ref = handle);
            CitationsAndNotes($"{field}[{i}]", childRef.CitationList, childRef.NoteList);
        }

        return this;
    }

    /// <summary>Associated people with the citations and notes of each association.</summary>
    public LinkIds PersonRefs(string field, GrampsPersonRef[]? refs)
    {
        for (var i = 0; i < (refs?.Length ?? 0); i++)
        {
            var personRef = refs![i];
            One(field, personRef.Ref, "people", handle => personRef.Ref = handle);
            CitationsAndNotes($"{field}[{i}]", personRef.CitationList, personRef.NoteList);
        }

        return this;
    }

    /// <summary>Repositories with the notes of each repository link.</summary>
    public LinkIds RepositoryRefs(string field, GrampsRepositoryRef[]? refs)
    {
        for (var i = 0; i < (refs?.Length ?? 0); i++)
        {
            var repositoryRef = refs![i];
            One(field, repositoryRef.Ref, "repositories", handle => repositoryRef.Ref = handle);
            Inner($"{field}[{i}].note_list", repositoryRef.NoteList, "notes");
        }

        return this;
    }

    /// <summary>Enclosing places.</summary>
    public LinkIds PlaceRefs(string field, PlaceRefRequest[]? refs)
    {
        foreach (var placeRef in refs ?? [])
            One(field, placeRef.Ref, "places", handle => placeRef.Ref = handle);
        return this;
    }

    /// <summary>
    /// Media links with their own citations and notes and those of their attributes. With <paramref name="refs"/>
    /// false the links' targets are left alone, for links whose targets the caller resolves itself, such as attachTo.
    /// </summary>
    public LinkIds MediaLinks(string field, MediaLink[]? links, bool refs = true)
    {
        for (var i = 0; i < (links?.Length ?? 0); i++)
        {
            var index = i;
            if (refs)
                One(field, links![i].Ref, "media", handle => links[index] = links[index] with { Ref = handle });
            CitationsAndNotes($"{field}[{i}]", links![i].Citations, links[i].Notes);
            Attributes($"{field}[{i}].attributes", links[i].Attributes);
        }

        return this;
    }

    private LinkIds CitationsAndNotes(string field, string[]? citations, string[]? notes) =>
        Inner($"{field}.citation_list", citations, "citations").Inner($"{field}.note_list", notes, "notes");

    /// <summary>
    /// A list of links in an object inside an argument, replaced in place like <see cref="Handles"/>; a handle in it
    /// must be the handle of a record of <paramref name="collection"/> too.
    /// </summary>
    private LinkIds Inner(string field, string[]? values, string collection)
    {
        Handles(field, values, collection);
        foreach (var value in values ?? [])
        {
            var handle = value?.Trim();
            if (!string.IsNullOrEmpty(handle) && !handle.StartsWith('#') && !HandleResolver.MayBeGrampsId(handle))
                _pending.Add(new Pending(field, collection, handle, null));
        }

        return this;
    }

    /// <summary>
    /// Looks up every collected value in the collection of its field and puts the handles in place. A value in the
    /// default ID format must be a Gramps ID; any other value may also be the handle of a record of that type. Throws
    /// one validation error naming each field and value that has no record, ending with <paramref name="nothingDone"/>.
    /// </summary>
    public async Task ResolveAsync(GrampsApiClient client, string nothingDone = "Nothing was saved.")
    {
        if (_pending.Count == 0)
            return;

        var found = new Dictionary<(string Collection, string Id), string?>();
        var problems = new List<string>();
        var missingHandle = false;
        foreach (var pending in _pending)
        {
            var key = (pending.Collection, pending.Id);
            if (!found.TryGetValue(key, out var handle))
            {
                handle = await FindAsync(pending.Id, pending.Collection, client);
                found[key] = handle;
                if (handle is null)
                {
                    problems.Add(Problem(pending));
                    missingHandle |= pending.SetHandle is null;
                }
            }

            if (handle is not null)
                pending.SetHandle?.Invoke(handle);
        }

        if (problems.Count > 0)
        {
            var hint = missingHandle ? " " + MissingHandleHint : "";
            throw McpToolErrors.ValidationError($"Error: {string.Join(" ", problems)}{hint} {nothingDone}");
        }
    }

    /// <summary>
    /// Follows a handle in an inner list that names no record. Such a handle may come from a stored link to a record
    /// deleted outside Gramps Web, which removes the links to a record it deletes; the stored handle does not stop
    /// other changes, since only the values a call sends are looked up.
    /// </summary>
    internal const string MissingHandleHint =
        "Check each handle; one whose record was deleted can be left out, and a link that still names it keeps it " +
        "until linkMode \"replace\" sends that list without it, or [].";

    /// <summary>
    /// The handle of the record of <paramref name="collection"/> with this Gramps ID, or, for a value outside the
    /// default ID format, the value itself when it is the handle of such a record; null when neither. A value shaped
    /// like a handle is looked up only as a handle.
    /// </summary>
    private static async Task<string?> FindAsync(string id, string collection, GrampsApiClient client)
    {
        if (HandleResolver.MayBeGrampsId(id) && await HandleResolver.FindHandleAsync(id, collection, client) is { } handle)
            return handle;
        if (HandleResolver.LooksLikeGrampsId(id))
            return null;

        var record = await client.GetJsonOrNullIfNotFoundAsync(
            $"/api/{collection}/{Uri.EscapeDataString(id)}?keys=handle");
        return record is null ? null : id;
    }

    private static string Problem(Pending pending)
    {
        if (pending.Collection == "tags")
            return $"{pending.Field}: {pending.Id} is not a tag handle; tags have no Gramps ID, so give the tag's handle " +
                   "from list_records(objectType: \"tags\").";

        var noun = Noun(pending.Collection);
        var prefixType = HandleResolver.LooksLikeGrampsId(pending.Id)
            ? HandleResolver.PrefixToObjectType(pending.Id[0])
            : null;
        var hint = prefixType is not null && prefixType != pending.Collection
            ? $" {pending.Id[0]} is the prefix of {prefixType}, and {pending.Field} links {pending.Collection}."
            : "";
        return $"{pending.Field}: there is no {noun} {pending.Id}.{hint}";
    }

    private static string Noun(string collection) => collection switch
    {
        "people" => "person",
        "families" => "family",
        "events" => "event",
        "places" => "place",
        "sources" => "source",
        "citations" => "citation",
        "repositories" => "repository",
        "notes" => "note",
        "media" => "media object",
        _ => collection,
    };
}
