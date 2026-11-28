// ── Entities/Mix.Lesson.cs — #48 Mix, "Learn Mix": the lesson's model, its chapters and its verbs ─────────────────────────────────
//
// A dialog over whatever is on screen (the owner, 2026-11-28: "it should just be a dialog"; the approved concept learn-mix-v4/concept.dc.html).
// It opens from the Edit transition's "?" (Learn how), Settings › Help and the Mix tip; the editor underneath stays as it was.
//
//   intro     the finished mix as one large living waveform, Play the mix, "Let's build it"
//   songs     meet the songs: tempo (BPM, the drift, −/+ on Sunrise) and key (Camelot, the wheel), by the app's real rules
//   apart     take it apart: the mix turns on its side and splits into its parts (each song's lows and highs, the echo), the layers
//             peel off so the parts collide, then everything folds back into one flat hard cut
//   build     one layer per step (Volume, Bass, Filter, Echo, Tempo): drag its one handle onto its target; Without | With
//   overlap   how long both songs play together (1–6 bars in 2-beat steps): the band and every layer scale with it
//   presets   a preset sets every layer in one tap; the editor's own ingredient rows beside them
//   done      Hard cut | Your mix
//
// One primary action that is always enabled and can be pressed as fast as you like; skipping a layer sets it for you. The progress bar in
// the dialog's head jumps to any chapter.
//
// THE VALUES are the concept's: each layer has one value 0..1 (0 where the lesson starts it, 1 its target), mapped onto the real numbers
// the sound is rendered from (`Real`): the fade's start, the bass swap, the filter's floor, the echo's repeats, Sunrise's tempo.
//
// THE AUDIO is a built-in demo pair (Mix.Lesson.Audio.cs, Mix.Lesson.Songs.cs): Night Drive (124 BPM, 8A) → Sunrise (128 BPM, 8B), made on
// this PC, rendered through the engine's mixer. Every chapter has one pair of takes (what you hear "with" and "without"); the switch flips
// between them at the playhead.

using FluentGpu.Localization;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>The lesson's five layers, each one ingredient of the real editor.</summary>
public enum MixLessonLayer : byte { Volume, Bass, Filter, Echo, Tempo }

/// <summary>The lesson's chapters, in order.</summary>
public enum MixLessonStage : byte { Intro, Songs, Apart, Build, Overlap, Presets, Done }

/// <summary>The take-apart's three beats: the parts separate, the layers peel off (the parts collide), the planes fold back into one hard cut.</summary>
public enum MixLessonPhase : byte { Explode, Peel, Flat }

/// <summary>The five layer values (0..1), one per <see cref="MixLessonLayer"/>.</summary>
public readonly record struct MixLessonFive(float V0, float V1, float V2, float V3, float V4)
{
    public static MixLessonFive Zero => default;
    public static MixLessonFive One => new(1f, 1f, 1f, 1f, 1f);
    public float this[int i] => i switch { 0 => V0, 1 => V1, 2 => V2, 3 => V3, _ => V4 };
    public MixLessonFive With(int i, float v) => i switch
    {
        0 => this with { V0 = v }, 1 => this with { V1 = v }, 2 => this with { V2 = v }, 3 => this with { V3 = v }, _ => this with { V4 = v },
    };
}

/// <summary>What sounds (and what the waveform draws): the layers on (a bit per <see cref="MixLessonLayer"/>), their values, the overlap (bars).</summary>
public readonly record struct MixLessonMix(byte On, MixLessonFive Vals, float Bars)
{
    public bool Has(int l) => (On & (1 << l)) != 0;
    public bool Has(MixLessonLayer l) => Has((int)l);
    /// <summary>A layer's value as it sounds (an off layer counts as 0).</summary>
    public float Eff(int l) => Has(l) ? Vals[l] : 0f;
}

/// <summary>The lesson's real numbers (what the audio is rendered from): where the fade starts and the bass swaps (s on Night Drive's grid),
/// how far the filter closes (Hz), the echo's repeats, Sunrise's tempo while both play, the overlap (bars).</summary>
public readonly record struct MixLessonValues(double FadeStart, double SwapAt, double Cutoff, int Repeats, double Bpm, double Bars);

