// ── Shell/Stage.Song.cs ────────────────────────────────────────────────────────────────
// The half of a player's state that is the same in the full screen and in the mini player: what plays, how its pictures move, its colours
//
// Role: CORE
//
// Each player owns a `Stage.StageCtx` and calls these once in the render of the component that owns it (`SurfaceCore`, `MiniPlayer.Body`).

using FluentGpu.Dsl;
using FluentGpu.Hooks;
using FluentGpu.Signals;

using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Stage
{
    /// <summary>What plays, into <paramref name="ctx"/>: what is stated of it, the song's row, whether it has a Canvas, what is known of its lyrics.
    /// <para>The playing ROW, narrowed: ONE subscription to Tracks.Changed, ONE write when the slot or its Version moved; every consumer reads
    /// <c>ctx.TrackKey</c> and re-renders only then.</para></summary>
    internal static void UseSong(RenderContext rc, StageCtx ctx)
    {
        rc.UseSignalEffect(() =>
        {
            _ = Entities.ScopeEpoch.Value;                    // FIRST (the rail's rule, Rail.UI.cs NowPlayingBody): a scope switch re-points the table read below
            var r = Playback.Current.Value;
            _ = Entities.Current.Tracks.Changed.Value;
            long key = 0L;
            if (r.Kind == EntityKind.Track && !r.IsNone)
            {
                var t = Entities.Current.Tracks;
                uint version = (uint)r.Slot < (uint)t.Count ? t.Version[r.Slot] : 0u;
                key = ((long)r.Slot << 32) | version;
            }
            ctx.TrackKey.SetIfChanged(key);
        });
        rc.UseSignalEffect(() => ctx.Shown.SetIfChanged(Shell.FaceRow()));
        rc.UseSignalEffect(() => ctx.Art.SetIfChanged(Shell.FaceArt()));
        rc.UseSignalEffect(() => ctx.HasCanvas.SetIfChanged(CanvasVideo.Expected()));
        rc.UseSignalEffect(() => ctx.Words.SetIfChanged(Playback.Current.Value is { Kind: EntityKind.Episode, IsNone: false } r ? WordsOf(new Episode(r.Slot)) : WordsOf(ctx.RowValue())));
    }

    /// <summary>How the visualizers move, into <paramref name="ctx"/>: one set of settings for both players.</summary>
    internal static void UseMotionPrefs(RenderContext rc, StageCtx ctx) => rc.UseSignalEffect(() =>
    {
        ctx.Calm.SetIfChanged(Prefs.Stage.Calm());
        ctx.Moments.SetIfChanged(Prefs.Stage.Moments());
        ctx.Sensitivity.SetIfChanged(Prefs.Stage.Sensitivity());
        ctx.SyncOffsetMs.SetIfChanged(Prefs.Stage.SyncOffsetMs());
    });

    /// <summary>The song's colours, into <paramref name="ctx"/>: the one set everything is drawn in, its accent as the controls take it and the visualizers'
    /// palette, for the cover at <paramref name="url"/> ("" = none). Equality-gated, so a second call with the same inputs changes nothing.</summary>
    internal static void PublishColours(StageCtx ctx, string url, bool dark)
    {
        var colours = PlayerPalette.Of(url, dark);
        ctx.Colours.SetIfChanged(colours);
        ctx.Accent.SetIfChanged(AccentSet.From(colours.Accent));
        var palette = PlayerPalette.Visual(url, colours);
        ctx.BasePalette.SetIfChanged(palette);
        if (ctx.PaletteSeeded) return;
        // the FIRST derivation seeds what the visualizers read, before any child mounts; from here on the clock owns the live palette (it fades to
        // every later base and rotates it on the moments)
        ctx.PaletteSeeded = true;
        ctx.Palette.Value = palette;
        ctx.Slab.SetPalette(palette);
        ctx.PosterSlab.SetPalette(palette);
    }

    /// <summary>The portrait of a song's first artist, "" while there is none. Subscribes to the artists: it can land after the song.</summary>
    internal static string ArtistPhoto(Track track)
    {
        _ = Entities.Current.Artists.Changed.Value;
        return track.IsValid && track.ArtistSlots is { Length: > 0 } slots ? Controls.ArtUrl(new Artist(slots[0]).ImageId) ?? "" : "";
    }

    /// <summary>What is known of that portrait, for the player that draws it (the full screen draws the wide header: <see cref="StageCtx.HeroFact"/>).</summary>
    internal static HeroState PortraitOf(Track track)
        => ArtistPhoto(track).Length > 0 ? HeroState.Header
         : track.IsValid && track.ArtistSlots is { Length: > 0 } slots && !new Artist(slots[0]).Knows(ArtistFields.Overview) ? HeroState.Pending : HeroState.None;

    /// <summary>What is known of a song's lyrics. The DJ's words are never "none"; an answer that could not be had offline is still
    /// pending (the lyrics view says so and offers to retry).</summary>
    static LyricState WordsOf(Track track)
    {
        _ = Lyrics.Store.Changed.Value;
        if (Playback.Dj.CaptionNow().Length > 0) return LyricState.Timed;
        if (!track.IsValid) return LyricState.None;
        if (Lyrics.Store.Doc(track) is { Lines.Count: > 0 } doc) return Lyrics.IsTimed(doc) ? LyricState.Timed : LyricState.Plain;
        string id = Lyrics.Store.IdOf(track);
        return id.Length == 0 || Lyrics.Store.Answered(id) && !Lyrics.Store.AnsweredOffline(id) ? LyricState.None : LyricState.Pending;
    }

    /// <summary>The same of an episode's transcript, which is always timed. The view itself says when it could not be had.</summary>
    static LyricState WordsOf(Episode episode)
    {
        _ = Entities.ScopeEpoch.Value;                    // FIRST: a scope switch re-points the table read below
        _ = Entities.Current.Episodes.Changed.Value;
        if (!episode.IsValid) return LyricState.None;
        if (Platform.Args.Fake) return LyricState.Timed;  // the fixture has one for every episode, and no address
        return !episode.Knows(EpisodeFields.Transcript) ? LyricState.Pending : episode.TranscriptUrl.Length > 0 ? LyricState.Timed : LyricState.None;
    }

    /// <summary>What a player's pictures need and nobody sees: the artist's photo, looked up only while <paramref name="photo"/> holds, and the
    /// visualizers' clock.</summary>
    internal static Element PictureMachinery(Func<bool> photo) => new BoxEl
    {
        Width = 0f, Height = 0f, HitTestVisible = false,
        Children = [Flow.Show(photo, Embed.Comp(static () => new HeroFacts())), Embed.Comp(static () => new Visualizer.Clock())],
    };

    /// <summary>Zero-size. Asks for the playing song's lyrics, or whether the episode has a transcript, on its change (after the paint: the ask may read a
    /// cached file); what comes back is <c>ctx.Words</c>.</summary>
    sealed class LyricFacts : Component
    {
        public override Element Render()
        {
            var ctx = UseContext(StageContext)!;
            var track = ctx.RowValue();
            UseEffect(() => { if (track.IsValid) Lyrics.Store.Ensure(track); }, DepKey.From(track.Slot));
            int episode = Playback.Current.Value is { Kind: EntityKind.Episode, IsNone: false } r ? r.Slot : 0;
            UseEffect(() => { if (new Episode(episode) is { IsValid: true } e) Entities.Ensure(e, EpisodeFields.Transcript | EpisodeFields.Duration); }, DepKey.From(episode));
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }
    }
}
