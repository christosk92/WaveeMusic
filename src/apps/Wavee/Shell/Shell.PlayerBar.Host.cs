// ── Shell/Shell.PlayerBar.Host.cs ──────────────────────────────────────────────────────────────────────────────────────
// the CORE half of the player bar (themes plan 6.1, T6a): the hooks and the decisions the bar's picture is drawn from
//
// Role: CORE ([CoreHost])
// Owner: I (stage B, I2)
// Spec: `Theming\Contracts\PlayerBarProps.cs` (the contract), `Shell.PlayerBar.cs` (the pure rules), `NowPlayingFace.cs` (the hold)
//
// Until T6a the bar was two components that also drew it: `PlayerBarRoot` (the viewport -> level machine) under `PlayerBarContent`
// (every fact, every bookkeeping hook, the element tree). The picture moved to the structure (`Player.Bar`); what stays here is
// everything that DECIDES, in the order it always ran:
//
//   1. the level machine         the viewport width -> the six pressure levels, widening at once, narrowing held through the
//                                policy's dip (Classic 24 DIP), so a resize drag re-renders the bar only at a crossing
//   2. the catalog stamp         the ONE subscription the bar takes on the catalog; its equality cut-off keeps a 300-row
//                                playlist landing elsewhere from re-rendering the bar
//   3. the volume mirror         model -> the slider cell both volume rails bind
//   4. the facts                 the fold, the face hold (`NowPlayingFace.Resolve`), the save state, the right cluster's slots
//   5. the bookkeeping           the layout effects that commit the hold AFTER the render that read it, the saved-episodes demand
//                                and the two deadline timers (the face hold and the sweep's grace)
//
// It runs on the TEMPLATE's hook context (`IPlayerBarHost.Use`), not on a component of its own: the bar is one render over all of
// this and splitting it would move the instant the hold's model is read relative to the effects that follow. The hooks are called
// in the old order (the effects in particular: saved demand, the three observers, the two timers), and the template's own effects
// (the like pop, the face cross-fade) follow them, as they followed them in the single component.
//
// WVTH008: this type builds no element and reads no token or role. The seek rail and the time labels it hands the template as
// builders are core hosts too (`[CoreHost]`, `Shell.PlayerBar.UI.cs`: they mount `Player.SeekRail` / `Player.TimeLabel`); the
// credits line is the template's own picture over the facts `BarCredits` states.

using System.Collections.Generic;

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

public static partial class Shell
{
    /// <summary>The bar's core half: see the file header. UI thread only (it runs inside a render).</summary>
    [CoreHost]
    internal sealed class PlayerBarHost : IPlayerBarHost
    {
        /// <summary>The one instance: props stability (a cached object, never a fresh one per render).</summary>
        public static readonly PlayerBarHost Instance = new();

        /// <summary>The ONE wake a load costs. Nothing else re-renders the bar while a playable resolves: the face hold and the top
        /// edge's grace are both DEADLINES, and a deadline that nothing is watching would leave the bar showing the held face (or
        /// no sweep) forever. Two <c>UseTimeout</c>s below bump it; the render reads it through <see cref="BarFaceNow"/>.</summary>
        static readonly Action s_wake = static () => NowPlayingFace.Shared.Bump();

        static readonly Action s_notePickerAnswerers = static () => InContextDoors.NotePickerAnswerers();

        /// <summary>The window tier a level clamp reads: the committed tier, or -1 where no frame resolved one (every level).</summary>
        static int WindowTierIndex(in Theming.TierFacts tiers) => tiers.Policy is null ? -1 : (int)tiers.Window;

        /// <summary>The ONE float the volume rails bind (inline + popup). A slider needs a FloatSignal and the model publishes a
        /// Signal&lt;float&gt;; the host mirrors model → rail with an equality gate, and the rail's own writes go to the model through
        /// <see cref="Playback.SetVolume"/>. Declared HERE, before <see cref="Props"/>, so it is set when the props are built: as a static
        /// of the outer <c>Shell</c> it could be read while Shell's own initializer was still running (it reached the bar first), and
        /// <c>Props.Volume</c> was null for the whole run: the slider fell back to its own value at 0% (the sound kept the stored
        /// level) and a wheel over it crashed (<c>VolumeSlider</c> peeked the null signal).</summary>
        static readonly FloatSignal s_barVolume = new(1f);