/// <summary>One take's description: the layers that play and their real values (the audio depends on nothing else).</summary>
public readonly record struct MixLessonView(byte On, MixLessonValues Values)
{
    public bool Has(MixLessonLayer l) => (On & (1 << (int)l)) != 0;
    /// <summary>The key of the take this view plays.</summary>
    public string TakeKey => On.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + Values;
}

/// <summary>The lesson's state: one value, so every part of the dialog reads the same moment.</summary>
/// <param name="Before">The comparison shows the version without the step's layer (Done: the hard cut).</param>
/// <param name="Reached">Targets reached (a bit per layer). <paramref name="Auto"/>: set for you. <paramref name="Touched"/>: dragged once.</param>
/// <param name="Offs">Layers a preset leaves out (overlap, presets, done).</param>
/// <param name="Preset">The preset picked (−1: Auto, the mix the learner built; else a <see cref="MixPresetId"/>).</param>
/// <param name="KeyB">Sunrise's key (a Camelot byte, 1..24); <paramref name="BpmB"/> its tempo (songs).</param>
/// <param name="Run">Bumped on every chapter change (the take-apart's beats belong to one run).</param>
/// <param name="Mine">The values the learner built (Auto's, in the presets chapter).</param>
public readonly record struct MixLessonState(MixLessonStage Stage, MixLessonPhase Phase, int Step, MixLessonFive Vals, byte Reached, byte Auto,
    byte Touched, byte Offs, bool Before, float Bars, sbyte Preset, byte KeyB, int BpmB, int Run, MixLessonFive Mine)
{
    public bool IsReached(int l) => (Reached & (1 << l)) != 0;
    public bool IsTouched(int l) => (Touched & (1 << l)) != 0;
    public bool IsOff(int l) => (Offs & (1 << l)) != 0;
    /// <summary>The overlap the waveform and the sound use: the learner's from the overlap chapter on, else four bars.</summary>
    public float CurBars => Stage is MixLessonStage.Overlap or MixLessonStage.Presets or MixLessonStage.Done ? Bars : MixLesson.DefaultBars;
    /// <summary>The progress bar's segment of this moment (0..10).</summary>
    public int Segment => Stage switch
    {
        MixLessonStage.Intro => 0, MixLessonStage.Songs => 1, MixLessonStage.Apart => 2, MixLessonStage.Build => 3 + Step,
        MixLessonStage.Overlap => 8, MixLessonStage.Presets => 9, _ => 10,
    };
}

/// <summary>The lesson (see the file header). UI thread.</summary>
public static class MixLesson
{
    // ── musical time, on Night Drive's grid (bar 1 at 0 s) ─────────────────────────────────────────────────────────────

    public const double BpmA = 124, BpmB = 128;
    public const double Beat = 60.0 / BpmA, Bar = 4 * Beat;
    /// <summary>Bar 7, the middle of the overlap.</summary>
    public const double Mid = 6 * Bar;
    /// <summary>What the lesson shows: bar 4 to bar 11.3 (the concept's 7.3 bars).</summary>
    public const double FirstBar = 4, Span = 7.3;
    public const double V0 = (FirstBar - 1) * Bar, V1 = (FirstBar + Span - 1) * Bar;
    /// <summary>The echo: a ¾-beat delay catching Night Drive's last beat; Sunrise glides back to its own tempo over two bars.</summary>
    public const double Delay = 0.75 * Beat, Glide = 2 * Bar;
    public const double FilterHigh = 6_000, FilterLow = 500;
    /// <summary>The overlap: four bars until the overlap chapter; 1–6 bars in half-bar (two-beat) steps.</summary>
    public const float DefaultBars = 4f, MinBars = 1f, MaxBars = 6f, BarsStep = 0.5f;
    /// <summary>Sunrise's tempo while the learner tries others in the songs chapter, and its steps.</summary>
    public const int MinBpm = 60, MaxBpm = 260, BpmStep = 2;
    /// <summary>The songs' keys (Camelot bytes): Night Drive 8A, Sunrise 8B.</summary>
    public const byte KeyA = 15, KeyBStart = 16;

