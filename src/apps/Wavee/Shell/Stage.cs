// ── Shell/Stage.cs ─────────────────────────────────────────────────────────────────────────────────────────────────
// the full-screen player's vocabulary and pure rules: Stage.PictureKind / PictureRules, Stage.PaneKind / PaneRules, Stage.SpectrumStyle,
// Stage.HeroState / HeroRules, Stage.Transport, Stage.Tone, Stage.Entry
//
// Role: CORE
// Owner: K
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// THREE FIXED PARTS, TWO CHOICES. The stage is a PICTURE, a PANEL beside it and the CONTROLS. The controls stand in one place whatever the
// other two show. Two independent choices decide the rest:
//
//   • `PictureKind`   what the picture is: the cover, the record, the disc, the two tapes, the Canvas, the artist's photo, a visualizer, or the
//                     playing music video. The words Cover, Visualizer and Video are GROUPS: pressing one returns to that group's last picture.
//   • `PaneKind`      what stands beside it: the lyrics, up next, the artist, or nothing (the picture then has the screen). The list of all
//                     pictures takes the panel's place while it is open.
//
// A choice is STORED (Prefs.Stage) and never overwritten by a song: a song without a video, a Canvas, lyrics or an artist's photo shows the
// nearest thing it has, and the next one that has it brings the choice back by itself.
//
// Where the parts stand is the allocator (`Stage.Layout.cs`); what the music video needs is `Stage.Picture.cs`.
//
// Rules: `System`-only — no Element, no signal, no entity read. No allocation; no LINQ, no closures.

namespace Wavee;

public static partial class Stage
{
    // ── 1. the picture ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What stands in the picture's place. PERSISTED ints (Platform.Keys.StagePicture) — append only. <see cref="Video"/> is never
    /// stored: it is the playing music video, wanted for one opening of the stage (<c>StageCtx.WantVideo</c>).</summary>
    public enum PictureKind : byte { Cover = 0, Vinyl = 1, Cd = 2, Cassette = 3, Reel = 4, Canvas = 5, Artist = 6, Visualizer = 7, Video = 8 }

    /// <summary>The three words of the picture's row.</summary>
    public enum PictureGroup : byte { Cover = 0, Visualizer = 1, Video = 2 }

    /// <summary>How a picture takes its room: a square beside or above its title, a 16:9 frame, or the whole stage under everything.</summary>
    public enum PictureShape : byte { Square = 0, Wide = 1, Full = 2 }

    public static class PictureRules
    {
        /// <summary>The stored pictures (every one but the video), and the ones the word Cover stands for.</summary>
        public const int Stored = 8, Covers = 7;

        /// <summary>A stored or hand-edited int → a picture; anything else is the cover.</summary>
        public static PictureKind Coerce(int stored) => (uint)stored < Stored ? (PictureKind)stored : PictureKind.Cover;

        /// <summary>The same for the Cover group's own memory.</summary>
        public static PictureKind CoerceCover(int stored) => (uint)stored < Covers ? (PictureKind)stored : PictureKind.Cover;

        public static PictureGroup GroupOf(PictureKind k)
            => k == PictureKind.Video ? PictureGroup.Video : k == PictureKind.Visualizer ? PictureGroup.Visualizer : PictureGroup.Cover;

        /// <summary>A record, a disc or a tape: the player pictures that move with the music.</summary>
        public static bool IsDeck(PictureKind k) => k is PictureKind.Vinyl or PictureKind.Cd or PictureKind.Cassette or PictureKind.Reel;

        /// <summary>The picture ASKED for: the stored choice, or while a music video is wanted the one that stands in for it on a song without one
        /// (the Cover group's last picture: the next song with a video brings the video back).</summary>
        public static PictureKind Asked(PictureKind picked, PictureKind coverPicked, bool wantVideo) => wantVideo ? coverPicked : picked;

        /// <summary>The picture DRAWN: the video while it is wanted and there is one, else the one asked for; a Canvas or an artist's photo only when
        /// the playing song has it (one still being looked up keeps its place: the picture never flips a second later).</summary>
        public static PictureKind Shown(PictureKind asked, bool wantVideo, bool videoOffered, bool hasCanvas, HeroState photo)
            => wantVideo && videoOffered ? PictureKind.Video
             : asked == PictureKind.Canvas && !hasCanvas ? PictureKind.Cover
             : asked == PictureKind.Artist && photo == HeroState.None ? PictureKind.Cover
             : asked;

