using System.Security.Cryptography;
using System.Text.Json;
using FluentGpu.Signals;
using Google.Protobuf;
using Pl = Wavee.Protocol.Playlist;

namespace Wavee;

public static partial class Spotify
{
    public static partial class Podcasts
    {
        static readonly Api.Query SavedLibraryQuery = new("libraryV3",
            "390c78e5b951029bad359785e69b07b536a509c581cbcd0aded5e5067f187455", true);
        static readonly SemaphoreSlim SavedNetwork = new(1, 1);
        static readonly HashSet<EntityId> SavedIds = [];
        static Scope? s_savedScope;
        static string s_savedUri = "";
        static EntityId[] s_savedEpisodes = [];
        static bool s_savedReady, s_savedBusy, s_savedRefreshAgain, s_savedFailed;
        static int s_savedStatus;
        /// <summary>The waiting saves and unsaves (offline plan 7.5): episode → saved, overlaid on <see cref="SavedIds"/>
        /// until the action leaves the outbox (Spotify.Library.Actions.cs). UI thread.</summary>
        static Dictionary<EntityId, bool> s_savedOverlay = [];
        static Timer? s_savedPushTimer;

        /// <summary>Ready/Empty split apart from a genuine transport failure (§D3.1): a successful read with zero
        /// items, or a 404 confirming the account has no listen-later playlist at all, both land as Empty — never
        /// Failed. Failed means we have never once landed data and the last attempt did not come back at all.</summary>
        public enum SavedReadState { Pending, Ready, Empty, Failed }

        public static readonly Signal<uint> SavedChanged = new(0);
        public static bool SavedReady { get { _ = SavedChanged.Value; return IsSavedScope && s_savedReady; } }
        public static bool SavedFailed { get { _ = SavedChanged.Value; return SavedState == SavedReadState.Failed; } }
        public static SavedReadState SavedState
        {
            get
            {
                _ = SavedChanged.Value;
                if (!IsSavedScope) return SavedReadState.Pending;
                if (s_savedReady) return s_savedEpisodes.Length > 0 ? SavedReadState.Ready : SavedReadState.Empty;
                return s_savedFailed ? SavedReadState.Failed : SavedReadState.Pending;
            }
        }
        public static bool SavedBusy { get { _ = SavedChanged.Value; return IsSavedScope && s_savedBusy; } }
        public static int SavedStatus { get { _ = SavedChanged.Value; return IsSavedScope ? s_savedStatus : 0; } }
        public static string SavedPlaylistUri { get { _ = SavedChanged.Value; return IsSavedScope ? s_savedUri : ""; } }

        static Scope? s_knownScope;
        static string s_knownUri = "";

        /// <summary>The account's listen-later uri as far as anything knows it: this session's discovery, else the one
        /// persisted the last time it was discovered (<see cref="Platform.Keys.YourEpisodesUri"/>) — so a pinned Your
        /// Episodes is recognised on a cold start, before the Podcasts page ever reads it. "" when never discovered.</summary>
        public static string KnownSavedUri
        {
            get
            {
                _ = SavedChanged.Value;
                if (IsSavedScope && s_savedUri.Length > 0) return s_savedUri;
                var scope = Entities.Current;
                if (scope is null) return "";
                if (!ReferenceEquals(s_knownScope, scope))
                {
                    s_knownScope = scope;
                    s_knownUri = scope.Key.Account.Length > 0 ? Platform.Settings.Get(Platform.Keys.YourEpisodesUri(scope.Key.Account)) : "";
                }
                return s_knownUri;
            }
        }

        /// <summary>Keep the persisted listen-later uri in step with a landing that settled it ("" = the account has none).</summary>
        static void RememberSavedUri(Scope scope, string uri)
        {
            if (scope.Key.Account.Length == 0) return;
            if (ReferenceEquals(s_knownScope, scope) && string.Equals(s_knownUri, uri, StringComparison.Ordinal)) return;
            s_knownScope = scope;
            s_knownUri = uri;
            var key = Platform.Keys.YourEpisodesUri(scope.Key.Account);
            if (!string.Equals(Platform.Settings.Get(key), uri, StringComparison.Ordinal)) Platform.Settings.Set(key, uri);
        }
        public static EntityId[] SavedEpisodeIds { get { _ = SavedChanged.Value; return IsSavedScope ? (EntityId[])s_savedEpisodes.Clone() : []; } }
        static bool IsSavedScope => ReferenceEquals(s_savedScope, Entities.Current);