    public const int LayerCount = 5, SegmentCount = 11;
    public const byte AllLayers = 0b11111;

    /// <summary>Both songs play from <see cref="Ov0"/> to <see cref="Ov1"/> (s), centred on bar 7.</summary>
    public static double Ov0(double bars) => Mid - bars / 2 * Bar;
    public static double Ov1(double bars) => Mid + bars / 2 * Bar;
    /// <summary>The beat the echo catches: Night Drive's last one before the overlap ends.</summary>
    public static double EchoAt(double bars) => Ov1(bars) - Beat;
    /// <summary>The bar number of a time on Night Drive's grid.</summary>
    public static double BarOf(double t) => t / Bar + 1;

    /// <summary>The real values of <paramref name="m"/> (see the file header).</summary>
    public static MixLessonView ViewOf(in MixLessonMix m)
    {
        double bars = m.Bars, half = bars / 2 * Bar;
        var v = new MixLessonValues(
            FadeStart: Mid - m.Eff(0) * half,
            SwapAt: Ov1(bars) - m.Vals.V1 * half,
            Cutoff: FilterHigh * Math.Pow(FilterLow / FilterHigh, m.Vals.V2),
            Repeats: Repeats(m.Vals.V3),
            Bpm: BpmB - 4 * m.Vals.V4,
            Bars: bars);
        return new(m.On, v);
    }

    public static int Repeats(float v) => 1 + (int)Math.Round(5 * v);

    // ── the state ────────────────────────────────────────────────────────────────────────────────────────────────────

    static MixLessonState Initial(int run) => new(MixLessonStage.Intro, MixLessonPhase.Flat, 0, MixLessonFive.Zero, 0, 0, 0, 0, false, DefaultBars, -1,
        KeyBStart, (int)BpmB, run, MixLessonFive.One);

    /// <summary>The lesson now (tracked).</summary>
    public static readonly Signal<MixLessonState> State = new(Initial(0)) { DebugName = "mix.lesson.state" };
    /// <summary>The lane whose handle is held (−1: none).</summary>
    public static readonly Signal<int> Drag = new(-1) { DebugName = "mix.lesson.drag" };
    /// <summary>The lesson's sound plays.</summary>
    public static readonly Signal<bool> Playing = new(false) { DebugName = "mix.lesson.playing" };
    /// <summary>The playhead in ms on Night Drive's grid (NaN when nothing plays); written by the dialog's ticker while playing.</summary>
    public static readonly FloatSignal Playhead = new(float.NaN);
    /// <summary>The dialog is open.</summary>
    public static readonly Signal<bool> IsOpen = new(false) { DebugName = "mix.lesson.open" };
    /// <summary>Bumped by every door (the dialog's opener in the overlay lane opens it).</summary>
    public static readonly Signal<int> Requested = new(0) { DebugName = "mix.lesson.requested" };

    /// <summary>The lesson was opened this session (the Mix tip has done its job).</summary>
    public static bool EverOpened { get; private set; }

    /// <summary>What sounds now, or in the comparison's other version (<paramref name="before"/>).</summary>
    public static MixLessonMix MixOf(in MixLessonState s, bool before)
    {
        float bars = s.CurBars;
        byte notOff = (byte)(AllLayers & ~s.Offs);
        switch (s.Stage)
        {
            case MixLessonStage.Intro or MixLessonStage.Songs: return new(AllLayers, MixLessonFive.One, bars);
            case MixLessonStage.Overlap or MixLessonStage.Presets: return new(notOff, s.Vals, bars);
            case MixLessonStage.Done: return new(before ? (byte)0 : notOff, s.Vals, bars);
            case MixLessonStage.Apart: return s.Phase == MixLessonPhase.Explode && !before ? new(AllLayers, MixLessonFive.One, bars) : new(0, s.Vals, bars);
        }
        byte upTo = (byte)((1 << s.Step) - 1);
        if (!before) upTo |= (byte)(1 << s.Step);
        return new(upTo, s.Vals, bars);
    }

    /// <summary>The mix now (with the comparison as it is set).</summary>
    public static MixLessonMix MixNow(in MixLessonState s) => MixOf(in s, s.Before);

