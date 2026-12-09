// ── Screens/Diagnostics.Inspect.Protocol.cs ────────────────────────────────────────────────────────────────────────────
// the `--inspect` server's command grammar, its argv parse and the JSON reply writer (pure: no engine, no thread, no I/O)
//
// Role: CORE
// Spec: handoff/themes-2026-10-17/agent-inspect-plan.md lane A2; docs/guide/agent-inspect.md is the user-facing reference.
//
// ONE LINE = ONE COMMAND, the `--headless` shape: a JSON object `{"cmd":"mount","args":{"w":400,"h":860},"id":1}` (the args
// may also sit at the top level beside cmd and id, and a headless-style `"args":[...]` array fills the verb's positional
// names), or a text line `mount w=400 h=860 theme=zune` (bare words are positional: `goto home`, `find zune-band-pivot:home`;
// `k="a b"` quotes, `k=[a,"b c",3]` is a list). `#` starts a comment line. Every command gets exactly ONE reply line:
// `{"id":1,"ok":true,"cmd":"mount",...}` or `{"id":1,"ok":false,"cmd":"mount","error":"..."}`. The server also prints one
// `{"kind":"ready",...}` line at boot and one `{"kind":"bye"}` line at exit.
//
// THE VERB TABLE (`Specs`) declares every verb's args once; `Validate` refuses an arg it does not declare, and `help` /
// `help schema=json` print it.
//
// AOT: JsonDocument (no reflection) in, Utf8JsonWriter (no DOM) out, the same pair the headless grammar uses.

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentGpu.Foundation;

namespace Wavee;

public static partial class Diagnostics
{
    /// <summary>The `--inspect` server's pure half: options, grammar, key names and the reply writer. The host is
    /// <see cref="InspectHost"/> (Diagnostics.Inspect.cs).</summary>
    public static class Inspect
    {
        // ── the argv ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>`--inspect [--pipe name] [--profile dir] [--text dwrite|headless] [--whatsnew dir]`.</summary>
        public readonly record struct Options(string Pipe, string Profile, bool HeadlessText, string WhatsNew = "")
        {
            public const string Usage =
                "usage: Wavee.exe --inspect [--pipe <name>] [--profile <scratch dir>] [--text dwrite|headless]\n" +
                "  --pipe     read commands from \\\\.\\pipe\\<name> and reply on it (one client); default: stdin / stdout\n" +
                "  --profile  the scratch profile folder (default: a new folder under %TEMP%\\wavee-inspect); never the user's\n" +
                "  --text     dwrite (default): real DirectWrite text metrics; headless: the engine's 0.55 x size model\n" +
                "  --whatsnew a release's notes folder (ops/release/wavee/<semver>, or the release tool's output) for the What's new page\n" +
                "Commands are JSON lines {\"cmd\",\"args\",\"id\"}; see docs/guide/agent-inspect.md.";

            public static bool TryParse(string[] args, out Options options, out string usage)
            {
                options = new Options("", "", false);
                usage = "";
                string pipe = "", profile = "", whatsNew = "";
                bool headlessText = false;
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    switch (a)
                    {
                        case "--inspect": break;
                        case "--pipe": if (!Value(args, ref i, a, out pipe, ref usage)) return false; break;
                        case "--profile": if (!Value(args, ref i, a, out profile, ref usage)) return false; break;
                        case "--whatsnew": if (!Value(args, ref i, a, out whatsNew, ref usage)) return false; break;
                        case "--text":
                            {
                                if (!Value(args, ref i, a, out string mode, ref usage)) return false;
                                if (mode is not ("dwrite" or "headless")) { usage = "--text wants dwrite or headless\n" + Usage; return false; }
                                headlessText = mode == "headless";
                                break;
                            }
                        case "--fg":   // engine switches (EngineSwitches.ApplyList), e.g. `--fg motion` logs the projected-motion decisions to stderr
                            {
                                if (!Value(args, ref i, a, out string list, ref usage)) return false;
                                FluentGpu.Hosting.EngineSwitches.ApplyList(list);
                                break;
                            }
                        default:
                            usage = "unknown argument '" + a + "'\n" + Usage;
                            return false;
                    }
                }
                options = new Options(pipe, profile, headlessText, whatsNew);
                return true;
            }

