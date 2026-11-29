// ── Screens/Diagnostics.Inspect.Lesson.cs ────────────────────────────────────────────────────────────────────────────
// the `lesson` verb (#48 Mix, Learn Mix, Entities/Mix.Lesson.cs): the lesson's state and its audio, and its verbs on demand.
//
//   lesson [do=status|open|close|go|next|set|compare|play|stop|bars|preset|key|bpm|sheet|closesheet|wav] [wait=5000]
//       status (no mount needed): the chapter, the take-apart's beat, the values, the targets, the overlap, the preset, Sunrise's key and
//       tempo, what plays and the playhead, the output (its state, opens, rate, blocks written, underruns, the loudest sample it was handed
//       since the last play), every take (its view key, rendered, its length and start, its peak, a failure's message)
//       open / close: the dialog over the current page; go stage= step=; next (the primary action); set layer= v= (a value 0..1, as a drag
//       lands it); compare before=true|false; play / stop; bars dir=±1; preset id=-1|1..22; key camelot=1..24; bpm dir=±1;
//       sheet tab=0|1 (the tempo and key sheet over the lesson); closesheet; wav out=<folder> (the open chapter's pair as with.wav and
//       without.wav, 32-bit float). The acting verbs need a mount and settle after themselves.
//       wait= first blocks (wall time) until the takes in flight are rendered (the inspector's frames run faster than the wall clock).
//
// Role: SHELL (diagnostics)

using FluentGpu.Media;

namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        /// <summary>`lesson {do} …`.</summary>
        string LessonVerb(int id, string name, Inspect.Args a)
        {
            string act = a.Str("do").ToLowerInvariant();
            if (act.Length == 0) act = "status";
            if (act is not ("status" or "wav") && _shell is null) return Inspect.Reply.Fail(id, name, "lesson do=" + act + " needs a mount (mount first)");
            switch (act)
            {
                case "status": case "wav": break;
                case "open":
                    if (Controls.IsNullOverlay(Track.DrawerOverlay)) return Inspect.Reply.Fail(id, name, "the shell's overlay host is not bound yet (run frames 30 and try again)");
                    MixLesson.Open();
                    break;
                case "close": MixLessonChrome.Showing?.Close(); break;
                case "go":
                    if (!Enum.TryParse<MixLessonStage>(a.Str("stage"), true, out var stage)) return Inspect.Reply.Fail(id, name, "stage= intro|songs|apart|build|overlap|presets|done");
                    MixLesson.GoTo(stage, a.Int("step", 0));
                    break;
                case "next": MixLesson.Next(); break;
                case "set":
                {
                    var s = MixLesson.State.Peek();
                    int layer = a.Int("layer", s.Step);
                    MixLesson.SetVal(layer, MixLessonPicture.Snap(layer, a.Float("v", 1f)));
                    break;
                }
                case "compare": MixLesson.Compare(a.Bool("before", true)); break;
                case "play": if (!MixLesson.Playing.Peek()) MixLesson.TogglePlay(); break;
                case "stop": if (MixLesson.Playing.Peek()) MixLesson.TogglePlay(); break;
                case "bars": MixLesson.StepBars(a.Int("dir", 1)); break;
                case "preset": MixLesson.PickPreset((sbyte)a.Int("id", -1)); break;
                case "key": MixLesson.SetKey((byte)a.Int("camelot", MixLesson.KeyBStart)); break;
                case "bpm": MixLesson.StepBpm(a.Int("dir", 1)); break;
                case "sheet":
                    if (Controls.IsNullOverlay(Track.DrawerOverlay)) return Inspect.Reply.Fail(id, name, "the shell's overlay host is not bound yet");
                    MixTempoKey.OpenFromLesson(Track.DrawerOverlay!, a.Int("tab", 0));
                    break;
                case "closesheet": MixTempoKey.Showing?.Close(); break;
                default: return Inspect.Reply.Fail(id, name, "do= status|open|close|go|next|set|compare|play|stop|bars|preset|key|bpm|sheet|closesheet|wav");
            }
            int wait = a.Int("wait", 0);
            if (wait > 0) MixLessonAudio.WaitForTakes(wait);
            List<string> written = act == "wav" ? WriteTakes(a.Str("out")) : [];
            if (act is not ("status" or "wav")) return Settled(id, name, a, w => LessonBody(w, written));
            return Inspect.Reply.Ok(id, name, w => LessonBody(w, written));
        }

        static void LessonBody(System.Text.Json.Utf8JsonWriter w, List<string> written)
        {
            var s = MixLesson.State.Peek();
            var takes = MixLessonAudio.Takes();
            w.WriteBoolean("open", MixLesson.IsOpen.Peek());
            w.WriteString("stage", s.Stage.ToString());
            w.WriteString("phase", s.Phase.ToString());
            w.WriteNumber("step", s.Step);
            w.WriteNumber("segment", s.Segment);
            w.WriteBoolean("before", s.Before);
            w.WriteNumber("bars", s.Bars);
            w.WriteNumber("preset", s.Preset);
            w.WriteString("keyB", Track.Format.CamelotLabel(s.KeyB) ?? "");
            w.WriteNumber("bpmB", s.BpmB);
            w.WriteBoolean("playing", MixLesson.Playing.Peek());
            w.WriteBoolean("sounding", MixLessonAudio.Sounding);
            w.WriteBoolean("pending", MixLessonAudio.Pending);
            w.WriteNumber("playheadMs", float.IsNaN(MixLesson.Playhead.Peek()) ? -1 : MixLesson.Playhead.Peek());
            if (MixLessonAudio.Output is { } o)
            {
                w.WriteStartObject("output");
                w.WriteString("state", o.State);
                w.WriteNumber("opens", o.Stats.Opens);
                w.WriteNumber("rate", o.Stats.SampleRate);
                w.WriteNumber("channels", o.Stats.Channels);
                w.WriteNumber("blocks", o.Stats.Blocks);
                w.WriteNumber("underruns", o.Stats.Underruns);
                w.WriteNumber("peak", Math.Round(o.Peak, 4));
                w.WriteEndObject();
            }
            w.WriteStartArray("layers");
            for (int l = 0; l < MixLesson.LayerCount; l++)
            {
                w.WriteStartObject();
                w.WriteString("name", ((MixLessonLayer)l).ToString());
                w.WriteNumber("v", Math.Round(s.Vals[l], 3));
                w.WriteBoolean("reached", s.IsReached(l));
                w.WriteBoolean("setForYou", (s.Auto & (1 << l)) != 0);
                w.WriteBoolean("off", s.IsOff(l));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            var v = MixLesson.ViewOf(MixLesson.MixNow(in s));
            w.WriteStartObject("sounds");
            w.WriteNumber("on", v.On);
            w.WriteNumber("fadeStartBar", Math.Round(MixLesson.BarOf(v.Values.FadeStart), 2));
            w.WriteNumber("swapBar", Math.Round(MixLesson.BarOf(v.Values.SwapAt), 2));
            w.WriteNumber("cutoffHz", Math.Round(v.Values.Cutoff, 1));
            w.WriteNumber("repeats", v.Values.Repeats);
            w.WriteNumber("bpm", v.Values.Bpm);
            w.WriteNumber("overlapBars", v.Values.Bars);
            w.WriteEndObject();
            w.WriteStartArray("takes");
            foreach (var t in takes)
            {
                w.WriteStartObject();
                w.WriteString("key", t.Key);
                w.WriteString("state", t.State);
                if (t.Seconds > 0)
                {
                    w.WriteNumber("seconds", Math.Round(t.Seconds, 3));
                    w.WriteNumber("startS", Math.Round(t.Start, 3));
                    w.WriteNumber("peak", Math.Round(t.Peak, 3));
                    w.WriteNumber("renderMs", t.RenderMs);
                }
                if (t.Error.Length > 0) w.WriteString("error", t.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            if (written.Count > 0)
            {
                w.WriteStartArray("wav");
                foreach (string f in written) w.WriteStringValue(f);
                w.WriteEndArray();
            }
        }

        /// <summary>The open chapter's pair as WAV files in <paramref name="dir"/> (a developer's ear on the takes).</summary>
        static List<string> WriteTakes(string dir)
        {
            var list = new List<string>();
            if (dir.Length == 0) return list;
            Directory.CreateDirectory(dir);
            var s = MixLesson.State.Peek();
            var (with, without, _) = MixLessonAudio.Pair(in s);
            foreach (var (label, view) in new[] { ("with", with), ("without", without) })
            {
                if (MixLessonAudio.RenderNow(view) is not { } clip) continue;
                string path = Path.Combine(dir, label + ".wav");
                WriteWav(path, clip);
                list.Add(path);
            }
            return list;
        }

        static void WriteWav(string path, AudioClip clip)
        {
            using var f = File.Create(path);
            using var bw = new BinaryWriter(f);
            int bytes = clip.Samples.Length * 4;
            bw.Write("RIFF"u8); bw.Write(36 + bytes); bw.Write("WAVE"u8);
            bw.Write("fmt "u8); bw.Write(16); bw.Write((short)3); bw.Write((short)clip.Channels); bw.Write(clip.SampleRate);
            bw.Write(clip.SampleRate * clip.Channels * 4); bw.Write((short)(clip.Channels * 4)); bw.Write((short)32);
            bw.Write("data"u8); bw.Write(bytes);
            foreach (float x in clip.Samples) bw.Write(x);
        }
    }
}
