using System.ComponentModel;
using System.Text.Json.Serialization;

namespace GrampsWeb.Mcp.Input;

/// <summary>
/// A correction the user made in the change card of create_records: the new value of one field of one record,
/// such as a given name, before the records are saved.
/// </summary>
public sealed class CardEdit
{
    [JsonPropertyName("record")]
    [Description("The record's index in the card, as the user's message gives it.")]
    public int Record { get; init; }

    [JsonPropertyName("field")]
    [Description("The field, as the user's message gives it, such as firstName or surnames.0.")]
    public string Field { get; init; } = "";

    [JsonPropertyName("value")]
    [Description("The new value, exactly as the user's message gives it.")]
    public string Value { get; init; } = "";
}
