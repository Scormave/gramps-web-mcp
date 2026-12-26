using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;
using ModelContextProtocol;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// The tag <c>GRAMPS_CREATED_TAG</c> names, which every record created through the server gets, so the user can
/// find and check what was entered.
/// </summary>
/// <param name="IsNew">The tree had no such tag, and it was created for this call.</param>
internal sealed record CreatedTag(string Name, string Handle, bool IsNew = false)
{
    /// <summary>The header field of a reply that shows the tag.</summary>
    public const string HeaderField = "created_tag";

    /// <summary>Color of a tag this class creates, one that stands out in a list; the user can change it.</summary>
    private const string Color = "#ef6c00";

    /// <summary>Two calls that find no tag must not both create it.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// The tag as the tree has it, found by name in any case, or created now in a transaction of its own, so undoing
    /// the records it is for does not take it off others. Null when the setting is empty.
    /// </summary>
    public static async Task<CreatedTag?> GetAsync(GrampsApiClient client)
    {
        if (client.CreatedTagName is not { } name)
            return null;

        await Gate.WaitAsync();
        try
        {
            var tags = (await client.GetPagedListAsync<GrampsTag>("/api/tags/")).Objects ?? [];
            var stored = tags.FirstOrDefault(tag => tag.Name?.Trim() == name)
                         ?? tags.FirstOrDefault(tag => IsNamed(tag.Name, name));
            if (stored?.Handle is { Length: > 0 } handle)
                return new CreatedTag(stored.Name!.Trim(), handle);

            var (created, _) = await client.PostMutationAsync("/api/tags/",
                new CreateTagRequest { Name = name, Color = Color }, "Tag");
            return created is { Length: > 0 }
                ? new CreatedTag(name, created, IsNew: true)
                : throw new McpException("Gramps Web returned no handle for the new tag.");
        }
        catch (Exception ex)
        {
            throw new McpException(
                $"No record was sent to Gramps Web: the tag \"{name}\", which the server puts on new records " +
                $"(GRAMPS_CREATED_TAG), could not be read or created. {McpToolErrors.ToMcpException(ex).Message}", ex);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Whether <paramref name="tag"/> is the name of the tag <paramref name="name"/>, in any case.</summary>
    public static bool IsNamed(string? tag, string name) =>
        string.Equals(tag?.Trim(), name, StringComparison.OrdinalIgnoreCase);

    /// <summary><paramref name="tags"/> with this tag, once.</summary>
    public FlexibleHandleList AddTo(FlexibleHandleList? tags) =>
        new() { Handles = [.. (tags?.Handles ?? []).Append(Handle).Distinct(StringComparer.Ordinal)] };

    /// <summary>The header line of a reply, <c>created_tag: "MCP"</c>.</summary>
    public KeyValuePair<string, string> HeaderLine => new(HeaderField, ResponseEnvelope.HeaderValue(Name));

    /// <summary>What the reply says about the tag on <paramref name="records"/>, such as "The new records carry".</summary>
    public string Describe(string records) =>
        $"{records} the tag \"{Name}\" [handle: {Handle}], which the server puts on new records so the user can check " +
        "them: leave it there unless the user asks to remove it." +
        (IsNew ? " The tree had no such tag, so it was created first, in a transaction of its own." : "");
}
