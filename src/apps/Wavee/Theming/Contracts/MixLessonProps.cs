// ── Theming/Contracts/MixLessonProps.cs — the Learn Mix dialog and the tempo and key sheet (#48 Mix, owner 2026-11-28) ─────────────
//
// "Learn Mix" (Entities/Mix.Lesson.cs) is a dialog over whatever is on screen: a head (its title, the progress bar that jumps to any
// chapter, close), a STAGE where the mix lives (one waveform plane, the take-apart's five part planes, the five layer planes) and the
// chapter's panel (the songs, the overlap, the presets), and a foot (the chapter's words, the comparison, Play, the one primary action).
// The core hands every word, value and verb; each theme draws it in its own voice (Themes/Common/CommonMixLesson.cs and its look).
//
// THE PICTURE is data: the waveform's columns and the take-apart's bands are levels (0..1); a layer's lane is ART in the concept's
// 1000 × 100 box (polylines, blocks, rings, its handle and its target). Hues are data hues (ARGB), painted through the theme's data-hue ink;
// 0 is the quiet ink of a layer that is off.
//
// The tempo and key sheet (ViewKeys.MixTempoKeySheet) explains BPM and key with pictures; it opens from the lesson's songs and from the
// Edit transition's song facts.

using System.Collections.Immutable;

namespace Wavee.Theming.Contracts;

// ── the picture ───────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>One polyline of a lane in its 1000 × 100 box (x, y pairs), its hue, its width (DIP), its dash (0: solid), its opacity;
/// <see cref="Area"/>: the polyline closed down to the lane's floor and filled; <see cref="Ghost"/>: the target's dashed ghost.</summary>
public sealed record MixArtPath(float[] Points, uint Hue, float Width, float Dash, float Opacity, bool Area = false, bool Ghost = false);

/// <summary>A filled block of a lane (left, top, width, height in percent of the lane).</summary>
public readonly record struct MixArtBlock(float L, float T, float W, float H, uint Hue, float Opacity);

/// <summary>A ring of a lane: its centre's left in percent (on the lane's middle), its size (DIP), its opacity.</summary>
public readonly record struct MixArtRing(float L, float Size, float Opacity);

/// <summary>A layer's lane: its paths, blocks and rings, its handle's and its target's place (percent of the lane), and whether the
/// handle drags along the value (vertical) or along time; <see cref="Inverted"/>: a larger value moves the handle left (or up).</summary>
public sealed record MixLessonArt(ImmutableArray<MixArtPath> Paths, ImmutableArray<MixArtBlock> Blocks, ImmutableArray<MixArtRing> Rings,
    float Hx, float Hy, float Tx, float Ty, bool Vertical, bool Inverted);

/// <summary>The mix's waveform, one bar per column (heights as a share of the area, centred): each song's whole sound and its lows (Sunrise's
/// lows in its hue and, where both basses pile up, in the clash hue), the echo.</summary>
public sealed record MixLessonWave(float[] OuterA, float[] CoreA, float[] OuterB, float[] CoreB, float[] ClashB, float[] Echo);

/// <summary>Where a layer plane is: a row of the take-apart's flat stack, the step's focused lane, the deck of layers still to come, merged
/// into the mix (done), or gone (the take-apart's split; the chapters after the build).</summary>
public enum MixLessonPlaneRole : byte { Row, Focus, Deck, Merged, Hidden }

/// <summary>One layer's plane.</summary>
/// <param name="On">The layer plays (its badge filled in its hue).</param>
/// <param name="Tag">"Up next", "Off", "Off, for comparison" or "".</param>
/// <param name="Art">The lane (the focused plane only).</param>
/// <param name="Hit">The handle sits on the target ("Locked in").</param>
/// <param name="Nudge">The handle was never dragged: it nudges along its axis every few seconds.</param>
/// <param name="Drag">A press or a move in the lane at (x, y), each 0..1 of the lane.</param>
/// <param name="Step">A key on the handle: −1 or +1 snap step toward the target.</param>
public sealed record MixLessonPlane(string Key, int Number, string Name, uint Hue, MixLessonPlaneRole Role, int DeckIndex, bool On, string Tag,
    string Readout, MixLessonArt? Art, bool Hit, bool Held, bool Nudge, string TipText, Action<float, float>? Drag, Action? Release, Action<int>? Step);