        /// <summary>How the picture takes its room beside <paramref name="pane"/>: a video keeps its 16:9 frame beside a panel and fills the
        /// stage without one; a visualizer, a Canvas and a photo always run under everything.</summary>
        public static PictureShape ShapeOf(PictureKind k, PaneKind pane) => k switch
        {
            PictureKind.Video => pane == PaneKind.None ? PictureShape.Full : PictureShape.Wide,
            PictureKind.Visualizer or PictureKind.Canvas or PictureKind.Artist => PictureShape.Full,
            _ => PictureShape.Square,
        };

        /// <summary>A film or a photograph has the screen: the stage is dark in every theme, because its words are read against the picture. A video in
        /// its frame beside a panel leaves the stage its own ground.</summary>
        public static bool DarkensStage(PictureKind shown, PaneKind pane, Visualizer.Kind face)
            => shown is PictureKind.Canvas or PictureKind.Artist || shown == PictureKind.Video && pane == PaneKind.None
            || shown == PictureKind.Visualizer && Visualizer.Catalog.IsPhotos(face);

        /// <summary>What the audio analysis must deliver for the picture: a visualizer's own needs, the spectrum where one is drawn on the cover or
        /// the photo, else nothing (the stage's ground does not move).</summary>
        public static Visualizer.Need NeedsOf(PictureKind shown, Visualizer.Kind face, SpectrumStyle spectrum)
            => shown == PictureKind.Visualizer ? Visualizer.Catalog.NeedsOf(face)
             : ShowsSpectrum(shown, spectrum) ? Visualizer.Need.Spectrum : Visualizer.Need.None;

        /// <summary>The pictures a spectrum can be drawn with: the cover and the photo.</summary>
        public static bool TakesSpectrum(PictureKind k) => k is PictureKind.Cover or PictureKind.Artist;

        /// <summary>A spectrum is drawn with this picture.</summary>
        public static bool ShowsSpectrum(PictureKind shown, SpectrumStyle spectrum) => spectrum != SpectrumStyle.Off && TakesSpectrum(shown);

        /// <summary>The picture's name (a loc key), the same word in both players and in Settings.</summary>
        public static string NameKey(PictureKind k) => k switch
        {
            PictureKind.Vinyl => Strings.Player.Style.Vinyl,
            PictureKind.Cd => Strings.Player.Style.Cd,
            PictureKind.Cassette => Strings.Player.Style.Cassette,
            PictureKind.Reel => Strings.Player.Style.Reel,
            PictureKind.Canvas => Strings.Player.Style.Canvas,
            PictureKind.Artist => Strings.Stage.Pictures.ArtistPhoto,
            PictureKind.Visualizer => Strings.Stage.Mode.Visualizer,
            PictureKind.Video => Strings.Stage.Mode.Video,
            _ => Strings.Player.Style.Cover,
        };

        /// <summary>The spectrum as drawn: a ring needs a cover in its middle, so the photo draws the line instead.</summary>
        public static SpectrumStyle SpectrumOf(PictureKind shown, SpectrumStyle stored)
            => shown == PictureKind.Artist && stored == SpectrumStyle.Ring ? SpectrumStyle.Line : stored;

        /// <summary>The line being sung stands over a visualizer that has the screen: the user wants it, the song is timed, no panel shows the
        /// lyrics already and the face leaves room for it (never over one whose picture IS the lyrics).</summary>
        public static bool ShowsCaption(PictureKind shown, PaneKind pane, bool wanted, bool timed, Visualizer.Kind face)
            => shown == PictureKind.Visualizer && pane == PaneKind.None && wanted && timed && Visualizer.Catalog.CaptionFriendly(face);

        /// <summary>The stage's face keys: <c>[</c> the previous visualizer, <c>]</c> the next (Shift: the previous / next GROUP), <c>G</c> all
        /// pictures. VK_OEM_4 / VK_OEM_6 — FluentGpu.Foundation.Keys names neither.</summary>
        public const int PreviousFaceKey = 219, NextFaceKey = 221;

        /// <summary>−1 for <c>[</c>, +1 for <c>]</c>, 0 for any other key.</summary>
        public static int FaceStep(int keyCode) => keyCode == PreviousFaceKey ? -1 : keyCode == NextFaceKey ? 1 : 0;
    }

    // ── 2. the panel ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What stands beside the picture. PERSISTED ints (Platform.Keys.StagePanel: None through Artist) — append only.
    /// <see cref="Pictures"/>, the list of all pictures, takes the panel's place while it is open and is never stored.</summary>
    public enum PaneKind : byte { None = 0, Lyrics = 1, Queue = 2, Artist = 3, Pictures = 4 }

