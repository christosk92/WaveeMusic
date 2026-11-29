// ── Entities/Mix.Lesson.Audio.cs — #48 Mix, the lesson's sound: the demo pair, its takes, the A/B player ──────────────────────
//
// THE PAIR. Two short songs made on this PC when the lesson opens (a worker, ~0.1 s): Night Drive (124 BPM, A minor: kick, off-beat
// hats, a sawtooth bassline, a pad, a two-note hook) and Sunrise (128 BPM, C major: kick, clap, sixteenth hats, a square bass, an arpeggio).
// They are the concept's own scores, made to show each layer: a bassline in each song (the swap), bright tops (the filter), a hook on
// Night Drive's last beat (the echo), two tempos four BPM apart (the beatmatch).
//
// A TAKE is one view of the lesson (which layers play, their values, the overlap's length) rendered through the ENGINE's mixer and voice
// chain (FluentGpu.Media.OfflineMixer): Night Drive under its gain envelope with its automation (the 3-band EQ killing its lows after the
// swap, the sweep low-pass closing over the overlap), its last beat sent pre-fader into the echo (a second voice of Night Drive gated to
// that half beat, the echo's wet only, feedback set by the repeats), Sunrise from the overlap's start under its envelope with its lows
// coming in at the swap and, beatmatched, its rate plan (WSOLA at 124/128, gliding back to 1 over two bars after the overlap) — the
// stages the pump's MixRender feeds. A take is cached by its view; a render runs on a worker and lands on the UI thread.
//
// THE PLAYER is the engine's ClipSwitchPlayer on an aux output, opened by the music's own rule at every (re)open (the chosen output when it
// opens, else the Windows default; the paced silent endpoint headless), through a peak tap the inspector reads. Every chapter has
// one pair of takes in its two slots (with the chapter's layer, and without it: the hard cut at Done, the finished mix and the hard cut
// in the take-apart); Play plays the view once, the switch selects a slot at the playhead (a 50 ms crossfade), a drag while it plays
// re-renders and crossfades into the new take where it is. The music pauses while the lesson plays and comes back when it closes.

using FluentGpu.Media;

namespace Wavee;

/// <summary>The lesson's sound (see the file header). UI thread unless noted.</summary>
public static class MixLessonAudio
{
    public const int Rate = 48_000, Channels = 2;
    /// <summary>The player's slots: the version with the chapter's layer (or the finished mix) and the one without (the hard cut).</summary>
    const int SlotWith = 0, SlotWithout = 1;
    const double Tail = 0.25;

    static float[]? s_a, s_b;
    static Task? s_making;
    static ClipSwitchPlayer? s_player;
    static AuxAudioOutput? s_output;
    static readonly Dictionary<string, Task<AudioClip>> s_jobs = new(StringComparer.Ordinal);
    static readonly Queue<string> s_order = new();
    /// <summary>What the player holds now: the pair's keys and which of them sounds.</summary>
    static string s_withKey = "", s_withoutKey = "";
    static bool s_selectWith = true;
    static bool s_pausedMusic;
    static int s_request, s_pending;

    /// <summary>A play waits for its takes.</summary>
    public static bool Pending => s_pending > 0;
    /// <summary>The player sounds: it plays a stretch AND its output runs, so the ticker ends a play no device carries (UI thread).</summary>
    public static bool Sounding => s_player is { Playing: true } && s_output is { } o && o.State.Peek() == AudioDeviceState.Running;
    /// <summary>The playhead on the lesson's timeline (s).</summary>
    public static double Position => s_player?.PositionSeconds ?? 0;

    /// <summary>What the output does (the inspector's `lesson` verb): its state and counters, and the loudest sample it was handed since the
    /// last Play.</summary>
    public readonly record struct OutputState(string State, AuxOutputStats Stats, float Peak);

    /// <summary>The output now, or null when none is open.</summary>
    public static OutputState? Output => s_output is { } o ? new(o.State.Peek().ToString(), o.Stats, s_meter?.Peak ?? 0f) : null;

