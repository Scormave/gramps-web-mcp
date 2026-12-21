using System.Collections.Concurrent;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Input;
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>
    /// What the change is, read from the tree when the tool prepared it, such as the records to delete with their
    /// last change times; the same text when the tool prepares the same change again. A change with one may be
    /// confirmed in another copy of the server (<see cref="PendingChangeShare"/>), which prepares it again and
    /// makes it only when the text comes out the same; null keeps it in this copy alone.
    /// </summary>
    public string? Fingerprint { get; init; }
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
/// <see cref="Lifetime"/>, and the oldest is dropped beyond <see cref="Capacity"/>. With a
/// <paramref name="share"/>, other copies of the server can take a change too (<see cref="PendingChangeShare"/>),
/// and a change is taken only once among them.
/// </summary>
internal sealed class PendingChanges(TimeProvider time, PendingChangeShare? share = null)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    internal const int Capacity = 50;

    private readonly ConcurrentDictionary<string, (PendingChange Change, DateTimeOffset Expires, bool Shared)> _changes =
        new(StringComparer.Ordinal);

    private readonly Lock _adding = new();

    public PendingChanges() : this(TimeProvider.System)
    {
    }

    /// <summary>
    /// Keeps <paramref name="change"/> and returns its token. A change with a fingerprint is shared with the other
    /// copies of the server as the call that prepared it, the tool with <paramref name="arguments"/>.
    /// </summary>
    public string Add(PendingChange change, JsonObject? arguments = null)
    {
        var now = time.GetUtcNow();
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var expires = now + Lifetime;
        var shared = share is not null && arguments is not null && change.Fingerprint is { } fingerprint
                     && share.Write(token, new SharedChange(change.Tool, change.Count, change.CancelledText,
                         arguments, SharedChange.Hash(fingerprint), expires), now);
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

            _changes[token] = (change, expires, shared);
        }

        return token;
    }

    /// <summary>
    /// The change of <paramref name="token"/>, left waiting; null when unknown, expired or taken by another copy of
    /// the server.
    /// </summary>
    public PendingChange? Find(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || !_changes.TryGetValue(token = token.Trim(), out var value)
                                             || value.Expires <= time.GetUtcNow())
            return null;
        if (value.Shared && share?.Exists(token) != true)
        {
            _changes.TryRemove(token, out _);
            return null;
        }

        return value.Change;
    }

    /// <summary>
    /// The change of <paramref name="token"/>, removed so it is taken once; null when unknown, expired or taken by
    /// another copy of the server.
    /// </summary>
    public PendingChange? Take(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || !_changes.TryRemove(token = token.Trim(), out var value))
            return null;
        var taken = !value.Shared || share?.Claim(token) == true;
        return taken && value.Expires > time.GetUtcNow() ? value.Change : null;
    }

    /// <summary>
    /// The change another copy of the server keeps under <paramref name="token"/>, as that copy shared it; null
    /// when there is none or this server shares no changes.
    /// </summary>
    public SharedChange? FindShared(string? token) =>
        share is not null && !string.IsNullOrWhiteSpace(token) ? share.Read(token.Trim(), time.GetUtcNow()) : null;

    /// <summary>
    /// Keeps <paramref name="change"/>, prepared again from <paramref name="shared"/>, under the token of the
    /// copy that shared it, so it is taken once among the copies.
    /// </summary>
    public void Adopt(string token, PendingChange change, SharedChange shared) =>
        _changes[token.Trim()] = (change, shared.Expires, true);

    /// <summary>
    /// Takes the change another copy of the server shared under <paramref name="token"/> without making it; false
    /// when there is none for this server, or another call took it first.
    /// </summary>
    public bool TakeShared(string token) => FindShared(token) is not null && share!.Claim(token.Trim());

    /// <summary>How many changes are waiting, expired ones included until the next <see cref="Add"/>.</summary>
    internal int Count => _changes.Count;
}

/// <summary>
/// A change being prepared again from another copy's file: the card tools show the card, whatever the client, and
/// hand the change over here instead of keeping it.
/// </summary>
internal sealed class CardPreparation : IDisposable
{
    private static readonly AsyncLocal<CardPreparation?> Current = new();

    private CardPreparation()
    {
    }

    /// <summary>The preparation under way in this call, or null.</summary>
    public static CardPreparation? Active => Current.Value;

    /// <summary>The change the tool prepared, or null when it replied without a card.</summary>
    public PendingChange? Change { get; set; }

    public static CardPreparation Begin() => Current.Value = new CardPreparation();

    public void Dispose() => Current.Value = null;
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

    /// <summary>The changes waiting in cards on this server, a service of its host.</summary>
    internal static PendingChanges PendingOf<TParams>(RequestContext<TParams> context) =>
        context.Services?.GetService<PendingChanges>() ?? context.Server.Services?.GetService<PendingChanges>()
        ?? throw new InvalidOperationException("PendingChanges is not registered.");

