// ── Entities/Mix.Lesson.Host.cs — #48 Mix, the Learn Mix dialog: its opener and the core host that hands each theme its props ────────
//
//   MixLessonChrome   mounted in the shell's overlay lane for the life of the root: every door (MixLesson.Open) bumps a request and this
//                     opens the dialog in the core's modal popup (the house's Modal chrome: the smoke, the focus trap, Escape, the open and
//                     close motion) over whatever is on screen; closing it gives the sound back
//   MixLessonDialog   the dialog's content: the lesson's state as MixLessonProps for ViewKeys.MixLesson (each theme's card), the
//                     take-apart's beats (two timeouts per run), the playhead's ticker while the sound plays, the tempo and key sheet's doors

using System.Collections.Immutable;
using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class MixLessonDoors
{
    /// <summary>The opener, for the shell's overlay lane.</summary>
    public static Element Chrome() => Embed.Comp(static () => new MixLessonChrome());
}

/// <summary>Opens the dialog on a door's request (see the file header). It draws nothing (a zero-size anchor in the overlay lane).</summary>
internal sealed class MixLessonChrome : Component
{
    // A STATIC baseline, as the report dialog's opener: a remounted overlay host must not swallow the next request.
    static int s_served;
    static OverlayHandle? s_open;

    public override Element Render()
    {
        var overlay = UseContext(Overlay.Service);
        int request = MixLesson.Requested.Value;
        UseEffect(() =>
        {
            if (request == s_served) return;
            s_served = request;
            Show(overlay);
        }, request);
        return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false, Shrink = 0f };
    }

    /// <summary>Open the dialog (once: a second door while it is open does nothing).</summary>
    internal static void Show(IOverlayService overlay)
    {
        if (Controls.IsNullOverlay(overlay) || s_open is { IsOpen: true }) return;
        OverlayHandle? handle = null;
        handle = overlay.Open(
            static () => NodeHandle.Null,
            () => Embed.Comp(() => new MixLessonDialog(() => handle?.Close(), overlay)),
            FlyoutPlacement.BottomCenter,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.Modal, Chrome: PopupChrome.Modal) { ScrimVisual = true });
        handle.ClosedAction = static () => { s_open = null; MixLesson.Closed(); };
        s_open = handle;
    }

    /// <summary>The dialog's handle while it is open (the inspector closes it).</summary>
    internal static OverlayHandle? Showing => s_open;
}

/// <summary>The dialog's content (see the file header).</summary>
[CoreHost]
internal sealed class MixLessonDialog(Action close, IOverlayService overlay) : Component
{
    MixLessonWave? _wave;
    MixLessonMix _waveOf;
    int _waveVersion;
    float[][]? _bands;
    MixLessonMix _bandsOf;
    (int Layer, bool On, float V, double Bars, MixLessonArt Art)? _art;

    public override Element Render()
    {
        UseEffect(() =>
        {
            MixLesson.Mounted();
            MixLessonAudio.Sync();
            return static () => { };
        }, DepKey.Empty);
        var s = MixLesson.State.Value;
        int drag = MixLesson.Drag.Value;
        bool playing = MixLesson.Playing.Value;
        int run = s.Run;
        bool apart = s.Stage == MixLessonStage.Apart;
        UseTimeout(() => { if (apart) MixLesson.Advance(run, MixLessonPhase.Peel); }, MixLessonRules.PeelAtMs, DepKey.From(run));
        UseTimeout(() => { if (apart) MixLesson.Advance(run, MixLessonPhase.Flat); }, MixLessonRules.FlatAtMs, DepKey.From(run));
        UseInterval(static () => MixLesson.Tick(), MixLessonRules.TickMs, enabled: playing);
        return Slots.View(ViewKeys.MixLesson, Props(in s, drag, playing));
    }

