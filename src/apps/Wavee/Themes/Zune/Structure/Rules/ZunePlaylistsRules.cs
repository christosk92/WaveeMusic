// ── Themes/Zune/Structure/Rules/ZunePlaylistsRules.cs — the numbers of the playlists pivot and the jump layer (concepts 1 and 4, 2026-11-29) ──
//
// Read off the concept canvas's boards C1-Pivot and C4-Jump (scratch/zuneplaylists): the views `Views\Band\ZuneBand.Playlists.cs` and
// `Views\Palette\ZunePlaylistJump.cs` draw with them; WVTH003 allows literals only here, in `Rules\**`.
//
//   THE WORD    "playlists", the last word of row 1 at every tier. It fades in or out while its slot eases open or shut from 0 (180 ms), so no other
//               word moves. Beside it, from Small up and only while the word is hovered or focused (owner, 2026-11-29), the jump layer's key as a quiet hint ("ctrl p", the search pill's "ctrl f" chip: 11 micro in a 1
//               DIP divider ring, padded 4 / 1), 8 after the word; under it the pins' 4-DIP playing dot while a playlist is the playing context.
//   ROW 2       lit, the playlists in the "lead with" order (pinned then recent, recent, my order), as many as the tier holds before the fade (9
//               at Standard, 14 at Huge; the run scrolls under the edge fade at every tier and never wraps), the lit one at the selected weight; then
//               "all N" (only when the row does not hold them all), "edit" (the tray) and the page's actions at the row's end.
//   THE TRAY    "edit" folds a tray down under the band (the band slot eases its height, so the page follows): the pinned playlists, then the recent
//               ones, each with its pin; the pivot's switch; the "lead with" pills. Rows 44 (the Compact target holds), covers 32.
//   THE LAYER   the palette's playlists scope over the whole window: a near-black veil at 90 %, "playlists · ctrl p" at the gutter, the field in
//               40-DIP display type, the names at 44 / 52 · 200 (the playing one in the accent, the match lit), the A-Z grid beside them (tiles
//               56 at Standard, 86 at Compact and Wide), the keys' legend at the foot. Wide lays the room out as columns: pinned, recent, A-Z.

using FluentGpu.Animation;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Zune;

/// <summary>The constants of Zune's playlists pivot and jump layer.</summary>
public static class ZunePlaylistsRules
{
    // ── keys ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The pivot word's id (its node is `zune-band-pivot:playlists`), its key hint, its playing dot, a playlist name in row 2
    /// (`zune-band-playlist:<uri>`), the "all" word, the "edit" word, the tray and its parts.</summary>
    public const string PivotId = "playlists", HintKey = "zune-band-playlists-hint", DotKey = "zune-band-playlists-dot",
        NameKeyPrefix = "zune-band-playlist:", AllKey = "zune-band-playlists-all", EditKey = "zune-band-playlists-edit",
        TrayKey = "zune-band-tray", TrayRowKeyPrefix = "zune-band-tray-row:", TrayPinKeyPrefix = "zune-band-tray-pin:",
        TraySwitchKey = "zune-band-tray-switch", TrayLeadKeyPrefix = "zune-band-tray-lead:", TrayDoneKey = "zune-band-tray-done",
        BandColumnKey = "zune-band-column";

    /// <summary>The jump layer's root, its field, a name row (`zune-jump-row:<index>`), a letter tile (`zune-jump-letter:<letter>`), its legend.</summary>
    public const string LayerKey = "zune-jump", LayerFieldKey = "zune-jump-field", LayerRowKeyPrefix = "zune-jump-row:",
        LayerLetterKeyPrefix = "zune-jump-letter:", LayerLegendKey = "zune-jump-legend", LayerListKey = "zune-jump-list",
        LayerTitleKey = "zune-jump-title", LayerGridKey = "zune-jump-grid", LayerCloseKey = "zune-jump-close";

