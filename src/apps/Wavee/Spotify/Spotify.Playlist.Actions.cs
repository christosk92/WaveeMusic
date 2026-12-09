// ── Spotify/Spotify.Playlist.Actions.cs ──────────────────────────────────────────────────────────────────────────────
// Spotify.Library.PlaylistActions (the IActionProvider adapter for playlist and rootlist writes), Spotify.Library.Edits
// (the sidebar's rootlist and create verbs, through the outbox), the recorder every playlist verb enqueues through, and
// the adapter's durable pre-send record
//
// Role: SHELL (a named partial of Spotify.Library)
// Owner: O11 (offline-app-behaviour-implementation.md §7.2-§7.7, 7.6.1; package O11)
//
// THE SHAPE OF EVERY PLAYLIST WRITE, WITH THE OUTBOX:
//
//     UI thread                               offline.db (Outbox.EnqueueAsync)          thread pool → api worker
//     ─────────                               ─────────────────────────────────          ───────────────────────
//     gate (an account scope; NOT online)     the drafts are written down, in order,     PlaylistActions.ApplyAsync:
//     OPTIMISTIC landing (rows, title, tree)  coalesced against the lane's Pending       read the head, build the SAME
//     Record(drafts) ───────────────────────▶ rows (§7.4). A refusal records nothing ──▶  ops the old verbs built, POST
//     ◀── recorded: toast / settle;               and the verb reverts and says why.       /changes; the answer settles
//         refused: revert + the sentence                                                    the row; a lost answer makes
//                                                                                           it Uncertain → ResolveAsync
//
// The wire is unchanged: a playlist edit is ONE /changes POST per run against the head read just before it (ADD with
// client-minted item ids, keyed REM, keyed MOV after an item or first, UPDATE_LIST name/description), with the one 409
// retry the keyed-exact verbs always had; a rootlist write is ONE /rootlist/changes delta built against the stream read
// just before it (index ADD/REM, positional MOV, the folder marker pair); a create is the client-minted /changes create
// then the rootlist ADD. What moved is WHEN they go and that each is built against the server's state at send time, by
// identity (an item id, a group id, a playlist uri), so a replay days later lands where the user meant (§7.7).
//
// IDENTITY IS THE REPEAT-SAFETY (§7.2). Spotify mints nothing for us: the playlist id of a create, the item id of an
// add and the group id of a folder are all CLIENT-minted, and the server keeps them. So an add whose item id is already
// in the list is AlreadyApplied, a create whose id answers a read is not created again, and ResolveAsync (7.6.1) is
// answered from the list itself. A create made while its create is pending lives in the outbox as
// "wavee:local:playlist:<id>" — the SAME id the optimistic row already carries as "spotify:playlist:<id>" — so the
// assigned uri the create answers is the uri the page, the sidebar and the history already show: nothing remounts.
//
// The occurrence count of 7.6.1 is the fallback for an add whose item id is not in the list: the adapter records the
// song's occurrences around its anchor in a durable pre-send record before the POST leaves (PreSend, a small JSON file
// beside offline.db), and a resolve compares against it.

using System.Text.Json;
using FluentGpu.Foundation;
using InfoBarSeverity = FluentGpu.Controls.InfoBarSeverity;
using Loc = FluentGpu.Localization.Loc;
using Pl = Wavee.Protocol.Playlist;
using WireItem = Wavee.PlaylistOps.WireItem;

namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        // ══ 1. the uris the outbox keys playlist and rootlist actions on ═════════════════════════════════════════════

        /// <summary>A playlist whose create is still in the outbox: the same client-minted id as its row's spotify uri.</summary>
        internal const string LocalPlaylistPrefix = OutboxRules.LocalScheme + "playlist:";
        /// <summary>A folder whose create is still in the outbox: its client-minted group id.</summary>
        internal const string LocalFolderPrefix = OutboxRules.LocalScheme + "folder:";
        const string PlaylistPrefix = "spotify:playlist:";

        /// <summary>The rootlist lane's target (RootAdd, RootRemove, RootMove).</summary>
        internal static string RootUriOf(string username) => "spotify:user:" + username + ":rootlist";

        /// <summary>The target a playlist action names: the local uri while the playlist's create waits in the outbox (so
        /// the action waits for it, §7.4), the playlist's own uri otherwise. Any thread.</summary>
        internal static string TargetOf(string playlistUri)
        {
            if (!playlistUri.StartsWith(PlaylistPrefix, StringComparison.Ordinal)) return playlistUri;
            string local = LocalPlaylistPrefix + playlistUri[PlaylistPrefix.Length..];
            foreach (PendingAction r in Outbox.Snapshot())
                if (r.Kind == ActionKind.ListCreate && r.Target == local) return local;
            return playlistUri;
        }

        /// <summary>The playlist exists only on this PC: its create has not been sent (§7.3: it can be deleted offline).</summary>
        internal static bool IsLocalOnly(string playlistUri)
        {
            if (!playlistUri.StartsWith(PlaylistPrefix, StringComparison.Ordinal)) return false;
            string local = LocalPlaylistPrefix + playlistUri[PlaylistPrefix.Length..];
            foreach (PendingAction r in Outbox.Snapshot())
                if (r.Kind == ActionKind.ListCreate && r.Target == local) return r.State == ActionState.Pending;
            return false;
        }

        /// <summary>A folder's target: the local uri while its create waits, its start-marker uri otherwise.</summary>
        static string FolderTargetOf(string groupId)
        {
            string local = LocalFolderPrefix + groupId;
            foreach (PendingAction r in Outbox.Snapshot())
                if (r.Kind == ActionKind.FolderCreate && r.Target == local) return local;
            return Encode.StartGroupPrefix + groupId;
        }

        /// <summary>The group id an action's folder target names, in any of its spellings.</summary>
        static string GroupIdOfTarget(string target)
            => target.StartsWith(LocalFolderPrefix, StringComparison.Ordinal) ? target[LocalFolderPrefix.Length..] : Encode.GroupIdOf(target);

        // ══ 2. recording (UI thread in, UI thread out) ═══════════════════════════════════════════════════════════════

        static readonly SemaphoreSlim s_record = new(1, 1);
        static bool s_actionsInstalled;

        /// <summary>The adapter joins the library host's provider as its list half (<see cref="ListActions"/>: the
        /// outbox has one provider per account, the library sets' adapter routes the playlist and rootlist kinds here) and
        /// the create hand-off is watched. Idempotent; UI thread. The composition (Library.Install) calls it; a verb calls
        /// it too, so a first edit never finds the provider without its list half. The account is the library host's to
        /// set (it follows the scope).</summary>
        internal static void InstallActions()
        {
            if (s_actionsInstalled) return;
            s_actionsInstalled = true;
            ListActions = PlaylistActions.Instance;
            Outbox.Assigned += OnAssigned;
        }

        /// <summary>THE recorder every playlist verb goes through: the drafts are written down IN ORDER (one gesture's
        /// drafts never interleave with another's), stopping at the first refusal; <paramref name="done"/> hears it on the
        /// UI thread (<see cref="OutboxRefusal.None"/>: all recorded). UI thread.</summary>
        internal static void Record(List<ActionDraft> drafts, Action<OutboxRefusal> done)
        {
            InstallActions();
            _ = RecordAsync(drafts, done);
        }

        static async Task RecordAsync(List<ActionDraft> drafts, Action<OutboxRefusal> done)
        {
            OutboxRefusal refusal = OutboxRefusal.None;
            await s_record.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (ActionDraft d in drafts)
                {
                    EnqueueResult r = await Outbox.EnqueueAsync(d).ConfigureAwait(false);
                    if (!r.Recorded) { refusal = r.Refusal; break; }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("library", "an action was not written down", ex);
                refusal = OutboxRefusal.Storage;
            }
            finally
            {
                s_record.Release();
            }
            if (refusal != OutboxRefusal.None) Log.Info("library", "playlist action refused: " + refusal);
            Post(() => done(refusal));
        }

        /// <summary>Why an action was not written down, in the §7.3 sentences.</summary>
        internal static void SayRefusal(OutboxRefusal refusal)
        {
            string key = refusal switch
            {
                OutboxRefusal.SignIn => "detail.edit.signInToDo",
                OutboxRefusal.TooMany => "detail.edit.tooManyWaiting",
                OutboxRefusal.NotSupported => Strings.Detail.Edit.OfflineSpotifyEdits,
                _ => Strings.Detail.Edit.Failed,
            };
            Notify.Say(Loc.Get(key), InfoBarSeverity.Warning, dedupeKey: "offline.refused:" + (int)refusal);
        }

        /// <summary>UI thread: a create was applied. The row already carries the assigned uri (file header), so only its
        /// pending mark settles.</summary>
        static void OnAssigned(string local, string assigned)
        {
            if (!local.StartsWith(LocalPlaylistPrefix, StringComparison.Ordinal)) return;
            var scope = Entities.Current;
            if (scope is null || !scope.Playlists.TryGetSlot(assigned.AsSpan(), out int slot) || slot <= Table.None) return;
            var p = new Playlist(slot);
            p.SettleCreate(ok: true);
            Entities.Publish();
            Announce(Loc.Get("detail.newPlaylist") + ": " + Entities.Strings.Resolve(p.TitleId));
        }

        // ══ 3. the sidebar's verbs (Sidebar.LibraryWrites), through the outbox ═══════════════════════════════════════

        /// <summary>The rootlist and create verbs. Each lands its optimistic tree exactly as before, then writes its
        /// actions down; the adapter sends them when the connection allows. UI thread.</summary>
        public static class Edits
        {
            /// <summary>An account scope: the outbox's gate replaces the old "and online" (§7.3).</summary>
            static bool CanEdit(out Scope scope, out string username)
            {
                scope = Entities.Current;
                username = IsAccountScope(scope) ? scope.Key.Account : "";
                return username.Length > 0;
            }

            static void SignIn() => SayRefusal(OutboxRefusal.SignIn);

            /// <summary>The optimistic half of the old rootlist write: build against the held stream, refuse out loud
            /// when it cannot be built, land the locally applied tree (forgetting the held head).</summary>
            static bool Land(string verb, RootlistPlan plan, out Scope scope, out string username)
            {
                if (!CanEdit(out scope, out username)) { SignIn(); return false; }
                var entries = new List<RootlistEntry>();
                Encode.RootlistEntries(new User(scope.MeSlot), entries);
                if (!plan(entries, UnixNowMs(), out var ops, out var reason))
                {
                    Log.Info("library", "rootlist " + verb + " not recorded: " + reason);
                    string key = reason switch
                    {
                        RootlistMoveCheck.Cycle => "drag.cantMoveIntoItself",
                        RootlistMoveCheck.NoOp or RootlistMoveCheck.SameItem => "",
                        _ => "drag.cantMoveHere",
                    };
                    if (key.Length > 0) Notify.Say(Loc.Get(key), InfoBarSeverity.Informational, dedupeKey: "library.rootlist-refused");
                    return false;
                }
                List<RootlistEntry> after;
                try { after = Encode.ApplyLocally(entries, ops); }
                catch (ArgumentOutOfRangeException ex)
                {
                    Log.Warn("library", "rootlist " + verb + " does not apply to the held stream", ex);
                    Notify.Say(Loc.Get("library.moveFailed"), InfoBarSeverity.Error, dedupeKey: "library.rootlist-failed");
                    return false;
                }
                LandRootlistTree(scope, after);
                Entities.Publish();
                return true;
            }

            /// <summary>Recorded: <paramref name="ok"/>. Refused: the landed tree goes (a full read) and the sentence.</summary>
            static void RecordRoot(Scope scope, List<ActionDraft> drafts, Action? ok)
                => Record(drafts, refusal =>
                {
                    if (refusal == OutboxRefusal.None) { ok?.Invoke(); return; }
                    if (ReferenceEquals(scope, Entities.Current)) ReadRootlistBack(scope);
                    SayRefusal(refusal);
                });

            static ActionDraft MoveDraft(string username, in RootlistMove m) => new(ActionKind.RootMove, RootUriOf(username), m.Source.Key,
                new ActionPayload { ItemId = m.Source.Key, Anchor = m.Target.Key, Position = (int)m.Placement });

            /// <summary>The seam's move: ONE batch, whatever the selection size, then "Moved to …" with Undo back to the
            /// pre-move anchors the pane captured.</summary>
            public static void MoveRootlist(IReadOnlyList<RootlistItemRef> items, RootlistItemRef target, RootlistDropPlacement placement,
                                            string destinationName, IReadOnlyList<RootlistMove>? undo)
            {
                var moves = RootlistBatchOrder.For(items, target, placement);
                if (moves.Count == 0 || target.Key.Length == 0)
                {
                    Notify.Say(Loc.Get("drag.cantMoveHere"), InfoBarSeverity.Informational, dedupeKey: "library.rootlist-refused");
                    return;
                }
                int count = moves.Count;
                MoveBatch("move", moves, () => Moved(count, destinationName, undo));
            }

            static void MoveBatch(string verb, IReadOnlyList<RootlistMove> moves, Action? ok)
            {
                if (!Land(verb, (IReadOnlyList<RootlistEntry> entries, long _, out List<PlaylistOp> ops, out RootlistMoveCheck reason)
                        => Encode.TryBuildMoves(entries, moves, out ops, out reason), out var scope, out string username)) return;
                var drafts = new List<ActionDraft>(moves.Count);
                foreach (RootlistMove m in moves) drafts.Add(MoveDraft(username, m));
                RecordRoot(scope, drafts, ok);
            }

            static void Moved(int count, string destinationName, IReadOnlyList<RootlistMove>? undo)
            {
                string where = count > 1
                    ? Loc.Format("drag.movedManyTo", ("count", count),
                                 ("name", destinationName.Length > 0 ? destinationName : Loc.Get("sidebar.yourLibrary")))
                    : destinationName.Length > 0 ? Loc.Format("drag.movedTo", ("name", destinationName)) : Loc.Get("drag.movedToLibrary");
                if (undo is { Count: > 0 } back)
                    Notify.Say(where, InfoBarSeverity.Success, Loc.Get("sidebar.pin.undo"), () => MoveBatch("undo move", back, null));
                else
                {
                    Announce(where);
                    Notify.Say(where, InfoBarSeverity.Success);
                }
            }

            /// <summary>Follow / unfollow a playlist through the rootlist: follow files it at the top, unfollow removes its
            /// row; a no-op state records nothing.</summary>
            public static void FollowPlaylist(string playlistUri, bool follow)
            {
                if (string.IsNullOrEmpty(playlistUri) || !Egress.Admits(playlistUri.AsSpan())) return;
                if (!Land(follow ? "follow" : "unfollow",
                        (IReadOnlyList<RootlistEntry> entries, long now, out List<PlaylistOp> ops, out RootlistMoveCheck reason) =>
                        {
                            ops = new List<PlaylistOp>(1);
                            var present = Encode.RootlistRemove(entries, playlistUri);
                            if (follow) { if (present is null) ops.Add(Encode.RootlistAdd(playlistUri, 0, now)); }
                            else if (present is { } remove) ops.Add(remove);
                            reason = ops.Count > 0 ? RootlistMoveCheck.Ok : RootlistMoveCheck.NoOp;
                            return ops.Count > 0;
                        }, out var scope, out string username)) return;
                RecordRoot(scope, [new ActionDraft(follow ? ActionKind.RootAdd : ActionKind.RootRemove, RootUriOf(username), playlistUri, default)], null);
            }

            /// <summary>"New folder" / "New folder from this" / "New folder inside": the folder and every filed item, as one
            /// create and its moves on the rootlist lane (sent as ONE delta: the run is the create; the moves follow it).</summary>
            public static void NewFolderWith(string? parentFolderId, IReadOnlyList<RootlistItemRef> items)
            {
                string name = Loc.Get("sidebar.newFolder");
                string groupId = Encode.NewGroupId();
                IReadOnlyList<RootlistMove> moves = items.Count > 0
                    ? RootlistBatchOrder.For(items, new RootlistItemRef(groupId, IsFolder: true), RootlistDropPlacement.Inside)
                    : Array.Empty<RootlistMove>();
                int count = moves.Count;
                // Created OPEN: a folder made to hold things that opens closed reads as a failed create.
                Sidebar.SetFolderExpanded(groupId, true);
                if (!Land("folder create",
                        (IReadOnlyList<RootlistEntry> entries, long now, out List<PlaylistOp> ops, out RootlistMoveCheck reason) =>
                        {
                            ops = new List<PlaylistOp>(2 + moves.Count);
                            int at = Encode.PlacementIndex(entries, parentFolderId);
                            if (at < 0) { reason = RootlistMoveCheck.Missing; return false; }
                            ops.AddRange(Encode.CreateFolder(entries, groupId, name, at, now));
                            reason = RootlistMoveCheck.Ok;
                            if (moves.Count == 0) return true;
                            var withFolder = Encode.ApplyLocally(entries, ops);
                            if (!Encode.TryBuildMoves(withFolder, moves, out var filing, out reason)) return false;
                            ops.AddRange(filing);
                            return true;
                        }, out var scope, out string username)) return;
                var drafts = new List<ActionDraft>(1 + moves.Count)
                {
                    new(ActionKind.FolderCreate, LocalFolderPrefix + groupId, null, new ActionPayload { Name = name, Anchor = parentFolderId }),
                };
                foreach (RootlistMove m in moves) drafts.Add(MoveDraft(username, m));
                RecordRoot(scope, drafts, () =>
                {
                    Announce(Loc.Get("sidebar.folderCreated") + ": " + name);
                    Notify.Say(count > 0 ? Loc.Format("sidebar.folderCreatedWith", ("name", name), ("count", count))
                                         : Loc.Get("sidebar.folderCreated"), InfoBarSeverity.Success);
                });
            }

            /// <summary>Rename a folder (the pane hands the trimmed NEW name). The group id is untouched, so expansion and
            /// pins ride through; the name the user saw goes with it (7.6.1's rename resolution).</summary>
            public static void RenameFolder(string groupId, string newName)
            {
                if (groupId.Length == 0 || newName.Length == 0) return;
                string seen = "";
                if (!Land("folder rename",
                        (IReadOnlyList<RootlistEntry> entries, long now, out List<PlaylistOp> ops, out RootlistMoveCheck reason) =>
                        {
                            int start = Encode.FindFolderStart(entries, groupId);
                            if (start >= 0) seen = Encode.FolderNameOf(entries[start].Uri);
                            var built = Encode.RenameFolder(entries, groupId, newName, now);
                            ops = built is null ? new List<PlaylistOp>() : new List<PlaylistOp>(built);
                            reason = built is null ? RootlistMoveCheck.Missing : RootlistMoveCheck.Ok;
                            return built is not null;
                        }, out var scope, out _)) return;
                RecordRoot(scope, [new ActionDraft(ActionKind.FolderRename, FolderTargetOf(groupId), null, new ActionPayload { Name = newName, Seen = seen })],
                           () => Announce(Loc.Get("sidebar.folderRenamed") + ": " + newName));
            }

            /// <summary>Delete a folder behind the shell's confirm dialog; the playlists inside move up a level. Refuses — out
            /// loud — when there is no overlay to confirm in. A folder that exists only on this PC goes with its create.</summary>
            public static void DeleteFolder(string groupId, string name, int childCount)
            {
                if (groupId.Length == 0) return;
                var services = Actions.Services;
                if (services.CanConfirm?.Invoke() != true || services.Confirm is not { } confirm)
                {
                    Unavailable();
                    return;
                }
                confirm(new ConfirmRequest("sidebar.deleteFolder", "library.deleteFolderConfirmBody", "sidebar.deleteFolder", () =>
                {
                    if (!Land("folder delete",
                            (IReadOnlyList<RootlistEntry> entries, long _, out List<PlaylistOp> ops, out RootlistMoveCheck reason) =>
                            {
                                var built = Encode.DeleteFolder(entries, groupId);
                                ops = built is null ? new List<PlaylistOp>() : new List<PlaylistOp>(built);
                                reason = built is null ? RootlistMoveCheck.Missing : RootlistMoveCheck.Ok;
                                return built is not null;
                            }, out var scope, out _)) return;
                    RecordRoot(scope, [new ActionDraft(ActionKind.FolderRemove, FolderTargetOf(groupId), null, new ActionPayload { Name = name })], () =>
                    {
                        Announce(Loc.Get("sidebar.folderDeleted") + ": " + name);
                        Notify.Say(Loc.Get("sidebar.folderDeleted"), InfoBarSeverity.Success);
                    });
                }));
            }

            public static void CreatePlaylist(string? folderId, bool navigate) => StartCreate(folderId, navigate, then: null);

            /// <summary>Open the new playlist at once, and add the tracks: the adds wait for the create in the outbox.</summary>
            public static void CreatePlaylistWith(DragPayload payload)
                => StartCreate(null, navigate: true, then: (uri, name) => Deposit(uri, name, payload));

            /// <summary>THE create flow. The row is real before anything is recorded — a numbered name, the account as
            /// owner with the owner's capabilities, an empty COMPLETE membership, and the rootlist row at its placement — so
            /// a navigation lands on a page that renders, online or not (§7.3: allowed offline, with a local id until the
            /// provider assigns one). The create waits in the outbox as "wavee:local:playlist:&lt;id&gt;"; the id is the
            /// client-minted Spotify id the row already carries.</summary>
            static void StartCreate(string? folderId, bool navigate, Action<string, string>? then)
            {
                if (!CanEdit(out var scope, out _)) { SignIn(); return; }
                int me = scope.MeSlot;
                var entries = new List<RootlistEntry>();
                Encode.RootlistEntries(new User(me), entries);
                int at = Math.Max(0, Encode.PlacementIndex(entries, folderId));   // a folder that vanished files at the top

                var taken = new List<string>(entries.Count);
                var targets = scope.Edges.Rootlist.Targets(me);
                for (int i = 0; i < targets.Length; i++)
                    if (targets[i] > Table.None) taken.Add(Entities.Strings.Resolve(new Playlist(targets[i]).TitleId));
                string name = Encode.NextPlaylistName(taken, Loc.Get("sidebar.newPlaylist"));

                string id = Api.NewPlaylistId();
                string uri = PlaylistPrefix + id;
                long now = UnixNowMs();
                int slot = Seed(scope, uri, name);
                if (slot == Table.None) { Notify.Say(Loc.Get("detail.edit.createFailed"), InfoBarSeverity.Error); return; }

                LandRootlistTree(scope, Encode.ApplyLocally(entries, [Encode.RootlistAdd(uri, at, now)]));
                Entities.Publish();
                if (navigate) { Playlist.PlaylistCreateIntent.Arm(uri); Actions.Services.Go?.Invoke(Shell.For(new EntityUri(scope.Playlists.Id[slot]), name)); }

                Record([new ActionDraft(ActionKind.ListCreate, LocalPlaylistPrefix + id, null, new ActionPayload { Name = name, Anchor = folderId })], refusal =>
                {
                    if (refusal == OutboxRefusal.None) { then?.Invoke(uri, name); return; }
                    if (!ReferenceEquals(scope, Entities.Current)) return;
                    new Playlist(slot).SettleCreate(ok: false);
                    ReadRootlistBack(scope);
                    Entities.Publish();
                    SayRefusal(refusal);
                });
            }

            /// <summary>The optimistic row: staged and committed like any answer, at THIN authority so the server's own read
            /// overwrites it.</summary>
            static int Seed(Scope scope, string uri, string name)
            {
                if (!EntityId.TryParseGid(uri.AsSpan(), out var id)) return Table.None;
                var staging = Staging.Rent();
                staging.Epoch = scope.Epoch;
                ref var row = ref staging.Playlists.RowFor(new StagedId(id), Authority.Thin,
                    (uint)(PlaylistFields.Identity | PlaylistFields.Capabilities));
                row.Title = staging.AddText(System.Text.Encoding.UTF8.GetBytes(name));
                row.OwnerUri = new StagedId(scope.Users.Id[scope.MeSlot]);
                row.Caps = (byte)LibraryCaps.Owner;
                row.Flags = (uint)PlaylistFlags.Public;
                row.FlagsMask = (uint)PlaylistFlags.Public;
                Entities.Commit(staging);
                Staging.Return(staging);
                int slot = scope.Playlists.Slot(id);
                new Playlist(slot).MarkCreatePending();
                scope.Edges.PlaylistTracks.Replace(slot, ReadOnlySpan<int>.Empty, ReadOnlySpan<PlaylistTrackEdge>.Empty,
                                                   EdgeState.Complete, 0);
                return slot;
            }

            public static void DepositTracks(string playlistUri, string name, DragPayload payload) => Deposit(playlistUri, name, payload);

            /// <summary>Copy a payload's tracks into a playlist the pane already decided is writable: the playlist edit
            /// host's add (optimistic rows, one ADD add_last when sent, "Added to {name}"). A drop of a list onto itself is
            /// a reorder the page owns, never a copy.</summary>
            static void Deposit(string playlistUri, string name, DragPayload payload)
            {
                if (!CanEdit(out _, out _)) { SignIn(); return; }
                if (string.Equals(payload.SourcePlaylistUri, playlistUri, StringComparison.Ordinal)
                    || string.Equals(payload.Uri, playlistUri, StringComparison.Ordinal)) return;
                string[] episodes = payload.EpisodeUris();   // a podcast row's episodes, read here on the UI thread
                Task<Track[]> resolving;
                try { resolving = payload.ResolveTracksAsync(); }
                catch (Exception ex)
                {
                    Log.Warn("library", "a deposit's tracks could not be resolved", ex);
                    return;
                }
                resolving.ContinueWith(t =>
                {
                    Track[] tracks = t.IsCompletedSuccessfully ? t.Result : [];
                    Post(() =>
                    {
                        var scope = Entities.Current;
                        if (!scope.Playlists.TryGetSlot(playlistUri.AsSpan(), out int slot) || slot <= Table.None) { Unavailable(); return; }
                        PlaylistEdits.AddTracks(new Playlist(slot), tracks, null, null, episodes);
                    });
                }, TaskScheduler.Default);
            }
        }

        // ══ 4. the adapter (IActionProvider) ═════════════════════════════════════════════════════════════════════════

        /// <summary>THE SPOTIFY ADAPTER for playlist and rootlist actions (§7.2): the old write code, run when the outbox
        /// says, against the server's state at that moment. Library actions (likes, saves, follows, pins) are another
        /// adapter's (O10); <see cref="Supports"/> says which kinds are this one's.</summary>
        internal sealed class PlaylistActions : IActionProvider
        {
            public static readonly PlaylistActions Instance = new();

            PlaylistActions() { }

            public string ProviderId => ActionProviderId;

            /// <summary>The kinds this adapter sends: a playlist's rows and header, creates, the rootlist and its folders.</summary>
            public static bool Handles(ActionKind k) => k is ActionKind.ListAdd or ActionKind.ListRemove or ActionKind.ListMove
                or ActionKind.ListRename or ActionKind.ListDescribe or ActionKind.ListCreate or ActionKind.RootAdd or ActionKind.RootRemove
                or ActionKind.RootMove or ActionKind.FolderCreate or ActionKind.FolderRename or ActionKind.FolderRemove;

            public ActionSupport Supports(ActionKind kind, string target) => Handles(kind) ? ActionSupport.Deferrable : ActionSupport.NotSupported;

            public ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct)
            {
                PendingAction[] rows = run.ToArray();
                if (rows.Length == 0) return ValueTask.FromResult(Array.Empty<ActionResult>());
                bool list = OutboxRules.LaneOf(rows[0].Kind, rows[0].Target).StartsWith("list:", StringComparison.Ordinal);
                return new ValueTask<ActionResult[]>(OnApi(() => list ? ApplyList(rows) : ApplyRoot(rows), () => Fill(rows.Length, ActionOutcome.Unreachable), ct));
            }

            public ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct)
            {
                PendingAction[] rows = uncertain.ToArray();
                if (rows.Length == 0) return ValueTask.FromResult(Array.Empty<ResolveResult>());
                return new ValueTask<ResolveResult[]>(OnApi(() => Resolve(rows), static () => throw new IOException("the api workers refused the resolve"), ct));
            }

            /// <summary>The work runs on an api worker (the old verbs' <c>Net.Run</c>); a worker that will not take it means
            /// nothing left (<paramref name="notSent"/>). A cancel abandons the wait, not the request: the host then
            /// marks the run Uncertain (7.6.1).</summary>
            static async Task<T> OnApi<T>(Func<T> work, Func<T> notSent, CancellationToken ct)
            {
                var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!Net.Run(() =>
                    {
                        try { done.TrySetResult(work()); }
                        catch (Exception ex) { done.TrySetException(ex); }
                    }))
                    return notSent();
                return await done.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            static ActionResult[] Fill(int n, ActionOutcome outcome, string? detail = null)
            {
                var results = new ActionResult[n];
                Array.Fill(results, ActionResult.Of(outcome, detail));
                return results;
            }

            /// <summary>An answered HTTP status → the outcome. 0 (nothing answered) is the caller's to place: before the
            /// write left it is Unreachable, after it the run has no answer.</summary>
            static ActionOutcome OutcomeOf(int status) => status switch
            {
                >= 200 and < 300 => ActionOutcome.Applied,
                401 => ActionOutcome.AuthRequired,
                403 => ActionOutcome.Forbidden,
                404 or 410 => ActionOutcome.Gone,
                409 => ActionOutcome.Conflict,
                429 or >= 500 => ActionOutcome.RetryLater,
                0 => ActionOutcome.Unreachable,
                _ => ActionOutcome.Invalid,
            };

            static ActionResult ResultOf(in Api.Result r, string? assigned = null)
                => new(OutcomeOf(r.Status), null, r.Ok ? assigned : null, r.RetryAfterSeconds * 1000, r.Ok ? null : "status " + r.Status);

            static string UserOf(PendingAction row)
                => row.Account.StartsWith(ActionProviderId + ":", StringComparison.Ordinal) ? row.Account[(ActionProviderId.Length + 1)..] : row.Account;

            static string IdOf(string uri) => EntityUri.IdOf(uri.AsSpan()).ToString();

            static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            static bool Definitive(ActionOutcome o) => o is ActionOutcome.Applied or ActionOutcome.AlreadyApplied or ActionOutcome.Forbidden
                or ActionOutcome.Gone or ActionOutcome.Invalid;

            // ── a playlist's lane: add · remove · move · rename · describe ──────────────────────────────────────────

            /// <summary>API THREAD. The old runner (read the head, POST /changes, one retry on 409 where the op is
            /// keyed-exact; a reorder that loses a race is a Conflict, which the outbox rebases once), with the ops built
            /// against the rows that read returned.</summary>
            static ActionResult[] ApplyList(PendingAction[] rows)
            {
                string target = rows[0].Target;
                if (!target.StartsWith(PlaylistPrefix, StringComparison.Ordinal))
                    return Fill(rows.Length, ActionOutcome.Invalid, "not a Spotify playlist");
                if (!Egress.Admits(target.AsSpan())) return Fill(rows.Length, ActionOutcome.Invalid, "egress refused");
                string id = IdOf(target), username = UserOf(rows[0]);
                ActionKind kind = rows[0].Kind;
                bool retry409 = kind != ActionKind.ListMove;
                var results = new ActionResult[rows.Length];
                var decided = new bool[rows.Length];
                Span<byte> head = stackalloc byte[Encode.MaxRevisionBytes];
                int status = 0, dropped = 0, retryAfterMs = 0;
                bool answered = false, sent = false;
                for (int attempt = 0; attempt < (retry409 ? 2 : 1); attempt++)
                {
                    Api.Result read = Net.Playlist(id);
                    if (!read.Ok)
                    {
                        if (read.Status == 0 && !answered) return Fill(rows.Length, ActionOutcome.Unreachable);
                        if (read.Status != 0) { status = read.Status; answered = true; }
                        break;
                    }
                    int length = Encode.ResultingRevision(read.Bytes, head);
                    if (length == 0) { status = answered ? status : 500; answered = true; break; }
                    bool known = PlaylistOps.TryDecodeContents(read.Bytes, out var items, out _, out bool truncated, out _) && !truncated;
                    Array.Clear(decided);
                    var ops = new List<PlaylistOp>(2);
                    dropped = 0;
                    switch (kind)
                    {
                        case ActionKind.ListAdd: BuildAdds(rows, items, known, ops, results, decided); break;
                        case ActionKind.ListRemove: BuildRemoves(rows, items, known, ops, results, decided); break;
                        case ActionKind.ListMove: dropped = BuildMoves(rows, items, known, ops, results, decided); break;
                        default: BuildHeader(rows, read.Bytes, ops, results, decided); break;
                    }
                    if (ops.Count == 0) { sent = false; break; }
                    if (kind == ActionKind.ListAdd) RecordAdds(rows, decided, items);
                    Api.Result r = Net.PlaylistChanges(id, Encode.PlaylistChanges(head[..length], ops, username, NowMs(), Encode.NewNonce()));
                    if (r.Status == 0) throw new IOException("no answer to a playlist change");
                    sent = answered = true;
                    status = r.Status;
                    retryAfterMs = r.RetryAfterSeconds * 1000;
                    if (r.Ok || status != 409) break;
                }
                ActionOutcome outcome = sent || answered ? OutcomeOf(status) : ActionOutcome.AlreadyApplied;
                for (int i = 0; i < rows.Length; i++)
                {
                    if (decided[i]) continue;
                    results[i] = new ActionResult(outcome, null, null, outcome == ActionOutcome.RetryLater ? retryAfterMs : 0,
                                                  outcome is ActionOutcome.Applied ? null : "status " + status);
                }
                for (int i = 0; i < rows.Length; i++) if (Definitive(results[i].Outcome)) PreSend.Forget(rows[i].Key);
                AfterList(rows, target, results, dropped);
                return results;
            }

            /// <summary>ADD, one op per chain: a row whose anchor is the previous row's item joins its op (a gesture's rows
            /// are chained, so a drop of N songs is ONE ADD of N items, as before). The op goes after its anchor when it is
            /// still there, at the position the user saw when it had none, otherwise to the end (§7.7). An item id already
            /// in the list is AlreadyApplied: repeat-safe by identity.</summary>
            static void BuildAdds(PendingAction[] rows, WireItem[] items, bool known, List<PlaylistOp> ops, ActionResult[] results, bool[] decided)
            {
                var work = new List<string?>(items.Length + rows.Length);
                foreach (WireItem it in items) work.Add(it.ItemId);
                List<PlaylistMember>? members = null;
                int insertAt = -1;   // -1: add last
                string? previous = null;
                for (int i = 0; i < rows.Length; i++)
                {
                    PendingAction row = rows[i];
                    ActionPayload p = row.Read();
                    string itemId = p.ItemId ?? Api.NewItemId();
                    if (work.Contains(itemId) || row.Subject is null)
                    {
                        decided[i] = true;
                        results[i] = ActionResult.Of(row.Subject is null ? ActionOutcome.Invalid : ActionOutcome.AlreadyApplied);
                        continue;
                    }
                    bool chained = members is not null && previous is not null && p.Anchor == previous;
                    if (!chained)
                    {
                        Flush();
                        members = [];
                        int anchorAt = p.Anchor is null ? -1 : work.IndexOf(p.Anchor);
                        // After the anchor when it is still there; the position the user saw when there was no anchor
                        // (the top) or the list is not held whole; otherwise the end (§7.7).
                        insertAt = anchorAt >= 0 ? anchorAt + 1
                                 : (p.Anchor is null || !known) && p.Position is int pos && pos >= 0 ? Math.Min(pos, work.Count)
                                 : -1;
                    }
                    members!.Add(new PlaylistMember(row.Subject, itemId, row.CreatedAtUtcMs));
                    previous = itemId;
                }
                Flush();

                void Flush()
                {
                    if (members is not { Count: > 0 } m) return;
                    if (insertAt < 0) { ops.Add(Encode.AppendTracks(m)); foreach (PlaylistMember x in m) work.Add(x.ItemId); }
                    else
                    {
                        ops.Add(new PlaylistOp(PlaylistOpKind.Add, FromIndex: insertAt, Items: m));
                        for (int k = 0; k < m.Count; k++) work.Insert(Math.Min(insertAt + k, work.Count), m[k].ItemId);
                    }
                    members = null;
                }
            }

            /// <summary>ONE keyed REM, as before. An item already gone is satisfied (§7.7).</summary>
            static void BuildRemoves(PendingAction[] rows, WireItem[] items, bool known, List<PlaylistOp> ops, ActionResult[] results, bool[] decided)
            {
                var members = new List<PlaylistMember>(rows.Length);
                for (int i = 0; i < rows.Length; i++)
                {
                    ActionPayload p = rows[i].Read();
                    if (p.ItemId is null || rows[i].Subject is null) { decided[i] = true; results[i] = ActionResult.Of(ActionOutcome.Invalid, "no item identity"); continue; }
                    if (known && IndexOf(items, p.ItemId) < 0) { decided[i] = true; results[i] = ActionResult.Of(ActionOutcome.AlreadyApplied, "already gone"); continue; }
                    members.Add(new PlaylistMember(rows[i].Subject!, p.ItemId));
                }
                if (members.Count > 0) ops.Add(new PlaylistOp(PlaylistOpKind.Remove, Items: members, ItemsAsKey: true));
            }

            /// <summary>Keyed MOV, one per chain (a block move is chained, so it is ONE MOV as before): after its anchor, or
            /// first. A move whose item or anchor is gone is dropped (§7.7); the count drives the one notice.</summary>
            static int BuildMoves(PendingAction[] rows, WireItem[] items, bool known, List<PlaylistOp> ops, ActionResult[] results, bool[] decided)
            {
                int dropped = 0;
                int i = 0;
                while (i < rows.Length)
                {
                    int start = i;
                    string? previous = rows[i].Read().ItemId;
                    i++;
                    while (i < rows.Length)
                    {
                        ActionPayload next = rows[i].Read();
                        if (next.Anchor is null || next.Anchor != previous) break;
                        previous = next.ItemId;
                        i++;
                    }
                    ActionPayload head = rows[start].Read();
                    int anchorAt = head.Anchor is null ? -1 : IndexOf(items, head.Anchor);
                    bool anchorGone = head.Anchor is not null && anchorAt < 0;
                    var members = new List<PlaylistMember>(i - start);
                    for (int k = start; k < i; k++)
                    {
                        ActionPayload p = rows[k].Read();
                        bool gone = p.ItemId is null || rows[k].Subject is null || (known && IndexOf(items, p.ItemId) < 0);
                        if (gone || anchorGone)
                        {
                            decided[k] = true;
                            results[k] = ActionResult.Of(ActionOutcome.AlreadyApplied, "move dropped");
                            dropped++;
                            continue;
                        }
                        members.Add(new PlaylistMember(rows[k].Subject!, p.ItemId!));
                    }
                    if (members.Count == 0) continue;
                    ops.Add(head.Anchor is null
                        ? new PlaylistOp(PlaylistOpKind.Move, Items: members, ItemsAsKey: true, Anchor: PlaylistMoveAnchor.First)
                        : new PlaylistOp(PlaylistOpKind.Move, Items: members, ItemsAsKey: true, Anchor: PlaylistMoveAnchor.AfterItem,
                                         AnchorItemId: head.Anchor, AnchorUri: items[anchorAt].Uri));
                }
                return dropped;
            }

            /// <summary>UPDATE_LIST, as before. The offline text is applied only while the server still has the text the
            /// user saw (§7.7): already the new text is satisfied, a third text is a Conflict (rebased once, then failed
            /// softly into the Sync group).</summary>
            static void BuildHeader(PendingAction[] rows, ReadOnlySpan<byte> read, List<PlaylistOp> ops, ActionResult[] results, bool[] decided)
            {
                Pl.ListAttributes? attrs = null;
                try { attrs = Pl.SelectedListContent.Parser.ParseFrom(read).Attributes; }
                catch (Google.Protobuf.InvalidProtocolBufferException) { }
                string? name = attrs?.HasName == true ? attrs.Name : null;
                string description = attrs?.HasDescription == true ? attrs.Description : "";
                for (int i = 0; i < rows.Length; i++)
                {
                    ActionPayload p = rows[i].Read();
                    bool rename = rows[i].Kind == ActionKind.ListRename;
                    string text = p.Name ?? "";
                    string? now = rename ? name : description;
                    if (attrs is not null && now == text) { decided[i] = true; results[i] = ActionResult.Of(ActionOutcome.AlreadyApplied); continue; }
                    if (attrs is not null && p.Seen is not null && now is not null && now != p.Seen)
                    {
                        decided[i] = true;
                        results[i] = ActionResult.Of(ActionOutcome.Conflict, "changed elsewhere");
                        continue;
                    }
                    if (rename) { if (text.Length == 0) { decided[i] = true; results[i] = ActionResult.Of(ActionOutcome.Invalid, "empty name"); continue; } }
                    ops.Add(new PlaylistOp(PlaylistOpKind.UpdateList, Patch: rename ? new PlaylistListPatch(Name: text)
                        : text.Length == 0 ? new PlaylistListPatch(ClearDescription: true) : new PlaylistListPatch(Description: text)));
                }
            }

            static int IndexOf(WireItem[] items, string itemId)
            {
                for (int i = 0; i < items.Length; i++) if (string.Equals(items[i].ItemId, itemId, StringComparison.Ordinal)) return i;
                return -1;
            }

            /// <summary>The rows around an add's anchor a resolve counts the song in (7.6.1): the whole list without an
            /// anchor, else the anchor's neighbourhood, widened by what the add itself would put there.</summary>
            const int Neighbourhood = 8;

            static int Occurrences(WireItem[] items, string song, string? anchor, int added)
            {
                int from = 0, to = items.Length;
                int a = anchor is null ? -1 : IndexOf(items, anchor);
                if (a >= 0) { from = Math.Max(0, a - Neighbourhood); to = Math.Min(items.Length, a + 1 + Neighbourhood + added); }
                int n = 0;
                for (int i = from; i < to; i++) if (string.Equals(items[i].Uri, song, StringComparison.Ordinal)) n++;
                return n;
            }

            /// <summary>The durable pre-send record of the adds about to leave: the song's occurrences now (7.6.1).</summary>
            static void RecordAdds(PendingAction[] rows, bool[] decided, WireItem[] items)
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    if (decided[i] || rows[i].Subject is not { } song) continue;
                    PreSend.Put(rows[i].Key, new PreSend.Record(rows[i].Kind, rows[i].Target, null, rows[i].SentAtUtcMs,
                        Occurrences(items, song, rows[i].Read().Anchor, 0)));
                }
            }

            /// <summary>What the old verbs did after the answer, posted to the UI thread: a settled lane reads its rows back
            /// (in full — the optimistic write forgot the held head); a lane that still has actions waiting is not read
            /// over (its optimistic rows would go); a refusal for good reads the server's truth back; dropped reorders get
            /// their one notice.</summary>
            static void AfterList(PendingAction[] run, string target, ActionResult[] results, int dropped)
            {
                bool failed = false;
                foreach (ActionResult r in results) failed |= r.Outcome is ActionOutcome.Forbidden or ActionOutcome.Gone or ActionOutcome.Invalid;
                Post(() =>
                {
                    var scope = Entities.Current;
                    if (scope is null || !scope.Playlists.TryGetSlot(target.AsSpan(), out int slot) || slot <= Table.None) return;
                    if (dropped > 0)
                        Notify.Say(Loc.Format("detail.edit.reorderDropped", ("name", Entities.Strings.Resolve(new Playlist(slot).TitleId))),
                                   InfoBarSeverity.Informational, dedupeKey: "playlist.reorder-dropped:" + target);
                    if (failed) Entities.ForgetListRevision(scope, EdgeRelation.PlaylistTracks, slot);
                    Entities.RefreshEdge(FetchEdge.PlaylistTracks, slot);
                });
            }

            /// <summary>Does the lane hold an action, other than this run's, that is not yet settled?</summary>
            static bool OthersWaiting(string lane, PendingAction[] run)
            {
                foreach (PendingAction r in Outbox.LaneRows(lane))
                {
                    if (r.State == ActionState.Failed) continue;
                    bool mine = false;
                    foreach (PendingAction m in run) if (m.Id == r.Id) { mine = true; break; }
                    if (!mine) return true;
                }
                return false;
            }

            // ── the rootlist lane: create · follow · unfollow · move · folders ───────────────────────────────────────

            static ActionResult[] ApplyRoot(PendingAction[] rows)
            {
                if (rows[0].Kind == ActionKind.ListCreate)
                {
                    var created = new ActionResult[rows.Length];
                    for (int i = 0; i < rows.Length; i++)
                    {
                        created[i] = CreateOne(rows[i]);
                        if (Definitive(created[i].Outcome)) PreSend.Forget(rows[i].Key);
                    }
                    AfterRoot(rows);
                    return created;
                }
                ActionResult[] results = ApplyRootlist(rows);
                AfterRoot(rows);
                return results;
            }

            /// <summary>API THREAD. THE rootlist write: read the live stream, build each action's ops against the stream
            /// the previous ones left (an action that is already true, or whose item is gone, sends nothing), and send them
            /// as ONE delta against the head that read returned.</summary>
            static ActionResult[] ApplyRootlist(PendingAction[] rows)
            {
                string username = UserOf(rows[0]);
                Api.Result read = Net.Rootlist(username);
                if (!read.Ok) return read.Status == 0 ? Fill(rows.Length, ActionOutcome.Unreachable) : Fill(rows.Length, OutcomeOf(read.Status), "status " + read.Status);
                Span<byte> head = stackalloc byte[Encode.MaxRevisionBytes];
                int length = Encode.ResultingRevision(read.Bytes, head);
                if (length == 0) return Fill(rows.Length, ActionOutcome.RetryLater, "no head");
                IReadOnlyList<RootlistEntry> current = EntriesOf(read.Bytes);
                var results = new ActionResult[rows.Length];
                var decided = new bool[rows.Length];
                var ops = new List<PlaylistOp>(rows.Length);
                long now = NowMs();
                for (int i = 0; i < rows.Length; i++)
                {
                    PlaylistOp[]? built = BuildRoot(rows[i], current, now, out ActionOutcome skip);
                    if (built is null) { decided[i] = true; results[i] = ActionResult.Of(skip); continue; }
                    try { current = Encode.ApplyLocally(current, built); }
                    catch (ArgumentOutOfRangeException) { decided[i] = true; results[i] = ActionResult.Of(ActionOutcome.Invalid, "does not apply"); continue; }
                    ops.AddRange(built);
                }
                if (ops.Count == 0) return results;
                Api.Result r = Net.RootlistChanges(username, Encode.RootlistChanges(head[..length], ops, username, now, Encode.NewNonce()));
                if (r.Status == 0) throw new IOException("no answer to a rootlist change");
                for (int i = 0; i < rows.Length; i++) if (!decided[i]) results[i] = ResultOf(r);
                return results;
            }

            /// <summary>One action's rootlist ops (the old gesture's builder), or null with what that means.</summary>
            static PlaylistOp[]? BuildRoot(PendingAction row, IReadOnlyList<RootlistEntry> entries, long now, out ActionOutcome skip)
            {
                ActionPayload p = row.Read();
                skip = ActionOutcome.AlreadyApplied;
                switch (row.Kind)
                {
                    case ActionKind.RootAdd:
                        if (row.Subject is null) { skip = ActionOutcome.Invalid; return null; }
                        return Encode.RootlistRemove(entries, row.Subject) is null ? [Encode.RootlistAdd(row.Subject, 0, row.CreatedAtUtcMs)] : null;
                    case ActionKind.RootRemove:
                        return row.Subject is not null && Encode.RootlistRemove(entries, row.Subject) is { } remove ? [remove] : null;
                    case ActionKind.RootMove:
                    {
                        if (p.ItemId is null || p.Anchor is null) { skip = ActionOutcome.Invalid; return null; }
                        // A move whose item or anchor is gone, or that is already true, is dropped (§7.7).
                        return Encode.TryBuildMove(entries, RefOf(p.ItemId), RefOf(p.Anchor), (RootlistDropPlacement)(p.Position ?? 0), out var op, out _)
                            ? [op] : null;
                    }
                    case ActionKind.FolderCreate:
                    {
                        string groupId = GroupIdOfTarget(row.Target);
                        if (Encode.FindFolderStart(entries, groupId) >= 0) return null;
                        int at = Math.Max(0, Encode.PlacementIndex(entries, p.Anchor));   // a parent that vanished: the top
                        return Encode.CreateFolder(entries, groupId, p.Name ?? "", at, row.CreatedAtUtcMs);
                    }
                    case ActionKind.FolderRename:
                    {
                        string groupId = GroupIdOfTarget(row.Target);
                        int start = Encode.FindFolderStart(entries, groupId);
                        if (start < 0) { skip = ActionOutcome.Gone; return null; }
                        if (Encode.FolderNameOf(entries[start].Uri) == (p.Name ?? "")) return null;
                        return Encode.RenameFolder(entries, groupId, p.Name ?? "", now);
                    }
                    case ActionKind.FolderRemove:
                    {
                        string groupId = GroupIdOfTarget(row.Target);
                        if (Encode.FindFolderStart(entries, groupId) < 0) return null;
                        var built = Encode.DeleteFolder(entries, groupId);
                        if (built is null) skip = ActionOutcome.Invalid;
                        return built;
                    }
                    default:
                        skip = ActionOutcome.Invalid;
                        return null;
                }
            }

            /// <summary>A rootlist key: a playlist's uri, or a folder's bare group id.</summary>
            static RootlistItemRef RefOf(string key) => new(key, IsFolder: !key.Contains(':', StringComparison.Ordinal));

            static List<RootlistEntry> EntriesOf(ReadOnlySpan<byte> selectedListContent)
            {
                var uris = new List<string>();
                var stamps = new List<long>();
                try
                {
                    if (Pl.SelectedListContent.Parser.ParseFrom(selectedListContent).Contents is { } contents)
                        foreach (Pl.Item item in contents.Items)
                        {
                            uris.Add(item.Uri);
                            stamps.Add(item.Attributes?.HasTimestamp == true ? item.Attributes.Timestamp : 0);
                        }
                }
                catch (Google.Protobuf.InvalidProtocolBufferException) { }
                return Encode.EntriesFromUris(uris, stamps);
            }

            /// <summary>API THREAD. The old create: the client-minted /changes create, then the rootlist ADD at its placement
            /// (one retry against a fresh head on a 409). Repeat-safe by its id: once the pre-send record says it left
            /// before, a read of the id says whether to create it again, and a rootlist that already holds it is filed.</summary>
            static ActionResult CreateOne(PendingAction row)
            {
                if (!row.Target.StartsWith(LocalPlaylistPrefix, StringComparison.Ordinal)) return ActionResult.Of(ActionOutcome.Invalid, "not a local playlist");
                string id = row.Target[LocalPlaylistPrefix.Length..];
                string uri = PlaylistPrefix + id, username = UserOf(row);
                ActionPayload p = row.Read();
                string name = p.Name ?? "";
                bool exists = false;
                if (PreSend.TryGet(row.Key, out _))
                {
                    Api.Result probe = Net.Playlist(id);
                    if (probe.Ok) exists = true;
                    else if (probe.Status == 0) return ActionResult.Of(ActionOutcome.Unreachable);
                    else if (probe.Status is not (404 or 410)) return ResultOf(probe);
                }
                PreSend.Put(row.Key, new PreSend.Record(ActionKind.ListCreate, uri, name, row.SentAtUtcMs, 0));
                if (!exists)
                {
                    Api.Result created = Net.PlaylistCreate(id, Encode.CreateChanges(name, username, row.CreatedAtUtcMs, Encode.NewNonce()));
                    if (created.Status == 0) throw new IOException("no answer to a playlist create");
                    if (!created.Ok) return ResultOf(created);
                }

                Span<byte> revision = stackalloc byte[Encode.MaxRevisionBytes];
                Api.Result filed = default;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Api.Result read = Net.Rootlist(username);
                    // The playlist exists; its filing did not leave. Pending again: the next send skips the create.
                    if (!read.Ok) return read.Status == 0 ? ActionResult.Of(ActionOutcome.Unreachable) : ResultOf(read);
                    int length = Encode.ResultingRevision(read.Bytes, revision);
                    if (length == 0) return ActionResult.Of(ActionOutcome.RetryLater, "no head");
                    var entries = EntriesOf(read.Bytes);
                    if (Encode.FindPlaylistIndex(entries, uri) >= 0) return new ActionResult(ActionOutcome.Applied, null, uri, 0, null);
                    int at = Math.Max(0, Encode.PlacementIndex(entries, p.Anchor));
                    filed = Net.RootlistChanges(username, Encode.RootlistChanges(revision[..length], [Encode.RootlistAdd(uri, at, NowMs())], username, NowMs(), Encode.NewNonce()));
                    if (filed.Status == 0) throw new IOException("no answer to a created playlist's filing");
                    if (filed.Status != 409) break;
                }
                if (!filed.Ok) Log.Warn("library", "created playlist not filed in the rootlist (status " + filed.Status + ")");
                return ResultOf(filed, uri);
            }

            /// <summary>The rootlist lane settled: read it back in full when nothing else waits on it (its optimistic tree is
            /// the user's until then), exactly as a refused write always did.</summary>
            static void AfterRoot(PendingAction[] run) => Post(() =>
            {
                var scope = Entities.Current;
                if (!IsAccountScope(scope) || OthersWaiting("root", run)) return;
                ReadRootlistBack(scope);
            });

            // ── 7.6.1: resolve a lost answer, reads only ───────────────────────────────────────────────────────────────

            /// <summary>API THREAD. Each uncertain row against the server's state now; one read per lane. A read with no
            /// answer throws: the outbox asks again later.</summary>
            static ResolveResult[] Resolve(PendingAction[] rows)
            {
                var results = new ResolveResult[rows.Length];
                bool list = OutboxRules.LaneOf(rows[0].Kind, rows[0].Target).StartsWith("list:", StringComparison.Ordinal);
                if (list) ResolveList(rows, results); else ResolveRoot(rows, results);
                return results;
            }

            static void ResolveList(PendingAction[] rows, ResolveResult[] results)
            {
                string target = rows[0].Target;
                Api.Result read = target.StartsWith(PlaylistPrefix, StringComparison.Ordinal) ? Net.Playlist(IdOf(target)) : default;
                if (read.Status == 0) throw new IOException("no answer to a resolve read");
                if (!read.Ok && read.Status is not (404 or 410)) throw new IOException("a resolve read was refused (status " + read.Status + ")");
                WireItem[] items = [];
                bool listed = read.Ok && PlaylistOps.TryDecodeContents(read.Bytes, out items, out _, out _, out _);
                Pl.ListAttributes? attrs = null;
                if (read.Ok)
                {
                    try { attrs = Pl.SelectedListContent.Parser.ParseFrom(read.Bytes).Attributes; }
                    catch (Google.Protobuf.InvalidProtocolBufferException) { }
                }
                for (int i = 0; i < rows.Length; i++)
                {
                    PendingAction row = rows[i];
                    ActionPayload p = row.Read();
                    Resolved state;
                    switch (row.Kind)
                    {
                        case ActionKind.ListAdd:
                        {
                            if (!listed) { state = Resolved.NotApplied; break; }
                            // The client-minted item id is in the list: applied. Otherwise the occurrence count recorded
                            // when it left: grown by exactly the add is applied, unchanged is not, anything else is unclear.
                            if (p.ItemId is not null && IndexOf(items, p.ItemId) >= 0) { state = Resolved.Applied; break; }
                            if (!PreSend.TryGet(row.Key, out var rec) || row.Subject is null) { state = Resolved.NotApplied; break; }
                            int grown = Occurrences(items, row.Subject, p.Anchor, p.CountOrOne) - rec.Occurrences;
                            state = grown == p.CountOrOne ? Resolved.Applied : grown == 0 ? Resolved.NotApplied : Resolved.Ambiguous;
                            break;
                        }
                        case ActionKind.ListRemove:
                            state = !listed || p.ItemId is null || IndexOf(items, p.ItemId) < 0 ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        case ActionKind.ListMove:
                        {
                            int at = !listed || p.ItemId is null ? -1 : IndexOf(items, p.ItemId);
                            bool there = at < 0 || (p.Anchor is null ? at == 0 : at > 0 && items[at - 1].ItemId == p.Anchor);
                            state = there ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        }
                        default:   // ListRename, ListDescribe: the text decides
                        {
                            if (attrs is null) { state = Resolved.Ambiguous; break; }
                            string now = row.Kind == ActionKind.ListRename ? attrs.Name : attrs.HasDescription ? attrs.Description : "";
                            state = now == (p.Name ?? "") ? Resolved.Applied : now == p.Seen ? Resolved.NotApplied : Resolved.Ambiguous;
                            break;
                        }
                    }
                    results[i] = new ResolveResult(state, null, null);
                    if (state == Resolved.Applied) PreSend.Forget(row.Key);
                }
            }

            static void ResolveRoot(PendingAction[] rows, ResolveResult[] results)
            {
                string username = UserOf(rows[0]);
                Api.Result read = Net.Rootlist(username);
                if (!read.Ok) throw new IOException("a resolve read of the rootlist failed (status " + read.Status + ")");
                List<RootlistEntry> entries = EntriesOf(read.Bytes);
                for (int i = 0; i < rows.Length; i++)
                {
                    PendingAction row = rows[i];
                    ActionPayload p = row.Read();
                    string? assigned = null;
                    Resolved state;
                    switch (row.Kind)
                    {
                        case ActionKind.ListCreate:
                        {
                            // The client token (§7.6.1's last case): the id we minted answers a read, and the rootlist files
                            // it. Never ambiguous. Exists but not filed: NotApplied, and the resend skips the create.
                            string id = row.Target.StartsWith(LocalPlaylistPrefix, StringComparison.Ordinal) ? row.Target[LocalPlaylistPrefix.Length..] : IdOf(row.Target);
                            string uri = PlaylistPrefix + id;
                            Api.Result probe = Net.Playlist(id);
                            if (probe.Status == 0) throw new IOException("no answer to a create's resolve read");
                            bool exists = probe.Ok;
                            if (!exists && probe.Status is not (404 or 410)) throw new IOException("a create's resolve read was refused (status " + probe.Status + ")");
                            bool filed = Encode.FindPlaylistIndex(entries, uri) >= 0;
                            state = exists && filed ? Resolved.Applied : Resolved.NotApplied;
                            if (state == Resolved.Applied) assigned = uri;
                            break;
                        }
                        case ActionKind.RootAdd:
                            state = row.Subject is not null && Encode.FindPlaylistIndex(entries, row.Subject) >= 0 ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        case ActionKind.RootRemove:
                            state = row.Subject is null || Encode.FindPlaylistIndex(entries, row.Subject) < 0 ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        case ActionKind.RootMove:
                            state = p.ItemId is not null && p.Anchor is not null
                                    && Encode.TryBuildMove(entries, RefOf(p.ItemId), RefOf(p.Anchor), (RootlistDropPlacement)(p.Position ?? 0), out _, out _)
                                ? Resolved.NotApplied : Resolved.Applied;
                            break;
                        case ActionKind.FolderCreate:
                            state = Encode.FindFolderStart(entries, GroupIdOfTarget(row.Target)) >= 0 ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        case ActionKind.FolderRename:
                        {
                            int start = Encode.FindFolderStart(entries, GroupIdOfTarget(row.Target));
                            string now = start < 0 ? "" : Encode.FolderNameOf(entries[start].Uri);
                            state = start < 0 ? Resolved.NotApplied : now == (p.Name ?? "") ? Resolved.Applied : now == p.Seen ? Resolved.NotApplied : Resolved.Ambiguous;
                            break;
                        }
                        case ActionKind.FolderRemove:
                            state = Encode.FindFolderStart(entries, GroupIdOfTarget(row.Target)) < 0 ? Resolved.Applied : Resolved.NotApplied;
                            break;
                        default:
                            state = Resolved.NotApplied;
                            break;
                    }
                    results[i] = new ResolveResult(state, assigned, null);
                    if (state == Resolved.Applied) PreSend.Forget(row.Key);
                }
            }
        }

        // ══ 5. the adapter's durable pre-send record (7.6.1) ═════════════════════════════════════════════════════════

        /// <summary>What the adapter writes down before a create or an add leaves, keyed by the action's idempotency key:
        /// the kind, the target, a create's name, when it left, and an add's occurrence count. A JSON file beside
        /// offline.db, replaced atomically and flushed to the disk before the request goes. A record goes when its action
        /// is answered for good; one older than 60 days is dropped at load. A record that cannot be written is logged and
        /// the send goes on: the identity answers (the minted id, the item id) do not need it.</summary>
        internal static class PreSend
        {
            internal readonly record struct Record(ActionKind Kind, string Target, string? Name, long SentAtUtcMs, int Occurrences);

            const long KeepMs = 60L * 24 * 60 * 60 * 1000;
            static readonly Lock s_lock = new();
            static Dictionary<string, Record>? s_map;

            static string FilePath => Path.Combine(Platform.LocalFolder, "Offline", "outbox-presend.json");

            public static bool TryGet(string key, out Record record)
            {
                lock (s_lock) return Map().TryGetValue(key, out record);
            }

            public static void Put(string key, Record record)
            {
                lock (s_lock)
                {
                    Map()[key] = record;
                    Save();
                }
            }

            public static void Forget(string key)
            {
                lock (s_lock)
                {
                    if (Map().Remove(key)) Save();
                }
            }

            static Dictionary<string, Record> Map()
            {
                if (s_map is not null) return s_map;
                s_map = new Dictionary<string, Record>(StringComparer.Ordinal);
                try
                {
                    if (!File.Exists(FilePath)) return s_map;
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(FilePath));
                    long cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - KeepMs;
                    foreach (JsonProperty e in doc.RootElement.EnumerateObject())
                    {
                        JsonElement v = e.Value;
                        long sent = v.GetProperty("sentAt").GetInt64();
                        if (sent != 0 && sent < cutoff) continue;
                        s_map[e.Name] = new Record((ActionKind)v.GetProperty("kind").GetInt32(), v.GetProperty("target").GetString() ?? "",
                            v.TryGetProperty("name", out JsonElement n) ? n.GetString() : null, sent, v.GetProperty("occurrences").GetInt32());
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
                {
                    Log.Warn("outbox", "the pre-send record is unreadable; starting it again", ex);
                }
                return s_map;
            }

            static void Save()
            {
                try
                {
                    string path = FilePath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    string tmp = path + ".tmp";
                    using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        using (var w = new Utf8JsonWriter(stream))
                        {
                            w.WriteStartObject();
                            foreach ((string key, Record r) in s_map!)
                            {
                                w.WriteStartObject(key);
                                w.WriteNumber("kind", (int)r.Kind);
                                w.WriteString("target", r.Target);
                                if (r.Name is not null) w.WriteString("name", r.Name);
                                w.WriteNumber("sentAt", r.SentAtUtcMs);
                                w.WriteNumber("occurrences", r.Occurrences);
                                w.WriteEndObject();
                            }
                            w.WriteEndObject();
                        }
                        stream.Flush(flushToDisk: true);
                    }
                    File.Move(tmp, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("outbox", "the pre-send record was not written", ex);
                }
            }
        }
    }
}
