// ── Shell/Stage.Host.cs ────────────────────────────────────────────────────────────────────────────────────────────
// Stage.Diagnostics — the structured log events (stage.enter/exit/picture/panel, viz.lease, viz.analysis, viz.pick) and the snapshot
// the Diagnostics page's "Fullscreen & visualizer" card reads
//
// Role: SHELL
// Owner: K

using FluentGpu.Signals;

namespace Wavee;

public static partial class Stage
{
    /// <summary>The Rail.NpvDiagnostics shape (Rail.cs:313-338): `Note…` writers that log and bump one version signal.</summary>
    public static class Diagnostics
    {
        public const string Category = "stage";
        public static readonly Signal<int> Version = new(0);
        public static bool IsOpen { get; private set; }
        public static PictureKind LastPicture { get; private set; }
        public static PaneKind LastPane { get; private set; }
        public static Visualizer.Tier LastTier { get; private set; }
        public static Visualizer.Source LastSource { get; private set; }
        public static Visualizer.Kind LastKind { get; private set; }
        public static long EnteredAtMs { get; private set; }

        static void Bump() => Version.Value = Version.Peek() + 1;

        public static void NoteEnter(string cause)
        {
            IsOpen = true; EnteredAtMs = FrameTime.NowMs;
            Log.Event(WaveeLogLevel.Info, Category, "stage.enter", "fullscreen stage opened via " + cause,
                fields: [WaveeLogField.Of("cause", cause), WaveeLogField.Of("picture", LastPicture.ToString()), WaveeLogField.Of("kind", LastKind.ToString())]);
            Bump();
        }

        public static void NoteExit(string cause)
        {
            IsOpen = false;
            long dwellMs = EnteredAtMs == 0 ? 0 : FrameTime.NowMs - EnteredAtMs;
            Log.Event(WaveeLogLevel.Info, Category, "stage.exit", "fullscreen stage closed via " + cause, elapsedMs: dwellMs,
                fields: [WaveeLogField.Of("cause", cause), WaveeLogField.Of("picture", LastPicture.ToString())]);
            Bump();
        }

        /// <summary>The DRAWN picture changed (a pick, a word, a song without a video, a Canvas or a photo).</summary>
        public static void NotePicture(PictureKind picture)
        {
            if (LastPicture == picture) return;
            LastPicture = picture;
            Log.Event(WaveeLogLevel.Debug, Category, "stage.picture", "stage picture " + picture, fields: [WaveeLogField.Of("picture", picture.ToString())]);
            Bump();
        }

        /// <summary>The DRAWN panel changed (a word, the list of pictures, a song without lyrics).</summary>
        public static void NotePane(PaneKind pane)
        {
            if (LastPane == pane) return;
            LastPane = pane;
            Log.Event(WaveeLogLevel.Debug, Category, "stage.panel", "stage panel " + pane, fields: [WaveeLogField.Of("panel", pane.ToString())]);
            Bump();
        }

        public static void NotePick(Visualizer.Kind kind)
        {
            LastKind = kind;
            Log.Event(WaveeLogLevel.Info, Category, "viz.pick", "visualizer " + kind, fields: [WaveeLogField.Of("kind", kind.ToString())]);
            Bump();
        }

        public static void NoteLease(Visualizer.Tier tier)
        {
            if (LastTier == tier) return;
            LastTier = tier;
            Log.Event(WaveeLogLevel.Debug, Category, "viz.lease", "visualizer lease " + tier, fields: [WaveeLogField.Of("tier", tier.ToString())]);
            Bump();
        }

        public static void NoteSource(Visualizer.Source source)
        {
            if (LastSource == source) return;
            LastSource = source;
            Log.Event(WaveeLogLevel.Debug, Category, "viz.analysis", "visualizer data source " + source, fields: [WaveeLogField.Of("source", source.ToString())]);
            Bump();
        }
    }
}