/// <summary>One part of the mix (the take-apart): its name ("Night Drive · lows"), its hue, its note ("silent without its layer"), its level
/// over the view.</summary>
public sealed record MixLessonBand(string Key, string Name, uint Hue, string Note, float[] Levels);

/// <summary>A layer's chip in the mix's head: lit (in the mix), current (the step's layer).</summary>
public readonly record struct MixLessonChip(string Name, uint Hue, bool Lit, bool Current);

/// <summary>A bar mark of the ruler: its place across the view (0..1) and its label ("bar 4", "5", …).</summary>
public readonly record struct MixLessonRulerMark(float At, string Label);

/// <summary>The mix's plane: its title and line, the layer chips, the waveform (its version changes with it), the overlap's wash and the
/// hard cut (places 0..1 across the view), the ruler, the playhead (ms on the view's timeline; NaN: nothing plays, bound).</summary>
public sealed record MixLessonMixPlane(string Label, string Sub, ImmutableArray<MixLessonChip> Chips, MixLessonWave Wave, int WaveVersion,
    float WashFrom, float WashTo, float CutAt, bool ShowCut, string CutLabel, ImmutableArray<MixLessonRulerMark> Ruler, bool Done,
    FluentGpu.Signals.FloatSignal Playhead, float ViewFromMs, float ViewToMs);

/// <summary>A progress segment: its label, its hue (a layer's, or 0: the accent), passed or current, the jump.</summary>
public sealed record MixLessonSegment(string Key, string Label, uint Hue, bool Passed, bool Current, Action Go);

// ── the chapters' panels ──────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A verdict's tone: it blends, it works with care, it clashes (the editor's ⚠).</summary>
public enum MixLessonTone : byte { Good, Care, Clash }

/// <summary>A wedge of the Camelot wheel: its Camelot byte (1..24), its label ("8A"), its tone against Night Drive, Night Drive's or Sunrise's.</summary>
public readonly record struct MixWheelWedge(byte Camelot, string Label, MixLessonTone Tone, bool IsA, bool IsB);

/// <summary>Meet the songs: the tempo card, the key card and the wheel.</summary>
public sealed record MixLessonSongsPanel
{
    public required string TempoTitle { get; init; }
    public required string KeyTitle { get; init; }
    /// <summary>The ⓘ beside each card's title: the tempo and key sheet on its tab.</summary>
    public required Action OpenTempo { get; init; }
    public required Action OpenKey { get; init; }
    public required string TempoInfoLabel { get; init; }
    public required string KeyInfoLabel { get; init; }
    public required string SongA { get; init; }
    public required string SongB { get; init; }
    public required uint HueA { get; init; }
    public required uint HueB { get; init; }
    /// <summary>"124 BPM", "128 BPM"; Sunrise's −/+.</summary>
    public required string BpmA { get; init; }
    public required string BpmB { get; init; }
    public required Action Slower { get; init; }
    public required Action Faster { get; init; }
    public required string SlowerLabel { get; init; }
    public required string FasterLabel { get; init; }
    /// <summary>The editor's ⚠ on the tempo (its words: the editor's own warning).</summary>
    public required bool TempoWarn { get; init; }
    public required string TempoWarnTip { get; init; }
    /// <summary>Each song's beats over four seconds (places 0..1).</summary>
    public required float[] TicksA { get; init; }
    public required float[] TicksB { get; init; }
    public required string TempoVerdict { get; init; }
    public required MixLessonTone TempoTone { get; init; }
    public required string TempoBody { get; init; }
    /// <summary>"8A", "A minor"; Sunrise's; the editor's ⚠ on the key.</summary>
    public required string KeyA { get; init; }
    public required string KeyNameA { get; init; }
    public required string KeyB { get; init; }
    public required string KeyNameB { get; init; }
    public required bool KeyWarn { get; init; }
    public required string KeyWarnTip { get; init; }
    public required string KeyExplain { get; init; }
    public required string KeyVerdict { get; init; }
    public required MixLessonTone KeyTone { get; init; }
    public required string KeyBody { get; init; }
    /// <summary>The wheel: 24 wedges (the B ring outside, the A ring inside), a wedge's click sets Sunrise's key.</summary>
    public required ImmutableArray<MixWheelWedge> Wedges { get; init; }
    public required Action<byte> PickKey { get; init; }
    public required string WheelLabel { get; init; }
    /// <summary>"minor", "inside": the wheel's centre.</summary>
    public required string WheelInner1 { get; init; }
    public required string WheelInner2 { get; init; }
}

