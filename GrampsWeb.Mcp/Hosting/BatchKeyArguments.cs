using System.Runtime.InteropServices;
using System.Text.Json;
using GrampsWeb.Mcp.Input;
using ModelContextProtocol;

namespace GrampsWeb.Mcp.Hosting;

internal static class BatchKeyArguments
{
    /// <summary>Reject batch-local keys in incoming record references before a tool can change the tree.</summary>
    public static void Validate(string toolName, IDictionary<string, JsonElement>? arguments)
    {
        if (toolName == "create_records" || arguments is null)
            return;

        foreach (var (name, input) in arguments)
        {
            var type = ReferenceArgumentType(toolName, name);
            // A key can also arrive as a Unicode escape, including inside a string containing JSON.
            if (type is null || !JsonMarshal.GetRawUtf8Value(input).ContainsAny((byte)'#', (byte)'\\'))
                continue;

            // Use the argument's own converter for aliases, delimited handles and embedded JSON.
            var value = type == typeof(string) ? input : JsonSerializer.SerializeToElement(
                input.Deserialize(type, McpJsonUtilities.DefaultOptions), type, McpJsonUtilities.DefaultOptions);
            CheckValue(value, name, isReference: true);
        }
    }

    private static Type? ReferenceArgumentType(string toolName, string name) => name switch
    {
        "handle" or "handle1" or "handle2" or "identifier" or "person" => typeof(string),
        _ when name.EndsWith("Handle", StringComparison.Ordinal) => typeof(string),
        "eventRefs" => typeof(FlexibleEventRefList),
        "childRefs" => typeof(FlexibleChildRefList),
        "enclosedBy" => typeof(FlexiblePlaceRefList),
        "personAssociations" => typeof(FlexiblePersonRefList),
        "repositoryHandles" => typeof(FlexibleRepositoryRefList),
        "mediaHandles" or "attachTo" => typeof(FlexibleMediaLinkList),
        "notDuplicateOf" => typeof(FlexibleHandleList),
        _ when name.EndsWith("Handles", StringComparison.Ordinal) => typeof(FlexibleHandleList),
        "attributes" => typeof(FlexibleAttributeList),
        "addresses" => typeof(FlexibleAddressList),
        "primaryName" => typeof(FlexibleGrampsName),
        "alternateNames" when toolName is "create_person" or "update_person" => typeof(FlexibleAlternateNameList),
        _ => null
    };

    private static void CheckValue(JsonElement value, string path, bool isReference)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String when isReference:
                var text = value.GetString()!.Trim();
                if (text.StartsWith('#'))
                    throw new McpException($"{path} contains \"{text}\". A #key can only refer to a record in the same create_records call. Give the existing record's handle here.");
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in value.EnumerateArray())
                    CheckValue(item, $"{path}[{index++}]", isReference);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                {
                    var link = property.Name is "ref" or "note_list" or "citation_list" or "tag_list";
                    CheckValue(property.Value, $"{path}.{property.Name}", link);
                }
                break;
        }
    }
}
