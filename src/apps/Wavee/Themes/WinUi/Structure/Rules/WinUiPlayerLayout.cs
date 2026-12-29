// ── Themes/WinUi/Structure/Rules/WinUiPlayerLayout.cs — the look numbers of WinUI's player family (P6 W4a) ──────────────────────────
//
// The player family's views (`Views\Player\*`, `Views\Panel\*`, `Views\Queue\*`) read their numbers here (WVTH003 allows literals only in
// `Rules\**`). What a level of the bar carries and where it starts is `Tiers.Player.cs`; this file is the look of the parts:
//
//   WinUiPlayerLayout     the bar (Shell-Player): the row's inset, the identity block, the 40 x 32 transport buttons and the 36 accent play
//                         circle, the 40 x 40 tools and their latched plate, the labelled device button, the video split, the Mini bar's
//                         door; the motion (a level crossing FLIPs the structural nodes, a control enters or leaves with a fade, a face lights
//                         by opacity); the ⋯ menu's order
//   WinUiTransportLayout  the seek rail (the 4-px rail, the 18 thumb with its 12 dot, a 24 hit box), the chapter ticks and tip, the scrub
//                         readout and the 40 time slots
//
// Literal numbers are allowed in this file (WVTH003 exempts `Rules\**`).

using FluentGpu.Animation;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>The constants of WinUI's play bar (Shell-Player).</summary>
public static class WinUiPlayerLayout
{
    // ── node keys (the mounted tests and `find` read them; no key names a level) ─────────────────────────────────────

    /// <summary>The bar inside its slot, its row, the identity, the centre (transport over seek), the transport row, the seek row, the play
    /// circle, the tools, the Mini bar's door and its progress edge.</summary>
    public const string BarKey = "winui-bar", RowKey = "winui-bar-row", LeftKey = "winui-bar-left", CentreKey = "winui-bar-centre",
        TransportKey = "winui-bar-transport", SeekRowKey = "winui-bar-seek-row", PlayKey = "winui-bar-play", RightKey = "winui-bar-right",
        DoorKey = "winui-bar-door", EdgeKey = "winui-bar-edge";

    /// <summary>The tools' keys (a stable key per control: a level change fades it in or out in place).</summary>
    public const string LyricsKey = "winui-bar-lyrics", QueueKey = "winui-bar-queue", DevicesKey = "winui-bar-devices", VolumeKey = "winui-bar-volume",
        VolumeSliderKey = "winui-bar-volume-slider", VideoKey = "winui-bar-video", ExpandKey = "winui-bar-expand", MiniKey = "winui-bar-mini", MoreKey = "winui-bar-more",
        LikeKey = "winui-bar-like", ShuffleKey = "winui-bar-shuffle", RepeatKey = "winui-bar-repeat", PrevKey = "winui-bar-prev",
        NextKey = "winui-bar-next", SpeedKey = "winui-bar-speed";

    // ── the bar ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The row's inset (the board's 0 16) and the Mini bar's (0 8 0 12).</summary>
    public static readonly Edges4 RowPadding = new(16f, 0f, 16f, 0f), MiniPadding = new(12f, 0f, 8f, 0f);

    /// <summary>The bar's top divider (1 px, the divider stroke).</summary>
    public const float DividerH = 1f;

    /// <summary>The identity block: 12 between the cover, the text and the heart; the cover's corner (4).</summary>
    public const float IdGap = 12f, ArtCorner = 4f;

    /// <summary>The title (Body Strong 14/20) and the artists (Caption 12/16, the secondary ink); the "playing on" line (12/16).</summary>
    public const float TitleSize = 14f, TitleLine = 20f, SubSize = 12f, SubLine = 16f;

    /// <summary>The title's weight and the lines' under it.</summary>
    public const ushort TitleWeight = 600, SubWeight = 400;

    /// <summary>The "playing on" line's device glyph and its gap.</summary>
    public const float RemoteGlyph = 12f, RemoteGap = 4f;