    MixLessonProps Props(in MixLessonState s, int drag, bool playing)
    {
        var mix = MixLesson.MixNow(in s);
        bool build = s.Stage == MixLessonStage.Build;
        bool split = s.Stage == MixLessonStage.Apart && s.Phase != MixLessonPhase.Flat;
        int built = build ? s.Step : s.Stage == MixLessonStage.Apart ? 0 : MixLesson.LayerCount;
        string songA = Loc.Get(Strings.Mix.Lesson.SongA), songB = Loc.Get(Strings.Mix.Lesson.SongB);
        float bars = s.CurBars;

        // The waveform and the take-apart's parts: computed when what sounds changes, never per frame.
        if (_wave is null || _waveOf != mix) { _wave = MixLessonPicture.Wave(in mix); _waveOf = mix; _waveVersion++; }
        // The bands show the finished mix while it splits and the collision while the layers peel.
        var bandMix = s.Phase == MixLessonPhase.Explode || s.Stage != MixLessonStage.Apart ? new MixLessonMix(MixLesson.AllLayers, MixLessonFive.One, bars) : mix;
        if (_bands is null || _bandsOf != bandMix) { _bands = MixLessonPicture.Bands(in bandMix); _bandsOf = bandMix; }

        var chips = ImmutableArray.CreateBuilder<MixLessonChip>(MixLesson.LayerCount);
        for (int j = 0; j < MixLesson.LayerCount; j++)
        {
            bool lit = j < built && !s.IsOff(j) || build && j == s.Step && !s.Before
                       || s.Stage is not (MixLessonStage.Build or MixLessonStage.Apart) && !s.Before && !s.IsOff(j);
            chips.Add(new MixLessonChip(MixLesson.LayerName(j), MixLessonRules.Hue(j), lit, build && j == s.Step));
        }
        var ruler = ImmutableArray.CreateBuilder<MixLessonRulerMark>(8);
        for (int b = 4; b <= 11; b++)
            ruler.Add(new MixLessonRulerMark((float)MixLessonPicture.U(b),
                b == 4 ? Strings.Mix.Lesson.Bar(b.ToString(CultureInfo.CurrentCulture)) : b.ToString(CultureInfo.CurrentCulture)));
        bool cutShown = !(mix.Has(0) && mix.Vals.V0 > 0.01f);
        var mixPlane = new MixLessonMixPlane(MixLabel(in s, split), build ? Strings.Mix.Lesson.Mix.LayersIn(built.ToString(CultureInfo.CurrentCulture))
                : Strings.Mix.Lesson.Mix.Pair(songA, songB), chips.ToImmutable(), _wave, _waveVersion,
            (float)MixLessonPicture.U(7 - bars / 2), (float)MixLessonPicture.U(7 + bars / 2), (float)MixLessonPicture.U(7), cutShown,
            Loc.Get(Strings.Mix.Lesson.Cut), ruler.ToImmutable(), s.Stage == MixLessonStage.Done, MixLesson.Playhead,
            (float)(MixLesson.V0 * 1000), (float)(MixLesson.V1 * 1000));

        bool peel = s.Stage == MixLessonStage.Apart && s.Phase == MixLessonPhase.Peel;
        var bands = ImmutableArray.Create(
            new MixLessonBand("a-low", Strings.Mix.Lesson.Band.Lows(songA), MixLessonRules.HueA, "", _bands[0]),
            new MixLessonBand("a-high", Strings.Mix.Lesson.Band.Highs(songA), MixLessonRules.HueAHigh, "", _bands[1]),
            new MixLessonBand("b-low", Strings.Mix.Lesson.Band.Lows(songB), peel ? MixLessonRules.HueClash : MixLessonRules.HueB, "", _bands[2]),
            new MixLessonBand("b-high", Strings.Mix.Lesson.Band.Highs(songB), MixLessonRules.HueBHigh, "", _bands[3]),
            new MixLessonBand("echo", Loc.Get(Strings.Mix.Lesson.Band.Echo), MixLessonRules.HueEcho, peel ? Loc.Get(Strings.Mix.Lesson.Band.Silent) : "", _bands[4]));

        return new MixLessonProps
        {
            Title = Loc.Get(Strings.Mix.Lesson.Title),
            Sub = Strings.Mix.Lesson.Sub(songA, songB, MixLesson.Num(bars)),
            Segments = Segments(in s), Close = close, CloseLabel = Loc.Get(Strings.Mix.Lesson.Close),
            Stage = s.Stage, Phase = s.Phase, Step = s.Step, Mix = mixPlane, Bands = bands, Planes = Planes(in s, drag),
            Songs = s.Stage == MixLessonStage.Songs ? Songs(in s, songA, songB) : null,
            Overlap = s.Stage == MixLessonStage.Overlap ? Overlap(in s) : null,
            Presets = s.Stage == MixLessonStage.Presets ? Presets(in s) : null,
            Copy = Copy(in s),
            Compare = MixLesson.HasCompare(in s) ? Compare(in s) : null,
            PlayLabel = Loc.Get(playing ? Strings.Mix.Lesson.Stop : s.Stage == MixLessonStage.Intro ? Strings.Mix.Lesson.PlayMix : Strings.Mix.Lesson.Play),
            Playing = playing, TogglePlay = MixLesson.TogglePlay,
            CtaLabel = Cta(in s), Next = MixLesson.Next,
            CtaHint = build && !s.IsReached(s.Step) ? Loc.Get(Strings.Mix.Lesson.SkipHint) : "",
            TargetHue = MixLessonRules.HueTarget,
        };
    }