        public static bool IsSaved(Episode episode)
        {
            _ = SavedChanged.Value;
            if (!episode.IsValid) return false;
            if (s_savedOverlay.Count > 0 && s_savedOverlay.TryGetValue(episode.Id, out bool waiting)) return waiting;
            return IsSavedScope && SavedIds.Contains(episode.Id);
        }

        /// <summary>The library host's reconcile: the waiting episode actions, as they now stand. Bumps
        /// <see cref="SavedChanged"/> only when the overlay moved. UI thread.</summary>
        internal static void SetSavedOverlay(Scope scope, Dictionary<EntityId, bool> waiting)
        {
            if (waiting.Count == 0 && s_savedOverlay.Count == 0) return;
            bool same = waiting.Count == s_savedOverlay.Count;
            if (same)
                foreach (var (id, saved) in waiting)
                    if (!s_savedOverlay.TryGetValue(id, out bool had) || had != saved) { same = false; break; }
            if (same) return;
            s_savedOverlay = waiting;
            if (waiting.Count > 0) BindSaved(scope);
            SavedChanged.Value++;
        }

        static void BindSaved(Scope scope)
        {
            if (ReferenceEquals(s_savedScope, scope)) return;
            s_savedScope = scope; s_savedUri = ""; s_savedReady = false; s_savedBusy = false;
            s_savedRefreshAgain = false; s_savedStatus = 0; s_savedFailed = false; s_savedEpisodes = []; SavedIds.Clear();
            SavedChanged.Value++;
        }

        public static byte[] SavedLibraryBody(int offset)
        {
            var vars = new Api.Vars(SavedLibraryQuery);
            vars.W.WriteStartArray("filters"); vars.W.WriteEndArray();
            vars.W.WriteNull("order"); vars.W.WriteString("textFilter", "");
            vars.W.WriteStartArray("features");
            foreach (string feature in new[] { "LIKED_SONGS", "YOUR_EPISODES_V2", "PRERELEASES", "PRERELEASES_V2", "CLIPS", "EVENTS" })
                vars.W.WriteStringValue(feature);
            vars.W.WriteEndArray();
            vars.W.WriteNumber("limit", 50); vars.W.WriteNumber("offset", offset);
            vars.W.WriteBoolean("flatten", false);
            vars.W.WriteStartArray("expandedFolders"); vars.W.WriteEndArray();
            vars.W.WriteNull("folderUri"); vars.W.WriteBoolean("includeFoldersWhenFlattening", true);
            return vars.Finish();
        }

        public readonly record struct SavedDiscovery(string Uri, int Count, int Total);

