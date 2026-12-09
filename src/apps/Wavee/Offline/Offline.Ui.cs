// ── Offline/Offline.Ui.cs ────────────────────────────────────────────────────────────────────────────────────────────────
// OfflineUi: what the download UI reads from the inventory and the transfer board (a row's mark, a page's header state and
// its status line words, a collection's sidebar mark, the "just finished" note), and the verbs the header runs (Download,
// Remove download, Retry); DownloadMark, OfflineHeaderPhase, OfflineHeader
//
// Role: CORE (offline-app-behaviour-implementation.md section 14, M5: the UI on the inventory; the visuals concept's states,
// marks and places)
//
//   UI thread   every read here: TRACKED (it subscribes to `Offline.Inventory`, `Offline.VerdictVersion`, the transfer board's
//               version and the connectivity state), so a bound flip or a small mark component follows a change without a row
//               render. The per-inventory maps are rebuilt once per published version, on the first read after it.
//   any         the verbs post their work to the manager and return; their failures are logged and said once.
//
// THE PAGE'S COLLECTION. A provider's collection key is the page's catalogue uri (the owner design: provider-issued
// identifiers, persisted as is). A developer stand-in (`downloads do=standin page= collection=`) names another key for a page
// (the fixture's `fixture:playlist:12` for a loaded playlist), and a fixture collection linked to a page's rows
// (`offline do=link`) is found from the page's first row, so a fixture run drives the real page header.
//
// Q1 (outcome B, the default): a row only the playback cache holds keeps its ring mark online; offline the ring is hidden,
// because the cache does not play offline unless the provider says so (`Playability.CachePlaysOffline`).
//
// EPISODES (visuals concept 4.5, offline plan 14.4). An episode is the unit: its own single-episode collection, keyed by its item
// (a developer link's fixture item, else its uri). Its row button and its episode page's control read `HeaderOf(episode)`, offered
// only while the bound provider downloads episodes. Off downloads, Needs attention retries, Waiting / Downloading / Paused cancel
// (nothing stored to confirm), Downloaded asks first. A refused episode is Unavailable (the button is disabled at 0.45).
// With no provider bound nothing here is shown (Q1 outcome B, the no-provider state): every read answers Hidden / None.

using FluentGpu.Controls;
using FluentGpu.Localization;
using FluentGpu.Signals;

namespace Wavee;

/// <summary>A row's or a collection's download mark in the 14-DIP slot (visuals concept section 2), by rank: the slot shows one.</summary>
internal enum DownloadMark : byte
{
    /// <summary>Not downloaded: no mark.</summary>
    None = 0,
    /// <summary>Complete in the playback cache (the old "On this PC" ring), shown only where it can play.</summary>
    Cached,
    /// <summary>Queued: nothing fetched yet.</summary>
    Waiting,
    /// <summary>Blocked by a pause or a gate.</summary>
    Paused,
    /// <summary>Failed after retries, or the open found it damaged.</summary>
    Attention,
    /// <summary>Fetching: the ring is the progress.</summary>
    Downloading,
    /// <summary>Stored: the accent disc.</summary>
    Downloaded,
}

/// <summary>The header control's state (visuals concept section 1).</summary>
internal enum OfflineHeaderPhase : byte
{
    /// <summary>No provider offers downloads for this page: the control is not drawn.</summary>
    Hidden = 0,
    Off,
    Waiting,
    Downloading,
    Downloaded,
    /// <summary>The user paused it, or a gate holds it (<see cref="OfflineHeader.Reason"/> says which).</summary>
    Paused,
    Attention,
    /// <summary>An episode the provider refused (gone, region): the button is disabled.</summary>
    Unavailable,
}

/// <summary>A page's download state, every word chosen.</summary>
/// <param name="Label">The control's label: "Download", "Downloading 34%", "Waiting for Wi-Fi", "Downloaded", "Retry download".</param>
/// <param name="Caption">The status line's words ("5 of 12 · 40 MB of 96 MB"); "" for none.</param>
/// <param name="Fraction">0..1, the ring.</param>
internal readonly record struct OfflineHeader(OfflineHeaderPhase Phase, CollectionKey Key, int Ready, int Total, int Failed, long StoredBytes,
    long PlannedBytes, string Label, string Caption, float Fraction)
{
    public bool Shown => Phase != OfflineHeaderPhase.Hidden;
    public DownloadMark Mark => Phase switch
    {
        OfflineHeaderPhase.Waiting => DownloadMark.Waiting,
        OfflineHeaderPhase.Downloading => DownloadMark.Downloading,
        OfflineHeaderPhase.Downloaded => DownloadMark.Downloaded,
        OfflineHeaderPhase.Paused => DownloadMark.Paused,
        OfflineHeaderPhase.Attention => DownloadMark.Attention,
        _ => DownloadMark.None,
    };
}

