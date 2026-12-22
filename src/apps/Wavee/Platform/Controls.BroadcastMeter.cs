// ── Platform/Controls.BroadcastMeter.cs ─────────────────────────────────────────────────────────────────────────────────
// The FM radio preset's live meter: what the engine's broadcast processor does to the music right now.
//
// Role: CORE (an app control; the settings themes place it under the FM radio preset's strength)
//
//   plate      the curve's card plate (Fill / border / corners), lane-wide
//    ├ head    "Leveling +2 dB"  ·  "Treble limiting -1 dB"
//    └ bars    five columns, bass .. treble: a track that a bar HANGS from (a compressor's gain-reduction meter), its band
//              name and its dB under it
//
// The processor's readings (Playback.Audio.ReadBroadcastMeters) are polled once per frame by a FrameTicker that is mounted
// only while music plays or a bar is still falling back to rest, so a paused page wakes no frame. The engine reads at rest
// while no block renders (paused, or playing on another device), so the bars fall back rather than freeze. A tick writes signals only:
// each bar's fill is a bound Transform (a repaint, never a relayout) and each number a bound Text over cached strings (a dB
// change formats nothing), so a steady frame allocates nothing.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Media;
using FluentGpu.Signals;

namespace Wavee;

public static partial class Controls
{
    /// <summary>The FM radio preset's live meter (see the file header). <paramref name="isEnabled"/> false (the equalizer is off)
    /// greys it and stops it: the processor is not running then.</summary>
    public static Element BroadcastMeter(bool isEnabled)
        => Embed.Comp(new BroadcastMeterProps(isEnabled), static () => new BroadcastMeterCore());

    /// <inheritdoc cref="BroadcastMeter"/>
    public sealed record BroadcastMeterProps(bool IsEnabled);

    sealed class BroadcastMeterCore : Component
    {
        /// <summary>A full bar is this much compression (dB): Heavy runs about 7 dB on loud music, with room for peaks.</summary>
        const float RangeDb = 12f;
        /// <summary>A bar falls back this fast (dB/s) and drops at once: a compressor meter's ballistics.</summary>
        const float ReleaseDbPerS = 18f;
        const float TrackHeight = 64f, TrackWidth = 28f, Pad = 16f, NumberSize = 12f;
        const int Bands = BroadcastMeters.BandCount;
        const int DbMin = -24, DbMax = 24;

        /// <summary>"-24 dB" .. "+24 dB", built once: a number that changes picks a string, never formats one.</summary>
        static readonly string[] s_db = BuildDb();

        readonly FloatSignal[] _fill = new FloatSignal[Bands];   // 0..1 of the track, per band
        readonly Signal<int>[] _bandDb = new Signal<int>[Bands];
        readonly Signal<int> _levelDb = new(0), _limitDb = new(0);
        readonly Signal<bool> _settling = new(false);
        readonly float[] _shown = new float[Bands];
        readonly Action _tick;
        long _lastMs;

        public BroadcastMeterCore()
        {
            for (int b = 0; b < Bands; b++) { _fill[b] = new FloatSignal(0f); _bandDb[b] = new Signal<int>(0); }
            _tick = Tick;
        }

        static string[] BuildDb()
        {
            var s = new string[DbMax - DbMin + 1];
            for (int v = DbMin; v <= DbMax; v++) s[v - DbMin] = (v > 0 ? "+" : "") + v.ToString(System.Globalization.CultureInfo.InvariantCulture) + " dB";
            return s;
        }

        static string Db(int v) => s_db[Math.Clamp(v, DbMin, DbMax) - DbMin];

