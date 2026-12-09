// ── Shell/Shell.PlayerBar.cs ───────────────────────────────────────────────────────────────────────────────────────
// the player bar's SURFACE rules that `Shell.cs` §7 does not carry: the five-way state fold and what it arms, the
// title/ink ladder, the "⋯" overflow composition, the seek rail's arithmetic (mode, scrub-gated display fraction,
// pixel quantisation, dwell, commit target), the time labels, the remote-device verdict and the roster lookups, the
// glyph maps, the volume and repeat rules and the like-pop edge
//
// Role: CORE
// Owner: I (stage B, I2)
// Wave: 4
// Budget: 400 lines (a named partial of Shell.cs's ch 20 +230 share; named on day one of stage B, §8 G4)
// Spec: ch 20 §0, §1.1, §6, §8, §9
//
// Every rule here was an inline expression in 0.2.9's 1,548-line `PlayerBar.cs`, where nothing could pin it. They are
// lifted verbatim, with three deliberate tightenings, each recorded where it lives: the remote-device verdict gates on
// the OWNER (0.3's active slot also names a device that just left), the remaining label never prints "−0:00" for a
// sub-second remainder, and the transport enablement ANDs the model's folded skip restrictions.

using System.Globalization;

using FluentGpu.Controls;

using Wavee.Theming.Contracts;