/// <summary>The download UI's reads and verbs (see the file header).</summary>
internal static class OfflineUi
{
    const string Category = "offline-ui";

    // ══ rows ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>One row's facts in the published inventory: its best mark across every collection that holds it, and the
    /// acquisition whose transfer draws its ring.</summary>
    readonly record struct RowFacts(DownloadMark Mark, string Acquisition);

    static long s_rowsFrom = -1;
    static Dictionary<EntityId, RowFacts> s_rows = [];

    /// <summary>A row's download mark. <paramref name="cached"/> is the row's "on this PC" fact (the playback cache): it shows as
    /// <see cref="DownloadMark.Cached"/> only while the cache can play (online, or a provider that allows it offline: Q1). TRACKED.</summary>
    public static DownloadMark MarkOf(EntityId id, bool cached)
    {
        DownloadMark m = DownloadedMarkOf(id);
        if (m != DownloadMark.None) return m;
        if (!cached) return DownloadMark.None;
        return Playback.Playability.LocalOnlyTracked && !Playback.Playability.CachePlaysOffline ? DownloadMark.None : DownloadMark.Cached;
    }

    /// <summary>A track's mark (<see cref="MarkOf(EntityId, bool)"/> with its own cache fact). TRACKED.</summary>
    public static DownloadMark MarkOf(Track t, bool cached) => t.IsValid ? MarkOf(t.Id, cached) : DownloadMark.None;

    /// <summary>The inventory's mark for a row, without the cache. TRACKED.</summary>
    public static DownloadMark DownloadedMarkOf(EntityId id)
    {
        if (id.IsEmpty) return DownloadMark.None;
        var rows = Rows();
        return rows.Count != 0 && rows.TryGetValue(id, out RowFacts f) ? f.Mark : DownloadMark.None;
    }

    /// <summary>A downloading row's progress, 0..1, in <paramref name="steps"/> steps: the transfer's durable bytes, or its live
    /// figure while it runs. TRACKED (the board's structure, and the live slot's fraction while the row's transfer holds one);
    /// a caller quantises before it re-renders.</summary>
    public static float FractionOf(EntityId id, int steps)
    {
        var rows = Rows();
        if (rows.Count == 0 || !rows.TryGetValue(id, out RowFacts f) || f.Acquisition.Length == 0) return 0f;
        return Quantise(TransferFraction(f.Acquisition), steps);
    }

    static float Quantise(float v, int steps) => steps <= 0 ? v : MathF.Floor(Math.Clamp(v, 0f, 1f) * steps) / steps;

    /// <summary>The per-row map of the published inventory, rebuilt once per version on the UI thread. TRACKED.</summary>
    static Dictionary<EntityId, RowFacts> Rows()
    {
        OfflineInventory inv = Offline.Inventory.Value;
        _ = Offline.VerdictVersion.Value;                                     // a developer link maps items to rows afresh
        if (inv.Version == s_rowsFrom && s_rowsLinks == Offline.LinkCount) return s_rows;
        s_rowsFrom = inv.Version;
        s_rowsLinks = Offline.LinkCount;
        var next = new Dictionary<EntityId, RowFacts>();
        foreach (OfflineCollection c in inv.Collections)
            foreach (OfflineEntry e in c.Entries)
            {
                DownloadMark m = EntryMark(c, in e);
                if (m == DownloadMark.None) continue;
                EntityId row = Offline.RowOfItem(e.Item.Value);
                if (row.IsEmpty) continue;
                if (next.TryGetValue(row, out RowFacts had) && had.Mark >= m) continue;
                next[row] = new RowFacts(m, e.Acquisition.Value ?? "");
            }
        s_rows = next;
        return next;
    }

    static int s_rowsLinks = -1;