    // ── the word ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The word's fade and its slot's ease (C1 "off": 180 ms, from 0).</summary>
    public const float WordMs = 180f;

    /// <summary>The word coming or going: it fades and opens (or closes) its width as a reflow, so the words before it never move. In the carousel
    /// (Compact) it carries no position channel: the carousel moves the words there.</summary>
    public static readonly LayoutTransition WordMotion = new(TransitionChannels.Position | TransitionChannels.Size | TransitionChannels.Opacity,
        TransitionDynamics.Tween(WordMs, Easing.SmoothOut),
        Enter: new EnterExit(Opacity: 0f, Active: true), Exit: new EnterExit(Opacity: 0f, Active: true),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Width);

    /// <inheritdoc cref="WordMotion"/>
    public static readonly LayoutTransition WordMotionInCarousel = WordMotion with { Channels = TransitionChannels.Size | TransitionChannels.Opacity };

    /// <summary>The key hint: 8 after the word, padded 4 / 1 in a 1-DIP ring (the search pill's "ctrl f" chip).</summary>
    public const float HintGap = 8f, HintRing = 1f;

    /// <inheritdoc cref="HintGap"/>
    public static readonly Edges4 HintPad = new(4f, 1f, 4f, 1f);

    /// <summary>The key hint's fade in and out as the word is hovered or focused (owner, 2026-11-29: "only show the keyboard accelerator on hover").</summary>
    public static MotionTokenDef HintFade => MotionTokenDef.Eased(HintFadeMs, Easing.SmoothOut, ReducedMotionPolicy.KeepFade);

    /// <inheritdoc cref="HintFade"/>
    public const float HintFadeMs = 120f;

    /// <summary>The key hint shows from Small up: Compact is the touch tier, where the house shows no key hints (the search pill's).</summary>
    public static bool HintShown(WidthTier window) => window != WidthTier.Compact;

    /// <summary>The playing dot under the word: 4 across, 2 above the row's foot (the pins' dot).</summary>
    public const float DotSize = 4f, DotFoot = 2f;

    // ── row 2 ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A name's hit rect reaches half the row's gap past each side (the tier's own view slop where it is wider), so a short name ("DJ") is a
    /// target as wide as the floor and two neighbours' rects meet without overlapping.</summary>
    public static float NameSlop(ZuneBandLayout rec) => MathF.Max(rec.ViewSlopX, rec.Row2Gap / 2f);

    /// <summary>How many playlists row 2 holds in window tier <paramref name="window"/> before "all" (C1: about 9 at Standard, 14 at Huge; Compact and
    /// Small scroll under the fade).</summary>
    public static int RowCap(WidthTier window) => window switch
    {
        WidthTier.Compact => 10,
        WidthTier.Small => 8,
        WidthTier.Standard => 9,
        _ => 14,
    };

    /// <summary>Row 2's end on the pivot ("all", "edit" and the page's actions): a swap slot whose layer is keyed by the actions' ids.</summary>
    public const string TailKey = "zune-band-playlists-tail";

    // ── the tray ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The tray: 12 above and under its rows; a caption row 24; a playlist row 44 (the Compact target) with its 32 cover 12 from the name;
    /// the rule between the lists and the switch, 14 clear on each side; the switch and pill rows 44; a pill 32 tall (40 at Compact), padded 12.</summary>
    public const float TrayPadY = 12f, TrayCaptionH = 24f, TrayRowH = 44f, TrayCover = 32f, TrayCoverGap = 12f, TrayRuleGap = 14f,
        TraySwitchH = 44f, PillH = 32f, PillHCompact = 40f, PillGap = 8f, PinGlyph = 16f, PinHit = 40f;

    /// <inheritdoc cref="TrayPadY"/>
    public static readonly Edges4 PillPad = new(12f, 0f, 12f, 0f);

    /// <summary>How many recent (unpinned) playlists the tray lists under the pinned ones.</summary>
    public const int TrayRecent = 5;