    /// <summary>AI DJ: the segment line ("DJ · Vibes", the "playing on" line's look and place) and "Let DJ pick", a subtle labelled button at the
    /// identity's end (the transport's 32 height, its glyph in the DJ's icon colour, the label in the title's ink at the line size), keyed so it
    /// fades in and out in place.</summary>
    public const string DjLineKey = "winui-bar-dj-line", DjPickKey = "winui-bar-dj-pick";
    /// <summary>The DJ mark's disc in the transport's "Let DJ pick" button (the official client's round DJ button).</summary>
    public const float DjMark = 24f;

    /// <summary>The app's marquee setting on: an overflowing title and credits line pass now and then (the engine control's behaviour: the
    /// start at rest, two passes after a track change, a pass on hover, one line moving at a time). WinUI picks the pace (DIP per second) and
    /// the cut edge's fade.</summary>
    public const float MarqueeSpeed = 30f, MarqueeFade = 12f;

    /// <summary>The separator between two credited names.</summary>
    public const string CreditSeparator = ", ";

    /// <summary>The Lossless mark's separator from the names ("Artist · Lossless"): the line's own type in its secondary ink, the word after it in
    /// the accent text ink at the line's weight (<see cref="SubWeight"/>), so only its ink sets it apart (Classic's mark, in WinUI's Caption).</summary>
    public const string LosslessSeparator = " · ";

    /// <summary>The narrowest cut a later name is given in a credits line (an ellipsis and a letter); less room ends the line at the last
    /// whole name. The slot width's grid (DIP): a sub-DIP wobble re-lays nothing.</summary>
    public const float CreditMinCut = 16f, CreditSlotQuantum = 1f;

    /// <summary>How a credits line of names (their natural widths, <paramref name="names"/>), joined by a separator
    /// <paramref name="separator"/> wide, lies in a slot <paramref name="slot"/> wide: the names shown whole, then the width the next one is
    /// cut to (its ellipsis; 0: none is cut). The line gives way from its end, in one ellipsis, as a single text run would; the first name is
    /// always shown, cut to the slot.</summary>
    public static (int Whole, float Cut) CreditsFit(ReadOnlySpan<float> names, float separator, float slot)
    {
        float used = 0f;
        for (int i = 0; i < names.Length; i++)
        {
            float lead = i == 0 ? 0f : separator;
            if (used + lead + names[i] <= slot + 0.5f) { used += lead + names[i]; continue; }
            float rest = slot - used - lead;
            return i == 0 ? (0, MathF.Max(0f, slot)) : (i, rest >= CreditMinCut ? rest : 0f);
        }
        return (names.Length, 0f);
    }

    /// <summary>The video badge on the cover (16, the film glyph 10, 2 in from the corner, black at 60 %).</summary>
    public const float FilmBadge = 16f, FilmGlyph = 10f, FilmInset = 2f, FilmCorner = 3f;

    public static readonly ColorF FilmFill = ColorF.FromRgba(0, 0, 0, 0x99), FilmInk = ColorF.FromRgba(255, 255, 255, 255);

    /// <summary>The centre: the transport row (36, buttons 8 apart) over the seek row (24, 8 between the times and the rail).</summary>
    public const float TransportRowH = 36f, TransportGap = 8f, SeekRowH = 24f, SeekGap = 8f;

    /// <summary>The centred column (Medium up): its floor (Compact's 300: the transport and a usable rail) and its share of the row's spare room
    /// against each side column's 1, so the room fills the centre toward the level's column before the sides grow.</summary>
    public const float CentreMinW = 300f, CentreFill = 64f;

    /// <summary>A transport button (40 x 32), a tool (40 x 40), a glyph (16), the ±10 s glyph (18), the button's corner (4).</summary>
    public const float TransportW = 40f, TransportH = 32f, ToolBox = 40f, Glyph = 16f, StepGlyph = 18f, ButtonCorner = 4f;

    /// <summary>The play circle (36, the accent, a 16 glyph in the accent's contrast ink).</summary>
    public const float Play = 36f, PlayGlyph = 16f;