    /// <summary>One entry's mark (section 2): stored, moving, queued, paused, failed; an entry the provider refused has none.</summary>
    static DownloadMark EntryMark(OfflineCollection c, in OfflineEntry e)
    {
        if (e.Outcome != ItemOutcome.Available) return DownloadMark.None;
        switch (e.State)
        {
            case AssetState.Ready: return DownloadMark.Downloaded;
            case AssetState.Unavailable or AssetState.Retiring: return DownloadMark.None;
            case AssetState.Repair: return DownloadMark.Attention;
        }
        if (e.Failure.Length > 0 || TransferFailed(e.Acquisition.Value)) return DownloadMark.Attention;
        if (c.Paused) return DownloadMark.Paused;
        if (e.State == AssetState.Acquiring)
        {
            TransferRowFacts? t = TransferOf(e.Acquisition.Value);
            // Held by the user (Pause all, the group's Pause): Paused; held by a gate (Wi-Fi, space, the connection, power): Waiting.
            if (t is { } f && f.LiveSlot < 0 && f.Reason is BlockReason.PausedAll or BlockReason.PausedGroup) return DownloadMark.Paused;
            return t is { LiveSlot: >= 0 } ? DownloadMark.Downloading : DownloadMark.Waiting;
        }
        return DownloadMark.Waiting;
    }

    // ══ the transfer board, by acquisition ═════════════════════════════════════════════════════════════════════════

    static int s_boardFrom = -1;
    static Dictionary<string, int> s_boardIndex = new(StringComparer.Ordinal);

    /// <summary>The transfer row of an acquisition, or null. TRACKED (the board's version).</summary>
    static TransferRowFacts? TransferOf(string? acquisition)
    {
        if (string.IsNullOrEmpty(acquisition)) return null;
        TransferBoard board = Transfers.Board;
        int version = board.Version.Value;
        IReadOnlyList<TransferRowFacts> rows = board.Rows.Peek();
        if (version != s_boardFrom || s_boardIndex.Count > rows.Count)
        {
            s_boardFrom = version;
            var index = new Dictionary<string, int>(rows.Count, StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++) index[rows[i].Id] = i;
            s_boardIndex = index;
        }
        return s_boardIndex.TryGetValue(acquisition, out int at) && at < rows.Count ? rows[at] : null;
    }

    static bool TransferFailed(string? acquisition) => TransferOf(acquisition) is { State: (byte)TransferState.Failed };

    /// <summary>A transfer's fraction: the live slot's while it runs (TRACKED), else its durable bytes.</summary>
    static float TransferFraction(string acquisition)
    {
        if (TransferOf(acquisition) is not { } f) return 0f;
        if (f.LiveSlot >= 0 && f.LiveSlot < Transfers.Board.Live.Length) return Transfers.Board.Live[f.LiveSlot].Fraction.Value;
        return f.Length > 0 ? (float)Math.Clamp((double)f.DurableBytes / f.Length, 0d, 1d) : 0f;
    }

    // ══ pages ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The developer stand-ins: a page's collection key when it is not the page's own uri. UI thread.</summary>
    static readonly Dictionary<string, CollectionKey> s_standIns = new(StringComparer.Ordinal);
    /// <summary>The collection each page last resolved to (a link found from its rows), so Download after Remove saves it again.</summary>
    static readonly Dictionary<string, CollectionKey> s_resolved = new(StringComparer.Ordinal);

    /// <summary>Developer door (`downloads do=standin`): <paramref name="page"/>'s header saves <paramref name="collection"/>, and once
    /// its membership is read the collection's entries are linked to the page's rows (`offline do=link`). UI thread.</summary>
    public static void StandIn(EntityUri page, CollectionKey collection)
    {
        s_standIns[page.Text] = collection;
        s_resolved[page.Text] = collection;
        StandInsVersion.Value = StandInsVersion.Peek() + 1;
        Log.Info(Category, $"stand-in {page.Text} -> {collection}");
    }

    /// <summary>Bumped when a stand-in changes (the header re-reads).</summary>
    static readonly Signal<int> StandInsVersion = new(0);

    /// <summary>Does a page kind carry the header control? Playlists, albums and Liked Songs (shows: their episodes are the unit, M6;
    /// the show header has none, visuals concept 3).</summary>
    public static bool Carries(EntityKind kind) => kind is EntityKind.Playlist or EntityKind.Album or EntityKind.Collection;

    /// <summary>Does a page kind carry a download control of its own: a collection page's header, or an episode (its page's action
    /// row and its row's button)?</summary>
    public static bool CarriesControl(EntityKind kind) => Carries(kind) || kind == EntityKind.Episode;