    /// <summary>The comparison's two versions differ in this chapter (build, done; the take-apart's beats switch it themselves).</summary>
    public static bool HasCompare(in MixLessonState s) => s.Stage is MixLessonStage.Build or MixLessonStage.Done;

    // ── the doors ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Open the lesson over whatever is on screen (the editor's "?", Settings › Help, the Mix tip).</summary>
    public static void Open()
    {
        EverOpened = true;
        MixLessonAudio.Prepare();
        Requested.Value = Requested.Peek() + 1;
    }

    /// <summary>The dialog is on screen (its sound is made ready).</summary>
    internal static void Mounted()
    {
        EverOpened = true;
        IsOpen.Value = true;
        MixLessonAudio.Prepare();
    }

    /// <summary>The dialog closed: what plays stops and the music comes back as it was. The lesson keeps its place for the next opening.</summary>
    public static void Closed()
    {
        IsOpen.Value = false;
        Drag.Value = -1;
        MixLessonAudio.Release();
    }

    // ── the verbs ────────────────────────────────────────────────────────────────────────────────────────────────────

    static void Set(in MixLessonState s)
    {
        State.Value = s;
        MixLessonAudio.Sync();
    }

    /// <summary>Go to a chapter (the primary action, a progress segment). Layers the learner skipped are set for them (they sound right; the
    /// caption said so). The intro starts over.</summary>
    public static void GoTo(MixLessonStage stage, int step = 0)
    {
        var s = State.Peek();
        step = stage == MixLessonStage.Build ? Math.Clamp(step, 0, LayerCount - 1) : 0;
        int run = s.Run + 1;
        if (stage == MixLessonStage.Intro)
        {
            Drag.Value = -1;
            Set(Initial(run));
            return;
        }
        var vals = s.Vals;
        byte reached = s.Reached, auto = s.Auto, offs = s.Offs;
        bool after = stage is MixLessonStage.Overlap or MixLessonStage.Presets or MixLessonStage.Done;
        int upTo = after ? LayerCount : stage == MixLessonStage.Build ? step : 0;
        for (int j = 0; j < upTo; j++)
            if ((reached & (1 << j)) == 0) { vals = vals.With(j, 1f); reached |= (byte)(1 << j); auto |= (byte)(1 << j); }
        if (stage is MixLessonStage.Build or MixLessonStage.Apart) offs = 0;
        var mine = s.Mine;
        sbyte preset = s.Preset;
        // Into the presets from the chapters before them: Auto, which is the mix the learner built.
        if (stage == MixLessonStage.Presets && s.Stage is not (MixLessonStage.Presets or MixLessonStage.Done))
        {
            mine = vals;
            offs = 0;
            preset = -1;
        }
        Drag.Value = -1;
        Set(s with
        {
            Stage = stage, Step = step, Phase = stage == MixLessonStage.Apart ? MixLessonPhase.Explode : MixLessonPhase.Flat, Vals = vals,
            Reached = reached, Auto = auto, Offs = offs, Before = false, Run = run, Mine = mine, Preset = preset,
        });
    }

    /// <summary>The primary action: the next chapter (Done: start over). Always enabled.</summary>
    public static void Next()
    {
        var s = State.Peek();
        switch (s.Stage)
        {
            case MixLessonStage.Intro: GoTo(MixLessonStage.Songs); break;
            case MixLessonStage.Songs: GoTo(MixLessonStage.Apart); break;
            case MixLessonStage.Apart: GoTo(MixLessonStage.Build, 0); break;
            case MixLessonStage.Build: if (s.Step < LayerCount - 1) GoTo(MixLessonStage.Build, s.Step + 1); else GoTo(MixLessonStage.Overlap); break;
            case MixLessonStage.Overlap: GoTo(MixLessonStage.Presets); break;
            case MixLessonStage.Presets: GoTo(MixLessonStage.Done); break;
            default: GoTo(MixLessonStage.Intro); break;
        }
    }

