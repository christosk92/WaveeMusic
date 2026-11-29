// ── Entities/Mix.Lesson.Sheet.cs — #48 Mix, the tempo and key sheet: what BPM and key are, with pictures ─────────────────────────────
//
// One sheet, two doors (owner, 2026-11-28): the ⓘ on the lesson's Tempo and Key cards (over the lesson: its key steps set Sunrise's key in
// the lesson too) and the ⓘ beside the songs' facts in the real Edit transition (over the editor, with the pair's own tempos and keys and
// its own state). It opens in the core's modal popup on top of whatever is open.
//
//   Tempo   two pulsing beat discs (each at its song's tempo, drifting apart), four seconds of both songs' beats with the drift, the
//           typical tempo ranges with both songs marked, half and double time, what it means for a mix (the editor's 6 % ⚠ and the
//           20 % "Beatmatch unavailable": the real constants)
//   Key     one octave with each key's seven notes and how many they share, the steps around the wheel and major / minor, the four
//           Camelot rules, what it means for a mix
//
// The scale sets follow the Camelot number: the B ring's major root is 7·(n − 8) semitones from C (mod 12); the A ring is its relative
// minor (the same seven notes).

using System.Collections.Immutable;
using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

/// <summary>The tempo and key sheet's doors and its music theory (see the file header).</summary>
public static class MixTempoKey
{
    /// <summary>What the sheet opens with: the two songs (names, tempos, keys) and, from the lesson, where a key step goes.</summary>
    public sealed record Seed(string SongA, string SongB, double BpmA, double BpmB, byte KeyA, byte KeyB, Action<byte>? KeyChanged);

    static OverlayHandle? s_open;

    /// <summary>From the lesson's songs: its two songs, Sunrise's tempo and key as the learner set them.</summary>
    public static void OpenFromLesson(IOverlayService overlay, int tab)
    {
        var s = MixLesson.State.Peek();
        Open(overlay, new Seed(Loc.Get(Strings.Mix.Lesson.SongA), Loc.Get(Strings.Mix.Lesson.SongB), MixLesson.BpmA, s.BpmB, MixLesson.KeyA, s.KeyB, MixLesson.SetKey), tab);
    }

    /// <summary>From the Edit transition: the pair's own titles, tempos and keys (the lesson's songs' where a song has none known).</summary>
    public static void OpenFromEditor(IOverlayService overlay, in MixEdit.Pair pair, int tab)
    {
        double bpmA = pair.A.Tempo > 0 ? pair.A.Tempo / 10.0 : MixLesson.BpmA, bpmB = pair.B.Tempo > 0 ? pair.B.Tempo / 10.0 : MixLesson.BpmB;
        byte keyA = pair.A.Camelot is >= 1 and <= 24 ? pair.A.Camelot : MixLesson.KeyA, keyB = pair.B.Camelot is >= 1 and <= 24 ? pair.B.Camelot : MixLesson.KeyBStart;
        Open(overlay, new Seed(pair.A.Title, pair.B.Title, bpmA, bpmB, keyA, keyB, null), tab);
    }

