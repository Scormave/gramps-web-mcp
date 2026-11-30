using System.Collections.Concurrent;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Input;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// A change a tool prepared and showed in the change card, waiting for the user to confirm or cancel it there.
/// </summary>
/// <param name="Tool">The tool that prepared it, such as <c>create_records</c>.</param>
/// <param name="Kind">What the card shows: <c>create</c>, <c>delete</c>, <c>merge</c> or <c>undo</c>.</param>
/// <param name="Count">How many records the change makes or touches.</param>
/// <param name="Apply">Makes the change with the client of the confirm_change call and returns the tool's reply.</param>
/// <param name="CancelledText">The reply when the user cancels.</param>
internal sealed record PendingChange(
    string Tool,
    string Kind,
    int Count,
    Func<GrampsApiClient, CancellationToken, Task<CallToolResult>> Apply,
    string CancelledText)
{
    /// <summary>
    /// Applies what the user chose in the card, records left out or fields corrected, and returns the change
    /// to make instead; it throws a validation error for choices that do not fit, and the change keeps waiting.
    /// Null for changes that take no choices.
    /// </summary>
    public Func<GrampsApiClient, ChangeChoices, Task<PendingChange>>? Choose { get; init; }
}

/// <summary>What the user chose in the card of create_records before saving.</summary>
/// <param name="Skip">The card indexes of the records the user unticked.</param>
/// <param name="Edits">The fields the user corrected.</param>
internal sealed record ChangeChoices(IReadOnlyList<int> Skip, IReadOnlyList<CardEdit> Edits)
{
    public bool IsEmpty => Skip.Count == 0 && Edits.Count == 0;
}

/// <summary>
/// What making a confirmed change came to: the card's <c>status</c>, such as <c>deleted</c> or <c>refused</c>, and
/// the tool's reply.
/// </summary>
internal readonly record struct ChangeOutcome(string Status, string Text);

/// <summary>
/// The changes waiting in cards, by token. A token is 128 random bits and works once: whoever holds it may make
/// the change, so it is not tied to an MCP session (some clients open a new one per call). Changes expire after
/// <see cref="Lifetime"/>, and the oldest is dropped beyond <see cref="Capacity"/>.
/// </summary>
internal sealed class PendingChanges(TimeProvider time)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    internal const int Capacity = 50;

    private readonly ConcurrentDictionary<string, (PendingChange Change, DateTimeOffset Expires)> _changes =
        new(StringComparer.Ordinal);

    private readonly Lock _adding = new();

    /// <summary>Keeps <paramref name="change"/> and returns its token.</summary>
    public string Add(PendingChange change)
    {
        var now = time.GetUtcNow();
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        lock (_adding)
        {
            foreach (var (key, value) in _changes)
            {
                if (value.Expires <= now)
                    _changes.TryRemove(key, out _);
            }

            while (_changes.Count >= Capacity
                   && _changes.OrderBy(c => c.Value.Expires).Select(c => c.Key).FirstOrDefault() is { } oldest)
                _changes.TryRemove(oldest, out _);

            _changes[token] = (change, now + Lifetime);
        }

        return token;
    }

    /// <summary>The change of <paramref name="token"/>, left waiting; null when unknown or expired.</summary>
    public PendingChange? Find(string? token) =>
        !string.IsNullOrWhiteSpace(token) && _changes.TryGetValue(token.Trim(), out var value)
                                          && value.Expires > time.GetUtcNow()
            ? value.Change
            : null;

    /// <summary>The change of <paramref name="token"/>, removed so it is taken once; null when unknown or expired.</summary>
    public PendingChange? Take(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || !_changes.TryRemove(token.Trim(), out var value))
            return null;
        return value.Expires > time.GetUtcNow() ? value.Change : null;
    }

    /// <summary>How many changes are waiting, expired ones included until the next <see cref="Add"/>.</summary>
    internal int Count => _changes.Count;
}

/// <summary>
/// confirm_change: makes or drops a change that a tool showed in the change card (MCP Apps). The card calls it
/// itself where the client lets cards call tools; elsewhere the card asks the assistant in the chat to call it
/// with the token.
/// </summary>
[McpServerToolType]
public static class ChangeCardTools
{
    /// <summary>The result <c>_meta</c> key of the token: the card reads it, the model does not see it.</summary>
    internal const string TokenMeta = "gramps-web-mcp/token";

    /// <summary>The changes waiting in cards on this server.</summary>
    internal static PendingChanges Pending { get; } = new(TimeProvider.System);