    /// <summary>A progress segment (0..10).</summary>
    public static void GoToSegment(int i)
    {
        if (i <= 0) GoTo(MixLessonStage.Intro);
        else if (i == 1) GoTo(MixLessonStage.Songs);
        else if (i == 2) GoTo(MixLessonStage.Apart);
        else if (i <= 7) GoTo(MixLessonStage.Build, i - 3);
        else if (i == 8) GoTo(MixLessonStage.Overlap);
        else if (i == 9) GoTo(MixLessonStage.Presets);
        else GoTo(MixLessonStage.Done);
    }

    /// <summary>The take-apart's next beat (the dialog's timers, for the run they were set for).</summary>
    public static void Advance(int run, MixLessonPhase phase)
    {
        var s = State.Peek();
        if (s.Run != run || s.Stage != MixLessonStage.Apart || s.Phase >= phase) return;
        Set(s with { Phase = phase });
    }

    /// <summary>A handle moved (a drag or a key): the value snapped by <see cref="MixLessonPicture.Pick"/>; reaching 1 marks the target.</summary>
    public static void SetVal(int layer, float v)
    {
        var s = State.Peek();
        if (s.Stage != MixLessonStage.Build || layer != s.Step) return;
        v = Math.Clamp(v, 0f, 1f);
        byte reached = v >= 0.999f ? (byte)(s.Reached | (1 << layer)) : s.Reached;
        var next = s with { Vals = s.Vals.With(layer, v), Reached = reached, Touched = (byte)(s.Touched | (1 << layer)), Before = false };
        if (next != s) Set(next);
    }

    /// <summary>A key on the focused handle: one snap step (<paramref name="dir"/> ±1 toward or away from the target).</summary>
    public static void StepVal(int layer, int dir)
    {
        var s = State.Peek();
        if (s.Stage != MixLessonStage.Build || layer != s.Step) return;
        SetVal(layer, MixLessonPicture.Snap(layer, s.Vals[layer] + dir * MixLessonPicture.StepOf(layer)));
    }

    public static void HoldHandle(int layer) => Drag.Value = layer;
    public static void ReleaseHandle() => Drag.Value = -1;

    /// <summary>Without | With (Done: Hard cut | Your mix); flips at the playhead while it plays.</summary>
    public static void Compare(bool before)
    {
        var s = State.Peek();
        if (s.Before != before) Set(s with { Before = before });
    }

    /// <summary>Play or stop the chapter's sound.</summary>
    public static void TogglePlay()
    {
        if (Playing.Peek()) MixLessonAudio.Stop();
        else MixLessonAudio.Play();
    }

    /// <summary>The songs chapter: Sunrise a step slower or faster.</summary>
    public static void StepBpm(int dir)
    {
        var s = State.Peek();
        Set(s with { BpmB = Math.Clamp(s.BpmB + dir * BpmStep, MinBpm, MaxBpm) });
    }

    /// <summary>The songs chapter: Sunrise's key (a wedge of the wheel, the sheet's steps).</summary>
    public static void SetKey(byte camelot)
    {
        if (camelot is 0 or > 24) return;
        var s = State.Peek();
        Set(s with { KeyB = camelot });
    }

    /// <summary>The overlap chapter: one half bar (two beats) longer or shorter.</summary>
    public static void StepBars(int dir)
    {
        var s = State.Peek();
        Set(s with { Bars = Math.Clamp(s.Bars + dir * BarsStep, MinBars, MaxBars) });
    }

    /// <summary>The presets chapter: a preset sets every layer (Auto: the mix the learner built).</summary>
    public static void PickPreset(sbyte id)
    {
        var s = State.Peek();
        if (id < 0) { Set(s with { Preset = -1, Vals = s.Mine, Offs = 0, Before = false }); return; }
        var p = MixLessonPresets.Of((MixPresetId)id);
        Set(s with { Preset = id, Vals = p.Vals, Offs = p.Offs, Before = false });
    }

    /// <summary>The presets chapter's Beatmatching row: the tempo layer on or off.</summary>
    public static void SetBeatmatch(bool on)
    {
        var s = State.Peek();
        byte offs = on ? (byte)(s.Offs & ~(1 << (int)MixLessonLayer.Tempo)) : (byte)(s.Offs | (1 << (int)MixLessonLayer.Tempo));
        Set(s with { Offs = offs, Vals = on && s.Vals.V4 <= 0f ? s.Vals.With(4, 1f) : s.Vals });
    }

