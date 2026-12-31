// ── Theming/Contracts/StyleKeys.Stage.cs — the full-screen player's look ───────────────────────────────────────────────────

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class StyleKeys
{
    /// <summary>The look of the full-screen player, and the colours of both players (<see cref="StageStyle"/>): every theme registers one; the shared
    /// views draw with it.</summary>
    public static readonly StyleKey<StageStyle> Stage = new("Player.Stage");

    /// <summary>The lyrics of the full screen's panel and of the mini player's drawer, in the same shape as the side pane's
    /// (<see cref="LyricsLines"/>): the core asks for this one wherever the lines stand in a player's own colours.</summary>
    public static readonly StyleKey<LyricsLinesStyle> PlayerLyrics = new("Player.Lyrics");
}
