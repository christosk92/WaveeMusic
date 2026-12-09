// ── Entities/Playlist.Overlay.cs ─────────────────────────────────────────────────────────────────────────────────────
// PlaylistOverlay: a playlist's waiting outbox actions over the server's rows (offline-app-behaviour-implementation.md §7.5)
//
// Role: SHELL (UI thread). Installed once by Playlist.InstallPages.
//
// A server snapshot of a playlist (a full read, a /diff, a push replayed in place, the disk copy, the fake's regen) lands
// through EdgeTable.Replace, which makes the list the server's rows. While that playlist's lane holds waiting actions
// (Pending, Sending, Uncertain), the bare snapshot would undo what the user did: rows they added vanish, rows they
// removed come back. So the table's Landed hook puts the lane back over it IN THE SAME TURN, before anything draws:
//
//     snapshot lands ─ PlaylistTracks.Replace ─ Landed(parent) ─ fresh snapshot? ─ OutboxRules.Overlay(snapshot, lane)
//                                                                                 └ rows, name, description written back
//     outbox rows (re)loaded (Outbox.Loads) ─ every held list with a waiting lane, the same way
//
// WHICH LANDINGS ARE SNAPSHOTS. A user's edit lands optimistically through the same Replace
// (Spotify.PlaylistEdits.LandOptimistic) with the edit already in the rows and its action not yet written down; laying
// the older actions over it would undo the edit (the remove of a row a waiting add put there comes back until the pair
// coalesces). A snapshot carries a revision the list did not hold when it was last overlaid; an optimistic landing keeps
// the held one and forgets it right after. So a landing is overlaid when the held revision is non-empty and is not the
// one this file saw last for that list.
//
// AFTER AN OVERLAY CHANGED THE ROWS the held revision is forgotten, as LandOptimistic does: the rows are no longer the
// list that revision names, so the next refresh is a full read (never a /diff applied over the overlay) and a push echo
// can only dirty the list. The overlay is pure and idempotent (OutboxRules.Overlay): a snapshot that already holds some
// of the actions (a run the server applied, a copy written with them) shows each once.

using System.Text;
using FluentGpu.Foundation;
using FluentGpu.Signals;

namespace Wavee;

internal static class PlaylistOverlay
{
    static ReactiveRuntime? s_runtime;
    static Effect? s_watch;
    static bool s_flushPosted, s_applying;
    static int s_loads;
    static Scope? s_scope;
    /// <summary>Per list slot of <see cref="s_scope"/>: the revision text the last overlay was laid on ("" after an overlay
    /// that forgot it, so the same revision read again is fresh).</summary>
    static readonly Dictionary<int, string> s_seen = new();
    static readonly Action s_flush = static () => { s_flushPosted = false; s_runtime?.Flush(); };
    static readonly Action<int> s_landed = OnLanded;

    /// <summary>Watch the scope (each new table set gets the Landed hook) and the outbox's loads. UI thread, once.</summary>
    public static void Install()
    {
        if (s_runtime is not null) return;
        s_runtime = new ReactiveRuntime { FrameRequested = RequestFlush };
        s_watch = new Effect(s_runtime, Watch);
    }

    static void RequestFlush()
    {
        if (s_flushPosted) return;
        s_flushPosted = true;
        Outbox.Post(s_flush);
    }

    /// <summary>Tracked: the scope epoch and the outbox's loads.</summary>
    static void Watch()
    {
        _ = Entities.ScopeEpoch.Value;
        int loads = Outbox.Loads.Value;
        Scope? scope = Entities.Current;
        if (scope is null) return;
        if (!ReferenceEquals(scope, s_scope))
        {
            s_scope = scope;
            s_seen.Clear();
            scope.Edges.PlaylistTracks.Landed = s_landed;
        }
        if (loads == s_loads) return;
        s_loads = loads;
        if (OverlayAll(scope)) Entities.Publish();
    }

