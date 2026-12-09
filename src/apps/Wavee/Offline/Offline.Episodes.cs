// ── Offline/Offline.Episodes.cs ──────────────────────────────────────────────────────────────────────────────────────
// Offline.Episodes: the new-episode policy (offline-app-behaviour-implementation.md section 14.4, M6); ShowEpisode,
// IShowSource, EpisodePolicy, AutoEpisode, AutoState, EpisodesState, EpisodePass
//
// Role: POLICY (offered to everyone while a bound provider downloads episodes; Q19's developer gate lifted 2026-12-09 after V20)
//
// THE POLICY. Per show: off, or on with "keep N" (N is the setting "New episodes to keep per show", 1 · 3 · 5 · 10, unless
// the show carries its own N). Turning it on takes the newest episode the user has not played, so it shows at once; from
// then on an episode qualifies when it was published after the toggle, is not played, is not already downloaded and is
// audio. Each one is saved as a single-episode collection through the manager (Downloads.SaveAsync), so it runs on the
// same chain, gates and Background class as everything else.
//
// THE CAP. N counts only the unplayed episodes this policy downloaded. Over the cap, the oldest of them is retired first
// (Downloads.RemoveAsync). Never retired: the episode playing (the deck's item), one in the queue (now playing, Next in
// queue or the context's continuation; history is not the queue), one a read lease holds (in memory or a lease row), and a
// by-hand download (it never is an auto row). A protected episode outside the newest N stays until its protection ends; the
// next pass retires it then. The queue is read on the UI thread: a pass asks for a fresh copy before it starts (inline
// when the pass starts on the UI thread, as the inspector's do; else posted, waited for briefly, and the last copy stands).
//
// AFTER LISTENING. An auto-downloaded episode played to the end (or marked played) is retired 24 hours after it was seen
// played, on the manager's clock (`offline do=clock`), and never while it plays, is queued or is leased.
//
// UNFOLLOWING. The show page asks first when the show holds episodes the policy downloaded: "Remove {n}" retires them (the
// rows say so, so they never qualify again) and "Keep them" hands them over as by-hand downloads (UnfollowedAsync). Either
// way the policy turns off.
//
// WHEN. Only while Wavee runs: at bind (app start), at a reconnect, once an hour (the episode list's revalidation, Q14),
// at a clock move and at each change of a policy or the setting; every show with the policy on is checked in one pass, at
// most once every 15 minutes unless a change asked for it.
//
// THE RECORD. Two tables in offline.db, migration 4 (OfflineStore.EpisodesSchema, registered in Offline.Db.cs):
// episode_policies (binding, show, keep, on since) and episode_auto (binding, item, show, published, the state: held,
// passed by the cap, retired after listening, handed over to by-hand). A retired row stays, so a retired episode never
// qualifies again. A file below version 4 (read-only after a failed step) shows no policy and refuses a change.
//
// THE SOURCES. A provider-neutral IShowSource lists a show's episodes (newest first) with their played state. The fixture
// show source (Offline.Fixture.Shows.cs) is the only one today; a developer link stands a fixture show in for a page's
// show, as LinkCollection does for playlists. Nothing here names a service.

using System.Collections.Concurrent;
using System.Globalization;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Microsoft.Data.Sqlite;

namespace Wavee;

/// <summary>One episode of a show as its source knows it. <see cref="PlayedUtcMs"/> 0: not known when.</summary>
internal readonly record struct ShowEpisode(ItemKey Item, string Title, long PublishedUtcMs, bool Played, long PlayedUtcMs, bool Video);

/// <summary>Where the policy reads a show's episodes. Local or cached reads only: a pass never waits on the network.</summary>
internal interface IShowSource
{
    /// <summary>The source lists this show.</summary>
    bool Handles(string show);
    /// <summary>The user follows the show (the policy is offered and runs only for followed shows).</summary>
    bool Follows(string show);
    /// <summary>The show's episodes, newest first.</summary>
    IReadOnlyList<ShowEpisode> Episodes(string show);
}

/// <summary>A show's policy: on since <see cref="OnUtcMs"/>, keeping <see cref="Keep"/> (0: the setting's N).</summary>
internal sealed record EpisodePolicy(string Show, int Keep, long OnUtcMs);

/// <summary>An auto row's state. Stored as an integer: append only.</summary>
internal enum AutoState : byte
{
    /// <summary>Downloaded (or on its way) by the policy, counted against the cap while unplayed.</summary>
    Held = 0,
    /// <summary>Retired by the cap, or passed over when it qualified below the newest N: never asked for again.</summary>
    Passed = 1,
    /// <summary>Retired 24 hours after it was played.</summary>
    Listened = 2,
    /// <summary>Handed over: a by-hand download now (the policy turned off with "keep them").</summary>
    Handed = 3,
}