    static string MixLabel(in MixLessonState s, bool split) => s.Stage switch
    {
        MixLessonStage.Intro or MixLessonStage.Songs => Loc.Get(Strings.Mix.Lesson.Mix.Finished),
        MixLessonStage.Presets => s.Preset < 0 ? Loc.Get(Strings.Mix.Auto) : MixEdit.PresetName(s.Preset),
        MixLessonStage.Overlap => Strings.Mix.Lesson.Mix.Overlap(MixLesson.Num(s.Bars * 4)),
        MixLessonStage.Apart => split && s.Phase == MixLessonPhase.Explode ? Loc.Get(Strings.Mix.Lesson.Mix.Sum) : Loc.Get(Strings.Mix.Lesson.Mix.HardCut),
        MixLessonStage.Done => Loc.Get(s.Before ? Strings.Mix.Lesson.Mix.TheHardCut : Strings.Mix.Lesson.Mix.Rebuilt),
        _ => Loc.Get(Strings.Mix.Lesson.Mix.Yours),
    };

    static ImmutableArray<MixLessonSegment> Segments(in MixLessonState s)
    {
        int cur = s.Segment;
        var list = ImmutableArray.CreateBuilder<MixLessonSegment>(MixLesson.SegmentCount);
        for (int i = 0; i < MixLesson.SegmentCount; i++)
        {
            int at = i;
            string label = i switch
            {
                0 => Loc.Get(Strings.Mix.Lesson.Segment.Mix), 1 => Loc.Get(Strings.Mix.Lesson.Segment.Songs), 2 => Loc.Get(Strings.Mix.Lesson.Segment.Apart),
                8 => Loc.Get(Strings.Mix.Lesson.Segment.Overlap), 9 => Loc.Get(Strings.Mix.Lesson.Segment.Presets), 10 => Loc.Get(Strings.Mix.Lesson.Segment.Done),
                _ => MixLesson.LayerName(i - 3),
            };
            uint hue = i is >= 3 and <= 7 ? MixLessonRules.Hue(i - 3) : 0u;
            list.Add(new MixLessonSegment("mix:lesson:seg:" + i.ToString(CultureInfo.InvariantCulture), label, hue, i < cur, i == cur, () => MixLesson.GoToSegment(at)));
        }
        return list.ToImmutable();
    }