    static Meter? s_meter;

    /// <summary>Make the pair (once) and open the output, off the UI thread.</summary>
    public static void Prepare()
    {
        s_making ??= Task.Run(static () =>
        {
            var a = MixLessonSongs.NightDrive(Rate);
            var b = MixLessonSongs.Sunrise(Rate);
            Volatile.Write(ref s_a, a);
            Volatile.Write(ref s_b, b);
        });
        if (s_player is not null) return;
        s_player = new ClipSwitchPlayer { CrossfadeMs = MixLessonRules.CompareCrossfadeMs };
        s_meter = new Meter(s_player);
        try
        {
            s_output = Playback.Audio.OpenLessonOutput(s_meter);
            s_output.Start();
        }
        catch (Exception e)
        {
            Log.Warn("mix", "[lesson] no output: " + e.Message);
            s_output = null;
        }
    }

    /// <summary>The lesson closed: stop, give the output back, put the music back as it was.</summary>
    public static void Release()
    {
        Stop();
        var output = s_output;
        if (output is not null) Log.Info("mix", "[lesson] output closed: " + Describe(output));
        s_output = null;
        s_player = null;
        s_meter = null;
        if (output is not null) Task.Run(() => { try { output.Dispose(); } catch (Exception) { } });
        if (s_pausedMusic) { s_pausedMusic = false; Playback.Resume("mix-lesson"); }
    }

    /// <summary>The chapter's pair: what you hear with its layer (the finished mix in the take-apart) and without it (the hard cut), and
    /// which one sounds now.</summary>
    public static (MixLessonView With, MixLessonView Without, bool SelectWith) Pair(in MixLessonState s)
    {
        if (s.Stage == MixLessonStage.Apart)
        {
            var finished = s with { Phase = MixLessonPhase.Explode };
            return (MixLesson.ViewOf(MixLesson.MixOf(in finished, false)), MixLesson.ViewOf(MixLesson.MixOf(in s, true)), s.Phase == MixLessonPhase.Explode);
        }
        var with = MixLesson.ViewOf(MixLesson.MixOf(in s, false));
        if (!MixLesson.HasCompare(in s)) return (with, with, true);
        return (with, MixLesson.ViewOf(MixLesson.MixOf(in s, true)), !s.Before);
    }

    /// <summary>Play the chapter's stretch once (the whole view), on the version the comparison shows.</summary>
    public static void Play()
    {
        Prepare();
        if (Playback.IsPlaying.Peek()) { Playback.Pause("mix-lesson"); s_pausedMusic = true; }
        var s = MixLesson.State.Peek();
        var (with, without, selectWith) = Pair(in s);
        (s_withKey, s_withoutKey, s_selectWith) = (with.TakeKey, without.TakeKey, selectWith);
        s_meter?.Reset();
        if (s_output is { } output && output.State.Peek() != AudioDeviceState.Running)
            Log.Warn("mix", "[lesson] play while the output is not running: " + Describe(output));
        MixLesson.Playing.Value = true;
        int request = ++s_request;
        s_pending++;
        Render(with, without, (a, b) =>
        {
            s_pending--;
            if (request != s_request || s_player is not { } player) return;
            player.SetTake(SlotWith, a);
            player.SetTake(SlotWithout, b);
            player.Play(s_selectWith ? SlotWith : SlotWithout, MixLesson.V0, MixLesson.V1, loop: false);
        });
    }