    /// <summary>What is known of the playing song's lyrics.</summary>
    public enum LyricState : byte { Pending = 0, Timed = 1, Plain = 2, None = 3 }

    public static class PaneRules
    {
        public const int Stored = 4;

        /// <summary>A stored or hand-edited int → a panel; anything else is the lyrics.</summary>
        public static PaneKind Coerce(int stored) => (uint)stored < Stored ? (PaneKind)stored : PaneKind.Lyrics;

        /// <summary>The panel DRAWN: the list of pictures over everything, then the stored one while there is something in it.</summary>
        public static PaneKind Shown(PaneKind stored, bool picturesOpen, LyricState lyrics, bool song)
            => picturesOpen ? PaneKind.Pictures : IsEmpty(stored, lyrics, song) ? PaneKind.None : stored;

        /// <summary>A panel with nothing to show: the lyrics of a song that has none (still being looked for, they keep their place), the artist where no
        /// <paramref name="song"/> plays.</summary>
        public static bool IsEmpty(PaneKind pane, LyricState lyrics, bool song)
            => pane == PaneKind.Lyrics && lyrics == LyricState.None || pane == PaneKind.Artist && !song;

        /// <summary>Pressing a panel's word: opens it, or closes the open one (the picture then has the screen).</summary>
        public static PaneKind Toggle(PaneKind stored, PaneKind pressed) => stored == pressed ? PaneKind.None : pressed;

        /// <summary>A panel to read and act in keeps the controls on screen; the lyrics and the picture alone let them go.</summary>
        public static bool HoldsControls(PaneKind pane) => pane is PaneKind.Queue or PaneKind.Artist or PaneKind.Pictures;

        /// <summary>The panel has settings of its own (the button at the end of its words).</summary>
        public static bool HasSettings(PaneKind pane) => pane is PaneKind.Lyrics or PaneKind.Queue;
    }

    /// <summary>The lyrics' three sizes beside the picture. PERSISTED ints.</summary>
    public static class LyricsSizes
    {
        public const int Count = 3, Medium = 1;
        public static int Coerce(int stored) => (uint)stored < Count ? stored : Medium;
        /// <summary>A size over the plan's own lyrics type (<c>StagePlan.Lyrics</c>).</summary>
        public static float Scale(int size) => size switch { 0 => 0.8f, 2 => 1.25f, _ => 1f };
    }

    // ── 3. a spectrum on the cover or the photo ─────────────────────────────────────────────────────────────────────

    /// <summary>The spectrum drawn with the cover or the artist's photo. PERSISTED ints — append only.</summary>
    public enum SpectrumStyle : byte { Bars = 0, Ring = 1, Line = 2, Off = 3 }

    public static class SpectrumRules
    {
        public const int Count = 4;
        public static SpectrumStyle Coerce(int stored) => (uint)stored < Count ? (SpectrumStyle)stored : SpectrumStyle.Off;
    }

    // ── 4. the artist's photo ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What is known of the playing artist's photo (not persisted).</summary>
    public enum HeroState : byte { Pending = 0, Header = 1, None = 2 }

    public static class HeroRules
    {
        /// <summary>How many billed artists are asked for a header.</summary>
        public const int MaxBilled = 3;
        /// <summary>One ping-pong of the slow pan and zoom, the keyframe rows' cadence, the photo cross-fade, how early the next
        /// track's photo is decoded under the current one.</summary>
        public const float SpanMs = 40_000f, MotionHz = 30f, FadeMs = 900f, PrefetchAheadMs = 10_000f;
        /// <summary>Spotify's header sources top out at 1920 wide for most artists (a few offer 2660); the decode never asks for more.</summary>
        public const int DecodeMax = 1920;
        public const float ScaleFrom = 1.03f, ScaleTo = 1.10f;
        /// <summary>The default dimming, and the range it is stored in.</summary>
        public const int DefaultDim = 75;
        public static int ClampDim(int dim) => Math.Clamp(dim, 0, 100);

        /// <summary>1.03 → 1.10, ±2.5 % of the width across (alternating by seed = the artist slot), a hashed ±1 % drift.</summary>
        public static Visualizer.Covers.Spot.KenBurns Pan(int seed)
            => new(ScaleFrom, ScaleTo, (seed & 1) == 0 ? 0.025f : -0.025f, (Visualizer.Bands.Hash(seed, 0x5B07) - 0.5f) * 0.02f);

        /// <summary>The bottom scrim's foot alpha from the 0–100 dimming: 0.40 … 1.00.</summary>
        public static float FootAlpha(int dim) => 0.40f + 0.60f * (ClampDim(dim) / 100f);

