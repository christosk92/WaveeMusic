// ── Playback/Playability.cs ─────────────────────────────────────────────────────────────────────────────────────────
// One rule for "can this play now" (docs/plans/wavee/offline-app-behaviour-implementation.md section 8.1): the pure fold
// (`PlayabilityRules.Of`) and the host's door in front of it (`Playback.Playability`), which the deck's walk
// (`Playback.RowPlayable`), a row's play, header Play and Shuffle, the queue verbs and the player bar all ask.
//
// Role: CORE (the rule) + SHELL (the facts, the toasts, the connectivity watch)
//
//   PlayFacts (a file on this PC, a linked file, the offline provider's local verdict, the playback cache, the provider's
//   promises, the catalogue's withhold) × NetState ─▶ Playable (Yes, or why not)
//
// What it never does: decide that a stored object may be opened. That is the offline provider's local open (`OpenLocal`,
// `InspectLocal` in the owner design); this reads its typed answer (`LocalVerdict`) through the offline manager
// (`Offline.LocalVerdictOf`, Offline/Offline.Leases.cs: the provider's answers for the published inventory, a tracked read, so a
// bound dim follows a new verdict). With no provider bound the term is `LocalVerdict.None` and every catalogue row is "not
// playable" while the state is local-only (F3: today's truth, said plainly). When the verdicts change while local-only the
// deck is told the queue changed (`VerdictsChanged`), as on a state crossing.
//
// Local-only is `NoNetwork`, `Portal` and `OfflineMode` (8.2). `Online`, `Connecting` and `ServiceDown` try the network.
// A row that cannot play is never landed on (the deck's walk filters it, 8.3): no try-and-skip, so the three-faults guard is
// untouched. When the state crosses into or out of local-only the deck is told the queue changed (`QueueChanged`), so a
// prepared next row that is no longer playable is dropped and chosen again.
//
// Q8 (resolved: advance): a stream that stalls while the state is `NoNetwork` or `Portal` does not wait out the 90 s; the
// deck moves to the next playable row with "Connection lost. Playing what's on this PC." and "Go back", which returns to
// the interrupted song paused at its position.

using System.Buffers;

using FluentGpu.Controls;
using FluentGpu.Localization;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>Whether an item can play now, or the one reason it cannot (section 8.1).</summary>
public enum Playable : byte
{
    Yes = 0,
    /// <summary>Nothing on disk and the provider offers no downloads: "Needs a connection".</summary>
    NeedsConnection,
    /// <summary>Nothing on disk: "Not downloaded".</summary>
    NotDownloaded,
    /// <summary>Downloaded, the provider's licence wants renewing: "Go online to renew".</summary>
    NeedsRenewal,
    /// <summary>Downloaded, the file is missing or damaged: "Download needs repair".</summary>
    NeedsRepair,
    /// <summary>Downloaded, the provider withdrew it: "No longer available".</summary>
    NoLongerAvailable,
    /// <summary>The catalogue withholds it (region, Premium, withdrawn): its own reason, in every state.</summary>
    Withheld,
}

/// <summary>The offline provider's local answer for an item (its <c>InspectLocal</c>). <see cref="None"/>: no offline provider,
/// or nothing stored for the item.</summary>
public enum LocalVerdict : byte { None = 0, Ready, NeedsRenewal, Revoked, Missing, Corrupt, Unsupported }

/// <summary>Everything <see cref="PlayabilityRules.Of"/> reads about one item.</summary>
/// <param name="IsLocalFile">A file on this PC.</param>
/// <param name="HasLocalLink">A catalogue song that plays one of the user's files ("Prefer my files").</param>
/// <param name="Offline">The offline provider's local verdict.</param>
/// <param name="InPlaybackCache">The audio is complete in the playback cache (filled only where <paramref name="CachePlaysOffline"/>).</param>
/// <param name="CachePlaysOffline">The provider says its cache may be opened offline (Q1: default no).</param>
/// <param name="ProviderDownloads">The provider offers downloads: an item on no disk reads "Not downloaded", else "Needs a connection".</param>
/// <param name="Withheld">The catalogue ruled it unplayable.</param>
public readonly record struct PlayFacts(
    bool IsLocalFile, bool HasLocalLink,
    LocalVerdict Offline,
    bool InPlaybackCache, bool CachePlaysOffline, bool ProviderDownloads, bool Withheld);

