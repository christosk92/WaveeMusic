using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    static Task<Provider.Receipt<T>> ProviderCall<T>(AccountState state,
        Func<Provider.Account, CancellationToken, Task<Provider.Receipt<T>>> action, CancellationToken ct,
        JsonObject? command = null) where T : class =>
        HostRuntime.OnWriterAsync(() =>
        {
            if (!Live(state) || command is not null && !Origin(command).HasCurrentGrant(Required((JsonObject)command["plan"]!)))
                return ValueTask.FromResult(new Provider.Receipt<T>("PERMISSION_DENIED", null, 0));
            if (Provider.Capture() is not { } account)
                return ValueTask.FromResult(new Provider.Receipt<T>("waiting_for_source", null, 0));
            return new ValueTask<Provider.Receipt<T>>(action(account, ct));
        }, ct);

    static async Task<Provider.LikedSnapshot> LikedAsync(AccountState state, CancellationToken ct)
    {
        Provider.LikedSnapshot? baseline = await HostRuntime.OnWriterAsync(() =>
        {
            if (state.Liked is not null) return state.Liked;
            JsonObject? row = state.Find(AutomationTable.Checkpoint, "liked-source");
            return Text(row, "head") is { } head
                ? new Provider.LikedSnapshot(head, ArrayOf(row, "tracks"), Provider.MembershipDisposition.VerifiedSnapshot)
                {
                    AddedAt = row?["addedAt"] is JsonArray times ? times.OfType<JsonValue>()
                        .Select(value => value.TryGetValue<int>(out int seconds) ? seconds : 0).ToArray() : null,
                }
                : null;
        }, ct).ConfigureAwait(false);
        var receipt = await ProviderCall(state, (account, token) => Provider.ReadLikedAsync(account, baseline, token),
            ct).ConfigureAwait(false);
        if (!receipt.Ok || receipt.Value is not { } liked)
            throw ProviderFailure(receipt.Code, "The Liked Songs membership could not be verified.");
        if (liked.Disposition is not (Provider.MembershipDisposition.VerifiedDelta or Provider.MembershipDisposition.VerifiedSnapshot))
            throw ProviderFailure("SOURCE_INCOMPLETE", "Waiting for verified Liked Songs membership.");
        string hash = Fingerprint(liked.Tracks.Order(StringComparer.Ordinal));
        bool changed = await HostRuntime.OnWriterAsync(() =>
        {
            bool moved = state.Liked?.Head != liked.Head;
            state.Liked = liked;
            if (moved) Changed("liked");
            var prior = state.Find(AutomationTable.Checkpoint, "liked-source");
            return Text(prior, "head") != liked.Head || Text(prior, "hash") != hash;
        }, ct).ConfigureAwait(false);
        if (changed) await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Checkpoint, "liked-source",
            new JsonObject { ["head"] = liked.Head, ["hash"] = hash, ["tracks"] = HostOperations.StringsArray(liked.Tracks),
                ["addedAt"] = liked.AddedAt is { } times ? new JsonArray(times.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()) : null }))
            .ConfigureAwait(false);
        return liked;
    }

    static async Task<Provider.RootlistSnapshot> RootAsync(AccountState state, CancellationToken ct)
    {
        var receipt = await ProviderCall(state, Provider.ReadRootlistAsync, ct).ConfigureAwait(false);
        if (!receipt.Ok || receipt.Value is not { } root)
            throw ProviderFailure(receipt.Code, "The playlist folders could not be read.");
        return await HostRuntime.OnWriterAsync(() =>
        {
            bool changed = state.Root?.Head != root.Head;
            state.Root = root;
            if (changed) Changed("folders");
            return root;
        }, ct).ConfigureAwait(false);
    }

    static async Task<Provider.PlaylistSnapshot> PlaylistAsync(AccountState state, string id, CancellationToken ct)
    {
        var receipt = await ProviderCall(state, (account, token) => Provider.ReadPlaylistAsync(account, id, token),
            ct).ConfigureAwait(false);
        if (!receipt.Ok || receipt.Value is not { } playlist)
            throw ProviderFailure(receipt.Code, "The playlist's current rows or visibility could not be read.");
        return await HostRuntime.OnWriterAsync(() =>
        {
            if (state.Playlists.Count >= 128 && !state.Playlists.ContainsKey(id)) state.Playlists.Remove(state.Playlists.Keys.First());
            bool changed = !state.Playlists.TryGetValue(id, out var old) || old.Head != playlist.Head
                || old.IsPrivate != playlist.IsPrivate || old.CanEdit != playlist.CanEdit;
            state.Playlists[id] = playlist;
            if (changed) Changed("playlist");
            return playlist;
        }, ct).ConfigureAwait(false);
    }

    static ReviewFailure ProviderFailure(string code, string detail)
    {
        string status = code switch
        {
            "ok" => "SOURCE_INCOMPLETE",
            "waiting_for_source" => "SOURCE_INCOMPLETE",
            _ => code,
        };
        return new ReviewFailure(status, detail);
    }

    static JsonObject LikedResource(AccountState state)
    {
        if (state.Liked is not { } liked)
        {
            ScheduleRead(state, "liked", null);
            return new JsonObject { ["status"] = "loading" };
        }
        return new JsonObject { ["revision"] = OpaqueRevision("liked", liked.Head), ["count"] = liked.Tracks.Length,
            ["status"] = "settled", ["disposition"] = liked.Disposition == Provider.MembershipDisposition.VerifiedDelta ?
                "verified_delta" : "verified_snapshot" };
    }

    static JsonObject FolderResource(AccountState state, HostAutomationActor actor)
    {
        if (state.Root is not { } root)
        {
            ScheduleRead(state, "folders", null);
            return new JsonObject { ["status"] = "loading" };
        }
        var rows = new JsonArray();
        foreach (var row in root.Entries)
        {
            if (!FolderStart(row)) continue;
            string id = RowFolder(row);
            if (string.IsNullOrEmpty(id)) continue;
            var handle = HostHandles.Entity(EntityId.ForText(EntityKind.List, EntityProvider.Spotify, Entities.Strings.Intern(id)));
            var entry = new JsonObject { ["handle"] = handle, ["depth"] = row.Depth };
            if (actor.Display) entry["title"] = row.GroupName;
            rows.Add((JsonNode)entry);
        }
        return new JsonObject { ["revision"] = OpaqueRevision("folders", root.Head), ["folders"] = rows, ["status"] = "settled" };
    }

    static JsonObject PlaylistResource(AccountState state, string handle, HostAutomationActor actor)
    {
        string id;
        try { id = PlaylistId(handle); }
        catch (ReviewFailure ex) { return Error(ex.Code, ex.Message); }
        if (!state.Playlists.TryGetValue(id, out var playlist))
        {
            ScheduleRead(state, "playlist", id);
            return new JsonObject { ["status"] = "loading" };
        }
        var result = new JsonObject
        {
            ["revision"] = OpaqueRevision("playlist", playlist.Head), ["status"] = "settled",
            ["count"] = playlist.Items.Length, ["private"] = playlist.VisibilityKnown && playlist.IsPrivate,
            ["editable"] = playlist.CanEdit,
        };
        if (actor.Display) result["name"] = playlist.Title;
        result["items"] = Objects(playlist.Items.Take(100).Select(row => new JsonObject
        {
            ["row"] = row.ItemId.Length == 0 ? null : RowHandle(state, id, playlist.Head, row.ItemId),
            ["handle"] = HostHandles.Entity(EntityId.Parse(row.Uri)),
        }));
        result["hasMore"] = playlist.Items.Length > 100;
        return result;
    }

    static readonly Dictionary<string, long> ReadAfter = new(StringComparer.Ordinal);

    static void ScheduleRead(AccountState state, string topic, string? id)
    {
        string key = state.Scope.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + topic + "/" + id;
        if (ReadAfter.TryGetValue(key, out long deadline) && deadline > Now) return;
        if (ReadAfter.Count >= 200) ReadAfter.Clear();
        ReadAfter[key] = Now + 5_000;
        _ = RefreshReadAsync(state, topic, id);
    }

    static async Task RefreshReadAsync(AccountState state, string topic, string? id)
    {
        try
        {
            await state.Loaded.ConfigureAwait(false);
            await state.Serial.WaitAsync(state.Lifetime.Token).ConfigureAwait(false);
            try
            {
                switch (topic)
                {
                    case "liked": await LikedAsync(state, state.Lifetime.Token).ConfigureAwait(false); break;
                    case "folders": await RootAsync(state, state.Lifetime.Token).ConfigureAwait(false); break;
                    case "playlist": await PlaylistAsync(state, id!, state.Lifetime.Token).ConfigureAwait(false); break;
                }
                await HostRuntime.OnWriterAsync(() => { if (Live(state)) Changed(topic); return true; },
                    state.Lifetime.Token).ConfigureAwait(false);
            }
            finally { state.Serial.Release(); }
        }
        catch (ReviewFailure) { }
        catch (OperationCanceledException) when (state.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (StorageError(ex))
        {
            Log.Warn("automation", "Settled library evidence could not be saved (" + ex.GetType().Name + ").");
        }
    }
}