        /// <summary>The decode width in device px for a stage <paramref name="wDip"/> × <paramref name="hDip"/> at this scale: WIC
        /// fits the picture INSIDE a square box of that size, so a 16:9 source needs max(W, H·16/9) to fill the stage's cover-fit,
        /// and the zoom (<see cref="ScaleTo"/>) enlarges it again; never past <see cref="DecodeMax"/>.</summary>
        public static int DecodePx(float wDip, float hDip, float scale)
        {
            float need = MathF.Max(wDip, hDip * 16f / 9f) * MathF.Max(1f, scale) * ScaleTo;
            return Math.Clamp((int)MathF.Ceiling(need), 320, DecodeMax);
        }

        /// <summary>The state and the slot index of the header to show, walking the billed artists IN ORDER: an artist whose
        /// overview has not answered stops the walk at <see cref="HeroState.Pending"/> (the photo and the name never switch
        /// from artist #2 to #1 when #1 lands); a known artist WITH a header wins; known without one is skipped; no artist at
        /// all (a local file) or none with a header → <see cref="HeroState.None"/>. <c>known[i]</c> = Knows(Header),
        /// <c>has[i]</c> = the header id is not empty.</summary>
        public static (HeroState State, int Index) Pick(ReadOnlySpan<bool> known, ReadOnlySpan<bool> has)
        {
            for (int i = 0; i < known.Length; i++)
            {
                if (!known[i]) return (HeroState.Pending, -1);
                if (i < has.Length && has[i]) return (HeroState.Header, i);
            }
            return (HeroState.None, -1);
        }

        /// <summary>The next track's header is worth decoding under the current one this close to the end.</summary>
        public static bool PrefetchDue(long positionMs, long durationMs) => durationMs > 0 && durationMs - positionMs <= PrefetchAheadMs;
    }

    // ── 5. what the controls may do ─────────────────────────────────────────────────────────────────────────────────

    public static class Transport
    {
        public static bool PrimaryEnabled(bool hasTrack, bool loading) => hasTrack && !loading;
        /// <summary>The format line names the PLAYING stream or nothing: no published format, or another Connect device
        /// is active, ⇒ none. Silence is the correct answer, not a fallback.</summary>
        public static bool ShowsQualityBadge(bool hasFormat, bool remoteActive) => hasFormat && !remoteActive;
        /// <summary>The title: the track's own, or "nothing playing" when it is absent or still EQUALS the
        /// uri (a placeholder row before its metadata landed — never surface a raw uri).</summary>
        public static bool UsesTitle(string? title, string? uri) => title is { Length: > 0 } && title != uri;
    }

    // ── 6. tone arithmetic (alphas and the cross-fade; the colours are PlayerColours) ───────────────────────────────

    public static class Tone
    {
        /// <summary>The cross-fade of everything a track change recolours, tightened to the Fluent "slow" neighbourhood so a skip-skip-skip never
        /// lags the art.</summary>
        public const float CrossFadeMs = 600f;
        /// <summary>A moment's palette fade ("change with the music", viz-app-plan §3.5), and its calm length.</summary>
        public const float MomentFadeMs = 900f, MomentCalmFadeMs = 1400f;
        /// <summary>The caption's inks: unsung glyphs (an alpha over the stage ink; the context lines are the soft ink), the
        /// active line's accent bloom (its layer opacity and blur σ), the soft veil's centre, and the rise every line hand-off
        /// travels (in from below, out above).</summary>
        public const float CaptionUnsungA = 0.45f;
        public const float CaptionBloomA = 0.55f, CaptionBloomSigma = 10f, CaptionVeilA = 0.50f, CaptionRiseDip = 16f;
        /// <summary>The LINEAR cross-fade position for a change that began <paramref name="elapsedMs"/> ago: 0 at the change,
        /// 1 at <see cref="CrossFadeMs"/> and after. The clock lerps from the colour CAPTURED at the change, so the fade
        /// completes in exactly CrossFadeMs whatever the tick rate (an exponential step never reaches the target — V-U17).</summary>
        public static float Progress(float elapsedMs) => elapsedMs <= 0f ? 0f : MathF.Min(1f, elapsedMs / CrossFadeMs);
    }

    // ── 7. entry ────────────────────────────────────────────────────────────────────────────────────────────────────

    public static class Entry
    {
        /// <summary>The shared-element key the player bar's art and the stage's cover both carry (an IMAGE node — the
        /// engine captures only image nodes, ConnectedAnimation.cs:246-250).</summary>
        public const string MorphKey = "stage:art";
    }
}