    static void Open(IOverlayService overlay, Seed seed, int tab)
    {
        if (Controls.IsNullOverlay(overlay) || s_open is { IsOpen: true }) return;
        OverlayHandle? handle = null;
        handle = overlay.Open(
            static () => NodeHandle.Null,
            () => Embed.Comp(() => new MixTempoKeySheet(seed, tab, () => handle?.Close())),
            FlyoutPlacement.BottomCenter,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.Modal, Chrome: PopupChrome.Modal) { ScrimVisual = true });
        handle.ClosedAction = static () => s_open = null;
        s_open = handle;
    }

    /// <summary>The sheet's handle while it is open (the inspector closes it).</summary>
    internal static OverlayHandle? Showing => s_open;

    // ── music theory ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A Camelot byte's number (1..12) and ring (B: major).</summary>
    public static (int Number, bool Major) Split(byte camelot) => ((camelot + 1) / 2, camelot % 2 == 0);
    public static byte Camelot(int number, bool major) => (byte)(2 * (((number - 1) % 12 + 12) % 12) + (major ? 2 : 1));

    static readonly string[] s_notes = ["C", "D♭", "D", "E♭", "E", "F", "F♯", "G", "A♭", "A", "B♭", "B"];
    static readonly int[] s_major = [0, 2, 4, 5, 7, 9, 11];

    /// <summary>The major root of a Camelot number (semitones above C).</summary>
    static int MajorRoot(int number) => ((7 * (number - 8)) % 12 + 12) % 12;

    /// <summary>"A minor", "C major".</summary>
    public static string KeyName(byte camelot)
    {
        var (n, major) = Split(camelot);
        int root = MajorRoot(n);
        return major ? Strings.Mix.Lesson.KeyName.Major(s_notes[root]) : Strings.Mix.Lesson.KeyName.Minor(s_notes[(root + 9) % 12]);
    }

    /// <summary>The seven notes of a key (both rings of a number share them).</summary>
    public static bool[] Notes(byte camelot)
    {
        int root = MajorRoot(Split(camelot).Number);
        var set = new bool[12];
        foreach (int i in s_major) set[(root + i) % 12] = true;
        return set;
    }
}

/// <summary>The sheet's content: its own state (the tab, Sunrise's key), seeded by its door.</summary>
[CoreHost]
internal sealed class MixTempoKeySheet(MixTempoKey.Seed seed, int tab, Action close) : Component
{
    public override Element Render()
    {
        var tabSig = UseSignal(tab);
        var keySig = UseSignal(seed.KeyB);
        int t = tabSig.Value;
        byte keyB = keySig.Value;
        // From the lesson, Sunrise's tempo is the learner's (it can change under the sheet only through the lesson, which is behind it).
        double bpmB = seed.KeyChanged is not null ? MixLesson.State.Value.BpmB : seed.BpmB;
        void SetKey(byte c)
        {
            keySig.Value = c;
            seed.KeyChanged?.Invoke(c);
        }
        return Slots.View(ViewKeys.MixTempoKeySheet, Props(t, keyB, bpmB, i => tabSig.Value = i, SetKey));
    }

