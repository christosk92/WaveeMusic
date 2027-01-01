// ── Themes/Classic/Structure/Views/Player/ClassicWaveRail.cs — Wavee Classic's progress wave, in both players ───────────────
//
// The played part is a calm wave that drifts while the music plays and lies flat while it is paused; a rounded pill is its head and a plain track what
// is still to come. The gesture and the tips are the player bar's own (`PlayerRailPointer.Band`); a stream with nothing to rewind and the line along a
// window's foot are the shared flat line (`CommonPlayerRail`).
//
// THE WAVE IS SAMPLED, never re-rendered: a series element per stretch of the line reads a reused buffer that a slow interval refills (so many times a
// second, not per frame), the played width and the head ride the host's transforms. Off screen, under reduced motion and while paused nothing ticks.

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

using C = Wavee.Themes.Classic.ClassicPlayerRules;

namespace Wavee.Themes.Classic;

internal static class ClassicWaveRail
{
    public static Element Draw(PlayerSeekRequest request)
    {
        var look = request.Form == PlayerSeekForm.Stage ? C.StageWave : C.MiniWave;
        return request.Form == PlayerSeekForm.Edge ? CommonPlayerRail.Edge(request)
             : request.Rail.Line ? CommonPlayerRail.Live(request, look.Track, 0.5f * look.Track)
             : Embed.Comp(new Props(request, look), static () => new Rail());
    }

    sealed record Props(PlayerSeekRequest Request, ClassicWaveLook Look);

    sealed class Rail : Component
    {
        readonly Signal<float> _width = new(0f);
        readonly Signal<int> _frame = new(0);
        readonly Signal<bool> _easing = new(false);
        readonly PlayerRailPointer _pointer;
        readonly Func<int> _stretchesNow;
        ClassicWaveLook _look = C.MiniWave;
        Stretch[] _stretches = [];
        float _swing = -1f, _phase, _easeFrom, _easeTo, _easeT;
        bool _playing;
        Prop<Affine2D> _fill;
        Action? _drift, _ease;
        Prop<float> _trackW, _capShown;
        Prop<Affine2D> _capStart, _capEnd;

        public Rail()
        {
            _pointer = new PlayerRailPointer(w => _width.SetIfChanged(w));
            _stretchesNow = () => Math.Max(1, (int)MathF.Ceiling(_width.Value / StretchMax));
        }

        /// <summary>One series element holds so many samples: a longer line is drawn in stretches of this.</summary>
        float StretchMax => (SeriesSpec.MaxSamples - 1) * _look.Step;

        public override Element Render()
        {
            var p = UseProps<Props>();
            var (rail, colours, look) = (p.Request.Rail, p.Request.Colours, p.Look);
            var host = rail.Host;
            bool drawn = rail.Enabled || rail.Pending;
            bool playing = host.Playing.Value && drawn;
            if (_drift is null) Wire(host, look);
            if (_swing < 0f) { _swing = playing ? look.Swing : 0f; _playing = playing; }   // the first frame shows the state as it is

            // Play and pause ease the swing to its new size (at once under reduced motion).
            UseLayoutEffect(() =>
            {
                if (playing == _playing) return;
                _playing = playing;
                (_easeFrom, _easeTo, _easeT) = (_swing, playing ? _look.Swing : 0f, 0f);
                if (Motion.ReducedMotion) { _swing = _easeTo; _frame.Value = _frame.Peek() + 1; return; }
                _easing.Value = true;
            }, DepKey.From(playing));
            bool easing = _easing.Value;
            bool moves = UseIsActive().Value && !Motion.ReducedMotion;
            UseInterval(_ease!, C.EaseTickMs, enabled: easing);
            UseInterval(_drift!, look.TickMs, enabled: moves && playing && !easing);

            int stretches = UseComputed(_stretchesNow).Value;
            if (stretches != _stretches.Length)
            {
                _stretches = new Stretch[stretches];
                for (int i = 0; i < stretches; i++) _stretches[i] = new Stretch(this, i, stretches);
            }

            var played = CommonPlayerRail.Played(in colours, rail);
            var wave = new Element[stretches];
            for (int i = 0; i < stretches; i++) wave[i] = _stretches[i].Draw(look, played);
            var parts = new List<Element>(7)
            {
                new BoxEl
                {
                    AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.End, Height = look.Track, Width = _trackW, Corners = CornerRadius4.All(0.5f * look.Track),
                    Fill = colours.Line, HitTestVisible = false,
                },
                new BoxEl
                {
                    AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start, Height = look.Height, Direction = 0, HitTestVisible = false, RepaintBoundary = true, Children = wave,
                },
                // A series ends square, so a dot of the stroke's width sits on each end (at the start riding the wave's height).
                Cap(look, played, _capStart), Cap(look, played, _capEnd),
            };
            if (drawn)
                parts.Add(new BoxEl
                {
                    Width = look.HeadW, Height = look.HeadH * C.HeadHot, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start,
                    AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
                    Transform = host.ThumbTransform(look.HeadW), OnRealized = host.ThumbRealized,
                    Children = [Embed.Comp(new HeadProps(look, played, _pointer.Hot.Value), static () => new Head())],
                });
            return _pointer.Band(rail, CommonPlayerRailRules.BandOf(p.Request.Form), parts);
        }

