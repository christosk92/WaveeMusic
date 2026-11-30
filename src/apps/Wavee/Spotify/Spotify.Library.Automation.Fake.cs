namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        internal static partial class Automation
        {
            static FakeTransport? s_fake;

            internal static bool StageFakeFault(string fault)
            {
                if (Capture() is not { Fake: true } account) return false;
                return FakeTransport.For(account).Stage(fault);
            }

            internal static (int Tracks, int Folders, int Playlists, int Items, string? Fault)? FakeFacts()
                => Capture() is { Fake: true } account ? FakeTransport.For(account).Facts() : null;

            internal static string FakeFolderIdAt(int position) =>
                "face" + position.ToString("x12", System.Globalization.CultureInfo.InvariantCulture);

            sealed partial class FakeTransport : IAutomationTransport
            {
                readonly uint _scope;
                readonly Dictionary<string, int> _liked = new(StringComparer.Ordinal);
                readonly Dictionary<string, PlaylistSnapshot> _playlists = new(StringComparer.Ordinal);
                readonly Dictionary<string, LikedSnapshot> _likedHeads = new(StringComparer.Ordinal);
                List<RootlistEntry> _root = [];
                uint _next = 1, _likedHead, _rootHead;
                string? _fault;

                public static FakeTransport For(Account account)
                {
                    if (s_fake is null || s_fake._scope != account.ScopeEpoch) s_fake = new FakeTransport(account.ScopeEpoch);
                    return s_fake;
                }

                FakeTransport(uint scope)
                {
                    _scope = scope;
                    if (ReadState()) return;
                    User me = User.Me;
                    var current = Entities.Current;
                    if (me.IsValid)
                    {
                        foreach (int slot in me.LikedTrackSlots)
                        {
                            var track = new Track(slot);
                            _liked[track.Id.Text] = me.AddedAt(LibraryEdgeKind.Liked, slot);
                        }
                        Encode.RootlistEntries(me, _root);
                        StampSeedFolders();
                    }
                    foreach (RootlistEntry entry in _root)
                    {
                        if (entry.Kind != (int)RootlistKind.Item || !current.Playlists.TryGetSlot(entry.Uri.AsSpan(), out int slot)) continue;
                        var playlist = new Playlist(slot);
                        var memberSlots = playlist.TrackSlots;
                        var payload = current.Edges.PlaylistTracks.Payload(slot);
                        var rows = new List<PlaylistMember>();
                        for (int i = 0; i < memberSlots.Length && i < payload.Length; i++)
                        {
                            var row = new EntityRef(payload[i].Kind == PlaylistItemKind.Episode ? EntityKind.Episode : EntityKind.Track,
                                memberSlots[i]);
                            if (row.Id.IsEmpty) continue;
                            rows.Add(new PlaylistMember(row.Id.Text,
                                payload[i].ItemId.IsEmpty ? Api.NewItemId() : Entities.Strings.Resolve(payload[i].ItemId),
                                (long)payload[i].AddedAt * 1000));
                        }
                        string id = new(EntityUri.IdOf(entry.Uri.AsSpan()));
                        _playlists[id] = new PlaylistSnapshot(id, NextHead(), Entities.Strings.Resolve(playlist.TitleId),
                            !playlist.IsPublic, CanEdit: true, rows.ToArray());
                    }
                    _rootHead = ++_next;
                    UpdateLikedHead();
                }

                void StampSeedFolders()
                {
                    var open = new Stack<string>();
                    for (int i = 0; i < _root.Count; i++)
                    {
                        RootlistEntry row = _root[i];
                        if (row.Kind == (int)RootlistKind.FolderStart)
                        {
                            string id = Encode.GroupIdOf(row.Uri);
                            if (!ValidFolder(id)) id = FakeFolderIdAt(row.Position);
                            open.Push(id);
                            _root[i] = row with { Uri = Encode.StartGroupUri(id, row.GroupName ?? "") };
                        }
                        else if (row.Kind == (int)RootlistKind.FolderEnd && open.TryPop(out string? id))
                            _root[i] = row with { Uri = Encode.EndGroupUri(id) };
                    }
                }

                static string Head(uint n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + new string('0', 40);
                string NextHead() => Head(++_next);
                string LikedHead() => "fake-" + _likedHead.ToString(System.Globalization.CultureInfo.InvariantCulture);

                void UpdateLikedHead()
                {
                    _likedHead = ++_next;
                    if (_likedHeads.Count >= 32) _likedHeads.Remove(_likedHeads.Keys.First());
                    _likedHeads[LikedHead()] = Snapshot(LikedHead(), _liked, MembershipDisposition.VerifiedSnapshot);
                }

                public bool Stage(string fault)
                {
                    if (fault is "same_count_swap" or "empty_likes" or "shrink")
                    {
                        if (_liked.Count == 0) return false;
                        bool changed = CommitFake(() =>
                        {
                            if (fault == "empty_likes") _liked.Clear();
                            else
                            {
                                string first = _liked.Keys.First();
                                _liked.Remove(first);
                                if (fault == "same_count_swap") _liked["spotify:track:trfixtureextra"] = 1;
                            }
                            _likedHeads.Clear();
                            UpdateLikedHead();
                            return true;
                        });
                        if (!changed) return false;
                        NoteDirty("liked");
                        return true;
                    }
                    if (fault is not ("expired_token" or "incomplete_walk" or "wrong_kind" or "duplicate_delta" or "out_of_order" or "rootlist_conflict"
                        or "missing_parent" or "timeout_after_success" or "unstable_walk"))
                        return false;
                    _fault = fault;
                    return true;
                }

                public (int Tracks, int Folders, int Playlists, int Items, string? Fault) Facts()
                    => (_liked.Count, _root.Count(row => row.Kind == (int)RootlistKind.FolderStart),
                        _playlists.Count, _playlists.Values.Sum(list => list.Items.Length), _fault);

                bool Take(string fault)
                {
                    if (_fault != fault) return false;
                    _fault = null;
                    return true;
                }

                public Receipt<LikedSnapshot> LikedWalk(CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Take("incomplete_walk")) return Error<LikedSnapshot>(Unavailable);
                    if (Take("unstable_walk"))
                        return Ok(Snapshot("fake-unstable", _liked, MembershipDisposition.VerifiedSnapshot));
                    return Ok(Snapshot(LikedHead(), _liked, MembershipDisposition.VerifiedSnapshot));
                }

                public Receipt<LikedSnapshot> LikedDelta(LikedSnapshot from, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Take("expired_token") || _fault is "incomplete_walk" or "unstable_walk"
                        || !_likedHeads.ContainsKey(from.Head))
                        return Error<LikedSnapshot>(Stale);
                    if (Take("wrong_kind"))
                    {
                        if (!CommitFake(() => { UpdateLikedHead(); return true; })) return Error<LikedSnapshot>(Unavailable);
                        return ApplyLikedDelta(from, LikedHead(), [new CollectionDeltaItem("spotify:album:al0", 0, true)], fake: true);
                    }
                    if (from.Tracks.FirstOrDefault() is { } first && _fault is "duplicate_delta" or "out_of_order")
                    {
                        bool conflict = Take("out_of_order");
                        if (!conflict) Take("duplicate_delta");
                        int at = _liked.GetValueOrDefault(first);
                        var added = new CollectionDeltaItem(first, at, false);
                        return ApplyLikedDelta(from, LikedHead(), [added, conflict ? added with { Removed = true } : added], fake: true);
                    }
                    return Ok(Snapshot(LikedHead(), _liked, MembershipDisposition.VerifiedDelta));
                }

                public Receipt<RootlistSnapshot> Rootlist(CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Take("missing_parent"))
                    {
                        int marker = _root.FindLastIndex(row => row.Kind == (int)RootlistKind.FolderStart);
                        if (marker >= 0 && Encode.DeleteFolder(_root, Encode.GroupIdOf(_root[marker].Uri)) is { } drop)
                        {
                            if (!CommitFake(() =>
                            {
                                _root = Encode.ApplyLocally(_root, drop);
                                _rootHead = ++_next;
                                return true;
                            })) return Error<RootlistSnapshot>(Unavailable);
                        }
                    }
                    return Ok(new RootlistSnapshot(Head(_rootHead), _root.ToArray()));
                }

                public Receipt<PlaylistSnapshot> Playlist(string id, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    return _playlists.TryGetValue(id, out PlaylistSnapshot? playlist)
                        ? Ok(playlist with { Items = playlist.Items.ToArray() }) : Error<PlaylistSnapshot>(NotFound, 404);
                }

                public int CreatePlaylist(string id, string name, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_playlists.ContainsKey(id)) return 409;
                    if (!CommitFake(() => _playlists.TryAdd(id,
                        new PlaylistSnapshot(id, NextHead(), name, IsPrivate: false, CanEdit: true, [])))) return 0;
                    return Take("timeout_after_success") ? 0 : 200;
                }

                public int MakePrivate(string id, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!_playlists.TryGetValue(id, out PlaylistSnapshot? playlist)) return 404;
                    if (!CommitFake(() =>
                    {
                        _playlists[id] = playlist with { IsPrivate = true };
                        return true;
                    })) return 0;
                    return Take("timeout_after_success") ? 0 : 200;
                }

                public int ChangeRootlist(string head, PlaylistOp[] operations, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (head != Head(_rootHead)) return 409;
                    bool conflict = Take("rootlist_conflict");
                    if (!CommitFake(() =>
                    {
                        if (!conflict) _root = Encode.ApplyLocally(_root, operations);
                        _rootHead = ++_next;
                        return true;
                    })) return 0;
                    if (conflict) return 409;
                    return Take("timeout_after_success") ? 0 : 200;
                }

                public int ChangePlaylist(string id, string head, PlaylistOp operation, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!_playlists.TryGetValue(id, out PlaylistSnapshot? playlist)) return 404;
                    if (playlist.Head != head) return 409;
                    if (operation.Items is not { } items) return 400;
                    PlaylistMember[] rows;
                    if (operation.Kind == PlaylistOpKind.Add)
                        rows = [.. playlist.Items, .. items];
                    else if (operation.Kind == PlaylistOpKind.Remove)
                    {
                        var ids = items.Select(item => item.ItemId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        rows = playlist.Items.Where(row => !ids.Contains(row.ItemId)).ToArray();
                    }
                    else return 400;
                    if (!CommitFake(() =>
                    {
                        _playlists[id] = playlist with { Head = NextHead(), Items = rows };
                        return true;
                    })) return 0;
                    return Take("timeout_after_success") ? 0 : 200;
                }

                public int SaveTracks(string[] tracks, bool saved, string operationId, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!CommitFake(() =>
                    {
                        foreach (string uri in tracks)
                        {
                            if (saved) _liked.TryAdd(uri, (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                            else _liked.Remove(uri);
                        }
                        UpdateLikedHead();
                        return true;
                    })) return 0;
                    return Take("timeout_after_success") ? 0 : 200;
                }
            }
        }
    }
}