        /// <summary>The props the frame mounts <c>Player.Bar</c> with: the host, the verbs, the live reads and the actions, built once.</summary>
        public static readonly PlayerBarProps Props = new()
        {
            Host = Instance,
            Verbs = PlayerVerbs.Default,
            // the bound title channels hold under the full-screen stage (HeldUnderStage), as the render does (Use)
            TitleText = HeldUnderStage(static () => BarTitleText()),
            TitleInk = HeldUnderStage(static () => BarTitleInk()),   // offline: a restored row that cannot play reads secondary (8.6)
            TitleHasRoute = HeldUnderStage(static () => !BarTitleRoute().IsNone),
            DragPayload = static () => BarDragPayload(),
            DeviceIsRemote = static () =>
            {
                if (Theming.InspectSwitches.RemoteDevice is not null) return true;
                _ = Playback.Devices.Changed.Value;
                return DeviceRoster.RemoteSlot(Playback.OwnerSignal.Value, Playback.ActiveDeviceSlot.Value, Playback.Devices.Rows) >= 0;
            },
            RemoteDeviceName = static () =>
            {
                if (Theming.InspectSwitches.RemoteDevice is { } stood) return stood;
                _ = Playback.Devices.Changed.Value;
                var rows = Playback.Devices.Rows;
                int slot = DeviceRoster.RemoteSlot(Playback.OwnerSignal.Value, Playback.ActiveDeviceSlot.Value, rows);
                return slot < 0 ? null : rows[slot].Name ?? "";
            },
            // the stage's format chip rule (Stage.Transport.ShowsQualityBadge), narrowed to a lossless badge; held under the stage like the title
            // Lossless is the OPENED format (the device picker's quality words read the same fact); the badge is only the tooltip's text.
            // The badge's switch (Settings › Sound, the badge tip's "Hide badge") is decided HERE: off, no theme is handed a format, so none
            // needs a check of its own; its writer bumps the player bar's epoch, so the badge goes (or comes back) at once.
            LosslessFormat = HeldUnderStage(static () =>
            {
                // Read first, every time: the badge changes with every open, so this keeps the bind subscribed to the opened format too.
                var fmt = Playback.StreamFormat.Value;
                if (!Prefs.PlayerBar.ShowLosslessBadge()) return null;
                if (Theming.InspectSwitches.RemoteDevice is not null) return null;
                _ = Playback.Devices.Changed.Value;
                var rows = Playback.Devices.Rows;
                int remoteSlot = DeviceRoster.RemoteSlot(Playback.OwnerSignal.Value, Playback.ActiveDeviceSlot.Value, rows);
                // Another device plays: the badge is what IT says it plays (its playback_quality: hifi or hifi24, hi-fi on), never our open.
                if (remoteSlot >= 0) return DevicePicker.RemoteLossless(in rows[remoteSlot]);
                if (fmt.IsEmpty || !Stage.Transport.ShowsQualityBadge(true, false)) return null;
                return Playback.Audio.PlayingOpened.Format is Spotify.Audio.Format.Flac or Spotify.Audio.Format.Flac24 or Spotify.Audio.Format.Pcm
                    ? Entities.Strings.Resolve(fmt)
                    : null;
            }),
            DevicePickerRequest = Playback.DevicePickerRequest,
            Muted = Playback.Muted,
            EpisodeSpeed = Playback.EpisodeSpeed,
            Volume = s_barVolume,
            NavigateTitle = static () => PlayerVerbs.Default.Navigate(BarTitleRoute()),
            NavigateArt = static () => PlayerVerbs.Default.Navigate(BarArtRoute()),
            OpenLyrics = static () => PlayerVerbs.Default.OpenPanel(RailMode.Lyrics),
            OpenQueue = static () => PlayerVerbs.Default.OpenPanel(RailMode.Queue),
            ToggleMute = static () => Playback.ToggleMute(),
            SetVolume = static v => Playback.SetVolume(v),
            OnKey = static (e, focusedContainer) => OnPlayerKey(e, focusedContainer),
            ToggleDevicePicker = BarToggleDevicePicker,
            LikePops = PlayerBarRules.LikePops,
            ArtMorphKey = Stage.Entry.MorphKey,
            VolumeText = PlayerBarRules.VolumePercent,
            RateText = EpisodeRateText,
            // the bar is the page's: under the full-screen stage it holds its last state and does no work (PageShown)
            SeekBar = static () => SeekBar(reveal: PageShown),
            TimeText = static remaining => TimeText(remaining, reveal: PageShown, door: TimeDoor.Bar),
            RemainingClock = static () => TimeText(true, reveal: PageShown, door: TimeDoor.Bar, includeMix: false),
            MixStatus = HeldUnderStage(static () =>
                Playback.Live.Value.IsLive || Playback.Dj.VoiceCurrent()
                || Playback.ScrubPositionMs.Value >= 0L || ScrubController.KeyPreviewMs.Value >= 0L
                    ? ""
                    : Playback.Mix.LabelAt(Playback.PositionMs.Value) ?? ""),
            // the credits line's stamp holds under the full-screen stage too (a track change behind it re-renders no credits row)
            CreditsStamp = HeldUnderStage(static () => BarCreditsStamp()),
            Credits = static () => BarCredits(),
            OverflowRow = OverflowItem,
            VideoPlacementMenu = static () => Video.PlacementMenu(includeFullscreen: true),
            ProgressLine = static () => ProgressLine(),
            OpenNowPlaying = static () => PanelHost.Shared.SetMode(RailMode.NowPlaying),
            OpenMiniPlayer = static () => MiniPlayer.Toggle("bar"),
            ToggleNowPlaying = static () => PlayerVerbs.Default.OpenPanel(RailMode.NowPlaying),
        };

