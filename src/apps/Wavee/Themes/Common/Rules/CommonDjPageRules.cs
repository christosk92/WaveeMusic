// ── Themes/Common/Rules/CommonDjPageRules.cs — the DJ page's look record and its fixed geometry ─────────────────────────────────────
//
// The DJ page (Themes/Common/CommonDjPage.cs) is one layout in two voices: Fluent (WinUI, and Classic in its own tokens: a chip and a pill
// above the title, the accent "Let DJ pick" with its border beam, the lit Now playing card, cover tiles, a timeline) and Metro (Zune: the
// display title, a lower-case state line in the accent, round discs, flat columns, numbered rows, times). Each theme builds a
// `CommonDjLook` per tier in its own Rules (WinUiDjRules, ZuneDjRules, ClassicDjRules); this file holds the record, the node keys the
// inspector and the lint name, and the effects' fixed numbers, which are the concept's and the same in every theme.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Animation;
using FluentGpu.Render;

namespace Wavee.Themes.Common;

/// <summary>Which voice the DJ page speaks in (see the file header).</summary>
public enum DjVoice : byte { Fluent, Metro }

/// <summary>How the page's lower half is arranged: one column, This set beside Earlier (two), or now, next and earlier side by side (three).</summary>
public enum DjColumns : byte { One, Two, Three }

/// <summary>One theme's DJ page at one tier: its voice, its geometry and its type. Built per render in the theme's Rules.</summary>
public sealed record CommonDjLook
{
    public required DjVoice Voice { get; init; }
    /// <summary>The page's side inset and the air above the hero and below the last section.</summary>
    public required float Gutter { get; init; }
    public required float Top { get; init; }
    public required float Bottom { get; init; }
    /// <summary>The key the page title carries (the theme's lint guide reads its edge), "" for none.</summary>
    public string TitleKey { get; init; } = "";

    // ── the hero ──
    /// <summary>The orb's disc and the square slot it breathes in (its glow and rings reach past it). <see cref="OrbTrails"/>: the orb at the
    /// hero's end (Metro); else at its start. <see cref="HeroStacked"/>: the orb sits beside the title only, and the caption and the
    /// actions run the page's full width under them (Compact).</summary>
    public required float Orb { get; init; }
    public required float OrbSlot { get; init; }
    public bool OrbTrails { get; init; }
    public bool HeroStacked { get; init; }
    public required float HeroGap { get; init; }
    /// <summary>The state line's height; the gaps state line → title → caption → actions; the caption's reserved height and the characters
    /// it holds, three lines' worth, so the reserved fourth line stays air above the buttons (past them the words end on an ellipsis: a
    /// long narration never clips and never crowds "Let DJ pick"); the actions row's height.</summary>
    public required float StateHeight { get; init; }
    /// <summary>Fluent: the set's chip and the DJ's line beside the state pill (false at Compact: the pill alone).</summary>
    public bool StateChips { get; init; } = true;
    public required float TitleGap { get; init; }
    public required float CaptionGap { get; init; }
    public required float CaptionHeight { get; init; }
    public required int CaptionChars { get; init; }
    public required float ActionsGap { get; init; }
    public required float ActionsHeight { get; init; }
    /// <summary>The "Let DJ pick" button's width (0: it hugs its label; Fluent's is fixed, so its beam path is too) and corner.</summary>
    public required float PickWidth { get; init; }
    public required float PickCorner { get; init; }
    /// <summary>The display title stands above the hero on its own row (Metro); the orb then floats at the page's top end, over the title's
    /// row, <see cref="OrbTop"/> down and <see cref="OrbEnd"/> in from the page's end edge, and the hero's text keeps to <see cref="TextMaxWidth"/>.</summary>
    public bool TitleAbove { get; init; }
    public float OrbTop { get; init; }
    public float OrbEnd { get; init; }
    public float TextMaxWidth { get; init; }
    /// <summary>The display title's row (its line; the glyphs' tails may hang below it) and the air between it and the hero (Metro).</summary>
    public float TitleRow { get; init; }
    public float TitleBelow { get; init; }
    /// <summary>The air between This set's blocks (Now playing, Up next).</summary>
    public required float BlockGap { get; init; }

