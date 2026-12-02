// ── Entities/Playlist.Filters.cs ─────────────────────────────────────────────────────────────────────────────────────
// a playlist's own filter chips: the server's pills, the lensed read behind one, and the rows it shows
//
// Role: CORE
//
// Some lists carry their own views (Your Top Songs 2026: "Performances", "Discoveries", "New music", "Timeline", "Deep cuts"). The
// list's attributes name them in `filter_pill_metadata` (JSON: `filter_pills_enabled` and `filter_pill_info[]` of id, localized_text,
// description, applied), kept on the playlist row as the server sent it (PlaylistTable.FilterPills). A chip is applied by reading the
// list again with `spotify-apply-lenses: {id},auto` (Api.ListLensRoute; capture-verified 2026-12: the answer marks that pill
// `applied:true`, adds `selected_chip_description`, and carries the chip's rows).
//
// THE LENSED ANSWER IS NEVER THE LIST. It carries the SAME revision as the plain list and a shorter membership, so folding it through
// the PlaylistRead path would replace the list and stamp it current. It is decoded here into track uris and shown through its own
// table source (LensRows) while the chip is on; nothing is committed, persisted or written to the list. Reordering, removing and
// dropping onto the list are off while a chip is on (the rows' indexes are not the list's).
//
// UI thread in and out; the read runs on the api threads (Library.Net, as Smart reorder's harmonize read does).

using System.Runtime.InteropServices;
using System.Text.Json;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

/// <summary>One of a list's filter chips: its lens id, its label and the server's one-line description of it.</summary>
public readonly record struct ListFilter(string Id, string Label, string Description);

public static class ListFilters
{
    static int s_cachedId = -1;
    static ListFilter[] s_cached = [];

    /// <summary>The chips <paramref name="p"/> offers, in the server's order; empty when it offers none (or turned them off). UI thread:
    /// the last answer is kept per text id, so a page that asks every render parses once.</summary>
    public static ListFilter[] Of(Playlist p)
    {
        if (!p.IsValid) return [];
        var id = p.FilterPillsId;
        if (id.IsEmpty) return [];
        if (s_cachedId == id.Value) return s_cached;
        var parsed = Parse(Entities.Strings.Resolve(id));
        s_cachedId = id.Value;
        s_cached = parsed;
        return parsed;
    }

    /// <summary><c>filter_pill_metadata</c> → its chips (an id the header cannot carry, or a chip without a label, is left out). PURE.</summary>
    public static ListFilter[] Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return [];
            if (root.TryGetProperty("filter_pills_enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) return [];
            if (!root.TryGetProperty("filter_pill_info", out var info) || info.ValueKind != JsonValueKind.Array) return [];
            var list = new List<ListFilter>(info.GetArrayLength());
            foreach (var pill in info.EnumerateArray())
            {
                string? pillId = Text(pill, "id"), label = Text(pill, "localized_text");
                if (!SafeLens(pillId) || string.IsNullOrWhiteSpace(label)) continue;
                list.Add(new ListFilter(pillId!, label.Trim(), Text(pill, "description")?.Trim() ?? ""));
            }
            return list.ToArray();
        }
        catch (JsonException) { return []; }
    }

