using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Input;

[JsonConverter(typeof(FlexibleChildRefListJsonConverter))]
public sealed class FlexibleChildRefList
{
    public const string DescriptionHint =
        "Child references (handles, not Gramps IDs): JSON array of {ref, frel, mrel}, strings \"HANDLE::RelType\" " +
        "(sets both frel and mrel; default: Birth), comma/pipe/newline-separated, or a single handle. " +
        "A relation must be a standard Gramps one (Birth, Adopted, Stepchild, Sponsored, Foster, Unknown, None) " +
        "or a custom one the tree already uses. " +
        "An object's citation_list and note_list (citation and note handles) cite and explain the child's link " +
        "to the family, such as the record of an adoption. " +
        "JSON objects accept snake_case (frel, mrel, citation_list, note_list) or camelCase " +
        "(fatherRel, motherRel, citationList, noteList); a child's link has no tags.";

    public required GrampsChildRef[] Items { get; init; }

    public static implicit operator GrampsChildRef[]?(FlexibleChildRefList? value) => value?.Items;
}