        /// <summary>The binds and the ticks, built once: a mounted line keeps its host and its place.</summary>
        void Wire(ISeekRailHost host, ClassicWaveLook look)
        {
            _look = look;
            _fill = host.FillTransform;
            _trackW = Prop.Of(() => MathF.Max(0f, _width.Value - HeadX(_width.Value) - 0.5f * look.HeadW - look.TrackGap));
            _capShown = Prop.Of(() => WaveW(_width.Value) >= 1f ? 1f : 0f);
            _capStart = Prop.Of(() =>
            {
                _ = _frame.Value;
                return Affine2D.Translation(-0.5f * look.Stroke, -SwingAt(0f, WaveW(_width.Value)));
            });
            _capEnd = Prop.Of(() => Affine2D.Translation(WaveW(_width.Value) - 0.5f * look.Stroke, 0f));
            _drift = () =>
            {
                Drift(look.DriftStep);
                _frame.Value = _frame.Peek() + 1;
            };
            _ease = () =>
            {
                _easeT = MathF.Min(1f, _easeT + C.EaseTickMs / C.EaseMs);
                float left = 1f - _easeT;
                _swing = _easeFrom + (_easeTo - _easeFrom) * (1f - left * left * left);
                if (_playing) Drift(look.DriftStep * C.EaseTickMs / look.TickMs);
                _frame.Value = _frame.Peek() + 1;
                if (_easeT >= 1f) _easing.Value = false;
            };
        }

        void Drift(float step)
        {
            _phase += step;
            if (_phase >= _look.Period) _phase -= _look.Period;
        }

        BoxEl Cap(ClassicWaveLook look, ColorF ink, Prop<Affine2D> at) => new()
        {
            Width = look.Stroke, Height = look.Stroke, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Start, Corners = CornerRadius4.All(0.5f * look.Stroke),
            Fill = ink, Opacity = _capShown, Transform = at, HitTestVisible = false,
        };

        /// <summary>The head's middle: the played share of the line, a half head inside either end (as the host places it).</summary>
        float HeadX(float w) => Math.Clamp(w * _fill.Current().M11, 0.5f * _look.HeadW, MathF.Max(0.5f * _look.HeadW, w - 0.5f * _look.HeadW));

        /// <summary>The wave's own width.</summary>
        float WaveW(float w) => MathF.Max(0f, HeadX(w) - 0.5f * _look.HeadW - _look.WaveGap);

        /// <summary>The wave's height over the middle line at <paramref name="x"/> of a wave <paramref name="w"/> wide: it dies away over its last half
        /// wavelength, so it always meets the head on the middle line.</summary>
        float SwingAt(float x, float w)
        {
            float t = Math.Clamp((w - x) / (0.5f * _look.Period), 0f, 1f);
            return _swing * t * t * (3f - 2f * t) * MathF.Sin(2f * MathF.PI / _look.Period * (x + _phase));
        }

        /// <summary>A stretch of the wave: its own element over its own reused buffer.</summary>
        sealed class Stretch
        {
            readonly float[] _buffer = new float[SeriesSpec.MaxSamples];
            readonly Prop<float> _shownW;
            readonly Prop<SeriesSamples> _samples;
            uint _version;

            public Stretch(Rail rail, int index, int count)
            {
                _shownW = Prop.Of(() => Reach(rail, index, count).W);
                _samples = Prop.Of(() =>
                {
                    _ = rail._frame.Value;
                    var (from, w, all) = Reach(rail, index, count);
                    int n = w < 1f ? 0 : Math.Min(_buffer.Length, (int)MathF.Ceiling(w / rail._look.Step) + 1);
                    float step = n > 1 ? w / (n - 1) : 0f;
                    for (int i = 0; i < n; i++) _buffer[i] = Math.Clamp(0.5f + rail.SwingAt(from + i * step, all) / rail._look.Height, 0f, 1f);
                    return new SeriesSamples(_buffer, n, ++_version);
                });
            }

            /// <summary>Where this stretch starts, how much of it is played, and the whole wave's width.</summary>
            static (float From, float W, float All) Reach(Rail rail, int index, int count)
            {
                float line = rail._width.Value, all = rail.WaveW(line), each = line / count, from = index * each;
                return (from, Math.Clamp(all - from, 0f, each), all);
            }

            public Element Draw(ClassicWaveLook look, ColorF ink) => new BoxEl
            {
                Height = look.Height, Width = _shownW, Shrink = 0f, Direction = 0, HitTestVisible = false,
                Children =
                [
                    new SeriesEl
                    {
                        Samples = _samples, Shape = SeriesShape.Stroke, Thickness = look.Stroke, Baseline = 1f, Amplitude = 1f, Color = ink, AntiAlias = true, Grow = 1f, Height = look.Height,
                    },
                ],
            };
        }
    }

    sealed record HeadProps(ClassicWaveLook Look, ColorF Ink, bool Hot);

    /// <summary>The head: a rounded pill, a little taller under the pointer.</summary>
    sealed class Head : Component
    {
        bool _seen;

        public override Element Render()
        {
            var p = UseProps<HeadProps>();
            float to = p.Hot ? C.HeadHot : 1f, from = _seen ? (p.Hot ? 1f : C.HeadHot) : to;
            _seen = true;
            UseTransition(AnimChannel.ScaleY, from, to, C.HeadMs, Easing.FluentDecelerate, DepKey.From(p.Hot));
            return new BoxEl
            {
                Width = p.Look.HeadW, Height = p.Look.HeadH, Corners = CornerRadius4.All(0.5f * p.Look.HeadW), Fill = p.Ink, HitTestVisible = false,
                TransformOriginX = 0.5f, TransformOriginY = 0.5f, ScaleY = to,   // the size it rests at: a new song's colours draw it again
            };
        }
    }
}