    /// <summary>Is the pill <paramref name="lens"/> marked applied in this <c>filter_pill_metadata</c>? PURE.</summary>
    public static bool Applied(string? json, string lens)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("filter_pill_info", out var info) || info.ValueKind != JsonValueKind.Array) return false;
            foreach (var pill in info.EnumerateArray())
                if (Text(pill, "id") == lens && pill.TryGetProperty("applied", out var applied) && applied.ValueKind == JsonValueKind.True)
                    return true;
            return false;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>A lens id the header may carry as is: 1-64 of <c>[a-z0-9_-]</c> (the pills seen are <c>deep_cuts</c>, <c>new_music</c>).
    /// Anything else is left out rather than escaped: a comma would name a second lens.</summary>
    public static bool SafeLens(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        foreach (char c in id)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or >= 'A' and <= 'Z')) return false;
        return true;
    }

    static string? Text(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A lensed list answer (<c>SelectedListContent</c>) → the track uris of its rows in order, and whether the answer applied
    /// <paramref name="lens"/>. Other members (a podcast chapter, an episode) are left out: the chip's view is a song list. PURE.</summary>
    public static List<string> LensedTracks(ReadOnlySpan<byte> selectedListContent, string lens, out bool applied)
    {
        applied = false;
        var uris = new List<string>();
        ReadOnlySpan<byte> attributes = default, contents = default;
        for (var r = new Spotify.Decode.ProtoReader(selectedListContent); r.Next();)
        {
            if (r.Field == 3 && r.Wire == 2) attributes = r.Bytes();
            else if (r.Field == 5 && r.Wire == 2) contents = r.Bytes();
            else r.Skip();
        }
        for (var a = new Spotify.Decode.ProtoReader(attributes); a.Next();)
        {
            if (a.Field != 12 || a.Wire != 2) { a.Skip(); continue; }
            a.Message().Fields(1, 2, out var key, out var value);
            if (Spotify.Decode.Is(key, "filter_pill_metadata")) applied = Applied(System.Text.Encoding.UTF8.GetString(value), lens);
        }
        for (var c = new Spotify.Decode.ProtoReader(contents); c.Next();)
        {
            if (c.Field != 3 || c.Wire != 2) { c.Skip(); continue; }
            var uri = c.Message().Bytes(1);
            if (uri.StartsWith("spotify:track:"u8)) uris.Add(System.Text.Encoding.UTF8.GetString(uri));
        }
        return uris;
    }

    // ── the read ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>How a chip's read ended.</summary>
    public enum Outcome : byte { Landed, Failed, NotApplied }

    /// <summary>Read <paramref name="p"/> through the chip <paramref name="lens"/>. <paramref name="done"/> (UI thread) gets the chip's track
    /// uris when the answer applied it. Nothing is folded.</summary>
    public static void Read(Playlist p, string lens, Action<Outcome, List<string>?> done)
    {
        if (!p.IsValid || !SafeLens(lens)) { done(Outcome.Failed, null); return; }
        string id = new(EntityUri.IdOf(p.Uri.Text.AsSpan()));
        var net = Spotify.Library.Net;
        if (!net.Run(() =>
            {
                Spotify.Api.Result r = net.PlaylistLens(id, lens);
                bool applied = false;
                List<string>? uris = r.Ok && r.Length > 0 ? LensedTracks(r.Bytes, lens, out applied) : null;
                var outcome = !r.Ok || uris is null ? Outcome.Failed : !applied ? Outcome.NotApplied : Outcome.Landed;
                Log.Info("playlist", "filter read lens=" + lens + " status=" + r.Status + " reply=" + r.Length + "B applied=" + applied
                                     + " tracks=" + (uris?.Count ?? 0));
                Spotify.Post(() => done(outcome, outcome == Outcome.Landed ? uris : null));
            }))
            done(Outcome.Failed, null);
    }
}

/// <summary>The chip strip's state on one playlist page: which chip is on, its read, and the rows it brought. UI thread.</summary>
internal sealed class ListFilterSession
{
    readonly Signal<string?> _selected = new(null);
    /// <summary>Moves on every change of what the chip view shows (a pick, a landing, a failure): the source's version.</summary>
    readonly Signal<uint> _version = new(0);
    Playlist _p;
    int[] _slots = [];
    EdgeState _state = EdgeState.Unknown;
    uint _token;
    readonly LensRows _rows;

    /// <summary>"All" (or the chip that is on, clicked again): the plain list.</summary>
    public readonly Action Clear;
    /// <summary>A chip's label was clicked (null: back to the plain list).</summary>
    public readonly Action<string?> SelectLabel;

    public ListFilterSession()
    {
        _rows = new LensRows(this);
        Clear = () => Select(null);
        SelectLabel = label => Select(IdOfLabel(label));
    }

    /// <summary>The page shows <paramref name="p"/> now: another playlist starts on its plain list. Called from an effect, never a render.</summary>
    public void Bind(Playlist p)
    {
        if (p.Slot == _p.Slot && p.IsValid == _p.IsValid) return;
        _p = p;
        Reset(null);
    }

    /// <summary>The chip that is on, or null. A tracked read.</summary>
    public string? Selected => _selected.Value;

    /// <summary>The rows to show while a chip is on, else null. A tracked read: the page swaps its table's source on it.</summary>
    public Track.TableSource? Source => _selected.Value is null ? null : _rows;

    /// <summary>The selected chip's label (the strip's selection is by label), or null.</summary>
    public string? SelectedLabel(ListFilter[] filters)
    {
        string? id = _selected.Value;
        if (id is null) return null;
        foreach (var f in filters) if (f.Id == id) return f.Label;
        return null;
    }

    /// <summary>The selected chip's caption: its description and, once its rows landed, how many ("Live versions of your top songs · 6 songs"). Null
    /// with no chip on; never null with one on (the line holds its room from the click on, so the rows never move when the count lands). A tracked read.</summary>
    public string? Caption(ListFilter[] filters)
    {
        string? id = _selected.Value;
        _ = _version.Value;
        if (id is null) return null;
        string description = "";
        foreach (var f in filters) if (f.Id == id) { description = f.Description; break; }
        if (_state != EdgeState.Complete) return description;
        string count = Strings.Detail.SongCount(_slots.Length);
        return description.Length > 0 ? description + " · " + count : count;
    }