        /// <summary>The view the last render drew: what the bar answers while the full-screen stage covers it (see <see cref="Use"/>).</summary>
        PlayerBarView? _held;

        /// <summary><paramref name="read"/>, held under the full-screen stage: while the stage covers the page it answers what it answered last and
        /// subscribes to nothing but the cover (<see cref="PageShown"/>), so a bound channel of the bar does no work behind the stage; the close re-runs it.</summary>
        static Func<T> HeldUnderStage<T>(Func<T> read)
        {
            T held = default!;
            bool has = false;
            return () =>
            {
                if (has && !PageShown.Value) return held;
                held = read();
                has = true;
                return held;
            };
        }

        /// <inheritdoc />
        public PlayerBarView Use(RenderContext hooks)
        {
            // UNDER THE STAGE: the bar is the page's, and the full-screen stage covers it. While it does, the bar answers the view it drew last and
            // reads nothing but the cover, so a track change, a load or a video placement behind the stage re-renders no bar; the stage's close
            // re-renders it on the close's first frame (the hooks this skips keep their state: they are keyed by call site).
            if (_held is { } held && !PageShown.Value) return held;

            // ── 1. the level machine (was PlayerBarRoot) ──
            // The window width walks the structure's level sub-ladder with its hold (the RAW level, kept apart so the hold never sees a
            // clamp), and the committed WINDOW TIER clamps it to the levels the tier may use (the policy's `Windows`, TC2): a level that
            // belongs to a tier changes on the crossing frame and animates, one inside a tier tracks the width as before.
            var viewport = hooks.UseContextSignal(Viewport.Size);
            // The tiers the bar is drawn in (its root's facts; in the app the frame's own), never the process's last window.
            var drawnIn = Theming.TierContext.DrawnIn(hooks.UseContext(Theming.ThemeFactsContext.Signal));
            float initialWidth = viewport.Peek().Width;
            int initialTier = WindowTierIndex(drawnIn.Peek().Tiers);
            var initialRaw = Shell.PlayerBar.Nominal(initialWidth);
            var levelSignal = hooks.UseSignal(PlayerBarLayout.ForTier(Shell.PlayerBar.ForWindow(initialRaw, initialTier), initialWidth));
            var rawLevel = hooks.UseRef(initialRaw);
            var initialized = hooks.UseRef(initialWidth > 0f);

            hooks.UseSignalEffect(() =>
            {
                var previous = levelSignal.Peek();
                float width = viewport.Value.Width;
                int windowTier = WindowTierIndex(drawnIn.Value.Tiers);
                // The policy is read tracked: a theme's own levels, slots and spacing re-resolve the bar in place.
                var policy = ShellPolicy.Tracked.PlayerBar;
                var raw = Shell.PlayerBar.Resolve(width, rawLevel.Value, initialized.Value, policy);
                rawLevel.Value = raw;
                var next = PlayerBarLayout.ForTier(Shell.PlayerBar.ForWindow(raw, windowTier, policy), width, policy);
                if (width > 0f) initialized.Value = true;
                if (next.Equals(previous)) return;
                // Always-on and cheap: a band change is a handful of events per session (0.2.9 gated this on an env var).
                if (next.Tier != previous.Tier) Log.Debug("playerbar", "layout band " + previous.Tier + " -> " + next.Tier);
                levelSignal.Value = next;
            });

            // ── 2/3. the catalog stamp, the face and the volume mirror ──
            var rowStamp = hooks.UseComputed<(EntityKind Kind, int Slot, uint Version)>(BarRowStamp);
            // The face through a memo: resolving it reads the whole track (or episode) table, and a render that read it directly re-ran on
            // EVERY catalog write anywhere in the scope (a page loading its rows, the queue asking its own) and rebuilt the whole bar, its
            // buttons and their tooltips (the owner's census, 2026-11-07). The memo's equality cut-off re-renders it only when a fact moves.
            var face = hooks.UseComputed(s_barFace);
            // The rail shows what is heard (Playback.HeardVolume: 0 while muted); the rail itself glides a mute or an unmute (VolumeSlider).
            hooks.UseSignalEffect(static () => s_barVolume.SetIfChanged(Playback.HeardVolume.Value));

            // ── 4. the facts ──
            var level = levelSignal.Value;
            var policy = ShellPolicy.Tracked.PlayerBar;
            bool isEpisode = Playback.CurrentId.Value.Kind == EntityKind.Episode;
            var L = isEpisode ? PodcastBarLayout(level, policy) : level;
            bool marquee = Prefs.Appearance.Marquee();

            _ = rowStamp.Value;
            var current = Playback.Current.Value;
            bool hasCurrent = !Playback.CurrentId.Value.IsEmpty;
            var phase = Playback.PhaseSignal.Value;
            bool buffering = Playback.Buffering.Value;
            var recovery = Playback.Recovery.Value;
            var facts = SkipRule.Facts(hasCurrent, Playback.Error.Value, phase, buffering, recovery,
                Playback.PrevAllowedByContext.Value, Playback.NextAllowedByContext.Value);
            bool active = facts.Active;
            bool playing = Playback.IsPlaying.Value;
            // ── WHICH IDENTITY THE FACE SHOWS ───────────────────────────────────────────────────────────────────
            // One arm for the whole block (art, title, artists, heart, both routes), so its parts cannot disagree
            // while a skip lands. `BarFaceNow` is the same read the bound channels make, so the marquee's text
            // and this render's art can never be one frame apart.
            var faceFacts = face.Value;
            var (faceArm, faceRef) = (faceFacts.Arm, faceFacts.Ref);
            bool identityShowing = PlayerBarRules.IdentityShowing(faceArm);
            bool holding = faceArm == FaceArm.Hold;
            bool titleKnown = faceFacts.TitleKnown;
            bool loadingNow = phase == Playback.Phase.Loading || buffering;
            bool shuffle = Playback.Shuffle.Value;
            var repeat = Playback.Repeat.Value;
            bool ownsTransport = PlayerBarRules.OwnsTransport(Video.State.Transport.Value);
            var deckVideo = Playback.DeckVideo.Value;
            // Lit: the video is on. While another device owns playback that is ITS mode (the button switches it), never our
            // surface, which opens only when the user asks for it (the owner's call, 2026-11-07).
            bool videoLive = deckVideo.Remote ? deckVideo.OnVideo : Video.PlacementCore.IsActive(Video.State.Surface.Value);
            bool railOpen = Ui.RailOpen.Value;
            var railMode = Ui.Mode.Value;
            bool isTrack = !current.IsNone && current.Kind == EntityKind.Track;
            bool hasVideo = Video.DeckHasVideo(deckVideo, Playback.CurrentId.Value);   // the deck's facts, local or the owner's
            // The SAVE target is the face's row, not the deck's: while the face is held the heart states the held
            // track's savedness (and is inert — see `likeEnabled`), so it cannot flicker off and back on a skip.
            bool faceIsEpisode = faceRef.Kind == EntityKind.Episode;
            string? playingUri = NowPlayingFace.UriOf(faceRef);
            bool radio = Modules.IsRadioPlayable(playingUri);
            if (radio)
                playingUri = Modules.RadioSongFor(playingUri)?.MatchedTrack is { IsValid: true } matched
                    ? matched.Uri.Text : null;
            var episode = faceIsEpisode ? new Episode(faceRef.Slot) : default;
            // An AI DJ narration is nothing to save or drag (its clip is not a catalogue item): the heart's slot stays, unlit.
            bool narration = Playback.Dj.IsNarrationRow(faceRef);
            bool liked = faceIsEpisode ? Spotify.Podcasts.IsSaved(episode)
                : !narration && playingUri is not null && Controls.Library is { } library && library.IsSaved(playingUri);
            bool saveReady = !faceIsEpisode || episode.IsValid && Spotify.Podcasts.SavedReady && !Spotify.Podcasts.SavedBusy;
            uint savedEpoch = Entities.ScopeEpoch.Value;
            hooks.UseLayoutEffect(() =>
            {
                if (isEpisode) PlayerVerbs.Default.DemandSaved();   // the saved-episodes read, once, if nobody has asked
            }, DepKey.From((int)savedEpoch, isEpisode ? 1 : 0));
            bool likeLit = PlayerBarRules.LikeFaceVisible(L, facts.State, identityShowing) && !narration
                && (!radio || playingUri is not null);
            // Lit but INERT while held: the held row is no longer the deck row, and `IPlayerVerbs.ToggleLike` saves the DECK.
            // The slot is reserved either way, so this costs no geometry.
            bool likeEnabled = likeLit && saveReady && !holding;

            // ── 5. the hold's bookkeeping, committed AFTER the render that read it ──────────────────────────────
            // `NowPlayingFace.Shared` (the core model): the shell mounts exactly one dock, this host owns the writes,
            // and the only thing a reader must REACT to — a deadline passing — is `Wake`, which the timers bump.
            var nowPlayingFace = NowPlayingFace.Shared;
            hooks.UseLayoutEffect(() => nowPlayingFace.Observe(current, titleKnown, Playback.ContextUri.Peek(), Playback.FrameNowMs()),
                DepKey.From((int)current.Kind, current.Slot, titleKnown ? 1 : 0, 0));
            hooks.UseLayoutEffect(() => nowPlayingFace.ObserveLoading(loadingNow, Playback.FrameNowMs()),
                DepKey.From(loadingNow ? 1 : 0));
            // The primary's face is the INTENT: a load keeps whatever the answer settled on last.
            hooks.UseLayoutEffect(() => nowPlayingFace.ObserveSettled(facts.State, playing), DepKey.From((int)facts.State, playing ? 1 : 0));
            bool pauseGlyph = PlayerBarRules.ShowsPauseGlyph(facts.State, playing, nowPlayingFace.PlayingBeforeLoad);
            hooks.UseTimeout(s_wake, PlayerBarRules.FaceHoldMs, DepKey.From((int)current.Kind, current.Slot));
            hooks.UseTimeout(s_wake, PlayerBarRules.SweepDelayMs, DepKey.From(loadingNow ? 1 : 0));

            int playingSlot = faceRef.IsNone ? 0 : faceRef.Slot;

            // ── the left block and the right cluster ──
            // "Playing on <device>": while the bar states a track (a load or a reconnect on the remote output keeps the line). A foreign owner
            // reads the roster's change signal BEFORE its row is found: the row can land after the owner and the active slot, and a read
            // made only once the slot resolves would leave the line waiting for an unrelated re-render.
            int remoteSlot = -1;
            if (L.ShowRemoteDeviceLine && PlayerBarRules.StatesRemoteLine(facts.State))
            {
                if (Theming.InspectSwitches.RemoteDevice is not null) remoteSlot = 0;
                else
                {
                    var owner = Playback.OwnerSignal.Value;
                    if (owner == Playback.Owner.Foreign) _ = Playback.Devices.Changed.Value;
                    remoteSlot = DeviceRoster.RemoteSlot(owner, Playback.ActiveDeviceSlot.Value, Playback.Devices.Rows);
                }
            }

            bool titleNav = faceFacts.TitleNav;
            bool artNav = faceFacts.ArtNav;
            string? artUrl = faceFacts.ArtUrl;

            // Materialised here (a Span cannot cross into a closure); the "⋯" face is keyed over it.
            Span<OverflowCommand> overflow = stackalloc OverflowCommand[PlayerBarRules.MaxOverflow];
            int overflowCount = PlayerBarRules.Overflow(L, ownsTransport, active, hasVideo, overflow);
            OverflowCommand[] overflowCommands = overflow[..overflowCount].ToArray();

            var slots = PlayerBarRules.RightSlots(in L);
            var lit = RightSlot.None;
            foreach (var slot in RightSlotOrder.All)
            {
                if ((slots & slot) != 0 && PlayerBarRules.SlotFaceVisible(slot, facts.State)) lit |= slot;
            }
            var widths = L;   // a copy the width function closes over (an `in` parameter cannot be captured)

            // A load that has only just begun shows NO sweep; `NowPlayingFace.ObserveLoading` stamps the window in the layout
            // effect above, so the render that OPENS the window reads 0 here and the wake timer brings the sweep in
            // at SweepDelayMs if the load is still running.
            float msInPhase = nowPlayingFace.MsInLoading(loadingNow, Playback.FrameNowMs());
            bool sweeps = PlayerBarRules.TopEdgeSweeps(phase, buffering, recovery, msInPhase);

            // The podcast step buttons' enablement is read only for an episode that owns the transport (the read subscribes).
            bool seekStepEnabled = isEpisode && ownsTransport && PlaybackScrubSource.Instance.Gate(track: true).Enabled;

            // After the bar drew (a level or a tier crossing may have added or dropped its Devices button): whether anything still answers the
            // device picker request, so a Settings "Also in: Devices" door is handed out only while one does.
            hooks.UseEffect(s_notePickerAnswerers);

            return _held = new PlayerBarView
            {
                Metrics = new PlayerBarMetrics
                {
                    ButtonBox = L.ButtonBox, ButtonGlyph = L.ButtonGlyph, PrimaryBox = L.PrimaryBox, PrimaryGlyph = L.PrimaryGlyph,
                    LeftW = L.LeftW, ArtSize = L.ArtSize, RowGap = L.RowGap, RowPad = L.RowPad, ClusterGap = L.ClusterGap,
                    LeftGap = L.LeftGap, SeekGap = L.SeekGap, RightGap = L.RightGap, TopEdgeWidth = L.TopEdgeWidth,
                    Height = policy.Height,
                    VolumeSliderW = PlayerBarLayout.VolumeSliderW, SplitChevronW = PlayerBarLayout.SplitChevronW, ViewLeadW = PlayerBarLayout.ViewLeadW,
                    EpisodeSpeedButtonW = EpisodeSpeedButtonWidth, MinButtonBox = PlayerBarLayout.MinButtonBox,
                },
                Episode = isEpisode,
                Marquee = marquee,
                Errored = facts.State == PlayerState.Error,
                CanTransport = facts.CanTransport,
                PrevEnabled = facts.PrevEnabled,
                NextEnabled = facts.NextEnabled,
                Primary = BarPrimary(facts.Primary),   // offline: disabled, same size, when the deck row and every row after it cannot play (8.6)
                PauseGlyph = pauseGlyph,
                Shuffle = shuffle,
                RepeatOn = repeat != RepeatMode.Off,
                RepeatGlyph = PlayerBarRules.RepeatGlyph(repeat),
                ShuffleLock = PlayerVerbs.ShuffleLock(),
                RepeatLock = PlayerVerbs.RepeatLock(),
                Dj = PlayerVerbs.Dj(),
                OwnsTransport = ownsTransport,
                SeekStepEnabled = seekStepEnabled,
                TopEdgeSweeps = sweeps,
                ProgressSuppressed = Playback.Dj.VoiceCurrent(),
                ShowTitleBlock = L.ShowTitleBlock,
                ShowLikeSlot = L.ShowLikeSlot,
                ShowArtistLine = PlayerBarRules.ShowsArtistLine(facts.State, L.ShowSubtitle),
                ShowPrevNext = L.ShowPrevNext,
                ShowTimesElapsed = L.ShowTimesElapsed,
                ShowTimesRemaining = L.ShowTimesRemaining,
                VolumePopup = !L.ShowVolumeSlider,
                Face = faceRef,
                ArtUrl = artUrl,
                ArtKey = radio ? artUrl ?? "radio-no-art" : null,
                ArtNav = artNav,
                TitleNav = titleNav,
                Draggable = isTrack && !narration && (!radio || !holding && playingUri is not null),
                FaceIsEpisode = faceIsEpisode,
                Liked = liked,
                LikeLit = likeLit,
                LikeEnabled = likeEnabled,
                RemoteLine = remoteSlot >= 0,
                Slots = slots,
                Lit = lit,
                RightWidth = PlayerBarRules.RightWidth(in L),
                SlotWidth = slot => PlayerBarRules.SlotWidth(slot, in widths),
                Overflow = overflowCommands,
                HasVideo = hasVideo,
                VideoLive = videoLive,
                LyricsOpen = railOpen && railMode == RailMode.Lyrics,
                QueueOpen = railOpen && railMode == RailMode.Queue || PanelHost.Shared.SecondOpen(),
                NowPlayingOpen = railOpen && railMode == RailMode.NowPlaying,
                ViewMenu = PlayerBarRules.ViewMenu,
            };
        }

