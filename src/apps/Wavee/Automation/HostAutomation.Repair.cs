using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    static JsonObject RuleSummary(AccountState state, JsonObject rule, HostAutomationActor actor)
    {
        var summary = Summary(rule, actor);
        var targets = RuleRecords(state, AutomationTable.Target, Id(rule));
        var repairs = Objects(targets.Where(target => Flag(target, "repair") || Text(target, "repairReason") is not null)
            .Select(target => new JsonObject
            {
                ["targetId"] = Id(target), ["title"] = actor.Display ? Text(target, "name") : null,
                ["reason"] = Text(target, "repairReason") ?? Text(target, "lastResult"),
                ["actions"] = HostOperations.StringsArray(Text(target, "repairReason") == "moved"
                    ? ["refile", "rebind", "replace"] : ["rebind", "replace"]),
            }));
        if (Flag(rule["progress"] as JsonObject, "newFiltersAvailable") && Text(rule["plan"] as JsonObject, "groupBy") == "liked_filters")
            repairs.Add((JsonNode)new JsonObject
            {
                ["targetId"] = "filters", ["reason"] = "new_filters_available",
                ["actions"] = HostOperations.StringsArray(["adopt_filters"]),
            });
        foreach (var member in state.In(AutomationTable.Membership)
            .Where(row => Text(row, "ruleId") == Id(rule) && Text(row, "status") == "excluded").Take(50))
        {
            string? title = null;
            if (actor.Display && Entities.Ref(EntityId.Parse(Text(member, "uri")!)) is { Kind: EntityKind.Track, IsNone: false } track)
                title = new Track(track.Slot).Title;
            repairs.Add((JsonNode)new JsonObject
            {
                ["targetId"] = RowHandle(state, Id(rule), "exclusion", Id(member)), ["title"] = title,
                ["reason"] = "track_excluded", ["actions"] = HostOperations.StringsArray(["include_again"]),
            });
        }
        summary["repairs"] = repairs;
        return summary;
    }

    static JsonObject NormalizeRepair(AccountState state, JsonObject args, HostAutomationActor actor)
    {
        string ruleId = Text(args, "id") ?? "";
        string targetId = Text(args, "targetId") ?? "";
        var rule = state.Find(AutomationTable.Rule, ruleId);
        if (rule is null || Text(rule, "template") != "group_tracks" ||
            !SameActor(rule, actor) && !actor.HasCurrentGrant(HostScope.Approve))
            throw new ReviewFailure("NOT_FOUND", "That group rule is unavailable.");
        if (Text(rule, "revision") != Text(args, "expectedRevision"))
            throw new ReviewFailure("STALE_REVISION", "Read the current rule before reviewing repairs.");
        string? repair = Text(args, "repair");
        if (repair == "adopt_filters" && targetId == "filters" && Text(rule["plan"] as JsonObject, "groupBy") == "liked_filters")
            return RuleAdjustment(ruleId, repair);
        if (repair == "include_again")
        {
            var member = RuleRecords(state, AutomationTable.Membership, ruleId).FirstOrDefault(row =>
                Text(row, "status") == "excluded" && RowHandle(state, ruleId, "exclusion", Id(row)) == targetId);
            if (member is null) throw new ReviewFailure("STALE_REVISION", "That track exclusion changed.");
            var proposed = RuleAdjustment(ruleId, repair);
            proposed["memberId"] = Id(member);
            return proposed;
        }
        if (state.Find(AutomationTable.Target, targetId) is not { } target || Text(target, "ruleId") != ruleId)
            throw new ReviewFailure("NOT_FOUND", "That managed playlist is unavailable.");
        if (repair is not ("refile" or "rebind" or "replace")) throw Invalid("Choose a repair action.");
        var plan = new JsonObject
        {
            ["template"] = "repair_managed_target", ["repair"] = repair, ["ruleId"] = ruleId,
            ["targetId"] = targetId, ["previousPlaylist"] = Text(target, "playlist"),
        };
        if (repair == "rebind") plan["replacement"] = PlaylistId(Text(args, "replacement"));
        return plan;
    }

    static JsonObject RuleAdjustment(string ruleId, string action) => new()
    {
        ["template"] = "repair_managed_target", ["repair"] = action, ["ruleId"] = ruleId,
    };

    static async Task<Review> PrepareRepairAsync(AccountState state, JsonObject plan, CancellationToken ct)
    {
        if (Text(plan, "repair") is "adopt_filters" or "include_again")
            return await PrepareRuleAdjustmentAsync(state, plan, ct).ConfigureAwait(false);
        string targetId = Text(plan, "targetId")!;
        string ruleId = Text(plan, "ruleId")!;
        var (target, all) = await HostRuntime.OnWriterAsync(() =>
            (state.Find(AutomationTable.Target, targetId), state.In(AutomationTable.Target).ToArray()), ct).ConfigureAwait(false);
        if (target is null || Text(target, "ruleId") != ruleId || Text(target, "playlist") != Text(plan, "previousPlaylist"))
            throw new ReviewFailure("STALE_REVISION", "That managed playlist binding changed.");
        string folder = Text(target, "folder")!;
        var root = await RootAsync(state, ct).ConfigureAwait(false);
        RequireFolder(root, folder);
        string repair = Text(plan, "repair")!;
        string? selected = repair == "refile" ? Text(target, "playlist") : Text(plan, "replacement");
        string? selectedName = null;
        if (selected is not null)
        {
            var playlist = await PlaylistAsync(state, selected, ct).ConfigureAwait(false);
            if (!playlist.IsPrivate || !playlist.VisibilityKnown || !playlist.CanEdit || !playlist.IsOwner)
                throw new ReviewFailure("PERMISSION_DENIED", "Choose a private playlist you own and can edit.");
            if (repair == "rebind" && (Provider.ParentOf(root, selected) != folder ||
                all.Any(row => Id(row) != targetId && Text(row, "playlist") == selected)))
                throw Invalid("Choose an unmanaged playlist already filed in this rule's folder.");
            plan["playlistHead"] = playlist.Head;
            selectedName = playlist.Title;
        }
        plan["rootHead"] = root.Head;
        plan["folder"] = folder;
        return new Review(plan, new JsonObject
        {
            ["template"] = Text(plan, "template"), ["repair"] = repair, ["name"] = selectedName ?? Text(target, "name"),
            ["private"] = true, ["preserveManualRows"] = true, ["affected"] = 1,
        });
    }

    static async Task ApplyRepairAsync(AccountState state, JsonObject command, JsonObject plan, CancellationToken ct)
    {
        if (Text(plan, "repair") is "adopt_filters" or "include_again")
        {
            await ApplyRuleAdjustmentAsync(state, command, plan, ct).ConfigureAwait(false);
            return;
        }
        string targetId = Text(plan, "targetId")!;
        string ruleId = Text(plan, "ruleId")!;
        string repair = Text(plan, "repair")!;
        var (storedTarget, storedRule, oldRows) = await HostRuntime.OnWriterAsync(() =>
            (state.Find(AutomationTable.Target, targetId), state.Find(AutomationTable.Rule, ruleId),
                RuleRecords(state, AutomationTable.Membership, ruleId).Where(row => Text(row, "target") == targetId).ToArray()),
            ct).ConfigureAwait(false);
        string code = "ok";
        var writes = new List<AutomationWrite>();
        if (storedTarget is null || storedRule is null || Text(storedTarget, "playlist") != Text(plan, "previousPlaylist"))
            code = "STALE_REVISION";
        else
        {
            var target = Clone(storedTarget);
            if (repair == "refile")
            {
                var result = await ProviderCall(state, (account, token) => Provider.PlacePlaylistAsync(account,
                    Text(plan, "rootHead")!, Text(target, "playlist")!, Text(target, "folder")!, token), ct, command)
                    .ConfigureAwait(false);
                code = result.Code;
            }
            else if (repair == "rebind")
            {
                try
                {
                    var verified = await PrepareRepairAsync(state, Clone((JsonObject)command["request"]!), ct).ConfigureAwait(false);
                    if (!JsonNode.DeepEquals(verified.Plan, plan)) code = "STALE_REVISION";
                    else { target["playlist"] = Text(plan, "replacement"); target["phase"] = 3; }
                }
                catch (ReviewFailure ex) { code = ex.Code; }
            }
            else
            {
                target["playlist"] = Provider.NewPlaylistId();
                target["phase"] = 0;
                target.Remove("head");
            }
            if (code == "ok")
            {
                target.Remove("repairReason");
                target.Remove("retryAtMs");
                target["repair"] = false;
                target["attempts"] = 0;
                writes.Add(new AutomationWrite(AutomationTable.Target, targetId, target));
                if (repair != "refile")
                    foreach (var row in oldRows)
                        writes.Add(new AutomationWrite(AutomationTable.Membership, Id(row), null));
                writes.Add(new AutomationWrite(AutomationTable.Work, targetId + "/append", null));
                writes.Add(new AutomationWrite(AutomationTable.Work, targetId + "/remove", null));
                var rule = Clone(storedRule);
                Advance(rule, "active");
                writes.Add(new AutomationWrite(AutomationTable.Rule, ruleId, rule));
            }
        }
        Advance(command, code == "ok" ? "completed" : "needs_attention", code == "ok" ? null : code);
        writes.Add(new AutomationWrite(AutomationTable.Command, Id(command), command));
        await SaveAsync(state, CancellationToken.None, writes.ToArray()).ConfigureAwait(false);
        if (code == "ok") await ContinueAsync(state).ConfigureAwait(false);
    }

    static async Task<Review> PrepareRuleAdjustmentAsync(AccountState state, JsonObject plan, CancellationToken ct)
    {
        string ruleId = Text(plan, "ruleId")!;
        string action = Text(plan, "repair")!;
        var (rule, filters, member) = await HostRuntime.OnWriterAsync(() =>
            (state.Find(AutomationTable.Rule, ruleId), GroupTracks.Filters(),
                state.Find(AutomationTable.Membership, Text(plan, "memberId") ?? "")), ct).ConfigureAwait(false);
        if (rule is null || Text(rule, "status") is "stopped" or "revoked")
            throw new ReviewFailure("STALE_REVISION", "The rule was stopped or its grant changed.");
        var liked = await LikedAsync(state, ct).ConfigureAwait(false);
        var summary = new JsonObject { ["template"] = Text(plan, "template"), ["repair"] = action, ["preserveManualRows"] = true };
        plan["likedHead"] = liked.Head;
        if (action == "adopt_filters")
        {
            var set = Objects(filters.Select(filter => new JsonObject { ["token"] = filter.Token, ["title"] = filter.Title }));
            if (filters.Length == 0 || JsonNode.DeepEquals(set, ((JsonObject)rule["plan"]!)["filters"]))
                throw new ReviewFailure("NOT_AVAILABLE", "The current Liked Songs filter set has already been reviewed.");
            plan["filters"] = set;
            summary["name"] = Text(rule["summary"] as JsonObject, "name");
            summary["affected"] = liked.Tracks.Length;
            summary["buckets"] = Objects(filters.Select(filter => new JsonObject { ["title"] = filter.Title }));
        }
        else
        {
            if (member is null || Text(member, "status") != "excluded" || Text(member, "ruleId") != ruleId ||
                !liked.Tracks.Contains(Text(member, "uri"), StringComparer.Ordinal))
                throw new ReviewFailure("STALE_REVISION", "That track is no longer excluded from a liked group.");
            summary["affected"] = 1;
            summary["name"] = await HostRuntime.OnWriterAsync(() =>
                Entities.Ref(EntityId.Parse(Text(member, "uri")!)) is { Kind: EntityKind.Track, IsNone: false } track
                    ? new Track(track.Slot).Title : null, ct).ConfigureAwait(false);
        }
        return new Review(plan, summary);
    }

    static async Task ApplyRuleAdjustmentAsync(AccountState state, JsonObject command, JsonObject plan, CancellationToken ct)
    {
        string id = Text(plan, "ruleId")!;
        string code = "ok";
        var writes = new List<AutomationWrite>();
        try
        {
            var observed = await PrepareRuleAdjustmentAsync(state, Clone((JsonObject)command["request"]!), ct).ConfigureAwait(false);
            if (!JsonNode.DeepEquals(observed.Plan, plan)) throw new ReviewFailure("STALE_REVISION", "The source changed again.");
            var previous = await HostRuntime.OnWriterAsync(() => state.Find(AutomationTable.Rule, id), ct).ConfigureAwait(false);
            if (previous is null || !await CanApplyAsync(state, command, ct).ConfigureAwait(false))
                throw new ReviewFailure("PERMISSION_DENIED", "The rule or its grant changed.");
            var rule = Clone(previous);
            if (Text(plan, "repair") == "adopt_filters")
                ((JsonObject)rule["plan"]!)["filters"] = plan["filters"]!.DeepClone();
            else
                writes.Add(new AutomationWrite(AutomationTable.Membership, Text(plan, "memberId")!, null));
            Advance(rule, Text(previous, "status") == "paused" ? "paused" : "active");
            writes.Add(new AutomationWrite(AutomationTable.Rule, id, rule));
        }
        catch (ReviewFailure ex) { code = ex.Code; }
        Advance(command, code == "ok" ? "completed" : "needs_attention", code == "ok" ? null : code);
        writes.Add(new AutomationWrite(AutomationTable.Command, Id(command), command));
        await SaveAsync(state, CancellationToken.None, writes.ToArray()).ConfigureAwait(false);
        if (code == "ok") await ContinueAsync(state).ConfigureAwait(false);
    }
}
