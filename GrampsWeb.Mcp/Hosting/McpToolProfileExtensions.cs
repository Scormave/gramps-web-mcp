using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Hosting;

/// <summary>
/// Configures the MCP tool catalog for the server's enabled capabilities.
/// </summary>
internal static class McpToolProfileExtensions
{
    /// <summary>
    /// Tool metadata that makes clients which honour it, such as Claude Code, ask the user on every call.
    /// delete_records, merge_records and undo_change carry it by attribute.
    /// </summary>
    internal const string RequiresUserInteractionMeta = "anthropic/requiresUserInteraction";

    /// <summary>
    /// Registers every tool while publishing only tools enabled by the current configuration and client.
    /// Tools remain registered for compatibility, so direct calls to a hidden write, media-byte or
    /// upload tool still return its normal safety or configuration error. Also registers the MCP Apps
    /// change card (<see cref="McpApps"/>). Call arguments are checked
    /// against each tool's input schema by <see cref="ToolArgumentValidator"/>.
    /// With <c>GRAMPS_REQUIRE_USER_INTERACTION=false</c> the tools are published without
    /// <see cref="RequiresUserInteractionMeta"/>.
    /// </summary>
    public static IMcpServerBuilder WithGrampsToolProfile(
        this IMcpServerBuilder builder,
        GrampsConfig config)
    {
        builder.WithToolsFromAssembly();
        if (!config.RequireUserInteraction)
        {
            // Runs once, when the server options are built, so no tools/list reply carries the metadata.
            builder.Services.PostConfigure<McpServerOptions>(options =>
            {
                if (options.ToolCollection is not { } tools)
                    return;
                foreach (var tool in tools)
                {
                    if (tool.ProtocolTool.Meta is { } meta && meta.Remove(RequiresUserInteractionMeta) && meta.Count == 0)
                        tool.ProtocolTool.Meta = null;
                }
            });
        }
        builder.WithRequestFilters(filters => filters.AddCallToolFilter(next =>
            async (request, cancellationToken) =>
            {
                if (request.MatchedPrimitive is not McpServerTool tool)
                    return await next(request, cancellationToken);
                var schema = tool.ProtocolTool.InputSchema;
                var arguments = request.Params?.Arguments;
                if (ToolArgumentValidator.CheckNames(schema, arguments) is { } nameError)
                    throw new McpException(nameError);
                if (ToolArgumentValidator.CheckSomethingToUpdate(tool.ProtocolTool.Name, schema, arguments) is { } updateError)
                    throw new McpException(updateError);
                if (ToolArgumentValidator.NumbersAsText(schema, arguments) is { } converted)
                    request.Params!.Arguments = arguments = converted;
                try
                {
                    BatchKeyArguments.Validate(tool.ProtocolTool.Name, arguments);
                    return await next(request, cancellationToken);
                }
                // An argument converter that knows what is wrong, such as an unknown field in a name object.
                catch (JsonInputException ex)
                {
                    var at = ToolArgumentLocator.Locate(tool, arguments, ex) ?? (ex.Path is null or "$" ? null : ex.Path);
                    throw new McpException(at is null ? ex.Message : $"{ex.Message} At {at}.");
                }
                // The server is too old for this version; tools that catch only API errors would let the SDK
                // hide why.
                catch (UnsupportedGrampsServerException ex)
                {
                    throw new McpException(ex.Message);
                }
                // The SDK hides the message of a value it cannot convert; name the argument instead.
                catch (JsonException) when (ToolArgumentValidator.FindTypeMismatch(schema, arguments) is { } typeError)
                {
                    throw new McpException(typeError);
                }
            }));
        builder.WithRequestFilters(filters => filters.AddCallToolFilter(next =>
            async (request, cancellationToken) =>
            {
                using var scope = request.MatchedPrimitive is McpServerTool tool
                    && tool.ProtocolTool.Annotations?.ReadOnlyHint == true
                        ? GrampsReadScope.Begin() : null;
                return await next(request, cancellationToken);
            }));

        builder.WithRequestFilters(filters => filters.AddListToolsFilter(next =>
            (request, cancellationToken) => FilterAvailableToolsAsync(next, request, cancellationToken, config)));

        // The change card: read by MCP Apps hosts, left out of resources/list, which is for the assistant.
        builder.WithResources([ChangeCard(config.CardLanguage)]);
        builder.WithRequestFilters(filters => filters.AddListResourcesFilter(next =>
            async (request, cancellationToken) =>
            {
                var result = await next(request, cancellationToken);
                result.Resources = result.Resources.Where(r => !IsAppResource(r.Uri)).ToList();
                return result;
            }));

        return builder;
    }

