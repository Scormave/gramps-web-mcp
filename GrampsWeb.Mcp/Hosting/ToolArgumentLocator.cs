using System.Reflection;
using System.Text.Json;
using GrampsWeb.Mcp.Exceptions;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Hosting;

/// <summary>
/// Names the argument a <see cref="JsonInputException"/> came from. The SDK binds each argument on its own, so the
/// exception's path starts at that argument's value (<c>$</c>, <c>$[1]</c>, <c>$[0].primaryName</c>) and does not
/// say which argument it was.
/// </summary>
internal static class ToolArgumentLocator
{
    /// <summary>
    /// The path of the error from the call's arguments, such as <c>attributes</c>, <c>attributes[1]</c> or
    /// <c>people[0].primaryName</c>: the first argument, in the order the SDK binds them, whose value fails with the
    /// same message. Null when no argument does or the tool's method cannot be found.
    /// </summary>
    public static string? Locate(McpServerTool tool, IDictionary<string, JsonElement>? arguments, JsonInputException error)
    {
        if (arguments is null || FindFunction(tool) is not { UnderlyingMethod: { } method } function)
            return null;

        foreach (var parameter in method.GetParameters())
        {
            if (parameter.Name is not { } name || !arguments.TryGetValue(name, out var value))
                continue;
            try
            {
                value.Deserialize(parameter.ParameterType, function.JsonSerializerOptions);
            }
            catch (JsonInputException ex) when (ex.Message == error.Message)
            {
                return ex.Path is { } path && path.StartsWith('$') ? name + path[1..] : name;
            }
            // Another argument's problem; the SDK reports it in its own way.
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// The function behind a tool created from a method. The SDK keeps it in an internal property of its tool class,
    /// so a later SDK may move it; the error then keeps the path without the argument name.
    /// </summary>
    private static AIFunction? FindFunction(McpServerTool tool) =>
        tool.GetType()
            .GetProperty("AIFunction", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?
            .GetValue(tool) as AIFunction;
}
