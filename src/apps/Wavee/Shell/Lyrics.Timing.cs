// ── Shell/Lyrics.Timing.cs ──────────────────────────────────────────────────────────────
// a song whose lyrics run early or late: the reader moves all of its lines, half a second at a time
//
// Role: CORE
//
// ─────────────────────────────────────────────────────────────────�
// The correction belongs to the song and is remembered for it (the last `Remembered` songs). It never touches the document: every reader of the
// playback position for lyrics asks `Adjust` what the lyrics' own time is (the views' clock, the sung line over a visualizer, Verse, the mini player,
// the seek line's tip), and a tap on a line seeks to where the line now stands (`SeekTo`).

using FluentGpu.Signals;

namespace Wavee;

public static partial class Lyrics
{
    /// <summary>The reader's correction of a song's lyrics as a whole.</summary>
    public static class Timing
    {
        /// <summary>One step, the furthest a song's lines can be moved, and how many songs are remembered.</summary>
        public const int StepMs = 500, MaxMs = 10_000, Remembered = 200;

        static readonly Signal<int> s_epoch = new(0);
        static List<(EntityId Song, int Ms)>? s_songs;   // the last corrected song at the end
        static EntityId s_song;                          // the playing song's correction, as `Adjust` last read it
        static int s_ms, s_read = -1;

        /// <summary>The playing song's correction: + when its lines come later than the document says (reactive).</summary>
        public static int OffsetMs()
        {
            _ = s_epoch.Value;
            return Of(Playback.CurrentId.Value);
        }

        /// <summary>The lyrics' own time at <paramref name="positionMs"/> of the playing song. Asked on every frame: it allocates nothing.</summary>
        public static long Adjust(long positionMs)
        {
            int ms = Now();
            return ms == 0 ? positionMs : Math.Max(0L, positionMs - ms);
        }

        /// <summary>Where the song stands when the lyrics' own time is <paramref name="lyricsMs"/>: what a tap on a line seeks to.</summary>
        public static long SeekTo(long lyricsMs) => Math.Max(0L, lyricsMs + Now());

        /// <summary>The correction in force, unread by any effect.</summary>
        public static int Now()
        {
            var song = Playback.CurrentId.Peek();
            if (s_read != s_epoch.Peek() || song != s_song) (s_song, s_ms, s_read) = (song, Of(song), s_epoch.Peek());
            return s_ms;
        }

        /// <summary>Move the playing song's lines by <paramref name="deltaMs"/> more.</summary>
        public static void Nudge(int deltaMs)
        {
            var song = Playback.CurrentId.Peek();
            if (song.IsEmpty) return;
            int ms = Math.Clamp(Of(song) + deltaMs, -MaxMs, MaxMs);
            var songs = Songs();
            for (int i = songs.Count - 1; i >= 0; i--)
                if (songs[i].Song == song) songs.RemoveAt(i);
            if (ms != 0) songs.Add((song, ms));
            if (songs.Count > Remembered) songs.RemoveRange(0, songs.Count - Remembered);
            Platform.Settings.Set(Platform.Keys.LyricsTiming, Encode(songs));
            s_epoch.Value = s_epoch.Peek() + 1;
        }

        static int Of(EntityId song)
        {
            if (song.IsEmpty) return 0;
            foreach (var (id, ms) in Songs())
                if (id == song) return ms;
            return 0;
        }

        static List<(EntityId Song, int Ms)> Songs() => s_songs ??= Decode(Platform.Settings.Get(Platform.Keys.LyricsTiming));

        static string Encode(List<(EntityId Song, int Ms)> songs) => string.Join(' ', songs.Select(static s => s.Song + "=" + s.Ms.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        static List<(EntityId Song, int Ms)> Decode(string stored)
        {
            var songs = new List<(EntityId Song, int Ms)>();
            foreach (string part in stored.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int at = part.LastIndexOf('=');
                if (at > 0 && EntityId.TryParse(part.AsSpan(0, at), out var song)
                    && int.TryParse(part.AsSpan(at + 1), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int ms))
                    songs.Add((song, Math.Clamp(ms, -MaxMs, MaxMs)));
            }
            return songs;
        }
    }
}
