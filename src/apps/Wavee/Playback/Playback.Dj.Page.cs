// ── Playback/Playback.Dj.Page.cs ─────────────────────────────────────────────────────────────────────────────────────
// AI DJ: what the DJ's own page (Entities/Dj.Page.cs) reads of the session that the deck, the queue and the narration book do not keep:
//
//   the sets heard   one entry per set the deck reached today (the welcome is one), noted where the narration clock notes the deck
//                    moving (`Tick`): when it began (local time), its label (`station_subtitle`), the DJ's words for it (the welcome's,
//                    the intro or jump clip that led into it), three of its covers. Kept for today only, across DJ plays ("Earlier in
//                    this set"); nothing is persisted, so a restart begins the day's list again.
//   a pick           JumpCount moves when "Let DJ pick" moved the deck (wherever it was pressed: the page, a bar, Connect, the inspector)
//   a refusal        the status of the last session answer: a 403 or 404 is the service refusing the DJ to this account (country or
//                    plan; nothing tells the two apart), so the page says it once and calmly; any other failure (no answer, another
//                    status, no rows) is `Failed`, which a start may try again. Every answer logs one outcome line.
//   the caption      the SSML as runs: words, and the artists the DJ names (`<entity type="artist" uri="…">`) as links
//
// Role: SHELL (UI thread; CaptionRuns is PURE)

using System.Text;

using FluentGpu.Signals;

namespace Wavee;

public static partial class Playback
{
    public static partial class Dj
    {
        // ── a pick ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>How many times "Let DJ pick" moved the deck (<see cref="Jumps"/>, as a signal).</summary>
        public static readonly Signal<int> JumpCount = new(0) { DebugName = "dj.jumps" };

        // ── a refusal ────────────────────────────────────────────────────────────────────────────────────────────

        static volatile int s_sessionStatus;

        /// <summary>The last session answer was refused as a DJ the account does not have (403 / 404). UI thread.</summary>
        public static readonly Signal<bool> Refused = new(false) { DebugName = "dj.refused" };

        /// <summary>The last session answer FAILED another way: no answer (the network, the api queue), another status, or a session that
        /// listed no rows. Not the account's: a start may simply be tried again. UI thread.</summary>
        public static readonly Signal<bool> Failed = new(false) { DebugName = "dj.failed" };

        /// <summary>Moves on every session answer, whatever it said (a start's page waits for the one after its press).</summary>
        public static readonly Signal<int> Answers = new(0) { DebugName = "dj.answers" };

        /// <summary>The status of the session answer the api thread just fetched (0: no answer); read on the api thread right after the
        /// fetch, before the landing posts to the UI thread.</summary>
        internal static int SessionStatus => s_sessionStatus;

        /// <summary>The api thread is about to ask for a session: no status yet (an exception before any answer reads as 0, never as the
        /// last start's status).</summary>
        internal static void ClearSessionStatus() => s_sessionStatus = 0;

        /// <summary>A session answer settled (UI thread, after the api thread's fetch): <paramref name="status"/> (0 = none came) and the rows
        /// it listed decide <see cref="Refused"/> and <see cref="Failed"/>; <paramref name="what"/> names the resolve in the one line every
        /// answer logs.</summary>
        internal static void NoteSessionAnswer(string what, int status, int rows, int pages)
        {
            bool refused = status is 403 or 404, ok = status == 200 && rows > 0;
            if (ok) Log.Info("dj", what + " ok rows=" + rows + " pages=" + pages);
            else if (status == 200) Log.Warn("dj", what + " answered with no rows (pages=" + pages + ")");
            else if (status > 0) Log.Warn("dj", what + " refused (" + status + ")" + (refused ? ": the DJ is not on this account" : ""));
            else Log.Warn("dj", what + " failed: no answer");
            Refused.Value = refused;
            Failed.Value = !ok && !refused;
            Answers.Value++;
        }

        // ── the sets heard today ───────────────────────────────────────────────────────────────────────────────────

        /// <summary>One set the deck reached: its segment (<c>welcome</c> for the welcome), its label, when it began, the DJ's words for it
        /// (SSML, "" when it said nothing) and up to three covers.</summary>
        public sealed record SetHeard(string Segment, string Label, DateTime At, string Ssml, string[] Arts);

        static readonly List<SetHeard> s_sets = new();
        const int SetCap = 24;

        /// <summary>The sets heard today, oldest first. Read with <see cref="SetsChanged"/>.</summary>
        public static IReadOnlyList<SetHeard> Sets => s_sets;

        /// <summary>Moves when <see cref="Sets"/> does.</summary>
        public static readonly Signal<int> SetsChanged = new(0) { DebugName = "dj.sets" };