        public static SavedDiscovery DecodeSavedDiscovery(byte[] body)
        {
            using var document = JsonDocument.Parse(body);
            JsonElement library = At(document.RootElement, "data", "me", "libraryV3");
            JsonElement items = At(library, "items");
            if (items.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Missing libraryV3 items.");
            string uri = "";
            foreach (var item in items.EnumerateArray())
            {
                var data = At(item, "item", "data");
                if (Text(data, "__typename") == "Playlist" && Text(data, "format") == "listen-later")
                    uri = Text(data, "uri");
            }
            return new(uri, items.GetArrayLength(), Number(library, "totalCount"));
        }

        sealed record SavedSnapshot(string Uri, PlaylistOps.WireItem[] Items, string Revision, byte[] Header);

        static SavedSnapshot ReadSavedNetwork(string knownUri, CancellationToken ct)
        {
            string uri = knownUri;
            if (uri.Length == 0)
            {
                int offset = 0;
                while (true)
                {
                    var result = Api.Pathfinder(SavedLibraryQuery, SavedLibraryBody(offset), ct);
                    if (!result.Ok) throw new SavedReadException(result.Status);
                    var discovery = DecodeSavedDiscovery(result.Body);
                    if (discovery.Uri.Length > 0) { uri = discovery.Uri; break; }
                    offset += discovery.Count;
                    // Exhausted the account's whole library without finding a listen-later playlist at all: not a
                    // transport failure, just an account that has never saved an episode (§D3.1).
                    if (offset >= discovery.Total || discovery.Count == 0) throw new SavedReadException(404, notFound: true);
                }
            }
            const string prefix = "spotify:playlist:";
            if (!uri.StartsWith(prefix, StringComparison.Ordinal)) throw new SavedReadException(502);
            string id = uri[prefix.Length..];
            var items = new List<PlaylistOps.WireItem>();
            Pl.SelectedListContent? full = null;
            string? head = null;
            int offsetRows = 0;
            do
            {
                var route = Api.ListRoute(Api.ListKind.Playlist, id);
                var result = Api.Send(route with { Path = route.Path + "&from=" + offsetRows + "&length=300" }, [], ct);
                if (!result.Ok) throw new SavedReadException(result.Status);
                if (!PlaylistOps.TryDecodeContents(result.Bytes, out var page, out int position, out bool truncated, out string? revision)
                    || revision is null || position != offsetRows)
                    throw new SavedReadException(502);
                if (head is not null && head != revision) throw new SavedReadException(409);
                head = revision;
                var decoded = Pl.SelectedListContent.Parser.ParseFrom(result.Bytes);
                if (full is null) full = decoded;
                else
                {
                    full.Contents.Items.AddRange(decoded.Contents.Items);
                    full.Contents.MetaItems.AddRange(decoded.Contents.MetaItems);
                }
                items.AddRange(page);
                offsetRows += page.Length;
                if (!truncated) break;
                if (page.Length == 0) throw new SavedReadException(502);
            } while (true);
            full!.Contents.Pos = 0;
            full.Contents.Truncated = false;
            return new(uri, items.ToArray(), head!, full.ToByteArray());
        }

        /// <summary><paramref name="notFound"/> marks the one 404 that means "this account has no listen-later
        /// playlist yet" (discovery exhausted) rather than a transport failure — see <see cref="SavedReadState"/>.</summary>
        sealed class SavedReadException(int status, bool notFound = false) : Exception("Your Episodes read failed: " + status)
        {
            public int Status { get; } = status;
            public bool NotFound { get; } = notFound;
        }

        /// <summary>UI entrypoint: discover and read the account's canonical synthetic playlist.</summary>
        public static Task<Mutation> ReadSavedAsync(CancellationToken ct)
        {
            Scope scope = Entities.Current;
            BindSaved(scope);
            if (Platform.Args.Fake) { s_savedStatus = 501; SavedChanged.Value++; return Task.FromResult(new Mutation(false, 501)); }
            if (s_savedBusy) { s_savedRefreshAgain = true; return Task.FromResult(new Mutation(false, 202)); }
            s_savedBusy = true; SavedChanged.Value++;
            string uri = s_savedUri;
            uint epoch = scope.Epoch;
            var done = new TaskCompletionSource<Mutation>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!Api.Run(() =>
            {
                using var accountRequest = Api.ForAccount(scope.Key.Account);
                bool held = false;
                try
                {
                    SavedNetwork.Wait(ct); held = true;
                    var snapshot = ReadSavedNetwork(uri, ct);
                    Post(() => LandSaved(scope, epoch, snapshot, 200));
                    done.TrySetResult(new Mutation(true, 200));
                }
                catch (Exception ex) when (ex is SavedReadException { NotFound: true })
                {
                    // No listen-later playlist exists for this account: a confirmed EMPTY state, not a failure.
                    Post(() => LandSaved(scope, epoch, null, 200, confirmedEmpty: true));
                    done.TrySetResult(new Mutation(true, 200));
                }
                catch (Exception ex)
                {
                    int status = ex is SavedReadException read ? read.Status : 0;
                    Log.Warn("podcast", "Your Episodes could not be read", ex);
                    Post(() => LandSaved(scope, epoch, null, status));
                    done.TrySetResult(new Mutation(false, status));
                }
                finally { if (held) SavedNetwork.Release(); }
            }))
            {
                LandSaved(scope, epoch, null, 503);
                done.TrySetResult(new Mutation(false, 503));
            }
            return done.Task;
        }