        /// <summary>The bar's key map: Left / Right step the scrub ladder, Up / Down the volume, Space toggles play.
        /// <paramref name="focusedContainer"/> is whether the bar itself holds the focus (the keys are the container's, never a
        /// child's).</summary>
        static void OnPlayerKey(KeyEventArgs e, bool focusedContainer)
        {
            var intent = PlayerKey(e.KeyCode, focusedContainer, e.Handled, e.Ctrl || e.Alt, e.Shift);
            if (intent == PlayerKeyIntent.None) return;
            e.Handled = true;
            switch (intent)
            {
                // The keyboard scrub ladder (D4): 5 s, 15 s, 30 s while held, Shift = 1 s; one seek commits when the key goes quiet.
                case PlayerKeyIntent.SeekBack: ScrubController.KeyStep(-1, fine: false); break;
                case PlayerKeyIntent.SeekForward: ScrubController.KeyStep(1, fine: false); break;
                case PlayerKeyIntent.SeekBackFine: ScrubController.KeyStep(-1, fine: true); break;
                case PlayerKeyIntent.SeekForwardFine: ScrubController.KeyStep(1, fine: true); break;
                case PlayerKeyIntent.VolumeDown: Playback.SetVolume(Math.Clamp(Playback.Volume.Peek() - .05f, 0f, 1f)); break;
                case PlayerKeyIntent.VolumeUp: Playback.SetVolume(Math.Clamp(Playback.Volume.Peek() + .05f, 0f, 1f)); break;
                case PlayerKeyIntent.Toggle: if (!e.IsRepeat) PlayerVerbs.Default.TogglePlay("playerbar.space"); break;
            }
        }
    }
}