    // ── the lower half ──
    public required DjColumns Columns { get; init; }
    public required float LowerGap { get; init; }
    public required float ColumnGap { get; init; }
    /// <summary>The Earlier column's width (Two), or each column's (Three: now, next; Earlier takes the rest).</summary>
    public required float SideWidth { get; init; }
    public required float NowWidth { get; init; }
    public required float NextWidth { get; init; }
    /// <summary>A section's heading row height and the gap under it.</summary>
    public required float HeadingHeight { get; init; }
    public required float HeadingGap { get; init; }
    /// <summary>The Now playing block: its height, its cover, its inner padding, the progress rail's width and thickness, its corner.</summary>
    public required float NowHeight { get; init; }
    public required float NowArt { get; init; }
    public required float NowPad { get; init; }
    public required float RailWidth { get; init; }
    public required float RailThickness { get; init; }
    public required float CardCorner { get; init; }
    public required float ArtCorner { get; init; }
    /// <summary>Up next: cover tiles (Fluent wide) or rows (numbered in Metro); a tile's or row's size, its cover, the gap between them.</summary>
    public required bool NextTiles { get; init; }
    public required float NextItemWidth { get; init; }
    public required float NextItemHeight { get; init; }
    public required float NextArt { get; init; }
    public required float NextGap { get; init; }
    public required int NextCount { get; init; }
    /// <summary>Earlier in this set: an entry's height, the Now entry's height, the covers' size.</summary>
    public required float EarlierRow { get; init; }
    public required float EarlierNow { get; init; }
    public required float EarlierArt { get; init; }
    /// <summary>The aurora's height behind the hero, and the width its blobs and the sweep are laid out over (the page's at this tier).</summary>
    public required float AuroraHeight { get; init; }
    public required float AuroraWidth { get; init; }
    /// <summary>The blobs' strength at their centre (Fluent's 0x66 = 0.4; Metro's quieter wash, the Zune board's 0x33).</summary>
    public float AuroraAlpha { get; init; } = CommonDjPageRules.BlobAlpha;
    /// <summary>The lamp over Now playing (Fluent's): its width and its throw.</summary>
    public bool Lamp { get; init; }
    public float LampWidth { get; init; }
    public float LampThrow { get; init; }

    // ── type ──
    public required Func<string, TextEl> Title { get; init; }
    public required Func<string, TextEl> Caption { get; init; }
    public required Func<string, TextEl> Heading { get; init; }
    public required Func<string, TextEl> Label { get; init; }
    public required Func<string, TextEl> Body { get; init; }
    public required Func<string, TextEl> Small { get; init; }
    public required Func<string, TextEl> SongTitle { get; init; }
    public required Func<string, TextEl> NowTitle { get; init; }
    public required Func<string, TextEl> Numeral { get; init; }
    public required Func<string, TextEl> MessageTitle { get; init; }
}

/// <summary>The DJ page's node keys and the effects' fixed numbers (the concept's, the same in every theme).</summary>
public static class CommonDjPageRules
{
    public const string PageKey = "dj.page", ScrollKey = "dj.scroll", HeroKey = "dj.hero", OrbKey = "dj.orb", StateKey = "dj.state",
        CaptionKey = "dj.caption", ActionsKey = "dj.actions", PickKey = "dj.pick", LowerKey = "dj.lower", SetKey = "dj.set", NowKey = "dj.now",
        NextKey = "dj.next", AfterKey = "dj.after", EarlierKey = "dj.earlier", AuroraKey = "dj.aurora", SweepKey = "dj.sweep",
        MessageKey = "dj.message", HeartKey = "dj.now.heart";