/// <summary>One episode the policy took.</summary>
internal sealed record AutoEpisode(string Show, ItemKey Item, long PublishedUtcMs, long DownloadedUtcMs, long PlayedUtcMs, AutoState State);

/// <summary>The policies and the auto rows of the live binding, replaced as a whole.</summary>
internal sealed record EpisodesState(IReadOnlyList<EpisodePolicy> Policies, IReadOnlyList<AutoEpisode> Auto, long LastPassUtcMs)
{
    public static EpisodesState Empty { get; } = new([], [], 0);

    public EpisodePolicy? PolicyOf(string show)
    {
        foreach (EpisodePolicy p in Policies) if (string.Equals(p.Show, show, StringComparison.Ordinal)) return p;
        return null;
    }
}

/// <summary>What one pass did, for the log and the inspector.</summary>
internal sealed record EpisodePass(string Reason, bool Ran, int Shows, int Downloaded, int Retired, int Kept, IReadOnlyList<string> Notes);

internal static partial class Offline
{
    internal static class Episodes
    {
        const string Category = "offline-episodes";
        const long HourMs = 60L * 60 * 1000;
        const long ListenedHoldMs = 24 * HourMs;
        const long PassSpacingMs = 15L * 60 * 1000;

        // ══ state ════════════════════════════════════════════════════════════════════════════════════════════════════

        static EpisodesState s_state = EpisodesState.Empty;
        static readonly SemaphoreSlim s_pass = new(1, 1);
        static readonly ConcurrentDictionary<string, string> s_links = new(StringComparer.Ordinal);
        static readonly List<IShowSource> s_sources = [];
        static Timer? s_tick;
        static NetState s_lastNet = NetState.Connecting;

        /// <summary>Any thread: the policies and auto rows of the live binding.</summary>
        internal static EpisodesState State => Volatile.Read(ref s_state);

        /// <summary>UI thread: bumped at each change of a policy, an auto row or the setting. The show page's snapshot reads it.</summary>
        internal static readonly Signal<int> Version = new(0);

        /// <summary>A source joins (the fixture's at bind).</summary>
        internal static void RegisterSource(IShowSource source)
        {
            lock (s_sources) if (!s_sources.Contains(source)) s_sources.Add(source);
        }

        /// <summary>Developer door: <paramref name="pageShow"/> (a show page's uri) reads <paramref name="sourceShow"/>'s episodes, and
        /// the source's episodes stand in, newest first, for the page show's episode rows (as LinkCollection does for a playlist's
        /// tracks), so a fixture run marks, downloads and plays real rows. Linked again after each pass (a published episode moves
        /// the order). UI thread.</summary>
        internal static void LinkShow(string pageShow, string sourceShow)
        {
            RequireDeveloperDoor("show link");
            s_links[pageShow] = sourceShow;
            int rows = LinkEpisodeRows(pageShow, sourceShow);
            Log.Info(Category, $"link {pageShow} -> {sourceShow}: {rows} rows");
            Changed();
        }

        /// <summary>The page show's episode rows (the show's episode edge, as the page lists them) each take the source's episode of
        /// the same rank, newest first. UI thread. Returns how many rows were linked.</summary>
        static int LinkEpisodeRows(string pageShow, string sourceShow)
        {
            if (SourceOf(pageShow) is not { } source || Entities.Current is not { } scope) return 0;
            EntityId showId = EntityId.Parse(pageShow.AsSpan());
            if (!showId.IsValid || !scope.Shows.TryGetSlot(showId, out int slot)) return 0;
            ReadOnlySpan<int> episodes = scope.Edges.ShowEpisodes.Targets(slot);
            IReadOnlyList<ShowEpisode> items = source.Episodes(sourceShow);
            int linked = 0;
            for (int i = 0; i < episodes.Length && i < items.Count; i++)
            {
                EntityId row = new Episode(episodes[i]).Id;
                if (row.IsEmpty) continue;
                string item = items[i].Item.Value;
                if (s_entityOfItem.TryGetValue(item, out EntityId old) && old != row) s_itemOfEntity.TryRemove(old, out _);
                if (s_itemOfEntity.TryGetValue(row, out string? had) && had != item) s_entityOfItem.TryRemove(had, out _);
                s_itemOfEntity[row] = item;
                s_entityOfItem[item] = row;
                linked++;
            }
            if (linked > 0) PublishSoon();                                       // the verdicts and the row marks map the items again
            return linked;
        }

