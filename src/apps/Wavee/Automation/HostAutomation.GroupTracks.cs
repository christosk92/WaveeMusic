using System.Globalization;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    const int TargetCapacity = 9_000;
    const int GroupBatch = 100;

    sealed record Destination(string Key, string Bucket, int Part, string Name, string[] Desired);
    sealed record ObservedDestination(Destination Target, JsonObject Record, Provider.PlaylistSnapshot Snapshot);

    static async Task ReconcileGroupAsync(AccountState state, JsonObject rule, CancellationToken ct)
    {
        string id = Id(rule);
        if (!await CanApplyAsync(state, rule, ct).ConfigureAwait(false))
        {
            await GroupStatusAsync(state, rule, "revoked", "The requesting client lost a required scope.", ct).ConfigureAwait(false);
            return;
        }
        var plan = (JsonObject)rule["plan"]!;
        try
        {
            var source = await LikedAsync(state, ct).ConfigureAwait(false);
            var root = await RootAsync(state, ct).ConfigureAwait(false);
            var folder = await GroupFolderAsync(state, rule, plan, root, ct).ConfigureAwait(false);
            if (folder is null) return;

            var pinned = ((JsonArray?)plan["filters"])?.OfType<JsonObject>().Select(row =>
                new GroupTracks.Filter(Text(row, "token")!, Text(row, "title")!)).ToArray() ?? [];
            var capture = await HostRuntime.OnWriterAsync(() =>
                (GroupTracks.Capture(source.Tracks), GroupTracks.Filters(),
                    RuleRecords(state, AutomationTable.Target, id), RuleRecords(state, AutomationTable.Membership, id),
                    RuleRecords(state, AutomationTable.SourceMember, id), state.Find(AutomationTable.Checkpoint, id),
                    RuleRecords(state, AutomationTable.Work, id)), ct)
                .ConfigureAwait(false);
            var facts = GroupTracks.Assign(capture.Item1, pinned, Text(plan, "groupBy")!, Flag(plan, "genreOnly"));
            var targets = PlaceGroups(id, pinned, facts, capture.Item3, capture.Item4);
            var liked = new HashSet<string>(source.Tracks, StringComparer.Ordinal);
            await CommitSourceAsync(state, id, source, capture.Item5, capture.Item6, ct).ConfigureAwait(false);

            var observed = new List<ObservedDestination>();
            int broken = 0;
            foreach (var target in targets)
            {
                var record = capture.Item3.FirstOrDefault(row => Id(row) == target.Key);
                if (record is null)
                {
                    if (target.Desired.Length == 0) continue;
                    record = new JsonObject
                    {
                        ["id"] = target.Key, ["ruleId"] = id, ["bucket"] = target.Bucket, ["part"] = target.Part,
                        ["name"] = target.Name, ["playlist"] = Provider.NewPlaylistId(), ["folder"] = folder, ["phase"] = 0,
                    };
                    await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Target, target.Key, record)).ConfigureAwait(false);
                }
                if (Int(record, "phase") < 3)
                {
                    bool dispatched = await AdvanceTargetAsync(state, rule, record, root, ct).ConfigureAwait(false);
                    if (dispatched) return;
                    broken++;
                    continue;
                }
                string playlistId = Text(record, "playlist")!;
                if (Provider.ParentOf(root, playlistId) != folder)
                {
                    await RememberRepairAsync(state, record, "moved", ct).ConfigureAwait(false);
                    broken++;
                    continue;
                }
                try
                {
                    var playlist = await PlaylistAsync(state, playlistId, ct).ConfigureAwait(false);
                    if (!playlist.CanEdit || !playlist.IsOwner || !playlist.IsPrivate || !playlist.VisibilityKnown)
                    {
                        await RememberRepairAsync(state, record, "visibility_or_access_changed", ct).ConfigureAwait(false);
                        broken++;
                        continue;
                    }
                    if (Text(record, "repairReason") is not null)
                        await RememberRepairAsync(state, record, null, ct).ConfigureAwait(false);
                    observed.Add(new ObservedDestination(target, record, playlist));
                }
                catch (ReviewFailure ex)
                {
                    if (ex.Code is "NOT_FOUND" or "PERMISSION_DENIED")
                        await RememberRepairAsync(state, record, "missing_or_unavailable", ct).ConfigureAwait(false);
                    broken++;
                }
            }

            var satisfied = new HashSet<string>(StringComparer.Ordinal);
            var desiredTarget = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var target in targets)
                foreach (string uri in target.Desired) desiredTarget[uri] = target.Key;

            foreach (var destination in observed)
            {
                var target = destination.Target;
                var snapshot = destination.Snapshot;
                var known = MembersOf(capture.Item4, target.Key);
                var present = snapshot.Items.GroupBy(row => row.Uri, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
                var changes = new List<AutomationWrite>();
                var add = new List<string>();
                foreach (string uri in target.Desired)
                {
                    known.TryGetValue(uri, out JsonObject? member);
                    if (Text(member, "status") == "excluded") continue;
                    if (Text(member, "status") == "owned" && Text(member, "uid") is { } uid &&
                        !(present.GetValueOrDefault(uri)?.Any(row => row.ItemId == uid) ?? false))
                    {
                        var exclusion = MemberRecord(id, target.Key, uri, "excluded");
                        changes.Add(new AutomationWrite(AutomationTable.Membership, Id(exclusion), exclusion));
                        continue;
                    }
                    if (present.ContainsKey(uri))
                    {
                        satisfied.Add(uri);
                        if (member is null)
                        {
                            var external = MemberRecord(id, target.Key, uri, "external");
                            changes.Add(new AutomationWrite(AutomationTable.Membership, Id(external), external));
                        }
                    }
                    else if (add.Count < GroupBatch) add.Add(uri);
                }
                if (changes.Count != 0) await SaveAsync(state, ct, changes.ToArray()).ConfigureAwait(false);
                if (add.Count != 0 || HasUnsettled(capture.Item7, target.Key + "/append"))
                {
                    if (await ApplyMembershipAsync(state, rule, destination, source, add, remove: false, ct).ConfigureAwait(false)) return;
                    broken++;
                }
            }

            foreach (var destination in observed)
            {
                var target = destination.Target;
                var membership = MembersOf(capture.Item4, target.Key);
                var remove = membership.Values.Where(row => Text(row, "status") == "owned" &&
                    Text(row, "uri") is { } uri &&
                    (!liked.Contains(uri) || desiredTarget.TryGetValue(uri, out string? elsewhere) &&
                        elsewhere != target.Key && satisfied.Contains(uri)))
                    .Where(row => destination.Snapshot.Items.Any(item => item.Uri == Text(row, "uri") && item.ItemId == Text(row, "uid")))
                    .Take(GroupBatch).ToArray();
                if (remove.Length != 0 || HasUnsettled(capture.Item7, target.Key + "/remove"))
                {
                    if (await ApplyMembershipAsync(state, rule, destination, source, remove.Select(row => Text(row, "uri")!).ToArray(),
                        remove: true, ct, remove).ConfigureAwait(false)) return;
                    broken++;
                }
                var obsolete = membership.Values.Where(row => Text(row, "uri") is { } uri && !liked.Contains(uri) &&
                    (Text(row, "status") != "owned" || !destination.Snapshot.Items.Any(item =>
                        item.Uri == uri && item.ItemId == Text(row, "uid"))))
                    .Select(row => new AutomationWrite(AutomationTable.Membership, Id(row), null)).ToArray();
                if (obsolete.Length != 0) await SaveAsync(state, ct, obsolete).ConfigureAwait(false);
            }
            var progress = new JsonObject
            {
                ["tracks"] = source.Tracks.Length, ["verified"] = satisfied.Count, ["managedPlaylists"] = observed.Count,
                ["needsRepair"] = broken, ["metadataPending"] = facts.Count(x => x.Pending),
                ["unresolved"] = facts.Count(x => !x.Playable),
                ["newFiltersAvailable"] = capture.Item2.Any(filter =>
                    !pinned.Any(known => string.Equals(known.Token, filter.Token, StringComparison.OrdinalIgnoreCase))),
            };
            string phase = broken != 0 ? "waiting_for_repair"
                : Text(plan, "mode") == "once" && facts.All(item => !item.Pending) ? "completed" : "active";
            bool commandSettled = broken == 0 && facts.All(item => !item.Pending);
            if (commandSettled)
            {
                var previous = rule["progress"] as JsonObject;
                string? lastVerified = Text(previous, "lastVerifiedAt");
                if (previous is not null)
                {
                    var comparable = Clone(previous);
                    comparable.Remove("lastVerifiedAt");
                    if (!JsonNode.DeepEquals(comparable, progress)) lastVerified = null;
                }
                progress["lastVerifiedAt"] = lastVerified ?? Stamp();
            }
            await GroupStatusAsync(state, rule, phase, broken == 0 ? null : "Review any moved, missing or public destination.",
                ct, progress, commandSettled).ConfigureAwait(false);
        }
        catch (ReviewFailure ex)
        {
            await GroupStatusAsync(state, rule, ex.Code == "REPAIR_REQUIRED" ? "needs_attention" : "waiting_for_source",
                ex.Message, ct).ConfigureAwait(false);
        }
    }

    static JsonObject[] RuleRecords(AccountState state, AutomationTable table, string id) =>
        state.In(table).Where(row => Text(row, "ruleId") == id).Select(Clone).ToArray();

    static Dictionary<string, JsonObject> MembersOf(JsonObject[] members, string target) => members
        .Where(row => Text(row, "target") == target).ToDictionary(row => Text(row, "uri")!, StringComparer.Ordinal);

    static JsonObject MemberRecord(string rule, string target, string uri, string status, string? uid = null) => new()
    {
        ["id"] = target + "/" + uri, ["ruleId"] = rule, ["target"] = target, ["uri"] = uri, ["status"] = status, ["uid"] = uid,
    };

    static Destination[] PlaceGroups(string rule, GroupTracks.Filter[] filters, GroupTracks.Assignment[] desired,
        JsonObject[] existing, JsonObject[] members)
    {
        var result = new List<Destination>();
        var wanted = desired.Where(item => item.Playable).GroupBy(item => item.Bucket, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Uri).ToHashSet(StringComparer.Ordinal),
                StringComparer.OrdinalIgnoreCase);
        foreach (var row in existing) wanted.TryAdd(Text(row, "bucket")!, new HashSet<string>(StringComparer.Ordinal));
        foreach (var (bucket, tracks) in wanted.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var parts = new SortedDictionary<int, List<string>>();
            var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
            string title = bucket == GroupTracks.Other ? "Other" :
                filters.FirstOrDefault(f => string.Equals(f.Token, bucket, StringComparison.OrdinalIgnoreCase)).Title ?? bucket;
            foreach (var target in existing.Where(row => string.Equals(Text(row, "bucket"), bucket, StringComparison.OrdinalIgnoreCase)))
            {
                int part = Int(target, "part");
                parts.Add(part, []);
                byKey.Add(Id(target), part);
            }
            foreach (var member in members)
            {
                string uri = Text(member, "uri")!;
                if (byKey.TryGetValue(Text(member, "target")!, out int part) && tracks.Remove(uri)) parts[part].Add(uri);
            }
            int at = 1;
            foreach (string uri in tracks.Order(StringComparer.Ordinal))
            {
                while (parts.TryGetValue(at, out var full) && full.Count >= TargetCapacity) at++;
                if (!parts.TryGetValue(at, out var use)) parts.Add(at, use = []);
                use.Add(uri);
            }
            foreach (var (part, rows) in parts)
                result.Add(new Destination(rule + "/" + Fingerprint([bucket.ToLowerInvariant()]) + "/" + part.ToString(CultureInfo.InvariantCulture),
                    bucket, part, part == 1 ? title : title + " (" + part.ToString(CultureInfo.InvariantCulture) + ")", rows.ToArray()));
        }
        return result.ToArray();
    }

    static async Task CommitSourceAsync(AccountState state, string ruleId, Provider.LikedSnapshot source,
        JsonObject[] previous, JsonObject? checkpoint, CancellationToken ct)
    {
        string fingerprint = Fingerprint(source.Tracks.Order(StringComparer.Ordinal));
        if (Text(checkpoint, "head") == source.Head && Text(checkpoint, "hash") == fingerprint) return;
        var next = new HashSet<string>(source.Tracks, StringComparer.Ordinal);
        var writes = new List<AutomationWrite>();
        foreach (var row in previous)
            if (!next.Remove(Text(row, "uri")!)) writes.Add(new AutomationWrite(AutomationTable.SourceMember, Id(row), null));
        foreach (string uri in next)
        {
            string id = ruleId + "/" + uri;
            writes.Add(new AutomationWrite(AutomationTable.SourceMember, id,
                new JsonObject { ["id"] = id, ["ruleId"] = ruleId, ["uri"] = uri }));
        }
        writes.Add(new AutomationWrite(AutomationTable.Checkpoint, ruleId,
            new JsonObject { ["head"] = source.Head, ["hash"] = fingerprint, ["count"] = source.Tracks.Length, ["updatedAt"] = Stamp() }));
        await SaveAsync(state, ct, writes.ToArray()).ConfigureAwait(false);
    }

    static async Task<string?> GroupFolderAsync(AccountState state, JsonObject rule, JsonObject plan,
        Provider.RootlistSnapshot root, CancellationToken ct)
    {
        var destination = (JsonObject)plan["destination"]!;
        if (Text(destination, "folder") is { } selected) { RequireFolder(root, selected); return selected; }
        string id = Id(rule);
        string folder = Text(rule, "folder") ?? Provider.NewFolderId();
        if (root.Entries.Any(row => FolderStart(row) && RowFolder(row) == folder))
        {
            if (!Flag(rule, "folderReady"))
            {
                rule["folderReady"] = true;
                await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Rule, id, rule)).ConfigureAwait(false);
            }
            return folder;
        }
        if (Flag(rule, "folderReady")) throw new ReviewFailure("REPAIR_REQUIRED", "The managed folder was removed.");
        string name = Text(destination, "name")!;
        if (root.Entries.Any(row => FolderStart(row) && row.Depth == 0 &&
            string.Equals(row.GroupName, name, StringComparison.OrdinalIgnoreCase)))
            throw new ReviewFailure("REPAIR_REQUIRED", "A different folder now has the approved name.");
        rule["folder"] = folder;
        await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Rule, id, rule)).ConfigureAwait(false);
        var created = await ProviderCall(state, (account, token) => Provider.CreateFolderAsync(account,
            root.Head, folder, name, null, token), ct, rule).ConfigureAwait(false);
        if (!created.Ok) throw ProviderFailure(created.Code, "The managed folder could not be verified.");
        rule["folderReady"] = true;
        await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Rule, id, rule)).ConfigureAwait(false);
        await ContinueAsync(state).ConfigureAwait(false);
        return null;
    }

    static async Task<bool> AdvanceTargetAsync(AccountState state, JsonObject rule, JsonObject record,
        Provider.RootlistSnapshot root, CancellationToken ct)
    {
        if (Long(record, "retryAtMs") > Now || Flag(record, "repair")) return false;
        var next = Clone(record);
        string playlist = Text(next, "playlist")!;
        string folder = Text(next, "folder")!;
        int step = Int(next, "phase");
        string code;
        if (step == 0)
        {
            var created = await ProviderCall(state, (account, token) => Provider.CreatePlaylistAsync(account,
                playlist, Text(next, "name")!, token), ct, rule).ConfigureAwait(false);
            code = created.Code;
            if (created.Ok) next["head"] = created.Value!.Head;
        }
        else if (step == 1)
        {
            var hidden = await ProviderCall(state, (account, token) => Provider.SetPrivateAsync(account,
                playlist, Text(next, "head")!, token), ct, rule).ConfigureAwait(false);
            code = hidden.Code;
            if (hidden.Ok) next["head"] = hidden.Value!.Head;
        }
        else
        {
            RequireFolder(root, folder);
            var filed = await ProviderCall(state, (account, token) => Provider.PlacePlaylistAsync(account,
                root.Head, playlist, folder, token), ct, rule).ConfigureAwait(false);
            code = filed.Code;
        }
        next["phase"] = code == "ok" ? step + 1 : step;
        next["lastResult"] = code;
        int attempts = code == "ok" ? 0 : Int(record, "attempts") + 1;
        next["attempts"] = attempts;
        next["retryAtMs"] = attempts == 0 ? 0 : Now + Math.Min(60, 1 << Math.Min(attempts, 6)) * 1_000L;
        next["repair"] = attempts > 5 || code is "REPAIR_REQUIRED" or "PERMISSION_DENIED" or "NOT_FOUND";
        await SaveAsync(state, CancellationToken.None, new AutomationWrite(AutomationTable.Target, Id(next), next)).ConfigureAwait(false);
        if (code == "ok") await ContinueAsync(state).ConfigureAwait(false);
        return code == "ok" || !Flag(next, "repair");
    }

    static async Task<bool> ApplyMembershipAsync(AccountState state, JsonObject rule, ObservedDestination destination,
        Provider.LikedSnapshot source, IReadOnlyList<string> tracks, bool remove, CancellationToken ct, JsonObject[]? owned = null)
    {
        string target = destination.Target.Key;
        string workId = target + (remove ? "/remove" : "/append");
        var previous = await HostRuntime.OnWriterAsync(() => state.Find(AutomationTable.Work, workId), ct).ConfigureAwait(false);
        var prior = previous is not null && !Flag(previous, "settled") ? previous : null;
        if (Long(prior, "retryAtMs") > Now) return false;
        var wanted = new HashSet<string>(tracks, StringComparer.Ordinal);
        PlaylistMember[] rows = prior?["rows"] is JsonArray recorded
            ? recorded.OfType<JsonObject>().Select(row => new PlaylistMember(Text(row, "uri")!, Text(row, "uid")!)).ToArray()
            : remove ? owned!.Select(row => new PlaylistMember(Text(row, "uri")!, Text(row, "uid")!)).ToArray()
                : tracks.Select(uri => new PlaylistMember(uri, Provider.NewItemId())).ToArray();
        var readback = ExactItemIds(destination.Snapshot);
        var journal = new JsonObject
        {
            ["id"] = workId, ["ruleId"] = Id(rule), ["rows"] = Objects(rows.Select(row =>
                new JsonObject { ["uri"] = row.Uri, ["uid"] = row.ItemId })),
            ["sourceHead"] = source.Head, ["targetHead"] = destination.Snapshot.Head,
        };
        if (rows.Any(row => readback.TryGetValue(row.ItemId, out var uri) && uri != row.Uri))
            throw new ReviewFailure("REPAIR_REQUIRED", "A playlist row identifier now belongs to a different track.");

        string code = "ok";
        var stillNeeded = rows.Where(row => wanted.Contains(row.Uri) &&
            (remove ? readback.ContainsKey(row.ItemId) : !readback.ContainsKey(row.ItemId))).ToArray();
        if (stillNeeded.Length != 0)
        {
            var checkedSource = await LikedAsync(state, ct).ConfigureAwait(false);
            if (checkedSource.Head != source.Head)
            {
                await ContinueAsync(state).ConfigureAwait(false);
                return true;
            }
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Work, workId, journal)).ConfigureAwait(false);
            var result = await ProviderCall(state, (account, token) => remove
                ? Provider.RemoveRowsAsync(account, destination.Snapshot.Head, destination.Snapshot.Id, stillNeeded, token)
                : Provider.AddRowsAsync(account, destination.Snapshot.Head, destination.Snapshot.Id, stillNeeded, token), ct, rule)
                .ConfigureAwait(false);
            code = result.Code;
            if (result.Ok) readback = ExactItemIds(result.Value!);
            if (result.HttpStatus == 429) journal["retryAtMs"] = Now + 60_000;
        }
        var writes = new List<AutomationWrite>();
        foreach (var row in rows)
        {
            if (remove && !readback.ContainsKey(row.ItemId))
                writes.Add(new AutomationWrite(AutomationTable.Membership, target + "/" + row.Uri, null));
            else if (!remove && readback.GetValueOrDefault(row.ItemId) == row.Uri)
            {
                var member = MemberRecord(Id(rule), target, row.Uri, "owned", row.ItemId);
                writes.Add(new AutomationWrite(AutomationTable.Membership, Id(member), member));
            }
        }
        int attempts = code == "ok" ? 0 : Int(prior, "attempts") + 1;
        journal["attempts"] = attempts;
        journal["settled"] = code == "ok";
        journal["lastResult"] = code;
        if (attempts > 0 && Long(journal, "retryAtMs") == 0)
            journal["retryAtMs"] = Now + Math.Min(60, 1 << Math.Min(attempts, 6)) * 1_000L;
        if (attempts > 5) journal["retryAtMs"] = long.MaxValue;
        writes.Add(new AutomationWrite(AutomationTable.Work, workId, journal));
        await SaveAsync(state, CancellationToken.None, writes.ToArray()).ConfigureAwait(false);
        if (code == "ok") await ContinueAsync(state).ConfigureAwait(false);
        return code == "ok";
    }

    static bool HasUnsettled(JsonObject[] work, string id) =>
        work.Any(row => Id(row) == id && !Flag(row, "settled"));

    static Dictionary<string, string> ExactItemIds(Provider.PlaylistSnapshot playlist)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in playlist.Items)
            if (row.ItemId.Length != 0 && !index.TryAdd(row.ItemId, row.Uri))
                throw new ReviewFailure("REPAIR_REQUIRED", "The provider returned an ambiguous playlist row identifier.");
        return index;
    }

    static Task RememberRepairAsync(AccountState state, JsonObject original, string? reason, CancellationToken ct)
    {
        if (Text(original, "repairReason") == reason) return Task.CompletedTask;
        var row = Clone(original);
        row["repairReason"] = reason;
        return SaveAsync(state, ct, new AutomationWrite(AutomationTable.Target, Id(row), row));
    }

    static Task<bool> ContinueAsync(AccountState state) => HostRuntime.OnWriterAsync(() =>
    {
        if (!Live(state)) return false;
        state.Dirty = true;
        state.NextScan = Now + 300;
        return true;
    }, CancellationToken.None);

    static async Task GroupStatusAsync(AccountState state, JsonObject rule, string status, string? reason, CancellationToken ct,
        JsonObject? progress = null, bool commandSettled = false)
    {
        bool changed = Text(rule, "status") != status || Text(rule, "reason") != reason ||
            (progress is not null && !JsonNode.DeepEquals(rule["progress"], progress));
        var writes = new List<AutomationWrite>();
        if (changed)
        {
            Advance(rule, status, reason);
            if (progress is not null) rule["progress"] = progress;
            writes.Add(new AutomationWrite(AutomationTable.Rule, Id(rule), rule));
        }
        if ((commandSettled || status is "revoked" or "needs_attention") && Text(rule, "operationId") is { } commandId)
        {
            var command = await HostRuntime.OnWriterAsync(() => state.Find(AutomationTable.Command, commandId), ct).ConfigureAwait(false);
            if (command is not null && !Terminal(Text(command, "status")))
            {
                var result = Clone(command);
                Advance(result, commandSettled ? "completed" : status, reason);
                if (progress is not null) result["progress"] = progress.DeepClone();
                writes.Add(new AutomationWrite(AutomationTable.Command, commandId, result));
            }
        }
        if (writes.Count != 0) await SaveAsync(state, ct, writes.ToArray()).ConfigureAwait(false);
    }
}