    /// <summary>The tray's widest at Standard and up (it stands at the band's x, the rows' width capped so the pins column reads).</summary>
    public const float TrayMaxW = 640f;

    /// <summary>The tray's cover decode size.</summary>
    public const int TrayCoverPx = 64;

    // ── the jump layer ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The veil's opacity over the page (C4: 86 to 90 %).</summary>
    public const float VeilAlpha = 0.92f;

    /// <summary>The layer's top inset (the label sits at 44 on the board), and the gaps under the label and the field.</summary>
    public const float LayerTop = 40f, LabelGap = 8f, FieldGap = 24f;

    /// <summary>The field: 40 display type in a 52 row (C4 "find a playlist"), the caret the accent.</summary>
    public const float FieldSize = 40f, FieldH = 56f;

    /// <summary>A name: 44 / 52 at the panorama's light weight, in a 62 row, the meta 18 after it (C4).</summary>
    public const float NameSize = 44f, NameLine = 52f, RowH = 62f, MetaGap = 18f;

    /// <summary>The list's foot fade (the board's 78 % mask), and how many of the first names rise in as the layer opens.</summary>
    public const float ListFade = 120f;

    /// <inheritdoc cref="ListFade"/>
    public const int RiseRows = 10;

    /// <summary>The names' light weight.</summary>
    public const ushort NameWeight = 200;

    /// <summary>The column a name row may take (C4 Standard: 900; Wide: 760 a column) and the gap before the next column.</summary>
    public const float ListMaxW = 900f, WideColumnW = 760f, ColumnGap = 96f;

    /// <summary>The section heads of the Wide room ("pinned", "recent", "a-z"): 34 / 44 · 300, 12 over their first row.</summary>
    public const float HeadSize = 34f, HeadLine = 44f, HeadGap = 12f;

    /// <summary>The letter grid: tiles 56 (Standard, 6 across, 6 apart) or 86 (Compact 4 across and Wide 5 across, 8 apart); the letter at the tile's
    /// foot-left, 26 / 40 light, padded 7 / 10.</summary>
    public const float TileSmall = 56f, TileLarge = 86f, TileGapSmall = 6f, TileGapLarge = 8f, LetterSmall = 26f, LetterLarge = 40f,
        LetterLineSmall = 30f, LetterLineLarge = 44f;

    /// <summary>The head's words ("a-z", "close") stand 24 apart.</summary>
    public const float HeadWordGap = 24f;

    /// <summary>The grid's columns at each size.</summary>
    public const int GridColsStandard = 6, GridColsCompact = 4, GridColsWide = 5;

    /// <summary>The letter's inset in its tile, small and large.</summary>
    public static readonly Edges4 LetterPadSmall = new(7f, 0f, 0f, 4f), LetterPadLarge = new(10f, 0f, 0f, 6f);

    /// <summary>The grid's distance from the list (Standard), and the legend's foot inset.</summary>
    public const float GridGap = 52f, LegendFoot = 24f, LegendGap = 22f;

    /// <summary>The letters the grid lays out: '#', then a to z.</summary>
    public const string Letters = "#abcdefghijklmnopqrstuvwxyz";

    /// <summary>The layer's entrance: the names rise 24 into place one after another (C4 "100 ms": a WP turnstile-like stagger).</summary>
    public const float RiseDy = 24f, RiseMs = 220f, RiseStepMs = 24f, RiseCapMs = 160f;

    /// <summary>The names' rise (an entrance per row).</summary>
    public static EnterExit RiseOf(int index) => new(Dy: RiseDy, Opacity: 0f, Active: true, DelayMs: MathF.Min(RiseCapMs, index * RiseStepMs));

    /// <summary>The rise's clock.</summary>
    public static MotionTokenDef RiseMotion => MotionTokenDef.Eased(RiseMs, Easing.SmoothOut, ReducedMotionPolicy.KeepFade);
}