        /// <summary>After a pass: the linked pages' rows follow the source's order again (UI thread).</summary>
        static void RelinkSoon()
        {
            if (s_links.IsEmpty) return;
            Post(static () =>
            {
                foreach (KeyValuePair<string, string> link in s_links) LinkEpisodeRows(link.Key, link.Value);
            });
        }

        /// <summary>The page show a source show stands in for (a developer link), else the show itself: the Downloads page names
        /// the group after it. Any thread.</summary>
        internal static string PageShowOf(string show)
        {
            foreach (KeyValuePair<string, string> link in s_links)
                if (string.Equals(link.Key, show, StringComparison.Ordinal) || string.Equals(link.Value, show, StringComparison.Ordinal)) return link.Key;
            return show;
        }

        // ══ the queue (protection) ═══════════════════════════════════════════════════════════════════════════════════

        /// <summary>The item keys of the episodes in the queue (now playing, Next in queue, the context's continuation), the last copy
        /// the UI thread took. Replaced as a whole.</summary>
        static string[] s_queued = [];
        const int QueueAskMs = 500;

        /// <summary>UI thread: the queue's episode rows, as item keys (a developer link maps a row to its fixture item).</summary>
        static string[] QueuedNow()
        {
            if (Entities.Current is null) return [];
            ReadOnlySpan<QueueEdge> rows = Queue.Rows;
            ReadOnlySpan<int> refs = Queue.PackedRefs;
            List<string>? items = null;
            for (int i = 0; i < refs.Length && i < rows.Length; i++)
            {
                if (rows[i].Bucket == (byte)QueueBucket.History) continue;
                EntityRef r = Queue.Unpack(refs[i]);
                if (r.IsNone || r.Kind != EntityKind.Episode) continue;
                EntityId id = r.Id;
                if (id.IsEmpty) continue;
                (items ??= []).Add(ItemOf(id).Value);
            }
            return items is null ? [] : [.. items];
        }

        /// <summary>A fresh copy of the queue for the pass: inline on the UI thread; else posted, and waited for at most
        /// <see cref="QueueAskMs"/> (a busy UI thread leaves the last copy standing).</summary>
        static Task RefreshQueuedAsync()
        {
            if (Platform.UiThreadId is { } ui && ui == Environment.CurrentManagedThreadId)
            {
                Volatile.Write(ref s_queued, QueuedNow());
                return Task.CompletedTask;
            }
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() =>
            {
                try { Volatile.Write(ref s_queued, QueuedNow()); }
                finally { done.TrySetResult(); }
            });
            return Task.WhenAny(done.Task, Task.Delay(QueueAskMs));
        }

        static string SourceShowOf(string show) => s_links.TryGetValue(show, out string? linked) ? linked : show;

        static IShowSource? SourceOf(string show)
        {
            string s = SourceShowOf(show);
            lock (s_sources) foreach (IShowSource source in s_sources) if (source.Handles(s)) return source;
            return null;
        }

        // ══ what the show page reads ═════════════════════════════════════════════════════════════════════════════════

        /// <summary>The setting's N, clamped to the choices' range.</summary>
        internal static int SettingKeep => Math.Clamp(Platform.Settings.Get(Platform.Keys.DownloadsEpisodesKeep), 1, 10);

        /// <summary>The N a policy keeps.</summary>
        internal static int KeepOf(EpisodePolicy policy) => policy.Keep > 0 ? policy.Keep : SettingKeep;

        /// <summary>The policy can run at all: a bound provider that offers downloads (<see cref="OfflineUi.DownloadsOffered"/>, as the
        /// rest of the download UI) and downloads episodes. With no provider nothing of the policy shows: the setting "New episodes to
        /// keep per show", the show's toggle and its caption. TRACKED through the offer (the binding's verdict version).</summary>
        internal static bool PolicyOffered
            => OfflineUi.DownloadsOffered && Binding is { } binding && Provider is { } provider && provider.Capabilities(binding).Episodes;

        /// <summary>The show's More menu offers the toggle: the policy is offered (<see cref="PolicyOffered"/>), a source lists the show,
        /// and the user follows it. UI thread.</summary>
        internal static bool Offered(string show, bool following)
        {
            if (string.IsNullOrEmpty(show) || !PolicyOffered) return false;
            return SourceOf(show) is { } source && (following || source.Follows(SourceShowOf(show)));
        }

        /// <summary>The policy is on for the show.</summary>
        internal static bool IsOn(string show) => !string.IsNullOrEmpty(show) && State.PolicyOf(show) is not null;