    string? IdOfLabel(string? label)
    {
        if (label is null) return null;
        foreach (var f in ListFilters.Of(_p)) if (f.Label == label) return f.Id;
        return null;
    }

    void Select(string? id)
    {
        if (id == _selected.Peek()) id = null;   // the chip that is on, clicked again
        Reset(id);
        if (id is null) return;
        Load(id);
    }

    void Reset(string? id)
    {
        _token++;
        _slots = [];
        _state = EdgeState.Unknown;
        _selected.Value = id;
        _version.Value = _version.Peek() + 1;
    }

    void Load(string id)
    {
        var p = _p;
        uint token = _token;
        ListFilters.Read(p, id, (outcome, uris) =>
        {
            if (token != _token) return;   // another chip, another list, or All since
            if (outcome != ListFilters.Outcome.Landed || uris is null)
            {
                _state = EdgeState.Failed;
            }
            else
            {
                var slots = new int[uris.Count];
                int n = 0;
                foreach (var uri in uris)
                {
                    var t = Entities.Track(EntityUri.Parse(uri));
                    if (t.IsValid) slots[n++] = t.Slot;
                }
                _slots = n == slots.Length ? slots : slots[..n];
                _state = EdgeState.Complete;
                if (n > 0)
                    Entities.Ensure(MemoryMarshal.Cast<int, Track>(_slots.AsSpan()), TrackFields.Row | TrackFields.Audio | TrackFields.Tags | TrackFields.Video);
            }
            _version.Value = _version.Peek() + 1;
        });
    }

    /// <summary>The chip's rows as a table source: its own order, no list facts (no date, no adder, no row notes), the playlist as the
    /// play context. Never a move or remove host.</summary>
    sealed class LensRows(ListFilterSession session) : Track.TableSource
    {
        readonly ListFilterSession _s = session;

        public override EntityUri Context => _s._p.Uri;
        public override int Count => _s._slots.Length;
        public override int Total => _s._slots.Length;
        public override EdgeState State => _s._state;
        public override uint Version => _s._version.Peek();
        public override Track At(int index)
        {
            var slots = _s._slots;
            return (uint)index < (uint)slots.Length ? new Track(slots[index]) : default;
        }
        public override bool HasVideo => CachedVideo(_s._slots, Version);
        public override void Subscribe()
        {
            _ = Entities.ScopeEpoch.Value;
            _ = _s._version.Value;
        }
        /// <summary>The Failed panel's Retry: the same chip, read again.</summary>
        internal override void Retry()
        {
            if (_s._selected.Peek() is { } id) { _s.Reset(id); _s.Load(id); }
        }
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
}

internal sealed record ListChipBarProps(ListFilterSession Session, Playlist Playlist, Func<bool> HasNotes);

/// <summary>The list filter bar's CORE HALF: the playlist's chips, the Notes toggle when its rows carry notes, and the selected chip's caption, as the
/// structure's list filter bar draws them (<c>List.FilterBar</c>: the toggle, "All" then the chips, selection by label, a re-tap clears). Every chip has
/// evidence (the server offers only chips that have rows).</summary>
internal sealed class ListChipBar : Component
{
    public override Element Render()
    {
        var p = UseProps<ListChipBarProps>();
        var live = UseContext(Track.TableLiveSlot);
        _ = Entities.ScopeEpoch.Value;
        _ = Entities.Current.Playlists.Changed.Value;   // the chips ride the playlist row
        var filters = ListFilters.Of(p.Playlist);
        var titles = new string[filters.Length];
        var descriptions = new string[filters.Length];
        for (int i = 0; i < titles.Length; i++) { titles[i] = filters[i].Label; descriptions[i] = filters[i].Description; }
        // The Notes toggle is the Settings dial itself (one writer), as the list menu's is; a list whose rows carry no notes offers none.
        bool? notesOn = p.HasNotes() ? TableColumnsPref.Notes() : null;
        return ViewSlots.View(Theming.Contracts.ViewKeys.ListFilterBar, new Theming.Contracts.ListFilterBarProps
        {
            Titles = titles,
            Descriptions = descriptions,
            Selected = p.Session.SelectedLabel(filters),
            ScrollKey = "list-chips:" + p.Playlist.Slot,
            Inline = live?.InlineChips ?? false,
            SelectAll = p.Session.Clear,
            Select = p.Session.SelectLabel,
            NotesOn = notesOn,
            ToggleNotes = notesOn is bool on ? () => SettingsSpec.Dial("appearance.rowNotes").WriteToggle(!on, SettingsSurfaces.TrackListMenu) : null,
            Caption = p.Session.Caption(filters),
        });
    }
}