    MixTempoKeyProps Props(int t, byte keyB, double bpmB, Action<int> select, Action<byte> setKey)
    {
        var c = CultureInfo.CurrentCulture;
        double bpmA = seed.BpmA;
        string Bpm(double b) => MixLesson.Num(b);
        string Secs(double s) => s.ToString("0.00", c);
        // The tempo pictures: four seconds of beats; the drift after four seconds in beats of the incoming song.
        static ImmutableArray<MixTick> Beats(double bpm, double secs, bool faintEveryOther)
        {
            var b = ImmutableArray.CreateBuilder<MixTick>(16);
            double beat = 60 / bpm;
            int i = 0;
            for (double x = 0; x < secs - 1e-6; x += beat, i++) b.Add(new MixTick((float)(x / secs), faintEveryOther && i % 2 == 1 ? 0.45f : 1f));
            return b.ToImmutable();
        }
        double drift = (bpmB - bpmA) / 60 * 4;
        float lastA = (float)(Math.Floor(4 * bpmA / 60 - 1e-6) * 60 / bpmA / 4), lastB = (float)(Math.Floor(4 * bpmB / 60 - 1e-6) * 60 / bpmB / 4);
        string driftLine = Math.Abs(drift) < 0.01
            ? Loc.Get(Strings.Mix.Lesson.Sheet.Counts.Same)
            : Strings.Mix.Lesson.Sheet.Counts.Drift(Bpm(bpmA), Secs(60 / bpmA), Bpm(bpmB), Secs(60 / bpmB), seed.SongB, Math.Abs(drift).ToString("0.00", c),
                Loc.Get(drift > 0 ? Strings.Mix.Lesson.Sheet.Counts.Ahead : Strings.Mix.Lesson.Sheet.Counts.Behind));
        static float Pos(double bpm) => (float)((Math.Clamp(bpm, 60, 190) - 60) / 130);
        var seconds = ImmutableArray.CreateBuilder<MixTick>(5);
        var secondLabels = ImmutableArray.CreateBuilder<string>(5);
        for (int i = 0; i <= 4; i++) { seconds.Add(new MixTick(i / 4f, 1f)); secondLabels.Add(Strings.Mix.Lesson.Sheet.Seconds(i.ToString(c))); }
        var scale = ImmutableArray.CreateBuilder<MixTick>(7);
        var scaleLabels = ImmutableArray.CreateBuilder<string>(7);
        for (int b = 60; b <= 180; b += 20) { scale.Add(new MixTick(Pos(b), 1f)); scaleLabels.Add(b.ToString(c)); }
        var ranges = ImmutableArray.Create(
            new MixTempoRange(Loc.Get(Strings.Mix.Lesson.Sheet.Style.HipHop), Pos(85), Pos(100), 0, MixLessonRules.HueHipHop),
            new MixTempoRange(Loc.Get(Strings.Mix.Lesson.Sheet.Style.Pop), Pos(100), Pos(130), 1, MixLessonRules.HuePop),
            new MixTempoRange(Loc.Get(Strings.Mix.Lesson.Sheet.Style.House), Pos(118), Pos(130), 2, MixLessonRules.HueHouse),
            new MixTempoRange(Loc.Get(Strings.Mix.Lesson.Sheet.Style.Techno), Pos(125), Pos(145), 3, MixLessonRules.HueTechno),
            new MixTempoRange(Loc.Get(Strings.Mix.Lesson.Sheet.Style.Dnb), Pos(165), Pos(180), 0, MixLessonRules.HueDnb));

        // The key pictures: both keys' notes on one octave, how many they share.
        var inA = MixTempoKey.Notes(seed.KeyA);
        var inB = MixTempoKey.Notes(keyB);
        int shared = 0;
        for (int i = 0; i < 12; i++) if (inA[i] && inB[i]) shared++;
        var (n, major) = MixTempoKey.Split(keyB);
        string keyLabelA = Track.Format.CamelotLabel(seed.KeyA) ?? "", keyLabelB = Track.Format.CamelotLabel(keyB) ?? "";
        string tolerance = (Playback.Mix.TempoTolerance * 100).ToString("0", c), reach = (MixEdit.BeatmatchReach * 100).ToString("0", c);
        return new MixTempoKeyProps
        {
            Title = Loc.Get(Strings.Mix.Lesson.Sheet.Title), TempoTab = Loc.Get(Strings.Mix.Lesson.Sheet.TempoTab), KeyTab = Loc.Get(Strings.Mix.Lesson.Sheet.KeyTab),
            Tab = t, SelectTab = select, Close = close, CloseLabel = Loc.Get(Strings.Mix.Lesson.Sheet.Close),
            SongA = seed.SongA, SongB = seed.SongB, HueA = MixLessonRules.HueA, HueB = MixLessonRules.HueB,
            BeatMsA = (float)(60_000 / bpmA), BeatMsB = (float)(60_000 / bpmB),
            PulseLineA = Strings.Mix.Lesson.Sheet.Pulse.Line(Bpm(bpmA), Secs(60 / bpmA)), PulseLineB = Strings.Mix.Lesson.Sheet.Pulse.Line(Bpm(bpmB), Secs(60 / bpmB)),
            Pulse = new(Loc.Get(Strings.Mix.Lesson.Sheet.Pulse.Title), Loc.Get(Strings.Mix.Lesson.Sheet.Pulse.Body)),
            Counts = new(Loc.Get(Strings.Mix.Lesson.Sheet.Counts.Title), driftLine),
            SecondMarks = seconds.ToImmutable(), SecondLabels = secondLabels.ToImmutable(),
            TicksA = Beats(bpmA, 4, false), TicksB = Beats(bpmB, 4, false), DriftFrom = lastA, DriftTo = lastB,
            Ranges = new(Loc.Get(Strings.Mix.Lesson.Sheet.Ranges.Title), Loc.Get(Strings.Mix.Lesson.Sheet.Ranges.Body)), TempoRanges = ranges,
            MarkA = Pos(bpmA), MarkB = Pos(bpmB), ScaleMarks = scale.ToImmutable(), ScaleLabels = scaleLabels.ToImmutable(),
            Half = new(Loc.Get(Strings.Mix.Lesson.Sheet.Half.Title), Loc.Get(Strings.Mix.Lesson.Sheet.Half.Body)),
            HalfTicks = Beats(87, 4, false), DoubleTicks = Beats(174, 4, true),
            TempoMeaning = new(Loc.Get(Strings.Mix.Lesson.Sheet.Meaning), Strings.Mix.Lesson.Sheet.TempoMeaning(tolerance, reach)),
            Home = new(Loc.Get(Strings.Mix.Lesson.Sheet.Home.Title), Loc.Get(Strings.Mix.Lesson.Sheet.Home.Body)),
            InA = [.. inA], InB = [.. inB], WhiteNames = ["C", "D", "E", "F", "G", "A", "B"],
            KeyLineA = Strings.Mix.Lesson.Sheet.KeyLine(seed.SongA, keyLabelA, MixTempoKey.KeyName(seed.KeyA)),
            KeyLineB = Strings.Mix.Lesson.Sheet.KeyLine(seed.SongB, keyLabelB, MixTempoKey.KeyName(keyB)),
            ShareLine = Strings.Mix.Lesson.Sheet.Share(shared.ToString(c)),
            ShareTone = shared >= 6 ? MixLessonTone.Good : shared == 5 ? MixLessonTone.Care : MixLessonTone.Clash,
            StepDown = () => setKey(MixTempoKey.Camelot(n - 1, major)), StepUp = () => setKey(MixTempoKey.Camelot(n + 1, major)),
            Flip = () => setKey(MixTempoKey.Camelot(n, !major)),
            StepDownLabel = Loc.Get(Strings.Mix.Lesson.Sheet.StepDown), StepUpLabel = Loc.Get(Strings.Mix.Lesson.Sheet.StepUp),
            FlipLabel = Loc.Get(Strings.Mix.Lesson.Sheet.Flip),
            MajorMinor = new(Loc.Get(Strings.Mix.Lesson.Sheet.MajorMinor.Title), Loc.Get(Strings.Mix.Lesson.Sheet.MajorMinor.Body)),
            Wheel = new(Loc.Get(Strings.Mix.Lesson.Sheet.Wheel.Title), Loc.Get(Strings.Mix.Lesson.Sheet.Wheel.Body)),
            Rules =
            [
                new(Loc.Get(Strings.Mix.Lesson.Sheet.Rule.Same), Strings.Mix.Lesson.Sheet.Rule.Notes("7"), Loc.Get(Strings.Mix.Lesson.Sheet.Rule.SameVerdict), MixLessonTone.Good),
                new(Loc.Get(Strings.Mix.Lesson.Sheet.Rule.Relative), Strings.Mix.Lesson.Sheet.Rule.Notes("7"), Loc.Get(Strings.Mix.Lesson.Sheet.Rule.RelativeVerdict), MixLessonTone.Good),
                new(Loc.Get(Strings.Mix.Lesson.Sheet.Rule.Step), Strings.Mix.Lesson.Sheet.Rule.Notes("6"), Loc.Get(Strings.Mix.Lesson.Sheet.Rule.StepVerdict), MixLessonTone.Good),
                new(Loc.Get(Strings.Mix.Lesson.Sheet.Rule.Further), Loc.Get(Strings.Mix.Lesson.Sheet.Rule.Fewer), Loc.Get(Strings.Mix.Lesson.Sheet.Rule.FurtherVerdict), MixLessonTone.Clash),
            ],
            KeyMeaning = new(Loc.Get(Strings.Mix.Lesson.Sheet.Meaning), Loc.Get(Strings.Mix.Lesson.Sheet.KeyMeaning)),
        };
    }
}
