// ── Theming/Contracts/PlayerSeekRequest.cs — the progress line of the full-screen and the mini player ──────────────────────
//
// The line's behaviour is the player bar's own seek host (`SeekRailProps`); how it looks is the theme's, and the same in both players: Classic's is
// a wave, WinUI's the slider with its ring, Zune's a hairline. This is what a theme draws it from.

namespace Wavee.Theming.Contracts;

/// <summary>Where the line stands: along the foot of a window (the mini player's strip and square), in a row between its times, or across the
/// full screen (heavier, under a hand further from the glass).</summary>
public enum PlayerSeekForm : byte { Edge = 0, Row = 1, Stage = 2 }

/// <summary>One render of the line.</summary>
/// <param name="Rail">The seek host's side: its transforms, its input, whether it takes any.</param>
/// <param name="Colours">The song's colours: the played part is the accent, the rest a step of the ink.</param>
/// <param name="Form">Where it stands.</param>
/// <param name="Playing">The music moves (a wave ripples only then).</param>
/// <param name="Hot">The pointer is over it, or it is being dragged.</param>
public sealed record PlayerSeekRequest(SeekRailProps Rail, PlayerColours Colours, PlayerSeekForm Form, bool Playing, bool Hot);
