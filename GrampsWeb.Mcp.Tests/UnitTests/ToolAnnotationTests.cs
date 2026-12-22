using System.Reflection;
using GrampsWeb.Mcp.Hosting;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class ToolAnnotationTests
{
    [Fact]
    public void All_McpServerTools_Have_Title_And_Hint_Annotations()
    {
        var toolMethods = typeof(PersonTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .ToList();

        Assert.NotEmpty(toolMethods);

        foreach (var method in toolMethods)
        {
            var attr = method.GetCustomAttribute<McpServerToolAttribute>()!;
            Assert.False(string.IsNullOrWhiteSpace(attr.Title), $"Tool {method.Name} is missing Title");

            if (attr.ReadOnly)
                Assert.False(attr.Destructive, $"Read-only tool {method.Name} must not be destructive");
        }

        Assert.Equal(27, toolMethods.Count);
        Assert.Single(toolMethods, method => method.Name == "GetMediaImage");
        Assert.Single(toolMethods, method => method.Name == "UploadMedia");
        Assert.DoesNotContain(toolMethods, method => method.Name is "GetMediaThumbnail" or "GetMediaFile");
        Assert.Single(toolMethods, method => method.Name == "DeleteRecords");
        Assert.Single(toolMethods, method => method.Name == "UndoChange");
        Assert.Single(toolMethods, method => method.Name == "MergeRecords");
        Assert.Single(toolMethods, method => method.Name == "FindDuplicates");
        Assert.Single(toolMethods, method => method.Name == "CreateRecords");
        Assert.Single(toolMethods, method => method.Name == "ConfirmChange");
        Assert.Single(toolMethods, method => method.Name == "GetRecords");
        Assert.Single(toolMethods, method => method.Name == "GetReference");
        Assert.Single(toolMethods, method => method.Name == "GetPersonTree");
        Assert.Single(toolMethods, method => method.Name == "GetTimeline");
        Assert.DoesNotContain(toolMethods, method => method.Name.StartsWith("DeletePerson", StringComparison.Ordinal));
        Assert.DoesNotContain(toolMethods, method => method.Name == "GetPerson");
        Assert.DoesNotContain(toolMethods, method => method.Name is "GetAncestors" or "GetDescendants");
        Assert.DoesNotContain(toolMethods, method => method.Name is "GetPersonTimeline" or "GetFamilyTimeline" or "GetPlaceTimeline");
        Assert.DoesNotContain(toolMethods, method => method.Name == "FindByGrampsId");
        Assert.DoesNotContain(toolMethods, method => method.Name is "GetInputGuide" or "GetTypes" or "GetMetadata" or "GetNameSettings");
    }

    /// <summary>
    /// Every tool works on the one configured tree, so none is open-world. Creates only add, while updates
    /// overwrite fields and replace mode removes links, so updates, delete, merge and undo are destructive, and so is
    /// confirm_change, which makes whatever change a card shows. A write tool also states whether repeating the same
    /// call changes anything more: updates, delete and merge settle on the same state (add mode skips handles already
    /// linked, an identical upload returns the stored media, a card's token works once), while create_records adds
    /// more records, update_note can append the same text again and a forced undo_change writes again.
    /// </summary>
    [Fact]
    public void Tools_Expose_Destructive_Idempotent_And_Closed_World_Hints()
    {
        string[] idempotent =
        [
            "upload_media", "update_citation", "update_event", "update_family", "update_media", "update_person",
            "update_place", "update_repository", "update_source", "update_tag", "delete_records", "merge_records",
            "confirm_change"
        ];
        string[] repeatable =
        [
            "create_records", "update_note", "undo_change"
        ];

        var tools = typeof(PersonTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(m => McpServerTool.Create(m).ProtocolTool)
            .ToList();

        foreach (var tool in tools)
        {
            var annotations = tool.Annotations;
            Assert.NotNull(annotations);
            Assert.False(annotations.OpenWorldHint ?? true, $"Tool {tool.Name} must be closed-world");
            if (annotations.ReadOnlyHint == true)
            {
                Assert.Null(annotations.IdempotentHint);
                continue;
            }

            Assert.Equal(idempotent.Contains(tool.Name), annotations.IdempotentHint);
            var onlyAdds = tool.Name is "create_records" or "upload_media";
            Assert.Equal(!onlyAdds, annotations.DestructiveHint);
        }

        Assert.Equal(
            idempotent.Concat(repeatable).Order(StringComparer.Ordinal),
            tools.Where(tool => tool.Annotations?.ReadOnlyHint != true).Select(tool => tool.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// delete_records, merge_records and undo_change ask the user to confirm through the client, so they tell clients that
    /// they need a person present. The server, request context and cancellation token the SDK passes them,
    /// create_records and confirm_change are not arguments.
    /// </summary>
    [Fact]
    public void Delete_Merge_And_Undo_Require_User_Interaction()
    {
        var tools = typeof(PersonTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(m => McpServerTool.Create(m).ProtocolTool)
            .ToList();

        Assert.Equal(
            ["delete_records", "merge_records", "undo_change"],
            tools.Where(tool => tool.Meta?["anthropic/requiresUserInteraction"]?.GetValue<bool>() == true)
                .Select(tool => tool.Name)
                .Order(StringComparer.Ordinal));
        foreach (var tool in tools.Where(tool =>
                     tool.Name is "delete_records" or "merge_records" or "undo_change" or "create_records" or "confirm_change"))
        {
            var properties = tool.InputSchema.GetProperty("properties");
            Assert.False(properties.TryGetProperty("server", out _), $"{tool.Name} exposes the server");
            Assert.False(properties.TryGetProperty("context", out _), $"{tool.Name} exposes the request context");
            Assert.False(properties.TryGetProperty("cancellationToken", out _), $"{tool.Name} exposes the cancellation token");
        }
    }

    /// <summary>
    /// Listed to a client that shows MCP Apps cards, the tools that prepare a change name the change card, under the
    /// spec's key and the flat key of older hosts, and no longer ask for a person present, since the user confirms in
    /// the card. confirm_change and the other tools are listed as they are.
    /// </summary>
    [Fact]
    public void Card_Tools_Name_The_Card_For_Card_Clients()
    {
        var tools = typeof(PersonTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(m => McpServerTool.Create(m).ProtocolTool)
            .ToDictionary(tool => tool.Name);
        const string interaction = McpToolProfileExtensions.RequiresUserInteractionMeta;

        Assert.Equal(["create_records", "delete_records", "merge_records", "undo_change"],
            McpApps.CardTools.Order(StringComparer.Ordinal));
        foreach (var name in McpApps.CardTools)
        {
            var meta = McpApps.WithCard(tools[name], interaction).Meta;
            Assert.NotNull(meta);
            Assert.Equal(McpApps.ChangeCardUri, meta["ui"]?["resourceUri"]?.GetValue<string>());
            Assert.Equal(McpApps.ChangeCardUri, meta["ui/resourceUri"]?.GetValue<string>());
            Assert.Null(meta[interaction]);
        }

        Assert.Matches("^ui://gramps/change-card/[0-9a-f]{12}$", McpApps.ChangeCardUri);
        foreach (var name in new[] { "confirm_change", "update_person", "get_records" })
            Assert.Same(tools[name], McpApps.WithCard(tools[name], interaction));
    }
}
