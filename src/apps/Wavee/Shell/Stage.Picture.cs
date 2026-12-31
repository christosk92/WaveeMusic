// ── Shell/Stage.Picture.cs ─────────────────────────────────────────────────────────────────────────────────────────
// Stage.Picture: the music video as the full-screen player's picture (whether the structure draws it, whether it is offered, whether it shows,
// the hollow reservation the ONE presenter follows) and the host of the player's front, the tree that must paint after the video
//
// Role: UI
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// ONE FULL SCREEN. While a music video is on, the app's full screen (the stage) opens on the VIDEO (`PictureKind.Video`). The video is NOT drawn
// inside the stage's subtree: the stage's wrapper carries a scale and opacity entrance (`Stage.EnterTerminal`) and the video hole forbids any
// opacity, layout transition or scale on its ancestors (Video.UI.cs's rule 1). So the stage's back draws a hollow RESERVATION (the theme's box,
// `StageRootView.PictureRealized`) and the main window's one stay-mounted presenter (`Video.PipSurface`) FOLLOWS it with the engine's
// `FollowRect`, exactly as it follows the docked card's.
//
// THE FRONT. The hole erases whatever was painted under it, and the presenter lives in the video layer, painted after the stage. What must stand
// over a video (the words, the title, the controls, a panel and the shades behind them) therefore lives in the video layer too, right after the
// presenter. It is ONE tree for every picture, a video or not: a second set for the video would be a second set of controls, and a switch between
// the two would rebuild everything the pointer is on. It mounts with the stage and leaves with it, under the app's overlays (menus, toasts).

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Stage
{
    /// <summary>The stage's music video: the capability, the offer, the showing state, the reservation; and the host of the stage's front.</summary>
    public static class Picture
    {
        /// <summary>The mounted stage shows the video (SurfaceCore writes it; false while no stage is mounted).</summary>
        static readonly Signal<bool> s_video = new(false);

        /// <summary>The mounted surface (published at its mount, cleared at its unmount): what the front draws from.</summary>
        static readonly Signal<SurfaceCore?> s_live = new(null);

        /// <summary>The live reservation node (UI thread; written at its realize, cleared when it unmounts). ROOT-LIFETIME state: the node
        /// belongs to the mounted root's tree.</summary>
        static readonly RootState<NodeHandle> s_reservationState = new("Stage.PictureReservation");

        // ── is there a video ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The structure draws a music video as the stage's picture (<see cref="Theming.StagePolicy.VideoStage"/>). Peeked: for verbs.</summary>
        public static bool Supported => ShellPolicy.Now.Stage.VideoStage;

        /// <summary>The stage can show the video now (subscribes): the structure draws it and the video is on in the MAIN window (docked or in the mini
        /// player: <see cref="Video.MainWindowHole.Stageable"/>). A video in the pop-out stays in its window.</summary>
        public static bool Offered()
            => ShellPolicy.Tracked.Stage.VideoStage && Video.MainWindowHole.Stageable(Video.PlacementCore.Resolve(Video.State.Surface.Value));

        /// <summary><see cref="Offered"/> without subscribing: where a stage that opens now starts.</summary>
        public static bool OfferedNow()
            => Supported && Video.MainWindowHole.Stageable(Video.PlacementCore.Resolve(Video.State.Surface.Peek()));

        /// <summary>The playing song HAS a music video, on or not (subscribes): the word Video is there to press.</summary>
        public static bool Exists()
            => ShellPolicy.Tracked.Stage.VideoStage && Video.DeckHasVideo(Playback.DeckVideo.Value, Playback.CurrentId.Value);

        /// <summary>Video is ON for the main window (subscribes): the user's placement is the docked card or the mini player, whether or not the playing
        /// track has a video (the placement is sticky across tracks: <c>PlacementCore.TurnOff</c>). The next song with one plays as its video.</summary>
        public static bool VideoOn()
            => ShellPolicy.Tracked.Stage.VideoStage && Video.State.Surface.Value.Requested is Video.SurfacePlacement.Docked or Video.SurfacePlacement.Floating;

        // ── is it on the stage ──────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The video is staged now (subscribes): the stage is up and shows it. What the presenter's visibility, its follow target and its
        /// own controls read.</summary>
        public static bool Shown() => Shell.Ui.ImmersiveLyrics.Value && s_video.Value;

        /// <summary><see cref="Shown"/> without subscribing (the engine's follow pass runs outside any reactive scope).</summary>
        public static bool ShownPeek() => Shell.Ui.ImmersiveLyrics.Peek() && s_video.Peek();

        /// <summary>Reactive: the corner of the video's frame on the full screen (DIP): the theme's picture corner beside a panel, none where the video has the
        /// screen.</summary>
        public static float FrameCorner() => s_live.Value?.Bag.Layout.Value.Shape == PictureShape.Wide ? Theming.Contracts.StageStyle.Active.PictureCorner : 0f;

        /// <summary>The node the presenter follows while the video is staged (default: none realized).</summary>
        public static NodeHandle Reservation => s_reservationState.Value;

        /// <summary>The reservation's realize report (the theme puts it on the box it draws for the video).</summary>
        internal static readonly Action<NodeHandle> Realized = static h => s_reservationState.Value = h;

        internal static void NoteVideo(bool video) => s_video.SetIfChanged(video);

        // ── what the inspector and the frame bench read (peeked) ────────────────────────────────────────────────────

        /// <summary>The picture and the panel the mounted stage draws (Cover, none while no stage is mounted).</summary>
        public static PictureKind NowPeek() => s_live.Peek()?.Bag.PictureNow.Peek() ?? PictureKind.Cover;
        public static PaneKind PanePeek() => s_live.Peek()?.Bag.Pane.Peek() ?? PaneKind.None;

        /// <summary>The mounted stage's Up next panel shows the videos' stills (<c>StageCtx.VideosPlay</c>).</summary>
        public static bool VideosPlayPeek() => s_live.Peek()?.Bag.VideosPlay.Peek() ?? false;

        /// <summary>The mounted stage's controls are shown (<c>StageCtx.Chrome</c>, what its views read). True while no stage is mounted.</summary>
        public static bool ChromePeek() => s_live.Peek()?.Bag.Chrome.Peek() ?? true;

        /// <summary>The mounted stage shows the end card (a music video ended, the countdown runs).</summary>
        public static bool EndCardPeek() => s_live.Peek()?.Bag.EndCard.Peek() ?? false;

        /// <summary>The band at the window's foot that is empty by design while the controls are hidden: the button row's, under the progress line (which
        /// stays). As distances from the window's foot (bottom, top); (0, 0) while the controls show or no stage is mounted. The inspector's
        /// <c>picture.unpainted</c> reads it.</summary>
        public static (float Min, float Max) IdleControlsBandPeek()
        {
            if (s_live.Peek()?.Bag is not { } bag || bag.Chrome.Peek()) return (0f, 0f);
            var l = bag.Layout.Peek();
            return (l.H - l.Dock.Y - l.LineH, l.H - l.Dock.Y);
        }

        // ── the front ───────────────────────────────────────────────────────────────────────────────────────────────

        internal static void Publish(SurfaceCore surface)
        {
            s_live.Value = surface;
            if (!s_listOnOpen) return;
            s_listOnOpen = false;
            surface.Bag.PicturesOpen.Value = true;
        }

        static bool s_listOnOpen;

        /// <summary>The developer command's list of all pictures, open or closed; on a full screen that is still opening, once it is there.</summary>
        internal static void ShowList(bool on)
        {
            if (s_live.Peek() is { } surface) surface.Bag.PicturesOpen.SetIfChanged(on);
            else s_listOnOpen = on;
        }

        /// <summary>Unpublish <paramref name="surface"/> (only if it is still the published one: a successor may have published itself).</summary>
        internal static void Withdraw(SurfaceCore surface)
        {
            if (!ReferenceEquals(s_live.Peek(), surface)) return;
            s_live.Value = null;
            s_video.Value = false;
            s_reservationState.Value = default;
        }

        // MOUNT POINT: `Video.PipLayer`, right after the presenter.
        /// <summary>The stage's front: the structure's <see cref="ViewKeys.StageForeground"/>, painted after the video's hole.</summary>
        public static Element ForegroundLayer() => Embed.Comp(static () => new ForegroundHost());

        /// <summary>The host: a Show while the stage is up and has a surface. It comes and goes WITH the stage (the stage wrapper's own entrance and
        /// exit): it is not inside the stage's subtree, and without its own it would pop in and vanish at once while the ground fades.</summary>
        [CoreHost]
        sealed class ForegroundHost : Component
        {
            public override Element Render()
                => Flow.Show(static () => Shell.Ui.ImmersiveLyrics.Value && s_live.Value is not null,
                    Embed.Comp(static () => new ForegroundView()) with { Enter = EnterTerminal, Exit = ExitTerminal });
        }

        /// <summary>The structure's front under the stage's context; it holds the stage's focus scope for as long as it is mounted.</summary>
        [CoreHost]
        sealed class ForegroundView : Component
        {
            SurfaceCore? _surface;

            public override Element Render()
            {
                // while the exit plays the surface may already be gone: keep the last
                if (s_live.Value is { } live) _surface = live;
                var surface = _surface!;
                UseLayoutEffect(() => surface.HoldFocus(Context.HostNode), DepKey.Empty);
                return Ctx.Provide(StageContext, surface.Bag, ViewSlots.View(ViewKeys.StageForeground, surface.Front));
            }
        }
    }
}
