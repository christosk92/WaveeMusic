// ── Theming/Contracts/DjProps.cs — what the DJ page draws (ViewKeys.DjPage) ─────────────────────────────────────────────────────────
//
// The host (`DjScreen`, Entities/Dj.Page.cs) folds the DJ session, the deck, the queue and the narration into one STATION value (what plays,
// what follows in this set, the next set's label, the sets heard earlier today, the words the DJ says and how long it says them), a PHASE
// (what the page is doing), and the few live reads a frame needs (the audio level, the song's progress and time). A theme draws them.
//
//   Idle         the DJ list is not playing here: the DJ's card words, one way to start it
//   Loading      a start is on its way and nothing of the set is known yet (the page shows flat placeholders after 1 s)
//   Talking      the DJ's voice is the current item (the caption reveals word by word, paced to the clip's length)
//   Playing      a song of the set is current (the caption settles to secondary text)
//   Switching    "Let DJ pick" was pressed: the one big moment, until the jump clip takes over
//   Unavailable  the DJ refused this account (country or plan, told apart by nothing): one calm message; or this page's start failed
//                (no answer, no rows: IDjPageHost.StartFailed): it says so and offers the start again
//   Offline      no connection: the DJ picks and talks live, so it waits; the sets heard earlier stay readable

using System.Collections.Immutable;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee.Theming.Contracts;

/// <summary>What the DJ page is doing (see the file header).</summary>
public enum DjPhase : byte { Idle, Loading, Talking, Playing, Switching, Unavailable, Offline }

/// <summary>One song of the set: its title and artist line, its cover, the artist's page (null: none known) and a play of it (null: not
/// playable from here). <see cref="Name"/>: whether its title and artist are known yet (a DJ row arrives as a uri; its name lands later):
/// Pending while they load (the lines shimmer at their loaded size), Ready once they are; null for a placeholder. One instance per row
/// for the page's life, so the lines reveal in place when the name lands.</summary>
public sealed record DjSong(string Key, string Title, string Artist, string Art, Action? OpenArtist = null, Action? Play = null)
{
    public Loadable<bool>? Name { get; init; }
}

/// <summary>One set heard earlier today: when it started (a local clock time), its label, the DJ's first sentence for it ("" when it said
/// nothing) and up to three of its covers.</summary>
public sealed record DjEarlier(string Key, string Time, string Label, string Quote, ImmutableArray<string> Arts);

/// <summary>One run of the caption: a word, or an artist the DJ named (with <see cref="Open"/>: a link to the artist's page).</summary>
public readonly record struct DjWord(string Text, Action? Open = null);

/// <summary>The station as the page draws it. Recomputed when the deck, the queue or the narration moves (an edge, never per frame).</summary>
public sealed record DjStation
{
    /// <summary>The empty station (nothing known yet).</summary>
    public static readonly DjStation Empty = new();

    /// <summary>The set playing (its label, "" before one is known) and the one after it ("" when none is loaded).</summary>
    public string Segment { get; init; } = "";
    public string NextSegment { get; init; } = "";
    /// <summary>The set's identity (a set change cross-fades the aurora and re-keys the caption).</summary>
    public string SetKey { get; init; } = "";
    /// <summary>The song this set plays now, or the one the DJ's voice leads into (null: none yet). Its place in the set (1-based) and the
    /// set's length.</summary>
    public DjSong? Now { get; init; }
    public int NowIndex { get; init; }
    public int SetSize { get; init; }
    /// <summary>The DJ talks over the start of <see cref="Now"/> (its voice is current and the song is its target).</summary>
    public bool TalkingOver { get; init; }
    /// <summary>The rest of this set after <see cref="Now"/>, in order (at most four).</summary>
    public ImmutableArray<DjSong> Next { get; init; } = ImmutableArray<DjSong>.Empty;
    /// <summary>The sets heard earlier today, oldest first (at most three), ending before the one playing.</summary>
    public ImmutableArray<DjEarlier> Earlier { get; init; } = ImmutableArray<DjEarlier>.Empty;
    /// <summary>What the DJ says (talking) or last said for this set (playing), as runs; <see cref="CaptionKey"/> names the narration (a
    /// new one re-reveals), <see cref="CaptionMs"/> the length its words are paced over (the clip's, or an estimate while it streams).</summary>
    public ImmutableArray<DjWord> Words { get; init; } = ImmutableArray<DjWord>.Empty;
    public string CaptionKey { get; init; } = "";
    public int CaptionMs { get; init; }
    /// <summary>Three colours of the set's artwork (the aurora): Wavee's own grading of the covers, else the DJ's own colours.</summary>
    public ImmutableArray<ColorF> SetColors { get; init; } = ImmutableArray<ColorF>.Empty;
}

/// <summary>The DJ page's live state and verbs (one object for the page's life).</summary>
public interface IDjPageHost
{
    /// <summary>What the page is doing.</summary>
    IReadSignal<DjPhase> Phase { get; }
    /// <summary>What it shows.</summary>
    IReadSignal<DjStation> Station { get; }
    /// <summary>May the page's loops run (it is shown, the window is not minimized)? A loop that may not rests.</summary>
    IReadSignal<bool> Moving { get; }
    /// <summary>The level of Wavee's own output, 0..1, smoothed (attack 250 ms, release 600 ms). Polled once per frame by the engine;
    /// allocation-free.</summary>
    Func<float> Level { get; }
    /// <summary>The current song's progress, 0..1, and its time ("0:57 / 3:05"; "" while the DJ talks). Reactive reads for bound props.</summary>
    Func<float> Progress { get; }
    Func<string> Time { get; }
    /// <summary>How far into its clip the DJ's voice is (ms; 0 when it is not current): a page mounted mid-sentence reveals from there.</summary>
    Func<int> CaptionElapsedMs { get; }
    /// <summary>Is the current song saved (reactive), and the heart's verb.</summary>
    Func<bool> Saved { get; }
    Action ToggleSave { get; }
    /// <summary>May "Let DJ pick" be pressed now (a later set is loaded), and the press.</summary>
    IReadSignal<bool> CanPick { get; }
    Action Pick { get; }
    /// <summary>Start the DJ here (Idle), or pause and resume it.</summary>
    Action Start { get; }
    /// <summary>Offline: open the downloads.</summary>
    Action GoDownloads { get; }
    /// <summary>Unavailable because this page's start FAILED (no answer, another status, no rows), not because the account lacks the DJ:
    /// the page says so and offers <see cref="Start"/> again.</summary>
    bool StartFailed { get; }
    /// <summary>The DJ's name ("DJ") and its "Let DJ pick" label as the session states them.</summary>
    string Name { get; }
    string PickLabel { get; }
    /// <summary>The words on the DJ's card (the Idle caption).</summary>
    string CardWords { get; }
    /// <summary>The DJ's own three colours, top to bottom (its card's jellyfish; the orb).</summary>
    ImmutableArray<ColorF> Colors { get; }
    /// <summary>The DJ list's own menu (Pin, Share, Add to queue …), built at open; null while the list is not known.</summary>
    Func<FluentGpu.Controls.ContextMenuModel?>? Menu { get; }
}

/// <summary>The props of <see cref="ViewKeys.DjPage"/>.</summary>
public sealed record DjPageProps
{
    /// <summary>The page's live state and verbs.</summary>
    public required IDjPageHost Host { get; init; }
    /// <summary>The route's key (the page scroller's restore key).</summary>
    public required string RouteKey { get; init; }
}
