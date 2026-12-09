// ── Offline/Offline.Fixture.Shows.cs ─────────────────────────────────────────────────────────────────────────────────
// Offline.FixtureShows: the fixture offline provider's shows (the new-episode policy's source, M6)
//
// Role: PROVIDER (developer mode and `--inspect` only; offline-app-behaviour-implementation.md section 14.4, run V20)
//
//   catalogue  fixture:show:<n> (n 1..99), followed. It starts with five episodes, fixture:episode:<n*1000+1> ..
//              <n*1000+5>, a week apart, the newest published a day before the show was first read. The fixture provider
//              (Offline.Fixture.cs) already plans, moves and commits fixture:episode:<k> as a single-episode collection.
//   publish    `offline do=show publish=2`: the next numbers, published now on the manager's clock (a millisecond apart, so
//              they keep their order).
//   played     `offline do=show played=<episode> [on=false]`: marked played now on the manager's clock (or unplayed).
//   kept in    <offline folder>\offline-fixture-shows.tsv (show, number, published, played), so a restart reads the same show.
//
// Nothing here is service-specific. It asserts nothing.

using System.Globalization;
using System.Text;

namespace Wavee;

internal static partial class Offline
{
    internal sealed class FixtureShows : IShowSource
    {
        const string Prefix = "fixture:show:";
        const long DayMs = 24L * 60 * 60 * 1000;
        const int Starting = 5;

        public static FixtureShows Instance { get; } = new();

        readonly Lock _gate = new();
        // show number → its episodes (number, published, played), oldest first. Under _gate.
        readonly Dictionary<int, List<(int Number, long PublishedUtcMs, long PlayedUtcMs)>> _shows = [];
        bool _loaded;

        FixtureShows() { }

        static string FilePath => Path.Combine(Platform.LocalFolder, "Offline", "offline-fixture-shows.tsv");

        static bool TryShow(string show, out int n)
        {
            n = 0;
            return show.StartsWith(Prefix, StringComparison.Ordinal)
                   && int.TryParse(show.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n is >= 1 and <= 99;
        }

        static ItemKey EpisodeKey(int number) => new(string.Create(CultureInfo.InvariantCulture, $"fixture:episode:{number}"));

        static bool TryEpisode(ItemKey item, out int show, out int number)
        {
            show = 0; number = 0;
            const string p = "fixture:episode:";
            string v = item.Value ?? "";
            if (!v.StartsWith(p, StringComparison.Ordinal) || !int.TryParse(v.AsSpan(p.Length), NumberStyles.None, CultureInfo.InvariantCulture, out number)) return false;
            show = number / 1000;
            return show is >= 1 and <= 99;
        }

        public bool Handles(string show) => TryShow(show, out _);

        /// <summary>The fixture's shows are followed.</summary>
        public bool Follows(string show) => TryShow(show, out _);

        public IReadOnlyList<ShowEpisode> Episodes(string show)
        {
            if (!TryShow(show, out int n)) return [];
            lock (_gate)
            {
                List<(int Number, long PublishedUtcMs, long PlayedUtcMs)> list = ShowOf(n);
                var episodes = new ShowEpisode[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    var e = list[list.Count - 1 - i];                                      // newest first
                    episodes[i] = new ShowEpisode(EpisodeKey(e.Number), string.Create(CultureInfo.InvariantCulture, $"Episode {e.Number}"),
                        e.PublishedUtcMs, e.PlayedUtcMs > 0, e.PlayedUtcMs, Video: false);
                }
                return episodes;
            }
        }

        /// <summary>Publish <paramref name="count"/> new episodes now; their keys, oldest first.</summary>
        public IReadOnlyList<ItemKey> Publish(string show, int count)
        {
            if (!TryShow(show, out int n)) throw new InvalidOperationException("fixture: no show '" + show + "' (fixture:show:<1..99>)");
            var made = new List<ItemKey>(count);
            lock (_gate)
            {
                List<(int Number, long PublishedUtcMs, long PlayedUtcMs)> list = ShowOf(n);
                long now = NowUtcMs;
                for (int i = 0; i < count; i++)
                {
                    int number = list[^1].Number + 1;
                    if (number >= (n + 1) * 1000) throw new InvalidOperationException("fixture: show " + n.ToString(CultureInfo.InvariantCulture) + " is full");
                    list.Add((number, Math.Max(now + i, list[^1].PublishedUtcMs + 1), 0));
                    made.Add(EpisodeKey(number));
                }
                Save();
            }
            return made;
        }

        /// <summary>Mark an episode played now (or unplayed).</summary>
        public void SetPlayed(ItemKey item, bool played)
        {
            if (!TryEpisode(item, out int show, out int number)) throw new InvalidOperationException("fixture: '" + item + "' is not a fixture show's episode");
            lock (_gate)
            {
                List<(int Number, long PublishedUtcMs, long PlayedUtcMs)> list = ShowOf(show);
                int at = list.FindIndex(e => e.Number == number);
                if (at < 0) throw new InvalidOperationException("fixture: '" + item + "' is not published");
                list[at] = list[at] with { PlayedUtcMs = played ? Math.Max(1, NowUtcMs) : 0 };
                Save();
            }
        }

        /// <summary>The show's list, made (and kept) on its first read. Under _gate.</summary>
        List<(int Number, long PublishedUtcMs, long PlayedUtcMs)> ShowOf(int n)
        {
            if (!_loaded) Load();
            if (_shows.TryGetValue(n, out var list)) return list;
            long newest = NowUtcMs - DayMs;
            list = new List<(int, long, long)>(Starting + 4);
            for (int i = 0; i < Starting; i++) list.Add((n * 1000 + 1 + i, newest - (Starting - 1 - i) * 7 * DayMs, 0));
            _shows[n] = list;
            Save();
            return list;
        }

        void Load()
        {
            _loaded = true;
            _shows.Clear();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] p = line.Split('\t');
                    if (p.Length != 4 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out int show)
                        || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                        || !long.TryParse(p[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long published)
                        || !long.TryParse(p[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long played)) continue;
                    if (!_shows.TryGetValue(show, out var list)) _shows[show] = list = [];
                    list.Add((number, published, played));
                }
                foreach (var list in _shows.Values) list.Sort(static (a, b) => a.Number.CompareTo(b.Number));
            }
            catch (IOException ex)
            {
                Log.Warn("offline-fixture", "shows: not read: " + ex.Message);
            }
        }

        void Save()
        {
            var text = new StringBuilder();
            foreach (var (show, list) in _shows.OrderBy(static p => p.Key))
                foreach (var e in list)
                    text.Append(CultureInfo.InvariantCulture, $"{show}\t{e.Number}\t{e.PublishedUtcMs}\t{e.PlayedUtcMs}\n");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, text.ToString());
                File.Move(temp, FilePath, overwrite: true);
            }
            catch (IOException ex)
            {
                Log.Warn("offline-fixture", "shows: not kept: " + ex.Message);
            }
        }
    }
}