    ImmutableArray<MixLessonPlane> Planes(in MixLessonState s, int drag)
    {
        var list = ImmutableArray.CreateBuilder<MixLessonPlane>(MixLesson.LayerCount);
        bool split = s.Stage == MixLessonStage.Apart && s.Phase != MixLessonPhase.Flat;
        for (int j = 0; j < MixLesson.LayerCount; j++)
        {
            int layer = j;
            MixLessonPlaneRole role;
            int deck = 0;
            if (s.Stage == MixLessonStage.Apart) role = split ? MixLessonPlaneRole.Hidden : MixLessonPlaneRole.Row;
            else if (s.Stage == MixLessonStage.Build)
            {
                role = j < s.Step ? MixLessonPlaneRole.Merged : j == s.Step ? MixLessonPlaneRole.Focus : MixLessonPlaneRole.Deck;
                deck = j - s.Step - 1;
            }
            else role = MixLessonPlaneRole.Hidden;
            bool focus = role == MixLessonPlaneRole.Focus;
            bool on = focus ? !s.Before : role == MixLessonPlaneRole.Merged;
            float v = s.Vals[j];
            bool hit = focus && MathF.Abs(v - 1f) < 0.001f;
            MixLessonArt? art = null;
            if (focus)
            {
                if (_art is not { } a || a.Layer != j || a.On != on || a.V != v || a.Bars != s.CurBars)
                    _art = (j, on, v, s.CurBars, MixLessonPicture.Art(j, on, v, true, s.CurBars));
                art = _art!.Value.Art;
            }
            string tag = role switch
            {
                MixLessonPlaneRole.Deck => deck == 0 ? Loc.Get(Strings.Mix.Lesson.Tag.UpNext) : "",
                MixLessonPlaneRole.Focus => s.Before ? Loc.Get(Strings.Mix.Lesson.Tag.OffCompare) : "",
                MixLessonPlaneRole.Row => Loc.Get(Strings.Mix.Lesson.Tag.Off),
                _ => "",
            };
            string readout = role is MixLessonPlaneRole.Deck or MixLessonPlaneRole.Merged or MixLessonPlaneRole.Hidden ? "" : MixLesson.Readout(j, v, on);
            list.Add(new MixLessonPlane("mix:lesson:plane:" + j.ToString(CultureInfo.InvariantCulture), j + 1, MixLesson.LayerName(j), MixLessonRules.Hue(j), role,
                deck, on, tag, readout, art, hit, drag == j, focus && !s.IsTouched(j) && drag != j && !hit,
                Loc.Get(hit ? Strings.Mix.Lesson.LockedIn : Strings.Mix.Lesson.DragHere),
                focus ? (fx, fy) => { MixLesson.HoldHandle(layer); MixLesson.SetVal(layer, MixLessonPicture.Pick(layer, fx, fy)); } : null,
                focus ? MixLesson.ReleaseHandle : null,
                focus ? dir => MixLesson.StepVal(layer, dir) : null));
        }
        return list.ToImmutable();
    }