    /// <summary>The table's Landed hook: a whole list (or its last page) landed for <paramref name="parent"/>.</summary>
    static void OnLanded(int parent)
    {
        if (s_applying) return;
        Scope scope = Entities.Current;
        if (!ReferenceEquals(scope, s_scope)) return;
        PlaylistTable playlists = scope.Playlists;
        if (parent <= Table.None || parent >= playlists.Count) return;
        string uri = playlists.Id[parent].Text;
        if (!Waits(uri)) return;
        StringId revision = playlists.Revision[parent];
        if (revision.IsEmpty) return;                                   // an optimistic landing, or a list with no head
        string text = Entities.Strings.Resolve(revision);
        if (s_seen.TryGetValue(parent, out string? last) && last == text) return;   // the held list, landed again by an edit
        s_seen[parent] = text;
        Apply(scope, parent, uri);
    }

    /// <summary>Every held list whose lane waits (the rows were just read). True when a table changed.</summary>
    static bool OverlayAll(Scope scope)
    {
        bool changed = false;
        var done = new HashSet<int>();
        foreach (PendingAction r in Outbox.Rows)
        {
            if (r.State == ActionState.Failed || !OutboxRules.IsListKind(r.Kind)) continue;
            string uri = r.Target.StartsWith(LocalPlaylist, StringComparison.Ordinal) ? PlaylistScheme + r.Target[LocalPlaylist.Length..] : r.Target;
            if (!scope.Playlists.TryGetSlot(uri.AsSpan(), out int slot) || slot <= Table.None || !done.Add(slot)) continue;
            StringId revision = scope.Playlists.Revision[slot];
            if (revision.IsEmpty) continue;                             // edited since it landed: the rows already show the lane
            s_seen[slot] = Entities.Strings.Resolve(revision);
            changed |= Apply(scope, slot, uri);
        }
        return changed;
    }

    const string PlaylistScheme = "spotify:playlist:";
    const string LocalPlaylist = OutboxRules.LocalScheme + "playlist:";

    /// <summary>The playlist's lane targets: its own uri, and its local uri while its create waits (§7.4).</summary>
    static string LocalOf(string uri) => LocalPlaylist + EntityUri.IdOf(uri.AsSpan()).ToString();

    /// <summary>UI thread: does the playlist's lane (its uri, or its local uri while its create waits) hold a waiting
    /// action? While it does, its table rows are the overlay, not the list its revision names: the disk copy is not written
    /// (Store.Lists) and a push is never replayed over it (Spotify.Library.Lists).</summary>
    internal static bool Waits(string uri) => Outbox.IsPending(uri, null) || (uri.StartsWith(PlaylistScheme, StringComparison.Ordinal) && Outbox.IsPending(LocalOf(uri), null));