    /// <summary>Segoe Fluent Icons' solid play and pause (the circle is filled, so its glyph is a filled shape too).</summary>
    public const string PlaySolid = "", PauseSolid = "";

    /// <summary>The play triangle's optical nudge (a twelfth of the glyph).</summary>
    public const float PlayNudgeDivisor = 12f;

    /// <summary>The ±10 s steps skip this far; their curved arrows (back, forward) with the digits under the arc (7, 6 below the centre).</summary>
    public const int SeekStepMs = 10_000;

    public const string StepBackGlyph = "", StepForwardGlyph = "", StepDigits = "10";

    /// <summary>The step's digits: at the type floor (11; the 7 they were failed `type.floor`), inside a larger arc (<see cref="StepArcGlyph"/>) whose
    /// bowl holds them, nudged under its centre by <see cref="StepDigitsPadding"/>.</summary>
    public const float StepDigitsSize = 11f, StepArcGlyph = 26f;

    public static readonly Edges4 StepDigitsPadding = new(0f, 1f, 0f, 0f);

    /// <summary>The steps' arc: Segoe Fluent's open circle with its arrowhead (Refresh, U+E72C) holds the digits in its bowl; back is the same arc
    /// mirrored. (The curved Undo / Redo arrows cut through the digits once they are legible.)</summary>
    public const string StepArcGlyph2 = "";

    /// <summary>The tools' glyphs as the board draws them (Segoe Fluent Icons: quote U+E9B2, music queue U+E90B, devices U+E975, full screen
    /// brackets U+E9A6).</summary>
    public static readonly string LyricsGlyph = ((char)0xE9B2).ToString(), QueueGlyph = ((char)0xE90B).ToString(),
        DevicesGlyph = ((char)0xE975).ToString(), ExpandGlyph = ((char)0xE740).ToString();   // the app's full screen: the regular glyph (the framed screen is the video's)

    /// <summary>The tools' gap (the board's 4).</summary>
    public const float ToolGap = 4f;

    /// <summary>The labelled device button (Huge): 32 tall, 10 in, 8 between the glyph and the name (Body 14).</summary>
    public const float DeviceH = 32f, DevicePadX = 10f, DeviceGap = 8f, DeviceText = 14f;

    /// <summary>The episode speed button (40 x 32, Caption Strong 12).</summary>
    public const float SpeedW = 40f, SpeedH = 32f, SpeedText = 12f;

    public const ushort SpeedWeight = 600;

    /// <summary>The speed presets the speed menu offers.</summary>
    public static readonly float[] SpeedPresets = [0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f];

    /// <summary>The video split (32 tall, the subtle fill in the control stroke; the switch 36 x 30, a 1-px divider 6 in, the chevron 24 x 30
    /// with a 12 glyph).</summary>
    public const float SplitH = 32f, SplitMainW = 36f, SplitInnerH = 30f, SplitDividerInset = 6f, SplitChevronW = 24f, SplitChevronGlyph = 12f;

    /// <summary>The inline volume slider's hit box (the slider's own ring height) and 4 of air before it.</summary>
    public const float VolumeThickness = 24f, VolumeLead = 4f;

    /// <summary>The volume flyout's slider (Compact and Medium: "volume stays a button with a flyout slider").</summary>
    public const float VolumeFlyoutW = 160f;

    public static readonly Edges4 VolumeFlyoutPadding = new(16f, 8f, 16f, 8f);

    /// <summary>The Mini bar: 4 between its parts, the door 56 tall with 12 inside and 8 before the heart.</summary>
    public const float MiniGap = 4f, DoorH = 56f, DoorPadRight = 8f;

    // ── the ⋯ menu ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The ⋯ rows' order (W-Shell-Compact 4: the transport, the panes and devices, the volume, full screen), the core's rows sorted by
    /// it; a separator falls between groups.</summary>
    public static int MenuRank(OverflowCommand command) => command switch
    {
        OverflowCommand.Previous => 0,
        OverflowCommand.Next => 1,
        OverflowCommand.Shuffle => 2,
        OverflowCommand.Repeat => 3,
        OverflowCommand.Lyrics => 10,
        OverflowCommand.Queue => 11,
        OverflowCommand.NowPlaying => 12,
        OverflowCommand.Video => 20,
        OverflowCommand.Mute => 21,
        _ => 30,   // FullScreen
    };