        /// <summary>Build a keyed remove against server-returned item ids, or an add with a newly minted id.</summary>
        public static PlaylistOp[] SavedMutationOps(string episodeUri, bool save, PlaylistOps.WireItem[] current,
            long now, string mintedId)
        {
            var matches = current.Where(item => item.Uri == episodeUri).ToArray();
            if (save)
                return matches.Length > 0 ? [] :
                    [new PlaylistOp(PlaylistOpKind.Add, AddFirst: true, Items: [new PlaylistMember(episodeUri, mintedId, now)])];
            if (matches.Any(item => string.IsNullOrEmpty(item.ItemId)))
                throw new InvalidDataException("Cannot remove an episode without its canonical item id.");
            return matches.Select(item => new PlaylistOp(PlaylistOpKind.Remove, ItemsAsKey: true,
                Items: [new PlaylistMember(item.Uri, item.ItemId!)])).ToArray();
        }

        /// <summary>Save or unsave one episode: written down in the outbox (offline plan 7.3: allowed offline, pending until
        /// delivered), shown at once through the overlay. A double click coalesces.</summary>
        public static void ToggleSaved(Episode episode)
        {
            if (!episode.IsValid) return;
            _ = SetSavedAsync([episode], !IsSaved(episode), CancellationToken.None);
        }