        public override Element Render()
        {
            var p = UsePropsOrDefault<BroadcastMeterProps>();
            bool enabled = p?.IsEnabled ?? false;
            bool run = enabled && (Playback.IsPlaying.Value || _settling.Value);   // subscribe: play/pause, and the fall back to rest after it
            if (!run) _lastMs = 0;

            var columns = new Element[Bands];
            for (int b = 0; b < Bands; b++) columns[b] = Column(b);
            return new BoxEl
            {
                Direction = 1, AlignSelf = FlexAlign.Stretch, MinWidth = 0f, Gap = 12f,
                Padding = Edges4.All(Pad), Corners = CornerRadius4.All(Radii.Card),
                Fill = Tok.FillCardDefault, BorderWidth = 1f, BorderColor = Tok.StrokeCardDefault,
                Opacity = enabled ? 1f : 0.58f,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.SpaceBetween, Gap = 16f, MinWidth = 0f,
                        Children =
                        [
                            Reading(Strings.Settings.Sound.StationLeveling, _levelDb),
                            Reading(Strings.Settings.Sound.StationTrebleLimit, _limitDb),
                        ],
                    },
                    new BoxEl { Direction = 0, Justify = FlexJustify.SpaceAround, MinWidth = 0f, Children = columns },
                    new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false, Children = run ? [Embed.Comp(() => new MeterFrames(_tick))] : [] },
                ],
            };
        }

        /// <summary>A labelled number in the head row.</summary>
        static Element Reading(string labelKey, Signal<int> db) => new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = 8f, Shrink = 1f, MinWidth = 0f,
            Children =
            [
                new TextEl(Loc.Get(labelKey)) { Case = R.Case.For(LabelKind.Label), Size = 14f, Color = Tok.TextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                new TextEl("") { Text = Prop.Of(() => Db(db.Value)), Size = NumberSize, FontFamily = "Cascadia Code", Color = Tok.TextSecondary, MaxLines = 1 },
            ],
        };

        /// <summary>One band: the track the bar hangs from, the band's name, its compression in dB.</summary>
        Element Column(int b)
        {
            FloatSignal fill = _fill[b];
            Signal<int> db = _bandDb[b];
            return new BoxEl
            {
                Direction = 1, AlignItems = FlexAlign.Center, Gap = 6f, MinWidth = 0f, Shrink = 1f,
                Children =
                [
                    new BoxEl
                    {
                        Width = TrackWidth, Height = TrackHeight, Shrink = 0f, ClipToBounds = true,
                        Corners = CornerRadius4.All(4f), Fill = Tok.FillSubtleSecondary,
                        Children =
                        [
                            // The bar hangs from the top: a full-height fill slid up out of the track by what it does not show.
                            new BoxEl
                            {
                                Width = TrackWidth, Height = TrackHeight, Fill = Tok.AccentDefault, HitTestVisible = false,
                                Transform = Prop.Of(() => Affine2D.Translation(0f, -(1f - fill.Value) * TrackHeight)),
                            },
                        ],
                    },
                    new TextEl(Loc.Get(BandKey(b))) { Case = R.Case.For(LabelKind.Label), Size = 12f, Color = Tok.TextSecondary, MaxLines = 1 },
                    new TextEl("") { Text = Prop.Of(() => Db(db.Value)), Size = NumberSize, FontFamily = "Cascadia Code", Color = Tok.TextSecondary, MaxLines = 1 },
                ],
            };
        }

        static string BandKey(int b) => b switch
        {
            0 => Strings.Settings.Sound.StationBass,
            1 => Strings.Settings.Sound.StationLowMid,
            2 => Strings.Settings.Sound.StationMid,
            3 => Strings.Settings.Sound.StationPresence,
            _ => Strings.Settings.Sound.StationTreble,
        };

        /// <summary>One frame: the processor's readings, weighted by how much of the program it processes (its on/off crossfade);
        /// at rest while no block renders. A bar drops at once and falls back at <see cref="ReleaseDbPerS"/>.</summary>
        void Tick()
        {
            long now = Environment.TickCount64;
            float dt = _lastMs == 0 ? 0f : Math.Clamp((now - _lastMs) / 1000f, 0f, 0.1f);
            _lastMs = now;
            BroadcastMeters m = Playback.Audio.ReadBroadcastMeters();   // at rest while no block renders (paused, elsewhere)
            float mix = Math.Clamp(m.Mix, 0f, 1f);
            float fall = ReleaseDbPerS * dt / RangeDb;
            bool moving = false;
            for (int b = 0; b < Bands; b++)
            {
                float target = Math.Clamp(-m.Band(b) * mix / RangeDb, 0f, 1f);
                float shown = target >= _shown[b] ? target : MathF.Max(target, _shown[b] - fall);
                _shown[b] = shown;
                if (shown > 0.002f) moving = true;
                if (MathF.Abs(shown - _fill[b].Peek()) > 0.0005f) _fill[b].Value = shown;
                int db = (int)MathF.Round(-shown * RangeDb);
                if (db != _bandDb[b].Peek()) _bandDb[b].Value = db;
            }
            int level = (int)MathF.Round(m.LevelingDb * mix);
            if (level != _levelDb.Peek()) _levelDb.Value = level;
            int limit = (int)MathF.Round(m.TrebleLimitDb * mix);
            if (limit != _limitDb.Peek()) _limitDb.Value = limit;
            if (moving != _settling.Peek()) _settling.Value = moving;   // keeps the ticker mounted until every bar is back at rest
        }

        sealed class MeterFrames(Action tick) : FrameTicker(tick);
    }
}