    /// <summary>The bound provider downloads episodes (the episode buttons show). TRACKED (the provider's offer).</summary>
    public static bool EpisodesOffered
    {
        get
        {
            if (!Offline.ProviderDownloadsNow || Offline.Binding is not { } binding || Offline.Provider is not { } provider) return false;
            try { return provider.Capabilities(binding).Episodes; }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { return false; }
        }
    }

    /// <summary>The collection a page is: a stand-in, the page's own key when it is saved, a collection linked to its rows, else
    /// the page's own key (what Download saves). TRACKED.</summary>
    static CollectionKey KeyOf(EntityUri page, OfflineInventory inv)
    {
        _ = StandInsVersion.Value;
        string text = page.Text;
        if (s_standIns.TryGetValue(text, out CollectionKey standIn)) return standIn;
        var own = new CollectionKey(text);
        if (inv.Find(own) is not null) return own;
        if (LinkedCollection(page, inv) is { } linked)
        {
            s_resolved[text] = linked;
            return linked;
        }
        return s_resolved.TryGetValue(text, out CollectionKey last) ? last : own;
    }

    /// <summary>A saved collection whose first entry stands in for the page's first row (a developer link). UI thread.</summary>
    static CollectionKey? LinkedCollection(EntityUri page, OfflineInventory inv)
    {
        if (inv.Collections.Count == 0 || Offline.LinkCount == 0) return null;
        ReadOnlySpan<int> slots = Playback.Playability.SavedSlots(page.Id);
        if (slots.IsEmpty) return null;
        ItemKey first = Offline.ItemOf(new Track(slots[0]).Id);
        foreach (OfflineCollection c in inv.Collections)
            if (c.Entries.Count > 0 && c.Entries[0].Item.Value == first.Value) return c.Key;
        return null;
    }

    /// <summary>The header's state for <paramref name="page"/>, every word chosen. TRACKED (the inventory, the board, the provider's
    /// offer, the stand-ins).</summary>
    public static OfflineHeader HeaderOf(EntityUri page)
    {
        if (!page.IsValid) return default;
        if (page.Kind == EntityKind.Episode) return EpisodeHeader(page);
        if (!Carries(page.Kind) || !Offline.ProviderDownloadsNow) return default;
        OfflineInventory inv = Offline.Inventory.Value;
        CollectionKey key = KeyOf(page, inv);
        if (inv.Find(key) is not { } c)
            return new OfflineHeader(OfflineHeaderPhase.Off, key, 0, 0, 0, 0, 0, Loc.Get(Strings.Downloads.Control.Download), "", 0f);
        return CollectionHeader(c, key);
    }

    /// <summary>An episode's state: its single-episode collection (keyed by its item). TRACKED.</summary>
    static OfflineHeader EpisodeHeader(EntityUri episode)
    {
        if (!EpisodesOffered) return default;
        OfflineInventory inv = Offline.Inventory.Value;
        _ = Offline.VerdictVersion.Value;                                     // a developer link maps the row to another item
        var key = new CollectionKey(Offline.ItemOf(episode.Id).Value);
        if (inv.Find(key) is not { } c)
            return new OfflineHeader(OfflineHeaderPhase.Off, key, 0, 0, 0, 0, 0, Loc.Get(Strings.Downloads.Control.Download), "", 0f);
        string acquisition = "";
        long stored = 0, planned = 0;
        foreach (OfflineEntry e in c.Entries)
        {
            if (e.Outcome != ItemOutcome.Available || e.State == AssetState.Unavailable)
                return new OfflineHeader(OfflineHeaderPhase.Unavailable, key, 0, 0, 0, 0, 0, Loc.Get(Strings.Downloads.Episode.Unavailable), "", 0f);
            acquisition = e.Acquisition.Value ?? "";
            stored += e.StoredBytes;
            planned += Math.Max(e.LengthHint, e.StoredBytes);
        }
        OfflineHeader h = CollectionHeader(c, key);
        // One file: the ring and the percent are its bytes, not a count of one; the words are the episode's (no song counts).
        float fraction = h.Phase == OfflineHeaderPhase.Downloaded ? 1f : acquisition.Length > 0 ? TransferFraction(acquisition) : 0f;
        string size = Bytes(Math.Max(planned, c.PlannedBytes));
        return h.Phase switch
        {
            OfflineHeaderPhase.Downloading => h with
            {
                Fraction = fraction, Label = Strings.Downloads.Control.Downloading(Percent(fraction)),
                Caption = Strings.Downloads.Episode.DownloadingCaption(Bytes((long)(fraction * Math.Max(planned, c.PlannedBytes))), size),
            },
            OfflineHeaderPhase.Downloaded => h with { Fraction = 1f, Caption = Strings.Downloads.Episode.DownloadedCaption(size) },
            OfflineHeaderPhase.Waiting => h with { Fraction = 0f, Caption = h.Label },
            OfflineHeaderPhase.Paused => h with { Fraction = fraction, Caption = h.Label },
            OfflineHeaderPhase.Attention => h with { Fraction = 0f, Caption = FaultOf(c) },
            _ => h,
        };
    }