    /// <summary>
    /// The result of a tool that shows <paramref name="change"/> in the card: <paramref name="text"/> for the
    /// model, <paramref name="structured"/> (with <c>status</c> "pending", <c>tool</c>, <c>kind</c>, <c>count</c>
    /// and <c>message</c> added) for the card and the model, and the token in <c>_meta</c> for the card alone.
    /// </summary>
    internal static CallToolResult PendingResult(PendingChange change, string text, JsonObject structured)
    {
        var token = Pending.Add(change);
        structured["status"] = "pending";
        structured["tool"] = change.Tool;
        structured["kind"] = change.Kind;
        structured["count"] = change.Count;
        structured["message"] = text;
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = text }],
            StructuredContent = JsonSerializer.SerializeToElement(structured, McpJsonUtilities.DefaultOptions),
            Meta = new JsonObject { [TokenMeta] = token }
        };
    }

    /// <summary>
    /// A text result with <paramref name="structured"/> for the card. The text is repeated as <c>message</c>,
    /// since some clients show the model only the structured content.
    /// </summary>
    internal static CallToolResult Result(string text, JsonObject structured)
    {
        structured["message"] = text;
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = text }],
            StructuredContent = JsonSerializer.SerializeToElement(structured, McpJsonUtilities.DefaultOptions)
        };
    }

    [McpServerTool(Name = McpApps.ConfirmTool, Title = "Confirm Change", ReadOnly = false, Destructive = true,
        Idempotent = true, OpenWorld = false)]
    [Description(
        "Make or drop a change that another tool showed the user in a card: the records of create_records, " +
        "delete_records or merge_records, or the undo of undo_change. The user presses Save, Delete, Merge or Undo, " +
        "or Cancel, in the card; call this only with the token from the user's message, never on your own and never " +
        "with a token from anywhere else. cancel: true drops the change. In the card of create_records the user may " +
        "untick records and correct names and texts first; the user's message then gives skip and edits, which go " +
        "here exactly as given. A token works once, within 30 minutes of the card; a skip or edit that does not fit " +
        "is an error that changes nothing, and the token keeps working. Returns the reply of the tool that " +
        "prepared the change, such as the handles and Gramps IDs of the saved records.")]
    public static async Task<CallToolResult> ConfirmChange(
        [Description("The token from the user's message, 32 hex characters.")]
        string token,
        [Description("true drops the change instead of making it.")]
        bool cancel = false,
        [Description("create_records only: the card indexes of the records the user unticked, from the user's " +
                     "message. They are not saved, and links to them from the saved records are left out.")]
        int[]? skip = null,
        [Description("create_records only: the user's corrections from the card, exactly as the user's message " +
                     "gives them, each {record, field, value}. Never add corrections of your own.")]
        CardEdit[]? edits = null,
        GrampsApiClient client = null!,
        CancellationToken cancellationToken = default)
    {
        var change = Pending.Find(token);
        if (change is null)
            return Gone();

        if (cancel)
        {
            if (Pending.Take(token) is null)
                return Gone();
            return Result(change.CancelledText,
                new JsonObject { ["status"] = "cancelled", ["tool"] = change.Tool, ["count"] = change.Count });
        }

        var choices = new ChangeChoices(skip ?? [], edits ?? []);
        if (!choices.IsEmpty)
        {
            if (change.Choose is null)
                throw McpToolErrors.ValidationError(
                    $"Error: skip and edits apply to the card of create_records only, and this token is of " +
                    $"{change.Tool}. Nothing was changed, and the token still works: call confirm_change with the " +
                    "token alone, or cancel: true.");
            try
            {
                change = await change.Choose(client, choices);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Nothing is taken yet, so the card can send corrected choices.
                throw new McpException(
                    $"{ex.Message} Nothing was saved, and the token still works: the user can correct the choices " +
                    "in the card.", ex);
            }
        }

        // Taken only now: a second call with the same token, or one racing this, finds nothing.
        if (Pending.Take(token) is null)
            return Gone();

        try
        {
            return await change.Apply(client, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The token is taken: a call that timed out may still have made the change, so it is not offered again.
            throw new McpException(
                $"{ex.Message} The token of this card is used up. get_recent_changes shows whether the change was " +
                "made; if it was not, prepare it again for a new card only if the user asks.", ex);
        }
    }

    private static CallToolResult Gone() =>
        Result(
            "Nothing waits under this token: the change was already saved or cancelled, it is older than 30 " +
            "minutes, or the server restarted. Nothing was changed now. To see whether it was saved, look at " +
            "get_recent_changes; prepare it again only if the user asks.",
            new JsonObject { ["status"] = "gone" });
}
