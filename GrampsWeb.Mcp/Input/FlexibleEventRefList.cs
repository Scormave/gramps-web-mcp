using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Requests;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Input;

[JsonConverter(typeof(FlexibleEventRefListJsonConverter))]
public sealed class FlexibleEventRefList
{
    public const string DescriptionHint =
        "Event references (handles or Gramps IDs): JSON array of {ref, role}, strings \"HANDLE::Role\" (default role: Primary on a person, Family on a family), " +
        "comma/pipe/newline-separated, or a single handle or ID. " +
        "A role must be a standard Gramps role or a custom one the tree already uses; anything else is rejected with suggestions. " +
        "An object may carry \"attributes\" of this one participant's part, such as the age a register gives: " +
        "{\"ref\":\"…\",\"role\":\"Primary\",\"attributes\":[\"Age: 65\"]}, in the forms of the attributes argument; " +
        "their types are checked like attributes. " +
        "Its citation_list and note_list (citation and note handles) cite and explain this participant's part, " +
        "such as the entry that names a witness. " +
        "JSON objects accept snake_case or camelCase list fields (citation_list / citationList, note_list / noteList).";

    /// <summary>How linkMode treats the attributes, citations and notes of a link, for update tools.</summary>
    public const string UpdateHint =
        "A link given without attributes, citation_list or note_list keeps the stored ones. In replace mode each of them " +
        "a link carries replaces its stored list ([] removes it; an attribute with the same type and value keeps its " +
        "citations and notes); in add mode an event already linked takes the role given and gains the attributes, " +
        "citations and notes it lacks, and a bare handle leaves it as it is.";

    public required EventRefRequest[] Items { get; init; }

    public static implicit operator EventRefRequest[]?(FlexibleEventRefList? value) => value?.Items;
}
