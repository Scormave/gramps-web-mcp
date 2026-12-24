using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// The stored JSON of one Gramps object, changed only where an update tool received an argument.
/// Gramps Web replaces the whole object on PUT, so the body starts from the raw GET payload rather than
/// from a typed model: fields the models do not carry (attribute citations, styled note text, LDS ordinances,
/// fields added by newer Gramps versions, …) are sent back unchanged.
/// </summary>
internal sealed class GrampsObjectPatch
{
    /// <summary>Keys GET adds only when asked for them; they are not part of the stored object.</summary>
    private static readonly string[] ResponseOnlyKeys = ["extended", "profile", "backlinks", "formatted"];

    private readonly string _path;
    private readonly GrampsJsonResponse _original;

    private GrampsObjectPatch(string path, GrampsJsonResponse original, JsonObject root)
    {
        _path = path;
        _original = original;
        Root = root;
    }

    /// <summary>The object body that <see cref="SaveAsync"/> sends.</summary>
    public JsonObject Root { get; }

    public string? Handle => StringValue(Root["handle"]);

    public string? GrampsId => StringValue(Root["gramps_id"]);

    /// <summary>GETs the object at <paramref name="path"/>; <c>null</c> when Gramps answers 404.</summary>
    public static async Task<GrampsObjectPatch?> LoadAsync(GrampsApiClient client, string path)
    {
        GrampsJsonResponse original;
        try
        {
            original = await client.GetObjectForUpdateAsync(path);
        }
        catch (GrampsApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        var node = JsonNode.Parse(original.Body);
        if (node is not JsonObject root)
            throw new GrampsApiException(HttpStatusCode.BadGateway,
                $"Gramps returned {node?.GetValueKind() ?? JsonValueKind.Null} instead of an object for {path}; nothing was changed.");

        foreach (var key in ResponseOnlyKeys)
            root.Remove(key);
        return new GrampsObjectPatch(path, original, root);
    }

    /// <summary>
    /// PUTs the patched object back to the path it was loaded from. Returns the record as Gramps stored it before
    /// and after, or null when the answer does not say.
    /// </summary>
    public async Task<RecordChange?> SaveAsync(GrampsApiClient client) =>
        GrampsMutationParser.ExtractChange(await client.PutMutationAsync(_path, Root, _original), Handle);

    /// <summary>Sets <paramref name="key"/> when <paramref name="value"/> is not null; null keeps the stored value.</summary>
    public void Set<T>(string key, T? value)
    {
        if (value is not null)
            Root[key] = ToNode(value);
    }

    /// <summary>Sets <paramref name="key"/>, or removes it when <paramref name="value"/> is null.</summary>
    public void SetOrRemove<T>(string key, T? value)
    {
        if (value is null)
            Root.Remove(key);
        else
            Root[key] = ToNode(value);
    }

    /// <summary>
    /// Applies a supplied link list to the stored one (see <see cref="LinkUpdates"/>). replace sets the list in the
    /// order given, laying each supplied link over the stored link to the same handle (see <see cref="Overlay"/>);
    /// add updates or appends links (see <see cref="Add"/>); remove drops every stored link to a supplied handle.
    /// A link marked in <paramref name="bare"/> was given as a handle alone, so it takes defaults only as a new link
    /// and leaves a stored one as it is.
    /// </summary>
    public void ApplyLinks(string key, IEnumerable<JsonNode?>? supplied, string mode, IReadOnlyList<bool>? bare = null)
    {
        if (supplied is null)
            return;
        LinkUpdates.Validate(mode);
        var stored = (Root[key] as JsonArray)?.ToArray() ?? [];
        var links = supplied.ToArray();
        if (mode != "replace")
        {
            if (links.Any(link => LinkKey(link) is not { Length: > 0 }))
                throw McpToolErrors.ValidationError("Each link must have a non-empty handle/ref.");
            if (links.Length == 0)
                return;
        }

        var result = mode switch
        {
            "replace" => Overlay(stored, links, bare),
            "remove" => Remove(stored, links),
            _ => Add(stored, links, bare)
        };
        Root[key] = new JsonArray(result.Select(node => node?.DeepClone()).ToArray());
    }

    /// <summary>The stored links whose handle no supplied link names.</summary>
    private static JsonNode?[] Remove(JsonNode?[] stored, JsonNode?[] supplied)
    {
        var handles = supplied.Select(LinkKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return stored.Where(node => LinkKey(node) is not { } handle || !handles.Contains(handle)).ToArray();
    }

    /// <summary>
    /// linkMode add. A supplied link to a handle that is not stored is appended, once. A supplied link to a stored
    /// handle updates that stored link with the fields it sends (see <see cref="UpdateLink"/>) and leaves the rest,
    /// so a bare handle changes nothing. A link with a role goes to the stored link with the same role first, so
    /// repeating a call changes nothing, and otherwise to the first stored link to the handle that the call has not
    /// updated yet; a repeated link with no such stored link left is ignored.
    /// </summary>
    private static JsonNode?[] Add(JsonNode?[] stored, JsonNode?[] supplied, IReadOnlyList<bool>? bare)
    {
        var used = new bool[stored.Length];
        var targets = new int[supplied.Length];
        Array.Fill(targets, -1);
        for (var i = 0; i < supplied.Length; i++)
        {
            if (supplied[i] is not JsonObject link || TypeString(link["role"]) is not { Length: > 0 } role)
                continue;
            var handle = LinkKey(link);
            for (var j = 0; j < stored.Length && targets[i] < 0; j++)
            {
                if (!used[j] && LinkKey(stored[j]) == handle && stored[j] is JsonObject o && TypeString(o["role"]) == role)
                {
                    used[j] = true;
                    targets[i] = j;
                }
            }
        }

        for (var i = 0; i < supplied.Length; i++)
        {
            if (targets[i] >= 0)
                continue;
            targets[i] = FindUnused(stored, used, LinkKey(supplied[i])!, LinkKey);
            if (targets[i] >= 0)
                used[targets[i]] = true;
        }

        var result = stored.Select(node => node?.DeepClone()).ToList();
        var linked = stored.Select(LinkKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < supplied.Length; i++)
        {
            if (targets[i] < 0)
            {
                if (linked.Add(LinkKey(supplied[i])!))
                    result.Add(supplied[i]);
            }
            else if (bare?[i] != true && supplied[i] is JsonObject patch && result[targets[i]] is JsonObject link)
                UpdateLink(link, patch);
        }

        return result.ToArray();
    }

    /// <summary>
    /// Lays the fields a supplied link sends over a stored link: a single value, such as a role, a child's relation,
    /// a call number or a date, replaces the stored one, and a list, such as attributes, citations or notes, gains
    /// the entries the stored link lacks (attributes by type and value).
    /// </summary>
    private static void UpdateLink(JsonObject link, JsonObject patch)
    {
        foreach (var (name, value) in patch)
        {
            if (name is "ref" or "_class")
                continue;
            if (name == "attribute_list")
                AddAttributes(link, value as JsonArray);
            else if (value is JsonArray items)
                AddMissing(link, name, items);
            else
                link[name] = value?.DeepClone();
        }
    }

    /// <summary>
    /// Appends to the list <paramref name="name"/> of <paramref name="link"/> the items it does not have yet; true
    /// when it appended any.
    /// </summary>
    private static bool AddMissing(JsonObject link, string name, JsonArray items)
    {
        if (items.Count == 0)
            return false;
        if (link[name] is not JsonArray existing)
        {
            existing = new JsonArray();
            link[name] = existing;
        }

        var changed = false;
        foreach (var item in items)
        {
            if (!existing.Any(stored => JsonNode.DeepEquals(stored, item)))
            {
                existing.Add(item?.DeepClone());
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Appends to <paramref name="link"/> the attributes whose type and value it does not have yet.</summary>
    private static bool AddAttributes(JsonObject link, JsonArray? attributes)
    {
        if (attributes is not { Count: > 0 })
            return false;
        if (link["attribute_list"] is not JsonArray existing)
        {
            existing = new JsonArray();
            link["attribute_list"] = existing;
        }

        var keys = existing.Select(StoredAttributeKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var changed = false;
        foreach (var attribute in attributes)
        {
            if (StoredAttributeKey(attribute) is { } key && keys.Add(key))
            {
                existing.Add(attribute!.DeepClone());
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Applies a list of plain handles, e.g. <c>note_list</c> or <c>tag_list</c>.</summary>
    public void ApplyHandles(string key, string[]? handles, string mode) =>
        ApplyLinks(key, handles?.Select(h => (JsonNode?)JsonValue.Create(h)), mode);

    /// <summary>
    /// Applies media links to <c>media_list</c>, whose entries are <c>MediaRef</c> objects. A link with a region
    /// sets the stored <c>rect</c> (the whole image clears it); a link without one keeps the stored region.
    /// In add mode a media already shown keeps its link and takes the region and the missing attributes, citations and
    /// notes given; a region for a media whose links all took one already adds another link, so one image can show
    /// several regions.
    /// </summary>
    public void ApplyMediaLinks(MediaLink[]? links, string mode, string argument = "mediaHandles")
    {
        if (links is null)
            return;
        LinkUpdates.Validate(mode);
        FlexibleMediaLinkList.EnsureValid(links, argument);
        if (mode != "add")
        {
            ApplyLinks("media_list", links.Select(link => (JsonNode?)MediaRefNode(link)), mode);
            return;
        }

        if (links.Any(link => string.IsNullOrWhiteSpace(link.Ref)))
            throw McpToolErrors.ValidationError("Each link must have a non-empty handle/ref.");
        var list = Root["media_list"] as JsonArray ?? new JsonArray();
        var stored = list.ToArray();
        var used = new bool[stored.Length];
        var shown = stored.Select(LinkKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var changed = false;

        // Links that already show their region keep it, so repeating a call changes nothing.
        var showing = new Dictionary<MediaLink, int>(ReferenceEqualityComparer.Instance);
        foreach (var link in links.Where(link => link.Region is not null))
        {
            var region = link.Region!.IsWholeImage ? null : link.Region;
            var index = Enumerable.Range(0, stored.Length).FirstOrDefault(i => !used[i] && LinkKey(stored[i]) == link.Ref.Trim()
                && stored[i] is JsonObject o && MediaRegion.FromStored(IntArray(o["rect"])) == region, -1);
            if (index >= 0)
            {
                used[index] = true;
                showing[link] = index;
            }
        }

        foreach (var link in links)
        {
            var handle = link.Ref.Trim();
            if (link.Region is null)
            {
                if (shown.Add(handle))
                {
                    list.Add(MediaRefNode(link));
                    changed = true;
                }
                else if (list.OfType<JsonObject>().FirstOrDefault(o => LinkKey(o) == handle) is { } existing)
                    changed |= AddDetails(existing, link);
                continue;
            }

            if (showing.TryGetValue(link, out var shownAt))
            {
                if (stored[shownAt] is JsonObject same)
                    changed |= AddDetails(same, link);
                continue;
            }

            var index = FindUnused(stored, used, handle, LinkKey);
            if (index >= 0 && stored[index] is JsonObject match)
            {
                used[index] = true;
                match["rect"] = RectNode(link.Region);
                AddDetails(match, link);
                changed = true;
                continue;
            }

            shown.Add(handle);
            list.Add(MediaRefNode(link));
            changed = true;
        }

        if (changed && list.Parent is null)
            Root["media_list"] = list;
    }

    /// <summary>
    /// A new <c>MediaRef</c>, or the fields a replace lays over a stored one: each list given, an empty one included,
    /// replaces the stored list, and a list left out keeps it.
    /// </summary>
    private static JsonObject MediaRefNode(MediaLink link)
    {
        var node = new JsonObject { ["_class"] = "MediaRef", ["ref"] = link.Ref.Trim() };
        if (link.Region is not null)
            node["rect"] = RectNode(link.Region);
        if (AttributesNode(link) is { } attributes)
            node["attribute_list"] = attributes;
        if (HandlesNode(link.Citations) is { } citations)
            node["citation_list"] = citations;
        if (HandlesNode(link.Notes) is { } notes)
            node["note_list"] = notes;
        return node;
    }

    /// <summary>Adds to a stored media link the attributes, citations and notes of <paramref name="link"/> it lacks.</summary>
    private static bool AddDetails(JsonObject stored, MediaLink link)
    {
        var changed = AddAttributes(stored, AttributesNode(link));
        if (HandlesNode(link.Citations) is { } citations)
            changed |= AddMissing(stored, "citation_list", citations);
        if (HandlesNode(link.Notes) is { } notes)
            changed |= AddMissing(stored, "note_list", notes);
        return changed;
    }

    private static JsonArray? AttributesNode(MediaLink link) =>
        link.Attributes is null ? null : GrampsAttributeJson.ToNode(link.Attributes);

    private static JsonArray? HandlesNode(string[]? handles) =>
        handles is null ? null : new JsonArray(handles.Select(handle => (JsonNode?)handle).ToArray());

    /// <summary>The stored <c>rect</c>: the region's edges, or null for the whole image, as Gramps stores a link without one.</summary>
    private static JsonNode? RectNode(MediaRegion region) =>
        region.IsWholeImage ? null : new JsonArray(region.ToArray().Select(edge => (JsonNode?)edge).ToArray());

    private static int[]? IntArray(JsonNode? node) =>
        node is JsonArray array && array.All(item => item is JsonValue value && value.TryGetValue<int>(out _))
            ? array.Select(item => item!.GetValue<int>()).ToArray()
            : null;

    /// <summary>
    /// Applies typed references, written by their converters (which leave out empty fields). <paramref name="isBare"/>
    /// tells the references given as a handle alone, whose defaults (a role, a child's relation) apply only to a new link.
    /// </summary>
    public void ApplyRefs<T>(string key, T[]? refs, string mode, Func<T, bool>? isBare = null) =>
        ApplyLinks(key, refs?.Select(r => ToNode(r)), mode, isBare is null ? null : refs?.Select(isBare).ToArray());

    /// <summary>
    /// Replaces <c>attribute_list</c> with the supplied attributes. An attribute whose type and value match a
    /// stored one keeps that entry, with its citations, notes and privacy, unless the caller sent new ones.
    /// Source and citation tools check <see cref="Requests.GrampsRequestMapping.SourceAttributeError"/> first, since their
    /// attributes have no citations or notes.
    /// </summary>
    public void ReplaceAttributes(GrampsAttribute[]? supplied)
    {
        if (supplied is null)
            return;
        var stored = (Root["attribute_list"] as JsonArray)?.ToArray() ?? [];
        Root["attribute_list"] = MergeAttributes(stored, GrampsAttributeJson.ToNode(supplied));
    }

    /// <summary>
    /// The supplied attributes, each laid over the stored one with the same type and value, so that one keeps its
    /// citations, notes and privacy unless the supplied attribute has its own (<see cref="GrampsAttributeJson"/> leaves
    /// unset ones out). Several stored attributes with the same type and value are matched in order.
    /// </summary>
    private static JsonArray MergeAttributes(JsonNode?[] stored, JsonArray supplied)
    {
        var used = new bool[stored.Length];
        var result = new JsonArray();
        foreach (var attribute in supplied)
        {
            var index = StoredAttributeKey(attribute) is { } key ? FindUnused(stored, used, key, StoredAttributeKey) : -1;
            if (index < 0 || stored[index] is not JsonObject match)
            {
                result.Add(attribute?.DeepClone());
                continue;
            }

            used[index] = true;
            var merged = (JsonObject)match.DeepClone();
            foreach (var (name, value) in (JsonObject)attribute!)
            {
                if (name is not ("type" or "value"))
                    merged[name] = value?.DeepClone();
            }

            result.Add(merged);
        }

        return result;
    }

    /// <summary>
    /// Sets <c>primary_name</c> to the supplied name. The stored name keeps its citations and notes unless the
    /// supplied one sends its own; an empty list removes them.
    /// </summary>
    public void SetPrimaryName(GrampsNameRequest? supplied)
    {
        if (supplied is null)
            return;
        var name = (JsonObject)ToNode(supplied)!;
        Root["primary_name"] = Root["primary_name"] is JsonObject stored ? KeepCitationsAndNotes(stored, name) : name;
    }

    /// <summary>
    /// Replaces <c>alternate_names</c> with the supplied names. A name with the type, given name and surnames of a
    /// stored one keeps that one's citations and notes unless it sends its own; an empty list removes them. Several
    /// stored names alike are matched in order.
    /// </summary>
    public void ReplaceAlternateNames(GrampsNameRequest[]? supplied)
    {
        if (supplied is null)
            return;
        var stored = (Root["alternate_names"] as JsonArray)?.ToArray() ?? [];
        var used = new bool[stored.Length];
        var result = new JsonArray();
        foreach (var name in supplied.Select(n => (JsonObject)ToNode(n)!))
        {
            var index = FindUnused(stored, used, NameKey(name)!, NameKey);
            if (index >= 0 && stored[index] is JsonObject match)
            {
                used[index] = true;
                result.Add(KeepCitationsAndNotes(match, name));
            }
            else
            {
                result.Add(name);
            }
        }

        Root["alternate_names"] = result;
    }

    private static JsonObject KeepCitationsAndNotes(JsonObject stored, JsonObject supplied)
    {
        foreach (var list in (string[])["citation_list", "note_list"])
        {
            if (!supplied.ContainsKey(list) && stored[list] is JsonArray kept)
                supplied[list] = kept.DeepClone();
        }

        return supplied;
    }

    /// <summary>
    /// A name's type (Birth Name when unset, as Gramps stores it), given name and surnames with their prefixes and
    /// connectors; title, call name, nicknames, suffix and date may change without breaking the match.
    /// </summary>
    private static string? NameKey(JsonNode? node)
    {
        if (node is not JsonObject name)
            return null;
        var type = TypeString(name["type"])?.Trim() is { Length: > 0 } t ? t : "Birth Name";
        var surnames = (name["surname_list"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => $"{Text(s["prefix"])}\u0001{Text(s["surname"])}\u0001{Text(s["connector"])}");
        return string.Join('\0', [type, Text(name["first_name"]), .. surnames]);

        static string Text(JsonNode? value) => StringValue(value)?.Trim() ?? "";
    }

    /// <summary>The nested object at <paramref name="key"/>, created when missing or not an object.</summary>
    public JsonObject Object(string key)
    {
        if (Root[key] is JsonObject existing)
            return existing;
        var created = new JsonObject();
        Root[key] = created;
        return created;
    }

    /// <summary>The label of a Gramps type: a plain string, or the <c>string</c> of a type object.</summary>
    public static string? TypeString(JsonNode? node) => node switch
    {
        JsonObject o => StringValue(o["string"]),
        _ => StringValue(node)
    };

    public static string? StringValue(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, GrampsJson.UpdateOptions);

    /// <summary>The handle of a link entry: a handle string, or the <c>ref</c> of a reference object.</summary>
    private static string? LinkKey(JsonNode? node) => node switch
    {
        JsonObject o => StringValue(o["ref"])?.Trim(),
        _ => StringValue(node)?.Trim()
    };

    private static string AttributeKey(string? type, string? value) => $"{type?.Trim()}\0{value}";

    private static string? StoredAttributeKey(JsonNode? node) =>
        node is JsonObject o ? AttributeKey(TypeString(o["type"]), StringValue(o["value"])) : null;

    /// <summary>
    /// linkMode replace: the supplied links in their order, each laid over the stored link to the same handle, so
    /// metadata the caller did not send (privacy, citations, notes, crop rectangle, …) stays; several references to
    /// the same handle are matched in order, link attributes by type and value (see <see cref="ReplaceAttributes"/>),
    /// and a bare link keeps the stored one as it is.
    /// </summary>
    private static JsonNode?[] Overlay(JsonNode?[] stored, JsonNode?[] supplied, IReadOnlyList<bool>? bare)
    {
        var used = new bool[stored.Length];
        var result = new JsonNode?[supplied.Length];
        for (var i = 0; i < supplied.Length; i++)
        {
            result[i] = supplied[i];
            if (supplied[i] is not JsonObject patch || LinkKey(patch) is not { Length: > 0 } handle)
                continue;
            var index = FindUnused(stored, used, handle, LinkKey);
            if (index < 0 || stored[index] is not JsonObject match)
                continue;

            used[index] = true;
            var merged = (JsonObject)match.DeepClone();
            result[i] = merged;
            if (bare?[i] == true)
                continue;
            foreach (var (name, value) in patch)
            {
                merged[name] = name == "attribute_list" && value is JsonArray attributes && match[name] is JsonArray storedAttributes
                    ? MergeAttributes(storedAttributes.ToArray(), attributes)
                    : value?.DeepClone();
            }
        }

        return result;
    }

    private static int FindUnused(JsonNode?[] stored, bool[] used, string key, Func<JsonNode?, string?> keyOf)
    {
        for (var i = 0; i < stored.Length; i++)
            if (!used[i] && string.Equals(keyOf(stored[i]), key, StringComparison.Ordinal))
                return i;
        return -1;
    }
}
