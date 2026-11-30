using System.Text;

namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        internal static partial class Automation
        {
            static ulong CommittedVersion(string relation, string? id)
            {
                var scope = Entities.Current;
                return relation switch
                {
                    "liked" => scope.Edges.Liked.Version(scope.MeSlot),
                    "folders" => scope.Edges.Rootlist.Version(scope.MeSlot),
                    "playlist" when id is not null && scope.Playlists.TryGetSlot(PlaylistUri(id).AsSpan(), out int slot)
                        => ((ulong)scope.Edges.PlaylistTracks.Version(slot) << 32) | scope.Playlists.Version[slot],
                    _ => 0,
                };
            }

            static bool LandVerified(Account account, object? answer)
            {
                var scope = Entities.Current;
                string meUri = scope.Users.Id[scope.MeSlot].Text;
                using var staging = StagingLease.Rent(scope.Epoch);
                Staging data = staging.Value;
                switch (answer)
                {
                    case LikedSnapshot liked:
                    {
                        if (ListWrite.AnyPending(scope.Edges.Liked.Pending(scope.MeSlot))) return false;
                        StagedId parent = Decode.LibraryParent(Encoding.UTF8.GetBytes(meUri), data);
                        if (parent.IsEmpty) return false;
                        EdgeRun run = data.Run(Relation.Liked);
                        var me = new User(scope.MeSlot);
                        for (int i = 0; i < liked.Tracks.Length; i++)
                        {
                            string uri = liked.Tracks[i];
                            StagedId track = EntityId.TryParseGid(uri.AsSpan(), out EntityId id)
                                ? new StagedId(id) : new StagedId(data.AddText(Encoding.UTF8.GetBytes(uri)));
                            int at = liked.AddedAt is { } times && i < times.Length ? times[i] : 0;
                            if (at == 0 && scope.Tracks.TryGetSlot(uri.AsSpan(), out int existing))
                                at = me.AddedAt(LibraryEdgeKind.Liked, existing);
                            run.Add(in track).At = at;
                        }
                        run.EndEvenIfEmpty(in parent, liked.Tracks.Length);
                        Entities.Commit(data);
                        Entities.Publish();
                        if (!account.Fake)
                            Store.MetaSet(Api.CollectionMetaKey(account.Username, LibraryEdgeKind.Liked),
                                LibrarySyncLedger.Encode(liked.Head, liked.Tracks.Length));
                        return true;
                    }
                    case RootlistSnapshot root:
                        if (root.Answer is { } bytes)
                            Decode.Rootlist(bytes, Encoding.UTF8.GetBytes(meUri), data);
                        else if (account.Fake)
                        {
                            Encode.LandRootlist(new User(scope.MeSlot), root.Entries);
                            scope.Edges.SetRootlistRevision(scope.MeSlot, Entities.Strings.Intern(root.Head));
                            Entities.Publish();
                            return true;
                        }
                        break;
                    case PlaylistSnapshot playlist:
                    {
                        string uri = PlaylistUri(playlist.Id);
                        bool held = scope.Playlists.TryGetSlot(uri.AsSpan(), out int slot);
                        if (held && ListWrite.AnyPending(scope.Edges.PlaylistTracks.Pending(slot))) return false;
                        if (playlist.Answer is { } list)
                        {
                            Api.PlaylistAnswer(list, uri, data);
                            if (playlist.Permission is { } permission)
                                Decode.PermissionBase(permission, Encoding.UTF8.GetBytes(uri), data);
                        }
                        else if (account.Fake)
                        {
                            if (!held)
                            {
                                slot = SeedCreated(scope, uri, playlist.Title);
                                if (slot <= Table.None) return false;
                                new Playlist(slot).SettleCreate(ok: true);
                            }
                            var rows = new ListRow[playlist.Items.Length];
                            for (int i = 0; i < rows.Length; i++)
                            {
                                PlaylistMember row = playlist.Items[i];
                                byte kind = EntityUri.KindOf(row.Uri.AsSpan()) == EntityKind.Episode
                                    ? PlaylistItemKind.Episode : PlaylistItemKind.Track;
                                rows[i] = new ListRow(row.Uri, row.ItemId, (int)Math.Clamp(row.AddedAtMs / 1000, 0, int.MaxValue),
                                    null, 0, 0, 0, 0, RootlistKind.Item, 0, (ushort)i, null, null, kind);
                            }
                            if (!Store.StageList(data, EdgeRelation.PlaylistTracks, uri, rows, playlist.Head)) return false;
                            ref var staged = ref data.Playlists.RowFor(new StagedId(scope.Playlists.Id[slot]), Authority.Full,
                                (uint)PlaylistFields.Visibility);
                            staged.FlagsMask = (uint)PlaylistFlags.Public;
                            staged.Flags = playlist.IsPrivate ? 0 : (uint)PlaylistFlags.Public;
                        }
                        break;
                    }
                    default: return false;
                }
                Entities.Commit(data);
                Entities.Publish();
                return true;
            }

            readonly struct StagingLease : IDisposable
            {
                public Staging Value { get; }
                StagingLease(Staging value) => Value = value;
                public static StagingLease Rent(uint epoch)
                {
                    Staging staging = Staging.Rent();
                    staging.Epoch = epoch;
                    return new StagingLease(staging);
                }
                public void Dispose() => Staging.Return(Value);
            }
        }
    }
}