    /// <summary>The rank of the Devices row the Mini bar adds (in the panes' group, after them).</summary>
    public const int DevicesRank = 13;

    /// <summary>The group a rank belongs to (a separator between groups).</summary>
    public static int MenuGroup(int rank) => rank / 10;

    /// <summary>The Full screen row's accelerator hint.</summary>
    public const string FullScreenAccelerator = "F11";

    // ── motion ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A level crossing: every structural node FLIPs to its new rect over 167 ms (W-Tiers: "the change between them animates over
    /// 167 ms").</summary>
    public static readonly LayoutTransition MoveMotion = new(
        TransitionChannels.Bounds, TransitionDynamics.Tween(Design.Motion.Fast, Easing.FluentPopOpen), SizeMode.Reveal);

    /// <summary>The seek row coming or going with the Mini bar (the 641 crossing): it moves like a structural node and fades in or out in place, and
    /// the transport above it glides to the bar's middle.</summary>
    public static readonly LayoutTransition SeekRowMotion = MoveMotion with
    {
        Channels = TransitionChannels.Bounds | TransitionChannels.Opacity,
        Enter = new EnterExit(Opacity: 0f, Active: true), Exit = new EnterExit(Opacity: 0f, Active: true),
    };

    /// <summary>The Mini bar's progress edge coming or going with the form: a fade in place.</summary>
    public static readonly EnterExit EdgeFade = new(Opacity: 0f, Active: true);

    /// <summary>The edge's fade timing (the shared ~160 ms fade).</summary>
    public static MotionTokenDef EdgeFadeMotion => MotionTok.ControlFast;

    /// <summary>A control entering or leaving on a crossing ("player controls fade out and in during a tier change"): fade + size, the
    /// neighbours slide over.</summary>
    public static readonly LayoutTransition ItemMotion = new(
        TransitionChannels.Bounds | TransitionChannels.Opacity,
        TransitionDynamics.Tween(Design.Motion.Fast, Easing.SmoothOut),
        SizeMode.Reflow,
        Enter: new EnterExit(Opacity: 0f, Active: true),
        Exit: new EnterExit(Opacity: 0f, Active: true),
        ExitDynamics: TransitionDynamics.Tween(Design.Motion.Fast, Easing.SmoothOut));

    /// <summary>The Mini bar's second line swapping between the artists and "Playing on" (the output moves to or from another device): the two
    /// lines share one slot of one height, so the line leaving fades out where it stands while the other fades in over it; nothing moves.</summary>
    public static readonly EnterExit LineSwap = SwapFamilies.Declare("WinUi.Player.LineSwap", new(Opacity: 0f, Active: true));

    /// <summary>The line swap's timing (the shared ~160 ms cross-fade).</summary>
    public static MotionTokenDef LineSwapMotion => MotionTok.ControlFast;

    /// <summary>A reserved control lights or dims: opacity only, so nothing around it moves.</summary>
    public static readonly LayoutTransition FaceMotion = new(
        TransitionChannels.Opacity, TransitionDynamics.Tween(Design.Motion.Standard, Easing.SmoothOut), SizeMode.Auto);

    /// <summary>The identity's text cross-fades when the face swaps to another playable.</summary>
    public static readonly MotionTokenDef FaceSwap =
        MotionTokenDef.Eased(Design.Motion.Standard, Easing.FluentDecelerate, ReducedMotionPolicy.KeepFade);
}

/// <summary>The constants of WinUI's seek rail, chapter ticks, readout and time labels (the bar's, the sheet's, the stage's).</summary>
public static class WinUiTransportLayout
{
    // ── the seek rail (Shell-Player) ──

    /// <summary>The rail's hit box (the seek row's 24).</summary>
    public const float SeekHitHeight = 24f;