/// <summary>The one rule (section 8.1's table). PURE: the rows, header Play, shuffle, the queue and the deck all call it.</summary>
public static class PlayabilityRules
{
    /// <summary>Is the state one where only what is on this PC plays (8.2's <c>LocalOnly</c>)?</summary>
    public static bool IsLocalOnly(NetState net) => net is NetState.NoNetwork or NetState.Portal or NetState.OfflineMode;

    public static Playable Of(in PlayFacts f, NetState net)
    {
        if (f.Withheld) return Playable.Withheld;
        if (f.IsLocalFile || f.HasLocalLink || f.Offline == LocalVerdict.Ready) return Playable.Yes;
        // Online, Connecting, ServiceDown: the network is tried (a renewal or a repair is the provider's job meanwhile).
        if (!IsLocalOnly(net)) return Playable.Yes;
        switch (f.Offline)
        {
            case LocalVerdict.NeedsRenewal: return Playable.NeedsRenewal;
            case LocalVerdict.Missing or LocalVerdict.Corrupt: return Playable.NeedsRepair;
            case LocalVerdict.Revoked: return Playable.NoLongerAvailable;
        }
        if (f.InPlaybackCache && f.CachePlaysOffline) return Playable.Yes;
        return f.ProviderDownloads ? Playable.NotDownloaded : Playable.NeedsConnection;
    }

    /// <summary>The row's SHORT reason word (the dimmed row's time lane, the bar's restored track): a loc key, or "" for
    /// <see cref="Playable.Yes"/> and <see cref="Playable.Withheld"/> (a withheld row keeps the catalogue's own word).</summary>
    public static string ReasonKey(Playable p) => p switch
    {
        Playable.NeedsConnection => Strings.Net.Play.NeedsConnection,
        Playable.NotDownloaded => Strings.Net.Play.NotDownloaded,
        Playable.NeedsRenewal => Strings.Net.Play.Renew,
        Playable.NeedsRepair => Strings.Net.Play.Repair,
        Playable.NoLongerAvailable => Strings.Net.Play.Gone,
        _ => "",
    };

    /// <summary>The refusal toast for a row that cannot play (double-click, Play next, Add to queue): a loc key, "" for
    /// <see cref="Playable.Yes"/> and <see cref="Playable.Withheld"/> (the catalogue's own refusal speaks for that).</summary>
    public static string RefusalKey(Playable p) => p switch
    {
        Playable.NeedsConnection or Playable.NotDownloaded => Strings.Net.Play.RowRefused,
        _ => ReasonKey(p),
    };
}

public static partial class Playback
{
    /// <summary>The host's door to <see cref="PlayabilityRules"/> (see the file header). UI thread.</summary>
    public static class Playability
    {
        /// <summary>The provider lets its playback cache be opened offline (Q1: default no; no provider contract promises it yet).</summary>
        public static bool CachePlaysOffline { get; set; }

        /// <summary>The bound offline provider offers downloads (the offline manager's answer). UI thread, TRACKED.</summary>
        public static bool ProviderDownloads => Offline.ProviderDownloadsNow;

        /// <summary>Is the PUBLISHED state local-only? Any thread, untracked.</summary>
        public static bool LocalOnly => PlayabilityRules.IsLocalOnly(Connectivity.Now.State);

        /// <summary>A TRACKED read of <see cref="LocalOnly"/> (a bound prop, a memo).</summary>
        public static bool LocalOnlyTracked => PlayabilityRules.IsLocalOnly(Connectivity.State.Value);

