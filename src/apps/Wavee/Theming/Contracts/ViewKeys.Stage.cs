// ── Theming/Contracts/ViewKeys.Stage.cs ────────────────────────────────────────────────────────────────────────────
// the full-screen player's published view keys
//
// Role: CONTRACT
//
// The stage is mounted in two layers of the window: `Stage.Root` (its back) by the frame, `Stage.Foreground` (its front) by the core in the video
// layer, after the video's presenter. The front places the core's hosts for the rest: the panel's region (`Stage.Pane`, and in it `Queue.StagePane`
// from ViewKeys.Queue.cs, `Stage.ArtistPane`, `Stage.Gallery`), the sung line (`Stage.Caption`) and the end card (`Stage.EndCard`).

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    /// <summary>The back of the stage: the ground, the pictures that fill the screen (a visualizer, a Canvas, the artist's photo) and the hollow place of
    /// a music video. Mounted by the frame inside the immersive layer's Show. Props: <see cref="StageRootProps"/>.</summary>
    public static readonly ViewKey<StageRootProps> StageRoot = new("Stage.Root");

    /// <summary>The front of the stage: the words, the cover, the title, the panel's region, the controls, and the shades behind them over a full
    /// picture. Mounted by the core in the video layer right after the presenter (the hole erases what is painted under it), whatever the picture.
    /// Props: <see cref="StageForegroundProps"/>.</summary>
    public static readonly ViewKey<StageForegroundProps> StageForeground = new("Stage.Foreground");

    /// <summary>The panel's region (Lyrics, Up next, Artist, All pictures): its place, how it comes and goes, and the frame every panel's body stands
    /// in. Mounted by the core pane host, which keeps the KeepAlive and which panel is shown. Props: <see cref="StagePaneProps"/>.</summary>
    public static readonly ViewKey<StagePaneProps> StagePane = new("Stage.Pane");

    /// <summary>The Artist panel. Mounted by the core pane host under its KeepAlive. Props: <see cref="StageArtistPaneProps"/>.</summary>
    public static readonly ViewKey<StageArtistPaneProps> StageArtistPane = new("Stage.ArtistPane");

    /// <summary>The panel of all pictures, with the settings of the one that shows under them. Mounted by the core pane host. Props:
    /// <see cref="StageGalleryProps"/>.</summary>
    public static readonly ViewKey<StageGalleryProps> StageGallery = new("Stage.Gallery");

    /// <summary>The line being sung over a visualizer: previous, active (karaoke wipe and bloom) and next line, or the break dots. Mounted by the core
    /// caption host, which keeps the playhead clock, the edge wake and the render-thread wipe. Props: <see cref="StageCaptionProps"/>.</summary>
    public static readonly ViewKey<StageCaptionProps> StageCaption = new("Stage.Caption");

    /// <summary>The END CARD: when a music video ends in full screen, "Up next in 5" over the dimmed last frame, the next track's 16:9 thumbnail with a
    /// progress line, its title, artist and "From ..." line, Play now and Cancel. The hold that shows it is taken only where the structure states
    /// <c>StagePolicy.VideoStage</c>. Props: <see cref="StageEndCardProps"/>.</summary>
    public static readonly ViewKey<StageEndCardProps> StageEndCard = new("Stage.EndCard");
}
