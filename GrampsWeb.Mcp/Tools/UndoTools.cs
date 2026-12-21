using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// MCP tool that reverts one transaction of the tree's edit history through Gramps Web's undo endpoint.
/// </summary>
[McpServerToolType]
public static partial class UndoTools
{
    // Gramps TXNADD, TXNUPD and TXNDEL; the history logs links as changes of REFERENCE_KEY, sent as "7".
    private const int Added = 0;
    private const int Updated = 1;
    private const int Deleted = 2;
    private const string ReferenceClass = "7";

    /// <summary>Past this many records the link checks are skipped; Gramps Web's own check still runs.</summary>
    internal const int MaxCheckedRecords = 200;

    /// <summary>Records named in a conflict's list of links.</summary>
    private const int MaxLinksNamed = 5;

    private const int MaxDescriptionInMessage = 80;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>Stays under the usual 60-second tool-call timeout of MCP clients.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(45);

    [McpServerTool(Title = "Undo Change", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [McpMeta("anthropic/requiresUserInteraction", true)]
    [Description(
        "Undo one transaction listed by get_recent_changes: records it added are deleted, records it updated get " +
        "their earlier version back, and records it deleted are restored with the same handles and Gramps IDs. " +
        "The undo is one new all-or-nothing transaction, which get_recent_changes lists and undo_change can revert in turn. " +
        "Call it only after the user confirmed that transaction; dryRun lists the effects and conflicts without changing " +
        "anything. A conflict stops the undo with nothing changed: a record changed again later, a record to be deleted " +
        "that other records now link to, or an earlier version linking a record that no longer exists. Undo the later " +
        "transactions first, newest first, or pass force=true after a separate confirmation. Clients that support it " +
        "also show the user a confirmation dialog before undoing; action declined or cancelled means the user said no. " +
        "In clients that show MCP Apps cards nothing is undone at once, except for dryRun: the user checks the " +
        "changes in a card and presses Undo or Cancel, and the reply says how to go on. Returns action undone, " +
        "checked, refused or pending, the records affected and the undo's own transaction number.")]
    public static async Task<CallToolResult> UndoChange(
        [Description("The transaction to undo: the number shown as [transaction: N] by get_recent_changes.")]
        int transactionId,
        [Description("true only lists what the undo would change and its conflicts, writing nothing (default false).")]
        bool dryRun = false,
        [Description("true undoes despite conflicts, overwriting later changes to these records and possibly leaving links dangling; only after a separate confirmation (default false).")]
        bool force = false,
        GrampsApiClient client = null!,
        McpServer server = null!,
        RequestContext<CallToolRequestParams> context = null!,
        CancellationToken cancellationToken = default)
    {
        if (dryRun || !McpApps.ShowsCards(context))
        {
            return Text(await UndoChangeAsync(transactionId, dryRun, force, client, PollInterval, WaitLimit,
                UserConfirmation.For(server, ToolName), cancellationToken));
        }

        try
        {
            Validate(transactionId);
            client.EnsureWritable();
            var (early, plan) = await CheckAsync(client, transactionId, dryRun: false, force);
            if (early is not null)
                return Text(early);

            var change = new PendingChange(ToolName, "undo", plan!.Changes.Count, async (c, _) =>
            {
                var outcome = await ApplyAsync(c, transactionId, force, plan, PollInterval, WaitLimit);
                return ChangeCardTools.Result(outcome.Text, new JsonObject
                {
                    ["status"] = outcome.Status,
                    ["tool"] = ToolName,
                    ["count"] = plan.Changes.Count
                });
            }, $"The user pressed Cancel in the card, so transaction {transactionId} was not undone. Do not undo it " +
               "unless the user asks again.")
            {
                Fingerprint = $"{transactionId}|{force}|{plan.Changes.Count}|{string.Join("\n", plan.Conflicts)}"
            };
            return ChangeCardTools.PendingResult(context, change, FormatAwaiting(plan, force),
                CardContent(plan, force));
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    private const string ToolName = "undo_change";

    private static CallToolResult Text(string text) => new() { Content = [new TextContentBlock { Text = text }] };

    internal static async Task<string> UndoChangeAsync(
        int transactionId, bool dryRun, bool force, GrampsApiClient client, TimeSpan pollInterval, TimeSpan waitLimit,
        IUserConfirmation? confirmation = null, CancellationToken cancellationToken = default)
    {
        try
        {
            Validate(transactionId);
            // A dry run always replies from the check.
            if (dryRun)
                return (await CheckAsync(client, transactionId, dryRun, force)).Reply!;
            client.EnsureWritable();

            Plan? confirmed = null;
            if ((confirmation ?? UserConfirmation.None).Asks)
            {
                // Asks before taking the update lease: the user may take minutes to answer, and this
                // server's other update tools must not wait for them meanwhile.
                var (early, asked) = await CheckAsync(client, transactionId, dryRun, force);
                if (early is not null)
                    return early;
                var answer = await confirmation!.AskAsync(FormatQuestion(asked!, force), cancellationToken);
                if (answer != ConfirmationAnswer.Confirmed)
                    return Header(transactionId, UserConfirmation.ActionName(answer)) + UserConfirmation.Explain(answer);
                confirmed = asked;
            }

            return (await ApplyAsync(client, transactionId, force, confirmed, pollInterval, waitLimit)).Text;
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    private static void Validate(int transactionId)
    {
        if (transactionId <= 0)
            throw McpToolErrors.ValidationError(
                "transactionId must be a transaction number from get_recent_changes ([transaction: N]).");
    }

    /// <summary>
    /// Undoes the transaction after checking it again under the update lease. Nothing is undone when a conflict
    /// stops it without <paramref name="force"/>, or when the plan differs from <paramref name="confirmed"/>, the
    /// one the user saw. Status <c>running</c> means Gramps Web is still undoing it in the background.
    /// </summary>
    private static async Task<ChangeOutcome> ApplyAsync(GrampsApiClient client, int transactionId, bool force,
        Plan? confirmed, TimeSpan pollInterval, TimeSpan waitLimit)
    {
        client.EnsureWritable();
        Plan plan;
        (HttpStatusCode Status, string Body) reply;
        string message;
        // Holds off this server's other update tools from the check until Gramps Web has the undo.
        using (await client.BeginUpdateAsync())
        {
            var (early, current) = await CheckAsync(client, transactionId, dryRun: false, force);
            if (early is not null)
                return new ChangeOutcome("refused", early);
            plan = current!;
            if (confirmed is not null && Digest(plan) != Digest(confirmed))
                return new ChangeOutcome("refused", FormatChangedWhileDeciding(plan));

            message = UndoMessage(plan.Transaction);
            var path = $"/api/transactions/history/{transactionId}/undo?message={Uri.EscapeDataString(message)}" +
                       (force ? "&force=true" : "");
            try
            {
                reply = await client.PostActionAsync(path);
            }
            catch (GrampsApiException ex) when (IsObjectChanged(ex.ResponseBody))
            {
                return new ChangeOutcome("refused", FormatChangedMeanwhile(plan));
            }
        }

        if (reply.Status == HttpStatusCode.Accepted)
        {
            var taskId = ReadTaskId(reply.Body);
            if (taskId is null)
                return new ChangeOutcome("running", FormatPending(plan, null, message));
            var (state, error) = await WaitForTaskAsync(client, taskId, pollInterval, waitLimit);
            if (state == TaskState.Pending)
                return new ChangeOutcome("running", FormatPending(plan, taskId, message));
            if (state == TaskState.Failed)
            {
                if (IsObjectChanged(error))
                    return new ChangeOutcome("refused", FormatChangedMeanwhile(plan));
                throw new InvalidOperationException(
                    $"Gramps Web could not undo transaction {transactionId}: " +
                    $"{error ?? "the background task failed"}. Nothing was changed.");
            }
        }

        var undoTransaction = await FindUndoTransactionAsync(client, plan, message);
        return new ChangeOutcome("undone", FormatUndone(plan, force, undoTransaction));
    }

    /// <summary>
    /// What the card shows: the transaction, the records it changed grouped by what undoing does to them, and
    /// with <paramref name="force"/> the conflicts overridden.
    /// </summary>
    private static JsonObject CardContent(Plan plan, bool force)
    {
        var shown = plan.Changes.Take(SystemFormatter.MaxChangesShownPerTransaction).ToList();
        var transaction = new JsonObject { ["id"] = plan.Transaction.Id };
        if (plan.Transaction.Description?.Trim() is { Length: > 0 } description)
            transaction["description"] = description;
        if ((plan.Transaction.Timestamp ?? plan.Transaction.Connection?.Timestamp) is { } timestamp)
            transaction["timestamp"] = timestamp;
        return new JsonObject
        {
            ["transaction"] = transaction,
            ["records"] = new JsonArray(shown.Select((c, i) => (JsonNode)new JsonObject
            {
                ["index"] = i,
                ["class"] = c.Class,
                ["group"] = c.Kind switch { Added => "undoAdded", Updated => "undoUpdated", _ => "undoDeleted" },
                ["title"] = plan.Names.Labels.GetValueOrDefault(c.Handle),
                ["grampsId"] = plan.Names.GrampsIds.GetValueOrDefault(c.Handle)
            }).ToArray()),
            ["more"] = plan.Changes.Count - shown.Count,
            ["conflicts"] = new JsonArray((force ? plan.Conflicts : [])
                .Select(c => (JsonNode)JsonValue.Create(WithoutHandles(c))).ToArray()),
            ["force"] = force
        };
    }

    /// <summary>The reply while the undo waits in the card: what to do next, then what it does.</summary>
    private static string FormatAwaiting(Plan plan, bool force)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "pending"));
        sb.AppendLine($"Nothing is undone yet: the user sees what undoing {Summary(plan)} does in a card with Undo " +
                      "and Cancel. When the user presses Undo, the card either undoes it itself and reports the " +
                      "result, or sends a message with a token; then call confirm_change with that token. Call " +
                      "confirm_change only with the token from the user's message, never on your own. Do not call " +
                      "undo_change for it again unless the user asks. If no card appears, tell the user; the server " +
                      "administrator can set GRAMPS_CONFIRMATION=off to undo without a card.");
        sb.AppendLine();
        sb.Append(FormatQuestion(plan, force));
        return sb.ToString();
    }

    private sealed record Change(GrampsTransactionChange Source, string Class, string Collection, string Handle, int Kind);

    /// <summary>
    /// Summary labels and Gramps IDs by handle: of the records in the tree as they are now, of deleted ones from
    /// their stored data, and of edited families by the partners the undo gives them back.
    /// </summary>
    private sealed record Names(IReadOnlyDictionary<string, string> Labels, IReadOnlyDictionary<string, string> GrampsIds)
    {
        public static readonly Names None = new(new Dictionary<string, string>(), new Dictionary<string, string>());
    }

    private sealed record Plan(
        GrampsTransaction Transaction,
        IReadOnlyList<Change> Changes,
        IReadOnlyList<string> Conflicts,
        Names Names,
        bool LinksChecked);

    /// <summary>
    /// Reads the transaction and plans its undo. Returns the reply instead when there is nothing to undo,
    /// for a dry run, and when a conflict stops the undo without force.
    /// </summary>
    private static async Task<(string? Reply, Plan? Plan)> CheckAsync(
        GrampsApiClient client, int transactionId, bool dryRun, bool force)
    {
        var transaction = await client.GetOrNullIfNotFoundAsync<GrampsTransaction>(
            $"/api/transactions/history/{transactionId}?old=true");
        if (transaction is null)
            return ($"Transaction not found: {transactionId}\n\nHint: get_recent_changes lists the latest transactions with their numbers.", null);
        if (string.IsNullOrWhiteSpace(transaction.Description))
            transaction.Description = await ReadDescriptionAsync(client, transactionId);

        var plan = await PlanAsync(client, transaction);
        if (plan.Changes.Count == 0)
            return (Header(transactionId, "unchanged") +
                    $"Transaction {transactionId} ({SystemFormatter.FormatTransactionSummary(transaction)}) " +
                    "changed no records, so there is nothing to undo.", null);
        if (dryRun)
            return (FormatChecked(plan, force), null);
        if (!force && plan.Conflicts.Count > 0)
            return (FormatRefused(plan), null);
        return (null, plan);
    }

    /// <summary>
    /// The transaction's description from the history list, selected by its number: the single transaction
    /// leaves it out, as its response schema has no description. Null when the list does not have it.
    /// </summary>
    private static async Task<string?> ReadDescriptionAsync(GrampsApiClient client, int transactionId)
    {
        try
        {
            var page = await client.GetPagedListAsync<GrampsTransaction>(
                $"/api/transactions/history/?page=1&pagesize=1&after_id={transactionId - 1}&before_id={transactionId + 1}");
            return (page.Objects ?? []).FirstOrDefault(t => t.Id == transactionId)?.Description;
        }
        catch (GrampsApiException)
        {
            return null; // Leave the description out.
        }
    }

    /// <summary>What the user confirmed: the records, what undoing does to each, and the conflicts forced past.</summary>
    private static string Digest(Plan plan) =>
        string.Join("\n", plan.Changes.Select(c => $"{c.Class}|{c.Handle}|{c.Kind}")
            .Concat(plan.Conflicts));

    /// <summary>
    /// Reads Gramps Web's own conflict check and adds the link checks it lacks: Gramps writes a deleted or
    /// earlier version back as stored, so links into or out of it are not repaired.
    /// </summary>
    private static async Task<Plan> PlanAsync(GrampsApiClient client, GrampsTransaction transaction)
    {
        var all = (transaction.Changes ?? [])
            .Where(c => c.ObjClass?.Trim() is { Length: > 0 } cls && cls != ReferenceClass
                        && !string.IsNullOrWhiteSpace(c.ObjHandle)
                        && c.TransType is Added or Updated or Deleted
                        && SearchFormatter.CollectionOf(cls) != null)
            .Select(c => new Change(c, c.ObjClass!.Trim(), SearchFormatter.CollectionOf(c.ObjClass.Trim())!,
                c.ObjHandle!.Trim(), c.TransType!.Value))
            .ToList();
        // A record changed more than once, such as a person added and then linked to a family added after it,
        // counts once: as added when the transaction added it, else as its last change, with its version from
        // before the transaction.
        var changes = all.GroupBy(c => (c.Collection, c.Handle))
            .Select(group => group.Count() == 1
                ? group.First()
                : group.First() with { Kind = group.First().Kind == Added ? Added : group.Last().Kind })
            .ToList();
        if (changes.Count == 0)
            return new Plan(transaction, changes, [], Names.None, false);

        var check = await client.GetAsync<GrampsUndoCheck>($"/api/transactions/history/{transaction.Id}/undo");
        var linksChecked = changes.Count <= MaxCheckedRecords;
        var danglingIn = linksChecked ? await FindLinksIntoRemovedAsync(client, changes) : [];
        var danglingOut = linksChecked ? await FindMissingTargetsAsync(client, changes) : [];

        var labelHandles = changes.Take(SystemFormatter.MaxChangesShownPerTransaction)
            .Where(c => c.Kind != Deleted)
            .Select(c => (c.Collection, c.Handle))
            .Concat((check.Conflicts ?? []).Select(c => (Collection: SearchFormatter.CollectionOf(c.ObjectClass) ?? "", Handle: c.Handle?.Trim() ?? "")))
            .Concat(danglingIn.SelectMany(d => d.Sources.Take(MaxLinksNamed).Prepend((d.Record.Collection, d.Record.Handle))))
            .Concat(danglingOut.Select(d => (d.Record.Collection, d.Record.Handle)))
            .Where(link => link.Collection.Length > 0 && link.Handle.Length > 0)
            .GroupBy(link => link.Collection)
            .Select(group => (group.Key, (IEnumerable<string>?)group.Select(link => link.Handle).ToList()));
        var loaded = await LinkedObjectLabels.LoadWithIdsAsync(client, labelHandles);
        var labels = new Dictionary<string, string>(loaded.Labels, StringComparer.Ordinal);
        var grampsIds = new Dictionary<string, string>(loaded.GrampsIds, StringComparer.Ordinal);
        // An edited record that could not be read, such as one deleted since, keeps the ID it was stored with.
        foreach (var change in changes.Where(c => c.Kind == Updated))
        {
            if (StoredGrampsId(change) is { } grampsId)
                grampsIds.TryAdd(change.Handle, grampsId);
        }

        await AddStoredLabelsAsync(client, changes, labels, grampsIds);
        var names = new Names(labels, grampsIds);

        var conflicts = new List<string>();
        foreach (var conflict in ChangedLater(check.Conflicts ?? [], all))
            conflicts.Add(FormatServerConflict(conflict, changes, names));
        foreach (var (record, sources) in danglingIn)
        {
            var named = string.Join(", ", sources.Take(MaxLinksNamed).Select(s => Describe(s.Collection, s.Handle, names)));
            var more = sources.Count > MaxLinksNamed ? $" and {sources.Count - MaxLinksNamed} more" : "";
            conflicts.Add($"{Describe(record, names)} is now linked from {named}{more}, which this transaction did not " +
                          "change; deleting it would leave those links dangling.");
        }
        foreach (var (record, targets) in danglingOut)
        {
            var named = string.Join(", ", targets.Take(MaxLinksNamed).Select(t => $"{ClassOf(t.Collection)} [handle: {t.Handle}]"));
            var more = targets.Count > MaxLinksNamed ? $" and {targets.Count - MaxLinksNamed} more" : "";
            conflicts.Add($"The version of {Describe(record, names)} to restore links {named}{more}, which no longer " +
                          "exist; restoring it would leave those links dangling.");
        }

        return new Plan(transaction, changes, conflicts, names, linksChecked);
    }

    /// <summary>
    /// Gramps Web's conflicts, less those of records the transaction changed more than once and nobody changed
    /// later. Its check compares every change with the record as it is now, so all but the last change of such a
    /// record conflict; only when all of them do was the record changed after the transaction. The undo itself
    /// reverts the changes one after another and passes.
    /// </summary>
    private static IEnumerable<GrampsUndoConflict> ChangedLater(IReadOnlyList<GrampsUndoConflict> conflicts,
        IReadOnlyList<Change> changes)
    {
        var counts = changes.CountBy(c => (c.Collection, c.Handle)).ToDictionary();
        return conflicts
            .GroupBy(c => (Collection: SearchFormatter.CollectionOf(c.ObjectClass) ?? "", Handle: c.Handle?.Trim() ?? ""))
            .SelectMany(group =>
            {
                var count = counts.GetValueOrDefault(group.Key);
                if (count <= 1)
                    return group;
                return group.Count() < count ? Enumerable.Empty<GrampsUndoConflict>() : group.Take(1);
            });
    }

    /// <summary>Records the undo deletes that records outside this transaction now link to.</summary>
    private static async Task<List<(Change Record, List<(string Collection, string Handle)> Sources)>> FindLinksIntoRemovedAsync(
        GrampsApiClient client, IReadOnlyList<Change> changes)
    {
        var touched = changes.Select(c => c.Handle).ToHashSet(StringComparer.Ordinal);
        var result = new List<(Change, List<(string, string)>)>();
        foreach (var group in changes.Where(c => c.Kind == Added).GroupBy(c => c.Collection))
        {
            var found = await client.GetByHandlesAsync<BacklinkProbe>(group.Key, group.Select(c => c.Handle),
                probe => probe.Handle, "keys=handle,backlinks&backlinks=true");
            foreach (var change in group)
            {
                if (!found.TryGetValue(change.Handle, out var probe))
                    continue;
                var sources = (probe.Backlinks ?? [])
                    .Where(pair => SearchFormatter.CollectionOf(pair.Key) != null)
                    .SelectMany(pair => (pair.Value ?? [])
                        .Where(h => !string.IsNullOrWhiteSpace(h) && !touched.Contains(h.Trim()))
                        .Select(h => (SearchFormatter.CollectionOf(pair.Key)!, h.Trim())))
                    .Distinct()
                    .ToList();
                if (sources.Count > 0)
                    result.Add((change, sources));
            }
        }

        return result;
    }

    /// <summary>
    /// Records whose version to restore links records that no longer exist; records this undo restores
    /// itself count as existing.
    /// </summary>
    private static async Task<List<(Change Record, List<(string Collection, string Handle)> Targets)>> FindMissingTargetsAsync(
        GrampsApiClient client, IReadOnlyList<Change> changes)
    {
        var restored = changes.Where(c => c.Kind == Deleted).Select(c => c.Handle).ToHashSet(StringComparer.Ordinal);
        var targetsByRecord = changes
            .Where(c => c.Kind is Updated or Deleted && c.Source.OldData is { ValueKind: JsonValueKind.Object })
            .Select(c => (Record: c, Targets: UndoLinkTargets.Collect(c.Source.OldData!.Value)
                .Where(t => !restored.Contains(t.Handle))
                .ToList()))
            .Where(r => r.Targets.Count > 0)
            .ToList();

        var existing = new HashSet<(string, string)>();
        foreach (var group in targetsByRecord.SelectMany(r => r.Targets).Distinct().GroupBy(t => t.Collection))
        {
            var found = await client.GetByHandlesAsync<BacklinkProbe>(group.Key, group.Select(t => t.Handle),
                probe => probe.Handle, "keys=handle");
            foreach (var handle in found.Keys)
                existing.Add((group.Key, handle));
        }

        return targetsByRecord
            .Select(r => (r.Record, Targets: r.Targets.Where(t => !existing.Contains(t)).ToList()))
            .Where(r => r.Targets.Count > 0)
            .ToList();
    }

    /// <summary>
    /// Names deleted records from their stored data, as they have no record left to read, and edited families
    /// by the partners of the version the undo restores, as the transaction may have removed them.
    /// </summary>
    private static async Task AddStoredLabelsAsync(GrampsApiClient client, IReadOnlyList<Change> changes,
        Dictionary<string, string> labels, Dictionary<string, string> grampsIds)
    {
        var shown = changes.Take(SystemFormatter.MaxChangesShownPerTransaction)
            .Where(c => c.Source.OldData is { ValueKind: JsonValueKind.Object })
            .ToList();
        var deleted = shown.Where(c => c.Kind == Deleted).ToList();
        // A family that had no partners before keeps the name it has now.
        var families = shown
            .Where(c => c.Collection == "families"
                        && (c.Kind == Deleted || c.Kind == Updated && HasPartner(c.Source.OldData!.Value)))
            .ToList();
        if (deleted.Count == 0 && families.Count == 0)
            return;

        var tables = await GrampsDefaultTypeLabels.PrefetchForSearchAsync(
            deleted.Concat(families).Select(c => c.Collection).Distinct(), client);
        foreach (var change in deleted)
        {
            var data = change.Source.OldData!.Value;
            if (StoredRecordLabels.Label(change.Collection, data, tables) is { } summary)
                labels[change.Handle] = summary;
            if (StoredGrampsId(change) is { } grampsId)
                grampsIds[change.Handle] = grampsId;
        }

        // A family's partners are named as the undo leaves them: people it restores or puts back as stored, the
        // others as they are in the tree.
        var stored = families
            .Concat(changes.Where(c => c.Collection == "people" && c.Source.OldData is { ValueKind: JsonValueKind.Object }))
            .Select(c => (c.Collection, c.Handle, c.Source.OldData!.Value));
        foreach (var (handle, label) in await StoredRecordLabels.FamilyLabelsAsync(client, stored, tables))
            labels[handle] = label;
    }

    private static bool HasPartner(JsonElement family) =>
        !string.IsNullOrWhiteSpace(ReadString(family, "father_handle"))
        || !string.IsNullOrWhiteSpace(ReadString(family, "mother_handle"));

    /// <summary>The Gramps ID in the version stored before the transaction; null when there is none.</summary>
    private static string? StoredGrampsId(Change change) =>
        change.Source.OldData is { } data && ReadString(data, "gramps_id")?.Trim() is { Length: > 0 } grampsId
            ? grampsId
            : null;

    private enum TaskState { Succeeded, Failed, Pending }

    /// <summary>
    /// Follows a background undo through <c>GET /api/tasks/{id}</c>: <c>state</c> is Celery's, and newer
    /// servers add <c>status</c>, which reports <c>lost</c> for a task whose worker died.
    /// </summary>
    private static async Task<(TaskState State, string? Error)> WaitForTaskAsync(
        GrampsApiClient client, string taskId, TimeSpan pollInterval, TimeSpan waitLimit)
    {
        var deadline = DateTime.UtcNow + waitLimit;
        while (true)
        {
            JsonElement status;
            try
            {
                status = await client.GetAsync<JsonElement>($"/api/tasks/{Uri.EscapeDataString(taskId)}");
            }
            catch (GrampsApiException)
            {
                return (TaskState.Pending, null);
            }

            var state = ReadString(status, "state")?.ToUpperInvariant();
            var lifecycle = ReadString(status, "status")?.ToLowerInvariant();
            if (state == "SUCCESS" || lifecycle == "succeeded")
                return (TaskState.Succeeded, null);
            if (state is "FAILURE" or "REVOKED" || lifecycle is "failed" or "lost")
                return (TaskState.Failed, ReadString(status, "result") ?? ReadString(status, "info")
                    ?? (lifecycle == "lost" ? "the background worker stopped" : null));
            if (DateTime.UtcNow + pollInterval > deadline)
                return (TaskState.Pending, null);
            await Task.Delay(pollInterval);
        }
    }

    private static string? ReadTaskId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("task", out var task)
                ? ReadString(task, "id")
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The undo's own transaction: the newest after the undone one that carries its message, or on servers
    /// that ignore the message, the same records.
    /// </summary>
    private static async Task<int?> FindUndoTransactionAsync(GrampsApiClient client, Plan plan, string message)
    {
        try
        {
            var latest = await client.GetPagedListAsync<GrampsTransaction>(
                "/api/transactions/history/?page=1&pagesize=10&sort=-id");
            var records = plan.Changes.Select(c => (c.Class, c.Handle)).ToHashSet();
            return (latest.Objects ?? [])
                .Where(t => t.Id > plan.Transaction.Id)
                .FirstOrDefault(t => t.Description?.Trim() == message
                                     || (t.Changes ?? [])
                                         .Where(c => c.ObjClass?.Trim() != ReferenceClass)
                                         .Select(c => (c.ObjClass?.Trim() ?? "", c.ObjHandle?.Trim() ?? ""))
                                         .ToHashSet().SetEquals(records))
                ?.Id;
        }
        catch (GrampsApiException)
        {
            return null;
        }
    }

    private static string UndoMessage(GrampsTransaction transaction)
    {
        var description = transaction.Description?.Trim();
        if (string.IsNullOrEmpty(description))
            return $"Undo transaction {transaction.Id}";
        if (description.Length > MaxDescriptionInMessage)
            description = description[..(MaxDescriptionInMessage - 1)].TrimEnd() + "…";
        return $"Undo transaction {transaction.Id}: {description}";
    }

    private static bool IsObjectChanged(string? text) =>
        text?.Contains("Object has changed", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ReadString(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string FormatServerConflict(GrampsUndoConflict conflict, IReadOnlyList<Change> changes, Names names)
    {
        var handle = conflict.Handle?.Trim() ?? "";
        var record = Describe(SearchFormatter.CollectionOf(conflict.ObjectClass) ?? "", handle, names, conflict.ObjectClass);
        var kind = changes.FirstOrDefault(c => c.Handle == handle)?.Kind;
        return conflict.ConflictType switch
        {
            "object_changed" when kind == Added => $"{record} was changed or deleted after this transaction added it.",
            "object_changed" => $"{record} was changed or deleted after this transaction.",
            "object_exists" => $"{record} exists again, so the record this transaction deleted cannot be restored.",
            _ => $"{record}: {conflict.Description?.Trim() ?? "could not be checked"}."
        };
    }

    private static string Describe(Change change, Names names) =>
        Describe(change.Collection, change.Handle, names, change.Class);

    /// <summary>
    /// "Note N0012: [General] Text [handle: h]", without the Gramps ID or the label when it is not known.
    /// <paramref name="forUser"/> leaves out the handle when the ID or the label names the record.
    /// </summary>
    private static string Describe(string collection, string handle, Names names, string? className = null,
        bool forUser = false)
    {
        var sb = new StringBuilder(className?.Trim() is { Length: > 0 } cls ? cls : ClassOf(collection));
        var named = false;
        if (names.GrampsIds.TryGetValue(handle, out var grampsId))
        {
            sb.Append(' ').Append(grampsId);
            named = true;
        }
        if (names.Labels.TryGetValue(handle, out var label))
        {
            sb.Append(": ").Append(label);
            named = true;
        }
        return forUser && named ? sb.ToString() : sb.Append($" [handle: {handle}]").ToString();
    }

    private static string ClassOf(string collection) => collection switch
    {
        "people" => "Person",
        "families" => "Family",
        "events" => "Event",
        "places" => "Place",
        "sources" => "Source",
        "citations" => "Citation",
        "notes" => "Note",
        "media" => "Media",
        "repositories" => "Repository",
        "tags" => "Tag",
        _ => "Object"
    };

    private static string Header(int transactionId, string action, int? conflicts = null,
        int? undoTransaction = null, string? task = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("type: Transaction");
        sb.AppendLine($"action: {action}");
        sb.AppendLine($"transaction: {transactionId}");
        if (undoTransaction is { } undo)
            sb.AppendLine($"undo_transaction: {undo}");
        if (task is not null)
            sb.AppendLine($"task: {task}");
        if (conflicts is { } count)
            sb.AppendLine($"conflicts: {count}");
        sb.AppendLine("---");
        return sb.ToString();
    }

    /// <summary>One line per record, verbs by what undoing its change does.</summary>
    private static void AppendChanges(StringBuilder sb, Plan plan, bool done)
    {
        foreach (var change in plan.Changes.Take(SystemFormatter.MaxChangesShownPerTransaction))
        {
            var verb = (change.Kind, done) switch
            {
                (Added, true) => "Deleted",
                (Added, false) => "Delete",
                (Updated, true) => "Restored the earlier version of",
                (Updated, false) => "Restore the earlier version of",
                (_, true) => "Restored the deleted",
                _ => "Restore the deleted"
            };
            sb.AppendLine($"   {verb} {Describe(change, plan.Names)}");
        }

        if (plan.Changes.Count > SystemFormatter.MaxChangesShownPerTransaction)
            sb.AppendLine($"   … (+{plan.Changes.Count - SystemFormatter.MaxChangesShownPerTransaction} more records)");
    }

    private static void AppendConflicts(StringBuilder sb, Plan plan, string title)
    {
        if (plan.Conflicts.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"{title} ({plan.Conflicts.Count}):");
            foreach (var conflict in plan.Conflicts)
                sb.AppendLine($"  • {conflict}");
        }

        if (!plan.LinksChecked)
        {
            sb.AppendLine();
            sb.AppendLine($"Links were not checked for a transaction of more than {MaxCheckedRecords} records; " +
                          "Gramps Web checked only for later changes to them.");
        }
    }

    private static string Summary(Plan plan) =>
        $"transaction {plan.Transaction.Id} ({SystemFormatter.FormatTransactionSummary(plan.Transaction)})";

    private static string FormatChecked(Plan plan, bool force)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "checked", plan.Conflicts.Count));
        sb.AppendLine($"Nothing was changed. Undoing {Summary(plan)} would:");
        AppendChanges(sb, plan, done: false);
        AppendConflicts(sb, plan, "Conflicts");
        sb.AppendLine();
        if (plan.Conflicts.Count > 0)
            sb.AppendLine(force
                ? "With force=true the undo would overwrite those later changes and leave such links dangling."
                : ConflictAdvice);
        else
            sb.AppendLine("No conflicts: after the user confirms, undo_change without dryRun applies it.");
        return sb.ToString();
    }

    private const string ConflictAdvice =
        "Undo the later transactions that touched these records first, newest first (get_recent_changes lists them), " +
        "or pass force=true only after the user separately confirms overwriting those changes and leaving such links dangling.";

    private static string FormatRefused(Plan plan)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "refused", plan.Conflicts.Count));
        sb.AppendLine($"Nothing was changed: undoing {Summary(plan)} would overwrite or break later changes. It would:");
        AppendChanges(sb, plan, done: false);
        AppendConflicts(sb, plan, "Conflicts");
        sb.AppendLine();
        sb.AppendLine(ConflictAdvice);
        return sb.ToString();
    }

    private static string FormatChangedMeanwhile(Plan plan)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "refused"));
        sb.AppendLine($"Nothing was changed: Gramps Web refused to undo {Summary(plan)} because a record it would " +
                      "write no longer matches this transaction.");
        sb.AppendLine("A record changed after the check: run undo_change with dryRun to see the conflicts.");
        return sb.ToString();
    }

    private static string FormatChangedWhileDeciding(Plan plan)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "refused", plan.Conflicts.Count));
        sb.AppendLine($"Nothing was changed: the records of {Summary(plan)} or their conflicts changed while the user " +
                      "was deciding. Check again with dryRun and ask the user before calling again.");
        return sb.ToString();
    }

    /// <summary>
    /// The confirmation question in plain text, as clients show it: what undoing does to each record,
    /// and with force the conflicts it overrides. Records are named without handles. The first line counts the
    /// conflicts and the records follow at once: Claude Code shows only the first three lines of a question.
    /// </summary>
    private static string FormatQuestion(Plan plan, bool force)
    {
        var overrides = force && plan.Conflicts.Count > 0;
        var sb = new StringBuilder($"Undo {Summary(plan)}");
        if (overrides)
            sb.Append($" and override {plan.Conflicts.Count} {(plan.Conflicts.Count == 1 ? "conflict" : "conflicts")}");
        sb.AppendLine("?");
        foreach (var change in plan.Changes.Take(SystemFormatter.MaxChangesShownPerTransaction))
        {
            var verb = change.Kind switch
            {
                Added => "Delete",
                Updated => "Restore the earlier version of",
                _ => "Restore the deleted"
            };
            sb.AppendLine($"  • {verb} {Describe(change.Collection, change.Handle, plan.Names, change.Class, forUser: true)}");
        }

        if (plan.Changes.Count > SystemFormatter.MaxChangesShownPerTransaction)
            sb.AppendLine($"  • … and {plan.Changes.Count - SystemFormatter.MaxChangesShownPerTransaction} more records");

        if (overrides)
        {
            sb.AppendLine();
            sb.AppendLine($"Conflicts it will override ({plan.Conflicts.Count}):");
            foreach (var conflict in plan.Conflicts)
                sb.AppendLine($"  • {WithoutHandles(conflict)}");
            sb.AppendLine("Overriding overwrites later changes to these records and may leave links to missing records.");
        }

        sb.AppendLine();
        sb.Append("The undo is a new transaction, which undo_change can revert in turn.");
        return sb.ToString();
    }

    /// <summary>Drops the " [handle: …]" of the records a conflict names.</summary>
    private static string WithoutHandles(string text) => HandleTag().Replace(text, "");

    [GeneratedRegex(@" \[handle: [^\]]+\]")]
    private static partial Regex HandleTag();

    private static string FormatPending(Plan plan, string? taskId, string message)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "pending", task: taskId));
        sb.AppendLine($"Gramps Web is still undoing {Summary(plan)} in the background. Do not call undo_change for it " +
                      $"again: get_recent_changes shows a transaction \"{message}\" once it is done.");
        return sb.ToString();
    }

    private static string FormatUndone(Plan plan, bool force, int? undoTransaction)
    {
        var sb = new StringBuilder(Header(plan.Transaction.Id, "undone", undoTransaction: undoTransaction));
        sb.AppendLine($"Undid {Summary(plan)}:");
        AppendChanges(sb, plan, done: true);
        if (force)
            AppendConflicts(sb, plan, "Forced past conflicts");
        sb.AppendLine();
        sb.AppendLine(undoTransaction is { } undo
            ? $"This undo is transaction {undo}; undo_change(transactionId: {undo}) reverts it."
            : "get_recent_changes lists this undo as a new transaction, which undo_change can revert.");
        return sb.ToString();
    }

    /// <summary>The handle and backlinks of a record (<c>keys=handle,backlinks&amp;backlinks=true</c>).</summary>
    private sealed class BacklinkProbe
    {
        [JsonPropertyName("handle")]
        public string? Handle { get; set; }

        /// <summary>Handles by lower-case class, such as <c>"person": [handles]</c>.</summary>
        [JsonPropertyName("backlinks")]
        public Dictionary<string, string[]?>? Backlinks { get; set; }
    }
}