        /// <summary>The header caption: "Downloads new episodes · keeps 3", or "" when the policy is off. Reads <see cref="Version"/>
        /// (subscribes the caller: the snapshot recomputes at each change).</summary>
        internal static string Caption(string show)
        {
            _ = Version.Value;
            if (string.IsNullOrEmpty(show) || !PolicyOffered || State.PolicyOf(show) is not { } policy) return "";
            return Strings.Podcast.Pages.NewEpisodesOn(FormatCache.Int(KeepOf(policy)));
        }

        /// <summary>The More menu's toggle: on (the setting's N) or off (the episodes it holds stay, as by-hand downloads).</summary>
        internal static void Toggle(string show)
        {
            bool on = !IsOn(show);
            _ = SetAsync(show, on, 0).ContinueWith(static t => Log.Warn(Category, "toggle failed", t.Exception), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        /// <summary>How many episodes the policy holds for the show now (downloaded or on their way, unplayed or not): the unfollow
        /// flyout's {n}. 0 when the policy is off or holds none. Any thread.</summary>
        internal static int HeldCount(string show)
        {
            if (string.IsNullOrEmpty(show)) return 0;
            int n = 0;
            foreach (AutoEpisode a in State.Auto)
                if (a.State == AutoState.Held && string.Equals(a.Show, show, StringComparison.Ordinal)) n++;
            return n;
        }

        /// <summary>The show was unfollowed (offline plan 14.4): the policy turns off, and the episodes it holds are retired
        /// (<paramref name="remove"/>) or handed over as by-hand downloads. Nothing to do when the policy is off. UI thread or any.</summary>
        internal static void Unfollowed(string show, bool remove)
        {
            if (!IsOn(show) && HeldCount(show) == 0) return;
            _ = SetAsync(show, false, 0, removeHeld: remove).ContinueWith(static t => Log.Warn(Category, "unfollow failed", t.Exception), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        /// <summary>The show an auto-downloaded episode's collection belongs to, for the Downloads page's "New episodes · {show}"
        /// group: a single-episode collection the policy holds (not one handed over or passed). Null otherwise. Any thread.</summary>
        internal static string? AutoShowOf(CollectionKey collection)
        {
            if (!collection.IsValid) return null;
            foreach (AutoEpisode a in State.Auto)
                if (a.State == AutoState.Held && string.Equals(a.Item.Value, collection.Value, StringComparison.Ordinal)) return a.Show;
            return null;
        }

        /// <summary>The setting changed (Settings › Storage): the next pass reads it; the captions say it now.</summary>
        internal static void KeepChanged()
        {
            Changed();
            CheckSoon("setting", force: true);
        }

        // ══ the policy's commands ════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Turn a show's policy on (<paramref name="keep"/> 0: the setting's N) or off. On takes the newest unplayed
        /// episode at once; off hands every held episode over as a by-hand download (14.4's "Keep them"), or, with
        /// <paramref name="removeHeld"/>, retires them (the unfollow flyout's "Remove {n}").</summary>
        internal static async Task SetAsync(string show, bool on, int keep, bool removeHeld = false)
        {
            ProviderBinding binding = RequireBinding();
            if (string.IsNullOrEmpty(show) || !AcquisitionRequest.IsCarriable(show)) throw new ArgumentException("not a show key", nameof(show));
            if (Db is not { } db) throw new InvalidOperationException("offline.db is not open");
            RequireTables(db);
            long now = NowUtcMs;
            var removing = new List<ItemKey>();
            bool committed = await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                if (on)
                {
                    // A changed N keeps the original "on since": only the cap moves.
                    db.Bind("INSERT INTO episode_policies (binding_id, show_uri, keep, on_utc_ms) VALUES ($binding, $show, $keep, $now) " +
                            "ON CONFLICT(binding_id, show_uri) DO UPDATE SET keep=excluded.keep;", tx)
                        .WithValue("$binding", binding.Id).WithValue("$show", show).WithValue("$keep", (long)Math.Max(0, keep)).WithValue("$now", now)
                        .ExecuteNonQuery();
                }
                else
                {
                    db.Bind("DELETE FROM episode_policies WHERE binding_id=$binding AND show_uri=$show;", tx)
                        .WithValue("$binding", binding.Id).WithValue("$show", show).ExecuteNonQuery();
                    if (removeHeld)
                    {
                        removing.Clear();
                        using (SqliteDataReader r = db.Bind("SELECT item_id FROM episode_auto WHERE binding_id=$binding AND show_uri=$show AND state=$held;", tx)
                                   .WithValue("$binding", binding.Id).WithValue("$show", show).WithValue("$held", (long)AutoState.Held).ExecuteReader())
                            while (r.Read()) removing.Add(new ItemKey(r.GetString(0)));
                    }
                    // Kept: handed over as by-hand downloads. Removed: Passed, so they never qualify again.
                    db.Bind("UPDATE episode_auto SET state=$to WHERE binding_id=$binding AND show_uri=$show AND state=$held;", tx)
                        .WithValue("$binding", binding.Id).WithValue("$show", show)
                        .WithValue("$to", (long)(removeHeld ? AutoState.Passed : AutoState.Handed)).WithValue("$held", (long)AutoState.Held).ExecuteNonQuery();
                }
                return true;
            }).ConfigureAwait(false);
            if (!committed) throw new InvalidOperationException("show: not committed (stale binding, or offline.db refused it)");
            Log.Info(Category, $"policy {show} on={on} keep={keep} removed={removing.Count}");
            // The removed episodes' collections go (their files once no reader holds them, as every removal).
            foreach (ItemKey item in removing)
                await Downloads.RemoveAsync(new CollectionKey(item.Value), CancellationToken.None).ConfigureAwait(false);
            await LoadAsync(binding).ConfigureAwait(false);
            if (on)
            {
                bool wasOn = State.PolicyOf(show) is { } p && p.OnUtcMs < now;
                if (!wasOn) await SeedAsync(binding, show).ConfigureAwait(false);
                await CheckAsync("policy", force: true).ConfigureAwait(false);
            }
        }

        /// <summary>Turning on: take the newest episode not played and not downloaded, so the user sees the policy work at once.
        /// Nothing older is backfilled.</summary>
        static async Task SeedAsync(ProviderBinding binding, string show)
        {
            if (SourceOf(show) is not { } source) { Log.Info(Category, $"seed {show}: no source lists it"); return; }
            OfflineInventory inv = Current;
            foreach (ShowEpisode e in source.Episodes(SourceShowOf(show)))
            {
                if (e.Played || e.Video) continue;
                if (IsDownloaded(inv, e.Item) || AutoOf(e.Item) is not null) return;   // the newest unplayed is already here
                await TakeAsync(binding, show, e).ConfigureAwait(false);
                Log.Info(Category, $"seed {show}: {e.Item}");
                return;
            }
        }

        // ══ the pass ═════════════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Run a pass soon, off the caller's thread.</summary>
        internal static void CheckSoon(string reason, bool force = false)
        {
            if (Binding is null) return;
            _ = Task.Run(() => CheckAsync(reason, force));
        }

        /// <summary>One pass over every show with the policy on: retire what was listened to 24 hours ago, take what qualifies,
        /// hold the cap. At most once every 15 minutes unless <paramref name="force"/>.</summary>
        internal static async Task<EpisodePass> CheckAsync(string reason, bool force)
        {
            var notes = new List<string>();
            if (Binding is not { } binding || Db is null) return new EpisodePass(reason, false, 0, 0, 0, 0, ["no binding"]);
            Task queued = RefreshQueuedAsync();                                   // first: inline when the caller is the UI thread
            await s_pass.WaitAsync().ConfigureAwait(false);
            try
            {
                long now = NowUtcMs;
                if (!force && now - State.LastPassUtcMs < PassSpacingMs) return new EpisodePass(reason, false, 0, 0, 0, 0, ["spaced"]);
                await queued.ConfigureAwait(false);
                await LoadAsync(binding).ConfigureAwait(false);
                EpisodesState state = State;
                int downloaded = 0, retired = 0, kept = 0, shows = 0;
                foreach (EpisodePolicy policy in state.Policies)
                {
                    if (!IsLive(binding)) break;
                    if (SourceOf(policy.Show) is not { } source) { notes.Add(policy.Show + ": no source"); continue; }
                    string sourceShow = SourceShowOf(policy.Show);
                    if (!source.Follows(sourceShow)) { notes.Add(policy.Show + ": not followed"); continue; }
                    shows++;
                    (int d, int r, int k) = await ShowPassAsync(binding, policy, source.Episodes(sourceShow), now, notes).ConfigureAwait(false);
                    downloaded += d; retired += r; kept += k;
                }
                Volatile.Write(ref s_state, State with { LastPassUtcMs = now });
                await LoadAsync(binding).ConfigureAwait(false);
                RelinkSoon();
                Log.Info(Category, $"pass reason={reason} shows={shows} downloaded={downloaded} retired={retired} kept={kept}");
                return new EpisodePass(reason, true, shows, downloaded, retired, kept, notes);
            }
            catch (Exception ex) when (ex is InvalidOperationException or SqliteException or OperationCanceledException or ArgumentException)
            {
                Log.Warn(Category, "pass stopped: " + ex.Message);
                notes.Add("stopped: " + ex.Message);
                return new EpisodePass(reason, false, 0, 0, 0, 0, notes);
            }
            finally
            {
                s_pass.Release();
            }
        }

        static async Task<(int Downloaded, int Retired, int Kept)> ShowPassAsync(ProviderBinding binding, EpisodePolicy policy,
            IReadOnlyList<ShowEpisode> episodes, long now, List<string> notes)
        {
            int downloaded = 0, retired = 0, kept = 0;
            var byItem = new Dictionary<string, ShowEpisode>(episodes.Count, StringComparer.Ordinal);
            foreach (ShowEpisode e in episodes) byItem[e.Item.Value] = e;
            OfflineInventory inv = Current;
            string show = policy.Show;

            // 1. After listening: a held episode seen played is retired 24 hours later, never while it plays or is leased.
            foreach (AutoEpisode a in State.Auto)
            {
                if (a.State != AutoState.Held || !string.Equals(a.Show, show, StringComparison.Ordinal)) continue;
                if (!byItem.TryGetValue(a.Item.Value, out ShowEpisode e) || !e.Played) continue;
                long playedAt = a.PlayedUtcMs > 0 ? a.PlayedUtcMs : e.PlayedUtcMs > 0 ? Math.Min(e.PlayedUtcMs, now) : now;
                if (a.PlayedUtcMs == 0) await SetPlayedAsync(binding, a.Item, playedAt).ConfigureAwait(false);
                if (now - playedAt < ListenedHoldMs) continue;
                if (await ProtectionOfAsync(inv, a.Item).ConfigureAwait(false) is { } why) { notes.Add(a.Item + ": listened, kept (" + why + ")"); kept++; continue; }
                await RetireAsync(binding, a.Item, AutoState.Listened).ConfigureAwait(false);
                notes.Add(a.Item + ": listened 24 h ago, retired");
                retired++;
            }

            // 2. What qualifies: published after the toggle, not played, not downloaded, audio, never taken before.
            var candidates = new List<ShowEpisode>();
            foreach (ShowEpisode e in episodes)
                if (e.PublishedUtcMs > policy.OnUtcMs && !e.Played && !e.Video && AutoOf(e.Item) is null && !IsDownloaded(inv, e.Item)) candidates.Add(e);

            // 3. The newest N of (held and unplayed) + candidates stay; candidates below them are passed over, held ones below them retire.
            int keep = KeepOf(policy);
            var pool = new List<(ShowEpisode Episode, bool Held)>();
            foreach (AutoEpisode a in State.Auto)
            {
                if (a.State != AutoState.Held || !string.Equals(a.Show, show, StringComparison.Ordinal)) continue;
                ShowEpisode e = byItem.TryGetValue(a.Item.Value, out ShowEpisode known) ? known : new ShowEpisode(a.Item, "", a.PublishedUtcMs, false, 0, false);
                if (!e.Played) pool.Add((e with { PublishedUtcMs = a.PublishedUtcMs }, true));
            }
            foreach (ShowEpisode c in candidates) pool.Add((c, false));
            pool.Sort(static (x, y) => y.Episode.PublishedUtcMs.CompareTo(x.Episode.PublishedUtcMs));   // newest first

            int slots = keep;
            for (int i = 0; i < pool.Count; i++)
            {
                (ShowEpisode e, bool held) = pool[i];
                if (slots > 0)
                {
                    slots--;
                    if (!held) { await TakeAsync(binding, show, e).ConfigureAwait(false); downloaded++; notes.Add(e.Item + ": new, downloading"); }
                    continue;
                }
                if (!held)
                {
                    await PassAsync(binding, show, e).ConfigureAwait(false);
                    notes.Add(e.Item + ": over the cap, passed over");
                    continue;
                }
                // The oldest held ones over the cap retire first; a protected one stays until its protection ends.
                if (await ProtectionOfAsync(inv, e.Item).ConfigureAwait(false) is { } why) { notes.Add(e.Item + ": over the cap, kept (" + why + ")"); kept++; continue; }
                await RetireAsync(binding, e.Item, AutoState.Passed).ConfigureAwait(false);
                notes.Add(e.Item + ": over the cap, retired");
                retired++;
            }
            return (downloaded, retired, kept);
        }

        /// <summary>Why an episode may not be retired now ("playing", "queued", "leased"), or null.</summary>
        static async Task<string?> ProtectionOfAsync(OfflineInventory inv, ItemKey item)
        {
            EntityId playing = Playback.CurrentId.Peek();
            if (!playing.IsEmpty && string.Equals(ItemOf(playing).Value, item.Value, StringComparison.Ordinal)) return "playing";
            if (Array.IndexOf(Volatile.Read(ref s_queued), item.Value) >= 0) return "queued";
            if (inv.Item(item) is not { } held || !held.Acquisition.IsValid) return null;
            if (IsLeased(held.Acquisition)) return "leased";
            if (Db is not { } db) return null;
            long rows = await db.AskAsync(db => Convert.ToInt64(db.Bind("SELECT COUNT(*) FROM leases WHERE acquisition_id=$a;", null)
                .WithValue("$a", held.Acquisition.Value).ExecuteScalar(), CultureInfo.InvariantCulture)).ConfigureAwait(false);
            return rows > 0 ? "leased" : null;
        }

        static bool IsDownloaded(OfflineInventory inv, ItemKey item)
            => inv.Find(new CollectionKey(item.Value)) is not null || inv.Item(item) is { State: AssetState.Ready or AssetState.Acquiring or AssetState.Queued };

        static AutoEpisode? AutoOf(ItemKey item)
        {
            foreach (AutoEpisode a in State.Auto) if (string.Equals(a.Item.Value, item.Value, StringComparison.Ordinal)) return a;
            return null;
        }

        /// <summary>Record the episode as the policy's, then save it as a single-episode collection.</summary>
        static async Task TakeAsync(ProviderBinding binding, string show, ShowEpisode e)
        {
            await WriteAutoAsync(binding, show, e, AutoState.Held).ConfigureAwait(false);
            await Downloads.SaveAsync(new CollectionKey(e.Item.Value), DefaultQualityOf(binding), CancellationToken.None).ConfigureAwait(false);
        }

        static OfflineQuality DefaultQualityOf(ProviderBinding binding) => Provider?.Capabilities(binding).DefaultQuality ?? OfflineQuality.Normal;

        /// <summary>Over the cap when it qualified: remembered, never asked for.</summary>
        static Task PassAsync(ProviderBinding binding, string show, ShowEpisode e) => WriteAutoAsync(binding, show, e, AutoState.Passed);

        static async Task WriteAutoAsync(ProviderBinding binding, string show, ShowEpisode e, AutoState state)
        {
            if (Db is not { } db) throw new InvalidOperationException("offline.db is not open");
            long now = NowUtcMs;
            bool ok = await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                db.Bind("INSERT INTO episode_auto (binding_id, item_id, show_uri, published_utc_ms, downloaded_utc_ms, played_utc_ms, state) " +
                        "VALUES ($binding, $item, $show, $published, $now, 0, $state) " +
                        "ON CONFLICT(binding_id, item_id) DO UPDATE SET state=excluded.state;", tx)
                    .WithValue("$binding", binding.Id).WithValue("$item", e.Item.Value).WithValue("$show", show)
                    .WithValue("$published", e.PublishedUtcMs).WithValue("$now", now).WithValue("$state", (long)state).ExecuteNonQuery();
                return true;
            }).ConfigureAwait(false);
            if (!ok) throw new InvalidOperationException("episode: not committed (the binding changed)");
            await LoadAsync(binding).ConfigureAwait(false);
        }