        /// <summary>One explicit state for a set of episodes: each save or unsave is one outbox action (UI thread). The
        /// task answers once every action is written down (Success), or one was refused (nothing of it recorded); the
        /// delivery is the outbox's (<see cref="ApplySavedRun"/>).</summary>
        public static Task<Mutation> SetSavedAsync(IReadOnlyList<Episode> episodes, bool saved, CancellationToken ct)
        {
            Scope scope = Entities.Current;
            if (!Library.TakesActions(scope)) return Task.FromResult(new Mutation(false, 501));
            BindSaved(scope);
            string[] uris = episodes.Where(e => e.IsValid && Egress.Admits(e.Id)).Select(e => e.Id.Text).Distinct(StringComparer.Ordinal).ToArray();
            if (uris.Length == 0) return Task.FromResult(new Mutation(true, 200));
            var written = new Task<EnqueueResult>[uris.Length];
            for (int i = 0; i < uris.Length; i++) written[i] = Library.EnqueueSavedEpisode(uris[i], saved);
            return Task.WhenAll(written).ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully) return new Mutation(false, 0);
                foreach (EnqueueResult r in t.Result) if (!r.Recorded) return new Mutation(false, 0);
                return new Mutation(true, 200);
            }, TaskScheduler.Default);
        }

        /// <summary>API THREAD: the outbox's delivery of one run of saves (or unsaves): one explicit-state batch against a
        /// fresh canonical snapshot, then a read back. Never repeats an ambiguous ADD: what landed is reconciled from the
        /// read. One result per episode, in order; an empty array when the write left and no read back answered (the outbox
        /// then resolves it, offline plan 7.6.1).</summary>
        internal static ActionResult[] ApplySavedRun(Scope scope, string[] uris, bool saved, CancellationToken ct)
        {
            uint epoch = scope.Epoch;
            string account = scope.Key.Account, knownUri = s_savedUri;
            using var accountRequest = Api.ForAccount(account);
            bool held = false, sent = false;
            try
            {
                SavedNetwork.Wait(ct); held = true;
                ct.ThrowIfCancellationRequested();
                if (!ReferenceEquals(Entities.Current, scope) || scope.Epoch != epoch) return Same(uris.Length, ActionResult.Of(ActionOutcome.AuthRequired));
                SavedSnapshot snapshot = ReadSavedNetwork(knownUri, ct);
                var ops = SavedBatchMutationOps(uris, saved, snapshot.Items, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    static () => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10)));
                var results = new ActionResult[uris.Length];
                if (ops.Length == 0) System.Array.Fill(results, ActionResult.Of(ActionOutcome.AlreadyApplied));
                else
                {
                    if (!ReferenceEquals(Entities.Current, scope) || scope.Epoch != epoch) return Same(uris.Length, ActionResult.Of(ActionOutcome.AuthRequired));
                    Span<byte> revision = stackalloc byte[Encode.MaxRevisionBytes];
                    int length = Encode.ResultingRevision(snapshot.Header, revision);
                    if (length == 0) throw new SavedReadException(502);
                    string id = snapshot.Uri["spotify:playlist:".Length..];
                    sent = true;
                    var result = Api.PlaylistChanges(id,
                        Encode.PlaylistChanges(revision[..length], ops, account, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Encode.NewNonce()), ct);
                    // Never repeat an ambiguous ADD: reconcile what actually landed.
                    snapshot = ReadSavedNetwork(snapshot.Uri, ct);
                    var present = snapshot.Items.Select(item => item.Uri).ToHashSet(StringComparer.Ordinal);
                    ActionResult missed = result.Ok ? ActionResult.Of(ActionOutcome.Conflict, "not in Your Episodes after the write")
                                                    : Library.WriteOutcome(result.Status, result.RetryAfterSeconds);
                    for (int i = 0; i < uris.Length; i++)
                        results[i] = present.Contains(uris[i]) == saved ? ActionResult.Of(ActionOutcome.Applied) : missed;
                }
                SavedSnapshot landed = snapshot;
                Post(() => LandSaved(scope, epoch, landed, 200, fromWrite: true));
                return results;
            }
            catch (Exception ex) when (!sent)
            {
                // Nothing left: the read before the write failed, or the run was cancelled before it.
                int status = ex is SavedReadException read ? read.Status : 0;
                Log.Warn("podcast", "Your Episodes mutation not sent", ex);
                ActionResult why = status == 0 ? ActionResult.Of(ActionOutcome.Unreachable)
                                 : ex is SavedReadException { NotFound: true } ? ActionResult.Of(ActionOutcome.Invalid, "no Your Episodes playlist")
                                 : Library.WriteOutcome(status, 0);
                return Same(uris.Length, why);
            }
            catch (Exception ex)
            {
                Log.Warn("podcast", "Your Episodes mutation sent, its outcome unknown", ex);
                return [];
            }
            finally { if (held) SavedNetwork.Release(); }

            static ActionResult[] Same(int n, ActionResult r)
            {
                var all = new ActionResult[n];
                System.Array.Fill(all, r);
                return all;
            }
        }

        public static PlaylistOp[] SavedBatchMutationOps(IReadOnlyList<string> episodeUris, bool saved,
            PlaylistOps.WireItem[] current, long now, Func<string> mintId)
        {
            var distinct = episodeUris.Distinct(StringComparer.Ordinal).ToArray();
            var operations = new List<PlaylistOp>();
            // ADD_FIRST operations apply in sequence. Reverse them so the final playlist preserves display order.
            var ordered = saved ? distinct.Reverse() : distinct.AsEnumerable();
            foreach (string uri in ordered)
                operations.AddRange(SavedMutationOps(uri, saved, current, now, saved ? mintId() : ""));
            return operations.ToArray();
        }

        /// <summary>What one Your Episodes landing was: real data, a confirmed-empty account (the discovery-exhausted
        /// 404 — "this account has never saved an episode"), or a genuine transport failure.</summary>
        public enum SavedLandingOutcome { Data, ConfirmedEmpty, Failure }

        /// <summary>The Ready/Failed transition table for one landing (§D3.1) — pure, so every combination is a
        /// behavior test with no network mock. Data and ConfirmedEmpty both land Ready and clear any prior Failed —
        /// a zero-item read is a real answer, not an error. A Failure only sets Failed when the scope has never
        /// landed data before: stale data outlives a later refresh error rather than flipping the page back to
        /// "unavailable".</summary>
        public static (bool Ready, bool Failed) FoldSavedLanding(SavedLandingOutcome outcome, bool previouslyReady) => outcome switch
        {
            SavedLandingOutcome.Data or SavedLandingOutcome.ConfirmedEmpty => (true, false),
            _ => (previouslyReady, !previouslyReady),
        };

        /// <summary><paramref name="confirmedEmpty"/> lands a verified EMPTY read (the account has no listen-later
        /// playlist) with <paramref name="snapshot"/> null — the one 404 that is not a failure (§D3.1). Any other
        /// null snapshot is a genuine transport failure, folded through <see cref="FoldSavedLanding"/>.</summary>
        static void LandSaved(Scope scope, uint epoch, SavedSnapshot? snapshot, int status, bool confirmedEmpty = false, bool fromWrite = false)
        {
            if (!ReferenceEquals(Entities.Current, scope) || scope.Epoch != epoch) return;
            BindSaved(scope);
            if (!fromWrite) s_savedBusy = false;   // a delivered write's read back is not the read the page is waiting on
            s_savedStatus = status;
            var outcome = snapshot is not null ? SavedLandingOutcome.Data
                : confirmedEmpty ? SavedLandingOutcome.ConfirmedEmpty : SavedLandingOutcome.Failure;
            (s_savedReady, s_savedFailed) = FoldSavedLanding(outcome, s_savedReady);
            if (snapshot is not null)
            {
                s_savedUri = snapshot.Uri;
                RememberSavedUri(scope, snapshot.Uri);
                SavedIds.Clear();
                var ids = new List<EntityId>();
                foreach (var item in snapshot.Items)
                    if (EntityId.TryParseGid(item.Uri.AsSpan(), out var id) && id.Kind == EntityKind.Episode && SavedIds.Add(id)) ids.Add(id);
                s_savedEpisodes = ids.ToArray();
                Staging staging = Staging.Rent(); staging.Epoch = epoch;
                Api.PlaylistAnswer(snapshot.Header, snapshot.Uri, staging);
                Entities.Commit(staging); Entities.Publish();
                if (!Store.WriteBehind(staging)) Staging.Return(staging);
                Episode[] episodes = s_savedEpisodes.Select(Entities.Episode).ToArray();
                Entities.Ensure(episodes, EpisodeFields.Row, FetchPriority.Visible);
                Library.SavedEpisodesLanded(SavedIds);   // the server's current state, for the outbox (offline plan 7.6.1)
            }
            else if (confirmedEmpty)
            {
                s_savedUri = "";
                RememberSavedUri(scope, "");
                SavedIds.Clear();
                s_savedEpisodes = [];
            }
            SavedChanged.Value++;
            if (!fromWrite && s_savedRefreshAgain)
            {
                s_savedRefreshAgain = false;
                _ = ReadSavedAsync(CancellationToken.None);
            }
        }

        /// <summary>Paired legacy/json aliases invalidate the canonical playlist; they are never used for writes.</summary>
        public static bool OnSavedEpisodesPush(ReadOnlySpan<byte> topic)
        {
            bool alias = topic.StartsWith("hm://collection/listenlater/"u8);
            string uri = s_savedUri;
            bool playlist = uri.Length > 0 && topic.EndsWith(System.Text.Encoding.UTF8.GetBytes("/" + uri["spotify:playlist:".Length..]));
            if (!alias && !playlist) return false;
            var timer = LazyInitializer.EnsureInitialized(ref s_savedPushTimer,
                static () => new Timer(static state => Post(() => { _ = ReadSavedAsync(CancellationToken.None); }), null,
                    Timeout.Infinite, Timeout.Infinite));
            timer.Change(Library.PushSettleMs, Timeout.Infinite);
            return alias; // Normal playlist pushes still feed the shared list synchronizer.
        }
    }
}