using DeviceKind = Wavee.Spotify.Decode.DeviceKind;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Shell
{
    // ══ 1. THE BAR'S STATE MACHINE ═══════════════════════════════════════════════════════════════════════════════════

    /// <summary>What the bar is showing. A five-way FOLD, never five <c>if</c>s at the call sites (ch 29: the one
    /// surface that already renders all four readiness arms).</summary>
    public enum PlayerState : byte { NoTrack, Loading, Reconnecting, Error, Active }

    /// <summary>Which sentence the now-playing title line carries.</summary>
    public enum NowPlayingText : byte { Title, NothingPlaying, Loading, Reconnecting, CannotPlay }

    /// <summary>WHICH identity the now-playing face is showing — the one decision the whole face (art, title, artists,
    /// heart, routes) reads, so its six parts can never disagree mid-skip.
    /// <list type="bullet">
    /// <item><see cref="Live"/> — the deck's own row, resolved (or a state that authors its own copy).</item>
    /// <item><see cref="Hold"/> — the OUTGOING row, kept on screen while the incoming one resolves
    /// (<see cref="PlayerBarRules.FaceHoldMs"/>). A 150 ms skip between two rows the client already has therefore
    /// changes NOTHING but the content itself.</item>
    /// <item><see cref="Placeholder"/> — nothing to show: the shimmer tile and "Loading…", exactly as before.</item>
    /// </list></summary>
    public enum FaceArm : byte { Live, Hold, Placeholder }

    /// <summary>What a single click on a LIST row does (<c>Track.Invoke</c>): start that row, or toggle the deck.</summary>
    public enum RowAction : byte { Start, Toggle }

    /// <summary>What the centre rail IS right now — decided by the source's own timeline, never by whether a duration
    /// happened to be reported (a sliding DVR window reported as a 3-minute "track" is the defect this ends).</summary>
    public enum SeekRailMode : byte { Track, Dvr, Line }

    /// <summary>What the lyrics store holds for the playing song, as the seek rail's lyric tip reads it
    /// (<see cref="PlayerBarFacts.Seek.LyricDoc"/>): not answered yet, a timed document, or none to be had.</summary>
    public enum LyricTipDoc : byte { Unknown, Timed, None }

    // `RightSlot` (the right cluster's slots), `OverflowCommand`, `PrimaryVerb` and `NowPlayingInk` are contract words now
    // (`Theming\Contracts\PlayerBarVocabulary.cs`, T6a): a theme's player bar draws what these decide and may not name `Shell`.

    /// <summary>The folded answer the bar renders from.</summary>
    public readonly record struct PlayerBarFacts(PlayerState State, bool CanTransport, bool PrevEnabled, bool NextEnabled,
        PrimaryVerb Primary)
    {
        public bool Active => State == PlayerState.Active;
        public bool PrimaryEnabled => Primary != PrimaryVerb.None;

        /// <summary>The seek rail's facts that are decisions rather than looks (themes plan C2, X8): a theme's rail draws
        /// what these say and fetches nothing itself.</summary>
        public static class Seek
        {
            /// <summary>Does the rail carry a chapter timeline? An episode on a plain track rail; a DVR window or a live line
            /// has no chapters to mark.</summary>
            public static bool ChapterRail(EntityKind kind, SeekRailMode mode)
                => kind == EntityKind.Episode && mode == SeekRailMode.Track;

            /// <summary>Does the rail's tip carry the PICTURE under the pointer? The playing video has seek sheets, the rail is one
            /// that scrubs a fixed span (a DVR window's sheets would be stale, a live line has nothing to seek), and the picture
            /// would not cover the video it previews (<see cref="SeekRail.PreviewFits"/>: the mini player's and a narrow docked
            /// card's rail keep the time alone).</summary>
            public static bool PreviewRail(bool hasSheets, SeekRailMode mode, bool fits)
                => hasSheets && mode == SeekRailMode.Track && fits;

            /// <summary>Does the rail's tip carry the LYRIC line under the pointer? A song (not an episode) on a rail that scrubs a fixed
            /// span, with no picture to show (<see cref="PreviewRail"/>: the picture wins, one tip per rail), the user's setting on
            /// (<c>Prefs.Lyrics.SeekTip</c>), the song's own clock playing (<paramref name="syncSuppressed"/>: a music video's edit is not
            /// the song's, so its lines would land on the wrong times, <see cref="Lyrics.SyncGate"/>), and lyrics that are TIMED or not
            /// answered yet. A song whose answer is in and has no timed lines keeps the rail it always had (the readout on a drag, no
            /// hover tip); one not asked for yet takes the tip, whose first hover asks (<c>Lyrics.Store.Ensure</c>) and shows the time
            /// alone until the document lands. When that answer has no timed lines, the tip already open stays (the time alone) while
            /// <paramref name="holding"/> (the pointer still on the rail or the scrub still going), so it never vanishes under the pointer
            /// or leaves a scrub without a bubble; the rail it always had comes back once the pointer leaves.</summary>
            public static bool LyricRail(EntityKind kind, SeekRailMode mode, bool previewRail, bool setting, bool syncSuppressed, LyricTipDoc doc,
                bool holding = false)
                => setting && kind == EntityKind.Track && mode == SeekRailMode.Track && !previewRail && !syncSuppressed
                    && (doc != LyricTipDoc.None || holding);

            /// <summary>What the lyrics store holds for the playing song, as the lyric tip reads it: a document timed by line or by word
            /// (<see cref="Lyrics.PeekClock.ShouldShow"/>, and synced), none to be had (answered with no timed lines, or an offline
            /// miss), or not answered yet.</summary>
            public static LyricTipDoc LyricDoc(bool answered, Lyrics.Doc? doc)
                => doc is { IsSynced: true } && Lyrics.PeekClock.ShouldShow(doc) ? LyricTipDoc.Timed
                    : answered ? LyricTipDoc.None : LyricTipDoc.Unknown;

            /// <summary>The lyric line the tip shows at <paramref name="ms"/>: the last line that starts at or before it, or −1 (the time
            /// alone) before the first line, on a line with no words, and once a line's authored end has passed where a real instrumental
            /// break follows (<see cref="Lyrics.InterludeGapMs"/>, or the last line). The short breath between two sung lines keeps the line
            /// before it, as the lyrics view keeps its focus, so a sweep does not blink the line out for a quarter of a second.</summary>
            public static int LyricAt(Lyrics.Doc? doc, long ms)
            {
                if (doc is null) return -1;
                var lines = doc.Lines;
                int index = Lyrics.ResolveLine(lines, ms);
                if (index < 0 || lines[index].Text.Length == 0) return -1;
                if (lines[index].EndMs is { } end && ms >= end
                    && (index + 1 == lines.Count || lines[index + 1].StartMs - end >= Lyrics.InterludeGapMs)) return -1;
                return index;
            }

            /// <summary>The chapter intervals the rail marks: the fetched chapters normalised against the duration once the
            /// request is <paramref name="ready"/> (sorted, de-duplicated, each ending where the next starts), else none.</summary>
            public static PodcastChapterTimeline.Interval[] Chapters(bool ready,
                IReadOnlyList<Spotify.Podcasts.Chapter> items, int durationMs)
                => ready ? PodcastChapterTimeline.Normalize(items, durationMs) : [];
        }
    }

    public static class PlayerBarRules
    {
        /// <summary>The overflow can hold every <see cref="OverflowCommand"/> at once.</summary>
        public const int MaxOverflow = 11;

        /// <summary>The play-next drop's batch cap (G-211, ch 19 #87): a dropped playlist/album inserts at most this
        /// many tracks before the front of the queue; the rest are silently NOT the drop's problem — the toast says
        /// "Added the first N" rather than pretending the whole thing landed.</summary>
        public const int MaxPlayNextDrop = 100;

        /// <summary>How many of <paramref name="totalTracks"/> a play-next drop actually inserts.</summary>
        public static int DropInsertCount(int totalTracks) => Math.Min(totalTracks, MaxPlayNextDrop);

        /// <summary>Did the cap actually cut anything, i.e. does the toast say "the first N" rather than just "N"?</summary>
        public static bool DropWasTruncated(int totalTracks) => totalTracks > MaxPlayNextDrop;

        /// <summary>How long the bar keeps showing the OUTGOING identity while the incoming one resolves. A skip
        /// between two rows the client already holds resolves in 100-250 ms, so the whole gap fits inside this and the
        /// face never degrades; a load that outlives it was never a skip and falls back to the placeholder.</summary>
        public const float FaceHoldMs = 450f;

        /// <summary>How long a <c>Loading</c>/buffering phase must LAST before the top edge sweeps. The sweep is for a
        /// wait, not for a transition: a normal skip is over long before this and shows no sweep at all. A network
        /// recovery is exempt — it is a real, user-meaningful condition and sweeps immediately.</summary>
        public const float SweepDelayMs = 450f;

        /// <summary>WHICH identity the face shows. <c>NoTrack</c> and <c>Error</c> answer <see cref="FaceArm.Live"/>
        /// unconditionally: both author their own copy ("Nothing playing", the fault sentence) and must never be masked
        /// by a held track. Otherwise a resolved title is <see cref="FaceArm.Live"/>, an unresolved one HOLDS the
        /// outgoing face while it is fresh (&lt; <see cref="FaceHoldMs"/>), and everything else is the placeholder.
        /// <paramref name="hasHeldFace"/> is the caller's answer to "is there an outgoing identity still worth
        /// showing" — a held row that has itself been evicted is not.</summary>
        public static FaceArm FaceOf(PlayerState state, bool titleKnown, bool hasHeldFace, float msSinceIdentityChange)
            => state is PlayerState.NoTrack or PlayerState.Error ? FaceArm.Live
             : titleKnown ? FaceArm.Live
             : hasHeldFace && msSinceIdentityChange < FaceHoldMs ? FaceArm.Hold
             : FaceArm.Placeholder;

        /// <summary>Is an IDENTITY on screen at all (as opposed to the placeholder)? The one question the parts of the
        /// face that are not text ask of <see cref="FaceOf"/> — the heart above, and the art/route reads at the call
        /// site.</summary>
        public static bool IdentityShowing(FaceArm arm) => arm is FaceArm.Live or FaceArm.Hold;

        /// <summary>The ORDER is 0.2.9's: an error outranks everything, a missing playable outranks loading, loading
        /// outranks a network recovery.</summary>
        public static PlayerState StateOf(bool hasCurrent, Playback.Fault error, Playback.Phase phase,
            Playback.RecoveryKind recovery)
            => error != Playback.Fault.None ? PlayerState.Error
             : !hasCurrent ? PlayerState.NoTrack
             : phase == Playback.Phase.Loading ? PlayerState.Loading
             : recovery == Playback.RecoveryKind.Network ? PlayerState.Reconnecting
             : PlayerState.Active;

        /// <summary>The whole fold. <c>canTransport = active || loading || reconnecting || buffering</c>; Previous/Next
        /// additionally AND the model's folded restriction bits (a context the cluster says cannot skip greys them —
        /// 0.3's <c>CanSkipNext</c>/<c>CanSkipPrev</c>, which 0.2.9 did not have).
        ///
        /// <para>THE PRIMARY IS THE USER'S INTENT, NOT THE PIPELINE'S STATE. It is a RETRY while errored and dead only
        /// for <see cref="PlayerState.NoTrack"/> — there is nothing to toggle with no playable — and for
        /// <see cref="Playback.Fault.Unsupported"/>, the one fault a retry cannot change. <c>Loading</c> keeps
        /// <see cref="PrimaryVerb.TogglePlay"/>: a skip while playing spends 100-250 ms in that state, and the old
        /// <c>None</c> made the glyph flip pause → play → pause and grey out in between, three discrete changes for a
        /// gap the user experiences as one continuous "still playing". The intent through that gap is PLAYING, so the
        /// button keeps saying so — and <c>Playback.IsPlaying</c>, not this fold, still picks WHICH glyph is drawn.</para></summary>
        public static PlayerBarFacts Fold(bool hasCurrent, Playback.Fault error, Playback.Phase phase, bool buffering,
            Playback.RecoveryKind recovery, bool canSkipPrev, bool canSkipNext)
        {
            var state = StateOf(hasCurrent, error, phase, recovery);
            // Loading arms the transport too: the reducer accepts shuffle, repeat and a skip while a row loads (`State.CanTransport` is
            // HasCurrent with no fault), and 0.2.9's `active || buffering || reconnecting` greyed shuffle, previous, next and repeat for the
            // 100-250 ms every skip spends loading, then lit them again: a flash per skip, and a second skip refused mid-load.
            bool canTransport = state is PlayerState.Active or PlayerState.Loading or PlayerState.Reconnecting || buffering;
            // Previous/Next stay ARMED under a fault: the reducer's `Advance` has no error guard and heals the fault
            // through `PutOnDeck`, so skipping off a dead row is the user's way OUT of it — otherwise the only verb on
            // offer is Retry against the same row. (The reducer's own `State.CanSkipNext` folds `CanTransport`, which is
            // false while errored: that is the transport VERBS' contract, not the bar's, and it deliberately stays so.)
            bool canSkip = canTransport || state == PlayerState.Error;
            var primary = state switch
            {
                // A file in a format nothing here decodes fails the same way every time: no Retry to press again and
                // again (2026-10-06, three opens of one .mp4). Previous/Next stay armed as the way out.
                PlayerState.Error when error == Playback.Fault.Unsupported => PrimaryVerb.None,
                PlayerState.Error => PrimaryVerb.Retry,
                PlayerState.NoTrack => PrimaryVerb.None,
                _ => PrimaryVerb.TogglePlay,
            };
            return new PlayerBarFacts(state, canTransport, canSkip && canSkipPrev, canSkip && canSkipNext, primary);
        }

        /// <summary>What a click on a list row does: the deck row toggles pause/resume, any other row STARTS. The one
        /// exception is the deck row under a fault — the reducer's Resume returns while <c>Error != None</c>, so a toggle
        /// there is a click that does nothing; the row is started afresh instead, which runs through <c>PutOnDeck</c> and
        /// clears the fault (the same heal <see cref="PrimaryVerb.Retry"/> performs).</summary>
        public static RowAction RowVerb(bool isDeckRow, Playback.Fault error)
            => isDeckRow && error == Playback.Fault.None ? RowAction.Toggle : RowAction.Start;

        /// <summary>The title sentence. A playable whose title has not landed reads "Loading…" — the bar NEVER renders
        /// a uri (ch 20 §7).</summary>
        public static NowPlayingText TextOf(PlayerState state, bool titleKnown) => state switch
        {
            PlayerState.NoTrack => NowPlayingText.NothingPlaying,
            PlayerState.Reconnecting => NowPlayingText.Reconnecting,
            PlayerState.Error => NowPlayingText.CannotPlay,
            _ => titleKnown ? NowPlayingText.Title : NowPlayingText.Loading,
        };

        public static NowPlayingInk InkOf(PlayerState state) => state switch
        {
            PlayerState.NoTrack or PlayerState.Reconnecting => NowPlayingInk.Secondary,
            PlayerState.Error => NowPlayingInk.Critical,
            _ => NowPlayingInk.Primary,
        };

        /// <summary>The "Playing on <device>" line follows the artists line's states (absent for NoTrack and Error), so a load or a reconnect on the
        /// remote output keeps it: gating it on Active made it fade out and back, the identity column 16 shorter, on every skip.</summary>
        public static bool StatesRemoteLine(PlayerState state) => state != PlayerState.NoTrack && state != PlayerState.Error;

        /// <summary>The artists line is ABSENT for NoTrack and Error (not merely empty — W7/W9), present otherwise.</summary>
        public static bool ShowsArtistLine(PlayerState state, bool showSubtitle)
            => showSubtitle && state != PlayerState.NoTrack && state != PlayerState.Error;

        /// <summary>WHICH FACE the primary wears — pause (true) or play. <paramref name="isPlaying"/> is the model's
        /// <c>Phase == Playing</c>, which a skip drops for the 100-250 ms it spends loading: reading it raw makes the
        /// glyph flip pause → play → pause on every track change, which <see cref="Fold"/>'s verb alone does not fix.
        /// A LOAD therefore keeps the last SETTLED answer (<paramref name="playingBeforeLoad"/>) — the user's intent
        /// through the gap — so skipping while playing shows one uninterrupted pause glyph, and skipping while paused
        /// shows play until the new row actually starts.</summary>
        public static bool ShowsPauseGlyph(PlayerState state, bool isPlaying, bool playingBeforeLoad)
            => state == PlayerState.Loading ? playingBeforeLoad : isPlaying;

        /// <summary>The global activity cue: the top edge sweeps while opening, refilling or reconnecting — but a
        /// LOAD only once it has lasted <see cref="SweepDelayMs"/> (<paramref name="msInPhase"/> is how long the
        /// current loading/buffering window has been open). A track skip is a transition, not a wait: running a
        /// high-contrast indeterminate sweep across the whole bar for 150 ms is the single loudest thing the old bar
        /// did on every skip. A network recovery keeps sweeping IMMEDIATELY — that one is a real condition the user is
        /// owed, not a frame of latency.</summary>
        public static bool TopEdgeSweeps(Playback.Phase phase, bool buffering, Playback.RecoveryKind recovery,
            float msInPhase)
            => recovery == Playback.RecoveryKind.Network
            || ((phase == Playback.Phase.Loading || buffering) && msInPhase >= SweepDelayMs);

        /// <summary>ONE transport per WINDOW: the bar keeps it for every placement except full-bleed fullscreen, where
        /// the shell unmounts the bar outright (ch 20 §0 item 15).</summary>
        public static bool OwnsTransport(Video.TransportOwner owner)
            => owner is Video.TransportOwner.GlobalBar or Video.TransportOwner.PopOut or Video.TransportOwner.Docked;

        /// <summary>The video split button's slot exists on a level that carries it (<c>PlayerBarSlots.VideoSplit</c>: its own bit since
        /// the queue moved down to Compact, tuned Classic P1), whatever the track. 2026-09-16 made it exist only while the current track had a
        /// video (the cluster reclaimed the 52 DIP); that made the right cluster's width a function of the TRACK, so every skip between a video
        /// and a plain track moved the cluster's neighbours and, through the row, the transport (owner, 2026-11-07: "the buttons move every time
        /// I skip"). The slot is the level's now; a track without a video shows the split DISABLED in place (the theme draws it with
        /// <c>PlayerBarView.HasVideo</c>), never a hole and never a reflow. Whether the face shows at all is <see cref="SlotFaceVisible"/>.</summary>
        public static bool VideoSlotReserved(in PlayerBarLayout layout) => layout.ShowVideoSplit;

        /// <summary>The "⋯" slot is reserved wherever the IDLE bar already has rows in its menu — the tier-only rows
        /// (shuffle/repeat, queue, now-playing). Every state-dependent row (lyrics, video, mute) only ever ADDS to a menu
        /// that is already non-empty at that tier, so playback can never make the slot appear or vanish. The now-playing
        /// row rides every tier, so the slot is in fact reserved at all of them.</summary>
        public static bool OverflowSlotReserved(in PlayerBarLayout layout)
        {
            Span<OverflowCommand> scratch = stackalloc OverflowCommand[MaxOverflow];
            return Overflow(layout, ownsTransport: false, active: false, hasVideo: false, scratch) > 0;
        }

        /// <summary>Which slots the right cluster HAS, in row order: the tier's alone. Neither the track nor <see cref="PlayerState"/>
        /// is an input, so a skip never changes the cluster's width.</summary>
        public static RightSlot RightSlots(in PlayerBarLayout layout)
        {
            var slots = RightSlot.None;
            if (layout.ShowShuffleRepeat) slots |= RightSlot.Shuffle | RightSlot.Repeat;
            if (layout.ShowVolumeButton) slots |= RightSlot.Volume;
            if (layout.ShowVolumeSlider) slots |= RightSlot.VolumeSlider;
            if (layout.ShowLyrics) slots |= RightSlot.Lyrics;
            if (VideoSlotReserved(layout)) slots |= RightSlot.Video;
            if (layout.ShowQueue) slots |= RightSlot.Queue;
            if (layout.ShowDevices) slots |= RightSlot.Devices;
            // The player's views: one split (now playing, with the mini player and full screen behind its chevron) on a level that states
            // it, else the two buttons (the mini player rides full screen's tiers, #197).
            if (layout.ShowViewSplit) slots |= RightSlot.View;
            else if (layout.ShowExpand) slots |= RightSlot.Mini | RightSlot.Expand;
            if (OverflowSlotReserved(layout)) slots |= RightSlot.More;
            return slots;
        }

        /// <summary>One slot's fixed width: the volume rail, the split video button (glyph + chevron), else the button
        /// box. Exactly ONE bit must be set.</summary>
        public static float SlotWidth(RightSlot slot, in PlayerBarLayout layout) => slot switch
        {
            RightSlot.VolumeSlider => PlayerBarLayout.VolumeSliderW,
            RightSlot.Video => layout.ButtonBox + PlayerBarLayout.SplitChevronW,
            RightSlot.View => PlayerBarLayout.ViewLeadW + layout.ButtonBox + PlayerBarLayout.SplitChevronW,
            _ => layout.ButtonBox,
        };

        /// <summary>The right cluster's width — the slot sum plus the gaps between them. A function of the tier ONLY, so the
        /// centre's seek bar has one width per tier (<see cref="PlayerBarLayout.RightWMax"/>).</summary>
        public static float RightWidth(in PlayerBarLayout layout)
        {
            var slots = RightSlots(layout);
            float w = 0f;
            int n = 0;
            foreach (var slot in RightSlotOrder.All)
            {
                if ((slots & slot) == 0) continue;
                w += SlotWidth(slot, layout);
                n++;
            }
            return n == 0 ? 0f : w + layout.RightGap * (n - 1);
        }

        /// <summary>Does a present slot show its face? Lyrics and the video split need a playable on the deck: Active, and the
        /// Loading or Reconnecting it passes through. Keying them on Active made both vanish for the 100-250 ms every skip spends
        /// loading and pop back when the new row played (two changes for one skip). Whether the video split can be PRESSED is the
        /// track's (<c>PlayerBarView.HasVideo</c>; a track without one shows it disabled). Every other slot is always lit.</summary>
        public static bool SlotFaceVisible(RightSlot slot, PlayerState state) => slot switch
        {
            RightSlot.Lyrics or RightSlot.Video => StatesPlayable(state),
            _ => true,
        };

        /// <summary>A playable is on the deck (playing, loading or reconnecting): nothing missing, nothing failed.</summary>
        public static bool StatesPlayable(PlayerState state) => state is not (PlayerState.NoTrack or PlayerState.Error);

        /// <summary>The heart's slot is the tier's (<see cref="PlayerBarLayout.ShowLikeSlot"/>); its face needs an
        /// IDENTITY on screen to like — <paramref name="identityShowing"/>, i.e. <see cref="IdentityShowing"/> of the
        /// face's arm — never <c>state == Active</c>. Keying on Active made the heart fade out and back on every skip,
        /// because the face it belongs to is still right there being held. It stays dark for NoTrack and Error, which
        /// have no playable to save. (Whether the heart can be CLICKED is a separate question the bar answers at the
        /// call site: a HELD face is not the deck row, so its heart is lit but inert. The slot is reserved either way,
        /// so neither answer moves anything.)</summary>
        public static bool LikeFaceVisible(in PlayerBarLayout layout, PlayerState state, bool identityShowing)
            => layout.ShowLikeSlot && identityShowing && state is not (PlayerState.NoTrack or PlayerState.Error);

        /// <summary>Below Medium an ACTIVE bar carries Mute/Unmute in the overflow; an idle one has no volume
        /// affordance at all.</summary>
        public static bool VolumeInOverflow(in PlayerBarLayout layout, bool active) => !layout.ShowVolumeButton && active;

        /// <summary>Everything that left the row, in the fixed order. Returns the count written into
        /// <paramref name="dest"/> (length ≥ <see cref="MaxOverflow"/>). 0.2.9's dead like-branch
        /// (<c>!showLike &amp;&amp; active</c>, unreachable) is not ported.
        /// <para><see cref="OverflowCommand.NowPlaying"/> (the rail's now-playing mode) is carried at EVERY tier: the
        /// Expand slot of the Full tier now opens the fullscreen stage, so the "⋯" menu is the now-playing rail's one
        /// door on the bar (it used to appear only where the Expand slot had been dropped).
        /// <see cref="OverflowCommand.FullScreen"/> (the fullscreen stage) follows it ONLY where the Expand slot — the
        /// stage's door in the row — is dropped, so there is exactly one stage door at every tier.</para></summary>
        public static int Overflow(in PlayerBarLayout layout, bool ownsTransport, bool active, bool hasVideo,
            Span<OverflowCommand> dest)
        {
            int n = 0;
            if (ownsTransport && !layout.ShowPrevNext) { dest[n++] = OverflowCommand.Previous; dest[n++] = OverflowCommand.Next; }
            if (!layout.ShowShuffleRepeat) { dest[n++] = OverflowCommand.Shuffle; dest[n++] = OverflowCommand.Repeat; }
            if (!layout.ShowLyrics && active) dest[n++] = OverflowCommand.Lyrics;
            if (!layout.ShowQueue) dest[n++] = OverflowCommand.Queue;
            // A level with the view split has all three views in the row (one home per verb): none of their rows is built.
            if (!layout.ShowViewSplit) dest[n++] = OverflowCommand.NowPlaying;
            bool viewsInRow = layout.ShowExpand || layout.ShowViewSplit;
            if (!viewsInRow) dest[n++] = OverflowCommand.FullScreen;
            // The mini player rides full screen's tiers in the row (#197); where the row drops them, the menu carries both doors.
            if (!viewsInRow) dest[n++] = OverflowCommand.Mini;
            // A tier WITHOUT the inline split carries the verb here instead — and like the slot: no video, no row.
            if (!layout.ShowVideoSplit && active && hasVideo) dest[n++] = OverflowCommand.Video;
            if (VolumeInOverflow(layout, active)) dest[n++] = OverflowCommand.Mute;
            return n;
        }

        /// <summary>The rows behind the view split's chevron, in menu order: the two views its main half is not.</summary>
        public static readonly OverflowCommand[] ViewMenu = [OverflowCommand.Mini, OverflowCommand.FullScreen];

        /// <summary>Off → Context → Track → Off.</summary>
        public static RepeatMode NextRepeat(RepeatMode mode) => mode switch
        {
            RepeatMode.Off => RepeatMode.Context,
            RepeatMode.Context => RepeatMode.Track,
            _ => RepeatMode.Off,
        };

        public static string RepeatGlyph(RepeatMode mode) => mode == RepeatMode.Track ? Icons.RepeatOne : Icons.RepeatAll;

        /// <summary>The inline volume rail's thumb bubble: <c>"72%"</c>, no space, clamped 0..100.</summary>
        public static string VolumePercent(float volume)
            => Math.Clamp((int)MathF.Round(volume * 100f), 0, 100).ToString(CultureInfo.InvariantCulture) + "%";

        /// <summary>The heart pops ONLY on the same playable's unsaved → saved edge: a track change also flips the
        /// saved bit but is not a like, and an unlike is a plain swap.</summary>
        public static bool LikePops(int previousSlot, bool previouslyLiked, int slot, bool liked)
            => liked && !previouslyLiked && slot > 0 && previousSlot == slot;

        /// <summary>The bar's error TITLE, one loc key per <see cref="Playback.Fault"/> reason (G-212): 0.2.9 printed
        /// the same "Can't play this track" whatever went wrong, though the model always knew which. <c>None</c> never
        /// reaches the bar (the title only renders in <see cref="PlayerState.Error"/>) and folds to the generic
        /// sentence rather than throwing on a call made out of sequence. An Unavailable fault on a row the catalog ruled with a
        /// NAMED reason (<paramref name="named"/>: region-locked, Premium only) states that reason, as the row does.</summary>
        public static string FaultTitleKey(Playback.Fault fault, Track.UnavailableWhy named = Track.UnavailableWhy.None) => fault switch
        {
            Playback.Fault.Network => Strings.Player.Fault.Network,
            Playback.Fault.Unavailable when named is Track.UnavailableWhy.Region or Track.UnavailableWhy.Premium
                => Track.WithheldLongKey(named),
            Playback.Fault.Unavailable => Strings.Player.Fault.Unavailable,
            Playback.Fault.DrmRequired => Strings.Player.Fault.DrmRequired,
            Playback.Fault.DecodeFailed => Strings.Player.Fault.DecodeFailed,
            Playback.Fault.RuntimeMissing => Strings.Player.Fault.RuntimeMissing,
            Playback.Fault.Unsupported => Strings.Player.Fault.Unsupported,
            _ => Strings.Player.Fault.Unknown,
        };
    }

    // ══ 2. THE DEVICE ROSTER, READ ══════════════════════════════════════════════════════════════════════════════════

    public static class DeviceRoster
    {
        /// <summary>The Connect row the bar says it is "Playing on", or -1. The OWNER gates it: 0.3's active slot also
        /// names the device that just LEFT (<c>NobodyCause.FromForeign</c>), and the line must disappear then even
        /// though that device is still in the roster (ch 20 §0 item 10, parity 80).</summary>
        public static int RemoteSlot(Playback.Owner owner, int activeSlot, ReadOnlySpan<Playback.Devices.Row> rows)
            => owner == Playback.Owner.Foreign && (uint)activeSlot < (uint)rows.Length
               && rows[activeSlot].Kind != DeviceKind.ThisDevice ? activeSlot : -1;

        /// <summary>The roster slot carrying <paramref name="deviceId"/> (ordinal-ignore-case), or -1.</summary>
        public static int SlotOfId(ReadOnlySpan<Playback.Devices.Row> rows, string? deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return -1;
            for (int i = 0; i < rows.Length; i++)
                if (string.Equals(rows[i].Id, deviceId, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public static string ConnectGlyph(DeviceKind kind) => kind switch
        {
            DeviceKind.Phone => Icons.CellPhone,
            DeviceKind.Speaker => Icons.Speakers,
            DeviceKind.Tv => Icons.TvMonitor,
            _ => Icons.ThisPc,
        };

        /// <summary>A this-PC output's icon: what it is (<see cref="Playback.AudioDeviceNaming.LookOf"/>), never its wire type.</summary>
        public static string LookGlyph(Playback.OutputLook look) => look switch
        {
            Playback.OutputLook.Headphones => Icons.Headphones,
            Playback.OutputLook.Display => Icons.TvMonitor,
            Playback.OutputLook.Usb => Icons.Usb,
            Playback.OutputLook.Laptop => Icons.Laptop,
            _ => Icons.Speakers,
        };

        /// <summary>The picker's inset from the window edges before it scrolls (G-210, ch 20 §9 trap): the engine's
        /// own <c>MenuFlyout</c> cap (468 DIP) is a FIXED number that still overruns a short window. The picker's cap
        /// tracks the LIVE window instead.</summary>
        public const float PickerWindowInset = 96f;

        /// <summary>The picker's scroll viewport cap for a window of <paramref name="windowHeightDip"/>: the window
        /// height less <see cref="PickerWindowInset"/>, floored so a tiny/undocked window never collapses the picker
        /// to nothing.</summary>
        public const float PickerMinHeight = 120f;

        public static float PickerMaxHeight(float windowHeightDip)
            => MathF.Max(PickerMinHeight, windowHeightDip - PickerWindowInset);
    }

    // ══ 3. THE SEEK RAIL ════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What a transport key asks for. <c>SeekBack</c> / <c>SeekForward</c> step the keyboard scrub ladder
    /// (5 s, then 15 s, then 30 s while held — <see cref="KeyboardScrubLadder"/>); the <c>…Fine</c> pair is Shift's 1 s step (D4).</summary>
    public enum PlayerKeyIntent : byte { None, SeekBack, SeekForward, VolumeDown, VolumeUp, Toggle, SeekBackFine, SeekForwardFine }

    /// <summary>The bar's (and the stage's) key map. <paramref name="modified"/> is Ctrl or Alt — a chord, never ours;
    /// <paramref name="shift"/> is Shift alone, which only means something on Left / Right (the fine ladder step) and is no
    /// transport key anywhere else.</summary>
    public static PlayerKeyIntent PlayerKey(int key, bool focusedContainer, bool handled, bool modified, bool shift)
        => !focusedContainer || handled || modified ? PlayerKeyIntent.None : key switch
        {
            FluentGpu.Foundation.Keys.Left => shift ? PlayerKeyIntent.SeekBackFine : PlayerKeyIntent.SeekBack,
            FluentGpu.Foundation.Keys.Right => shift ? PlayerKeyIntent.SeekForwardFine : PlayerKeyIntent.SeekForward,
            FluentGpu.Foundation.Keys.Down when !shift => PlayerKeyIntent.VolumeDown,
            FluentGpu.Foundation.Keys.Up when !shift => PlayerKeyIntent.VolumeUp,
            FluentGpu.Foundation.Keys.Space when !shift => PlayerKeyIntent.Toggle,
            _ => PlayerKeyIntent.None,
        };

    /// <summary>The podcast pressure map prioritizes its time-step and speed controls over secondary commands. WHAT the podcast bar
    /// carries at a level is the level's (<c>PlayerTier.PodcastSet</c>, <c>PodcastLeftW</c>: the structure's policy), not a
    /// comparison against the level ordinals: the bar stays one pressure machine and a structure states its own podcast map.
    /// <paramref name="policy"/> null is the active one.</summary>
    public static PlayerBarLayout PodcastBarLayout(in PlayerBarLayout layout, Theming.PlayerBarPolicy? policy = null)
    {
        var level = ShellPolicy.PlayerBarOr(policy).Tiers[(int)layout.Tier];
        var slots = level.PodcastSet & level.VisibleSlots;
        static bool Has(Theming.PlayerBarSlots set, Theming.PlayerBarSlots slot) => (set & slot) != 0;
        var next = layout with
        {
            ShowExpand = Has(slots, Theming.PlayerBarSlots.Expand),
            ShowDevices = Has(slots, Theming.PlayerBarSlots.Devices),
            ShowQueue = Has(slots, Theming.PlayerBarSlots.Queue),
            ShowVideoSplit = Has(slots, Theming.PlayerBarSlots.VideoSplit),
            ShowViewSplit = Has(slots, Theming.PlayerBarSlots.ViewSplit),
            ShowVolumeSlider = Has(slots, Theming.PlayerBarSlots.VolumeSlider),
            ShowShuffleRepeat = Has(slots, Theming.PlayerBarSlots.ShuffleRepeat),
            ShowLikeSlot = Has(slots, Theming.PlayerBarSlots.LikeSlot),
            ShowVolumeButton = Has(slots, Theming.PlayerBarSlots.VolumeButton),
            ShowLyrics = Has(slots, Theming.PlayerBarSlots.Lyrics),
            ShowRemoteDeviceLine = Has(slots, Theming.PlayerBarSlots.RemoteDeviceLine),
            ShowTimesElapsed = Has(slots, Theming.PlayerBarSlots.TimesElapsed),
            ShowTimesRemaining = Has(slots, Theming.PlayerBarSlots.TimesRemaining),
            ShowPrevNext = Has(slots, Theming.PlayerBarSlots.PrevNext),
            ShowSubtitle = Has(slots, Theming.PlayerBarSlots.Subtitle),
            ShowTitleBlock = Has(slots, Theming.PlayerBarSlots.Title),
            LeftW = float.IsNaN(level.PodcastLeftW) ? layout.LeftW : level.PodcastLeftW,
        };
        return next with { RightWMax = PlayerBarRules.RightWidth(in next) };
    }

    public static class SeekRail
    {
        /// <summary>The pixel-dwell clamp: short tracks stay smooth, long tracks do not oversample.</summary>
        public const float MinDwellMs = 33f, MaxDwellMs = 250f;

        /// <summary>The dwell while the span or the rail width is not known yet.</summary>
        public const float UnknownDwellMs = 100f;

        public static SeekRailMode ModeOf(in Playback.LiveWindow live)
            => !live.IsLive ? SeekRailMode.Track : live.HasWindow ? SeekRailMode.Dvr : SeekRailMode.Line;

        /// <summary>May the rail be dragged? Derived every render from the model, never a ctor flag.</summary>
        public static bool Enabled(bool hasCurrent, Playback.Fault error, Playback.Phase phase, bool canSeek)
            => hasCurrent && error == Playback.Fault.None && phase != Playback.Phase.Loading && canSeek;

        /// <summary>Is the rail refused only because the deck's row is LOADING (a skip's 100-250 ms)? The view then draws it as it draws an
        /// enabled rail and wires no input, so a skip neither greys the rail nor hides its thumb for the length of the load.</summary>
        public static bool Pending(bool hasCurrent, Playback.Fault error, Playback.Phase phase)
            => hasCurrent && error == Playback.Fault.None && phase == Playback.Phase.Loading;

        /// <summary>Does the playhead MOVE on its own? The ticker is mounted only while this holds, so a paused or
        /// refilling bar wakes no frames.</summary>
        public static bool Advances(bool hasCurrent, Playback.Fault error, Playback.Phase phase, bool buffering)
            => hasCurrent && error == Playback.Fault.None && phase == Playback.Phase.Playing && !buffering;

        /// <summary>The rail's span: a track's duration, or a DVR window's width.</summary>
        public static long SpanMs(in Playback.LiveWindow live, long durationMs)
            => live.IsLive && live.HasWindow ? live.WindowMs : durationMs;

        /// <summary>Is the pixel stepper armed? The playhead must advance on its own on a rail with something to rewind,
        /// and someone must be able to SEE it: not while the on-media strip is concealed (<paramref name="concealed"/>:
        /// faded out under a playing video, hit-test off) and not while the whole window is covered or cloaked
        /// (<paramref name="windowHidden"/>, <c>InputHooks.WindowOccluded</c>; a minimized window already parks every
        /// interval). Either way each tick is a recorded and presented full-window frame for nothing.</summary>
        public static bool Ticks(bool advances, SeekRailMode mode, bool concealed, bool windowHidden)
            => advances && mode != SeekRailMode.Line && !concealed && !windowHidden;

        /// <summary>The narrowest ON-MEDIA rail whose tip may carry a picture. The strip over a video is as wide as the video,
        /// and the tip rises over it: on the mini player or a docked card at its resting width (a rail of about 320) the picture
        /// would cover most of the video it previews, so the tip stays the time alone until the surface is roomy.</summary>
        public const float PreviewMinRailPx = 420f;

        /// <summary>May this rail's tip carry the picture? A rail that sits over no video (the player bar, the stage's transport
        /// card) always may: its tip covers nothing the picture repeats.</summary>
        public static bool PreviewFits(bool onMedia, float railPx) => !onMedia || railPx >= PreviewMinRailPx;

        /// <summary>PRECISE SEEKING: while a scrub over a seek preview lasts, the pointer's distance from the rail (up or down) slows
        /// the scrub: within <see cref="PreciseNearDip"/> the rail follows the pointer as always, to <see cref="PreciseFarDip"/> it moves at
        /// half the pointer's speed, beyond that at a quarter. At a quarter a 1400 DIP rail over a four-minute video moves one
        /// second (one preview frame) per 23 DIP of travel.</summary>
        public const float PreciseNearDip = 48f, PreciseFarDip = 128f;

        /// <summary>The precise-seeking step for a pointer <paramref name="dyFromRail"/> DIP off the rail's line: 0 full, 1 half, 2 quarter.</summary>
        public static int PreciseStep(float dyFromRail)
        {
            float d = MathF.Abs(dyFromRail);
            return d <= PreciseNearDip ? 0 : d <= PreciseFarDip ? 1 : 2;
        }

        /// <summary>How much of the pointer's travel a step passes on.</summary>
        public static float PreciseRate(int step) => step switch { 1 => 0.5f, 2 => 0.25f, _ => 1f };

        /// <summary>How long the pointer rests before the tip's picture sharpens to the fine sheet: a sweep across the rail
        /// then fetches no fine sheet at all.</summary>
        public const float PreviewSharpenMs = 120f;

        /// <summary>The coarse sheets all stay mounted (so a sweep never waits on one) up to this many; a longer video keeps a
        /// window of <see cref="PreviewWindow"/> each side of the pointer's sheet.</summary>
        public const int PreviewMountAll = 12, PreviewWindow = 1;

        /// <summary>How long a re-scaled rail eases to its new fraction, and the step of the stepper that drives it.</summary>
        public const float RescaleMs = 360f, RescaleStepMs = 16f;

        /// <summary>A row's duration changed under the rail (a music video's own length replacing the song's placeholder, the
        /// song's length coming back with the audio): the same position is a different fraction, and drawing it at once snaps the
        /// fill. What is LEFT of the old fraction's lead over the new one <paramref name="elapsedMs"/> into the ease:
        /// <paramref name="fromOffset"/> decaying to 0 on FluentDecelerate, at once under reduced motion (<paramref name="easeMs"/> 0).</summary>
        public static float RescaleOffset(float fromOffset, long elapsedMs, float easeMs)
            => easeMs <= 0f || elapsedMs >= easeMs || fromOffset == 0f ? 0f
                : fromOffset * (1f - FluentGpu.Foundation.Easings.Ease(FluentGpu.Foundation.Easing.FluentDecelerate, Math.Max(0L, elapsedMs) / easeMs));

        /// <summary>Does a duration move re-scale the rail (ease) rather than restart it? The same row, both lengths known, and a
        /// track rail (a DVR window moves its own edges).</summary>
        public static bool Rescales(SeekRailMode mode, bool sameRow, long fromDurationMs, long toDurationMs)
            => mode == SeekRailMode.Track && sameRow && fromDurationMs > 0L && toDurationMs > 0L && fromDurationMs != toDurationMs;

        /// <summary>How long the playhead dwells on one pixel: <c>clamp(span / railPx, 33, 250)</c> ms.</summary>
        public static float DwellMs(long spanMs, float railPx)
            => spanMs <= 0L || railPx <= 1f ? UnknownDwellMs : Math.Clamp(spanMs / railPx, MinDwellMs, MaxDwellMs);

        /// <summary>The model's fraction for a position. A DVR rail maps the WINDOW and snaps full at the live edge
        /// (<see cref="Playback.LiveRail.DisplayFrac"/>, off the DECIDED edge state); a track maps 0 → duration, and an
        /// unknown duration is an EMPTY rail, never a full grey one.</summary>
        public static float ModelFraction(SeekRailMode mode, long positionMs, long durationMs,
            in Playback.LiveWindow live, bool isBehind)
        {
            if (mode == SeekRailMode.Dvr)
                return (float)Playback.LiveRail.DisplayFrac(live.SeekableStartMs, live.SeekableEndMs, positionMs, isBehind);
            if (durationMs <= 0L) return 0f;
            return Math.Clamp(positionMs / (float)durationMs, 0f, 1f);
        }

        /// <summary>THE SCRUB GATE: while the finger is down the drawn fraction IGNORES the model, so a position report
        /// can never yank the thumb back under it.</summary>
        public static float Displayed(bool scrubbing, float scrubFraction, float modelFraction)
            => scrubbing ? scrubFraction : modelFraction;

        /// <summary>Snap to the rail's whole-pixel grid, so most ticker frames land on the SAME pixel, write nothing and
        /// let the host elide the present. Raw while the width is unknown.</summary>
        public static float Quantize(float fraction, float railPx)
            => railPx > 1f ? MathF.Round(fraction * railPx) / railPx : fraction;

        /// <summary>The fraction under a pointer at local <paramref name="x"/> (the engine delivers it unclamped).</summary>
        public static float FractionAt(float x, float railPx) => Math.Clamp(x / (railPx > 0f ? railPx : 1f), 0f, 1f);

        /// <summary>Can a gesture commit at all? A track needs a duration; a live source needs a window.</summary>
        public static bool CanCommit(in Playback.LiveWindow live, long durationMs)
            => (live.IsLive && live.HasWindow) || durationMs > 0L;

        /// <summary>The position a released gesture commits to: clamped INTO the window for a DVR, and for a track through
        /// <see cref="Playback.SeekTarget.Clamp"/> — the same clamp the reducer's seek runs, so a drag held at the very end
        /// shows (and keeps) the tail guard's landing point instead of stepping back by it after the release (U-8).</summary>
        public static long CommitTargetMs(float fraction, long durationMs, in Playback.LiveWindow live)
            => ModeOf(live) == SeekRailMode.Dvr
                ? Playback.LiveRail.Seek(in live, fraction)
                : Playback.SeekTarget.Clamp((int)Math.Clamp((long)(fraction * durationMs), 0L, int.MaxValue),
                    (int)Math.Clamp(durationMs, 0L, int.MaxValue));

        /// <summary>How long a released drag keeps showing the DROP point while the seek travels through the model. The
        /// commit is a posted input that lands on the next drain; without the hold, a ticker frame between the release
        /// and that drain repaints the OLD position for one step (parity 33). Bounded, so a refused seek cannot pin
        /// the thumb at a position the audio never reached.</summary>
        public const long CommitHoldMs = 750L;

        /// <summary>Is the drop point still held? Released by a LANDED seek newer than the generation the commit sampled
        /// (<see cref="Playback.SeekLandedAfter"/>, V-PA12 — the rail's own <c>OnReport</c> ends the hold there; a position report is
        /// NOT the release, because the committing drain's own publish is one and repaints the pre-seek position), or by
        /// <see cref="CommitHoldMs"/> — whichever comes first. A commit the reducer turns into no seek (a foreign owner, a parked
        /// deck) lands nothing, so the timeout is what ends its hold. <paramref name="committedAtMs"/> ≤ 0 means no commit is
        /// pending.</summary>
        public static bool HoldsDrop(long committedAtMs, long nowMs)
            => committedAtMs > 0L && nowMs - committedAtMs < CommitHoldMs;

        /// <summary>Where a ±<c>deltaMs</c> step button lands (the ±10 s podcast buttons): straight from the reported position, clamped —
        /// a track through <see cref="Playback.SeekTarget.Clamp"/> (the very clamp the reducer's seek runs, so the painted drop point
        /// and the landing agree), a DVR window into its own edges. There is no accumulator: the reducer paints the drop point at the
        /// post, so a second press reads it (D4 — <c>PlayerSeekAccumulator</c> is gone).</summary>
        public static long StepTargetMs(long positionMs, int deltaMs, long durationMs, in Playback.LiveWindow live)
        {
            if (live.HasWindow)
                return Math.Clamp(positionMs + deltaMs, live.SeekableStartMs, Math.Max(live.SeekableStartMs, live.SeekableEndMs));
            return Playback.SeekTarget.Clamp((int)Math.Clamp(positionMs + deltaMs, 0L, int.MaxValue),
                (int)Math.Clamp(durationMs, 0L, int.MaxValue));
        }

        /// <summary>The coordinates the keyboard ladder (<see cref="KeyboardScrubLadder"/>) works in: always <c>[0, SpanMs]</c>, so its
        /// clamp is the source's. A track is <c>[0, duration]</c> with <c>BaseMs = 0</c>; a DVR window is its width, offset by its
        /// start (<c>BaseMs</c>). <c>FromMs</c> is where the playhead sits in those coordinates; a committed ladder target
        /// <c>t</c> seeks to <c>BaseMs + t</c>.</summary>
        public static (long BaseMs, int SpanMs, int FromMs) KeySpace(in Playback.LiveWindow live, long durationMs, long positionMs)
        {
            long start = live.HasWindow ? live.SeekableStartMs : 0L;
            long end = live.HasWindow ? live.SeekableEndMs : durationMs;
            int span = (int)Math.Clamp(end - start, 0L, int.MaxValue);
            int from = (int)Math.Clamp(positionMs - start, 0L, span);
            return (start, span, from);
        }

        /// <summary>The thumb ring's left edge: centred on the fraction, never past either end of the rail.</summary>
        public static float ThumbX(float railPx, float fraction, float ringDiameter)
            => Math.Clamp(Math.Clamp(fraction, 0f, 1f) * railPx - ringDiameter * 0.5f, 0f, MathF.Max(0f, railPx - ringDiameter));
    }

    // ══ 4. THE TIME LABELS ═════════════════════════════════════════════════════════════════════════════════════════

    public static class TimeLabel
    {
        /// <summary>Elapsed since TUNE-IN — what "elapsed" means for a broadcast. Before the stamp lands it falls back
        /// to the reported POSITION, never to 0, so the label cannot blink to 0:00 on the way in.</summary>
        public static long ElapsedSinceTuneIn(long tunedInAtUnixMs, long positionMs, long nowUnixMs)
            => tunedInAtUnixMs <= 0L ? positionMs : Math.Max(0L, nowUnixMs - tunedInAtUnixMs);

        /// <summary>The right slot is the live mark / GO LIVE action while live — there is no duration to count.</summary>
        public static bool RightSlotIsLive(bool rightSlot, bool isLive) => rightSlot && isLive;

        /// <summary>BEHIND a rewindable window the slot becomes the way back; otherwise it states LIVE.</summary>
        public static bool OffersGoLive(in Playback.LiveWindow live, bool isBehind) => live.HasWindow && isBehind;

        /// <summary>The milliseconds a label prints and whether it carries the minus sign. The minus belongs only to an
        /// actual WHOLE-SECOND remainder: a 400 ms remainder prints "0:00", never "−0:00" (0.2.9 tested
        /// <c>ms &gt; 0</c>, which could).</summary>
        public static (long Ms, bool Minus) Of(bool rightSlot, bool showRemaining, long positionMs, long durationMs,
            bool isLive, long tunedInAtUnixMs, long nowUnixMs)
        {
            if (!rightSlot) return (isLive ? ElapsedSinceTuneIn(tunedInAtUnixMs, positionMs, nowUnixMs) : positionMs, false);
            if (!showRemaining) return (Math.Max(0L, durationMs), false);
            long remaining = Math.Max(0L, durationMs - positionMs);
            return (remaining, remaining >= 1000L);
        }
    }

    // ══ 5. OFFLINE (offline-app-behaviour sections 8.3, 8.6, 10.11) ══════════════════════════════════════════════════════

    /// <summary>What the bar says while the state is local-only. The rules are pure; the two live reads are
    /// <see cref="Playback.Playability"/>'s tracked helpers, for a bound text's thunk.</summary>
    public static class PlayerBarOffline
    {
        /// <summary>The bar's status line (the line under the title): the deck row's reason word when it cannot play (a restored
        /// track: "Not downloaded"), else "Nothing else here is on this PC." when nothing after it can, else "". PURE.</summary>
        public static string NoteOf(string deckReason, string nothingElse) => deckReason.Length > 0 ? deckReason : nothingElse;

        /// <summary>The bar's primary while local-only: a deck row that cannot play moves on to the next playable row (8.6),
        /// so the primary stays Play while one exists, and is disabled when none does. PURE.</summary>
        public static PrimaryVerb PrimaryOf(PrimaryVerb primary, bool deckPlays, bool anythingAfter)
            => primary == PrimaryVerb.TogglePlay && !deckPlays && !anythingAfter ? PrimaryVerb.None : primary;

        /// <summary>The note, live (TRACKED: the state, the deck row, the phase, the queue).</summary>
        public static string Note() => NoteOf(Playback.Playability.DeckReason(), Playback.Playability.NothingElseLine());

        /// <summary>The title dims: the deck row cannot play now (TRACKED).</summary>
        public static bool TitleDimmed() => Playback.Playability.DeckReason().Length > 0;
    }
}