    /// <summary>A failed episode's reason ("File not found"), from its entry, else its transfer's fault; the generic words else.</summary>
    static string FaultOf(OfflineCollection c)
    {
        foreach (OfflineEntry e in c.Entries)
        {
            if (e.Failure.Length > 0) return e.Failure;
            if (TransferOf(e.Acquisition.Value) is { State: (byte)TransferState.Failed } f) return Downloads.FaultWords(f.LastFault);
        }
        return Loc.Get(Strings.Downloads.Fault.Unknown);
    }

    /// <summary>A saved collection's state (<see cref="HeaderOf"/> past the lookup). TRACKED (the board).</summary>
    static OfflineHeader CollectionHeader(OfflineCollection c, CollectionKey key)
    {

        int total = 0, failed = 0, running = 0;
        BlockReason gate = BlockReason.None;
        foreach (OfflineEntry e in c.Entries)
        {
            if (e.Outcome != ItemOutcome.Available || e.State == AssetState.Unavailable) continue;
            total++;
            if (e.State == AssetState.Ready) continue;
            if (e.State == AssetState.Repair || e.Failure.Length > 0) { failed++; continue; }
            if (TransferOf(e.Acquisition.Value) is { } f)
            {
                if (f.State == (byte)TransferState.Failed) failed++;
                else if (f.LiveSlot >= 0) running++;
                else if (f.Reason is not (BlockReason.None or BlockReason.Queued) && gate == BlockReason.None) gate = f.Reason;
            }
        }
        int ready = c.Ready;
        long planned = Math.Max(c.PlannedBytes, c.StoredBytes);
        float fraction = total > 0 ? (float)ready / total : 0f;
        string of = Strings.Downloads.Control.Of(ready, total);
        string size = Bytes(planned);

        if (c.State == OfflineCollectionState.Paused)
            return Make(OfflineHeaderPhase.Paused, Loc.Get(Strings.Downloads.Chip.Paused), Strings.Downloads.Control.PausedCaption(Loc.Get(Strings.Downloads.Chip.Paused), of));
        if (c.State is OfflineCollectionState.Downloaded or OfflineCollectionState.Partial && failed == 0)
            return Make(OfflineHeaderPhase.Downloaded, Loc.Get(Strings.Downloads.Control.Downloaded),
                Strings.Downloads.Control.DownloadedCaption(ready, size));
        if (failed > 0 && running == 0)
            return Make(OfflineHeaderPhase.Attention, Loc.Get(Strings.Downloads.Control.Retry), Strings.Downloads.Control.FailedCaption(failed, of));
        if (running == 0 && gate != BlockReason.None)
        {
            string waitFor = WaitWords(gate);
            // The user's pause says Paused (pause bars); a gate's wait says what it waits for, with the Waiting clock.
            OfflineHeaderPhase held = gate is BlockReason.PausedAll or BlockReason.PausedGroup ? OfflineHeaderPhase.Paused : OfflineHeaderPhase.Waiting;
            return Make(held, waitFor, Strings.Downloads.Control.PausedCaption(waitFor, of));
        }
        if (c.State is OfflineCollectionState.Reading or OfflineCollectionState.Waiting || running == 0 && ready == 0)
            return Make(OfflineHeaderPhase.Waiting, Loc.Get(Strings.Downloads.Chip.Waiting),
                total > 0 ? Strings.Downloads.Control.WaitingCaption(total, size) : Loc.Get(Strings.Downloads.Chip.Waiting));
        return Make(OfflineHeaderPhase.Downloading, Strings.Downloads.Control.Downloading(Percent(fraction)),
            Strings.Downloads.Control.DownloadingCaption(of, Bytes(c.StoredBytes), size));

        OfflineHeader Make(OfflineHeaderPhase phase, string label, string caption)
            => new(phase, key, ready, total, failed, c.StoredBytes, planned, label, caption, fraction);
    }