        static async Task SetPlayedAsync(ProviderBinding binding, ItemKey item, long playedUtcMs)
        {
            if (Db is not { } db) return;
            await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                db.Bind("UPDATE episode_auto SET played_utc_ms=$played WHERE binding_id=$binding AND item_id=$item AND played_utc_ms=0;", tx)
                    .WithValue("$binding", binding.Id).WithValue("$item", item.Value).WithValue("$played", playedUtcMs).ExecuteNonQuery();
                return true;
            }).ConfigureAwait(false);
            await LoadAsync(binding).ConfigureAwait(false);
        }

        /// <summary>Retire an auto episode: the row keeps its new state (so it never qualifies again), the collection goes (its
        /// assets retire and the cleanup removes the files once no lease holds them).</summary>
        static async Task RetireAsync(ProviderBinding binding, ItemKey item, AutoState state)
        {
            if (Db is not { } db) return;
            await db.WriteAsync((db, tx) =>
            {
                if (!IsLive(binding)) return false;
                db.Bind("UPDATE episode_auto SET state=$state WHERE binding_id=$binding AND item_id=$item;", tx)
                    .WithValue("$binding", binding.Id).WithValue("$item", item.Value).WithValue("$state", (long)state).ExecuteNonQuery();
                return true;
            }).ConfigureAwait(false);
            await Downloads.RemoveAsync(new CollectionKey(item.Value), CancellationToken.None).ConfigureAwait(false);
            await LoadAsync(binding).ConfigureAwait(false);
        }

        // ══ the record (offline.db) ══════════════════════════════════════════════════════════════════════════════════

        /// <summary>The file holds the policy's tables (migration 4 ran). A file stuck below it (read-only after a failed step)
        /// shows no policy.</summary>
        static bool HasTables(OfflineDb db) => db.Facts.Schema >= OfflineStore.EpisodesSchema;

        static void RequireTables(OfflineDb db)
        {
            if (!HasTables(db))
                throw new InvalidOperationException("offline.db has no episode tables (schema " + db.Facts.Schema.ToString(CultureInfo.InvariantCulture) + ")");
        }

        /// <summary>Load the binding's policies and auto rows and publish them (the UI's version rises).</summary>
        static async Task LoadAsync(ProviderBinding binding)
        {
            if (Db is not { } db) return;
            if (!HasTables(db))
            {
                if (IsLive(binding)) Volatile.Write(ref s_state, EpisodesState.Empty with { LastPassUtcMs = State.LastPassUtcMs });
                Changed();
                return;
            }
            (List<EpisodePolicy> policies, List<AutoEpisode> auto) = await db.AskAsync(db =>
            {
                var p = new List<EpisodePolicy>();
                using (SqliteDataReader r = db.Bind("SELECT show_uri, keep, on_utc_ms FROM episode_policies WHERE binding_id=$binding ORDER BY show_uri;", null)
                           .WithValue("$binding", binding.Id).ExecuteReader())
                    while (r.Read()) p.Add(new EpisodePolicy(r.GetString(0), (int)r.GetInt64(1), r.GetInt64(2)));
                var a = new List<AutoEpisode>();
                using (SqliteDataReader r = db.Bind("SELECT show_uri, item_id, published_utc_ms, downloaded_utc_ms, played_utc_ms, state FROM episode_auto " +
                                                    "WHERE binding_id=$binding ORDER BY show_uri, published_utc_ms DESC;", null)
                           .WithValue("$binding", binding.Id).ExecuteReader())
                    while (r.Read())
                        a.Add(new AutoEpisode(r.GetString(0), new ItemKey(r.GetString(1)), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), (AutoState)r.GetInt64(5)));
                return (p, a);
            }).ConfigureAwait(false);
            if (!IsLive(binding)) return;
            Volatile.Write(ref s_state, new EpisodesState(policies, auto, State.LastPassUtcMs));
            Changed();
        }

        /// <summary>Any thread: the UI's version rises (the show page's caption and menu recompute).</summary>
        static void Changed() => Post(static () => Version.Value = Version.Peek() + 1);

        // ══ the host's hooks ═════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>Bound (app start or a bind): the fixture's shows join when the fixture is the provider, the record loads, the
        /// start pass runs, and the hourly tick (revalidation, reconnects) starts.</summary>
        internal static void Bound(ProviderBinding binding, IOfflineProvider provider)
        {
            if (provider is Fixture) RegisterSource(FixtureShows.Instance);
            Volatile.Write(ref s_state, EpisodesState.Empty);
            s_lastNet = Connectivity.Now.State;
            s_tick ??= new Timer(static _ => Tick(), null, 60_000, 60_000);
            _ = Task.Run(async () =>
            {
                try
                {
                    await LoadAsync(binding).ConfigureAwait(false);
                    await CheckAsync("start", force: true).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or SqliteException)
                {
                    Log.Warn(Category, "start: " + ex.Message);
                }
            });
        }

        /// <summary>Unbinding: the record is the old binding's; nothing is shown for it.</summary>
        internal static void Unbinding()
        {
            Volatile.Write(ref s_state, EpisodesState.Empty);
            Changed();
        }

        /// <summary>Each minute: a reconnect runs a pass at once; otherwise the hour's revalidation does.</summary>
        static void Tick()
        {
            if (Binding is null) return;
            NetState net = Connectivity.Now.State;
            bool reconnected = net == NetState.Online && s_lastNet != NetState.Online;
            s_lastNet = net;
            if (reconnected) CheckSoon("reconnect");
            else if (NowUtcMs - State.LastPassUtcMs >= HourMs) CheckSoon("hourly");
        }
    }

    static partial void OnEpisodesBound(ProviderBinding binding, IOfflineProvider provider) => Episodes.Bound(binding, provider);

    static partial void OnEpisodesUnbinding(ProviderBinding old) => Episodes.Unbinding();

    /// <summary>The clock moved (`offline do=clock`): the 24-hour rule and the spacing are asked again.</summary>
    static partial void OnClockChanged() => Episodes.CheckSoon("clock", force: true);
}