        /// <summary>The facts of one row. UI thread; no allocation. The playback-cache probe runs only where the provider lets
        /// the cache play offline (a tracked read of the cache's facts).</summary>
        public static PlayFacts FactsOf(EntityRef row)
        {
            if (row.IsNone || Entities.Current is null) return default;
            EntityId id = row.Id;
            bool local = id.Provider == EntityProvider.Local, withheld = false;
            if (row.Kind == EntityKind.Track)
            {
                var t = new Track(row.Slot);
                if (t.IsValid)
                {
                    local |= t.IsLocal;
                    withheld = t.Unplayable();
                }
            }
            else if (row.Kind == EntityKind.Episode) withheld = (new Episode(row.Slot).Flags & EpisodeFlags.Unplayable) != 0;
            bool linked = !local && row.Kind == EntityKind.Track && LocalLibrary.PlayAsOf(id) != 0;
            LocalVerdict verdict = local || linked ? LocalVerdict.None : Offline.LocalVerdictOf(id);
            bool cache = CachePlaysOffline && !local && OnThisPc.Facts is { } facts && facts.Of(id);
            return new PlayFacts(local, linked, verdict, cache, CachePlaysOffline, ProviderDownloads, withheld);
        }

        /// <summary>Can <paramref name="row"/> play in <paramref name="net"/>?</summary>
        public static Playable Of(EntityRef row, NetState net)
        {
            if (row.IsNone) return Playable.NeedsConnection;
            PlayFacts f = FactsOf(row);
            return PlayabilityRules.Of(in f, net);
        }

        /// <summary>Can <paramref name="row"/> play in the published state? Untracked.</summary>
        public static Playable Of(EntityRef row) => Of(row, Connectivity.Now.State);

        /// <summary>The deck's network term: false only while local-only and the row cannot play. Cheap when not local-only
        /// (one volatile read). UI thread.</summary>
        public static bool PlaysNow(EntityRef row) => !LocalOnly || Of(row) == Playable.Yes;

