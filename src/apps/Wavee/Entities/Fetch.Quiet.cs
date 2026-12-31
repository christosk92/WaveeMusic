// ── Entities/Fetch.Quiet.cs — CORE: the door for whoever can wait (a named partial of Fetch.cs) ──────────────────────
//
// PRIORITY ONLY ORDERS WHAT WAITS TOGETHER, and a page asks in steps: its list first, then the rows that list names.
// Spotify's metadata is fetched one request after the other in the whole app (Spotify.Api.MetadataCache.cs), so 300 rows
// asked for between two steps of a page make the second step wait for them. Whoever fills in what the page can do without
// waits here for a turn instead, and asks for one thing each time, at `FetchPriority.Idle`:
//
//     Fetch.WhenQuiet(turn)
//        │  nothing is asked for, and nothing that a page asked for has landed in the last quarter of a second (`IsQuiet`):
//        │  an answer is published, drawn and followed by the page's next step within a few frames
//        ▼
//     turn() bumps a signal ─→ the waiting effect runs, finds `IsQuiet` still true, asks for one thing and waits again
//                              (its own answers count for nothing, so its next turn comes as soon as this one has landed)
//
// Everything that can make the app quiet while somebody waits (`Stir`) wakes the host for one more look, and one timer
// covers what is left of the quarter second. With nobody waiting a tick pays one null check (`Drain`).

namespace Wavee;

public static partial class Fetch
{
    /// <summary>How long after an answer a page may still ask for its next step, and after it came on screen for its first.</summary>
    const int QuietMs = 250;

    static Action? s_whenQuiet;
    /// <summary>Disk reads that have not landed yet.</summary>
    static int s_reading;
    /// <summary>When something a page asked for landed last, or a page came on screen (<see cref="Environment.TickCount64"/>).</summary>
    static long s_busyAt;
    static System.Threading.Timer? s_quietWake;

    /// <summary>Is it the turn of a request that nothing on the page waits for? Nothing is asked for right now, and no page is
    /// about to ask for its next step (<see cref="QuietMs"/>).</summary>
    public static bool IsQuiet => IsIdle && Environment.TickCount64 - s_busyAt >= QuietMs;

    /// <summary>Is nothing asked for right now, and would a request for the scope's catalogue leave at once? No request is out
    /// and no disk read is on its way, the pages have heard of everything that landed, the online gate is open, and nothing is
    /// about to leave. A row that an answer left out sits out the seconds before its retry without holding anybody up; behind a
    /// request the server faulted everybody waits, because the server has trouble enough.</summary>
    static bool IsIdle
    {
        get
        {
            if (s_inFlight > 0 || s_reading > 0 || Entities.PendingPublications > 0) return false;
            EntityProvider catalog = CatalogProvider(Entities.Current.Key);
            if (s_providers[(byte)catalog] is null || CanSend?.Invoke(catalog) == false) return false;
            for (int i = 0; i < s_order.Count; i++)
            {
                Demand d = s_order[i];
                if (d.Count > 0 && d.Provider == catalog && (d.ReadyAt <= Entities.Now || d.Attempt > 0)) return false;
            }
            return true;
        }
    }

    /// <summary>Run <paramref name="turn"/> once, as soon as the app is quiet (the file header). For ONE request at
    /// <see cref="FetchPriority.Idle"/>; ask again for the next. The last caller is the one that waits: the library's marks are
    /// the only one. A scope switch forgets it. UI THREAD.</summary>
    public static void WhenQuiet(Action turn)
    {
        Sync();
        s_whenQuiet = turn;
        Stir();
    }

    /// <summary>A page came on screen: its parts mount, and ask for what they show, in the frames that follow.</summary>
    public static void PageArrives() => s_busyAt = Environment.TickCount64;

    /// <summary>Something settled or was published, or somebody began to wait: the next tick has to look, whether or not
    /// anything on screen changed and renders a frame. Nobody has to look while something is still out: it stirs again when it
    /// settles.</summary>
    internal static void Stir()
    {
        if (s_whenQuiet is not null && s_inFlight == 0 && s_reading == 0) WakeForDrain?.Invoke();
    }

    /// <summary>A request settled. What it brought may be what a page asks its next step from.</summary>
    static void Settled(FetchPriority of)
    {
        if (of > FetchPriority.Idle) s_busyAt = Environment.TickCount64;
        Stir();
    }

    /// <summary>A disk read landed: an answer like any other.</summary>
    static void Landed(FetchPriority of)
    {
        s_reading--;
        Settled(of);
    }

    /// <summary>The tick's look, when it had nothing to send and somebody waits.</summary>
    static void GiveTurn()
    {
        Sync();
        if (s_whenQuiet is not { } turn || !IsIdle) return;        // what ends that stirs
        long left = s_busyAt + QuietMs - Environment.TickCount64;
        if (left > 0)
        {
            s_quietWake ??= new System.Threading.Timer(static _ => WakeForDrain?.Invoke(), null, Timeout.Infinite, Timeout.Infinite);
            s_quietWake.Change(left, Timeout.Infinite);
            return;
        }
        s_whenQuiet = null;
        turn();
    }

    /// <summary>A boot or a scope switch: whoever waited asked for the old tables' rows, a read of theirs lands nowhere, and the
    /// pages ask for everything anew.</summary>
    static void ForgetTurns()
    {
        s_whenQuiet = null;
        s_reading = 0;
        PageArrives();
    }
}