    /// <summary>The dialog's ticker while playing: the playhead, and the end of the stretch.</summary>
    internal static void Tick()
    {
        if (!Playing.Peek()) return;
        if (!MixLessonAudio.Sounding)
        {
            if (MixLessonAudio.Pending) return;
            Playing.Value = false;
            Playhead.Value = float.NaN;
            return;
        }
        Playhead.Value = (float)(MixLessonAudio.Position * 1000);
    }

    // ── the copy ─────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string LayerName(int l) => Loc.Get(l switch
    {
        0 => Strings.Mix.Lesson.Layer.Volume, 1 => Strings.Mix.Lesson.Layer.Bass, 2 => Strings.Mix.Lesson.Layer.Filter, 3 => Strings.Mix.Lesson.Layer.Echo,
        _ => Strings.Mix.Lesson.Layer.Tempo,
    });

    /// <summary>A layer's readout ("Fade over 4 bars", "Swap on bar 7", "Closes to 500 Hz", "6 repeats", "Sunrise at 124 BPM"), on or off.</summary>
    public static string Readout(int l, float v, bool on)
    {
        if (!on)
            return Loc.Get(l switch
            {
                0 => Strings.Mix.Lesson.Readout.HardCut, 1 => Strings.Mix.Lesson.Readout.BothBasses, 2 => Strings.Mix.Lesson.Readout.Open,
                3 => Strings.Mix.Lesson.Readout.NoEcho, _ => Strings.Mix.Lesson.Readout.TempoOff,
            });
        switch (l)
        {
            case 0: return v < 0.01f ? Loc.Get(Strings.Mix.Lesson.Readout.HardCut) : Strings.Mix.Lesson.Readout.Fade(Num(4 * v));
            case 1: return Strings.Mix.Lesson.Readout.Swap(Num(9 - 2 * v));
            case 2: return Strings.Mix.Lesson.Readout.Closes(Hz(FilterHigh * Math.Pow(FilterLow / FilterHigh, v)));
            case 3:
                int r = Repeats(v);
                return r == 1 ? Loc.Get(Strings.Mix.Lesson.Readout.Repeat) : Strings.Mix.Lesson.Readout.Repeats(r.ToString(System.Globalization.CultureInfo.CurrentCulture));
            default: return Strings.Mix.Lesson.Readout.Tempo(Num(BpmB - 4 * v));
        }
    }

    public static string Num(double v) => (Math.Round(v * 10) / 10).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);

    public static string Hz(double f) => f >= 1000
        ? Strings.Mix.Lesson.Khz((Math.Round(f / 100) / 10).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture))
        : Strings.Mix.Lesson.HzWord((Math.Round(f / 10) * 10).ToString("0", System.Globalization.CultureInfo.CurrentCulture));
}

/// <summary>The presets chapter: each of the editor's presets mapped onto the lesson's five layers, derived from the real recipe
/// (<see cref="MixStyles.Preset"/>): its volume curve fitted to the lesson's fade, its bass swap's place, its outgoing filter, its effect.</summary>
public static class MixLessonPresets
{
    /// <summary>The chips, in the editor's order after Auto.</summary>
    public static ReadOnlySpan<MixPresetId> Order => MixStyles.EditorOrder;

    /// <summary>A preset as the lesson's layers: their values and the layers it leaves out.</summary>
    public readonly record struct Layers(MixLessonFive Vals, byte Offs);

    static readonly Dictionary<MixPresetId, Layers> s_cache = new();