    /// <summary>Lay the lane over the list as it stands (the snapshot). Only a COMPLETE list: a partial one gets it when its
    /// last page lands. True when the rows, the name or the description changed.</summary>
    static bool Apply(Scope scope, int parent, string uri)
    {
        EdgeTable<PlaylistTrackEdge> edges = scope.Edges.PlaylistTracks;
        if (edges.State(parent) != EdgeState.Complete) return false;
        string local = uri.StartsWith(PlaylistScheme, StringComparison.Ordinal) ? LocalOf(uri) : uri;
        var lane = new List<PendingAction>();
        foreach (PendingAction r in Outbox.Rows)
            if (r.State != ActionState.Failed && OutboxRules.IsListKind(r.Kind) && (r.Target == uri || r.Target == local)) lane.Add(r);
        if (lane.Count == 0) return false;

        ReadOnlySpan<int> targets = edges.Targets(parent);
        ReadOnlySpan<PlaylistTrackEdge> payload = edges.Payload(parent);
        int n = targets.Length;
        var items = new ListItem[n];
        for (int i = 0; i < n; i++)
        {
            PlaylistTrackEdge e = payload[i];
            string itemId = e.ItemId.IsEmpty ? "" : Entities.Strings.Resolve(e.ItemId);
            items[i] = new ListItem(itemId, MemberUri(scope, targets[i], e.Kind), i);
        }
        PlaylistTable playlists = scope.Playlists;
        string name = Entities.Strings.Resolve(playlists.Title[parent]), description = Entities.Strings.Resolve(playlists.Description[parent]);
        LaneView shown = OutboxRules.Overlay(new LaneView(items, name, description), lane);

        bool rows = shown.Items.Count != n;
        for (int i = 0; i < shown.Items.Count && !rows; i++) rows = shown.Items[i].Row != i;
        if (rows)
        {
            int m = shown.Items.Count;
            var outTargets = new int[m];
            var outPayload = new PlaylistTrackEdge[m];
            for (int i = 0; i < m; i++)
            {
                ListItem it = shown.Items[i];
                if (it.Row >= 0) { outTargets[i] = targets[it.Row]; outPayload[i] = payload[it.Row]; continue; }
                PendingAction add = AddOf(lane, it.ItemId);
                bool episode = it.Uri.StartsWith("spotify:episode:", StringComparison.Ordinal);
                outTargets[i] = episode ? scope.Episodes.Slot(it.Uri.AsSpan()) : scope.Tracks.Slot(it.Uri.AsSpan());
                outPayload[i] = new PlaylistTrackEdge(Entities.Intern(Encoding.UTF8.GetBytes(it.ItemId)), AddedAtOf(add), scope.MeSlot, 0, 0, 0, 0,
                    episode ? PlaylistItemKind.Episode : PlaylistItemKind.Track);
            }
            int total = Math.Max(m, edges.Total(parent) + m - n);
            s_applying = true;
            try { edges.Replace(parent, outTargets, outPayload, EdgeState.Complete, total); }
            finally { s_applying = false; }
            Entities.ForgetListRevision(scope, EdgeRelation.PlaylistTracks, parent);
            s_seen[parent] = "";
            new Playlist(parent).Refold();
        }

        bool head = false;
        if (shown.Name is { Length: > 0 } title && title != name)
        {
            playlists.SetText(ref playlists.Title, parent, Entities.Intern(Encoding.UTF8.GetBytes(title)));
            head = true;
        }
        if (shown.Description is { } text && text != description)
        {
            playlists.SetText(ref playlists.Description, parent, text.Length == 0 ? StringId.Empty : Entities.Intern(Encoding.UTF8.GetBytes(text)));
            head = true;
        }
        if (head) playlists.Bump(parent);
        if (rows || head)
            Log.Info("outbox", "overlay " + uri + ": " + lane.Count + " waiting over " + n + " rows -> " + shown.Items.Count + (head ? " (+head)" : ""));
        return rows || head;
    }

    /// <summary>The member's own uri, off the table its edge kind names (a mixed playlist's episode row indexes Episodes).</summary>
    static string MemberUri(Scope scope, int target, byte kind)
    {
        Table table = kind == PlaylistItemKind.Episode ? scope.Episodes : scope.Tracks;
        return target > Table.None && target < table.Count ? table.Id[target].Text : "";
    }

    /// <summary>The waiting add that put <paramref name="itemId"/> there (its copies are "id#c").</summary>
    static PendingAction AddOf(List<PendingAction> lane, string itemId)
    {
        int hash = itemId.IndexOf('#');
        string id = hash < 0 ? itemId : itemId[..hash];
        foreach (PendingAction r in lane)
            if (r.Kind == ActionKind.ListAdd && (r.Read().ItemId ?? r.Key) == id) return r;
        return lane[0];
    }

    static int AddedAtOf(PendingAction r)
    {
        long unix = r.CreatedAtUtcMs / 1000;
        return unix <= 0 ? 0 : unix >= int.MaxValue ? int.MaxValue : (int)unix;
    }
}