    /// <summary>The lesson changed (a drag, the switch, a chapter's beat): while it plays, the new takes crossfade in at the playhead and the
    /// switch flips there; at rest, the chapter's takes are rendered ahead so Play sounds at once.</summary>
    public static void Sync()
    {
        var s = MixLesson.State.Peek();
        var (with, without, selectWith) = Pair(in s);
        if (s_player is not { Playing: true } || !MixLesson.Playing.Peek())
        {
            if (MixLesson.IsOpen.Peek()) { _ = Job(with); _ = Job(without); }
            return;
        }
        if (with.TakeKey != s_withKey || without.TakeKey != s_withoutKey)
        {
            (s_withKey, s_withoutKey) = (with.TakeKey, without.TakeKey);
            int request = s_request;
            Render(with, without, (a, b) =>
            {
                if (request != s_request || s_player is not { } player) return;
                player.SetTake(SlotWith, a);
                player.SetTake(SlotWithout, b);
            });
        }
        if (selectWith != s_selectWith)
        {
            s_selectWith = selectWith;
            s_player.Select(selectWith ? SlotWith : SlotWithout);
        }
    }

    static string Describe(AuxAudioOutput o)
    {
        var st = o.Stats;
        return $"state={o.State.Peek()} opens={st.Opens} rate={st.SampleRate} ch={st.Channels} blocks={st.Blocks} underruns={st.Underruns} peak={(s_meter?.Peak ?? 0f):0.###}";
    }

    /// <summary>The output's tap: hands each block to the player and keeps the loudest sample since the last <see cref="Reset"/> (aux thread;
    /// allocation-free).</summary>
    sealed class Meter(ClipSwitchPlayer player) : IAuxAudioGenerator
    {
        int _peakBits;

        public float Peak => BitConverter.Int32BitsToSingle(Volatile.Read(ref _peakBits));

        public void Reset() => Volatile.Write(ref _peakBits, 0);

        public void Render(Span<float> interleaved, int frames, in AuxBlock block)
        {
            player.Render(interleaved, frames, in block);
            float peak = Peak;
            foreach (float x in interleaved[..(frames * Math.Max(1, block.Channels))]) peak = MathF.Max(peak, MathF.Abs(x));
            Volatile.Write(ref _peakBits, BitConverter.SingleToInt32Bits(peak));
        }
    }

    public static void Stop()
    {
        if (s_output is { } output && MixLesson.Playing.Peek()) Log.Info("mix", "[lesson] stop: " + Describe(output));
        s_request++;
        s_player?.Stop();
        if (MixLesson.Playing.Peek()) MixLesson.Playing.Value = false;
        MixLesson.Playhead.Value = float.NaN;
    }

    // ── takes ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One take as the inspector's `lesson` verb reports it.</summary>
    public readonly record struct TakeState(string Key, string State, double Seconds, double Start, double Peak, long RenderMs, string Error);

    static readonly Dictionary<string, long> s_renderMs = new(StringComparer.Ordinal);

    /// <summary>The takes known now (the inspector): pending, rendered (length, start, peak, ms) or failed (why). UI thread.</summary>
    public static List<TakeState> Takes()
    {
        var list = new List<TakeState>(s_jobs.Count);
        foreach (var (key, job) in s_jobs)
        {
            if (job.IsCompletedSuccessfully)
            {
                var c = job.Result;
                float peak = 0f;
                foreach (float x in c.Samples) peak = MathF.Max(peak, MathF.Abs(x));
                long ms;
                lock (s_renderMs) ms = s_renderMs.GetValueOrDefault(key);
                list.Add(new TakeState(key, "rendered", c.Seconds, c.StartSeconds, peak, ms, ""));
            }
            else if (job.IsFaulted) list.Add(new TakeState(key, "failed", 0, 0, 0, 0, job.Exception?.GetBaseException().ToString() ?? ""));
            else list.Add(new TakeState(key, "pending", 0, 0, 0, 0, ""));
        }
        return list;
    }

    /// <summary>Block (wall time) until every take in flight is done or <paramref name="ms"/> passed (the inspector's `lesson wait=`).</summary>
    public static void WaitForTakes(int ms)
    {
        var tasks = new List<Task>(s_jobs.Values);
        if (s_making is { } making) tasks.Add(making);
        try { Task.WaitAll(tasks.ToArray(), ms); }
        catch (AggregateException) { }
    }