    /// <summary>What a gate's wait is called on the header ("Waiting for Wi-Fi", "Waiting for space", "Waiting for connection").</summary>
    static string WaitWords(BlockReason gate) => gate switch
    {
        BlockReason.Metered => Loc.Get(Strings.Downloads.Control.WaitWifi),
        BlockReason.Storage => Loc.Get(Strings.Downloads.Control.WaitSpace),
        BlockReason.Offline or BlockReason.CaptivePortal or BlockReason.HostDown => Loc.Get(Strings.Downloads.Control.WaitNetwork),
        BlockReason.PausedAll or BlockReason.PausedGroup => Loc.Get(Strings.Downloads.Chip.Paused),
        BlockReason.OnBattery or BlockReason.BatterySaver => Loc.Get(Strings.Downloads.Control.WaitPower),
        _ => Loc.Get(Strings.Downloads.Chip.Waiting),
    };

    static int Percent(float fraction) => Math.Clamp((int)MathF.Floor(fraction * 100f), 0, 100);

    static string Bytes(long bytes) => TransferText.Bytes(TransferRules.BytesKey(Math.Max(0, bytes)));

    /// <summary>The longest label the control can wear ("Downloading 100%"): the width it reserves in every state.</summary>
    public static IEnumerable<string> LabelsForWidth()
    {
        yield return Loc.Get(Strings.Downloads.Control.Download);
        yield return Strings.Downloads.Control.Downloading(100);
        yield return Loc.Get(Strings.Downloads.Control.Downloaded);
        yield return Loc.Get(Strings.Downloads.Control.Retry);
        yield return Loc.Get(Strings.Downloads.Control.WaitWifi);
        yield return Loc.Get(Strings.Downloads.Control.WaitSpace);
        yield return Loc.Get(Strings.Downloads.Control.WaitNetwork);   // "Waiting for connection", the widest in en-US
        yield return Loc.Get(Strings.Downloads.Control.WaitPower);
        yield return Loc.Get(Strings.Downloads.Chip.Paused);
        yield return Loc.Get(Strings.Downloads.Chip.Waiting);
    }

    /// <summary>The detail status line's download reading (10.4, priority 4). TRACKED.</summary>
    public static bool StatusOf(EntityUri subject, out Detail.StatusSegment segment)
    {
        segment = default;
        OfflineHeader h = HeaderOf(subject);
        if (h.Phase is OfflineHeaderPhase.Hidden or OfflineHeaderPhase.Off || h.Caption.Length == 0) return false;
        segment = new Detail.StatusSegment(Detail.StatusPriority.Download, h.Caption,
            Tone: h.Phase == OfflineHeaderPhase.Attention ? Detail.StatusTone.Attention : Detail.StatusTone.Quiet);
        return true;
    }

    // ══ collections (the sidebar, the Downloads page) ═══════════════════════════════════════════════════════════════

    /// <summary>The mark of a library row's collection: its uri saved, or a stand-in or link for it. TRACKED.</summary>
    public static DownloadMark CollectionMark(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return DownloadMark.None;
        EntityUri page = new(EntityId.Parse(uri.AsSpan()));
        if (!page.IsValid || !Carries(page.Kind)) return DownloadMark.None;
        OfflineHeader h = HeaderOf(page);
        return h.Phase == OfflineHeaderPhase.Off ? DownloadMark.None : h.Mark;
    }

    /// <summary>The bound provider downloads, so a "Downloaded" filter has something to answer (TRACKED: the binding and its offer).</summary>
    public static bool DownloadsOffered => Offline.ProviderDownloadsNow;

    /// <summary>Does a library row's collection have a download, whatever its state (waiting, moving, paused, done or failed)? The library's
    /// "Downloaded" chip counts and filters by it (board Library: "the chip counts every collection with a download, whatever its state").
    /// TRACKED on the inventory's structure, the stand-ins and the links only: never on a transfer's live figures, so a list reading it does
    /// not re-render while bytes move.</summary>
    public static bool HasDownload(string uri)
    {
        if (string.IsNullOrEmpty(uri) || !Offline.ProviderDownloadsNow) return false;
        EntityUri page = new(EntityId.Parse(uri.AsSpan()));
        if (!page.IsValid || !Carries(page.Kind)) return false;
        OfflineInventory inv = Offline.Inventory.Value;
        return inv.Collections.Count != 0 && inv.Find(KeyOf(page, inv)) is not null;
    }

