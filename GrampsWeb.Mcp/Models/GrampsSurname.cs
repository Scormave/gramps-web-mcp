using System.Text.Json.Serialization;
using GrampsWeb.Mcp.Serialization;

namespace GrampsWeb.Mcp.Models;

/// <summary>
/// Represents a surname within a Name object, supporting multiple surnames per person.
/// </summary>
public class GrampsSurname
{
    [JsonPropertyName("surname")]
    public string? Surname { get; set; }

    [JsonPropertyName("prefix")]
    public string? Prefix { get; set; }

    [JsonPropertyName("connector")]
    public string? Connector { get; set; }

    /// <summary>Gramps surname origin type (JSON key <c>origintype</c>). May arrive as string or wire type object.</summary>
    [JsonPropertyName("origintype")]
    [JsonConverter(typeof(GrampsWireTypeStringConverter))]
    public string? OriginType { get; set; }

    [JsonPropertyName("primary")]
    public bool Primary { get; set; } = true;

    /// <summary>Whether an origin is a patronymic or matronymic, by name or Gramps' number (5, 6).</summary>
    internal static bool IsParentName(string? originType, bool patronymicOnly = false) =>
        originType?.Trim() is { } origin
        && (origin.Equals("Patronymic", StringComparison.OrdinalIgnoreCase) || origin == "5"
            || !patronymicOnly && (origin.Equals("Matronymic", StringComparison.OrdinalIgnoreCase) || origin == "6"));
}