            static bool Value(string[] args, ref int i, string flag, out string value, ref string usage)
            {
                value = "";
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    usage = flag + " wants a value\n" + Usage;
                    return false;
                }
                value = args[++i];
                return true;
            }
        }

        // ── the verbs ───────────────────────────────────────────────────────────────────────────────────────────────

        public enum Verb : byte
        {
            None, Help, Status, Mount, Unmount, GoTo, Resize, Frames, Settle, Reset,
            Click, Hover, Key, Type, Scroll, Play, Option, Theme, Find, Dump, Render, Tiers, Lint, Crossing, Trace, State, Dialog,
            Views, Crossings, Setting, Settings, Hint, Recent, Drag, Skeleton, Window, Transport, Home, Hold, Focus, Said, Perf, Film, Pointer, PodcastPages, Nudge, Mix, Dj, Timecode, Drop, LocalScan, LocalIndex, Decode, Friends,
            MixStyles, DjTts, Lesson, Usage, Downloads, Offline, Outbox, Quit,   // Quit stays last: the spec table is sized by it
        }

        // ── the verb table ──────────────────────────────────────────────────────────────────────────────────────────
        // Every verb and every arg it reads, declared once: the strict-arg check (`Validate`), `help` and `help schema=json` all
        // read this table, so an arg the code reads but the table lacks is refused at the door (add it here when you add it to a
        // verb). Names are case-sensitive; an alias is rewritten to its canonical name before the verb runs.

        /// <summary>What an arg holds. `Validate` checks the value against it (an int, a number, true/false, one of an enum's or a
        /// list's choices) and writes it back in canonical form; the verbs then parse the values themselves.</summary>
        public enum ArgType : byte { String, Int, Float, Bool, Size, Key, Path, Enum, List }

        /// <summary>One declared arg: its name, type, default (null: none), choices (an enum's or a list's words), aliases, a one-line
        /// doc, <see cref="Requires"/>: the arg it only applies beside (a trace option needs `trace`, a video option `video`),
        /// <see cref="Excludes"/>: the arg it cannot stand beside (a point's `x` and a `key`), and an int's or a number's range.</summary>
        public sealed record ArgSpec(string Name, ArgType Type, string Doc)
        {
            public string? Default { get; init; }
            public string[] Choices { get; init; } = [];
            public string[] Aliases { get; init; } = [];
            public string? Requires { get; init; }
            public string? Excludes { get; init; }
            /// <summary>The least value an int or a number takes (inclusive), or null.</summary>
            public double? Min { get; init; }
            /// <summary>The greatest value an int or a number takes (inclusive), or null.</summary>
            public double? Max { get; init; }
        }

        /// <summary>One verb: its canonical name, aliases, a one-line summary, one example, its positional names (bare words fill
        /// them in order) and every arg it reads.</summary>
        public sealed record VerbSpec(Verb Verb, string Name, string Summary, string Example)
        {
            public string[] Aliases { get; init; } = [];
            public string[] Positional { get; init; } = [];
            public ArgSpec[] Args { get; init; } = [];
            /// <summary>Fails with "nothing is mounted" unless a mount is up.</summary>
            public bool NeedsMount { get; init; }
            /// <summary>The arg that lifts <see cref="NeedsMount"/> (lint's replay= reads a saved snapshot with nothing mounted).</summary>
            public string? MountUnless { get; init; }
            /// <summary>Replies `after:{route, focused, overlays, hit}`.</summary>
            public bool Acts { get; init; }
        }

        /// <summary>An arg row: <paramref name="choices"/> and <paramref name="aliases"/> are `|`-separated.</summary>
        static ArgSpec Arg(string name, ArgType type, string doc, string? def = null, string choices = "", string aliases = "", string? requires = null,
                           string? excludes = null) => new(name, type, doc)
        {
            Default = def,
            Choices = choices.Length == 0 ? [] : choices.Split('|'),
            Aliases = aliases.Length == 0 ? [] : aliases.Split('|'),
            Requires = requires,
            Excludes = excludes,
        };

        /// <summary>An int row taking <paramref name="min"/>..<paramref name="max"/> (a value outside is refused, not clamped).</summary>
        static ArgSpec IntArg(string name, string doc, string? def, double min, double max) => Arg(name, ArgType.Int, doc, def) with { Min = min, Max = max };

        /// <summary>The theme ids as an enum's choices: App.ShippedThemeIds, the list the verbs' own check (InspectKit.IsShipped) reads.</summary>
        static string ThemeChoices => string.Join("|", App.ShippedThemeIds);

        /// <summary>The groups in order; a name a group repeats keeps its first row.</summary>
        static ArgSpec[] Join(params ArgSpec[][] groups)
        {
            var all = new List<ArgSpec>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ArgSpec[] g in groups)
                foreach (ArgSpec a in g)
                    if (seen.Add(a.Name)) all.Add(a);
            return all.ToArray();
        }

        /// <summary>The trace options: the `trace` verb's, and any settling verb's after `trace=N`.</summary>
        static readonly ArgSpec[] s_traceOptions =
        [
            Arg("keys", ArgType.List, "exact keys to watch (comma list or [a,b])"),
            Arg("prefix", ArgType.List, "key prefixes to watch (comma list or [a,b])"),
            Arg("scroll", ArgType.String, "the scroller to trace: main, a node key, or none", "none"),
            Arg("every", ArgType.Int, "emit every Nth row (the summary covers every frame)", "1"),
            Arg("rows", ArgType.Bool, "false: the summary only", "true"),
            Arg("census", ArgType.Bool, "a slow frame's row names the components that made it slow", "false"),
            Arg("flights", ArgType.Bool, "each row carries the connected navigation flights (a card's cover flying into its page), the summary their take-off, landing and hand-off", "false"),
            Arg("curves", ArgType.Bool, "each watched key's motion curve (x, y, w, h, opacity per frame, a sparkline) and its steps, reversals, stalls and snaps (motionFindings)", "false"),
            Arg("realtime", ArgType.Bool, "pace the frames to the wall clock (16 ms each), so the audio pump's announces and downloads keep their proportions to the frames (a DJ voice ending into its track)", "false"),
            Arg("baseline", ArgType.Bool, "judge the first traced frame against the watched nodes as they stood before it (on for state)", "state"),
            Arg("jump", ArgType.Float, "a presented move over this many DIP in one frame under a track is a jump", "2"),
            Arg("snap", ArgType.Float, "a change over this many DIP in one frame with no track is a snap", "0.5"),
            Arg("instant", ArgType.Float, "a run of tracked moves whose largest frame moves this many DIP and most of the run landed at once", "4"),
            Arg("wheel", ArgType.List, "wheel notches per event, cycled (3 or 3,3,-6)"),
            Arg("wheelEvery", ArgType.Int, "one wheel event every N frames", "1"),
            Arg("wheelCount", ArgType.Int, "how many wheel events", "1"),
            Arg("wheelKey", ArgType.Key, "aim the wheel (or pan) at this node"),
            Arg("wheelX", ArgType.Float, "aim the wheel (or pan) at this x (window DIP)"),
            Arg("wheelY", ArgType.Float, "aim the wheel (or pan) at this y (window DIP)"),
            Arg("pan", ArgType.List, "a touchpad/touch contact: DIP per frame, cycled"),
            Arg("panFrames", ArgType.Int, "frames the contact stays down", "8"),
            Arg("panStart", ArgType.Int, "the frame the contact lands on", "0"),
            Arg("panEvery", ArgType.Int, "repeat the gesture every N frames (0: once)", "0"),
            Arg("panCount", ArgType.Int, "how many gestures", "1"),
            Arg("panKind", ArgType.Enum, "the contact's device", "touchpad", "touchpad|touch"),
            Arg("drag", ArgType.List, "a mouse drag: DIP per frame along x while the button is down, cycled"),
            Arg("dragFrames", ArgType.Int, "frames the pointer moves with the button down", "8"),
            Arg("dragStart", ArgType.Int, "the frame the button goes down on", "0"),
            Arg("dragKey", ArgType.Key, "press on this node's centre (or dragX, dragY)"),
            Arg("dragX", ArgType.Float, "press at this x (window DIP)"),
            Arg("dragY", ArgType.Float, "press at this y (window DIP)"),
            Arg("dragDy", ArgType.Float, "DIP per frame down while dragging", "0"),
            Arg("glide", ArgType.String, "drag the window to WxH over the first traced frames (eased in-out, one size per frame, as resize ms=)"),
            Arg("glideMs", ArgType.Int, "the glide's length (16 ms per frame)", "800"),
        ];

        /// <summary>A settling verb's own args, plus the trace options, which only apply beside `trace=N` with N > 0 (anywhere else
        /// they would do nothing, so they are refused).</summary>
        static readonly ArgSpec[] s_settleArgs = Join(
        [
            Arg("settle", ArgType.Bool, "false: reply at once (frames:0, settled:false) and step with frames yourself", "true"),
            Arg("max", ArgType.Int, "the settle's frame cap (with trace=N: the most nodes watched)", "600"),
            Arg("loops", ArgType.Enum, "looping tracks: ignore (they do not hold the settle, but a loading indicator does: a skeleton's shimmer, a progress bar or ring), wait (every loop holds it), skeletons (none holds it, so it can end on a skeleton or a spinner)", "ignore", "ignore|wait|skeletons"),
            Arg("trace", ArgType.Int, "trace N frames from the action instead of settling (the trace options apply)"),
        ], Array.ConvertAll(s_traceOptions, static a => a with { Requires = "trace" }));

        /// <summary>`theme` and `option`: one `max` caps the transaction (the apply) and, when given, the settle after it.</summary>
        static readonly ArgSpec[] s_transactionMax =
        [
            Arg("max", ArgType.Int, "the frame cap of the theme transaction (option: the apply), and of the settle after it when given (else 600)", "900"),
        ];

        /// <summary>Where `goto` (and `mount`, `crossing`) navigate: deeplink wins over uri, uri over route.</summary>
        static readonly ArgSpec[] s_navArgs =
        [
            Arg("route", ArgType.String, "a route key: home, browse, search (+arg), liked, settings, album:<uri>..."),
            Arg("arg", ArgType.String, "the route's argument (search: the query)"),
            Arg("uri", ArgType.String, "an entity uri: its page (spotify:album:al2)"),
            Arg("deeplink", ArgType.String, "a wavee:// payload through the OS door (never validated)"),
        ];

        /// <summary>The mount's own args, without the navigation (`mount`, and `crossing` only when it mounts).</summary>
        static readonly ArgSpec[] s_mountOwnArgs =
        [
            Arg("scale", ArgType.Float, "DPI scale, 0 < scale <= 4", "1"),
            Arg("theme", ArgType.Enum, "the theme (default: the active one; a fresh server is classic)", null, ThemeChoices),
            Arg("kind", ArgType.Enum, "light or dark (default: the current kind)", null, "dark|light"),
            Arg("homedoc", ArgType.Enum, "the pinned Home document the mount starts from (keep: the profile's file as it is)", "default", "default|keep|pins0|pins200|gonepin|custom|mixed|v2hidden|toonew|corrupt|unknown"),
            Arg("rootlist", ArgType.Enum, "the account's rootlist: base (the seed's seven playlists in two folders) or long (52 playlists: the playlists pivot's many, the jump layer's long list)", "base", "base|long"),
            Arg("recents", ArgType.Enum, "the account's recents: mock (the seed's ten rows, dated off the fixed seed epoch), history (about three months of plays dated off the wall clock: busy and quiet days, a week away, a quiet month), fortnight (plays for the last 14 days only, then a few songs-added rows two months back: what a live account answers), empty (no row)", "mock", "mock|history|fortnight|empty"),
            Arg("gpu", ArgType.Enum, "hardware (the default: the hardware adapter, WARP when the machine has none) or warp (WARP forced): the offscreen D3D12 surface (render works); none: no pixels", "hardware", "hardware|warp|none"),
            Arg("keepRoute", ArgType.Bool, "keep the current navigation (and tabs) instead of a fresh Home", "false"),
            Arg("setup", ArgType.Enum, "mount a first run: the setup wizard's plate (signin: on the sign-in page; theme: on the theme page; update: an existing install's first launch after the update that brought the usage count, on its Terms page with What changed)", null, "true|false|signin|theme|update"),
            Arg("feedback", ArgType.Enum, "open the report form over the page", null, "bug|feature"),
            Arg("home", ArgType.Enum, "the Home fixture: mock (the hybrid seed), capture (the redacted 1.3.8.620 answers, every facet), or a derived / synthetic All, or live1 / live2 (redacted live answers of 2026-11-16 and 2026-11-17, every facet; Entities.Fake.Home.cs), or releases (live2's All with four followed releases spliced in: the Release Spotlight's fold)", "mock", "mock|capture|new|free|podcast|region|synthetic|second|live1|live2|releases"),
            Arg("video", ArgType.Enum, "put the video surface up with a fake track playing", null, "fullscreen|docked|floating|pip"),
            Arg("player", ArgType.Enum, "fake: bind an idle engine player to the video surface (no frames); scripted: a player whose scripted source follows the deck (metadata, a first frame, a play intent; every video track an in-place switch)", null, "fake|scripted", requires: "video"),
            Arg("videoOpenMs", ArgType.Int, "player=scripted: how long each open takes to its first frame on the 16 ms frame clock (metadata at half of it)", "240", requires: "video"),
            Arg("seekPreview", ArgType.Enum, "on: the video source carries seek sheets, so a rail's tip shows the picture under the pointer (hover or drag the rail). The sheets are files, <exe>/assets/seekpanels/<variant>/<panel>.jpg, written by tools/seekpanels.py; without them the tip shows its plate and the time. episode: the same over an episode with chapters (sh0e9) instead of the video track, so the tip carries the chapter under the pointer too", null, "on|episode|off", requires: "video"),
            Arg("seekManifest", ArgType.String, "a captured v9 video manifest (a JSON file): its seekpanels block becomes the video source's seek sheets, and the sheets are FETCHED FROM THE NETWORK through the app's sheet store (the signed urls in the file must still be valid; the wire stays refused for everything else)", null, requires: "video"),
            Arg("chrome", ArgType.Enum, "shown: the chrome at rest with no auto-hide (Zune's hover band, the video presenter's transport, the fullscreen stage's controls)", null, "shown|hidden"),
            Arg("join", ArgType.Enum, "the video join poster's state: poster (the artwork alone: a player bound, no picture yet), working (the ring and Loading..., the default offline), failed (the fault line)", null, "poster|working|failed", requires: "video"),
            Arg("fromMs", ArgType.Int, "the fake video track's position", "74000", requires: "video"),
            Arg("stage", ArgType.Enum, "the fullscreen stage's mode (key f11 opens it); video: open the stage at the mount, on the picture (Video mode, Cinema) when a video is up (with video=docked|floating) and the theme draws it", null, "lyrics|visualizer|queue|artist|video"),
            Arg("layout", ArgType.Enum, "the fullscreen stage's layout", null, "card|large|centered|artist"),
            Arg("gallery", ArgType.Enum, "the fullscreen stage's gallery", null, "on|off|true|false"),
            Arg("heroLyrics", ArgType.Enum, "the Artist layout's lyrics over the photo", null, "on|off|true|false"),
            Arg("grade", ArgType.Enum, "cover grading: a hue per uri, all grey, the playing one grey, or every cover one test colour (dark navy, teal, near-white, saturated yellow)", null, "hue|grey|gray|greynow|dark|teal|white|yellow"),
            Arg("images", ArgType.Enum, "fake: a gradient per image; real: the app's own decoder paints the bundled photographs", "fake", "fake|real"),
            Arg("materials", ArgType.Enum, "off: no acrylic runs, every frosted surface draws its fallback plate (what Energy saver and Transparency effects off show)", "on", "on|off"),
            Arg("mini", ArgType.Bool, "mount the mini player window's content alone (#197): its shape follows w x h (Strip 6:1, Wide 12:5, Square, Tall 9:16)", null, "true|false"),
            Arg("face", ArgType.Int, "with mini: the face (0 Cover, 1 Lyrics, 2 Canvas, 3 Visualizer, 4 Vinyl, 5 CD, 6 Cassette, 7 Reel)", "0", "0..7"),
            Arg("deskW", ArgType.Float, "with mini: draw a screen of deskW x deskH around the w x h window (snapped to its bottom-right corner), so its menus show where they escape to"),
            Arg("deskH", ArgType.Float, "with mini: the screen's height (see deskW)"),
            Arg("motion", ArgType.Enum, "reduced: Windows' Animation effects off for this mount (page swaps fade, nothing slides, zooms or staggers)", "full", "full|reduced"),
            Arg("marquee", ArgType.Enum, "the app's marquee setting (Settings > Appearance), set before the mount", null, "on|off|true|false"),
            Arg("remote", ArgType.String, "the play bar plays on a remote output of this name (--fake has no Connect cluster)"),
            Arg("connect", ArgType.Enum, "the fake Spotify Connect roster: no device nearby, or a TV, a speaker and a phone (the device picker transfers to them and back)", "none", "none|nearby"),
            Arg("stuck", ArgType.String, "an output that did not open (the device picker marks it Not responding): a fake output id or its short name (airpods, usb, speakers, display); gone: the chosen output left the roster"),
            Arg("panelW", ArgType.Float, "the side panel's stored width (DIP; clamped to the theme's drag range)"),
            Arg("lyrics", ArgType.Enum, "the fake lyrics' shape: word (word-synced) or line (line-synced, no word timing: what `state kind=ai ai=timed words=on` times word by word)", "word", "word|line"),
            Arg("media", ArgType.Enum, "fake: every media player (the canvas, a player built without its own backend: audio previews) opens a fake source whose costs the media* args set (Diagnostics.Inspect.Media.cs); real: the Spine Shelf's canvas and clip players open through the real Media Foundation path (it touches the hardware adapter: run it through C:/WAVEE/scratch/gpulock.sh)", null, "fake|real"),
            IntArg("mediaOpenMs", "media=fake: an open's latency to its first frame on the 16 ms clock (metadata at half)", "120", 0, 60_000),
            Arg("mediaStartCostMs", ArgType.Float, "media=fake: a synchronous UI-thread stall inside each open (a real engine's creation): the start hiccup", "0") with { Min = 0, Max = 2000 },
            Arg("mediaFrameCostMs", ArgType.Float, "media=fake: UI-thread work in each video pump while it plays: a per-frame cost", "0") with { Min = 0, Max = 500 },
            Arg("mediaFailMs", ArgType.Int, "media=fake: every session fails this long after its first frame (0: never), a crashed engine", "0") with { Min = 0, Max = 600000 },
            Arg("dt", ArgType.Float, "the fixed frame step in ms (default 16; 8.333 samples motion at 120 Hz: `frames 1` + `render` per frame)", "16"),
        ];

        /// <summary>The mount's args: its own and the navigation.</summary>
        static readonly ArgSpec[] s_mountArgs = Join(s_mountOwnArgs, s_navArgs);

        /// <summary>True for a lint option `crossing` takes (`s_lintArgs`): `crossings` passes them on to each of its crossings.</summary>
        public static bool IsCrossingLintArg(string name)
        {
            foreach (ArgSpec a in s_lintArgs)
                if (string.Equals(a.Name, name, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>True for an arg only a mount reads (not the navigation): a `crossing` over a mount that is already up refuses them.</summary>
        public static bool IsMountOnly(string name)
        {
            foreach (ArgSpec a in s_mountOwnArgs)
                if (string.Equals(a.Name, name, StringComparison.Ordinal)) return true;
            return false;
        }

        // ── the lint args: ONE LINE PER ARG. `s_lintArgs` are the options Diagnostics.Inspect.Lint.Scene.cs `TryOptions` reads, which
        // `lint` and `crossing` (its lint of the settled scene) both take; `s_lintOnlyArgs` are the `lint` verb's own (a file it saves or
        // replays), which `crossing` refuses. With root and nth, the two lists are InspectLintScene.ArgNames. ──
        static readonly ArgSpec[] s_lintOnlyArgs =
        [
            Arg("save", ArgType.Path, "write the snapshot the rules saw to this JSON file"),
            Arg("replay", ArgType.Path, "lint a saved snapshot instead of the mount (needs no mount)"),
            Arg("frame", ArgType.Path, "with replay: a PNG render of the same frame, the pixels the contrast and picture rules read"),
        ];
        static readonly ArgSpec[] s_lintArgs =
        [
            Arg("rules", ArgType.List, "the rules to run: ids (text.clip), today's names (clip), families (align or align.*) or all (default: all)", null, string.Join("|", InspectLint.RuleWords)),
            Arg("scope", ArgType.Enum, "screen: nodes at least half on screen; content: below the fold too; all: every node", "screen", "screen|content|all"),
            Arg("min", ArgType.Enum, "leave out findings below this severity", "info", "info|warn|warning|error"),
            Arg("limit", ArgType.Int, "the most findings one rule lists", "100"),
            Arg("outcomes", ArgType.List, "the outcomes LISTED (every one is counted)", "fail,review,report", "fail|review|suppressed|report|all"),
            Arg("baseline", ArgType.Path, "accepted findings: a JSON-lines file of {fp, rule, reason}; a match is suppressed"),
            Arg("typeFloor", ArgType.Float, "type: text under this size (DIP) is an error", "11"),
            Arg("targetFloor", ArgType.Float, "target: the smallest hit target outside Compact (DIP)", "32"),
            Arg("targetFloorCompact", ArgType.Float, "target: the smallest hit target at Compact (DIP)", "40"),
            Arg("gapMin", ArgType.Float, "rhythm: stacked text blocks closer than this are cramped (DIP)", "2"),
            Arg("allowTrim", ArgType.List, "trim: keys or key prefixes whose text may be trimmed"),
            Arg("allowDuplicate", ArgType.List, "duplicate: labels that may appear twice"),
            Arg("ignoreUnder", ArgType.List, "duplicate: key prefixes it does not look inside", "shell.titlebar,shell.playerbar"),
            Arg("moving", ArgType.Enum, "review: a node in an animating subtree is a review (\"lint again once it settles\"); judge: this frame is the verdict (looping text: lyrics, stage captions)", "review", "review|judge"),
        ];
        // ── end of the lint args ──

        /// <summary>A pointer verb's target: a key (refused unless actionable) or a point.</summary>
        static readonly ArgSpec[] s_aimArgs =
        [
            Arg("key", ArgType.Key, "the node (exact key); refused unless shown, >= 50% visible, enabled and hit at its visible centre"),
            Arg("nth", ArgType.Int, "which actionable match, in reading order (top, then left)", "0", requires: "key") with { Min = 0 },
            Arg("x", ArgType.Float, "a point instead of a key (window DIP; no checks)", excludes: "key"),
            Arg("y", ArgType.Float, "a point instead of a key (window DIP; no checks)", excludes: "key"),
            Arg("force", ArgType.Bool, "skip the actionability checks (nth then counts every match)", "false", requires: "key"),
        ];

        /// <summary>`click` and `hover` only: how long a key target's rect may take to hold still (Playwright's "stable": the same presented
        /// rect on two consecutive frames) before the verb refuses it as `unstable`. The wheel (`scroll`) needs no still target.</summary>
        static readonly ArgSpec[] s_stableArgs =
        [
            Arg("stableMax", ArgType.Int, "the most frames to wait for the target's rect to hold still for 2 frames in a row (0: one look, no wait)", "30", requires: "key") with { Min = 0, Max = 600 },
        ];

        /// <summary>The words `state kind=` takes: the ones Shell.SetInspectState (Shell.UI.cs) switches on, which answers false for any
        /// other (the verb then names these). Declared before <see cref="Specs"/>, which reads it.</summary>
        public static readonly string[] StateKinds = ["empty", "nomatch", "error", "offline", "offline-rows", "loading", "cold-list", "cold-head", "cold-rows", "cold-warm", "cold-faces", "cold-book", "cold-book-chapters", "cold-book-facts", "regen", "regen-edit", "rescope", "rescope-land", "cold-credits", "credits-land", "home-refresh", "home-reanswer", "home-cold", "home-land", "home-following", "home-previews", "daylist-generic", "daylist-land", "head", "head-land", "ai", "runtime", "hdcp", "music-folders", "local-peek", "spotify-match", "linked-video", "net", "stale", "downloads", "none"];

        /// <summary>Every verb, in the order `help` lists them.</summary>
        public static readonly VerbSpec[] Specs =
        [
            new(Verb.Help, "help", "List the verbs; help verb=<name> gives one verb's args, defaults, choices and example; help schema=json the whole table", "help verb=lint")
            {
                Positional = ["verb"],
                Args = [Arg("verb", ArgType.String, "the verb to describe (an alias works too)"), Arg("schema", ArgType.Enum, "the whole table as JSON", null, "json", excludes: "verb")],
            },
            new(Verb.Status, "status", "The session: mounted, frames, mounts so far, theme, kind, route, text backend; the mount facts and the video surface when mounted; log=<text>: the app log lines holding that text written since the last status that asked", "status log=\"stage.chrome\"")
            {
                Aliases = ["ping"],
                Args = [Arg("log", ArgType.String, "list the app log lines (the in-memory ring) that contain this text, written since the last `status log=` (at most 64, the newest)")],
            },
            new(Verb.Mount, "mount", "Mount the whole app at w x h DIP (theme, kind, route...); replaces any mount and puts back what the last one changed: state vacancy, cold playlist, stage, tabs, playback, queue, video surface, theme options", "mount w=400 h=860 theme=zune kind=dark route=home")
            {
                Positional = ["w", "h"],
                Args = Join([Arg("w", ArgType.Float, "window width (DIP)", "1180"), Arg("h", ArgType.Float, "window height (DIP)", "760")], s_mountArgs, s_settleArgs),
            },
            new(Verb.Unmount, "unmount", "Unmount (the server stays booted)", "unmount"),
            new(Verb.GoTo, "goto", "Navigate: a route key (+arg), an entity uri or a wavee:// deeplink; then settle", "goto uri=spotify:album:al2")
            {
                Aliases = ["go", "navigate"], Positional = ["route", "arg"], NeedsMount = true, Acts = true,
                Args = Join(s_navArgs, s_settleArgs),
            },
            new(Verb.Resize, "resize", "Resize the window to w x h DIP and settle (loop=true: through the OS modal size loop)", "resize 800 600")
            {
                Positional = ["w", "h"], NeedsMount = true,
                Args = Join([Arg("w", ArgType.Float, "window width (DIP)"), Arg("h", ArgType.Float, "window height (DIP)"),
                             Arg("loop", ArgType.Bool, "commit the size through the OS modal size loop, as crossing narrows", "false"),
                             IntArg("ms", "glide to the size over this many ms (one size per frame, eased in-out, as a hand drags the edge; the live driver plays the same); 0 = at once", "0", 0, 10_000)], s_settleArgs),
            },
            new(Verb.Frames, "frames", "Run exactly n frames on the 16 ms fake clock", "frames 60")
            {
                Positional = ["n"], NeedsMount = true, Args = [IntArg("n", "frames to run", "1", 0, 100_000)],
            },
            new(Verb.Settle, "settle", "Run frames until nothing moves (tracks, user scroll, wake reasons) for 2 frames; busy names what still moves at the cap", "settle max=900")
            {
                Positional = ["max"], NeedsMount = true, Args = [IntArg("max", "the frame cap", "600", 0, 100_000), Arg("loops", ArgType.Enum, "looping tracks: ignore (they do not hold the settle, but a loading indicator does: a skeleton's shimmer, a progress bar or ring), wait (every loop holds it), skeletons (none holds it, so it can end on a skeleton or a spinner)", "ignore", "ignore|wait|skeletons")],
            },
            new(Verb.Reset, "reset", "Unmount, put back what the mount changed (as mount does), reset navigation to Home, activate Classic dark", "reset"),
            new(Verb.Click, "click", "Click a node's visible centre (refused unless actionable and its rect holds still for 2 frames; force=true skips) or a point; then settle", "click key=zune-band-pivot:library")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join(s_aimArgs, s_stableArgs, [Arg("button", ArgType.Enum, "the button", "left", "left|right"),
                                        Arg("mods", ArgType.String, "modifiers held: ctrl+shift (ctrl, shift, alt, win)")], s_settleArgs),
            },
            new(Verb.Hover, "hover", "Move the pointer to a node's visible centre (refused unless actionable and its rect holds still for 2 frames; force=true skips) or a point; rest there dwell ms on the frame clock; then settle", "hover key=zune-band-pivot:home dwell=700")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join(s_aimArgs, s_stableArgs, [IntArg("dwell", "ms the pointer rests on the target before the settle (a rest-to-open timer, a hover preview), on the 16 ms clock", "0", 0, 60_000)], s_settleArgs),
            },
            new(Verb.Key, "key", "Press and release a key (ctrl+, shift+, alt+, win+ prefixes) repeat times; then settle", "key ctrl+f")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join([Arg("key", ArgType.String, "enter, esc, tab, space, backspace, delete, arrows, home, end, pageup, pagedown, apps, f1..f12, a..z, 0..9 or a VK code"),
                             IntArg("repeat", "presses", "1", 1, 100)], s_settleArgs),
            },
            new(Verb.Type, "type", "Type text into the focused node, or into the node key= names (pressed first, as a user puts the caret in a box: refused unless actionable, force=true skips); text form: the rest of the line, spaces kept; quote it to add args; then settle", "type key=settings:search crossfade")
            {
                Positional = ["text"], NeedsMount = true, Acts = true, Args = Join([Arg("text", ArgType.String, "the characters to type")], s_aimArgs, s_settleArgs),
            },
            new(Verb.Scroll, "scroll", "Turn the wheel dy notches at a node (refused unless actionable; force=true skips) or a point; settle waits for the scroller to stop", "scroll key=zune-home-scroll: dy=10")
            {
                Positional = ["key", "dy"], NeedsMount = true, Acts = true,
                Args = Join(s_aimArgs, [Arg("dy", ArgType.Float, "notches, positive toward the end", "3"), Arg("dx", ArgType.Float, "horizontal notches", "0")], s_settleArgs),
            },
            new(Verb.Play, "play", "Play a fake track or episode as its own context (next=N queues the tracks after it, cold=N then N tracks no row knows yet), or turn the output remote (remote=); then settle", "play spotify:track:tr3 next=4")
            {
                Positional = ["uri", "fromMs"], NeedsMount = true, Acts = true,
                Args = Join([Arg("uri", ArgType.String, "a spotify:track: or spotify:episode: uri (optional with remote=)"), Arg("fromMs", ArgType.Int, "the start position", "0"),
                             IntArg("next", "queue this many tracks after a spotify:track:tr<k>", "0", 0, 64),
                             IntArg("cold", "then queue this many tracks no row knows yet (bare ids the fake never answers: a remote device's queue as it arrives)", "0", 0, 16),
                             Arg("ago", ArgType.Int, "backdate the play in the play log by this many minutes", "0"),
                             Arg("context", ArgType.String, "play the rows in this context (a spotify:playlist: or spotify:album: uri, as a row click on its page does)"),
                             IntArg("at", "with context=: start at this row of the rows (0 = the uri's own), as a click on a row further down the page does", "0", 0, 64),
                             Arg("remote", ArgType.String, "turn the output remote under this name on the live mount (off: local again)"),
                             Arg("format", ArgType.String, "the deck's load reports this format badge after it lands (\"FLAC 24/96\": a lossless stream; the fake loads report \"OGG 320\")")], s_settleArgs),
            },
            new(Verb.Option, "option", "List the active theme's user options, or set one (id, value) the way Settings does", "option style.density Compact")
            {
                Positional = ["id", "value"], Acts = true,
                Args = Join([Arg("themeId", ArgType.String, "the theme whose options (default: the active one)", null, "", "theme"),
                             Arg("id", ArgType.String, "the option (qualified, or plain)"), Arg("value", ArgType.String, "a choice name or index, a number, true/false or #RRGGBB[AA]")],
                            s_transactionMax, s_settleArgs),
            },
            new(Verb.Theme, "theme", "Switch the theme: mounted, the live theme transaction; unmounted, the next mount's theme", "theme zune")
            {
                Positional = ["id"], Acts = true,
                Args = Join([Arg("id", ArgType.Enum, "the theme", null, ThemeChoices)], s_transactionMax, s_settleArgs),
            },
            new(Verb.Find, "find", "Nodes keyed exactly key (or starting with prefix=), in reading order, with shown, onScreen and actionable", "find see-all:home:made-for-you")
            {
                Positional = ["key"], NeedsMount = true,
                Args = [Arg("key", ArgType.Key, "an exact key"), Arg("prefix", ArgType.String, "a key prefix instead", excludes: "key"),
                        Arg("visibleOnly", ArgType.Bool, "only nodes that are shown and at least partly on screen", "false"),
                        Arg("depth", ArgType.Int, "leave out a match nested inside more than this many other matches (0: the outermost only)") with { Min = 0 }],
            },
            new(Verb.Dump, "dump", "The scene (or the subtree root names) as a flat node array: rects, paint, text metrics, flags", "dump root=zune-daylist-play depth=2")
            {
                Positional = ["root"], NeedsMount = true,
                Args =
                [
                    Arg("root", ArgType.Key, "start at every node with this exact key (default: the whole tree and the overlays)"),
                    Arg("nth", ArgType.Int, "pick one of the root's matches (0 first, in slot order)", requires: "root") with { Min = 0 },
                    Arg("depth", ArgType.Int, "how deep the walk goes (0: the root only)") with { Min = 0 },
                    Arg("keyDepth", ArgType.Int, "how many KEYED levels below the root the walk goes, whatever the unkeyed boxes between (lyric lines sit 16 boxes under lyrics:stage, 2 keyed levels)") with { Min = 0 },
                    Arg("keysOnly", ArgType.Bool, "keyed nodes only", "false"),
                    Arg("visibleOnly", ArgType.Bool, "skip hidden, parked, transparent and empty-box nodes", "true"),
                    Arg("text", ArgType.Bool, "write the text blocks", "true"),
                    IntArg("max", "the most nodes", "4000", 1, 200_000),
                ],
            },
            new(Verb.Render, "render", "Write the offscreen frame to a PNG (an absolute path; folders are created)", "render path=C:/WAVEE/scratch/x/home.png")
            {
                Positional = ["path"], NeedsMount = true,
                Args =
                [
                    Arg("path", ArgType.Path, "the .png to write"),
                    Arg("scale", ArgType.Float, "render at this scale, then restore the mount's (0 < scale <= 4)"),
                    Arg("alpha", ArgType.Bool, "keep translucency instead of flattening over the window background", "false"),
                    Arg("max", ArgType.Int, "the settle cap after a rescale", "600"),
                ],
            },
            new(Verb.Tiers, "tiers", "The mounted window's tier facts (window, height and content tiers, rung ids, the live sizes and the published ones the page reads) and the theme's policy: every edge with its holds, the rungs, the named ladders and the sizes crossings uses per edge", "tiers")
            {
                Args = [Arg("theme", ArgType.Enum, "the theme whose policy to list (default: the active one; another theme lists its policy alone)", null, ThemeChoices)],
            },
            new(Verb.Lint, "lint", "Check the mounted scene (or a saved snapshot: replay=) for design flaws: gate rules (clip, trim, type, target, duplicate, rhythm, contrast, theme edges) and todo rules (align, space, placeholder, keys)", "lint min=warn allowDuplicate=\"See all\"")
            {
                Positional = ["rules"], NeedsMount = true, MountUnless = "replay",
                Args = Join([Arg("root", ArgType.Key, "lint every node with this exact key (default: the whole tree and the overlays)"),
                             Arg("nth", ArgType.Int, "pick one of the root's matches (0 first, in slot order)", requires: "root") with { Min = 0 }],
                            s_lintOnlyArgs, s_lintArgs),
            },
            new(Verb.Crossing, "crossing", "Resize across a tier edge the way a user does; report remounts, vanished keys, snaps and jumps; lint the result", "crossing from=1440x960 to=1440x400 theme=zune route=home gpu=none")
            {
                Args = Join(
                [
                    Arg("from", ArgType.Size, "the start size: WxH (text), {w,h} or [w,h] (JSON)"),
                    Arg("to", ArgType.Size, "the end size: WxH (text), {w,h} or [w,h] (JSON)"),
                    Arg("fromW", ArgType.Float, "the start width (instead of from)"), Arg("fromH", ArgType.Float, "the start height (instead of from)"),
                    Arg("toW", ArgType.Float, "the end width (instead of to)"), Arg("toH", ArgType.Float, "the end height (instead of to)"),
                    IntArg("frames", "keep-alive paints at the new size before the commit", "1", 1, 60),
                    Arg("items", ArgType.Int, "entries per reply list", "40"),
                    Arg("max", ArgType.Int, "the settle cap", "600"),
                    Arg("remount", ArgType.Bool, "mount afresh even when a mount is up (the mount args apply)", "false"),
                    Arg("control", ArgType.Bool, "first step the same distance toward `from` inside the old tier and count what that moves: the crossing's excess counts what the edge adds", "true"),
                ], s_mountArgs, s_lintArgs),
            },
            new(Verb.Trace, "trace", "Run N frames; per-frame engine timings, watched nodes and one scroller, plus a summary of snaps, jumps and scroll faults", "trace 90 prefix=zune- scroll=main")
            {
                Positional = ["frames"], NeedsMount = true,
                Args = Join([IntArg("frames", "frames to trace", "60", 1, 5000), IntArg("max", "the most nodes watched", "20", 1, 500)], s_traceOptions),
            },
            new(Verb.State, "state", "Show a page state in place of the page (empty, nomatch, error, offline...), or put the page back (none); loading and cold-* settle with loops=skeletons unless loops is given", "state kind=empty")
            {
                Positional = ["kind"], NeedsMount = true, Acts = true,
                // `loops` has no one default here: a loading or cold state's skeleton is the picture (Diagnostics.Inspect.cs, Verb.State).
                Args = Join([Arg("kind", ArgType.Enum, "the state", null, string.Join("|", StateKinds)),
                    Arg("page", ArgType.Enum, "with kind=loading|empty: that page's OWN state instead of the shared vacancy (a library tab's or Liked Songs' relations staged; show/episode: a fixture in that state; podcast-pane: that show listed first in Library > Podcasts)", null, "library|albums|artists|podcasts|audiobooks|liked|show|episode|podcast-pane"),
                    Arg("uri", ArgType.String, "with kind=head: the album, playlist, show or episode whose header is staged unknown, or the artist whose charted rows are staged in flight (it opens); kind=head-land puts it back in place"),
                    Arg("answer", ArgType.Enum, "with kind=head: hold (an artist: its overview instead of its late chart; the page's own ask for its head goes through the real fetch layer and is held by a scripted transport); with kind=head-land: how the held ask settles (fill: the head lands; omit: answered without it, the miss retries omitted too; unfilled: a route that did not answer; fail: a terminal 404; cancel: a transport failure, re-queued in flight)", null, "hold|fill|omit|unfilled|fail|cancel"),
                    Arg("keep", ArgType.Enum, "with kind=head: card keeps what a card's thin row stages (the title and the cover, as a Home or search card leaves them on live data), so the page opens on the head a card click gives it", null, "card"),
                    Arg("go", ArgType.Bool, "with kind=head: false stages it where the listener is (the page does not open), so a card click opens it the way a listener does", "true"),
                    Arg("part", ArgType.Enum, "with kind=head-land after an artist's answer=hold: what lands (overview: the overview and chart, the release cards still in flight; cards: the release cards' fields a few frames later; all: both at once)", "all", "all|overview|cards"),
                    IntArg("cards", "with kind=head-land part=overview: the release cards land this many frames after the overview, inside the verb's own trace (frame N) or before its settle", null, 0, 1000),
                    Arg("loops", ArgType.Enum, "looping tracks, as on every settling verb; unset: skeletons for loading and cold-* (their skeleton is the picture), ignore for the rest", null, "ignore|wait|skeletons"),
                    Arg("ai", ArgType.Enum, "with kind=ai: the AI lyrics settings card's staged status (no module, no download; the next mount puts 'not started' back); lang-failed: a language added to a ready feature failed, setup-failed: a first setup stopped on a language's file, error: the whole feature failed; timed|timing: ready, and the playing track timed by it (done, or a job running), so the lyrics surfaces draw the AI disclosure (stage after a play)", "ready", string.Join("|", InspectSession.AiCases)),
                    Arg("error", ArgType.Enum, "with kind=ai ai=lang-failed|setup-failed|error: the failure kind", "notfound", string.Join("|", InspectSession.AiErrors)),
                    Arg("lang", ArgType.String, "with kind=ai: the language a language failure names (a pack language)", "ja"),
                    Arg("words", ArgType.Bool, "with kind=ai ai=timed: the playing track's lyrics also take word timing (each line's words share its span; the store upgrade a cached result takes), so the lyrics surfaces draw it word by word (a line-synced fake: mount lyrics=line); the next mount empties the lyrics store", "false"),
                    Arg("runtime", ArgType.Enum, "with kind=runtime: the Playback settings' runtime card's staged status (no runtime installed or loaded; the next mount puts the boot's back); problem: the error bar with the diagnostics doors and Retry setup, setup: the not-set-up bar, ready: the facts", "problem", string.Join("|", InspectSession.RuntimeCases)),
                    Arg("issue", ArgType.Enum, "with kind=runtime runtime=problem: the typed reason the bar names", "wrongarch", string.Join("|", InspectSession.RuntimeIssues)),
                    Arg("value", ArgType.Enum, "with kind=music-folders: the local library seeded in memory (no disk, no thread, no setting): none (no folder), scanning (two folders, the first mid-scan), ready (both scanned: an album, loose and unplayable files, a missing one, a cloud-only one), offline (both folders unreachable, their entries kept), changed (ready plus a background change just restated: +4 added, 1 moved), missing (ready with three missing songs and no other unplayable file), listing (the first scan's first second: two folders, nothing read yet), paused (scanning held by battery saver), noaccess (ready, but one music folder refuses this user and a subfolder of the other could not be read), checking (ready plus a network share just added, its reachability being asked off the UI thread), network-online|network-waking|network-slow|network-signin|network-offline (ready plus a NAS share, \\\\nas\\share\\flac, last walked 12 min ago, in that state; slow walks it), folder (path= as the one music folder, walked and read by the real scanner into the in-memory index, synchronously: #240's real-file matching), startup (path= as the one music folder of the in-memory settings, then the app's own start-up, LocalLibrary.Use, over the scratch profile's index file on its own threads: the load, the start-up scan and the restate land over the next frames; once per process, before any other value; state kind=rescope after it is the login's scope switch); with kind=spotify-match (\"Your files and Spotify\"): off (matching off), offer (matching off, the offer on On this PC's Home), matching (the fake catalogue's albums as files, half matched, the chip counting), review (all matched, the review open), focus (the review opened on one untagged song, as Spotify match… opens it), accepted (Exact and Strong accepted, the review closed), versions (phase 2: two copies of Savin' Me both linked to the fake Savin' Me, the copy renamed Savin' Me (hardstyle remix) and set to play by default), versions-spotify (the same, no default chosen), link (the index as it is, e.g. after music-folders value=startup: each file linked to the fake song of its title closest in length, a file named ...remix... set to play by default); with kind=local-peek (what \"Find music on this PC\" counted, no disk; after music-folders value=none): counting (Music and Downloads still counted), landed (Music 1,204 songs with 238 cloud-only, Downloads 37 songs and 12 videos), empty (Downloads holds no song), capped (Music stopped at the 50,000-entry cap), none (no folder to offer); with kind=linked-video (a Spotify track's video version, Shell/Video.LinkedVideos.cs): attach (uri= path=: the file joins the library, linked as the track's video, as the menu's Link a video file and the row's .mp4 drop do), seed-legacy (uri= path=: an old-style attachment in the old store, as an older build left it), migrate (the start-up move of the old store into links), unlink (uri=), default (uri=: Play by default picks the track's video version), list (the reply only); with kind=net (Connectivity.Stage, in place of the fold; absent: report only): online, connecting (a launch's grace), offline (no network), portal (a network sign-in page), service (the provider not answering), mode (Offline mode); with kind=downloads (a made-up board through Transfers.Stage, no engine; every engine verb inert while it stands; the next mount puts the real board back; default mixed): none (the real board back), empty (no rows), waiting (the active board before anything started: 7 rows, all Waiting), active (2 groups, 3 running at fixed figures, 4 waiting), blocked-storage (6 rows on Storage, the Storage banner), blocked-metered (1 running with an override, 5 on Metered, the Metered banner), blocked-offline (all Offline, the Offline banner), paused (paused all, the Paused banner), error (2 Failed: checksum and not found, 1 retrying, 6 recent issues), mixed (one row of every reason and state: the alignment picture), many (2,000 rows in 40 groups)", "ready", "none|scanning|ready|offline|changed|missing|listing|paused|noaccess|checking|network-online|network-waking|network-slow|network-signin|network-offline|folder|startup|counting|landed|empty|capped|off|offer|matching|review|focus|accepted|versions|versions-spotify|link|attach|seed-legacy|migrate|unlink|default|list|online|connecting|portal|service|mode|waiting|active|blocked-storage|blocked-metered|blocked-offline|error|mixed|many"),
                    Arg("age", ArgType.String, "with kind=stale: how long ago the open page last answered, staged (3d, 12h, 90m, 45s, or off for the real age); the page status line writes its stamp as though the page came from disk that old and the service could not be asked (offline plan 6.3, 10.4, run V8)", "3d"),
                    Arg("account", ArgType.Enum, "with kind=net: the account standing staged beside the state (live: signed in; resumable: a stored credential, session not up; signin: refused or signed out; none: a first run)", null, "live|resumable|signin|none"),
                    Arg("path", ArgType.String, "with kind=music-folders value=folder or startup: the folder of real music files to scan (the app's own index file is never touched); with kind=linked-video: the video file"),
                    Arg("hdcp", ArgType.Enum, "with kind=hdcp: the video's screen as the HDCP guard would judge it (no real screen): blocked = protection did not take there (the song plays, every video surface shows the protected-video warning), clear = the window moved to a screen that carries HDCP (the block lifts, the row goes back to its video); the next mount puts the boot's guard back", "blocked", "blocked|clear")], s_settleArgs),
            },
            new(Verb.Dialog, "dialog", "Open the crash prompt (crash, hang), Report a problem (report) or the artist gallery's lightbox over bundled photographs (lightbox) over the current page; key esc closes it", "dialog kind=report")
            {
                Positional = ["kind"], NeedsMount = true, Acts = true,
                Args = Join([Arg("kind", ArgType.Enum, "the dialog (rename: the Rename dialog on the spotify-match versions fixture's copy; signin: the sign-in door of a signed-out profile, offline plan 10.10)", null, "crash|hang|report|lightbox|rename|signin"),
                    Arg("code", ArgType.Enum, "with kind=signin: none (the default: no pairing code; once online one is asked for and the refused wire fails it in place) or staged (a made-up live pairing code, in memory)", "none", "none|staged")], s_settleArgs),
            },
            new(Verb.Skeleton, "skeleton", "Compare a page's loading skeleton with the page loaded: the pending fixture (it never loads) against the loaded uri, every shown key's top and height and every Skel.Region's height, in DIP; firstMoved is the jump a person sees when the data lands", "skeleton loaded=spotify:artist:ar3")
            {
                NeedsMount = true, Acts = true,
                Args =
                [
                    Arg("loaded", ArgType.String, "the loaded page's spotify uri"),
                    Arg("pending", ArgType.String, "a uri of the same kind the fake never answers (default by kind: spotify:artist:arzzqx, album:alzzqx, playlist:plzzqx, concert:cczzqx, show:shzzqx, episode:epzzqx; Liked Songs: staged, its likes Unknown then put back in place)"),
                    Arg("max", ArgType.Int, "each settle's frame cap", "600"),
                    Arg("items", ArgType.Int, "the most moved keys and regions listed", "20"),
                    Arg("tolerance", ArgType.Float, "a move or a height change under this (DIP) is none", "1"),
                ],
            },
            new(Verb.Views, "views", "Which template draws every view key of a theme (the active one) and which layer registered every view and style key; standins counts the keys a stand-in fills", "views filter=standins")
            {
                Args =
                [
                    Arg("theme", ArgType.Enum, "the theme to report (default: the active one)", null, ThemeChoices),
                    Arg("filter", ArgType.Enum, "list every key, only the stand-ins, or only the theme's own (the counts cover every key)", "all", "all|standins|own"),
                    Arg("prefix", ArgType.String, "list only keys starting with this"),
                ],
            },
            new(Verb.Crossings, "crossings", "Cross every window and height edge of the theme both ways over each route, in this one server: a fresh mount inside the old tier per row, then one crossing (old side to new side, frames 1); every crossing reply kept whole, with a row and a table line", "crossings theme=winui routes=[home,album,artist,playlist]")
            {
                Args = Join(
                [
                    Arg("routes", ArgType.List, "the pages: a route key, a spotify: uri, or album|artist|playlist|show|episode (the fixtures al2, ar3, pl0, sh0, ep0)", "home,album,artist,playlist"),
                    Arg("edges", ArgType.List, "only these edges, by name (W1008, H720; tiers lists them)"),
                    Arg("dirs", ArgType.Enum, "narrowing, widening or both", "both", "both|narrow|widen"),
                    Arg("control", ArgType.Bool, "each crossing's own control step (crossing's control: the excess counts what the edge adds over a plain resize)", "true"),
                    Arg("w", ArgType.Float, "the width a height edge is crossed at", "1440"),
                    Arg("h", ArgType.Float, "the height a width edge is crossed at", "960"),
                    Arg("theme", ArgType.Enum, "the theme (default: the active one)", null, ThemeChoices),
                    Arg("kind", ArgType.Enum, "light or dark (default: the current kind)", null, "dark|light"),
                    Arg("gpu", ArgType.Enum, "each row's mount devices: none by default (a crossing reads rects and the scene, never a frame's pixels), hardware or warp to keep pixels for a render after", "none", "warp|hardware|none"),
                    Arg("scale", ArgType.Float, "DPI scale of each row's mount", "1"),
                    Arg("images", ArgType.Enum, "fake or real images", "fake", "fake|real"),
                    Arg("grade", ArgType.Enum, "cover grading", null, "hue|grey|gray|greynow|dark|teal|white|yellow"),
                    Arg("items", ArgType.Int, "entries per list in each crossing reply", "8"),
                    Arg("max", ArgType.Int, "the settle cap", "600"),
                ], s_lintArgs),
            },
            new(Verb.Drag, "drag", "A mouse drag: press on a node's visible centre (refused unless actionable and still; force=true skips) or a point, move dx,dy over steps frames with the button down, release; then settle", "drag key=zune-panel-edge dx=-120 steps=12")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join(s_aimArgs, s_stableArgs,
                [
                    Arg("dx", ArgType.Float, "DIP the pointer travels along x (negative: left)", "0"),
                    Arg("dy", ArgType.Float, "DIP the pointer travels along y (negative: up)", "0"),
                    Arg("to", ArgType.Key, "end on the visible centre of this node instead of dx,dy (a drag onto a tile)"),
                    IntArg("holdMs", "ms the button stays down, still, before the pointer moves (a touch lift's hold)", "0", 0, 10_000),
                    IntArg("pauseMs", "ms the pointer dwells at the end, button down, before the release (a reorder's dwell)", "0", 0, 10_000),
                    Arg("pointer", ArgType.Enum, "mouse or touch (touch events, no hover move first)", "mouse", "mouse|touch"),
                    IntArg("steps", "frames the pointer moves over, one equal move per frame", "8", 1, 600),
                    Arg("button", ArgType.Enum, "the button", "left", "left|right"),
                    Arg("mods", ArgType.String, "modifiers held: ctrl+shift (ctrl, shift, alt, win)"),
                ], s_settleArgs),
            },
            new(Verb.PodcastPages, "podcastpages", "The podcast/audiobook pages' data: load a redacted fixture (assets/spotify/fixtures/podcast-pages, fake mode) into the scope and dump its view model (ShowPage + the first EpisodePage, or AudiobookPage) and the hours allowance; `goto uri=<show>` then opens the page", "podcastpages fixture=book-titled")
            {
                Positional = ["fixture"], NeedsMount = true,
                Args = [Arg("fixture", ArgType.Enum, "the fixture", "book-titled", "show-episodic|show-serial|book-titled|book-tracks|book-inprogress|book-finished"),
                        Arg("path", ArgType.Path, "also write the dump's JSON to this file")],
            },
            new(Verb.Mix, "mix", "#48 Mix: one playlist's Mix data (list and XM flags, lens etag, the mix-state signal template, each row's mixable bits, set-transition template, not-mixable reason, beat grid, cue points and stored recipe), a raw recipe decoded, or (show=roundtrip) every stored recipe decoded and encoded again, byte-compared, unchanged and with one field changed", "mix roundtrip uri=spotify:playlist:plmix")
            {
                Positional = ["show", "uri"],
                Args = [Arg("show", ArgType.Enum, "what to print: the playlist's Mix data, the recipe round trip, the curve value map (EQ dB, cutoff Hz) and the automation steps it yields, (decode, --fake) a made-up lens read of spotify:playlist:plmixwire run through the real playlist decoder and commit, then its Mix data, (cancel) a Fade join cancelled inside its overlap, each voice pulled alone through the engine's mixer, the gain per ms now and as it was, (render) the tables MixRender builds for the engine against the mixstyles curves of the same styles and bars (every planned pair of the playlist, every preset 1-22 at bars 0-32), max deviation, (speed, --fake, mounted) the playlist's beatmatched pair played offline through the engine as the pump arms it (B's rate plan, its glide back to 1 read on the 200 ms tick) and each published step through the reducer into the PUT (playback_speed, f9 and the track metadata), (writes, --fake, mounted) every Mix write sent to the fake server with each request's method, path, headers and body (fields and hex), (fake) the fake server's state, or switch it with fake=, (requests) the requests it recorded since the last writes or fake=clear, (migrate, --fake, mounted) a session start's \"Listen without Mix\" step: the per-PC list (seed= puts entries in it first) sent as account opt-outs, the one log line, the key after, (coldstart, --fake, mounted) the playlist's Mix half as the list write keeps it, the Mix data forgotten as at a launch, the blob staged back as the disk read does (no lens read owed), then the cache identity against the fake server's /diff with the etag held and with it moved, (reorder, --fake, mounted, #48 M8) Smart reorder: the harmonize read, Spotify's order against the list's, the keyed-move write and the list after it, every request, (duplicate, --fake, mounted, #48 M8) Duplicate Mix with the playlist read as someone else's: the duplicate call, the copy read, filed, its Mix turned on and opened", "dump", "dump|roundtrip|semantics|decode|cancel|render|speed|writes|fake|requests|migrate|coldstart|preview|remote|reorder|duplicate"),
                        Arg("seed", ArgType.String, "show=migrate: put these playlist ids (comma list, quoted) in the per-PC \"listen without Mix\" list first, as a build before M2 left it"),
                        Arg("fake", ArgType.Enum, "show=fake: take the fake server offline (no session: nothing is sent), make it refuse every request (503), put it back, or clear its request log", "ok", "ok|offline|fail|clear"),
                        Arg("owner", ArgType.Bool, "show=fake: the fake mixed playlist reads as the user's own (true) or as a followed playlist of someone else's (false)"),
                        Arg("tier", ArgType.Enum, "show=fake (#48 M8): the account reads as Free (the Premium upsell where Mix would be) or Premium", "premium", "premium|free"),
                        Arg("apply", ArgType.Bool, "show=reorder: write Spotify's order after reading it (false: the read and the proposal only)"),
                        Arg("undo", ArgType.Bool, "show=reorder: then write the previous order back, as the toast's Undo does"),
                        Arg("override", ArgType.Bool, "show=duplicate: send the first stored pair's recipe as an unsaved edit (the editor's Duplicate)"),
                        Arg("uri", ArgType.String, "the playlist (default: the fake mixed playlist)"),
                        Arg("from", ArgType.Int, "show=speed: the pair (row from to from + 1) to play (default: the list's first beatmatched pair); show=preview: the pair's first row (default 0)"),
                        Arg("to", ArgType.Int, "show=preview: the pair's second row (default from + 1)"),
                        Arg("do", ArgType.Enum, "show=preview (#48 M5 Hear it): run (start, step frames until it restored: the deck samples and the timeline), start, stop, status, wait (max= frames held to the wall clock, then status), envelope (the automix-preview signal body this editor sends the device that owns playback, decoded back), mark (the deck and queue now, before a preview started elsewhere: the editor's Hear it clicked) or verify (restoredExactly / queueRestored against the mark, once it stopped)", "status", "run|start|stop|status|wait|envelope|mark|verify"),
                        Arg("preset", ArgType.Int, "show=preview: an unsaved edit, the pair's recipe with this preset id"),
                        Arg("resume", ArgType.Bool, "show=preview do=stop: restore playing (true) or paused (false); default as it was"),
                        Arg("loop", ArgType.Bool, "show=preview do=start: loop the pair until stopped"),
                        Arg("every", ArgType.Int, "show=preview do=run: frames between deck samples", "60"),
                        Arg("max", ArgType.Int, "show=preview do=run: the most frames to run (do=wait: the frames to wait)"),
                        Arg("recipe", ArgType.String, "decode this base64 TransitionRecipe instead (with show=roundtrip: round-trip it too)"),
                        Arg("at", ArgType.Float, "show=cancel: where in the overlap the cancel lands (0..1)", "0.4"),
                        Arg("change", ArgType.Enum, "show=roundtrip: the one field changed in the second encode (overlap +1 ms, durationBars +1, the EQ override set to 15 or 7)", "overlap", "overlap|bars|eq"),
                        Arg("mixstate", ArgType.String, "print the mix-state (turn Mix on) body for this revision (hex)"),
                        Arg("curves", ArgType.Int, "print the Connect track metadata the publisher writes for this preset id (Playback.Mix.FadeMeta), at bars= with volume= eq= filter= fx= overrides"),
                        Arg("bars", ArgType.Int, "curves=: the transition's length in bars (0 = not beatmatched: the 2-bar layout)", "0"),
                        Arg("window", ArgType.Int, "curves=: A's window, ms (audio.fade_out_duration)", "2890"),
                        Arg("inWindow", ArgType.Int, "curves=: B's window, ms (audio.fade_in_duration; default the window)"),
                        Arg("volume", ArgType.Int, "curves=: a volume style override (recipe 2.3)"),
                        Arg("eq", ArgType.Int, "curves=: an EQ style override (recipe 2.4)"),
                        Arg("filter", ArgType.Int, "curves=: a filter style override (recipe 2.5)"),
                        Arg("fx", ArgType.Int, "curves=: an effect style override (recipe 2.12)"),
                        Arg("autocheck", ArgType.Path, "Spotify's Auto against the official client's own answers: a folder outside the repo holding auto-pairs*.json (the client's Auto per adjacent pair) *inputs*.json (kind 28 cue candidates and kind 10 durations per track uri) and wire*.json (each track's raw kind 217, 28, 218 and 6 payloads, base64, for the live line: Wavee's own decoders); each pair's inputs run through the real planner (MixPlanner.Plan), the matches counted, every miss listed")],
            },
            new(Verb.Dj, "dj", "AI DJ: the DJ list's attributes; the lexicon session playing it (uri, url, expiry, dj/infinite, the three restrictions, pages fetched with their segments, the next page's url, the lookahead) and the DJ book per queue row (page, segment, jump target, narration slots, subtitle, decision id), the context's toggle locks and the user's held shuffle/repeat, beside the deck and queue; `narration` (D2): the planned narration rows (slot, the track each belongs to, the clip key, the clip's state and length), the prefetch log, the deck's timeline (item, start, end, length), the caption and what is current; do=answers decodes the --fake lexicon service's session and pages; do=play starts the list as a click does; do=jump presses Let DJ pick (cursor before and after, the rows skipped into history, the lexicon answers it caused); do=starve on=true|false makes the --fake service answer no more pages; do=page phase= shows the DJ page's getting ready, not available, offline or idle as a probe; do=names on=false|true forgets the DJ rows' names and lands them again (the page's late names); do=refuse on= status= makes the --fake service refuse the session (403 by default; another status is a failed start); do=expire ends the session's validity; do=run plays on in real time (16 ms frames) for ms= of the frame clock, or until=change the deck moves; do=transfer asks a transfer to the first other Connect device; `seams` / `joins` (D3, D3b): the talk-over and radio plan of every seam from the deck (kind, timing, its events on A's clock, the curves) and the joins the pump scheduled (A's position at B's start and at the announce); do=seams samples= adds each side's gain sampled over its window", "dj do=play")
            {
                Positional = ["do"],
                Args = Join([Arg("do", ArgType.Enum, "what to do; jump = press Let DJ pick; starve on= = no more fake pages; run = play on in real time; transfer without file= = a transfer to the first other "
                                 + "Connect device (refused during a narration); the Connect half (D4): envelope = the play body a start of uri= sends another "
                                 + "device, cluster = fold the ClusterUpdates of file= (base64 per line) as a dealer push and read the mirror, transfer file= = a "
                                 + "transfer of the DJ in uri= into Wavee from file= (a transfer command body), restore = the launch restore of a DJ "
                                 + "deck on track=, bodies = the lexicon decode of the fake session as identity, gzip and zstd bodies; telemetry (D5) = "
                                 + "on=true arms a tap on the play report's events (on=false drops it), without on= the tapped RawCoreStream and "
                                 + "RawCoreStreamSegment payloads decoded field by field (all=true lists every event by name)", "status",
                                 "status|answers|play|jump|seams|page|names|refuse|starve|expire|run|telemetry|" + InspectSession.DjConnectVerbs),
                             Arg("uri", ArgType.String, "the DJ list (default: the fake one)"),
                             Arg("phase", ArgType.Enum, "do=page: the DJ page's phase as a probe (none = its own)", "none", "none|loading|unavailable|offline|idle"),
                             Arg("on", ArgType.String, "do=names: false forgets the DJ rows' names (the page shimmers them and asks), true lands them; do=starve: true (no more pages) or false; do=refuse: true (the fake refuses the session, 403) or false; do=telemetry: true arms the tap, false drops it"),
                             Arg("all", ArgType.String, "do=telemetry: true lists every tapped event (the rest by name and size)"),
                             Arg("status", ArgType.Int, "do=refuse: the status the fake refuses the session with (default 403: no DJ on the account; any other is a failed start)"),
                             Arg("pages", ArgType.Int, "do=answers: how many pages to decode after the session (default 3)"),
                             Arg("ms", ArgType.Int, "do=run: how much of the frame clock to play (default 1000, at most 600000); do=restore: the deck's position (default 30000)"),
                             Arg("until", ArgType.Enum, "do=run: stop early when the deck moves", "ms", "ms|change"),
                             Arg("file", ArgType.String, "do=cluster / do=transfer: the file to feed"),
                             Arg("track", ArgType.String, "do=restore: the deck's track uri"),
                             Arg("samples", ArgType.Int, "do=seams: sample each side's gain every this many ms over its window (default 250)"),
                             Arg("n", ArgType.Int, "do=seams: how many seams from the deck on (default 12)"),
                             Arg("try", ArgType.Bool, "do=cluster: then ask for shuffle, repeat and play-here, and read back that nothing changed")], s_settleArgs),
            },
            new(Verb.Setting, "setting", "List every Settings dial of the registry (id, legacy ids, category, group, kind, value, writer), or read or set one through the dial's own writer as a Settings view does (the theme's options are dials too; `option` writes them by their own grammar)", "setting id=lyrics.blur value=40")
            {
                Positional = ["id", "value"],
                Args = Join([Arg("category", ArgType.String, "only this category's dials (home|appearance|sound|playback|lyrics|notifications|system|storage|account|help, or an old slug)"),
                             Arg("id", ArgType.String, "the dial: its registry id (playback.crossfade) or its old row id (crossfade), any case"),
                             Arg("value", ArgType.String, "a toggle's true|false, a slider's number, a choice's index; an action takes none (naming an action presses it)")], s_settleArgs),
            },
            new(Verb.Settings, "settings", "Ask the settings search: q= ranks the dials and feature pointers for a query (id, score, matched fields, title, place; close matches; the bytes the query allocated; the no-match lines), focus= opens a dial or category through the deep-link door as a link does; model= prints what the registry page is handed (categories, arrival, home, a category body, with q= the box results); press= runs the box keys; no args reports the index and every dial whose terms are missing", "settings q=crosfade")
            {
                Positional = ["q"],
                Args = Join([Arg("q", ArgType.String, "the query, as typed into a settings box (with model=: written to the page box's cell and ranked as a keystroke)"),
                             Arg("focus", ArgType.String, "a settings link: category, category/dialId, dialId, or any old slug or row id (wavee://open?route=settings&arg=...); or a feature pointer's id (pointer.downloads)"),
                             IntArg("limit", "results to list", "8", 1, 30),
                             Arg("model", ArgType.String, "the registry page's model (contract 1.116): the category list, the open category and arrival, the home's facts, this category's body (a slug; empty: the open one), with q= the box's results"),
                             Arg("press", ArgType.Enum, "the page box's key handler: down|up move the highlight through the results, enter opens the highlighted dial, esc clears then leaves", null, "down|up|enter|esc")], s_settleArgs),
            },
            new(Verb.Drop, "drop", "Read a local file's format, tags, length and cover location with the tag readers (#240) and import it into Local files as a drop does (import=false: the read alone); the reply is every field read and the row's face; then settle. With os=: play one step of an OS drag (files, folders, links, text) through the engine's external-drop seam at x,y, as the OLE target forwards a real one (#240 §3.15 drop anywhere): the reply is the effect, the drag's plan (kind, zones, chip, refusal) and the drop panel's state", "drop os=enter paths=C:/music/a.flac|C:/music/b.flac x=900 y=500")
            {
                Positional = ["path"],
                Args = Join([Arg("path", ArgType.String, "the file to read"),
                             Arg("import", ArgType.Bool, "false: read the file and stage nothing", "true"),
                             Arg("os", ArgType.Enum, "an OS drag step: enter (with the payload), over, leave or drop", null, "enter|over|leave|drop"),
                             Arg("paths", ArgType.String, "with os=: the dragged files and folders, '|'-joined (the engine hands them on enter); * offers files with an empty list (an engine that reads them only at drop)"),
                             Arg("uris", ArgType.String, "with os=: the dragged links, '|'-joined (UniformResourceLocatorW / text/uri-list)"),
                             Arg("text", ArgType.String, "with os=: the dragged text (CF_UNICODETEXT)"),
                             Arg("x", ArgType.Float, "with os=: the pointer, window DIP (default: the window's centre)"),
                             Arg("y", ArgType.Float, "with os=: the pointer, window DIP (default: the window's centre)")], s_settleArgs),
            },
            new(Verb.Hint, "hint", "The in-app hints (settings rework phase 3): list every hint with its budget and verdict, force one's trigger true for one mount (show), forget every hint's budget and the use facts (reset), or read and load the persisted blob (state)", "hint show id=ai-lyrics")
            {
                Positional = ["do", "id"],
                Args = Join([Arg("do", ArgType.Enum, "list (every hint, its budget and verdict) · show (force id's trigger for one mount) · reset · state (the blob; with blob= load it as a launch does)", "list", "list|show|reset|state"),
                             Arg("id", ArgType.String, "the hint (hint list names them: ai-lyrics, lossless, crossfade, ...)"),
                             Arg("blob", ArgType.String, "with do=state: the hints.state blob to write and read back")], s_settleArgs),
            },
            new(Verb.Recent, "recent", "Recently changed: the last five dial writes from any surface, newest first, with where each came from (persisted across restarts in the hint blob)", "recent")
            {
                Args = [Arg("clear", ArgType.Bool, "true empties the ring", "false")],
            },
            new(Verb.Window, "window", "Park the window the way the OS does (minimized, or hidden to the tray) or restore it, blur or re-activate it (active=false|true), and move the cold-maintenance clock ahead so its 30 s services (the scene slab trim) run on the next frame; a parked window's frames skip paint but drain posts, flush and run cold maintenance", "window state=minimized advance=31000")
            {
                Positional = ["state"], NeedsMount = true, Acts = true,
                Args = Join([Arg("state", ArgType.Enum, "minimized (the caption button), hidden (close to tray) or restored (the restore edge paints the next frame; then settle)", null, "minimized|hidden|restored"),
                             Arg("active", ArgType.Bool, "false blurs the window (the WindowBlur a deactivation sends: hover cleared, a pointer that was in leaves the window), true re-activates it (the pointer is back with the next move)"),
                             Arg("advance", ArgType.Float, "move the cold-maintenance clock this many ms ahead first (31000 makes a 30 s deadline due)", "0") with { Min = 0 },
                             Arg("floor", ArgType.Int, "set the scene slab's trim floor (SceneStore.CapacityFloor; a mount starts at the app's Shell.SceneCapacity, 8192)") with { Min = 0 },
                             IntArg("frames", "frames to run after the change when not restoring (parked frames while parked)", "2", 0, 100_000)], s_settleArgs),
            },
            new(Verb.Transport, "transport", "Drive the playback sequencer as the transport and the queue verbs do (next, prev, a natural end, shuffle, repeat, add/playnext, a track ruled unavailable) and read back the deck, the modes, the queue rows and the panel's up-next list; then settle", "transport do=next")
            {
                Positional = ["do", "value"], NeedsMount = true, Acts = true,
                Args = Join([Arg("do", ArgType.Enum, "status, next, prev, end (the track ran out), pause, resume, seek (ms=), shuffle (value=on|off), repeat (value=off|all|one), add / playnext (uri=), clear (the user queue), dead (uri=: the catalog rules it unavailable; why=region|premium|gone names the reason, default gone), duration (ms=: the decoder reports the playing row's real length, a same-row duration change), audiobook (uri=: the catalogue classifies a show as a book), putstate (the connect-state PUT body the deck would send now, base64, and its playback_quality read back; nothing is sent), cluster (file=: captured connect-state cluster pushes, one base64 ClusterUpdate per line, through the real decoder: `decoded`, per frame the active device's playback_quality and the device picker's words and the Lossless badge for it; nothing is folded), remotequality (value=hifi|hifi24|veryhigh|high|normal|none: --fake's active Connect device states that playback_quality, as a push re-stating it would), telemetry (the playing row's RawCoreStream and closing segment as the registration would report them, base64; nothing is sent), inbound (file=: a controller's play/transfer command body, decoded and handed to the host as the dealer glue does), metadata (file=: a captured extended-metadata response body committed through the real decoder, market= the session market it decodes under; replies every TRACK_V4 entity's row verdict, reason and ladder verdict)", "status", "status|next|prev|end|pause|resume|seek|shuffle|repeat|add|playnext|clear|dead|duration|audiobook|putstate|cluster|remotequality|telemetry|inbound|metadata"),
                             Arg("value", ArgType.String, "shuffle on|off, repeat off|all|one"),
                             Arg("uri", ArgType.String, "a spotify:track: uri for add, playnext and dead; a spotify:show: uri for audiobook"),
                             Arg("ms", ArgType.Int, "the seek target (seek), the new length (duration)", "0"),
                             Arg("file", ArgType.String, "with do=inbound: the command body (JSON) to decode and hand to the host; with do=metadata: the extended-metadata response (protobuf)"),
                             Arg("market", ArgType.String, "with do=metadata: the 2-letter market the payload decodes under (empty: none, every gate admits)"),
                             Arg("why", ArgType.String, "with do=dead: the reason the row and the list's unavailable bar name, region|premium|gone", "gone")], s_settleArgs),
            },
            new(Verb.Timecode, "timecode", "Read the playback timeline tap and the LTC output (#154), or set a timecode dial: the master track, its audible position, rate, flags and epoch as Playback.Timeline composes them, and the engine anchor with its publisher counters; samples= takes a series every= ms apart (run as frames when mounted: the headless endpoint is paced by the frame clock)", "timecode do=status samples=5 every=200")
            {
                Positional = ["do"],
                Args = [Arg("do", ArgType.Enum, "status, or set (key=, value=: the Settings rows' own verbs)", "status", "status|set"),
                        IntArg("samples", "readings to take, every= ms apart (one reply, a `series` array when more than one)", "1", 1, 2000),
                        IntArg("every", "ms between readings", "200", 0, 60_000),
                        Arg("key", ArgType.Enum, "with do=set: the timecode dial", null, "enabled|device|rate|start|level|offset|clx"),
                        Arg("value", ArgType.String, "with do=set: true|false, an endpoint id (headless: any), 24|25|29.97|30, 0|1, dB, ms")],
            },
            new(Verb.Usage, "usage", "The anonymous daily usage count (Platform/Usage.cs; docs/guide/usage-count.md), without the network: why this process never sends (blocked), the acceptance, the stored day/week/month state, today's decision and the exact body it would send, the scheduler's next check and last outcome, the last body sent; sim= walks a list of UTC dates through the flag logic from the stored state (or fresh=true: a new install) and answers each day's body, writing nothing", "usage sim=2026-11-28,2026-11-28,2026-11-30,2026-12-01 fresh=true")
            {
                Args = [Arg("sim", ArgType.String, "comma-separated UTC dates (yyyy-MM-dd), in order: each is decided from the state the previous one left (a due day counts as accepted by the service)"),
                        Arg("fresh", ArgType.Bool, "with sim=: start from an empty state (a new install) instead of the stored one", "false"),
                        Arg("accept", ArgType.Bool, "stamp the policy's acceptance (today) in the in-memory store, as the wizard's Accept does", "false"),
                        Arg("record", ArgType.Bool, "store today's count as the service's 204 would (no network), so Settings shows a last-sent body", "false")],
            },
            new(Verb.Lesson, "lesson", "#48 Learn Mix (the dialog): its state (the chapter, the take-apart's beat, the values and targets, the overlap, the preset, Sunrise's key and tempo, what plays, the playhead) and its takes; do= acts (open, close, go stage= step=, next, set layer= v=, compare before=, play, stop, bars dir=, preset id=, key camelot=, bpm dir=, sheet tab=, closesheet; they need a mount and settle) or exports the chapter's pair as WAV (wav out=); wait= first blocks until the takes in flight are rendered (wall ms)", "lesson do=go stage=build step=2")
            {
                Positional = ["do"],
                Args = Join([Arg("do", ArgType.Enum, "what to do", "status", "status|open|close|go|next|set|compare|play|stop|bars|preset|key|bpm|sheet|closesheet|wav"),
                        Arg("stage", ArgType.Enum, "with do=go: the chapter", null, "intro|songs|apart|build|overlap|presets|done"),
                        IntArg("step", "with do=go stage=build: the layer (0..4)", "0", 0, 4),
                        IntArg("layer", "with do=set: the layer (default: the step's)", null, 0, 4),
                        Arg("v", ArgType.Float, "with do=set: the value 0..1 (snapped as a drag)", "1"),
                        Arg("before", ArgType.Bool, "with do=compare: the version without the layer", "true"),
                        IntArg("dir", "with do=bars or do=bpm: -1 or 1", "1", -1, 1),
                        IntArg("id", "with do=preset: -1 (Auto) or a preset id", "-1", -1, 22),
                        IntArg("camelot", "with do=key: Sunrise's key (1..24)", "16", 1, 24),
                        IntArg("tab", "with do=sheet: 0 tempo, 1 key", "0", 0, 1),
                        Arg("out", ArgType.String, "with do=wav: the folder", null),
                        IntArg("wait", "ms to wait (wall time) for the takes in flight (0: none)", "0", 0, 60_000)], s_settleArgs),
            },
            new(Verb.MixStyles, "mixstyles", "#48 Mix style table: a preset's resolved style ids and every lane's out and in curve at a bar count, in the Connect metadata spelling; or check= the generators against the official client's own tables in a folder outside the repo (max deviation per lane, style and bar count over the 1025-point engine table, and a total)", "mixstyles preset=17 bars=4")
            {
                Positional = ["preset"],
                Args = [IntArg("preset", "the preset id (1 Fade, 2 Blend, 3 Rise, 4 Melt, 11 Slam, 17 Wave, 20 Dissolve, 21 Surge, 22 Afterglow; 5-19 internal; 0 No transition; another id renders as Fade)", "1", -1, 1000),
                        IntArg("bars", "the transition's length in bars (0 = not beatmatched: the 2-bar layout)", "0", 0, 1000),
                        Arg("bpm", ArgType.Float, "A's tempo, for the echo and delay time", "120") with { Min = 1, Max = 400 },
                        IntArg("volume", "a volume style override (recipe 2.3)", null, -1, 127),
                        IntArg("eq", "an EQ style override (recipe 2.4)", null, -1, 127),
                        IntArg("filter", "a filter style override (recipe 2.5)", null, -1, 127),
                        IntArg("fx", "an effect style override (recipe 2.12)", null, -1, 127),
                        IntArg("looping", "a looping style override (recipe 2.16)", null, -1, 127),
                        Arg("check", ArgType.Path, "a folder with the client's tables (volume.json, eq.json, filterfx.json, fx.json, presets.json, looping.json, limits.json): compare every generator with them"),
                        Arg("tol", ArgType.Float, "with check: the deviation that counts as an exception", "0.000001", requires: "check"),
                        Arg("rows", ArgType.Bool, "with check: list every curve's deviation", "true", requires: "check")],
            },
            new(Verb.Home, "home", "The pinned Home: read the board (status, doc, plan, verify) or act through the verbs the themes call (edit, customize, pin, unpin, add, remove, size, move, open, close, option, surface, search, undo, redo, reset); turn a paged section (page); drive a Spine Shelf (shelf) or a Release Spotlight card (spotlight); acting ones settle", "home do=pin uri=spotify:album:al2")
            {
                Positional = ["do"], NeedsMount = true, Acts = true,
                Args = Join([Arg("do", ArgType.Enum, "what to do", "status", "status|doc|plan|explain|verify|edit|customize|pin|unpin|add|remove|size|move|open|close|option|surface|search|undo|redo|reset|page|shelf|spotlight|preview"),
                             Arg("path", ArgType.Path, "doc: also write the document's JSON to this file"),
                             Arg("facet", ArgType.String, "plan / explain: the facet (empty: All)", ""),
                             Arg("on", ArgType.Bool, "edit: on or off", "true"),
                             Arg("item", ArgType.String, "the entry id (home do=status lists them; home:tile:<id> is accepted)"),
                             Arg("uri", ArgType.String, "pin / unpin: an entity uri or a route key"),
                             Arg("group", ArgType.String, "pin / add: the group (today|pinned|spotify)"),
                             Arg("source", ArgType.String, "add: a catalogue id (widget.upNext, pin:<pin id>, section:<key>)"),
                             Arg("at", ArgType.Int, "add: the index inside the group", "-1"),
                             Arg("size", ArgType.Enum, "add / size: the size (size: next cycles)", null, "auto|s|m|l|full|next"),
                             Arg("by", ArgType.Int, "move: steps through the order (negative: back)"),
                             Arg("to", ArgType.Enum, "move: to the group's start or end", null, "start|end"),
                             Arg("onto", ArgType.String, "move: onto this entry (later: after it; earlier: before it; a group head: its start)"),
                             Arg("dir", ArgType.Enum, "move: one step toward a side (up and down: onto the nearest tile); page: left is the previous page, right the next", null, "left|right|up|down"),
                             Arg("page", ArgType.Int, "page: the page to show, from 1 (key: the section's zone key or a unique part of it)", "1"),
                             Arg("refocus", ArgType.Bool, "close: focus goes back to the tile", "true"),
                             Arg("key", ArgType.String, "option: the option's key; page: the paged section; shelf: the shelf; spotlight: the card"),
                             Arg("value", ArgType.String, "option: the value"),
                             Arg("open", ArgType.Bool, "surface: open or close", "true"),
                             Arg("kind", ArgType.Enum, "surface: which", "band", "band|allitems|addrow|find"),
                             Arg("arg", ArgType.String, "surface: a selector kind, a pivot or a group id"),
                             Arg("q", ArgType.String, "search: the text typed", ""),
                             Arg("items", ArgType.Int, "search: the most hits listed", "40"),
                             Arg("scope", ArgType.Enum, "reset: this page or everything", "page", "page|everything"),
                             Arg("confirm", ArgType.Bool, "reset scope=everything: answer Classic's question yes", "false"),
                             Arg("spine", ArgType.Int, "shelf: open item n (from 1) as a click on its spine (key: the shelf's key or a unique part of it)"),
                             Arg("dwell", ArgType.Int, "shelf: rest on spine n (from 1): the meter fills, then it opens"),
                             Arg("tile", ArgType.Int, "shelf: point at song n (from 1) of the open card; 0 leaves the tile"),
                             Arg("leave", ArgType.Bool, "shelf: the pointer leaves the shelf (a dwell cancels, a live tile stops); spotlight: the pointer leaves the card", "false"),
                             Arg("song", ArgType.Int, "spotlight: point at song n (from 1; 0 the card's face song) of the card (key: the zone key or the album uri, or a unique part)"),
                             Arg("press", ArgType.Enum, "shelf: a key on the focused spine", null, "left|right|up|down|home|end|enter"),
                             Arg("sound", ArgType.Enum, "preview: the shelf's sound button (toggle flips it)", null, "on|off|toggle"),
                             Arg("volume", ArgType.Float, "preview: set the user's volume (0..1, the slider's linear position) as the volume slider does"),
                             Arg("music", ArgType.Enum, "preview: pause, resume or stop the user's music", null, "pause|play|stop"),
                             Arg("samples", ArgType.Bool, "preview: list the per-tick levels recorded since the last read (and clear them)", "false")], s_settleArgs),
            },
            new(Verb.Hold, "hold", "Press and hold: the button stays down ms on the frame clock (on a node's visible centre or a point), then a release there or a drag of dx,dy; then settle", "hold key=home:tile:d-recents ms=600 pointer=touch")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join(s_aimArgs, s_stableArgs,
                [
                    IntArg("ms", "how long the press is held", "600", 16, 10_000),
                    Arg("pointer", ArgType.Enum, "mouse or touch", "mouse", "mouse|touch"),
                    Arg("then", ArgType.Enum, "after the hold: release where it pressed, or drag dx,dy", "release", "release|drag"),
                    Arg("dx", ArgType.Float, "then=drag: DIP along x", "0"),
                    Arg("dy", ArgType.Float, "then=drag: DIP along y", "0"),
                    IntArg("steps", "then=drag: frames the pointer moves over", "8", 1, 600),
                ], s_settleArgs),
            },
            new(Verb.Focus, "focus", "Move keyboard focus to a node (the focus ring shows, as after Tab) without a click; then settle", "focus key=home:tile:d-recents")
            {
                Positional = ["key"], NeedsMount = true, Acts = true,
                Args = Join([Arg("key", ArgType.Key, "the node (exact key)"), Arg("nth", ArgType.Int, "which match, in reading order", "0") with { Min = 0 }], s_settleArgs),
            },
            new(Verb.Said, "said", "The announcements (screen-reader text) since the last said: text, assertive, frame. Every acting verb's after{} carries its own as said[]", "said")
            {
                Args = [Arg("clear", ArgType.Bool, "forget what this read returns (false: the next said returns it again)", "true")],
            },
            new(Verb.Perf, "perf", "Frame-cost capture around any verbs: on starts it (every later frame is recorded under its verb), report judges every frame against the budget (per verb: max, p95, presents, jit, hot alloc; each frame over budget with its top phase and the relayout scope or components behind it; hot-phase allocation on steady animation frames), off stops it", "perf on budget=16.7")
            {
                Positional = ["do"],
                Args = [Arg("do", ArgType.Enum, "on, off, report or status", "report", "on|off|report|status"),
                        Arg("budget", ArgType.Float, "the frame budget in ms (default: the refresh interval the host paced at, 16.67 at 60 Hz)") with { Min = 0.5, Max = 1000 },
                        Arg("judge", ArgType.Enum, "on: ui (flush + layout + anim + record + postSubmit, JIT subtracted) or total (ui + submit: on WARP the CPU rasteriser)", "ui", "ui|total"),
                        Arg("census", ArgType.Bool, "on: the host's render census names the components of a slow flush (costs frame time)", "false"),
                        Arg("rows", ArgType.Enum, "report: the per-frame rows listed (over: the over-budget and alloc frames)", "over", "over|all|none"),
                        IntArg("items", "report: the most entries per list", "20", 1, 5000),
                        Arg("path", ArgType.Path, "report: also write every row to this JSON file"),
                        Arg("reset", ArgType.Bool, "report: forget the frames after the report (the next report starts afresh)", "false")],
            },
            new(Verb.Film, "film", "Trace N frames from where the host stands (start the motion with an acting verb's settle=false) and lay every Nth frame into one contact-sheet PNG labelled with frame and time; keys=/prefix= add each key's motion curve with its steps, reversals, stalls and snaps", "film frames=40 every=4 path=C:/WAVEE/scratch/x/film.png prefix=home:section:")
            {
                Positional = ["frames"], NeedsMount = true,
                Args = Join([IntArg("frames", "frames to film", "40", 1, 600), IntArg("every", "keep every Nth frame (the last always)", "4", 1, 600),
                             Arg("path", ArgType.Path, "the contact sheet (.png)"), IntArg("cols", "cells per row", "5", 1, 20),
                             Arg("scale", ArgType.Float, "each cell's scale of the frame (0.05 < scale <= 1)", "0.5"),
                             Arg("framesDir", ArgType.Path, "also write each kept frame whole to this folder (f000.png, ...)"),
                             Arg("crop", ArgType.Key, "cells show only this node's drawn rect (8 DIP around it, on the window) as it stood when the film began"),
                             IntArg("max", "the most nodes watched", "20", 1, 500)], s_traceOptions),
            },
            new(Verb.Pointer, "pointer", "Pointer realism: glide through waypoints (a key's visible centre, at:x:y, or leave = off the window) one real move per frame over steps frames, resting each waypoint's @ms on the frame clock; then settle", "pointer path=[home:tile:a@700,home:tile:b@300,leave@200] steps=6")
            {
                NeedsMount = true, Acts = true,
                Args = Join([Arg("path", ArgType.List, "waypoints: key[@ms], at:x:y[@ms] or leave[@ms]"),
                             IntArg("steps", "frames each glide takes (one move per frame)", "6", 1, 600),
                             IntArg("dwell", "ms rested at a waypoint that names none", "0", 0, 60_000),
                             Arg("ease", ArgType.Enum, "the glide's pace: linear (even steps) or inout (a hand's start and stop: cubic ease in-out, as the live driver records)", "linear", "linear|inout"),
                             Arg("film", ArgType.Path, "film the walk itself: a contact sheet (.png) of the path's frames and `tail` more, with film's every/cols/scale/crop and the keys'/prefixes' motion curves (each key waypoint is aimed when its leg starts, so a target that moved is followed)"),
                             IntArg("tail", "with film: frames filmed after the last waypoint's rest", "30", 0, 600),
                             Arg("keys", ArgType.List, "with film: exact keys whose motion curves to write"),
                             Arg("prefix", ArgType.List, "with film: key prefixes whose motion curves to write"),
                             IntArg("every", "with film: keep every Nth frame (the last always)", "2", 1, 600), IntArg("cols", "with film: cells per row", "6", 1, 20),
                             Arg("scale", ArgType.Float, "with film: each cell's scale of the frame", "0.5"),
                             Arg("crop", ArgType.Key, "with film: cells show only this node's drawn rect")], s_settleArgs),
            },
            new(Verb.Friends, "friends", "Read the friend-activity run, or land a friend's change the way the dealer pushes it (hm://listening-activity/, the captured shape) through the real decoder and commit: that row is replaced in place and the run re-sorts playing first, then newest. With a mount the reply settles (trace= sees the change)", "friends push=sam-okafor track=spotify:track:tr7 playing=true")
            {
                Acts = true,
                Args = Join([Arg("push", ArgType.String, "the friend whose activity changed: a bare username (christos, sam-okafor, alex-rivers, mia-solace, jun-park) or spotify:user:<id>"),
                             Arg("track", ArgType.String, "with push: the spotify:track: uri the push names"),
                             Arg("playing", ArgType.Bool, "with push: isPlaying (false is a pause: same track, same start)", "true"),
                             IntArg("agoMs", "with push: the activity started this long ago", "0", 0, 1_000_000_000),
                             Arg("context", ArgType.String, "with push: the contextUri (a spotify:playlist: one lands as the row's context)"),
                             Arg("raw", ArgType.Path, "land this frame file as received instead (a captured push)")], s_settleArgs),
            },
            new(Verb.Nudge, "nudge", "Read or drive the rate/star nudge: the decision with every check, the ledger, the card. Load a fixture, pin a fact, fake the Store, fire a track boundary; expect= turns a mismatch into ok:false", "nudge fixture=eligible channel=store")
            {
                Acts = true,
                Args =
                [
                    Arg("fixture", ArgType.Enum, "a named ledger, clock and channel (docs/guide/agent-inspect.md); loading one also resets every pin", null,
                        "fresh|day3|eligible|short-days|short-hours|asked-60|asked-130|asked-130-quiet|capped|rated|starred|opted-out|troubled|troubled-old|milestone-99|milestone-100|existing|existing-lapsed|existing-later|existing-capped"),
                    Arg("channel", ArgType.Enum, "the install source", null, "store|github|source"),
                    Arg("session", ArgType.Enum, "this launch", null, "ordinary|after-update"),
                    Arg("window", ArgType.Enum, "the window fact: a headless window is never the active one, so it is pinned (default front)", null, "front|behind|minimized|tray"),
                    Arg("policy", ArgType.Enum, "the thresholds: default (milestones on) or plain (no milestone)", null, "default|plain"),
                    Arg("starsCache", ArgType.String, "the cached star count: 86@-2h, 86@-8d, none"),
                    Arg("stars", ArgType.String, "the star fetch's next answer: a count, or fail"),
                    Arg("refresh", ArgType.Bool, "run RefreshStarsIfDue now (it runs at boot in the app); needs a mount"),
                    Arg("clock", ArgType.String, "calendar time as an offset from the seed date: +130d, -2d, +6h, reset"),
                    Arg("trouble", ArgType.String, "a fault at: now, -8d, none"),
                    IntArg("sessionAge", "minutes since this launch (the launch ask's hold in the update session)", null, 0, 100000),
                    Arg("store", ArgType.Enum, "the Store dialog's next answer (default succeeded)", null, "succeeded|canceled|network|error|unavailable"),
                    Arg("link", ArgType.Enum, "whether opening a URL or URI works (default ok)", null, "ok|fail"),
                    Arg("fire", ArgType.Bool, "a track boundary now, through RateNudge.OnTrackBoundary (the playback effect's own entry); needs a mount"),
                    Arg("tick", ArgType.Bool, "run the once-a-second check now; needs a mount"),
                    Arg("raw", ArgType.String, "write this raw ledger string to settings (with reload=true: the corrupt-value path)"),
                    Arg("reload", ArgType.Bool, "re-read the ledger from settings: the persistence round trip"),
                    Arg("expect", ArgType.String, "show:rate:1 | show:star:2 | show:rate:1:launch | quiet:<Rule> | closed (comma list): ok:false on a mismatch"),
                    Arg("expectLedger", ArgType.String, "comma list of ledger fields that must match, e.g. asks=1,last=NotNow,enabled=true"),
                    Arg("expectLaunched", ArgType.String, "a prefix the last launched URL must start with, or none"),
                    Arg("expectCard", ArgType.Enum, "the card on screen; needs a mount", null, "shown|hidden"),
                ],
            },
            new(Verb.LocalScan, "localscan", "Run the local-files scanner (#240) on a folder, read-only, against a private in-memory index: a cold scan, warm rescans and the start-up (journal) path, with the summary numbers; the app's index is not touched", "localscan path=D:/Music runs=3")
            {
                Positional = ["path"],
                Args = [Arg("path", ArgType.String, "the folder of music to scan (read-only)"),
                        IntArg("runs", "warm rescans (best and median reported)", "3", 1, 20)],
            },
            new(Verb.Decode, "decode", "Decode a local file with the decoder its content picks (#240: WAV and AIFF PCM included), as playback opens it, into a raw float32 stereo file (no device, no mount): the layout, the label, the exact length and gapless frames, the decoded frame count, the applied gain; seekMs= first seeks there", "decode path=C:/music/a.wav out=C:/scratch/a.f32 rate=44100")
            {
                Positional = ["path"],
                Args = [Arg("path", ArgType.String, "the local file to decode"),
                        Arg("out", ArgType.String, "where to write the decoded float32 little-endian stereo frames (none: count only)"),
                        IntArg("rate", "the mix rate to decode into (0 = the file's own rate: no resampling)", "0", 0, 768000),
                        IntArg("seekMs", "seek here first (the decoder's own seek), -1 = no seek", "-1", -1, 86400000),
                        IntArg("ms", "decode at most this much (0 = to the end)", "0", 0, 86400000)],
            },
            new(Verb.LocalIndex, "localindex", "List the app's local index (#240): every entry's LocalId, music folder id, relative path and state, every folder record and the hidden set, filtered by a relative path prefix; read-only", "localindex prefix=Artist")
            {
                Positional = ["prefix"],
                Args = [Arg("prefix", ArgType.String, "the start of the relative paths to list (\"\" lists all)"),
                        Arg("rename", ArgType.Int, "first rename this LocalId in Wavee (LocalLink.Rename, as the drawer does)"),
                        Arg("title", ArgType.String, "with rename: the new title"),
                        Arg("compact", ArgType.Bool, "write the index's bin now (compact the log into it)", "false"),
                        Arg("mark", ArgType.Int, "set the LocalId high-water mark kept outside the bin, as a previous run left it (before state kind=music-folders value=startup)")],
            },
            new(Verb.DjTts, "djtts", "The AI DJ's text-to-speech client (Spotify.DjTts; --fake answers in process): fulfil prints the request body (hex and fields), what the transport received, the 303 and its Location and that it was not followed; ensure starts a clip (fixture=, ssml=, manifest= or seconds= with n=) and waits for it; cache lists the clips and counters; play opens a clip through SourceRoute.Tts and decodes it with the MP3 decoder paced at 1x (format, exact length, the gain folded against the formula, the position series, the first audio against the download's end); gain tabulates every normalization mode; reset forgets the session", "djtts play fixture=intro")
            {
                Positional = ["do"],
                Args = [Arg("do", ArgType.Enum, "fulfil, ensure, cache, play, gain or reset", "cache", "fulfil|fulfill|ensure|cache|play|gain|reset"),
                        Arg("fixture", ArgType.Enum, "a fake clip: welcome (3.4 s), jump (4.9 s), intro (24.5 s, streamed with no length), flaky (the fulfil fails once), broken (fails twice), cdnflaky (the CDN refuses its first GET)", null, "welcome|jump|intro|flaky|broken|cdnflaky"),
                        Arg("ssml", ArgType.String, "the narration's SSML (instead of a fixture)"),
                        Arg("manifest", ArgType.String, "a narration item's media.manifest, base64: its body (field 1.1.4) is sent verbatim"),
                        Arg("via", ArgType.Enum, "with do=fulfil: build the body from the narration keys, or wrap a reordered body in a manifest and send that", "keys", "keys|manifest"),
                        Arg("key", ArgType.String, "with do=play: the clip's key (32 hex)"),
                        Arg("seconds", ArgType.Float, "with do=ensure: distinct clips of this length (a break in the SSML), n= of them"),
                        IntArg("n", "with seconds=: how many clips", "1", 1, 200),
                        IntArg("wait", "with do=ensure: wait up to this many ms for the clips (and the spill) to settle", "0", 0, 600_000),
                        Arg("pace", ArgType.Bool, "with do=play: decode at 1x (false: as fast as the bytes allow)", "true"),
                        IntArg("rate", "with do=play: the mix rate to decode into", "44100", 8_000, 768_000),
                        IntArg("ms", "with do=play: decode at most this much (0 = to the end)", "0", 0, 86_400_000),
                        IntArg("every", "with do=play: ms of position between series samples", "1000", 50, 60_000),
                        Arg("disk", ArgType.Bool, "with do=reset: also delete the spill folder", "false")],
            },
            new(Verb.Downloads, "downloads", "The transfer engine on the fixture provider (offline-transfer-engine-implementation.md §13.2): snapshot answers the engine's JSON (§13.3; the board's, staged or real, until the engine runs); step advances a staged board's figures n ticks of the engine's 4 Hz publish (state kind=downloads value=active first), running frames= frames after each when mounted; the engine verbs (start, add, env, policy, verb, wait, suspend, resume, move, sweep, stop, crash) run the real engine in the scratch profile on the fixture's in-process transport (start first; the others reply 'engine not running' before it). M5's doors on the offline manager: standin (id=<page> group=<collection>: a page's header saves and links that collection), header (id=<page> [max=ms]: the header control's phase, words and counts, after watching max ms), press (id=<page> [verb=pause|resume|cancel]: the header's press, the collection's Pause / Resume, or the confirm's Remove), finished (n=<songs> [max=]: the indicator's 'Downloaded · n songs' note, held; with max= cleared after 4 s). wait replies ok:false when max passes first; start stages online/unmetered/plugged/idle but not the drive (a real drive below its floor blocks Storage: env free=200g total=500g)", "downloads do=step n=8")
            {
                Positional = ["do"],
                Args =
                [
                    Arg("do", ArgType.Enum, "what to do", "snapshot", string.Join("|", InspectSession.DownloadsVerbs)),
                    IntArg("idle", "with do=start: ms without a byte before a run is a stall (the engine's 60,000)", null, 100, 600_000),
                    IntArg("connect", "with do=start: ms allowed to connect (the engine's 15,000)", null, 100, 600_000),
                    Arg("flush", ArgType.String, "with do=start: a resume point every this many bytes (1m, 512k; the engine's 8m)"),
                    IntArg("files", "with do=add: how many fixture files (tone-<n>.wav)", "1", 1, 10_000),
                    Arg("bytes", ArgType.String, "with do=add: each file's length (8m, 512k, 1g)", "8m"),
                    Arg("group", ArgType.String, "with do=add: the group the files join; with do=verb: the group a group verb acts on; with do=standin: the collection the page stands in for (fixture:playlist:12)", "fixture"),
                    Arg("class", ArgType.Enum, "with do=add: the transfer class", "user", "interactive|prefetch|user|repair"),
                    IntArg("parts", "with do=add: sources with their own digest (a pack's parts)", "1", 1, 64),
                    Arg("fault", ArgType.String, "with do=add: the files' fault list, kind[@offset][xN][:arg] comma-separated (reset@4m, stall@2m, short@7m, long, 503x3, 429:5, 416, norange, etag@6m, html, badhashx2, badpart:2, expire:5, planfailx2, slow:256k, percon:1m, rtt:300, connectx5, diskfull@3m, sharingx2, corrupt, crashcommit; §13.4)"),
                    Arg("online", ArgType.Bool, "with do=env: the staged network is up"),
                    Arg("portal", ArgType.Bool, "with do=env: the network answers with its own sign-in page"),
                    Arg("metered", ArgType.Bool, "with do=env: the network is metered; with do=policy: downloads may use a metered network"),
                    Arg("battery", ArgType.Bool, "with do=env: on battery; with do=policy: downloads may run on battery"),
                    Arg("saver", ArgType.Bool, "with do=env: battery saver is on"),
                    Arg("playback", ArgType.Enum, "with do=env: what playback asks of the link", null, "idle|streaming|urgent"),
                    IntArg("minute", "with do=env: the local minute of the day (the schedule window's clock)", null, 0, 1_439),
                    Arg("free", ArgType.String, "with do=env: every volume's free bytes (200g; negative: the real drive again)"),
                    Arg("total", ArgType.String, "with do=env: every volume's size (500g)"),
                    Arg("window", ArgType.String, "with do=policy: the schedule window in minutes after midnight, start-end (60-420; 0-0: any time)"),
                    IntArg("cap", "with do=policy: the bandwidth cap in KiB per second (0: none)", null, 0, 10_000_000),
                    Arg("quota", ArgType.String, "with do=policy: the storage limit (50g; 0: none)"),
                    Arg("paused", ArgType.Bool, "with do=policy: pause all"),
                    Arg("verb", ArgType.Enum, "with do=verb: the public verb; with do=press: pause|resume (the collection) or cancel (Remove download)", null, "pause|resume|cancel|retry|boost|forget"),
                    Arg("id", ArgType.String, "with do=verb: the transfer (fixture:tone-1); with do=standin|header|press: the page (spotify:playlist:pl6)"),
                    Arg("gates", ArgType.List, "with do=verb verb=boost: the gates the boost lifts", null, "metered|battery|schedule|all"),
                    Arg("until", ArgType.Enum, "with do=wait: the condition, waited for on the wall clock", "idle", "idle|done|blocked|failed"),
                    IntArg("max", "with do=wait: the most ms to wait; with do=header: ms to watch first; with do=finished: clear the note after 4 s", "20000", 1, 600_000),
                    IntArg("n", "with do=step: ticks (a quarter second of figures each); with do=finished: the songs", "1", 1, 10_000),
                    IntArg("frames", "with do=step: frames run after each tick when mounted", "15", 0, 600),
                    Arg("to", ArgType.Path, "with do=move: the new folder of the fixture's root"),
                    Arg("mode", ArgType.Enum, "with do=move: move the files, or start empty and delete or keep the old folder", "move", "move|empty-delete|empty-keep"),
                ],
            },
            new(Verb.Offline, "offline", "The offline download manager on the fixture offline provider (offline-app-behaviour-implementation.md section 14, M1 and M4): snapshot answers the manager's JSON (offline.db's schema, the binding and its epoch, the counts, every collection, the entries with the provider's local verdict, the fixture's verdicts and drops); bind registers the fixture provider and binds it; unbind closes the binding (sign-out); mark saves a collection (on=false removes it) and waits for its membership; verdict sets the fixture's local answer for an item; drop makes the fixture drop an item's next transfers or commit answers; clock moves the manager's clock; wait polls the inventory until the collection (uri=, else every one) is Downloaded or Partial with nothing Queued or Acquiring, or with on=false until no asset is Retiring; lease holds (on=false releases) an inspector read lease on an item's asset; link stands a collection's entries in for a loaded list's rows (to=); stage stands a collection up as Ready without the transfer engine. Opens offline.db in the scratch profile when the transfer engine has not", "offline do=mark uri=fixture:playlist:12")
            {
                Positional = ["do", "by"],
                Args =
                [
                    Arg("do", ArgType.Enum, "what to do", "snapshot", string.Join("|", InspectSession.OfflineVerbs)),
                    Arg("provider", ArgType.String, "with do=bind: the offline provider", "fixture"),
                    Arg("account", ArgType.String, "with do=bind: the account the binding is for (opaque)", "fixture-user"),
                    Arg("uri", ArgType.String, "with do=mark: the collection (fixture:playlist:<n>, fixture:album:<n>, fixture:episode:<n>); with do=show: the fixture show", null, "", "collection"),
                    Arg("on", ArgType.Bool, "with do=mark: save (true) or remove (false); with do=wait: false waits for the cleanup; with do=lease: false releases", "true"),
                    Arg("quality", ArgType.Enum, "with do=mark: the quality asked for", "normal", "low|normal|high|veryhigh|lossless"),
                    Arg("item", ArgType.String, "with do=verdict, do=drop or do=lease: the item (5 is fixture:track:5; or a full key)"),
                    Arg("value", ArgType.Enum, "with do=verdict: the fixture's local answer for the item", null, string.Join("|", InspectSession.OfflineVerdicts)),
                    Arg("what", ArgType.Enum, "with do=drop: drop the item's next transfers (a transient fault at plan time) or its commit answers (the file is placed, the answer is lost)", "transfer", "transfer|commit"),
                    IntArg("n", "with do=drop: how many", "1", 1, 1_000),
                    Arg("by", ArgType.String, "with do=clock: a signed span (+24h, -90m, 30s, 2d) or reset"),
                    Arg("to", ArgType.String, "with do=link: the playlist or album whose rows the collection's entries stand in for (spotify:playlist:pl6)"),
                    Arg("repair", ArgType.String, "with do=stage: this item's asset is then marked Repair, so its row reads Failed (3 is fixture:track:3)"),
                    Arg("keep", ArgType.String, "with do=show: the show's new-episode policy: how many to keep (3), on or off"),
                    Arg("link", ArgType.String, "with do=show: the show page whose episodes the fixture show stands for (spotify:show:X)"),
                    IntArg("publish", "with do=show: publish this many new fixture episodes, then run a pass", "1", 1, 50),
                    Arg("played", ArgType.String, "with do=show: mark this episode played (on=false: unplayed)"),
                    Arg("check", ArgType.Bool, "with do=show: run one policy pass", "false"),
                    IntArg("wait", "the most ms to wait for the manager's work (the bind, the membership read, the publish; with do=wait, the condition: default 120000)", "10000", 100, 600_000),
                ],
            },
            new(Verb.Outbox, "outbox", "The offline-actions outbox on the fixture action provider, in memory (offline-app-behaviour-implementation.md 11.1, 7.6.1; runs V9, V10, V18): list prints the rows and the fixture's server; stage puts made-up pending, failed and uncertain rows in (nothing written); enqueue writes one action down as a user verb would, coalescing included (a create without target= gets a local uri); replay runs one delivery pass with the fixture answering outcome= (apply: truthfully; conflict: once per key) and ResolveAsync answering resolve= (truth: from its state by the 7.6.1 rules) - needs a mount; drop-response makes the fixture apply kinds= and drop the answer (once per key), so the run's rows become Uncertain; restart is a start's recovery (Sending becomes Uncertain); retry and discard are the Sync group's verbs on id=; reset leaves memory mode. Refused while offline.db is attached to the real outbox", "outbox do=stage pending=3 failed=1")
            {
                Positional = ["do"],
                Args = Join(
                [
                    Arg("do", ArgType.Enum, "what to do", "list", string.Join("|", InspectSession.OutboxVerbs)),
                    IntArg("pending", "with do=stage: pending rows", "3", 0, 5_000),
                    IntArg("failed", "with do=stage: failed rows (Invalid)", "0", 0, 5_000),
                    IntArg("uncertain", "with do=stage: uncertain rows (a lost answer)", "0", 0, 5_000),
                    Arg("target", ArgType.String, "with do=stage|enqueue: the set or playlist uri (stage: fixture:list:existing; a fixture:set:… target stages likes)"),
                    Arg("kind", ArgType.String, "with do=stage|enqueue: the ActionKind (ListAdd, LibraryAdd, ListCreate, ListRename, ListRemove, ListMove, ...)"),
                    Arg("subject", ArgType.String, "with do=enqueue: the item acted on (default fixture:track:20, 21, ...)"),
                    Arg("subjects", ArgType.String, "with do=stage: the songs the staged rows name, comma separated, row n the n-th (so the row marks show on real rows; past the list, fixture:track:11, 12, ...)"),
                    Arg("text", ArgType.String, "with do=enqueue: the new name or description (ListCreate, ListRename, ListDescribe)"),
                    Arg("seen", ArgType.String, "with do=enqueue: the text the user saw (rename resolution)"),
                    Arg("item", ArgType.String, "with do=enqueue: the item's identity (ListRemove, ListMove)"),
                    Arg("anchor", ArgType.String, "with do=enqueue: the neighbour's item identity an add or a move goes after"),
                    IntArg("to", "with do=enqueue kind=ListMove: the destination index", null, 0, 100_000),
                    IntArg("n", "with do=enqueue: how many actions (subjects numbered)", "1", 1, 5_000),
                    Arg("outcome", ArgType.Enum, "with do=replay: the fixture's answer to every action", "apply", string.Join("|", InspectSession.OutboxOutcomes)),
                    Arg("resolve", ArgType.Enum, "with do=replay: the fixture's answer to ResolveAsync", "truth", string.Join("|", InspectSession.OutboxResolves)),
                    IntArg("after", "with do=replay outcome=retry: the provider's retry delay in ms (0: the outbox's backoff)", "0", 0, 3_600_000),
                    Arg("kinds", ArgType.List, "with do=drop-response: the ActionKinds whose answer the fixture drops (none: clear)"),
                    IntArg("id", "with do=retry|discard: the row", null, 1, int.MaxValue),
                ], s_settleArgs),
            },
            new(Verb.Quit, "quit", "Unmount and end the server", "quit") { Aliases = ["exit"] },
        ];

        static readonly VerbSpec?[] s_byVerb = BuildByVerb();

        static VerbSpec?[] BuildByVerb()
        {
            var byVerb = new VerbSpec?[(int)Verb.Quit + 1];
            foreach (VerbSpec s in Specs) byVerb[(int)s.Verb] = s;
            return byVerb;
        }

        /// <summary>The spec of <paramref name="verb"/> (null for <see cref="Verb.None"/>).</summary>
        public static VerbSpec? SpecOf(Verb verb) => (uint)verb < (uint)s_byVerb.Length ? s_byVerb[(int)verb] : null;

        /// <summary>Every verb's name, in the order `help` lists them.</summary>
        public static readonly string[] VerbNames = Array.ConvertAll(Specs, static s => s.Name);

        public static Verb VerbOf(string word) => word.ToLowerInvariant() switch
        {
            "help" => Verb.Help, "status" or "ping" => Verb.Status, "mount" => Verb.Mount, "unmount" => Verb.Unmount,
            "goto" or "go" or "navigate" => Verb.GoTo, "resize" => Verb.Resize, "frames" => Verb.Frames, "settle" => Verb.Settle,
            "reset" => Verb.Reset, "click" => Verb.Click, "hover" => Verb.Hover, "key" => Verb.Key, "type" => Verb.Type,
            "transport" => Verb.Transport, "scroll" => Verb.Scroll, "play" => Verb.Play, "option" => Verb.Option, "theme" => Verb.Theme, "find" => Verb.Find,
            "dump" => Verb.Dump, "render" => Verb.Render, "tiers" => Verb.Tiers, "lint" => Verb.Lint, "crossing" => Verb.Crossing, "trace" => Verb.Trace, "state" => Verb.State, "dialog" => Verb.Dialog,
            "views" => Verb.Views, "skeleton" => Verb.Skeleton, "crossings" => Verb.Crossings, "setting" => Verb.Setting, "mix" => Verb.Mix, "dj" => Verb.Dj, "settings" => Verb.Settings, "hint" => Verb.Hint, "recent" => Verb.Recent, "drag" => Verb.Drag, "window" => Verb.Window,
            "home" => Verb.Home, "hold" => Verb.Hold, "focus" => Verb.Focus, "said" => Verb.Said,
            "perf" => Verb.Perf, "film" => Verb.Film, "pointer" => Verb.Pointer, "podcastpages" => Verb.PodcastPages, "nudge" => Verb.Nudge, "timecode" => Verb.Timecode, "drop" => Verb.Drop, "localscan" => Verb.LocalScan, "localindex" => Verb.LocalIndex, "decode" => Verb.Decode,
            "djtts" => Verb.DjTts,
            "quit" or "exit" => Verb.Quit,
            "mixstyles" => Verb.MixStyles, "lesson" => Verb.Lesson, "usage" => Verb.Usage, "downloads" => Verb.Downloads, "offline" => Verb.Offline, "outbox" => Verb.Outbox,
            "friends" => Verb.Friends,
            _ => Verb.None,
        };

        /// <summary>The names a verb's bare (positional) words fill, in order: `goto home` is `goto route=home`.</summary>
        public static ReadOnlySpan<string> PositionalNames(Verb verb) => SpecOf(verb)?.Positional ?? default(ReadOnlySpan<string>);

        // ── the strict-arg check ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Every arg of <paramref name="cmd"/> must be one its verb declares (exact case), hold a value of its type (and
        /// range), stand beside the arg it <see cref="ArgSpec.Requires"/> (given, and when a number, above 0: `trace=0` traces
        /// nothing) and not beside the one it <see cref="ArgSpec.Excludes"/>. An alias is rewritten to its canonical name, and a
        /// value to its canonical form (an enum word to its declared spelling, a bool word to a bool, a list to a JSON array of
        /// strings). False with the reason otherwise: "unknown arg 'rule' for lint (did you mean 'rules'?)", "bad value 'middle'
        /// for button (left|right)", "'keys' applies only beside trace=N with N > 0", "'x' and 'key' do not go together".</summary>
        public static bool Validate(in Command cmd, out string error)
        {
            error = "";
            if (SpecOf(cmd.Verb) is not { } spec) return true;
            Args args = cmd.Args;
            List<(string From, string To)>? renames = null;
            foreach (string name in args.Names)
            {
                if (ArgNamed(spec, name) is { } declared)
                {
                    if (declared.Name != name) (renames ??= []).Add((name, declared.Name));
                    continue;
                }
                error = "unknown arg '" + name + "' for " + spec.Name + (spec.Args.Length == 0
                    ? " (" + spec.Name + " takes no args)"
                    : Suggest(spec, name) is { } near ? " (did you mean '" + near + "'?)" : " (try help verb=" + spec.Name + ")");
                return false;
            }
            if (renames is not null)
                foreach (var (from, to) in renames)
                {
                    if (args.Contains(to)) { error = "'" + from + "' and '" + to + "' are the same arg of " + spec.Name; return false; }
                    if (args.Remove(from, out Value v)) args.Set(to, v);
                }
            foreach (ArgSpec arg in spec.Args)
            {
                if (!args.TryGet(arg.Name, out Value value)) continue;   // absent (or JSON null: absent too)
                if (arg.Requires is { } need && !Engaged(spec, args, need))
                {
                    error = "'" + arg.Name + "' applies only beside " + need + (args.Has(need) ? "=N with N > 0" : "=") + " (" + spec.Name + " ignores it otherwise)";
                    return false;
                }
                if (arg.Excludes is { } other && args.Has(other))
                {
                    error = "'" + arg.Name + "' and '" + other + "' do not go together (" + spec.Name + " takes one or the other)";
                    return false;
                }
                if (!TryCanonical(arg, args, value, out error)) return false;
            }
            return true;
        }

        /// <summary>The arg a Requires names is in effect: given, and (an int or a number) above 0 (`trace=0` traces nothing), or (a bool) true.</summary>
        static bool Engaged(VerbSpec spec, Args args, string name)
        {
            if (!args.TryGet(name, out Value v)) return false;
            return ArgNamed(spec, name)?.Type switch
            {
                ArgType.Int or ArgType.Float => args.TryNum(name, out double n) && n > 0,
                ArgType.Bool => BoolOf(v) is true,
                _ => true,
            };
        }

        /// <summary>A bool a value spells: true/false, on/off, yes/no, 1/0 (any case), or null.</summary>
        static bool? BoolOf(Value value) => value.Kind switch
        {
            ValueKind.Bool => value.Bool,
            ValueKind.Number => value.Num == 1 ? true : value.Num == 0 ? false : null,
            ValueKind.String => value.Str.ToLowerInvariant() switch
            {
                "true" or "on" or "yes" or "1" => true,
                "false" or "off" or "no" or "0" => false,
                _ => null,
            },
            _ => null,
        };

        /// <summary>Check one present value against its row and write it back canonical. False with "bad value ..." otherwise.</summary>
        static bool TryCanonical(ArgSpec arg, Args args, Value value, out string error)
        {
            error = "";
            switch (arg.Type)
            {
                case ArgType.Int:
                    if (args.TryNum(arg.Name, out double n) && n == Math.Floor(n) && Math.Abs(n) <= int.MaxValue) return InRange(arg, value, n, out error);
                    error = BadValue(arg, value, "a whole number" + RangeText(arg));
                    return false;
                case ArgType.Float:
                    if (args.TryNum(arg.Name, out double f)) return InRange(arg, value, f, out error);
                    error = BadValue(arg, value, "a number" + RangeText(arg));
                    return false;
                case ArgType.Bool:
                    {
                        if (BoolOf(value) is not { } flag) { error = BadValue(arg, value, "true or false"); return false; }
                        args.Set(arg.Name, new Value(ValueKind.Bool, Bool: flag));
                        return true;
                    }
                case ArgType.Enum:
                    {
                        if (arg.Choices.Length == 0) return true;
                        // An enum with a yes and a no among its choices (setup's true|false|signin, gallery's on|off) takes a bool's spellings for them too.
                        string? choice = value.Kind == ValueKind.Json ? null : ChoiceOf(arg, value.ToString());
                        if (choice is null && BoolOf(value) is { } yes) choice = ChoiceOf(arg, yes ? "true" : "false") ?? ChoiceOf(arg, yes ? "on" : "off");
                        if (choice is not null)
                        {
                            args.Set(arg.Name, new Value(ValueKind.String, choice));
                            return true;
                        }
                        error = BadValue(arg, value, string.Join("|", arg.Choices));
                        return false;
                    }
                case ArgType.List:
                    {
                        if (value.Kind == ValueKind.Json && !value.Str.AsSpan().TrimStart().StartsWith("[", StringComparison.Ordinal))
                        {
                            error = BadValue(arg, value, "a list: a,b or [a,\"b c\"]");
                            return false;
                        }
                        List<string> items = args.List(arg.Name);
                        if (arg.Choices.Length > 0)
                        {
                            if (items.Count == 0) { error = "'" + arg.Name + "' names nothing (" + string.Join("|", arg.Choices) + ")"; return false; }
                            for (int i = 0; i < items.Count; i++)
                            {
                                if (ChoiceOf(arg, items[i]) is not { } choice)
                                {
                                    error = "bad value '" + items[i] + "' in " + arg.Name + " (" + string.Join("|", arg.Choices) + ")";
                                    return false;
                                }
                                items[i] = choice;
                            }
                        }
                        // One shape for every reader: a JSON array of strings (a bracketed number or true/false is its text, so `[2024,Play]` keeps 2024).
                        if (value.Kind == ValueKind.Json || arg.Choices.Length > 0) args.Set(arg.Name, new Value(ValueKind.Json, JsonList(items)));
                        return true;
                    }
                case ArgType.String or ArgType.Key or ArgType.Path:
                    if (value.Kind != ValueKind.Json) return true;
                    error = BadValue(arg, value, "a single value, not a list or an object");
                    return false;
            }
            return true;   // Size: the verb parses WxH, {w,h} or [w,h] itself
        }

        static string BadValue(ArgSpec arg, Value value, string want) => "bad value '" + value + "' for " + arg.Name + " (" + want + ")";

        /// <summary>True when <paramref name="n"/> lies in the row's range; else false with "bad value '-5' for n (a whole number, 0..100000)".</summary>
        static bool InRange(ArgSpec arg, Value value, double n, out string error)
        {
            error = "";
            if ((arg.Min is not { } min || n >= min) && (arg.Max is not { } max || n <= max)) return true;
            error = BadValue(arg, value, (arg.Type == ArgType.Int ? "a whole number" : "a number") + RangeText(arg));
            return false;
        }

        /// <summary>", 0..100000", ", 0 or more", ", at most 64", or nothing for a row with no range.</summary>
        static string RangeText(ArgSpec arg) => (arg.Min, arg.Max) switch
        {
            ({ } min, { } max) => ", " + min.ToString(CultureInfo.InvariantCulture) + ".." + max.ToString(CultureInfo.InvariantCulture),
            ({ } min, null) => ", " + min.ToString(CultureInfo.InvariantCulture) + " or more",
            (null, { } max) => ", at most " + max.ToString(CultureInfo.InvariantCulture),
            _ => "",
        };

        /// <summary>The declared choice <paramref name="word"/> names (any case), or null.</summary>
        static string? ChoiceOf(ArgSpec arg, string word)
        {
            foreach (string c in arg.Choices)
                if (string.Equals(c, word, StringComparison.OrdinalIgnoreCase)) return c;
            return null;
        }

        /// <summary><paramref name="items"/> as a JSON array of strings.</summary>
        static string JsonList(IEnumerable<string> items)
        {
            var buffer = new ArrayBufferWriter<byte>(64);
            using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartArray();
                foreach (string item in items) w.WriteStringValue(item);
                w.WriteEndArray();
            }
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        /// <summary>The row <paramref name="name"/> names on <paramref name="spec"/> (its name or an alias, exact case), or null.</summary>
        static ArgSpec? ArgNamed(VerbSpec spec, string name)
        {
            foreach (ArgSpec a in spec.Args)
            {
                if (string.Equals(a.Name, name, StringComparison.Ordinal)) return a;
                foreach (string alias in a.Aliases)
                    if (string.Equals(alias, name, StringComparison.Ordinal)) return a;
            }
            return null;
        }

        /// <summary>The declared arg <paramref name="name"/> was probably meant as: the same letters in another case, else the
        /// nearest name within an edit distance of 2 (1 for names under 5 letters); null when nothing is close.</summary>
        static string? Suggest(VerbSpec spec, string name)
        {
            foreach (ArgSpec a in spec.Args)
                if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) return a.Name;
            string? best = null;
            int bestDistance = name.Length < 5 ? 1 : 2;
            foreach (ArgSpec a in spec.Args)
            {
                int d = EditDistance(name.ToLowerInvariant(), a.Name.ToLowerInvariant());
                if (d < bestDistance || (d == bestDistance && best is null)) { best = a.Name; bestDistance = d; }
            }
            return best;
        }

        /// <summary>Levenshtein distance (inserts, deletes and substitutions cost 1).</summary>
        public static int EditDistance(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) row[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }
            return row[b.Length];
        }

        // ── help ────────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The spec a `help verb=` word names (a verb or an alias, any case), or null.</summary>
        public static VerbSpec? SpecNamed(string word) => SpecOf(VerbOf(word));

        /// <summary>`help`: `verbs` (the names, as the ready line lists them), `doc`, one-line `summaries` by name and how to ask for more.</summary>
        public static void WriteHelpIndex(Utf8JsonWriter w)
        {
            w.WriteStartArray("verbs");
            foreach (string v in VerbNames) w.WriteStringValue(v);
            w.WriteEndArray();
            w.WriteString("doc", "docs/guide/agent-inspect.md");
            w.WriteStartObject("summaries");
            foreach (VerbSpec s in Specs) w.WriteString(s.Name, s.Summary);
            w.WriteEndObject();
            w.WriteString("more", "help verb=<name>: its args, defaults, choices and an example; help schema=json: the whole table");
        }

        /// <summary>`help verb=<name>`: the verb's whole row into the open object.</summary>
        public static void WriteVerb(Utf8JsonWriter w, VerbSpec s)
        {
            w.WriteString("verb", s.Name);
            if (s.Aliases.Length > 0) WriteStrings(w, "aliases", s.Aliases);
            w.WriteString("summary", s.Summary);
            w.WriteString("example", s.Example);
            WriteStrings(w, "positional", s.Positional);
            w.WriteBoolean("needsMount", s.NeedsMount);
            if (s.MountUnless is { } unless) w.WriteString("needsMountUnless", unless);
            w.WriteBoolean("acts", s.Acts);
            w.WriteStartArray("args");
            foreach (ArgSpec a in s.Args)
            {
                w.WriteStartObject();
                w.WriteString("name", a.Name);
                w.WriteString("type", TypeName(a.Type));
                if (a.Default is { } d) w.WriteString("default", d);
                if (a.Choices.Length > 0) WriteStrings(w, "choices", a.Choices);
                if (a.Aliases.Length > 0) WriteStrings(w, "aliases", a.Aliases);
                if (a.Requires is { } need) w.WriteString("requires", need);
                if (a.Excludes is { } other) w.WriteString("excludes", other);
                if (a.Min is { } min) w.WriteNumber("min", min);
                if (a.Max is { } max) w.WriteNumber("max", max);
                w.WriteString("doc", a.Doc);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        /// <summary>`help schema=json`: `schema {version, grammar, verbs:[every verb's row]}`.</summary>
        public static void WriteSchema(Utf8JsonWriter w)
        {
            w.WriteStartObject("schema");
            w.WriteNumber("version", 1);
            w.WriteString("grammar", "one command per line: {\"cmd\",\"args\",\"id\"} or `verb k=v k=\"a b\" k=[a,\"b c\"] bare`; bare words fill the `positional` names not given by name, in order; arg names are case-sensitive, and an undeclared name, a name given twice, a value not of the arg's type, choices or `min`..`max` range, an arg given without the one it `requires` (a number: above 0) or beside the one it `excludes` is refused");
            w.WriteStartArray("verbs");
            foreach (VerbSpec s in Specs)
            {
                w.WriteStartObject();
                WriteVerb(w, s);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        static void WriteStrings(Utf8JsonWriter w, string name, string[] values)
        {
            w.WriteStartArray(name);
            foreach (string v in values) w.WriteStringValue(v);
            w.WriteEndArray();
        }

        static string TypeName(ArgType t) => t switch
        {
            ArgType.Int => "int", ArgType.Float => "number", ArgType.Bool => "bool", ArgType.Size => "size", ArgType.Key => "key",
            ArgType.Path => "path", ArgType.Enum => "enum", ArgType.List => "list", _ => "string",
        };

        // ── values and args ─────────────────────────────────────────────────────────────────────────────────────────

        public enum ValueKind : byte { Null, String, Number, Bool, Json }

        /// <summary>One argument value. <see cref="ValueKind.Json"/> keeps a nested object or array as its raw text.</summary>
        public readonly record struct Value(ValueKind Kind, string Str = "", double Num = 0, bool Bool = false)
        {
            public override string ToString() => Kind switch
            {
                ValueKind.String or ValueKind.Json => Str,
                ValueKind.Number => Num.ToString(CultureInfo.InvariantCulture),
                ValueKind.Bool => Bool ? "true" : "false",
                _ => "null",
            };

            /// <summary>A text-line word: a number, true/false, null, or a string.</summary>
            public static Value FromWord(string word)
            {
                if (word == "true") return new Value(ValueKind.Bool, Bool: true);
                if (word == "false") return new Value(ValueKind.Bool, Bool: false);
                if (word == "null") return new Value(ValueKind.Null);
                if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
                    return new Value(ValueKind.Number, Num: d);
                return new Value(ValueKind.String, word);
            }
        }

        /// <summary>A command's named arguments (case-sensitive names).</summary>
        public sealed class Args
        {
            readonly Dictionary<string, Value> _values = new(StringComparer.Ordinal);

            public static readonly Args Empty = new();

            public int Count => _values.Count;
            public IEnumerable<string> Names => _values.Keys;

            public void Set(string name, Value value) => _values[name] = value;
            public bool Remove(string name, out Value value) => _values.Remove(name, out value);
            /// <summary>Given at all, even as JSON null (<see cref="Has"/> reads null as absent).</summary>
            public bool Contains(string name) => _values.ContainsKey(name);
            public bool Has(string name) => _values.TryGetValue(name, out Value v) && v.Kind != ValueKind.Null;
            public bool TryGet(string name, out Value value) => _values.TryGetValue(name, out value) && value.Kind != ValueKind.Null;

            public string Str(string name, string fallback = "")
                => TryGet(name, out Value v) ? v.ToString() : fallback;

            public bool TryNum(string name, out double number)
            {
                number = 0;
                if (!TryGet(name, out Value v)) return false;
                if (v.Kind == ValueKind.Number) { number = v.Num; return true; }
                return v.Kind == ValueKind.String
                    && double.TryParse(v.Str, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
            }

            public float Float(string name, float fallback) => TryNum(name, out double d) ? (float)d : fallback;
            public int Int(string name, int fallback) => TryNum(name, out double d) ? (int)Math.Round(d) : fallback;

            /// <summary>A list arg as strings: a JSON array (`[3,3,-6]`, `["a","b c"]`; numbers in their invariant text) or a
            /// comma-separated word (`3,3,-6`). Empty when absent.</summary>
            public List<string> List(string name)
            {
                var list = new List<string>();
                if (!TryGet(name, out Value v)) return list;
                if (v.Kind == ValueKind.Json)
                {
                    try
                    {
                        using JsonDocument doc = JsonDocument.Parse(v.Str);
                        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
                        foreach (JsonElement e in doc.RootElement.EnumerateArray())
                        {
                            if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s) list.Add(s);
                            else if (e.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) list.Add(e.GetRawText());
                        }
                    }
                    catch (JsonException) { }
                    return list;
                }
                foreach (string part in v.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) list.Add(part);
                return list;
            }

            public bool Bool(string name, bool fallback)
            {
                if (!TryGet(name, out Value v)) return fallback;
                return v.Kind switch
                {
                    ValueKind.Bool => v.Bool,
                    ValueKind.Number => v.Num != 0,
                    ValueKind.String => v.Str is "true" or "on" or "yes" or "1" || (v.Str is not ("false" or "off" or "no" or "0") && fallback),
                    _ => fallback,
                };
            }
        }

        /// <summary>One parsed line. <see cref="Name"/> is the verb as written (echoed on the reply).</summary>
        public readonly record struct Command(Verb Verb, string Name, Args Args, int Id = -1)
        {
            public bool IsNone => Verb == Verb.None;
        }

        // ── the grammar ─────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Parse one line. Never throws. Blank and `#` lines are (true, Verb.None). A failed JSON line still carries
        /// its id, so the reply can name it.</summary>
        public static bool TryParse(ReadOnlySpan<char> line, out Command cmd, out string error)
        {
            cmd = new Command(Verb.None, "", Args.Empty);
            error = "";
            line = line.Trim();
            if (!line.IsEmpty && line[0] == '﻿') line = line[1..].TrimStart();
            if (line.IsEmpty || line[0] == '#') return true;
            return line[0] is '{' or '[' ? TryParseJson(line, out cmd, out error) : TryParseText(line, out cmd, out error);
        }

        static bool TryParseJson(ReadOnlySpan<char> line, out Command cmd, out string error)
        {
            cmd = new Command(Verb.None, "", Args.Empty);
            error = "";
            try
            {
                using var doc = JsonDocument.Parse(line.ToString());
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { error = "a JSON command is an object"; return false; }
                int id = -1;
                if (root.TryGetProperty("id", out JsonElement idElement) && idElement.ValueKind == JsonValueKind.Number
                    && idElement.TryGetInt32(out int parsedId)) id = parsedId;
                cmd = new Command(Verb.None, "", Args.Empty, id);
                if (!root.TryGetProperty("cmd", out JsonElement verbElement) || verbElement.ValueKind != JsonValueKind.String)
                { error = "a JSON command needs a \"cmd\" string"; return false; }
                string name = verbElement.GetString() ?? "";
                Verb verb = VerbOf(name);
                cmd = new Command(Verb.None, name, Args.Empty, id);
                if (verb == Verb.None) { error = "unknown command '" + name + "' (try help)"; return false; }

                var args = new Args();
                foreach (JsonProperty p in root.EnumerateObject())
                {
                    if (p.NameEquals("cmd") || p.NameEquals("id")) continue;
                    if (p.NameEquals("args"))
                    {
                        if (p.Value.ValueKind == JsonValueKind.Object)
                        {
                            foreach (JsonProperty a in p.Value.EnumerateObject())
                                if (!TryPut(args, a.Name, ValueOf(a.Value), out error)) return false;
                            continue;
                        }
                        if (p.Value.ValueKind == JsonValueKind.Array)
                        {
                            ReadOnlySpan<string> names = PositionalNames(verb);
                            int i = 0;
                            foreach (JsonElement a in p.Value.EnumerateArray())
                            {
                                if (i >= names.Length) { error = "too many positional args for '" + name + "'"; return false; }
                                if (!TryPut(args, names[i++], ValueOf(a), out error)) return false;
                            }
                            continue;
                        }
                        if (p.Value.ValueKind == JsonValueKind.Null) continue;
                        error = "\"args\" must be an object or an array";
                        return false;
                    }
                    if (!TryPut(args, p.Name, ValueOf(p.Value), out error)) return false;
                }
                cmd = new Command(verb, name, args, id);
                return true;
            }
            catch (JsonException ex) { error = "bad JSON: " + ex.Message; return false; }
        }

        static Value ValueOf(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.String => new Value(ValueKind.String, e.GetString() ?? ""),
            JsonValueKind.Number => new Value(ValueKind.Number, Num: e.GetDouble()),
            JsonValueKind.True => new Value(ValueKind.Bool, Bool: true),
            JsonValueKind.False => new Value(ValueKind.Bool, Bool: false),
            JsonValueKind.Object or JsonValueKind.Array => new Value(ValueKind.Json, e.GetRawText()),
            _ => new Value(ValueKind.Null),
        };

        /// <summary>`verb a=1 b=two k="a b" l=[x,"y z",3] bare words`: named `k=v` pairs, and bare words filling the verb's
        /// positional names that no `k=v` has filled yet, in order. A name given twice is refused. A value in double quotes keeps
        /// its blanks and is always a string (`\"` and `\\` escape; any other backslash stays, so Windows paths need nothing); a
        /// quoted value of a list arg is a one-item list, commas and all. A value in brackets is a list, kept as a JSON array
        /// exactly as the JSON form would carry it (unquoted numbers, true and false as JSON literals, everything else a string).
        /// The `type` verb takes the whole rest of the line as its text (spaces kept) unless it starts with a quote or `text=`.</summary>
        static bool TryParseText(ReadOnlySpan<char> line, out Command cmd, out string error)
        {
            cmd = new Command(Verb.None, "", Args.Empty);
            error = "";
            int sp = line.IndexOfAny(' ', '\t');
            string name = (sp < 0 ? line : line[..sp]).ToString();
            Verb verb = VerbOf(name);
            cmd = new Command(Verb.None, name, Args.Empty);   // a failure below still names its verb on the reply
            if (verb == Verb.None) { error = "unknown command '" + name + "' (try help)"; return false; }
            ReadOnlySpan<char> rest = sp < 0 ? default : line[(sp + 1)..].Trim();
            var args = new Args();
            if (verb == Verb.Type && !rest.IsEmpty && rest[0] != '"' && !rest.StartsWith("text=", StringComparison.Ordinal)
                && !rest.StartsWith("key=", StringComparison.Ordinal))
            {
                args.Set("text", new Value(ValueKind.String, rest.ToString()));
                cmd = new Command(verb, name, args);
                return true;
            }
            VerbSpec? spec = SpecOf(verb);
            ReadOnlySpan<string> names = PositionalNames(verb);
            int positional = 0, i = 0;
            while (true)
            {
                while (i < rest.Length && IsBlank(rest[i])) i++;
                if (i >= rest.Length) break;
                int start = i, j = i;
                while (j < rest.Length && !IsBlank(rest[j]) && rest[j] is not ('=' or '"' or '[')) j++;
                string? argName = j > i && j < rest.Length && rest[j] == '=' ? rest[i..j].ToString() : null;
                if (argName is not null) i = j + 1;
                bool quoted = i < rest.Length && rest[i] == '"';
                if (!TryValue(rest, ref i, out Value value, out error)) { error += " in '" + rest[start..].ToString() + "'"; return false; }
                if (i < rest.Length && !IsBlank(rest[i])) { error = "'" + rest[start..].ToString() + "': a quoted value or a list ends at a blank"; return false; }
                if (argName is null)
                {
                    while (positional < names.Length && args.Contains(names[positional])) positional++;   // `scroll key=x 10`: 10 is dy
                    if (positional >= names.Length) { error = "unexpected '" + rest[start..i].ToString() + "' after " + name; return false; }
                    argName = names[positional++];
                }
                if (quoted && spec is not null && ArgNamed(spec, argName) is { Type: ArgType.List })
                    value = new Value(ValueKind.Json, JsonList([value.Str]));   // `allowDuplicate="Hello, world"` is one label, not two
                if (!TryPut(args, argName, value, out error)) return false;
            }
            cmd = new Command(verb, name, args);
            return true;
        }

        /// <summary><paramref name="value"/> as a text command writes it: bare when it can be (`chip:Pop`), else in double quotes with
        /// `"` and `\` escaped (`"chip:Hip Hop"`), so a hint's command runs as printed.</summary>
        public static string Quote(string value)
        {
            if (value.Length > 0 && value.AsSpan().IndexOfAny(" \t\"[]=,\\") < 0) return value;
            return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        }

        /// <summary>Add one arg; refuses a name the line already gave ("'rules' given twice": which one was meant is not ours to guess).</summary>
        static bool TryPut(Args args, string name, Value value, out string error)
        {
            error = "";
            if (args.Contains(name)) { error = "'" + name + "' given twice"; return false; }
            args.Set(name, value);
            return true;
        }

        static bool IsBlank(char c) => c is ' ' or '\t';

        /// <summary>One value at <paramref name="i"/>: a quoted string, a bracketed list, or a bare word up to the next blank.</summary>
        static bool TryValue(ReadOnlySpan<char> s, ref int i, out Value value, out string error)
        {
            error = "";
            value = default;
            if (i < s.Length && s[i] == '"')
            {
                if (!TryQuoted(s, ref i, out string text, out error)) return false;
                value = new Value(ValueKind.String, text);
                return true;
            }
            if (i < s.Length && s[i] == '[') return TryList(s, ref i, out value, out error);
            int start = i;
            while (i < s.Length && !IsBlank(s[i])) i++;
            value = Value.FromWord(s[start..i].ToString());
            return true;
        }

        /// <summary>`"..."` at <paramref name="i"/> (on the opening quote); <paramref name="i"/> ends past the closing one.</summary>
        static bool TryQuoted(ReadOnlySpan<char> s, ref int i, out string text, out string error)
        {
            error = "";
            var sb = new StringBuilder();
            for (int k = i + 1; k < s.Length; k++)
            {
                char c = s[k];
                if (c == '\\' && k + 1 < s.Length && s[k + 1] is '"' or '\\') { sb.Append(s[++k]); continue; }
                if (c == '"') { i = k + 1; text = sb.ToString(); return true; }
                sb.Append(c);
            }
            text = "";
            error = "unterminated quote";
            return false;
        }

        /// <summary>`[a, "b c", 3]` at <paramref name="i"/> (on the bracket), as a JSON array value; <paramref name="i"/> ends past `]`.</summary>
        static bool TryList(ReadOnlySpan<char> s, ref int i, out Value value, out string error)
        {
            error = "";
            value = default;
            var buffer = new ArrayBufferWriter<byte>(64);
            using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartArray();
                int k = i + 1;
                while (true)
                {
                    while (k < s.Length && IsBlank(s[k])) k++;
                    if (k >= s.Length) { error = "unterminated list (no ])"; return false; }
                    if (s[k] == ']') { k++; break; }
                    if (s[k] == ',') { k++; continue; }
                    if (s[k] == '[') { error = "a list holds words, not lists"; return false; }
                    if (s[k] == '"')
                    {
                        if (!TryQuoted(s, ref k, out string text, out error)) return false;
                        w.WriteStringValue(text);
                        continue;
                    }
                    int start = k;
                    while (k < s.Length && s[k] is not (',' or ']') && !IsBlank(s[k])) k++;
                    string word = s[start..k].ToString();
                    if (word is "true" or "false") w.WriteBooleanValue(word == "true");
                    else if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)) w.WriteNumberValue(d);
                    else w.WriteStringValue(word);
                }
                w.WriteEndArray();
                i = k;
            }
            value = new Value(ValueKind.Json, Encoding.UTF8.GetString(buffer.WrittenSpan));
            return true;
        }

        // ── key names ───────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>`enter`, `esc`, `tab`, `space`, `backspace`, `delete`, `left|up|right|down`, `home`, `end`, `pageup`,
        /// `pagedown`, `f1`..`f12`, `a`..`z`, `0`..`9`, or a decimal virtual-key code; with `ctrl+`, `shift+`, `alt+`, `win+`
        /// prefixes (`ctrl+shift+f`).</summary>
        public static bool TryKey(string spec, out int vk, out KeyModifiers mods)
        {
            vk = 0; mods = KeyModifiers.None;
            if (string.IsNullOrWhiteSpace(spec)) return false;
            string[] parts = spec.Trim().ToLowerInvariant().Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i])
                {
                    case "ctrl" or "control": mods |= KeyModifiers.Ctrl; break;
                    case "shift": mods |= KeyModifiers.Shift; break;
                    case "alt": mods |= KeyModifiers.Alt; break;
                    case "win" or "meta": mods |= KeyModifiers.Win; break;
                    default: return false;
                }
            }
            string k = parts[^1];
            vk = k switch
            {
                "enter" or "return" => 0x0D, "esc" or "escape" => 0x1B, "tab" => 0x09, "space" => 0x20, "backspace" => 0x08,
                "delete" or "del" => 0x2E, "insert" => 0x2D, "left" => 0x25, "up" => 0x26, "right" => 0x27, "down" => 0x28,
                "home" => 0x24, "end" => 0x23, "pageup" or "pgup" => 0x21, "pagedown" or "pgdn" => 0x22, "apps" or "menu" => 0x5D,
                _ => 0,
            };
            if (vk != 0) return true;
            if (k.Length == 1 && char.IsAsciiLetterLower(k[0])) { vk = 'A' + (k[0] - 'a'); return true; }
            if (k.Length == 1 && char.IsAsciiDigit(k[0])) { vk = k[0]; return true; }
            if (k.Length is 2 or 3 && k[0] == 'f' && int.TryParse(k.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int f) && f is >= 1 and <= 12)
            { vk = 0x70 + f - 1; return true; }
            if (int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out int code) && code is > 0 and < 256) { vk = code; return true; }
            return false;
        }

        // ── the reply writer ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The JSON-lines writer: one reusable Utf8JsonWriter per thread, no DOM, no reflection (the headless
        /// `JsonLine` pattern).</summary>
        public static class Reply
        {
            static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            [ThreadStatic] static ArrayBufferWriter<byte>? t_buffer;
            [ThreadStatic] static Utf8JsonWriter? t_writer;

            static Utf8JsonWriter Begin()
            {
                ArrayBufferWriter<byte> buffer = t_buffer ??= new ArrayBufferWriter<byte>(4096);
                buffer.ResetWrittenCount();
                Utf8JsonWriter w = t_writer ??= new Utf8JsonWriter(buffer, WriterOptions);
                w.Reset(buffer);
                w.WriteStartObject();
                return w;
            }

            static string End(Utf8JsonWriter w)
            {
                w.WriteEndObject();
                w.Flush();
                return Encoding.UTF8.GetString(t_buffer!.WrittenSpan);
            }

            /// <summary>A success: `{"id","ok":true,"cmd",...body}`.</summary>
            public static string Ok(int id, string cmd, Action<Utf8JsonWriter>? body = null)
            {
                var w = Begin();
                w.WriteNumber("id", id);
                w.WriteBoolean("ok", true);
                w.WriteString("cmd", cmd ?? "");
                body?.Invoke(w);
                return End(w);
            }

            /// <summary>A failure: `{"id","ok":false,"cmd","error",...body}`.</summary>
            public static string Fail(int id, string cmd, string error, Action<Utf8JsonWriter>? body = null)
            {
                var w = Begin();
                w.WriteNumber("id", id);
                w.WriteBoolean("ok", false);
                w.WriteString("cmd", cmd ?? "");
                w.WriteString("error", error ?? "");
                body?.Invoke(w);
                return End(w);
            }

            /// <summary>An unsolicited event line: `{"kind",...body}` (`ready`, `bye`, `fault`).</summary>
            public static string Event(string kind, Action<Utf8JsonWriter>? body = null)
            {
                var w = Begin();
                w.WriteString("kind", kind);
                body?.Invoke(w);
                return End(w);
            }

            /// <summary>A finite number rounded to 0.01 (NaN and infinities write 0: JSON has neither).</summary>
            public static void Num(Utf8JsonWriter w, string name, float v)
                => w.WriteNumber(name, float.IsFinite(v) ? Math.Round(v, 2) : 0d);

            /// <summary>`{"x","y","w","h"}`.</summary>
            public static void Rect(Utf8JsonWriter w, string name, in RectF r)
            {
                w.WriteStartObject(name);
                Num(w, "x", r.X);
                Num(w, "y", r.Y);
                Num(w, "w", r.W);
                Num(w, "h", r.H);
                w.WriteEndObject();
            }

            /// <summary>`#RRGGBBAA` (sRGB bytes).</summary>
            public static string Hex(in ColorF c)
            {
                static int B(float v) => Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
                return string.Create(CultureInfo.InvariantCulture, $"#{B(c.R):X2}{B(c.G):X2}{B(c.B):X2}{B(c.A):X2}");
            }
        }
    }
}