    /// <summary>The rail (4, r2), the thumb (18) and its accent dot (12; 14 on hover, 10 pressed: WinUI's Slider steps).</summary>
    public const float SeekTrack = 4f, SeekRingDiameter = 18f, SeekDot = 12f, SeekDotHover = 14f / 12f, SeekDotPress = 10f / 12f;

    /// <summary>The Mini bar's progress edge (2 px).</summary>
    public const float MiniProgressH = 2f;

    /// <summary>The Mini bar's progress edge seeks: its hit band runs this far down from the bar's top edge (the bar clips it above), over the
    /// door's and the buttons' top few DIP, and while the pointer is on it the line is the rail's 4 (<see cref="SeekTrack"/>), the strong rail
    /// behind it, eased in and out.</summary>
    public const float MiniScrubBand = 12f;

    /// <summary>The DVR rail's live-edge mark.</summary>
    public const float LiveEdgeWidth = 2f;

    /// <summary>The live line (nothing to rewind): its stroke and its corner.</summary>
    public const float LiveLineThickness = 2f, LiveLineCorner = 1f;

    /// <summary>The live line's breath (0.55 ↔ 1 over 3 s) and the finite flat track that replaces the loop in place.</summary>
    public static readonly Keyframe[] LiveLineBreathe = [new(0f, 0.55f), new(0.5f, 1f), new(1f, 0.55f)];

    /// <summary>The flat track.</summary>
    public static readonly Keyframe[] LiveLineFlat = [new(0f, 1f), new(1f, 1f)];

    /// <summary>One breath; the flat track's length.</summary>
    public const float LiveLineBreatheMs = 3000f, LiveLineFlatMs = 1f;

    // ── the chapter ticks and their tip ──

    /// <summary>A chapter tick (and the tip's invisible anchor).</summary>
    public const float ChapterTickHeight = 8f;

    /// <summary>The tip's column.</summary>
    public const float ChapterTipGap = 2f, ChapterTipWidth = 260f, ChapterTipMaxWidth = 320f;

    /// <summary>The tip's padding (the ToolTip's 9 6 9 8).</summary>
    public static readonly Edges4 ChapterTipPadding = new(9f, 6f, 9f, 8f);

    /// <summary>The tip's lines: the time and the range (12), the title (14).</summary>
    public const float ChapterTipTimeSize = 12f, ChapterTipTitleSize = 14f;

    /// <summary>The tip's emphasis weight.</summary>
    public const int ChapterTipWeight = 600;

    /// <summary>The title's line cap.</summary>
    public const int ChapterTipTitleLines = 2;

    // ── the scrub readout (the Slider's thumb tip) ──

    public static readonly Edges4 ReadoutPadding = new(8f, 5f, 8f, 7f);

    public const float ReadoutSize = 14f;

    // ── the seek preview (the picture under the pointer) ──

    /// <summary>The picture's width; its height follows the video's aspect.</summary>
    public const float PreviewWidth = 232f;

    /// <summary>The card around the picture: 4 on the picture's three sides, so its 4 corners sit concentric inside the card's 8, and the
    /// caption's foot.</summary>
    public static readonly Edges4 PreviewPadding = new(4f, 4f, 4f, 7f);

    /// <summary>The picture to its caption, and the time to the chapter beside it.</summary>
    public const float PreviewGap = 5f, PreviewCaptionGap = 6f;

    /// <summary>The caption: the time (14, semibold: the readout's size) and the chapter (12).</summary>
    public const float PreviewTimeSize = 14f, PreviewLabelSize = 12f;

    public const int PreviewTimeWeight = 600;

    /// <summary>The air the tip keeps: 14 above the rail's line it points at (clear of the thumb and of the transport card's edge), and the
    /// page gutter (16) to either side, so a tip the window clamps stops on the gutter and not on the glass.</summary>
    public static readonly Edges4 PreviewLift = new(16f, 0f, 16f, 14f);

