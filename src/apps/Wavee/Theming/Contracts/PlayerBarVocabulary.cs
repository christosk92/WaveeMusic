// ── Theming/Contracts/PlayerBarVocabulary.cs — the words the player bar's decisions are stated in (themes plan 6.0, T6a) ────
//
// The core decides what the bar carries (`Shell.PlayerBarRules`: the slots a level has, the "⋯" overflow's rows, the primary's
// verb, the title ink); a theme's view draws what was decided. These four enums were `Shell.RightSlot`, `Shell.OverflowCommand`,
// `Shell.PrimaryVerb` and `Shell.NowPlayingInk` until T6a, and moved here because a theme may not name `Shell` (WVTH002). Their
// members, values and ORDER are unchanged: the order of `OverflowCommand` IS the menu's order, the bit order of `RightSlot` IS the
// right cluster's row order.

namespace Wavee.Theming.Contracts;

/// <summary>The right cluster's SLOTS, in bit order — which IS the row order. A slot's PRESENCE is a function of the level alone
/// (<c>Shell.PlayerBarRules.RightSlots</c>), the video split's included: a track without a video shows the split disabled in its
/// slot (2026-11-07; from 2026-09-16 the split existed only with a video, and every skip between a video and a plain track reflowed
/// the row). Playback STATE only lights a slot's FACE (<c>Shell.PlayerBarRules.SlotFaceVisible</c>). That split is the fix for the bar
/// reflowing on a skip: the heart, lyrics and overflow used to ARRIVE with <c>active</c>, each arrival stealing width from the
/// centre while every cluster animated its bounds. The centre's seek bar has one width per level.</summary>
[Flags]
public enum RightSlot : ushort
{
    None = 0,
    Shuffle = 1 << 0,
    Repeat = 1 << 1,
    Volume = 1 << 2,
    VolumeSlider = 1 << 3,
    Lyrics = 1 << 4,
    Video = 1 << 5,
    Queue = 1 << 6,
    Devices = 1 << 7,
    Expand = 1 << 8,
    More = 1 << 9,
    /// <summary>The mini player (#197): before full screen at the row's end, wherever full screen is.</summary>
    Mini = 1 << 10,
    /// <summary>The panel on now playing: a level that has it sets it apart from the panel toggles before it.</summary>
    NowPlaying = 1 << 11,
}

/// <summary>The right cluster's ROW order (the bits are presence, not order). The two other players end it, in every theme: the mini player, then full
/// screen.</summary>
public static class RightSlotOrder
{
    public static readonly RightSlot[] All =
    [
        RightSlot.Shuffle, RightSlot.Repeat, RightSlot.Volume, RightSlot.VolumeSlider, RightSlot.Lyrics, RightSlot.Video, RightSlot.Queue,
        RightSlot.Devices, RightSlot.NowPlaying, RightSlot.More, RightSlot.Mini, RightSlot.Expand,
    ];
}

/// <summary>One row of the "⋯" overflow, in BUILD order — which IS the menu order (ch 20 W17).</summary>
/// <remarks><see cref="Mini"/> (#197) is appended: it is BUILT right after <see cref="FullScreen"/>, at the tiers that drop the row's mini
/// player and full screen buttons.</remarks>
public enum OverflowCommand : byte { Previous, Next, Shuffle, Repeat, Lyrics, Queue, NowPlaying, FullScreen, Video, Mute, Mini }

/// <summary>What the primary transport button does when clicked.</summary>
public enum PrimaryVerb : byte { None, TogglePlay, Retry }

/// <summary>The title line's ink rung.</summary>
public enum NowPlayingInk : byte { Primary, Secondary, Critical }