    /// <summary>The take of <paramref name="view"/>: cached by its key, rendered once on a worker (a failed render is tried again next time).</summary>
    static Task<AudioClip> Job(MixLessonView view)
    {
        string key = view.TakeKey;
        if (s_jobs.TryGetValue(key, out var job) && !job.IsFaulted && !job.IsCanceled) return job;
        var making = s_making ?? Task.CompletedTask;
        job = Task.Run(async () =>
        {
            await making.ConfigureAwait(false);
            if (Volatile.Read(ref s_a) is not { } a || Volatile.Read(ref s_b) is not { } b) throw new InvalidOperationException("the songs were not made");
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var clip = Take(view, a, b);
            long took = (long)System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            lock (s_renderMs) s_renderMs[key] = took;
            Log.Info("mix", $"[lesson] take {key} rendered in {took} ms");
            return clip;
        });
        if (!s_jobs.ContainsKey(key)) s_order.Enqueue(key);
        s_jobs[key] = job;
        while (s_order.Count > MixLessonRules.CachedTakes) s_jobs.Remove(s_order.Dequeue());
        return job;
    }

    static void Render(MixLessonView view, MixLessonView other, Action<AudioClip, AudioClip> done)
    {
        var first = Job(view);
        var second = Job(other);
        if (first.IsCompletedSuccessfully && second.IsCompletedSuccessfully)
        {
            done(first.Result, second.Result);
            return;
        }
        Task all = Task.WhenAll(first, second);
        all.ContinueWith(t => Playback.ToUi(() =>
        {
            if (t.IsFaulted || t.IsCanceled)
            {
                // A take that cannot be made plays nothing: the play ends as if it had played (the ticker clears it).
                Log.Warn("mix", "[lesson] take failed: " + t.Exception?.GetBaseException().Message);
                s_pending = Math.Max(0, s_pending - 1);
                return;
            }
            done(first.Result, second.Result);
        }), TaskScheduler.Default);
    }

    /// <summary>A view's take rendered now on the calling thread (the inspector's WAV export): null until the songs are made.</summary>
    internal static AudioClip? RenderNow(MixLessonView view)
    {
        Prepare();
        try { s_making?.Wait(10_000); } catch (AggregateException) { return null; }
        return Volatile.Read(ref s_a) is { } a && Volatile.Read(ref s_b) is { } b ? Take(view, a, b) : null;
    }

    static long F(double seconds) => (long)Math.Round(seconds * Rate);