    /// <summary>The same on the PLAYER BAR, where the transport buttons sit over the rail: the tip rises above the whole bar (the bar's
    /// top edge is 50 above the tip's anchor, and 4 of air), so play, skip and shuffle stay in view and in reach while the pointer is on
    /// the rail.</summary>
    public static readonly Edges4 PreviewLiftBar = new(16f, 0f, 16f, 54f);

    // ── the lyric tip: close to the rail, with a pointer ──

    /// <summary>The lyric tip keeps to the rail: 2 between the pointer's point and the tip's anchor (the point rests just over the thumb), and 16 of air to either side,
    /// so a card the window clamps stops short of the glass.</summary>
    public const float LyricTipGap = 2f;

    public static readonly Edges4 LyricTipSides = new(16f, 0f, 16f, 0f);

    /// <summary>The pointer: a 16-wide, 8-tall wedge on the card's foot that stays on the POINTER (the teaching tip's beak: a square of side
    /// 16 / sqrt 2 turned 45 degrees, its lower half showing), drawn in a 16 x 16 slot whose centre sits on the card's bottom edge. The band
    /// it shows through is the wedge's 8 plus 1 over the card's edge, so the edge does not strike through the wedge's base; the slot is
    /// raised 7 into it.</summary>
    public const float LyricBeakLong = 16f, LyricBeakShort = 8f, LyricBeakHalf = 8f, LyricBeakBand = 9f, LyricBeakRise = -7f;

    public const float LyricBeakFill = 11.3137f, LyricBeakFillInset = 2.3431f, LyricBeakTurn = 45f;

    public const int LyricBeakPoints = 3;

    public static readonly Point2 LyricBeakP0 = new(0f, 8f), LyricBeakP1 = new(8f, 16f), LyricBeakP2 = new(16f, 8f);

    /// <summary>How close to either end of the tip the pointer's centre may come: the side air (16), the card's corner (4) and half the pointer (8).</summary>
    public const float LyricBeakKeepClear = 28f;

    /// <summary>The card arrives from 6 below and 3 % small while the host's tip fade runs: it rises out of the rail it belongs to.</summary>
    public static readonly EnterExit PreviewEnter = new(Dy: 6f, Sx: 0.97f, Sy: 0.97f, Active: true);

    // ── the time labels ──

    /// <summary>The time slot (Shell-Player: 40, the digits centred).</summary>
    public const float TimeSlotWidth = 40f;

    /// <summary>The remaining slot's height at Compact (a toggle: the touch floor).</summary>
    public const float TouchSlotH = 40f;

    /// <summary>The remaining slot's height elsewhere (a toggle: the 32 hit floor; it overflows the 24 seek row evenly).</summary>
    public const float ToggleSlotH = 32f;

    /// <summary>The live slot, the GO LIVE text button, the live type, the red dot and the LIVE badge.</summary>
    public const float LiveSlotWidth = 104f, GoLiveMinWidth = 44f, GoLiveHeight = 20f, LiveTextSize = 9f, LiveTextLineHeight = 12f,
        LiveDotSize = 6f, LiveDotCorner = 3f, LiveBadgeHeight = 14f, LiveBadgeCorner = 2f;

    public const int LiveTextWeight = 600;
}

/// <summary>The strip over a video (the on-media transport; no WinUI board draws it: Classic's numbers).</summary>
internal static class WinUiOnMediaLayout
{
    /// <summary>A transport glyph button: its box, glyph and the hover and press plates.</summary>
    public const float GlyphBox = 36f, GlyphSize = 16f, GlyphHoverAlpha = 0.14f, GlyphPressedAlpha = 0.22f;

    /// <summary>The play disc: its box, glyph and its three plates.</summary>
    public const float PlayBox = 44f, PlayGlyph = 18f, PlayAlpha = 0.18f, PlayHoverAlpha = 0.28f, PlayPressedAlpha = 0.36f;

    /// <summary>The volume popup: a slider card over the video hole.</summary>
    public const float VolumePopupW = 52f, VolumePopupH = 168f, VolumeSliderLength = 124f, VolumeSliderThickness = 32f;

    public static readonly Edges4 VolumePopupPadding = new(10f, 14f, 10f, 14f);
}