/// <summary>A small card: its title and its line.</summary>
public readonly record struct MixLessonCard(string Title, string Body);

/// <summary>The overlap: its −/+ ("7.7 s · 16 beats"), the hint for this length, three cards.</summary>
public sealed record MixLessonOverlapPanel(string Label, string Value, Action Less, Action More, string LessLabel, string MoreLabel, bool CanLess,
    bool CanMore, string Hint, ImmutableArray<MixLessonCard> Cards);

/// <summary>A preset chip.</summary>
public sealed record MixLessonPresetChip(string Key, string Label, bool On, Action Pick);

/// <summary>One of the editor's ingredient rows: its name, the lesson layer it is ("Layer 2 · Bass"), its hue, the style it plays.</summary>
public readonly record struct MixLessonIngredientRow(string Key, string Name, string Layer, uint Hue, string Value);

/// <summary>The presets: the chips, the sentence, the editor's ingredient rows, its Beatmatching toggle.</summary>
public sealed record MixLessonPresetsPanel(string Title, ImmutableArray<MixLessonPresetChip> Chips, string Sentence,
    ImmutableArray<MixLessonIngredientRow> Rows, string BeatmatchLabel, string BeatmatchNote, bool Beatmatched, Action<bool> SetBeatmatch, uint HueTempo);

// ── the foot ─────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The step's task line: its words, its live value ("Hard cut → bar 5"), done ("Locked in at bar 5").</summary>
public sealed record MixLessonTask(string Words, string Value, bool Done);

/// <summary>The chapter's words: the eyebrow (its hue: a layer's, or 0 the accent; <see cref="Success"/>: done), the title, the body.</summary>
public sealed record MixLessonCopy(string Eyebrow, uint Hue, bool Success, string Title, string Body, MixLessonTask? Task);

/// <summary>The one comparison: Without | With (Done: Hard cut | Your mix).</summary>
public sealed record MixLessonCompare(string BeforeLabel, string AfterLabel, bool Before, Action<bool> Pick);

/// <summary>The props of <see cref="ViewKeys.MixLesson"/>: the Learn Mix dialog.</summary>
public sealed record MixLessonProps
{
    public required string Title { get; init; }
    public required string Sub { get; init; }
    public required ImmutableArray<MixLessonSegment> Segments { get; init; }
    public required Action Close { get; init; }
    public required string CloseLabel { get; init; }

    /// <summary>Where the lesson is (the stage's geometry follows it).</summary>
    public required MixLessonStage Stage { get; init; }
    public required MixLessonPhase Phase { get; init; }
    public required int Step { get; init; }
    public required MixLessonMixPlane Mix { get; init; }
    public required ImmutableArray<MixLessonBand> Bands { get; init; }
    public required ImmutableArray<MixLessonPlane> Planes { get; init; }
    public MixLessonSongsPanel? Songs { get; init; }
    public MixLessonOverlapPanel? Overlap { get; init; }
    public MixLessonPresetsPanel? Presets { get; init; }

    public required MixLessonCopy Copy { get; init; }
    public MixLessonCompare? Compare { get; init; }
    public required string PlayLabel { get; init; }
    public required bool Playing { get; init; }
    public required Action TogglePlay { get; init; }
    public required string CtaLabel { get; init; }
    public required Action Next { get; init; }
    /// <summary>"Skipping? We'll set it for you." (its line is reserved when empty).</summary>
    public required string CtaHint { get; init; }
    /// <summary>The hint colour (ARGB data hue) of a target and its ghost.</summary>
    public required uint TargetHue { get; init; }
}