    /// <summary>One take: the view rendered through the engine's mixer over the stretch every act plays from (bar 4 less a second of pre-roll,
    /// so the filters and the echo are settled, to the end of the view), as a clip placed at that time (worker thread).</summary>
    internal static AudioClip Take(MixLessonView v, float[] songA, float[] songB)
    {
        var mix = new OfflineMixer(Rate, Channels);
        double origin = MixLesson.V0 - MixLessonRules.PreRoll, end = MixLesson.V1 + Tail;
        long R(double t) => F(t - origin);
        const int n = MixLessonRules.TablePoints;

        double bars = v.Values.Bars, ov0 = MixLesson.Ov0(bars), ov1 = MixLesson.Ov1(bars), echoAt = MixLesson.EchoAt(bars);
        // Night Drive: its gain over its own length (it is over when the overlap ends), its EQ (the swap) and its closing filter.
        double aEnd = ov1;
        var gainA = Table(n, origin, aEnd, t => GainA(t, in v));
        var autoA = Automation(v, outgoing: true, origin, end, origin, echo: false);
        var a = new MemoryAudioSource(songA, Channels);
        a.SeekFrame(F(origin));
        mix.AddVoice(a, GainEnvelope.FromCurve(FadeKind.Out, 0, (int)R(aEnd), gainA), 0, autoA);

        // The echo: Night Drive's last half beat, pre-fader (filtered as the song is), into the echo's wet only.
        if (v.Has(MixLessonLayer.Echo))
        {
            var gate = Table(n, origin, aEnd, t => t >= echoAt && t < echoAt + MixLesson.Beat * 0.5 ? 1f : 0f);
            var autoE = Automation(v, outgoing: true, origin, end, origin, echo: true);
            var e = new MemoryAudioSource(songA, Channels);
            e.SeekFrame(F(origin));
            mix.AddVoice(e, GainEnvelope.FromCurve(FadeKind.In, 0, (int)R(aEnd), gate), 0, autoE);
        }

        // Sunrise: from where the overlap starts, its gain, its lows coming in at the swap, and (beatmatched) Night Drive's tempo until the
        // overlap ends.
        {
            var gainB = Table(n, ov0, end, t => GainB(t, in v));
            var autoB = Automation(v, outgoing: false, ov0, end, origin, echo: false);
            VoiceRatePlan? rate = null;
            if (v.Has(MixLessonLayer.Tempo) && Math.Abs(v.Values.Bpm - MixLesson.BpmB) > 1e-3)
            {
                double r = v.Values.Bpm / MixLesson.BpmB;
                rate = VoiceRatePlan.Glide(r, R(ov1), 1.0, Math.Abs(1 - r) / MixLessonRules.GlideSteps, F(MixLesson.Glide / MixLessonRules.GlideSteps));
            }
            mix.AddVoice(new MemoryAudioSource(songB, Channels), GainEnvelope.FromCurve(FadeKind.In, R(ov0), (int)F(end - ov0), gainB),
                R(ov0), autoB, rate);
        }

        var pcm = mix.Render((int)R(end));
        // The master: a little headroom and a soft knee, so two songs at full level never clip.
        for (int i = 0; i < pcm.Length; i++) pcm[i] = MathF.Tanh(pcm[i] * MixLessonRules.MasterGain);
        return new AudioClip(pcm, Channels, Rate, origin);
    }

    static float[] Table(int points, double from, double to, Func<double, float> f)
    {
        var t = new float[points];
        for (int i = 0; i < points; i++) t[i] = f(from + (to - from) * i / (points - 1));
        return t;
    }

    /// <summary>A layer's automation on one side (null when nothing moves): the bass swap on the 3-band EQ, the closing low-pass (Night
    /// Drive), the echo (its own voice).</summary>
    static VoiceAutomation? Automation(MixLessonView v, bool outgoing, double from, double to, double origin, bool echo)
    {
        const int n = MixLessonRules.TablePoints;
        var view = v;
        EqLaneSpec? eq = null;
        if (v.Has(MixLessonLayer.Bass))
        {
            var low = Table(n, from, to, t => Db(outgoing ? 1f - Swap(t, in view) : Swap(t, in view)));
            eq = new EqLaneSpec(low, ReadOnlyMemory<float>.Empty, ReadOnlyMemory<float>.Empty) { Slope = MixLessonRules.EqSlope };
        }
        SweepPoint[]? sweep = null;
        if (outgoing && v.Has(MixLessonLayer.Filter))
        {
            double ov0 = MixLesson.Ov0(v.Values.Bars);
            sweep = new SweepPoint[n];
            for (int i = 0; i < n; i++)
            {
                double t = from + (to - from) * i / (n - 1);
                sweep[i] = t <= ov0 ? new SweepPoint(SweepPoint.Bypass, (float)MixLesson.FilterHigh, 0.707f)
                    : new SweepPoint(SweepPoint.LowPass, (float)Cutoff(t, in view), MixLessonRules.FilterQ);
            }
        }
        DelayLaneSpec? delay = null;
        if (echo)
        {
            float feedback = (float)Math.Pow(MixLessonRules.EchoFloor, 1.0 / Math.Max(1, v.Values.Repeats));
            delay = new DelayLaneSpec((int)F(MixLesson.Delay), new float[] { 1f, 1f })
            {
                Feedback = Math.Min(DelayLaneSpec.MaxFeedback, feedback), HighCutHz = MixLessonRules.EchoHighCutHz, Law = DryWetLaw.EqualPower,
            };
        }
        if (eq is null && sweep is null && delay is null) return null;
        return VoiceAutomation.Build(new VoiceAutomationSpec(Rate, F(from - origin), (int)F(to - from))
        {
            Eq = eq, Sweep = sweep ?? ReadOnlyMemory<SweepPoint>.Empty, Echo = delay, Channels = Channels,
        });
    }