        /// <summary>The deck reached the row at <paramref name="deck"/> (<paramref name="sp"/>: the narration it is, or null). UI thread.</summary>
        static void NoteSet(ReadOnlySpan<QueueEdge> rows, int deck, Spoken? sp)
        {
            if ((uint)deck >= (uint)rows.Length) return;
            DateTime now = DateTime.Now;
            if (s_sets.Count > 0 && s_sets[0].At.Date != now.Date) s_sets.Clear();   // a new day, a new list
            string segment, label, ssml = sp is { Slot: Slot.Welcome or Slot.Intro or Slot.Jump } ? sp.Ssml : "";
            if (sp is { Slot: Slot.Welcome })
            {
                segment = "welcome";
                label = sp.Title.Length > 0 ? sp.Title : "Welcome";
            }
            else
            {
                if (SegmentRowOf(rows[deck].ItemId) is not { } row || row.Segment.Length == 0) return;
                segment = row.Segment;
                label = row.Subtitle;
            }
            if (s_sets.Count > 0 && s_sets[^1].Segment == segment)
            {
                // The same set: the words that led into it land once (an intro that plays after the set's first row was noted).
                if (ssml.Length > 0 && s_sets[^1].Ssml.Length == 0) { s_sets[^1] = s_sets[^1] with { Ssml = ssml }; SetsChanged.Value++; }
                return;
            }
            var arts = new List<string>(3);
            if (segment != "welcome")
                for (int i = 0; i < rows.Length && arts.Count < 3; i++)
                    if (RowOf(rows[i].ItemId) is { } r && r.Segment == segment && (r.ImageSmall.Length > 0 || r.ImageLarge.Length > 0))
                        arts.Add(r.ImageSmall.Length > 0 ? r.ImageSmall : r.ImageLarge);
            if (s_sets.Count >= SetCap) s_sets.RemoveAt(0);
            s_sets.Add(new SetHeard(segment, label, now, ssml, arts.ToArray()));
            SetsChanged.Value++;
        }

        // ── the caption as runs (PURE) ────────────────────────────────────────────────────────────────────────────

        /// <summary>One run of the caption: a word, or an artist's name (<see cref="ArtistId"/>: its base62 id, "" when the SSML named none).</summary>
        public readonly record struct CaptionRun(string Text, bool Entity, string ArtistId);

        /// <summary>The SSML's words as runs: every plain word its own run, each <c>&lt;entity&gt;</c> one run (its whole name), the five XML
        /// escapes undone. The words read as <see cref="PlainText"/> reads them. PURE.</summary>
        public static List<CaptionRun> CaptionRuns(string ssml)
        {
            var runs = new List<CaptionRun>(32);
            if (string.IsNullOrEmpty(ssml)) return runs;
            var word = new StringBuilder(24);
            string entityId = "";
            bool inEntity = false;
            for (int i = 0; i < ssml.Length; i++)
            {
                char c = ssml[i];
                if (c == '<')
                {
                    int end = ssml.IndexOf('>', i);
                    if (end < 0) break;
                    ReadOnlySpan<char> tag = ssml.AsSpan(i + 1, end - i - 1);
                    if (tag.StartsWith("entity", StringComparison.Ordinal))
                    {
                        Flush(false);
                        inEntity = true;
                        entityId = tag.Contains("type=\"artist\"", StringComparison.Ordinal) ? Attribute(tag, "uri") : "";
                    }
                    else if (tag.StartsWith("/entity", StringComparison.Ordinal))
                    {
                        Flush(true);
                        inEntity = false;
                        entityId = "";
                    }
                    i = end;
                    continue;
                }
                if (c == '&')
                {
                    int end = ssml.IndexOf(';', i);
                    if (end > i && end - i <= 6)
                    {
                        char? decoded = ssml.AsSpan(i, end - i + 1) switch
                        {
                            "&amp;" => '&',
                            "&lt;" => '<',
                            "&gt;" => '>',
                            "&quot;" => '"',
                            "&apos;" => '\'',
                            _ => null,
                        };
                        if (decoded is { } d) { word.Append(d); i = end; continue; }
                    }
                }
                if (char.IsWhiteSpace(c))
                {
                    if (inEntity) { if (word.Length > 0 && word[^1] != ' ') word.Append(' '); }
                    else Flush(false);
                    continue;
                }
                word.Append(c);
            }
            Flush(inEntity);
            return runs;

            void Flush(bool entity)
            {
                string text = word.ToString().Trim();
                word.Clear();
                if (text.Length == 0) return;
                runs.Add(new CaptionRun(text, entity, entity ? entityId : ""));
            }
        }

        /// <summary>The value of the attribute <paramref name="name"/> in a tag's text (<c>uri="ar3"</c> → <c>ar3</c>), or "". PURE.</summary>
        static string Attribute(ReadOnlySpan<char> tag, string name)
        {
            int at = tag.IndexOf(name + "=\"", StringComparison.Ordinal);
            if (at < 0) return "";
            ReadOnlySpan<char> rest = tag[(at + name.Length + 2)..];
            int end = rest.IndexOf('"');
            return end < 0 ? "" : rest[..end].ToString();
        }

        /// <summary>The first sentence of <paramref name="ssml"/>'s words (the timeline's quote), or "". PURE.</summary>
        public static string FirstSentence(string ssml)
        {
            string text = PlainText(ssml);
            if (text.Length == 0) return "";
            int end = -1;
            for (int i = 0; i < text.Length; i++)
                if (text[i] is '.' or '!' or '?' && (i + 1 == text.Length || text[i + 1] == ' ')) { end = i; break; }
            return end < 0 ? text : text[..(end + 1)];
        }
    }
}