    /// <summary>
    /// The result of a tool that shows <paramref name="change"/> in the card: <paramref name="text"/> for the
    /// model, <paramref name="structured"/> (with <c>status</c> "pending", <c>tool</c>, <c>kind</c>, <c>count</c>
    /// and <c>message</c> added) for the card and the model, and the token in <c>_meta</c> for the card alone.
    /// The change waits under the token with the arguments of <paramref name="context"/>, the tool call; while
    /// <see cref="CardPreparation"/> prepares it again, it goes there instead.
    /// </summary>
    internal static CallToolResult PendingResult(RequestContext<CallToolRequestParams> context, PendingChange change,
        string text, JsonObject structured)
    {
        if (CardPreparation.Active is { } preparation)
        {
            preparation.Change = change;
            return new CallToolResult { Content = [new TextContentBlock { Text = text }] };
        }

        var arguments = context.Params?.Arguments is { } given
            ? JsonSerializer.SerializeToNode(given, McpJsonUtilities.DefaultOptions) as JsonObject
            : new JsonObject();
        var token = PendingOf(context).Add(change, arguments);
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
        RequestContext<CallToolRequestParams> context = null!,
        CancellationToken cancellationToken = default)
    {
        var pending = PendingOf(context);
        var change = pending.Find(token);
        if (change is null)
        {
            // Another copy of the server may have prepared it: Claude Desktop runs one for the chat and one for
            // the cards.
            if (pending.FindShared(token) is not { } shared)
                return Gone();
            if (cancel)
            {
                return pending.TakeShared(token)
                    ? Result(shared.CancelledText,
                        new JsonObject { ["status"] = "cancelled", ["tool"] = shared.Tool, ["count"] = shared.Count })
                    : Gone();
            }

            var (prepared, reply) = await PrepareAgainAsync(shared, context, cancellationToken);
            if (prepared is null)
                return pending.TakeShared(token) ? ChangedMeanwhile(shared, reply) : Gone();
            pending.Adopt(token, prepared, shared);
            change = prepared;
        }

        if (cancel)
        {
            if (pending.Take(token) is null)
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
        if (pending.Take(token) is null)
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

    /// <summary>
    /// Prepares the change of <paramref name="shared"/> again by calling its tool with the same arguments, the card
    /// shown whatever the client: the change when it comes out with the same fingerprint, otherwise null and what
    /// the tool replied, if it replied without a card. Nothing is changed in the tree. An error preparing it, such
    /// as Gramps Web not answering, leaves the token working.
    /// </summary>
    private static async Task<(PendingChange? Change, string? Reply)> PrepareAgainAsync(SharedChange shared,
        RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
    {
        if (context.Server.ServerOptions.ToolCollection is not { } tools || !tools.TryGetPrimitive(shared.Tool, out var tool))
            return (null, null);

        var arguments = shared.Arguments.Deserialize<Dictionary<string, JsonElement>>(McpJsonUtilities.DefaultOptions);
        var call = new RequestContext<CallToolRequestParams>(context.Server, context.JsonRpcRequest,
            new CallToolRequestParams { Name = shared.Tool, Arguments = arguments })
        {
            Services = context.Services,
            User = context.User,
            MatchedPrimitive = tool
        };
        using var preparation = CardPreparation.Begin();
        CallToolResult reply;
        try
        {
            reply = await tool.InvokeAsync(call, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new McpException(
                $"{ex.Message} Nothing was changed, and the token still works: the user can press the button again.",
                ex);
        }

        if (preparation.Change is { Fingerprint: { } fingerprint } change
            && SharedChange.Hash(fingerprint) == shared.Fingerprint)
            return (change, null);
        return (null, preparation.Change is null && reply.IsError != true
            ? string.Join("\n", reply.Content.OfType<TextContentBlock>().Select(block => block.Text))
            : null);
    }

    private static CallToolResult ChangedMeanwhile(SharedChange shared, string? reply) =>
        Result(
            "Nothing was changed: the records changed while the user was deciding, so the change is no longer the " +
            "one the card showed. Read them again and ask the user before calling again." +
            (string.IsNullOrWhiteSpace(reply) ? "" : $"\n\nPreparing it again now replies:\n{reply}"),
            new JsonObject { ["status"] = "refused", ["tool"] = shared.Tool, ["count"] = shared.Count });

    private static CallToolResult Gone() =>
        Result(
            "Nothing waits under this token: the change was already saved or cancelled, it is older than 30 " +
            "minutes, or the server restarted. Nothing was changed now. To see whether it was saved, look at " +
            "get_recent_changes; prepare it again only if the user asks.",
            new JsonObject { ["status"] = "gone" });
}