// ── the tempo and key sheet ───────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A typical tempo range: its style's name, its span (places 0..1 on the chart's 60–190 BPM scale), its row, its hue.</summary>
public readonly record struct MixTempoRange(string Name, float From, float To, int Row, uint Hue);

/// <summary>A tick on a ruler: its place (0..1) and its opacity.</summary>
public readonly record struct MixTick(float At, float Opacity);

/// <summary>A rule card of the Camelot wheel: the move, the notes it shares, the verdict, its tone.</summary>
public readonly record struct MixKeyRule(string Move, string Shared, string Verdict, MixLessonTone Tone);

/// <summary>One section of the sheet: its title and its line.</summary>
public readonly record struct MixSheetSection(string Title, string Body);

/// <summary>The props of <see cref="ViewKeys.MixTempoKeySheet"/>: what tempo and key are, with pictures (two tabs).</summary>
public sealed record MixTempoKeyProps
{
    public required string Title { get; init; }
    public required string TempoTab { get; init; }
    public required string KeyTab { get; init; }
    /// <summary>0: tempo, 1: key.</summary>
    public required int Tab { get; init; }
    public required Action<int> SelectTab { get; init; }
    public required Action Close { get; init; }
    public required string CloseLabel { get; init; }
    public required string SongA { get; init; }
    public required string SongB { get; init; }
    public required uint HueA { get; init; }
    public required uint HueB { get; init; }

    // tempo
    /// <summary>Each song's beat (ms): the pulses' period.</summary>
    public required float BeatMsA { get; init; }
    public required float BeatMsB { get; init; }
    /// <summary>"124 BPM · a beat every 0.48 s".</summary>
    public required string PulseLineA { get; init; }
    public required string PulseLineB { get; init; }
    public required MixSheetSection Pulse { get; init; }
    public required MixSheetSection Counts { get; init; }
    /// <summary>The ruler's seconds (0 s … 4 s): their places and labels.</summary>
    public required ImmutableArray<MixTick> SecondMarks { get; init; }
    public required ImmutableArray<string> SecondLabels { get; init; }
    public required ImmutableArray<MixTick> TicksA { get; init; }
    public required ImmutableArray<MixTick> TicksB { get; init; }
    /// <summary>The drift after four seconds: from Night Drive's last beat to Sunrise's nearest (places 0..1; equal: none).</summary>
    public required float DriftFrom { get; init; }
    public required float DriftTo { get; init; }
    public required MixSheetSection Ranges { get; init; }
    public required ImmutableArray<MixTempoRange> TempoRanges { get; init; }
    public required float MarkA { get; init; }
    public required float MarkB { get; init; }
    public required ImmutableArray<MixTick> ScaleMarks { get; init; }
    public required ImmutableArray<string> ScaleLabels { get; init; }
    public required MixSheetSection Half { get; init; }
    public required ImmutableArray<MixTick> HalfTicks { get; init; }
    public required ImmutableArray<MixTick> DoubleTicks { get; init; }
    public required MixSheetSection TempoMeaning { get; init; }

    // key
    public required MixSheetSection Home { get; init; }
    /// <summary>The twelve notes of an octave (C first): in Night Drive's key, in Sunrise's.</summary>
    public required ImmutableArray<bool> InA { get; init; }
    public required ImmutableArray<bool> InB { get; init; }
    /// <summary>The white keys' names (C D E F G A B).</summary>
    public required ImmutableArray<string> WhiteNames { get; init; }
    public required string KeyLineA { get; init; }
    public required string KeyLineB { get; init; }
    /// <summary>"They share 6 of 7 notes" and its tone.</summary>
    public required string ShareLine { get; init; }
    public required MixLessonTone ShareTone { get; init; }
    public required Action StepDown { get; init; }
    public required Action StepUp { get; init; }
    public required Action Flip { get; init; }
    public required string StepDownLabel { get; init; }
    public required string StepUpLabel { get; init; }
    public required string FlipLabel { get; init; }
    public required MixSheetSection MajorMinor { get; init; }
    public required MixSheetSection Wheel { get; init; }
    public required ImmutableArray<MixKeyRule> Rules { get; init; }
    public required MixSheetSection KeyMeaning { get; init; }
}