    public static Layers Of(MixPresetId id)
    {
        if (s_cache.TryGetValue(id, out var hit)) return hit;
        var set = MixStyles.Preset((int)id);
        byte offs = 0;
        // Volume: the lesson's fade whose curve lies closest to the recipe's own over the overlap (a cut fits 0, a full crossfade 1).
        float vol = FitFade(in set);
        // Bass: where the recipe hands the lows over (its EQ's low band crossing the middle), as the lesson's swap (bar 9 → bar 7).
        float bass = 1f;
        if (set.Eq == MixEqStyle.None) offs |= 1 << 1;
        else bass = SwapValue(in set);
        // Filter: the outgoing side's cutoff at the end of the overlap (the lesson's low-pass closes the song that leaves).
        float filter = 0f;
        if (!FilterDepth(in set, out filter)) offs |= 1 << 2;
        // Echo: an echo or a delay rings for its length; a reverb tail is drawn as the lesson's echo (the lesson has no reverb).
        float echo = set.Fx switch
        {
            MixFxStyle.None => 0f,
            MixFxStyle.EchoHalfOutEnd or MixFxStyle.Echo3QOutEnd or MixFxStyle.Echo1OutEnd or MixFxStyle.ReverbOutEnd => 1f,
            MixFxStyle.ReverbOutCentre => 0.6f,
            _ => 0.4f,
        };
        if (set.Fx == MixFxStyle.None) offs |= 1 << 3;
        // Tempo: beatmatching needs an overlap to match over; a cut has none.
        if (set.Volume == MixVolumeStyle.Cut) offs |= 1 << 4;
        var result = new Layers(new MixLessonFive(vol, bass, filter, echo, 1f), offs);
        s_cache[id] = result;
        return result;
    }

    const int Points = MixStyles.TableSize;

    static float FitFade(in MixStyleSet set)
    {
        Span<float> outT = stackalloc float[Points], inT = stackalloc float[Points];
        if (!MixStyles.Sample(in set, MixCurveLane.Volume, false, 2, outT)) outT.Fill(1f);
        if (!MixStyles.Sample(in set, MixCurveLane.Volume, true, 2, inT)) inT.Fill(1f);
        // A hand-over shorter than a beat of the lesson's four bars is a cut (the lesson's fade 0), whatever the curve's own quarter-beat ramp.
        int edge0 = -1, edge1 = -1;
        for (int i = 0; i < Points; i++)
        {
            if (edge0 < 0 && outT[i] < 0.95f) edge0 = i;
            if (outT[i] > 0.05f) edge1 = i;
        }
        if (edge0 >= 0 && edge1 >= edge0 && (edge1 - edge0) / (double)(Points - 1) < 1.0 / 16) return 0f;
        float best = 0f;
        double bestErr = double.MaxValue;
        for (int k = 0; k <= 8; k++)
        {
            float v = k / 8f;
            double err = 0;
            for (int i = 0; i < Points; i += 8)
            {
                double u = (double)i / (Points - 1);
                var (ga, gb) = MixLessonPicture.GainsAt(v, u);
                err += (ga - outT[i]) * (ga - outT[i]) + (gb - inT[i]) * (gb - inT[i]);
            }
            if (err < bestErr) { bestErr = err; best = v; }
        }
        return best;
    }

    static float SwapValue(in MixStyleSet set)
    {
        Span<float> low = stackalloc float[Points];
        if (!MixStyles.Sample(in set, MixCurveLane.EqLow, false, 2, low)) return 1f;
        int at = Points - 1;
        // The band runs 0..1 around 0.5 (unity); the lows have left the outgoing side once the band is below half of unity.
        for (int i = 0; i < Points; i++) if (low[i] < 0.25f) { at = i; break; }
        // u = 0.5 (the middle) is the lesson's target (1); u = 1 (the end) its start (0); a swap before the middle is held at the middle.
        double u = (double)at / (Points - 1);
        return (float)Math.Clamp((1 - u) / 0.5, 0, 1);
    }

    static bool FilterDepth(in MixStyleSet set, out float depth)
    {
        depth = 0f;
        Span<float> cut = stackalloc float[Points];
        if (!MixStyles.Sample(in set, MixCurveLane.FilterCutoff, false, 2, cut)) return false;
        // The cutoff lane runs 0..1 around 0.5 (open); how far the outgoing side moves from open by the end is the filter's depth.
        float m = 0f;
        for (int i = Points / 2; i < Points; i++) m = MathF.Max(m, MathF.Abs(cut[i] - 0.5f) * 2f);
        depth = Math.Clamp(MathF.Round(m * 20f) / 20f, 0f, 1f);
        return depth > 0.01f;
    }
}
