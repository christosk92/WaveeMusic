namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        internal static partial class Automation
        {
            internal interface IAutomationTransport
            {
                Receipt<LikedSnapshot> LikedWalk(CancellationToken ct);
                Receipt<LikedSnapshot> LikedDelta(LikedSnapshot from, CancellationToken ct);
                Receipt<RootlistSnapshot> Rootlist(CancellationToken ct);
                Receipt<PlaylistSnapshot> Playlist(string id, CancellationToken ct);
                int CreatePlaylist(string id, string name, CancellationToken ct);
                int MakePrivate(string id, CancellationToken ct);
                int ChangeRootlist(string head, PlaylistOp[] operations, CancellationToken ct);
                int ChangePlaylist(string id, string head, PlaylistOp operation, CancellationToken ct);
                int SaveTracks(string[] tracks, bool saved, string operationId, CancellationToken ct);
            }

            static Receipt<LikedSnapshot> ReadLiked(IAutomationTransport provider, LikedSnapshot? baseline, CancellationToken ct)
            {
                if (baseline is not null && baseline.Head.Length > 0 &&
                    baseline.Disposition is MembershipDisposition.VerifiedDelta or MembershipDisposition.VerifiedSnapshot)
                {
                    var delta = provider.LikedDelta(baseline, ct);
                    if (delta.Ok) return delta;
                    if (delta.Code != Stale) return delta;
                }

                var walk = provider.LikedWalk(ct);
                if (!walk.Ok) return walk;
                LikedSnapshot first = walk.Value!;
                if (baseline is not null && !baseline.Tracks.All(first.Tracks.ToHashSet(StringComparer.Ordinal).Contains))
                {
                    // A disappearing member, even in a same-sized walk, needs a second independent answer.
                    var another = provider.LikedWalk(ct);
                    if (!another.Ok) return another;
                    LikedSnapshot second = another.Value!;
                    if (!first.Head.Equals(second.Head, StringComparison.Ordinal) ||
                        !new HashSet<string>(first.Tracks, StringComparer.Ordinal).SetEquals(second.Tracks))
                        return Error("NEEDS_CONFIRMATION", value: baseline with { Disposition = MembershipDisposition.NeedsConfirmation });
                    first = second;
                }

                var caughtUp = provider.LikedDelta(first, ct);
                return caughtUp.Ok
                    ? Ok(caughtUp.Value! with { Disposition = MembershipDisposition.VerifiedSnapshot })
                    : Error<LikedSnapshot>(Unavailable, caughtUp.HttpStatus);
            }

            static Receipt<PlaylistSnapshot> CreatePlaylist(IAutomationTransport provider, string id, string title, CancellationToken ct)
            {
                var existing = provider.Playlist(id, ct);
                if (existing.Ok) return existing.Value is { IsOwner: true } playlist && playlist.Title == title
                    ? existing : Error<PlaylistSnapshot>(Repair);
                if (existing.Code != NotFound) return existing;

                ct.ThrowIfCancellationRequested();
                int posted = provider.CreatePlaylist(id, title, ct);
                if (DefinitelyRefused(posted)) return FailedWrite<PlaylistSnapshot>(posted);
                var verified = provider.Playlist(id, ct);
                if (verified.Value is { IsOwner: true } value && value.Title == title && verified.Ok)
                    return verified;
                if (verified.Ok) return Error<PlaylistSnapshot>(Repair, posted);
                return FailedWrite<PlaylistSnapshot>(posted);
            }

            static Receipt<PlaylistSnapshot> SetPrivate(IAutomationTransport provider, string id, string expectedHead, CancellationToken ct)
            {
                var receipt = provider.Playlist(id, ct);
                if (!receipt.Ok) return receipt;
                PlaylistSnapshot before = receipt.Value!;
                if (!before.IsOwner) return Error<PlaylistSnapshot>(Denied);
                if (before.IsPrivate && before.VisibilityKnown) return receipt;
                if (before.Head != expectedHead) return Error<PlaylistSnapshot>(Stale);

                ct.ThrowIfCancellationRequested();
                int posted = provider.MakePrivate(id, ct);
                if (DefinitelyRefused(posted)) return FailedWrite<PlaylistSnapshot>(posted);
                var verified = provider.Playlist(id, ct);
                if (verified.Ok && verified.Value is { IsOwner: true, VisibilityKnown: true, IsPrivate: true })
                    return verified;
                return FailedWrite<PlaylistSnapshot>(posted);
            }

            static Receipt<RootlistSnapshot> CreateFolder(IAutomationTransport provider, string expectedHead, string id,
                string title, string? parent, CancellationToken ct)
            {
                var receipt = provider.Rootlist(ct);
                if (!receipt.Ok) return receipt;
                RootlistSnapshot before = receipt.Value!;
                int folder = Encode.FindFolderStart(before.Entries, id);
                if (folder >= 0)
                    return ParentAt(before.Entries, folder) == parent && before.Entries[folder].GroupName == title
                        ? receipt : Error<RootlistSnapshot>(Repair);
                if (before.Head != expectedHead) return Error<RootlistSnapshot>(Stale);

                int destination = Encode.PlacementIndex(before.Entries, parent);
                if (destination < 0) return Error<RootlistSnapshot>(Repair);
                ct.ThrowIfCancellationRequested();
                int posted = provider.ChangeRootlist(expectedHead,
                    Encode.CreateFolder(before.Entries, id, title, destination, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ct);
                if (DefinitelyRefused(posted)) return FailedWrite<RootlistSnapshot>(posted);
                var verified = provider.Rootlist(ct);
                if (verified.Ok)
                {
                    RootlistEntry[] entries = verified.Value!.Entries;
                    int current = Encode.FindFolderStart(entries, id);
                    if (current >= 0 && ParentAt(entries, current) == parent && entries[current].GroupName == title)
                        return verified;
                }
                return FailedWrite<RootlistSnapshot>(posted);
            }

            static Receipt<RootlistSnapshot> PlacePlaylist(IAutomationTransport provider, string expectedHead,
                string id, string? folder, CancellationToken ct)
            {
                var receipt = provider.Rootlist(ct);
                if (!receipt.Ok) return receipt;
                RootlistSnapshot before = receipt.Value!;
                int destination = Encode.PlacementIndex(before.Entries, folder);
                if (destination < 0) return Error<RootlistSnapshot>(Repair);
                string uri = PlaylistUri(id);
                int present = UniquePlaylistIndex(before.Entries, uri);
                if (present == -2) return Error<RootlistSnapshot>(Repair);
                if (present >= 0 && ParentAt(before.Entries, present) == folder) return receipt;
                if (before.Head != expectedHead) return Error<RootlistSnapshot>(Stale);

                PlaylistOp op;
                if (present < 0)
                    op = Encode.RootlistAdd(uri, destination, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                else if (folder is null || !Encode.TryBuildMove(before.Entries, new RootlistItemRef(uri, IsFolder: false),
                    new RootlistItemRef(folder, IsFolder: true), RootlistDropPlacement.Inside, out op, out _))
                    return Error<RootlistSnapshot>(Repair);

                ct.ThrowIfCancellationRequested();
                int posted = provider.ChangeRootlist(expectedHead, [op], ct);
                if (DefinitelyRefused(posted)) return FailedWrite<RootlistSnapshot>(posted);
                var verified = provider.Rootlist(ct);
                if (verified.Ok)
                {
                    var entries = verified.Value!.Entries;
                    int filed = UniquePlaylistIndex(entries, uri);
                    if (filed >= 0 && ParentAt(entries, filed) == folder) return verified;
                }

                // A conflict goes back to the approval/worker with the exact intended destination. There is no root fallback.
                return FailedWrite<RootlistSnapshot>(posted);
            }

            static Receipt<RootlistSnapshot> PlacePlaylists(IAutomationTransport provider, string expectedHead,
                string[] ids, string folder, CancellationToken ct)
            {
                var receipt = provider.Rootlist(ct);
                if (!receipt.Ok) return receipt;
                RootlistSnapshot before = receipt.Value!;
                if (Encode.FindFolderStart(before.Entries, folder) < 0) return Error<RootlistSnapshot>(Repair);
                var destination = new RootlistItemRef(folder, IsFolder: true);
                List<RootlistMove> moves = [];
                foreach (string id in ids)
                {
                    string uri = PlaylistUri(id);
                    int at = UniquePlaylistIndex(before.Entries, uri);
                    if (at < 0) return Error<RootlistSnapshot>(Repair);
                    if (ParentAt(before.Entries, at) != folder)
                        moves.Add(new RootlistMove(new RootlistItemRef(uri, IsFolder: false), destination, RootlistDropPlacement.Inside));
                }
                if (moves.Count == 0) return receipt;
                if (before.Head != expectedHead) return Error<RootlistSnapshot>(Stale);
                if (!Encode.TryBuildMoves(before.Entries, moves, out var operations, out _))
                    return Error<RootlistSnapshot>(Repair);

                ct.ThrowIfCancellationRequested();
                int posted = provider.ChangeRootlist(expectedHead, operations.ToArray(), ct);
                if (DefinitelyRefused(posted)) return FailedWrite<RootlistSnapshot>(posted);
                var verified = provider.Rootlist(ct);
                return verified.Ok && ids.All(id => ParentOf(verified.Value!, id) == folder)
                    ? verified : FailedWrite<RootlistSnapshot>(posted);
            }

            static Receipt<PlaylistSnapshot> WriteRows(IAutomationTransport provider, string expectedHead, string id,
                PlaylistMember[] items, bool add, bool requireOwner, bool expectedPrivate, CancellationToken ct)
            {
                var receipt = provider.Playlist(id, ct);
                if (!receipt.Ok) return receipt;
                PlaylistSnapshot before = receipt.Value!;
                if ((requireOwner && !before.IsOwner) || !before.CanEdit) return Error<PlaylistSnapshot>(Denied);
                if (!before.VisibilityKnown || before.IsPrivate != expectedPrivate)
                    return Error<PlaylistSnapshot>(requireOwner ? Repair : Stale);

                var present = RowsByUid(before.Items);
                List<PlaylistMember> changes = [];
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (PlaylistMember item in items)
                {
                    if (present.TryGetValue(item.ItemId, out PlaylistMember? old))
                    {
                        if (old is not { } exact || exact.Uri != item.Uri) return Error<PlaylistSnapshot>(Repair);
                        if (!add) changes.Add(exact);  // use the verified row, including its provider timestamp
                    }
                    else if (add) changes.Add(item.AddedAtMs > 0 ? item : item with { AddedAtMs = now });
                }
                if (changes.Count == 0) return receipt;
                if (before.Head != expectedHead) return Error<PlaylistSnapshot>(Stale);

                var op = add ? Encode.AppendTracks(changes) : new PlaylistOp(PlaylistOpKind.Remove, Items: changes, ItemsAsKey: true);
                ct.ThrowIfCancellationRequested();
                int posted = provider.ChangePlaylist(id, expectedHead, op, ct);
                if (DefinitelyRefused(posted)) return FailedWrite<PlaylistSnapshot>(posted);
                var verified = provider.Playlist(id, ct);
                if (verified.Ok && verified.Value is { VisibilityKnown: true } snapshot &&
                    snapshot.IsPrivate == expectedPrivate && (!requireOwner || snapshot.IsOwner))
                {
                    var confirmed = RowsByUid(snapshot.Items);
                    foreach (PlaylistMember item in items)
                    {
                        bool exists = confirmed.TryGetValue(item.ItemId, out PlaylistMember? actual);
                        if (add ? !exists || actual is null || actual.Value.Uri != item.Uri : exists)
                            return Error<PlaylistSnapshot>(posted == 409 ? Stale : Unknown, posted);
                    }
                    return verified;
                }
                if (verified.Ok) return Error<PlaylistSnapshot>(Repair, posted);
                return FailedWrite<PlaylistSnapshot>(posted);
            }

            static Dictionary<string, PlaylistMember?> RowsByUid(PlaylistMember[] rows)
            {
                var result = new Dictionary<string, PlaylistMember?>(StringComparer.OrdinalIgnoreCase);
                foreach (PlaylistMember row in rows)
                    if (row.ItemId.Length > 0 && !result.TryAdd(row.ItemId, row)) result[row.ItemId] = null;
                return result;
            }

            static Receipt<LikedSnapshot> SaveTracks(IAutomationTransport provider, string expectedHead,
                string[] tracks, bool saved, string operationId, CancellationToken ct)
            {
                var receipt = ReadLiked(provider, null, ct);
                if (!receipt.Ok) return receipt;
                LikedSnapshot before = receipt.Value!;
                var known = before.Tracks.ToHashSet(StringComparer.Ordinal);
                string[] changes = tracks.Where(uri => known.Contains(uri) != saved).ToArray();
                if (changes.Length == 0) return receipt;
                if (before.Head != expectedHead) return Error<LikedSnapshot>(Stale);

                ct.ThrowIfCancellationRequested();
                int posted = provider.SaveTracks(changes, saved, operationId, ct);
                if (DefinitelyRefused(posted)) return FailedWrite<LikedSnapshot>(posted);
                var verified = ReadLiked(provider, before, ct);
                if (verified.Ok)
                {
                    var landed = verified.Value!.Tracks.ToHashSet(StringComparer.Ordinal);
                    if (tracks.All(uri => landed.Contains(uri) == saved)) return verified;
                }
                return FailedWrite<LikedSnapshot>(posted);
            }

            static bool DefinitelyRefused(int status) => status is 400 or 401 or 403 or 404 or 422 or 429;

            static Receipt<T> FailedWrite<T>(int status) where T : class => Error<T>(status switch
            {
                401 or 403 => Denied,
                404 => NotFound,
                409 => Stale,
                400 or 422 => Repair,
                429 => Unavailable,
                _ => Unknown,
            }, status);
        }
    }
}