    static float Db(float g) => g <= 1e-4f ? float.NegativeInfinity : 20f * MathF.Log10(g);

    static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    /// <summary>The bass hand-over at <paramref name="t"/>: 0 (Night Drive's lows) → 1 (Sunrise's), over 120 ms around the swap.</summary>
    static float Swap(double t, in MixLessonView v) => (float)Smooth((t - v.Values.SwapAt + 0.06) / 0.12);

    /// <summary>Night Drive's low-pass at <paramref name="t"/> (Hz): open until the overlap, closing on a log scale to the value by its end.</summary>
    static double Cutoff(double t, in MixLessonView v)
    {
        double ov0 = MixLesson.Ov0(v.Values.Bars), ov1 = MixLesson.Ov1(v.Values.Bars);
        if (t <= ov0) return MixLesson.FilterHigh;
        double x = Math.Clamp((t - ov0) / (ov1 - ov0), 0, 1);
        return MixLesson.FilterHigh * Math.Pow(v.Values.Cutoff / MixLesson.FilterHigh, x);
    }

    /// <summary>Night Drive's level at <paramref name="t"/>: the equal-power fade, or (volume off, or no fade) a hard cut on bar 7.</summary>
    internal static float GainA(double t, in MixLessonView v)
    {
        if (t >= MixLesson.Ov1(v.Values.Bars)) return 0f;
        double s = v.Values.FadeStart, e = 2 * MixLesson.Mid - s;
        if (!v.Has(MixLessonLayer.Volume) || e - s < 1e-3) return t < MixLesson.Mid ? 1f : 0f;
        return t <= s ? 1f : t >= e ? 0f : (float)Math.Cos((t - s) / (e - s) * Math.PI / 2);
    }

    /// <summary>Sunrise's level at <paramref name="t"/>.</summary>
    internal static float GainB(double t, in MixLessonView v)
    {
        if (t < MixLesson.Ov0(v.Values.Bars)) return 0f;
        double s = v.Values.FadeStart, e = 2 * MixLesson.Mid - s;
        if (!v.Has(MixLessonLayer.Volume) || e - s < 1e-3) return t >= MixLesson.Mid ? 1f : 0f;
        return t <= s ? 0f : t >= e ? 1f : (float)Math.Sin((t - s) / (e - s) * Math.PI / 2);
    }
}

public static partial class Playback
{
    public static partial class Audio
    {
        /// <summary>The lesson's aux output (Entities/Mix.Lesson.Audio.cs): opened by the music's own rule at every open and reopen (the chosen
        /// output when it opens, else the Windows default), so it sounds wherever the music would: a chosen output that is unplugged or missing
        /// falls back to the default as the music does, instead of waiting on an endpoint that never opens. Under `--fake` the outputs roster
        /// is a fixture (its ids open nothing): the Windows default. The paced silent endpoint headless. Not started.</summary>
        internal static AuxAudioOutput OpenLessonOutput(IAuxAudioGenerator generator)
        {
            if (s_forceSilent) return OpenAux("", generator);
            return new AuxAudioOutput(static () => OpenByTheRule(LessonFormat, s_fakeOutputs ? null : s_outputTarget, "the lesson plays").Endpoint,
                generator, new FluentGpu.Windows.Wasapi.MmcssProAudio());
        }

        /// <summary>The format the lesson's output asks for (the device converts).</summary>
        static readonly MixFormat LessonFormat = new(MixLessonAudio.Rate, MixLessonAudio.Channels);
    }
}
