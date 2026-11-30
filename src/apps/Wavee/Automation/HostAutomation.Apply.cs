using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    static async Task TickAsync(AccountState state)
    {
        CancellationToken ct = state.Lifetime.Token;
        try
        {
            await state.Loaded.ConfigureAwait(false);
            await state.Serial.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var jobs = await HostRuntime.OnWriterAsync(() =>
                {
                    if (!Live(state) || state.StorageFault) return (Array.Empty<JsonObject>(), Array.Empty<JsonObject>());
                    return (state.In(AutomationTable.Command).Select(Clone).ToArray(),
                        state.In(AutomationTable.Rule).Select(Clone).ToArray());
                }, ct).ConfigureAwait(false);

                foreach (var command in jobs.Item1)
                {
                    if (Text(command, "status") is not ("awaiting_approval" or "needs_review")) continue;
                    string? disposition = Long(command, "expiresAtMs") <= Now ? "expired" : null;
                    if (disposition is null && !await CanApplyAsync(state, command, ct).ConfigureAwait(false)) disposition = "revoked";
                    if (disposition is null) continue;
                    Advance(command, disposition);
                    await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, Id(command), command)).ConfigureAwait(false);
                }

                var ready = jobs.Item1.Where(row => (Text(row, "status") is "approved" or "working" or "retrying")
                        && (Text(row, "ruleId") is null || Text(row["plan"] as JsonObject, "template") != "group_tracks")
                        && Long(row, "retryAtMs") <= Now)
                    .OrderBy(row => Long(row, "updatedAtMs")).FirstOrDefault();
                var expired = await HostRuntime.OnWriterAsync(() =>
                    state.In(AutomationTable.Preview).Where(row => Long(row, "expiresAtMs") + 86_400_000 < Now)
                        .Select(row => new AutomationWrite(AutomationTable.Preview, Id(row), null))
                        .Concat(jobs.Item1.Where(row => Terminal(Text(row, "status")) &&
                                Long(row, "updatedAtMs") + 86_400_000 < Now)
                            .Select(row => new AutomationWrite(AutomationTable.Command, Id(row), null)))
                        .Take(128).ToArray(), ct).ConfigureAwait(false);
                if (expired.Length != 0) await SaveAsync(state, ct, expired).ConfigureAwait(false);
                if (ready is not null)
                {
                    await ApplyCommandAsync(state, ready, ct).ConfigureAwait(false);
                    await ContinueAsync(state).ConfigureAwait(false);
                    return;
                }

                foreach (var rule in jobs.Item2)
                {
                    if (Terminal(Text(rule, "status"))) continue;
                    if (Text(rule, "template") == "maintain_queue")
                    {
                        bool running = await HostRuntime.OnWriterAsync(() => state.QueueRules.ContainsKey(Id(rule)), ct).ConfigureAwait(false);
                        if (running) continue;
                        Advance(rule, "expired", "The original listening session ended.");
                        await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Rule, Id(rule), rule)).ConfigureAwait(false);
                        continue;
                    }
                    if (Text(rule, "status") is "paused" or "needs_attention" || Long(rule, "retryAtMs") > Now) continue;
                    await ReconcileGroupAsync(state, rule, ct).ConfigureAwait(false);
                }
            }
            finally { state.Serial.Release(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (StorageError(ex))
        {
            Log.Warn("automation", "Automation reconciliation storage failed (" + ex.GetType().Name + ").");
        }
        catch (Exception ex)
        {
            Log.Warn("automation", "Automation reconciliation stopped this pass (" + ex.GetType().Name + ").");
        }
        finally
        {
            await HostRuntime.OnWriterAsync(() =>
            {
                state.Scanning = false;
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    static Task<bool> CanApplyAsync(AccountState state, JsonObject job, CancellationToken ct)
        => HostRuntime.OnWriterAsync(() => Live(state) && job["plan"] is JsonObject plan &&
            Origin(job).HasCurrentGrant(Required(plan)), ct);

    static async Task ApplyCommandAsync(AccountState state, JsonObject command, CancellationToken ct)
    {
        string id = Id(command);
        var plan = (JsonObject)command["plan"]!;
        if (!await CanApplyAsync(state, command, ct).ConfigureAwait(false))
        {
            Advance(command, "revoked", "The requesting client lost a required permission.");
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
            return;
        }
        if (Text(plan, "template") == "group_tracks")
        {
            string ruleId = NewId();
            var rule = NewRule(command, ruleId);
            command["ruleId"] = ruleId;
            Advance(command, "working");
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command),
                new AutomationWrite(AutomationTable.Rule, ruleId, rule)).ConfigureAwait(false);
            return;
        }
        if (Text(plan, "template") == "repair_managed_target")
        {
            await ApplyRepairAsync(state, command, plan, ct).ConfigureAwait(false);
            return;
        }

        JsonObject? persisted = await HostRuntime.OnWriterAsync(() => state.Find(AutomationTable.Work, id), ct).ConfigureAwait(false);
        var work = persisted is not null ? Clone(persisted) : new JsonObject { ["id"] = id, ["step"] = 0, ["attempts"] = 0 };
        string action = Text(plan, "action")!;
        if (persisted is null)
        {
            if (action == "create_folder") work["target"] = Provider.NewFolderId();
            if (action == "create_playlist") work["target"] = Provider.NewPlaylistId();
            if (action == "add_playlist_items")
                work["rows"] = Objects(ArrayOf(plan, "tracks").Select(uri =>
                    new JsonObject { ["uri"] = uri, ["uid"] = Provider.NewItemId() }));
        }
        Advance(command, "working");
        await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Command, id, command),
            new AutomationWrite(AutomationTable.Work, id, work)).ConfigureAwait(false);

        string code = "ok";
        int httpStatus = 0;
        bool finished = true;
        string? parent = Text(plan, "parent");
        string head = Text(work, "head") ?? Text(plan, "rootHead") ?? Text(plan, "playlistHead") ?? Text(plan, "likedHead") ?? "";
        string target = Text(work, "target") ?? Text(plan, "playlist") ?? "";
        int step = Int(work, "step");
        switch (action)
        {
            case "create_folder":
                (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.CreateFolderAsync(account,
                    head, target, Text(plan, "name")!, parent, token), ct, command)).ConfigureAwait(false);
                break;
            case "create_playlist" when step == 0:
                {
                    var result = await ProviderCall(state, (account, token) => Provider.CreatePlaylistAsync(account,
                        target, Text(plan, "name")!, token), ct, command).ConfigureAwait(false);
                    code = result.Code; httpStatus = result.HttpStatus;
                    if (result.Ok)
                    {
                        work["head"] = result.Value!.Head;
                        work["step"] = 1;
                        finished = false;
                    }
                    break;
                }
            case "create_playlist" when step == 1:
                (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.SetPrivateAsync(account,
                    target, head, token), ct, command)).ConfigureAwait(false);
                if (code == "ok")
                {
                    work["step"] = 2;
                    work.Remove("head");
                    finished = false;
                }
                break;
            case "create_playlist":
                {
                    try
                    {
                        var root = await RootAsync(state, ct).ConfigureAwait(false);
                        if (parent is not null) RequireFolder(root, parent);
                        (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.PlacePlaylistAsync(
                            account, root.Head, target, parent, token), ct, command)).ConfigureAwait(false);
                    }
                    catch (ReviewFailure ex) { code = ex.Code; }
                    break;
                }
            case "file_playlists":
                (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.PlacePlaylistsAsync(
                    account, head, ArrayOf(plan, "playlists"), parent!, token), ct, command)).ConfigureAwait(false);
                break;
            case "add_playlist_items":
            case "remove_playlist_items":
                {
                    var rows = (action == "add_playlist_items" ? work["rows"] : plan["rows"]) as JsonArray;
                    var items = rows?.OfType<JsonObject>().Select(row => new PlaylistMember(Text(row, "uri")!, Text(row, "uid")!)).ToArray() ?? [];
                    (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.EditReviewedRowsAsync(
                        account, head, target, items, action == "add_playlist_items", Flag(plan, "private"), token),
                        ct, command)).ConfigureAwait(false);
                    break;
                }
            case "save_tracks":
            case "unsave_tracks":
                (code, httpStatus) = await ResultAsync(ProviderCall(state, (account, token) => Provider.SaveTracksAsync(account, head,
                    ArrayOf(plan, "tracks"), action == "save_tracks", id, token), ct, command)).ConfigureAwait(false);
                break;
            default: code = "INVALID_ARGUMENTS"; break;
        }

        if (code == "ok")
        {
            work["attempts"] = 0;
            work["settled"] = finished;
            Advance(command, finished ? "completed" : "working");
        }
        else
        {
            int attempts = Int(work, "attempts") + 1;
            work["attempts"] = attempts;
            bool retry = code is "OUTCOME_UNKNOWN" or "SOURCE_INCOMPLETE" or "waiting_for_source" || httpStatus == 429;
            if (retry && attempts <= 5)
            {
                command["retryAtMs"] = Now + (httpStatus == 429 ? 60_000L : (1L << attempts) * 1000L) +
                    Random.Shared.Next(100, 750);
                Advance(command, "retrying", code);
            }
            else Advance(command, code is "OUTCOME_UNKNOWN" or "STALE_REVISION" or "REPAIR_REQUIRED"
                ? "needs_attention" : "failed", code);
        }
        await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Work, id, work),
            new AutomationWrite(AutomationTable.Command, id, command)).ConfigureAwait(false);
    }

    static async Task<(string Code, int Http)> ResultAsync<T>(Task<Provider.Receipt<T>> call) where T : class
    {
        var receipt = await call.ConfigureAwait(false);
        return (receipt.Code, receipt.HttpStatus);
    }
}
