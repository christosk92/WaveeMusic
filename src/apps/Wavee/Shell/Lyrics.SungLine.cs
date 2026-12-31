// ── Shell/Lyrics.SungLine.cs ──────────────────────────────────────────────────────────────────────────────────────────────
// the line being sung, as a small line of text (the Home board's now-playing tile): the ONE store document, a line clock, and the caller's drawing
//
// Role: CORE HOST (it builds no element of its own: the theme's tile draws the line)
//
// It is a reading window, not the full view. Like the now-playing panel's reel (`PeekReel`) it plans no fetch of its own beyond `Store.Ensure`, reads
// the one document, and ticks a 100 ms line clock only while it shows, so a hidden one costs nothing. The active line is a signal: the drawer re-renders once
// per line.

using FluentGpu;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Lyrics
{
    /// <summary>The playing track's document as lines and an active index, drawn by <paramref name="draw"/> (re-pushed with the caller's render), ticking while
    /// <paramref name="visible"/> reads true.</summary>
    public static Element SungLine(Func<MiniLyricsFrame, Element> draw, Func<bool> visible)
        => Embed.Comp(new SungLineDraw(draw, visible), static () => new SungLineHost());

    sealed record SungLineDraw(Func<MiniLyricsFrame, Element> Draw, Func<bool> Visible);

    /// <summary>The track switch: one reel per track (its clock and its active line start fresh), keyed under an unkeyed box so the key holds.</summary>
    sealed class SungLineHost : Component
    {
        public override Element Render()
        {
            var d = UseProps<SungLineDraw>();
            var current = Playback.Current.Value;
            string trackId = current.Kind == EntityKind.Track && !current.IsNone ? Store.IdOf(new Track(current.Slot)) : "";
            // AI DJ (plan-dj §2.8): a narration has no lyrics; while the DJ talks its words are the reel's one line, a reel per narration.
            Doc? spoken = trackId.Length == 0 ? Spoken.Line(Spoken.Now()) : null;
            string key = spoken?.TrackId ?? trackId;
            return new BoxEl
            {
                Grow = 1f, Shrink = 1f, MinHeight = 0f, AlignSelf = FlexAlign.Stretch, Direction = 1, ClipToBounds = true, HitTestVisible = false,
                Children = [Embed.Comp(new SungLineReelProps(trackId, d.Draw, d.Visible, spoken), static () => new SungLineReel()) with { Key = "sung-line:" + key }],
            };
        }
    }

    sealed record SungLineReelProps(string TrackId, Func<MiniLyricsFrame, Element> Draw, Func<bool> Visible, Doc? Spoken = null);

    /// <summary>One track's reel: the document, the state, the line clock.</summary>
    sealed class SungLineReel : Component
    {
        const float TickMs = 100f;
        static readonly string[] s_none = [];

        readonly Signal<int> _active = new(0);
        Doc? _doc;
        Action? _tick;
        bool _seeded;

        public override Element Render()
        {
            var p = UseProps<SungLineReelProps>();
            string trackId = p.TrackId;
            var tick = _tick ??= Tick;
            UseLayoutEffect(() => { if (trackId.Length > 0) Store.Ensure(trackId); }, DepKey.Empty);
            _ = Store.Changed.Value;
            var doc = p.Spoken ?? (trackId.Length > 0 ? Store.Doc(trackId) : null);
            bool synced = PeekClock.ShouldShow(doc) && !SyncGate.SyncSuppressed(Playback.VideoActive.Value);
            _doc = synced ? doc : null;
            bool visible = p.Visible();
            UseInterval(tick, TickMs, enabled: synced && visible);
            UseLayoutEffect(() => { if (_doc is not null) Tick(); }, DepKey.From(synced));

            var state = doc is null ? MiniLyricsState.None
                : doc.Lines.Count == 0 ? MiniLyricsState.Instrumental
                : synced ? MiniLyricsState.Lines
                : MiniLyricsState.Unsynced;
            if (state == MiniLyricsState.Lines && !_seeded)
            {
                // Seed once, before the drawer mounts (nothing reads the signal yet), so one shown mid-song opens on the sung line.
                _seeded = true;
                _active.SetIfChanged(Math.Max(0, PeekClock.ActiveAndPeek(doc, PositionNow()).Active));
            }
            IReadOnlyList<string> lines = state is MiniLyricsState.Lines or MiniLyricsState.Unsynced ? TextsOf(doc!) : s_none;
            return p.Draw(new MiniLyricsFrame(state, lines, _active));
        }

        /// <summary>The lines' texts, built once per document publication.</summary>
        static string[] TextsOf(Doc doc)
        {
            var lines = doc.Lines;
            var texts = new string[lines.Count];
            for (int i = 0; i < texts.Length; i++) texts[i] = lines[i].Text;
            return texts;
        }

        static long PositionNow() => Shift.Adjust(Playback.Snap().Position(Playback.FrameNowMs()));

        void Tick()
        {
            if (_doc is not { } doc) return;
            int active = PeekClock.ActiveAndPeek(doc, PositionNow()).Active;
            _active.SetIfChanged(Math.Max(0, active));
        }
    }
}
