using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    static string Stamp() => DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    static void Advance(JsonObject command, string status, string? reason = null)
    {
        command["revision"] = Revision();
        command["status"] = status;
        command["reason"] = reason;
        command["updatedAtMs"] = Now;
        command["updatedAt"] = Stamp();
        command["terminal"] = Terminal(status);
    }

    static async ValueTask<JsonObject> SubmitAsync(AccountState state, string method, JsonObject args,
        HostAutomationActor actor, CancellationToken ct)
    {
        string? previewId = Text(args, "previewId");
        string? mutation = Text(args, "mutationId");
        if (previewId is null || string.IsNullOrWhiteSpace(mutation) || mutation.Length > 128)
            return Error("INVALID_ARGUMENTS", "Provide a preview and a mutation ID.");
        var existing = state.In(AutomationTable.Command).FirstOrDefault(row =>
            SameActor(row, actor) && Text(row, "mutationId") == mutation);
        if (existing is not null)
        {
            if (Text(existing, "previewId") != previewId || Text(existing, "method") != method)
                return Error("CONFLICT", "That mutation ID already identifies another request.");
            return Summary(existing, actor);
        }
        var preview = state.Find(AutomationTable.Preview, previewId);
        if (preview is null || !SameActor(preview, actor) || Long(preview, "expiresAtMs") <= Now)
            return Error("STALE_REVISION", "The preview expired. Make a fresh preview.");
        if (preview["plan"] is not JsonObject payload || (method == "rules.submit") != payload.ContainsKey("template"))
            return Error("INVALID_ARGUMENTS", "Submit the preview through its matching operation.");
        if (!actor.HasCurrentGrant(Required(payload)))
            return Error("PERMISSION_DENIED", "The client no longer has the scopes this preview needs.");

        var submitted = state.In(AutomationTable.Command).FirstOrDefault(row =>
            SameActor(row, actor) && Text(row, "previewId") == previewId && Text(row, "method") == method);
        if (submitted is not null) return Summary(submitted, actor);
        string id = NewId();
        var command = Clone(preview);
        command["id"] = id;
        command["operationId"] = id;
        command["previewId"] = previewId;
        command["mutationId"] = mutation;
        command["method"] = method;
        command["createdAt"] = Stamp();
        Advance(command, "awaiting_approval");
        await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
        var result = Summary(command, actor);
        result["reviewUri"] = "wavee://review/" + id;
        return result;
    }

    static async ValueTask<JsonObject> DecideAsync(AccountState state, string method, JsonObject args,
        HostAutomationActor actor, CancellationToken ct)
    {
        if (actor.Kind == "agent" || !actor.HasCurrentGrant(HostScope.Approve) ||
            (actor.Kind == "cli" && !Flag(args, "interactive")))
            return Error("PERMISSION_DENIED", "Use a local approval surface to review this change.");
        string id = Text(args, "id") ?? "";
        var saved = state.Find(AutomationTable.Command, id);
        if (saved is null) return Error("NOT_FOUND", "That approval is unavailable.");
        if (Text(saved, "revision") != Text(args, "expectedRevision"))
            return Error("STALE_REVISION", "The review changed. Read it again before deciding.");
        if (Text(saved, "status") is not ("awaiting_approval" or "needs_review"))
            return Error("NOT_AVAILABLE", "This operation is already settled or applying.");
        var command = Clone(saved);
        if (method == "approvals.reject" || Long(command, "expiresAtMs") <= Now)
        {
            Advance(command, method == "approvals.reject" ? "rejected" : "expired");
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
            return Summary(command, actor);
        }

        var previous = (JsonObject)command["plan"]!;
        var required = Required(previous);
        if (!Origin(command).HasCurrentGrant(required))
        {
            Advance(command, "revoked", "The requesting client lost a required permission.");
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
            return Summary(command, actor);
        }

        if (Text(previous, "template") == "maintain_queue")
        {
            if (Text(command, "previewId") is not { } previewId || !state.QueueReviews.TryGetValue(previewId, out var binding))
                return Error("STALE_REVISION", "Make a new queue preview for the current listening session.");
            string ruleId = NewId();
            var record = NewRule(command, ruleId);
            if (!MaintainQueue.TryStart(QueueSpec(previous), binding,
                () => Live(state) && Origin(command).HasCurrentGrant(required),
                status => QueueStatus(state, ruleId, status), out var run, out var failure))
                return failure ?? Error("STALE_REVISION", "The listening session changed.");
            if (run is null) return Error("NOT_AVAILABLE", "The queue rule could not start.");
            state.QueueRules[ruleId] = run;
            record["progress"] = run.Current.ToJson();
            command["ruleId"] = ruleId;
            Advance(command, "completed");
            try
            {
                await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Command, id, command),
                    new AutomationWrite(AutomationTable.Rule, ruleId, record)).ConfigureAwait(false);
                await HostRuntime.OnWriterAsync(() => { if (Live(state)) run.Activate(); return true; },
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                await HostRuntime.OnWriterAsync(() => { run.Dispose(); state.QueueRules.Remove(ruleId); return true; },
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            return Summary(command, actor);
        }

        Review fresh;
        try { fresh = await PrepareAsync(state, (JsonObject)command["request"]!, ct).ConfigureAwait(false); }
        catch (ReviewFailure ex) { return Error(ex.Code, ex.Message); }
        if (!JsonNode.DeepEquals(previous, fresh.Plan))
        {
            command["plan"] = fresh.Plan;
            command["summary"] = fresh.Summary;
            command["expiresAtMs"] = Now + (long)PreviewLifetime.TotalMilliseconds;
            Advance(command, "needs_review", "The source, destination or visible effects changed.");
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
            return Summary(command, actor);
        }

        bool approved = await HostRuntime.OnWriterAsync(() =>
            Live(state) && Origin(command).HasCurrentGrant(required) && actor.HasCurrentGrant(HostScope.Approve),
            ct).ConfigureAwait(false);
        if (!approved) return Error("PERMISSION_DENIED", "Approval or the requesting grant changed.");
        command["approvedBy"] = actor.Label;
        Advance(command, "approved");
        await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
        await HostRuntime.OnWriterAsync(() => { state.NextScan = 0; state.Dirty = true; return true; },
            CancellationToken.None).ConfigureAwait(false);
        return Summary(command, actor);
    }

    static JsonObject NewRule(JsonObject command, string id)
    {
        var rule = Clone(command);
        rule["id"] = id;
        rule["ruleId"] = id;
        rule["template"] = Text(command["plan"] as JsonObject, "template");
        rule["createdAt"] = Stamp();
        rule.Remove("expiresAtMs");
        Advance(rule, "active");
        return rule;
    }

    static void QueueStatus(AccountState state, string id, MaintainQueue.Status status)
    {
        if (!Live(state)) return;
        _ = SaveQueueStatusAsync(state, id, status);
    }

    static async Task SaveQueueStatusAsync(AccountState state, string id, MaintainQueue.Status status)
    {
        try
        {
            await state.Serial.WaitAsync(state.Lifetime.Token).ConfigureAwait(false);
            try
            {
                var next = await HostRuntime.OnWriterAsync(() =>
                {
                    var old = state.Find(AutomationTable.Rule, id);
                    if (!Live(state) || old is null || Text(old, "status") is "stopped" or "expired" ||
                        JsonNode.DeepEquals(old["progress"], status.ToJson())) return null;
                    var current = Clone(old);
                    Advance(current, status.State, status.Reason);
                    current["progress"] = status.ToJson();
                    return current;
                }, state.Lifetime.Token).ConfigureAwait(false);
                if (next is not null)
                    await SaveAsync(state, state.Lifetime.Token, new AutomationWrite(AutomationTable.Rule, id, next)).ConfigureAwait(false);
            }
            finally { state.Serial.Release(); }
        }
        catch (OperationCanceledException) when (state.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (StorageError(ex))
        {
            Log.Warn("automation", "A queue rule status could not be saved (" + ex.GetType().Name + ").");
        }
    }

    static async ValueTask<JsonObject> ControlAsync(AccountState state, string method, JsonObject args,
        HostAutomationActor actor, CancellationToken ct)
    {
        string id = Text(args, "id") ?? "";
        var saved = state.Find(AutomationTable.Rule, id);
        if (saved is null || (!SameActor(saved, actor) && !actor.HasCurrentGrant(HostScope.Approve)))
            return Error("NOT_FOUND", "That rule is unavailable.");
        string? mutation = Text(args, "mutationId");
        if (string.IsNullOrWhiteSpace(mutation)) return Error("INVALID_ARGUMENTS", "Provide a mutation ID.");
        string? expectedRevision = Text(args, "expectedRevision");
        string controlId = "control:" + Fingerprint([actor.Kind, actor.Id, id, mutation]);
        if (state.Find(AutomationTable.Command, controlId) is { } prior)
            return Text(prior, "method") == method && Text(prior, "expectedRevision") == expectedRevision &&
                prior["result"] is JsonObject result
                ? Clone(result) : Error("CONFLICT", "The mutation ID was reused.");
        if (Text(saved, "revision") != expectedRevision)
            return Error("STALE_REVISION", "Read the current rule before changing it.");
        if (Text(saved, "status") is "stopped" or "expired" or "completed")
            return Error("NOT_AVAILABLE", "This rule is already settled.");
        var next = Clone(saved);
        if (Text(next, "template") == "maintain_queue")
        {
            if (!state.QueueRules.TryGetValue(id, out var run))
                return Error("STALE_REVISION", "This listening-session rule expired with its host.");
            switch (method)
            {
                case "rules.pause": run.Pause(); break;
                case "rules.resume":
                    if (run.Resume() is { } failure) return failure;
                    break;
                case "rules.stop": run.Dispose(); break;
                case "rules.reconcile": run.Reconcile(); break;
            }
            next["progress"] = run.Current.ToJson();
            Advance(next, method == "rules.stop" ? "stopped" : run.Current.State, run.Current.Reason);
        }
        else
        {
            string status = method switch
            {
                "rules.stop" => "stopped",
                "rules.pause" => "paused",
                _ => "active",
            };
            Advance(next, status);
        }
        var reply = Summary(next, actor);
        var receipt = new JsonObject
        {
            ["id"] = controlId, ["method"] = method, ["expectedRevision"] = expectedRevision, ["status"] = "completed",
            ["result"] = Clone(reply), ["updatedAtMs"] = Now,
        };
        await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Rule, id, next),
            new AutomationWrite(AutomationTable.Command, controlId, receipt)).ConfigureAwait(false);
        await HostRuntime.OnWriterAsync(() => { state.NextScan = 0; state.Dirty = true; return true; },
            ct).ConfigureAwait(false);
        return reply;
    }
}
