using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Models;

/// <summary>
/// One <c>media_list</c> entry from Gramps GET payloads (Gramps <c>MediaRef</c>).
/// </summary>
[JsonConverter(typeof(GrampsMediaRefJsonConverter))]
public sealed class GrampsMediaRef
{
    [JsonPropertyName("ref")]
    public string? Ref { get; set; }

    /// <summary>Non-empty <c>ref</c> after normalisation (some responses set only <c>handle</c>, copied into <see cref="Ref"/> when deserializing).</summary>
    public string? ResolvedRef => string.IsNullOrWhiteSpace(Ref) ? null : Ref.Trim();

    [JsonPropertyName("private")]
    public bool Private { get; set; }

    [JsonPropertyName("citation_list")]
    public string[]? CitationList { get; set; }

    [JsonPropertyName("note_list")]
    public string[]? NoteList { get; set; }

    /// <summary>The attributes of this link, as opposed to those of the media itself.</summary>
    [JsonPropertyName("attribute_list")]
    public GrampsAttribute[]? AttributeList { get; set; }

    /// <summary>Image region <c>[left, top, right, bottom]</c> in percent of the image size (<see cref="MediaRegion"/>).</summary>
    [JsonPropertyName("rect")]
    public int[]? Rect { get; set; }

    /// <summary>Handles from <paramref name="list"/> for display and media fetch (non-empty <c>ref</c> values only).</summary>
    public static string[]? ToHandleStrings(GrampsMediaRef[]? list)
    {
        if (list is null || list.Length == 0)
            return null;
        var hs = list
            .Select(m => m.ResolvedRef)
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r!)
            .ToArray();
        return hs.Length == 0 ? null : hs;
    }

    /// <summary>The citations of the links in <paramref name="list"/>, for naming them on a record's card.</summary>
    public static IEnumerable<string> CitationHandles(GrampsMediaRef[]? list) =>
        list?.SelectMany(link => link.CitationList ?? []) ?? [];

    /// <summary>The notes of the links in <paramref name="list"/>, for naming them on a record's card.</summary>
    public static IEnumerable<string> NoteHandles(GrampsMediaRef[]? list) =>
        list?.SelectMany(link => link.NoteList ?? []) ?? [];
}