    /// <summary>
    /// The tools published to a client: read-only tools only in read-only mode, get_media_image only with media
    /// access, upload_media only with an upload source, and confirm_change only when the client shows MCP Apps
    /// cards (<paramref name="cards"/>), to which the tools of <see cref="McpApps.CardTools"/> name the card.
    /// </summary>
    internal static ListToolsResult KeepAvailableTools(ListToolsResult result, GrampsConfig config, bool cards = false)
    {
        result.Tools = result.Tools
            .Where(tool => (!config.ReadOnly || tool.Annotations?.ReadOnlyHint == true)
                           && (config.MediaResourcesEnabled || !IsMediaByteTool(tool))
                           && (config.MediaUploadEnabled || !IsMediaUploadTool(tool))
                           && (cards || tool.Name != McpApps.ConfirmTool))
            .Select(tool => WithAvailableUploadSources(tool, config))
            .Select(tool => cards ? McpApps.WithCard(tool, RequiresUserInteractionMeta, config.CardLanguage) : tool)
            .ToList();
        return result;
    }

    internal static bool IsAppResource(string? uri) =>
        uri?.StartsWith("ui://", StringComparison.OrdinalIgnoreCase) == true;

    internal static McpServerResource ChangeCard(string? language)
    {
        var card = McpApps.ChangeCard(language);
        return McpServerResource.Create(
            () => new TextResourceContents
            {
                Uri = card.Uri,
                MimeType = McpApps.MimeType,
                Text = card.Html
            },
            new McpServerResourceCreateOptions
            {
                Name = "change_card",
                Title = "Change Card",
                Description = "The card MCP Apps hosts show for create_records, delete_records, merge_records and " +
                              "undo_change, where the user confirms or cancels the change; for create_records the " +
                              "user may also untick records and correct names and texts first.",
                UriTemplate = card.Uri,
                MimeType = McpApps.MimeType
            });
    }

    /// <summary>
    /// upload_media and update_media with only the upload sources the configuration allows: file and its
    /// <c>openai/fileParams</c> entry only when attached files may be downloaded, and filePath unless attached
    /// files are the only source. upload_media then requires the one left. A listed file is typed as the file
    /// object clients fill in (<c>"object"</c> whose four fields are all <c>"string"</c>), not as nullable. Other
    /// tools are returned as they are. The registered tool is not changed: calls are still checked against it.
    /// </summary>
    internal static Tool WithAvailableUploadSources(Tool tool, GrampsConfig config)
    {
        if (tool.Name is not ("upload_media" or "update_media"))
            return tool;
        var hide = !config.MediaUploadFromLinksEnabled ? FileReference.ArgumentName
            : !config.MediaUploadFromFoldersEnabled ? "filePath"
            : null;
        var keep = hide == "filePath" ? FileReference.ArgumentName : "filePath";

        var node = JsonSerializer.SerializeToNode(tool, McpJsonUtilities.DefaultOptions)!.AsObject();
        var schema = node["inputSchema"]!.AsObject();
        if (schema["properties"]?[FileReference.ArgumentName] is JsonObject file)
        {
            file["type"] = "object";
            file.Remove("default");
            foreach (var name in new[] { "download_url", "file_id", "mime_type", "file_name" })
            {
                if (file["properties"]?[name] is JsonObject field)
                    field["type"] = "string";
            }
        }

        if (hide is null)
            return node.Deserialize<Tool>(McpJsonUtilities.DefaultOptions)!;
        schema["properties"]?.AsObject().Remove(hide);
        var required = (schema["required"]?.AsArray().Select(name => name!.GetValue<string>()) ?? [])
            .Where(name => name != hide)
            .ToList();
        if (tool.Name == "upload_media" && !required.Contains(keep))
            required.Insert(0, keep);
        if (required.Count > 0)
            schema["required"] = new JsonArray(required.Select(name => (JsonNode?)name).ToArray());
        else
            schema.Remove("required");

        if (hide == FileReference.ArgumentName && node["_meta"] is JsonObject meta)
        {
            meta.Remove(FileReference.FileParamsMeta);
            if (meta.Count == 0)
                node.Remove("_meta");
        }

        return node.Deserialize<Tool>(McpJsonUtilities.DefaultOptions)!;
    }

    private static bool IsMediaByteTool(Tool tool) =>
        tool.Name == "get_media_image";

    private static bool IsMediaUploadTool(Tool tool) =>
        tool.Name == "upload_media";

    private static async ValueTask<ListToolsResult> FilterAvailableToolsAsync(
        McpRequestHandler<ListToolsRequestParams, ListToolsResult> next,
        RequestContext<ListToolsRequestParams> request,
        CancellationToken cancellationToken,
        GrampsConfig config)
    {
        var result = await next(request, cancellationToken);
        return KeepAvailableTools(result, config, McpApps.ShowsCards(config, McpApps.CapabilitiesOf(request)));
    }
}