    /// <summary>A collection's ring fraction (its ready share). TRACKED.</summary>
    public static float CollectionFraction(string uri, int steps)
    {
        if (string.IsNullOrEmpty(uri)) return 0f;
        EntityUri page = new(EntityId.Parse(uri.AsSpan()));
        return page.IsValid ? Quantise(HeaderOf(page).Fraction, steps) : 0f;
    }

    // ══ the verbs ════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Download: save the page's collection at the provider's default quality. A stand-in is linked to the page's rows
    /// once its membership is read. UI thread.</summary>
    public static void Download(EntityUri page)
    {
        OfflineHeader h = HeaderOf(page);
        if (!h.Shown || !h.Key.IsValid || Offline.Binding is not { } binding || Offline.Provider is not { } provider) return;
        OfflineQuality quality;
        try { quality = provider.Capabilities(binding).DefaultQuality; }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { quality = OfflineQuality.Normal; }
        CollectionKey key = h.Key;
        // A stand-in links to the page's rows once the inventory shows its membership (LinkPending, on the inventory's own watch).
        // An episode's key is its item: a developer link already maps it.
        if (page.Kind != EntityKind.Episode && !string.Equals(key.Value, page.Text, StringComparison.Ordinal)) s_pendingLinks[key.Value] = page;
        _ = Run("download", () => Offline.Downloads.SaveAsync(key, quality, CancellationToken.None).AsTask());
    }

    static readonly Dictionary<string, EntityUri> s_pendingLinks = new(StringComparer.Ordinal);   // UI thread: collection -> page

    /// <summary>Link each stand-in saved from a page header to that page's rows, the first inventory that holds its membership. UI thread.</summary>
    static void LinkPending(OfflineInventory inv)
    {
        if (s_pendingLinks.Count == 0) return;
        foreach (OfflineCollection c in inv.Collections)
        {
            if (c.Entries.Count == 0 || !s_pendingLinks.Remove(c.Key.Value, out EntityUri page)) continue;
            try { Offline.LinkCollection(c.Key, page.Id); }
            catch (InvalidOperationException ex) { Log.Warn(Category, "stand-in link: " + ex.Message); }
        }
    }

    /// <summary>Remove download: the collection's assets retire (their files go once no reader holds them). UI thread.</summary>
    public static void Remove(EntityUri page)
    {
        OfflineHeader h = HeaderOf(page);
        if (h.Phase is OfflineHeaderPhase.Hidden or OfflineHeaderPhase.Off or OfflineHeaderPhase.Unavailable) return;
        CollectionKey key = h.Key;
        _ = Run("remove", () => Offline.Downloads.RemoveAsync(key, CancellationToken.None).AsTask());
    }

    /// <summary>Pause or resume a saved collection (the Downloads page's group verb): its transfers hold, its header says Paused. UI thread.</summary>
    public static void SetPaused(CollectionKey key, bool paused)
        => _ = Run(paused ? "pause" : "resume", () => Offline.Downloads.SetPausedAsync(key, paused, CancellationToken.None).AsTask());

    /// <summary>The saved collection a transfer group is ("offline:" + key), or null for a group the offline manager does not own. UI thread.</summary>
    public static CollectionKey? CollectionOfGroup(string groupId)
    {
        if (Offline.Binding is null || !groupId.StartsWith("offline:", StringComparison.Ordinal)) return null;
        string key = groupId["offline:".Length..];
        return Offline.Current.Find(new CollectionKey(key)) is null ? null : new CollectionKey(key);
    }

    /// <summary>Retry download: the collection's failed items are due again. UI thread.</summary>
    public static void Retry(EntityUri page)
    {
        OfflineHeader h = HeaderOf(page);
        if (h.Phase != OfflineHeaderPhase.Attention) return;
        CollectionKey key = h.Key;
        _ = Run("retry", () => Offline.Downloads.RetryAsync(key, CancellationToken.None).AsTask());
    }

    /// <summary>The header's press: Download when off, Retry when it needs attention; other states open the remove confirm
    /// (the caller's flyout). An episode that is not stored yet (Waiting, Downloading, Paused) cancels at once: nothing on this PC
    /// to confirm. Unavailable does nothing. Returns true when the press was the whole verb.</summary>
    public static bool Press(EntityUri page)
    {
        switch (HeaderOf(page).Phase)
        {
            case OfflineHeaderPhase.Off: Download(page); return true;
            case OfflineHeaderPhase.Attention: Retry(page); return true;
            case OfflineHeaderPhase.Unavailable or OfflineHeaderPhase.Hidden: return true;
            case OfflineHeaderPhase.Waiting or OfflineHeaderPhase.Downloading or OfflineHeaderPhase.Paused when page.Kind == EntityKind.Episode:
                Remove(page);
                return true;
            default: return false;
        }
    }