        /// <summary>The first row at or after <paramref name="from"/> that plays now (−1: none), and how many of
        /// <paramref name="rows"/> play now.</summary>
        public static int FirstPlayable(ReadOnlySpan<EntityRef> rows, int from, out int playable)
        {
            NetState net = Connectivity.Now.State;
            int first = -1;
            playable = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].IsNone || Of(rows[i], net) != Playable.Yes) continue;
                playable++;
                if (first < 0 && i >= Math.Max(0, from)) first = i;
            }
            return first;
        }

        /// <summary>A random row of <paramref name="rows"/> that plays now (−1: none): a shuffled start.</summary>
        public static int RandomPlayable(ReadOnlySpan<EntityRef> rows)
        {
            int first = FirstPlayable(rows, 0, out int playable);
            if (playable <= 1) return first;
            int pick = Random.Shared.Next(playable);
            NetState net = Connectivity.Now.State;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].IsNone || Of(rows[i], net) != Playable.Yes) continue;
                if (pick-- == 0) return i;
            }
            return first;
        }

        /// <summary>A play, a Play next or an Add to queue of <paramref name="row"/> while local-only: refused with the row's
        /// reason when it cannot play (8.3). True when it refused. A withheld row is the catalogue's to refuse.</summary>
        public static bool Refuse(EntityRef row)
        {
            if (!LocalOnly) return false;
            Playable p = Of(row);
            if (p is Playable.Yes or Playable.Withheld) return false;
            Log.Info("playback", "net.play refused " + p);
            Notify.Say(Loc.Get(PlayabilityRules.RefusalKey(p)), InfoBarSeverity.Informational, dedupeKey: "net.play.refused");
            return true;
        }

        /// <summary>"Nothing here is on this PC." (header Play or Shuffle on a list with nothing playable).</summary>
        public static void SayNothingHere()
        {
            Log.Info("playback", "net.play nothingHere");
            Notify.Say(Loc.Get(Strings.Net.Play.NothingHere), InfoBarSeverity.Informational, dedupeKey: "net.play.nothingHere");
        }

        /// <summary>"Playing {n} of {total} songs. The rest aren't on this PC." Once per context.</summary>
        public static void SayPartial(int playable, int total, EntityId context)
        {
            Log.Info("playback", "net.play partial " + playable + "/" + total);
            Notify.Say(Strings.Net.Play.Partial(playable, total), InfoBarSeverity.Informational, dedupeKey: "net.play.partial:" + context.Text);
        }

        /// <summary>"Radio needs a connection."</summary>
        public static void SayRadio()
        {
            Log.Info("playback", "net.play radio refused");
            Notify.Say(Loc.Get(Strings.Net.Play.Radio), InfoBarSeverity.Informational, dedupeKey: "net.play.radio");
        }

        /// <summary>The bar's status while local-only and the context has nothing else playable after the deck row (8.3, 10.11):
        /// "Nothing else here is on this PC.", else "". TRACKED (the state, the phase, the queue): a bound text's thunk.</summary>
        public static string NothingElseLine()
        {
            if (!LocalOnlyTracked || Entities.Current is null) return "";
            Phase phase = PhaseSignal.Value;
            EntityRef current = Current.Value;
            _ = Entities.Current.Edges.Queue.Changed.Value;
            if (current.IsNone || phase is Phase.Playing or Phase.Loading) return "";
            return NothingAfterDeck() ? Loc.Get(Strings.Net.Play.NothingElse) : "";
        }

        /// <summary>The bar's reason for a deck row that cannot play now (a restored track, 8.6): the short reason word, else "".
        /// TRACKED (the state and the deck row).</summary>
        public static string DeckReason()
        {
            if (!LocalOnlyTracked || Entities.Current is null) return "";
            EntityRef current = Current.Value;
            if (current.IsNone) return "";
            Playable p = Of(current);
            return p is Playable.Yes or Playable.Withheld ? "" : Loc.Get(PlayabilityRules.ReasonKey(p));
        }

        /// <summary>Is a row after the deck playable now? TRACKED (the state, the deck row, the queue): the bar's primary
        /// (<c>Shell.PlayerBarOffline.PrimaryOf</c>).</summary>
        public static bool PlayableAfterDeck()
        {
            if (Entities.Current is null) return false;
            _ = Connectivity.State.Value;
            _ = Current.Value;
            _ = Entities.Current.Edges.Queue.Changed.Value;
            return !NothingAfterDeck();
        }

        /// <summary>Is no row after the deck playable now? UI thread, untracked.</summary>
        static bool NothingAfterDeck()
        {
            int from = s_state.Cursor.IsNone ? -1 : s_state.Cursor.Index;
            int count = Queue.Count;
            for (int i = from + 1; i < count; i++)
                if (RowPlayable(Queue.RefAt(i))) return false;
            return true;
        }

        /// <summary>The track slots of a context whose list is saved on this PC (a playlist or an album whose members are known),
        /// in list order; empty for any other context (a radio, a station, a provider-made queue): 8.4's "no saved list".
        /// UI thread; the span is the edge table's, read it before the next write.</summary>
        public static ReadOnlySpan<int> SavedSlots(EntityId context)
        {
            if (context.IsEmpty || Entities.Current is null) return default;
            if (context.Kind is not (EntityKind.Playlist or EntityKind.Album)) return default;
            EntityRef list = Entities.Ref(context);
            if (list.IsNone) return default;
            return context.Kind == EntityKind.Playlist ? new Playlist(list.Slot).TrackSlots : new Album(list.Slot).TrackSlots;
        }

        /// <summary>Does <paramref name="context"/> have a saved list (8.4)?</summary>
        public static bool HasSavedList(EntityId context) => !SavedSlots(context).IsEmpty;

        /// <summary>The saved list's rows (<see cref="SavedSlots"/>), rented from the shared pool: the caller returns them. False,
        /// with nothing rented, when the context has no saved list.</summary>
        public static bool TryRentSavedRows(EntityId context, out EntityRef[] rows, out int count)
        {
            ReadOnlySpan<int> slots = SavedSlots(context);
            rows = [];
            count = slots.Length;
            if (count == 0) return false;
            rows = ArrayPool<EntityRef>.Shared.Rent(count);
            for (int k = 0; k < count; k++) rows[k] = new EntityRef(EntityKind.Track, slots[k]);
            return true;
        }

        /// <summary>Is <paramref name="context"/> a radio, a station or a mix (a provider-made, endless context)?</summary>
        public static bool IsRadio(EntityId context)
            => context.Kind == EntityKind.Unknown && context.Form == EntityForm.Text && context.Text.Contains(":station:", StringComparison.Ordinal);

        // ── the connectivity watch ──────────────────────────────────────────────────────────────────────────────────
        //
        // A private runtime with one effect over the published state and the deck's recovery (the idiom of
        // Playback.Host.Autoplay.cs's session watch), flushed through ToUi. Installed once by the shell (Shell.Host.Deck.cs).

        static ReactiveRuntime? s_runtime;
        static Effect? s_watch;
        static bool s_flushPosted, s_wasLocalOnly;
        static uint s_advancedEpoch;
        static readonly Action s_flush = static () => { s_flushPosted = false; s_runtime?.Flush(); };

        /// <summary>The offline provider's verdicts changed (Offline.Leases.cs): while local-only, a prepared next row that no
        /// longer plays (or a row that now does) is chosen again (8.2). UI thread.</summary>
        internal static void VerdictsChanged()
        {
            if (LocalOnly && Entities.Current is not null) Post(Input.QueueChanged(FrameNowMs()));
        }

        /// <summary>Install the watch. UI thread, once; idempotent.</summary>
        public static void Watch()
        {
            if (s_runtime is not null) return;
            s_wasLocalOnly = LocalOnly;
            s_runtime = new ReactiveRuntime { FrameRequested = RequestFlush };
            s_watch = new Effect(s_runtime, OnStateMoved);
        }

        static void RequestFlush()
        {
            if (s_flushPosted) return;
            s_flushPosted = true;
            ToUi(s_flush);
        }

        /// <summary>Tracked: the published state and the deck's recovery.</summary>
        static void OnStateMoved()
        {
            NetState net = Connectivity.State.Value;
            RecoveryKind recovery = Recovery.Value;
            bool localOnly = PlayabilityRules.IsLocalOnly(net);
            if (localOnly != s_wasLocalOnly)
            {
                s_wasLocalOnly = localOnly;
                // A prepared next row that no longer plays is dropped and chosen again (8.2). Back from local-only, what was
                // deferred (a context's next page, autoplay) is asked again, as on the session's own return (8.4).
                Post(localOnly ? Input.QueueChanged(FrameNowMs()) : Input.SessionOnline(FrameNowMs()));
            }
            if (recovery == RecoveryKind.Network && net is NetState.NoNetwork or NetState.Portal) AdvanceFromStall();
        }

        /// <summary>Q8: the stream stalled and the state settled on no network: move on to what is on this PC, with "Go back".
        /// Once per deck epoch. With nothing playable the deck parks as today (Retry).</summary>
        static void AdvanceFromStall()
        {
            if (Entities.Current is null || !s_state.RoutesLocal || !s_state.HasCurrent || s_state.Cursor.IsNone) return;
            if (s_advancedEpoch == s_state.LoadEpoch) return;
            if (RowPlayable(s_state.Current)) return;          // a local file or a downloaded item does not stall on the network
            if (NothingAfterDeck()) return;
            s_advancedEpoch = s_state.LoadEpoch;
            EntityRef row = s_state.Current;
            EntityId id = s_state.CurrentId, context = s_state.Context;
            QueueCursor cursor = s_state.Cursor;
            PlayableKind kind = s_state.Kind;
            ulong item = Queue.Rows.Length > cursor.Index ? Queue.Rows[cursor.Index].ItemId : 0;
            int at = s_state.Position(FrameNowMs());
            Log.Info("playback", "net.lost advance: the stream stalled offline, playing what is on this PC");
            Post(Input.Next(FrameNowMs()));
            Notify.Say(Loc.Get(Strings.Net.Play.LostAdvanced), InfoBarSeverity.Informational,
                actionLabel: Loc.Get(Strings.Net.Play.GoBack), onAction: () => GoBack(row, id, context, cursor, item, kind, at),
                dedupeKey: "net.play.lost");
        }

        /// <summary>"Go back": the interrupted song, paused at its position.</summary>
        static void GoBack(EntityRef row, EntityId id, EntityId context, QueueCursor cursor, ulong item, PlayableKind kind, int atMs)
        {
            if (Entities.Current is null) return;
            int index = item != 0 ? Queue.IndexOfItem(item) : -1;
            QueueCursor where = index >= 0 ? Queue.CursorOf(index) : Queue.RefAt(in cursor) == row ? cursor : QueueCursor.None;
            Post(Input.PlayFrom(row, id, context, where, kind, Math.Max(0, atMs), FrameNowMs(), ClaimCause.UserPlay,
                paused: true, explicitPosition: true));
        }
    }
}