    static MixLessonCopy Copy(in MixLessonState s)
    {
        switch (s.Stage)
        {
            case MixLessonStage.Intro:
                return new(Loc.Get(Strings.Mix.Lesson.Eyebrow.Intro), 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Intro.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Intro.Body), null);
            case MixLessonStage.Songs:
                return new(Loc.Get(Strings.Mix.Lesson.Eyebrow.Songs), 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Songs.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Songs.Body), null);
            case MixLessonStage.Apart:
                string eyebrow = Loc.Get(Strings.Mix.Lesson.Eyebrow.Apart);
                return s.Phase switch
                {
                    MixLessonPhase.Explode => new(eyebrow, 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Explode.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Explode.Body), null),
                    MixLessonPhase.Peel => new(eyebrow, 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Peel.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Peel.Body), null),
                    _ => new(eyebrow, 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Flat.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Flat.Body), null),
                };
            case MixLessonStage.Overlap:
                return new(Loc.Get(Strings.Mix.Lesson.Eyebrow.Overlap), 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Overlap.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Overlap.Body), null);
            case MixLessonStage.Presets:
                return new(Loc.Get(Strings.Mix.Lesson.Eyebrow.Presets), 0, false, Loc.Get(Strings.Mix.Lesson.Chapter.Presets.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Presets.Body), null);
            case MixLessonStage.Done:
                return new(Loc.Get(Strings.Mix.Lesson.Eyebrow.Done), 0, true, Loc.Get(Strings.Mix.Lesson.Chapter.Done.Title), Loc.Get(Strings.Mix.Lesson.Chapter.Done.Body), null);
        }
        int k = s.Step;
        var (title, body, task, target) = StepWords(k);
        bool done = s.IsReached(k);
        var t = new MixLessonTask(done ? Strings.Mix.Lesson.LockedAt(Loc.Get(target)) : Loc.Get(task),
            done ? "" : Strings.Mix.Lesson.TaskValue(MixLesson.Readout(k, s.Vals[k], true), Loc.Get(target)), done);
        return new(Strings.Mix.Lesson.Eyebrow.Layer((k + 1).ToString(CultureInfo.CurrentCulture), MixLesson.LayerName(k)), MixLessonRules.Hue(k), false,
            Loc.Get(title), Loc.Get(body), t);
    }

    static (string Title, string Body, string Task, string Target) StepWords(int k) => k switch
    {
        0 => (Strings.Mix.Lesson.Step.Vol.Title, Strings.Mix.Lesson.Step.Vol.Body, Strings.Mix.Lesson.Step.Vol.Task, Strings.Mix.Lesson.Step.Vol.Target),
        1 => (Strings.Mix.Lesson.Step.Eq.Title, Strings.Mix.Lesson.Step.Eq.Body, Strings.Mix.Lesson.Step.Eq.Task, Strings.Mix.Lesson.Step.Eq.Target),
        2 => (Strings.Mix.Lesson.Step.Filter.Title, Strings.Mix.Lesson.Step.Filter.Body, Strings.Mix.Lesson.Step.Filter.Task, Strings.Mix.Lesson.Step.Filter.Target),
        3 => (Strings.Mix.Lesson.Step.Echo.Title, Strings.Mix.Lesson.Step.Echo.Body, Strings.Mix.Lesson.Step.Echo.Task, Strings.Mix.Lesson.Step.Echo.Target),
        _ => (Strings.Mix.Lesson.Step.Tempo.Title, Strings.Mix.Lesson.Step.Tempo.Body, Strings.Mix.Lesson.Step.Tempo.Task, Strings.Mix.Lesson.Step.Tempo.Target),
    };

    static MixLessonCompare Compare(in MixLessonState s)
    {
        if (s.Stage == MixLessonStage.Done)
            return new(Loc.Get(Strings.Mix.Lesson.Compare.HardCut), Loc.Get(Strings.Mix.Lesson.Compare.Yours), s.Before, MixLesson.Compare);
        string name = MixLesson.LayerName(s.Step).ToLower(CultureInfo.CurrentCulture);
        return new(Strings.Mix.Lesson.Compare.Without(name), Strings.Mix.Lesson.Compare.With(name), s.Before, MixLesson.Compare);
    }

    static string Cta(in MixLessonState s) => s.Stage switch
    {
        MixLessonStage.Intro => Loc.Get(Strings.Mix.Lesson.Cta.Intro),
        MixLessonStage.Songs => Loc.Get(Strings.Mix.Lesson.Cta.Songs),
        MixLessonStage.Apart => Loc.Get(Strings.Mix.Lesson.Cta.Apart),
        MixLessonStage.Overlap => Loc.Get(Strings.Mix.Lesson.Cta.Overlap),
        MixLessonStage.Presets => Loc.Get(Strings.Mix.Lesson.Cta.Finish),
        MixLessonStage.Done => Loc.Get(Strings.Mix.Lesson.Cta.Restart),
        _ => s.Step < MixLesson.LayerCount - 1 ? Strings.Mix.Lesson.Cta.Next(MixLesson.LayerName(s.Step + 1)) : Loc.Get(Strings.Mix.Lesson.Cta.ToOverlap),
    };

    // ── the songs ────────────────────────────────────────────────────────────────────────────────────────────────────

    MixLessonSongsPanel Songs(in MixLessonState s, string songA, string songB)
    {
        ushort tempoA = (ushort)(MixLesson.BpmA * 10), tempoB = (ushort)(s.BpmB * 10);
        var tempo = Playback.Mix.Tempo(tempoA, tempoB);
        bool reach = MixEdit.WithinBeatmatchReach(tempoA, tempoB);
        var (tTitle, tBody, tTone) = tempo switch
        {
            Playback.Mix.TempoRelation.Matched => (Strings.Mix.Lesson.Songs.Tempo.Matched.Title, Strings.Mix.Lesson.Songs.Tempo.Matched.Body, MixLessonTone.Good),
            Playback.Mix.TempoRelation.HalfTime or Playback.Mix.TempoRelation.DoubleTime
                => (Strings.Mix.Lesson.Songs.Tempo.Half.Title, Strings.Mix.Lesson.Songs.Tempo.Half.Body, MixLessonTone.Good),
            _ => (Strings.Mix.Lesson.Songs.Tempo.Apart.Title, reach ? Strings.Mix.Lesson.Songs.Tempo.Apart.Body : Strings.Mix.Lesson.Songs.Tempo.Apart.Unavailable, MixLessonTone.Clash),
        };
        var key = Playback.Mix.Key(MixLesson.KeyA, s.KeyB);
        var (kTitle, kBody, kTone) = Relation(key);
        var wedges = ImmutableArray.CreateBuilder<MixWheelWedge>(24);
        for (byte c = 1; c <= 24; c++)
            wedges.Add(new MixWheelWedge(c, Track.Format.CamelotLabel(c) ?? "", Tone(Playback.Mix.Key(MixLesson.KeyA, c)), c == MixLesson.KeyA, c == s.KeyB));
        string keyA = Track.Format.CamelotLabel(MixLesson.KeyA) ?? "", keyB = Track.Format.CamelotLabel(s.KeyB) ?? "";
        var overlay1 = overlay;
        return new MixLessonSongsPanel
        {
            TempoTitle = Loc.Get(Strings.Mix.Lesson.Songs.TempoTitle), KeyTitle = Loc.Get(Strings.Mix.Lesson.Songs.KeyTitle),
            OpenTempo = () => MixTempoKey.OpenFromLesson(overlay1, 0), OpenKey = () => MixTempoKey.OpenFromLesson(overlay1, 1),
            TempoInfoLabel = Loc.Get(Strings.Mix.Lesson.Songs.TempoInfo), KeyInfoLabel = Loc.Get(Strings.Mix.Lesson.Songs.KeyInfo),
            SongA = songA, SongB = songB, HueA = MixLessonRules.HueA, HueB = MixLessonRules.HueB,
            BpmA = Strings.Mix.Lesson.Songs.Bpm(MixLesson.Num(MixLesson.BpmA)), BpmB = Strings.Mix.Lesson.Songs.Bpm(s.BpmB.ToString(CultureInfo.CurrentCulture)),
            Slower = static () => MixLesson.StepBpm(-1), Faster = static () => MixLesson.StepBpm(1),
            SlowerLabel = Loc.Get(Strings.Mix.Lesson.Songs.Slower), FasterLabel = Loc.Get(Strings.Mix.Lesson.Songs.Faster),
            TempoWarn = tempo == Playback.Mix.TempoRelation.Apart, TempoWarnTip = Loc.Get(Strings.Mix.CompatApart),
            TicksA = Ticks(MixLesson.BpmA), TicksB = Ticks(s.BpmB),
            TempoVerdict = Loc.Get(tTitle), TempoTone = tTone, TempoBody = Loc.Get(tBody),
            KeyA = keyA, KeyNameA = MixTempoKey.KeyName(MixLesson.KeyA), KeyB = keyB, KeyNameB = MixTempoKey.KeyName(s.KeyB),
            KeyWarn = key == Playback.Mix.KeyRelation.Clash, KeyWarnTip = Loc.Get(Strings.Mix.CompatClash),
            KeyExplain = Loc.Get(Strings.Mix.Lesson.Songs.KeyExplain), KeyVerdict = Loc.Get(kTitle), KeyTone = kTone, KeyBody = Loc.Get(kBody),
            Wedges = wedges.ToImmutable(), PickKey = MixLesson.SetKey,
            WheelLabel = Strings.Mix.Lesson.Songs.Wheel(songA, keyA, songB, keyB),
            WheelInner1 = Loc.Get(Strings.Mix.Lesson.Songs.Inner1), WheelInner2 = Loc.Get(Strings.Mix.Lesson.Songs.Inner2),
        };
    }

    /// <summary>A key relation's words and tone (the editor's rules: Same, Relative and Adjacent blend; Energy up works with care).</summary>
    internal static (string Title, string Body, MixLessonTone Tone) Relation(Playback.Mix.KeyRelation key) => key switch
    {
        Playback.Mix.KeyRelation.Same => (Strings.Mix.Lesson.Songs.Key.Same.Title, Strings.Mix.Lesson.Songs.Key.Same.Body, MixLessonTone.Good),
        Playback.Mix.KeyRelation.Relative => (Strings.Mix.Lesson.Songs.Key.Relative.Title, Strings.Mix.Lesson.Songs.Key.Relative.Body, MixLessonTone.Good),
        Playback.Mix.KeyRelation.Adjacent => (Strings.Mix.Lesson.Songs.Key.Adjacent.Title, Strings.Mix.Lesson.Songs.Key.Adjacent.Body, MixLessonTone.Good),
        Playback.Mix.KeyRelation.EnergyUp => (Strings.Mix.Lesson.Songs.Key.Energy.Title, Strings.Mix.Lesson.Songs.Key.Energy.Body, MixLessonTone.Care),
        _ => (Strings.Mix.Lesson.Songs.Key.Clash.Title, Strings.Mix.Lesson.Songs.Key.Clash.Body, MixLessonTone.Clash),
    };

    static MixLessonTone Tone(Playback.Mix.KeyRelation key) => key switch
    {
        Playback.Mix.KeyRelation.Same or Playback.Mix.KeyRelation.Relative or Playback.Mix.KeyRelation.Adjacent => MixLessonTone.Good,
        Playback.Mix.KeyRelation.EnergyUp => MixLessonTone.Care,
        _ => MixLessonTone.Clash,
    };

    /// <summary>A tempo's beats over four seconds (places 0..1).</summary>
    static float[] Ticks(double bpm)
    {
        double beat = 60 / bpm;
        int n = (int)Math.Ceiling(4 / beat - 1e-9);
        var t = new float[n];
        for (int i = 0; i < n; i++) t[i] = (float)(i * beat / 4);
        return t;
    }

    // ── the overlap and the presets ──────────────────────────────────────────────────────────────────────────────────

    static MixLessonOverlapPanel Overlap(in MixLessonState s)
    {
        double ms = s.Bars * 4 * MixLesson.Beat * 1000;
        string value = Strings.Mix.Readout(MixEdit.Seconds((long)Math.Round(ms)), MixLesson.Num(s.Bars * 4));
        string hint = Loc.Get(s.Bars <= 1.5f ? Strings.Mix.Lesson.Overlap.Short : s.Bars >= 5f ? Strings.Mix.Lesson.Overlap.Long : Strings.Mix.Lesson.Overlap.Between);
        return new MixLessonOverlapPanel(Loc.Get(Strings.Mix.Overlap), value, static () => MixLesson.StepBars(-1), static () => MixLesson.StepBars(1),
            Loc.Get(Strings.Mix.Lesson.Overlap.Shorter), Loc.Get(Strings.Mix.Lesson.Overlap.Longer), s.Bars > MixLesson.MinBars, s.Bars < MixLesson.MaxBars, hint,
            [
                new(Loc.Get(Strings.Mix.Lesson.Overlap.Cards.Longer.Title), Loc.Get(Strings.Mix.Lesson.Overlap.Cards.Longer.Body)),
                new(Loc.Get(Strings.Mix.Lesson.Overlap.Cards.Shorter.Title), Loc.Get(Strings.Mix.Lesson.Overlap.Cards.Shorter.Body)),
                new(Loc.Get(Strings.Mix.Lesson.Overlap.Cards.Seconds.Title), Strings.Mix.Lesson.Overlap.Cards.Seconds.Body(MixLesson.Num(MixLesson.BpmA),
                    (MixLesson.Beat).ToString("0.00", CultureInfo.CurrentCulture))),
            ]);
    }

    /// <summary>The styles the lesson's Auto plays, as the editor names them: the mix the learner built (all five layers).</summary>
    static readonly MixStyleSet AutoStyles = new(MixVolumeStyle.CrossShape, MixEqStyle.BassSwap, MixFilterStyle.LowPassFilterOut, MixFxStyle.Echo3QOutEnd, 0,
        MixLoopingStyle.None);

    static MixLessonPresetsPanel Presets(in MixLessonState s)
    {
        var chips = ImmutableArray.CreateBuilder<MixLessonPresetChip>(MixLessonPresets.Order.Length + 1);
        chips.Add(new MixLessonPresetChip("mix:lesson:preset:auto", Loc.Get(Strings.Mix.Auto), s.Preset < 0, static () => MixLesson.PickPreset(-1)));
        foreach (var id in MixLessonPresets.Order)
        {
            sbyte p = (sbyte)id;
            chips.Add(new MixLessonPresetChip("mix:lesson:preset:" + ((int)id).ToString(CultureInfo.InvariantCulture), MixEdit.PresetName((int)id), s.Preset == p,
                () => MixLesson.PickPreset(p)));
        }
        var set = s.Preset < 0 ? AutoStyles : MixStyles.Preset(s.Preset);
        string sentence = s.Preset < 0
            ? Strings.Mix.Lesson.Presets.AutoSentence(Strings.Mix.AutoChose(Loc.Get(Strings.Mix.Lesson.Presets.AllFive)))
            : Strings.Mix.Lesson.Presets.Sentence(MixEdit.PresetName(s.Preset), MixEdit.PresetSentence(s.Preset));
        var rows = ImmutableArray.CreateBuilder<MixLessonIngredientRow>(5);
        for (int i = 0; i < 5; i++)
        {
            var ingredient = (MixIngredient)i;
            string layer = i < 4 ? Strings.Mix.Lesson.Presets.LayerRow((i + 1).ToString(CultureInfo.CurrentCulture), MixLesson.LayerName(i))
                : Loc.Get(Strings.Mix.Lesson.Presets.LoopRow);
            rows.Add(new MixLessonIngredientRow("mix:lesson:row:" + i.ToString(CultureInfo.InvariantCulture), MixEdit.IngredientName(ingredient), layer,
                i < 4 ? MixLessonRules.Hue(i) : MixLessonRules.HueLoop, MixEdit.StyleName(ingredient, MixEdit.StyleOf(in set, ingredient))));
        }
        bool bm = !s.IsOff((int)MixLessonLayer.Tempo);
        return new MixLessonPresetsPanel(Loc.Get(Strings.Mix.Editor.Presets), chips.ToImmutable(), sentence, rows.ToImmutable(), Loc.Get(Strings.Mix.Editor.Beatmatching),
            Loc.Get(bm ? Strings.Mix.Lesson.Presets.BeatmatchOn : Strings.Mix.Lesson.Presets.BeatmatchOff), bm, MixLesson.SetBeatmatch, MixLessonRules.HueTempo);
    }
}