    /// <summary>The confirm's words: "Remove download?" and "50 songs · 412 MB will be deleted from this PC.". UI thread.</summary>
    public static (string Title, string Text) RemoveWords(EntityUri page)
    {
        OfflineHeader h = HeaderOf(page);
        if (page.Kind == EntityKind.Episode)
            return (Loc.Get(Strings.Downloads.Control.RemoveTitle), Strings.Downloads.Episode.RemoveText(Bytes(h.StoredBytes)));
        return (Loc.Get(Strings.Downloads.Control.RemoveTitle), Strings.Downloads.Control.RemoveText(h.Total, Bytes(h.StoredBytes)));
    }

    static async Task Run(string what, Func<Task> work)
    {
        try { await work().ConfigureAwait(false); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            Log.Warn(Category, what + ": " + ex.Message);
            Offline.Post(() => Notify.Say(Loc.Get(Strings.Downloads.Control.Failed), InfoBarSeverity.Warning));
        }
    }

    // ══ the indicator's "just finished" note (visuals 4b) ════════════════════════════════════════════════════════════

    /// <summary>The newest collection that reached Downloaded in this process, its words ("Downloaded · 12 songs"), and when. UI
    /// thread; the indicator shows it for <see cref="FinishedMs"/> and then returns to Idle.</summary>
    public static readonly Signal<string> Finished = new("");

    /// <summary>How long the note stands.</summary>
    public const int FinishedMs = 4000;

    static readonly Dictionary<string, OfflineCollectionState> s_seen = new(StringComparer.Ordinal);
    static long s_seenFrom = -1;
    static int s_finishedSeq;

    /// <summary>Compare the inventory with the last one seen: a collection that turned Downloaded posts the note. Called by the
    /// indicator's projection on each published inventory (UI thread). Untracked writes.</summary>
    public static void NoteInventory(OfflineInventory inv)
    {
        LinkPending(inv);
        if (inv.Version == s_seenFrom) return;
        bool first = s_seenFrom < 0;
        s_seenFrom = inv.Version;
        string? note = null;
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (OfflineCollection c in inv.Collections)
        {
            live.Add(c.Key.Value);
            bool was = s_seen.TryGetValue(c.Key.Value, out OfflineCollectionState before);
            s_seen[c.Key.Value] = c.State;
            if (!first && c.State == OfflineCollectionState.Downloaded && (!was || before != OfflineCollectionState.Downloaded) && c.Ready > 0)
                note = c.Kind == "episode" ? Strings.Downloads.Control.FinishedEpisodes(c.Ready) : Strings.Downloads.Control.Finished(c.Ready);
        }
        foreach (string k in s_seen.Keys.Where(k => !live.Contains(k)).ToList()) s_seen.Remove(k);
        if (note is null) return;
        int seq = ++s_finishedSeq;
        Finished.Value = note;
        _ = Task.Delay(FinishedMs).ContinueWith(_ => Offline.Post(() => { if (seq == s_finishedSeq) Finished.Value = ""; }), TaskScheduler.Default);
    }

    /// <summary>Stage the note (`downloads do=finished`), as a collection finishing would. UI thread.</summary>
    public static void StageFinished(int songs)
    {
        int seq = ++s_finishedSeq;
        Finished.Value = songs > 0 ? Strings.Downloads.Control.Finished(songs) : "";
        if (songs > 0) _ = Task.Delay(FinishedMs).ContinueWith(_ => Offline.Post(() => { if (seq == s_finishedSeq) Finished.Value = ""; }), TaskScheduler.Default);
    }

    /// <summary>Hold the note until cleared (a picture's stage). UI thread.</summary>
    public static void HoldFinished(int songs)
    {
        ++s_finishedSeq;
        Finished.Value = songs > 0 ? Strings.Downloads.Control.Finished(songs) : "";
    }
}

internal static partial class Offline
{
    /// <summary>How many developer links stand now (a row map keyed on them is rebuilt when it changes). Any thread.</summary>
    internal static int LinkCount => s_entityOfItem.Count;

    /// <summary>The row an item key is (a developer link, else its catalogue uri). UI thread.</summary>
    internal static EntityId RowOfItem(string item) => EntityOfItem(item);
}