    // the orb (Effects board 1): the breath, the swell, the switch's contraction, the glow, the rings, the level's reach
    public const float BreathLow = 0.97f, BreathHigh = 1.03f, BreathMs = 6000f;
    public const float TalkScale = 1.06f, SwitchScale = 0.86f, StateMs = 1200f;
    public const float GlowSpan = 1.9f, GlowTalk = 1f, GlowSwitch = 0.8f, GlowRest = 0.55f;
    public const float LevelReach = 0.03f, GlowLevelFloor = 0.7f;
    public const float RippleNear = 1.12f, RippleFar = 1.3f, RippleMs = 4200f, RipplePeak = 0.34f, RingStroke = 1.5f;
    public const float VoiceRing = 1.08f, VoiceRingAlpha = 0.55f, VoiceMs = 800f;
    public const float HighlightAlpha = 0.5f, ShadeAlpha = 0.55f, InnerRing = 0.66f, InnerRingAlpha = 0.22f;
    public const float IdleAlpha = 0.45f, OfflineAlpha = 0.6f;
    /// <summary>The orb's halo (a soft light a fifth of its size round the disc) and the thin ring a little outside it.</summary>
    public const float HaloBlur = 0.2f, HaloAlpha = 0.35f, HaloRingAlpha = 0.45f;
    // the aurora (board 2): three blobs per set, their spans as fractions of the page, their loops; the set change's cross-fade
    public const float BlobAlpha = 0.4f, BlobLow = 0.55f, BlobHigh = 0.95f, SetFadeMs = 1600f;
    public static readonly float[] BlobX = [-0.05f, 0.19f, 0.48f], BlobY = [-0.26f, -0.09f, -0.35f], BlobW = [0.48f, 0.48f, 0.59f], BlobH = [1f, 0.91f, 0.96f];
    public static readonly float[] BlobMs = [9000f, 12000f, 15000f], BlobDelay = [0f, 1500f, 3000f];
    // the caption (board 3): each word resolves from a blur over 700 ms, paced over the clip; it settles to secondary text in 900 ms
    public const float WordBlur = 6f, WordMs = 700f, SettleMs = 900f, PaceShare = 0.92f;
    // the lamp (board 4): its line's glow and the cone's light, by state
    public const float LampPlaying = 1f, LampTalking = 0.55f, LampRest = 0.15f, LampLine = 2f, LampCone = 0.22f;
    // the beam (board 5): a dash a sixth of the way round, one lap in 6 s
    public const float BeamDash = 0.148f, BeamMs = 6000f, BeamAlpha = 0.7f, BeamStroke = 1.5f, BeamInset = 2f;
    // the switch (board 6): the sweep's crossing, the parts' dissolve, the Metro caption's pivot slide
    public const float SweepMs = 1600f, SweepTravel = 0.7f, SweepPeak = 0.16f, DissolveMs = 600f, DissolveBlur = 8f, PivotSlide = -48f, PartSlide = -24f;
    // the state line: the dot's pulse, the talking meter's bars
    public const float DotMs = 2400f, DotLow = 0.45f, DotSize = 8f, BarWidth = 2f, BarMs = 1100f, BarStagger = 180f, BarLow = 0.35f;
    public static readonly float[] BarHeights = [6f, 12f, 9f, 4f];
    /// <summary>Getting ready: the placeholders wait this long before they show (a fast start shows none).</summary>
    public const float ReadyDelayMs = 1000f, ReadyFadeMs = 300f;
    /// <summary>The reduced-motion state change: one short cross-fade.</summary>
    public const float ReducedMs = 200f;
    /// <summary>A timeline's dot and rule (Fluent).</summary>
    public const float TimelineDot = 11f, TimelineInset = 24f, TimelineRule = 1f;
    public const float PillHeight = 24f, PillRadius = 12f, ChipRadius = 4f, PillPadX = 10f, PillMinWidth = 104f;
    /// <summary>The DJ's published green (the talking pill's light, the beam, the timeline's Now), and white at an alpha (the orb's light,
    /// the sweep, a rail's track): the DJ's own colours, the same in every theme.</summary>
    public static ColorF Green(float alpha = 1f) => new(0x19 / 255f, 0xE6 / 255f, 0x8C / 255f, alpha);
    public static ColorF White(float alpha) => new(1f, 1f, 1f, alpha);
    public static ColorF Deep(float alpha) => new(0x0A / 255f, 0x59 / 255f, 0xB8 / 255f, alpha);
    /// <summary>The DJ's sparkle (the concept's "Let DJ pick" mark: a four-point star and a small one), in a 16 box; the lamp's cone is CommonDjFx.ConePath.</summary>
    public static readonly PathData Sparkle = PathDataParser.Parse(
        "M7 1.8l1.3 3.4 3.4 1.3-3.4 1.3L7 11.2 5.7 7.8 2.3 6.5l3.4-1.3zM12.2 9.6l.6 1.6 1.6.6-1.6.6-.6 1.6-.6-1.6-1.6-.6 1.6-.6z",
        PathContentEpoch.Mint(), FillRule.NonZero);
    public const float SparkleBox = 16f, LampGlow = 12f, LampGlowAlpha = 0.8f, ConeMid = 0.06f, OrbEdgeAlpha = 0.08f;
    /// <summary>The orb's light: the highlight at (50 %, 26 %) fading by 36 % of its reach, the deep blue rising from (50 %, 120 %) by 60 %
    /// (the concept's radial-gradient(circle …) stops, as fractions of the disc).</summary>
    public const float HighlightY = 0.26f, HighlightReach = 0.32f, DeepY = 1.2f, DeepReach = 0.78f, DeepAlpha = 0.9f;
    /// <summary>A tier crossing re-flows the page: its parts tween to their new places and sizes (never a snap); the hero's form change
    /// (side by side, stacked) is a declared cross-fade.</summary>
    public const float TierMs = 300f;
    public static readonly LayoutTransition TierMove = new(TransitionChannels.Position | TransitionChannels.Size,
        TransitionDynamics.Tween(TierMs, Easing.SmoothOut), SizeMode.Reveal);
    public static readonly EnterExit FormSwap = SwapFamilies.Declare("Common.Dj.FormSwap", new EnterExit(Opacity: 0f, Active: true));
    public const float PillTalk = 0.14f, PillSwitch = 0.1f, RailTrack = 0.18f, SweepEdge = 0.1f, TimelineRuleAlpha = 0.14f;
}
