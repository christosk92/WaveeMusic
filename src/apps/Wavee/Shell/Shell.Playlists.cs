// ── Shell/Shell.Playlists.cs — the user's playlists as a band's pivot and as the palette's playlists scope (the playlists pivot, 2026-11-29) ─────
//
// Role: CORE. Two surfaces list the user's playlists and must never disagree about which, in what order, or what a click does:
//
//   · THE PLAYLISTS PIVOT (`BandProps.Playlists`, Zune's "playlists" word): row 2 lists the playlists, led by the pinned ones, the most
//     recently played or the user's own order; a name opens its playlist with the pivot slide (Left / Right step to the neighbour), takes a
//     dropped song, and the pins it holds leave the band's pins (`OtherPins`), so a playlist has one home in the band.
//   · THE JUMP LAYER (the command palette's playlists scope, Ctrl+P, and the pivot's "all"): every playlist, filtered as the user types or
//     by an initial letter. One home per verb: it is a scope of the existing palette, not a second one. A structure whose capabilities ask
//     for it (`ShellCapabilities.PaletteLayer`, Zune) draws it as a layer over the window (`PaletteProps.Layer`, `IPlaylistJumpSession`);
//     the others list the playlists in the palette's own card (the card's session filters them while the scope is Playlists).
//
// THE LIST is the rootlist tree's playlists (folders flattened in place, a playlist the tree holds twice once), plus every pinned playlist the
// tree does not hold (a pin must stay reachable). Pinned means pinned where the band reads its pins (Home's Pinned group under Zune,
// `BandPinsSource`). It is rebuilt when the projection, the pins or the account move, and each order is sorted once per rebuild.
//
// THE KEY (Ctrl+P, `PlaylistJumpChord`) is the frame's chord; the shortcuts reference and a band's key hint read its words from the binding
// (`Settings.Shortcuts.ChordOf`), never from a string of their own.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee;

public static partial class Shell
{
    /// <summary>The key that opens the jump layer (the palette's playlists scope). Ctrl+P: no shell chord, page key or player key binds it.</summary>
    public static readonly KeyAccelerator PlaylistJumpChord = new(Keys.P, KeyModifiers.Ctrl);

    /// <summary>What the palette lists now (Ctrl+K: everything; Ctrl+P: the playlists).</summary>
    public static readonly Signal<PaletteScope> PaletteScopeNow = new(PaletteScope.All);

    /// <summary>The jump layer is open (a structure that draws the playlists scope as a layer, <c>ShellCapabilities.PaletteLayer</c>).</summary>
    public static readonly Signal<bool> PaletteLayerOpen = new(false);

    /// <summary>Close the palette, in either scope (Escape, a committed row).</summary>
    static void ClosePalette()
    {
        PaletteOpen.Value = false;
        PaletteLayerOpen.Value = false;
    }

    static IReadSignal<PaletteScope> ScopeSignal() => PaletteScopeNow;

    /// <summary>The card's placeholder for the scope in force. Tracked.</summary>
    static string PalettePlaceholder()
        => Loc.Get(PaletteScopeNow.Value == PaletteScope.Playlists ? Strings.Palette.Playlists.Placeholder : Strings.Palette.Placeholder);

    /// <summary>The jump layer's popup: over the whole window (the engine's "fill the container" placement), chrome-less (the structure's view draws
    /// the veil), light-dismissed and focus-trapped, wired to <see cref="PaletteLayerOpen"/>.</summary>
    static Element PlaylistLayer(Func<Element> content) => Popup.Create(
        new BoxEl { Width = 0f, Height = 0f, Shrink = 0f, HitTestVisible = false }, content,
        isOpen: PaletteLayerOpen,
        placement: FlyoutPlacement.Full,
        options: new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Raw));

    /// <summary>Open the palette straight into its playlists scope: the layer where the structure draws one, else the card.</summary>
    public static void OpenPlaylistJump()
    {
        PaletteScopeNow.Value = PaletteScope.Playlists;
        if (ShellCaps.Now.PaletteLayer)
        {
            PaletteOpen.Value = false;
            PaletteLayerOpen.Value = true;
        }
        else
        {
            PaletteOpen.Value = true;
        }
    }

    /// <summary>Ctrl+P: open the playlists scope, or close it when it is what is open.</summary>
    public static void TogglePlaylistJump()
    {
        bool open = PaletteScopeNow.Peek() == PaletteScope.Playlists && (PaletteOpen.Peek() || PaletteLayerOpen.Peek());
        if (!open) { OpenPlaylistJump(); return; }
        PaletteOpen.Value = false;
        PaletteLayerOpen.Value = false;
    }

    /// <summary>Ctrl+K: the palette's whole scope. From the jump layer it switches to the card; from the card's playlists scope it widens the card in place.</summary>
    public static void TogglePaletteAll()
    {
        if (PaletteLayerOpen.Peek())
        {
            PaletteLayerOpen.Value = false;
            PaletteScopeNow.Value = PaletteScope.All;
            PaletteOpen.Value = true;
            return;
        }
        if (PaletteOpen.Peek() && PaletteScopeNow.Peek() == PaletteScope.Playlists)
        {
            PaletteScopeNow.Value = PaletteScope.All;
            return;
        }
        if (!PaletteOpen.Peek()) PaletteScopeNow.Value = PaletteScope.All;
        PaletteOpen.Value = !PaletteOpen.Peek();
    }

    /// <summary>The user's playlists for the pivot and the jump layer. See the file header.</summary>
    public static class PlaylistList
    {
        /// <summary>One playlist of the list, with what both surfaces draw of it.</summary>
        internal sealed class Entry
        {
            public string Uri = "", Name = "", NameLower = "", Count = "";
            public string? Owner;
            public string? Image;
            public bool Pinned, CanEdit;
            public char Initial;
            public int Order, PinOrder = int.MaxValue;
            public long Played;
            public BandPlaylist? Band;
        }

        static readonly List<Entry> s_entries = new(64);
        static readonly Dictionary<string, Entry> s_byUri = new(StringComparer.Ordinal);
        static int s_revision = -1, s_pinsVersion = -1, s_epoch;
        static string s_account = "";
        static Theming.BandPinsSource s_source;
        static readonly List<Entry>[] s_sorted = [new(64), new(64), new(64)];
        static readonly IReadOnlyList<BandPlaylist>?[] s_ordered = new IReadOnlyList<BandPlaylist>?[3];
        static readonly int[] s_sortedEpoch = [-1, -1, -1];

        static Theming.BandPinsSource Source => ShellPolicy.Now.Home.BandPinsFrom;

        /// <summary>The list, rebuilt when the projection, the pins or the account moved. SUBSCRIBES the caller to all three.</summary>
        internal static List<Entry> Read()
        {
            var m = Sidebar.Model;
            _ = m.LibraryItems.Version.Value;
            _ = m.InputVersion.Value;
            _ = m.BinderEpoch.Value;
            var source = Source;
            int pins = source == Theming.BandPinsSource.Home ? HomeBoardStore.Instance.PinsVersion.Value : Sidebar.PinsVersion.Value;
            string account = Sidebar.AccountKey;
            int revision = m.Revision;
            if (revision == s_revision && pins == s_pinsVersion && source == s_source && string.Equals(account, s_account, StringComparison.Ordinal))
                return s_entries;
            s_revision = revision;
            s_pinsVersion = pins;
            s_source = source;
            s_account = account;
            Rebuild(m, source);
            s_epoch++;
            return s_entries;
        }

        static void Rebuild(NavModel m, Theming.BandPinsSource source)
        {
            s_entries.Clear();
            s_byUri.Clear();
            int order = 0;
            if (m.Rootlist is { } tree)
            {
                for (int i = 0; i < tree.Count; i++)
                {
                    var e = tree[i];
                    if (e.Kind != SidebarEntryKind.Playlist || e.Missing || e.Uri.Length == 0 || s_byUri.ContainsKey(e.Uri)) continue;
                    string name = e.Name.Length > 0 ? e.Name : HomePinVerbs.NameOf(SidebarPinId.PlaylistPrefix + e.Uri);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var entry = new Entry
                    {
                        Uri = e.Uri, Name = name, Played = e.LastPlayedMs, Order = order++, CanEdit = e.CanEdit,
                        Image = e.Cover.IsEmpty ? null : Entities.Strings.Resolve(e.Cover),
                        Owner = e.IsOwner ? null : e.Creator, Count = Sidebar.PaneText.SubtitleOf(in e) ?? "",
                    };
                    s_byUri[e.Uri] = entry;
                    s_entries.Add(entry);
                }
            }

            // The pinned playlists, in the pins' order; one the tree does not hold joins the list (a pin stays reachable).
            int pinAt = 0;
            void Pinned(string pinId, string nameHint, string coverHint)
            {
                if (!NavModel.IsPlaylistPin(pinId)) return;
                string uri = SidebarPinId.UriOf(pinId);
                if (uri.Length == 0) return;
                if (s_byUri.TryGetValue(uri, out var held))
                {
                    if (!held.Pinned) held.PinOrder = pinAt++;
                    held.Pinned = true;
                    return;
                }
                string name = nameHint.Length > 0 ? nameHint : HomePinVerbs.NameOf(pinId);
                if (string.IsNullOrWhiteSpace(name)) return;
                var entry = new Entry
                {
                    Uri = uri, Name = name, Pinned = true, PinOrder = pinAt++, Order = int.MaxValue / 2 + pinAt,
                    Image = coverHint.Length > 0 ? coverHint : null,
                };
                s_byUri[uri] = entry;
                s_entries.Add(entry);
            }
            if (source == Theming.BandPinsSource.Home)
            {
                var pins = HomeBoardStore.Instance.PinnedSources(int.MaxValue);
                for (int i = 0; i < pins.Count; i++) Pinned(pins[i].PinId, pins[i].NameHint, pins[i].CoverHint);
            }
            else
            {
                var pins = Sidebar.Pins;
                for (int i = 0; i < pins.Count; i++) Pinned(pins[i].Id, pins[i].Name, pins[i].Cover);
            }

            foreach (var e in s_entries)
            {
                e.NameLower = e.Name.ToLowerInvariant();
                e.Initial = InitialOf(e.Name);
            }
        }

        /// <summary>The letter the grid files a name under: its first letter (accents folded), '#' for a name that starts with anything else.</summary>
        public static char InitialOf(string name)
        {
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsWhiteSpace(c)) continue;
                if (c is >= 'a' and <= 'z') return c;
                if (c is >= 'A' and <= 'Z') return (char)(c + 32);
                string folded = c.ToString().Normalize(System.Text.NormalizationForm.FormD);
                char f = folded.Length > 0 ? char.ToLowerInvariant(folded[0]) : c;
                return f is >= 'a' and <= 'z' ? f : '#';
            }
            return '#';
        }

        /// <summary>The list in <paramref name="order"/>, sorted once per rebuild. SUBSCRIBES the caller as <see cref="Read"/>.</summary>
        internal static List<Entry> Sorted(BandPlaylistOrder order)
        {
            var all = Read();
            int at = (int)order;
            if (s_sortedEpoch[at] == s_epoch) return s_sorted[at];
            var list = s_sorted[at];
            list.Clear();
            list.AddRange(all);
            list.Sort(order switch
            {
                BandPlaylistOrder.Recent => static (a, b) => b.Played != a.Played ? b.Played.CompareTo(a.Played) : a.Order.CompareTo(b.Order),
                BandPlaylistOrder.MyOrder => static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.PinOrder.CompareTo(b.PinOrder),
                _ => static (a, b) => a.PinOrder != b.PinOrder ? a.PinOrder.CompareTo(b.PinOrder)
                    : b.Played != a.Played ? b.Played.CompareTo(a.Played) : a.Order.CompareTo(b.Order),
            });
            s_sortedEpoch[at] = s_epoch;
            s_ordered[at] = null;
            return list;
        }

        /// <summary>The band's rows in <paramref name="order"/> (<see cref="BandPlaylists.Items"/>): one instance per rebuild.</summary>
        public static IReadOnlyList<BandPlaylist> Items(BandPlaylistOrder order)
        {
            var sorted = Sorted(order);
            int at = (int)order;
            if (s_ordered[at] is { } built) return built;
            var rows = new BandPlaylist[sorted.Count];
            for (int i = 0; i < sorted.Count; i++) rows[i] = sorted[i].Band ??= BandOf(sorted[i]);
            s_ordered[at] = rows;
            return rows;
        }

        static BandPlaylist BandOf(Entry e)
        {
            string uri = e.Uri, name = e.Name;
            return new BandPlaylist(uri, name, e.Pinned, step => Open(uri, name, step), () => PlayingIs(uri))
            {
                Image = e.Image,
                Drop = e.CanEdit ? DropOf(uri, name) : null,
            };
        }

        /// <summary>A song (a track set) dropped on the playlist's name is added to it: the sidebar row's deposit, through the library seam.</summary>
        internal static DropTargetSpec DropOf(string uri, string name)
        {
            string caption = Drag.AddTo(name);
            return FluentGpu.Controls.Drop.Target<DragPayload>(Drag.Resource,
                accepts: p => Drag.TabAcceptsDeposit(uri, targetEditable: true, p.CanCopyTracks, p.SourcePlaylistUri, p.Uri),
                onDrop: (p, _) => Sidebar.Model.Drop(p, NavDropTarget.Playlist(uri, name)),
                caption: _ => caption,
                transparent: static p => !p.CanCopyTracks,
                visualPolicy: DropTargetVisualPolicy.Spotlight,
                spotlightWhen: static s => Drag.Unwrap(s.Payload) is { CanCopyTracks: true });
        }

        /// <summary>Open a playlist: a step to the next (<paramref name="step"/> &gt; 0) or previous one slides by the pivot's order; 0 is a top-level open.</summary>
        public static void Open(string uri, string name, int step)
        {
            var id = EntityUri.Parse(uri);
            if (!id.IsValid) return;
            var motion = step > 0 ? NavTransitionKind.PivotNext : step < 0 ? NavTransitionKind.PivotPrevious : NavTransitionKind.Top;
            GoTo(For(id, name), motion: motion);
        }

        static bool PlayingIs(string uri)
        {
            var m = Sidebar.Model;
            return m.ReadPlaying().Active && m.PlayingRelatesTo(uri);
        }

        /// <summary>The playing context is a playlist (the pivot word's dot). Tracked.</summary>
        public static bool PlayingAny()
            => Sidebar.Model.ReadPlaying().Active && Playback.ContextUri.Value is { IsEmpty: false } c && c.Kind == EntityKind.Playlist;

        /// <summary>The pivot word's click: the playlist the user played last (the playing context when it is one), else the first pinned, else the
        /// first of the tree. An empty tree opens Library's Playlists page, which has the create action.</summary>
        public static void OpenLast()
        {
            var context = Playback.ContextUri.Peek();
            if (!context.IsEmpty && context.Kind == EntityKind.Playlist)
            {
                string text = context.Text;
                string name = s_byUri.TryGetValue(text, out var known) ? known.Name : "";
                Open(text, name, 1);
                return;
            }
            var list = Sorted(BandPlaylistOrder.Recent);
            if (list.Count == 0) { GoTo(new Route(RouteKind.LibraryPlaylists)); return; }
            Entry pick = list[0];
            if (pick.Played == 0)
            {
                var pinned = Sorted(BandPlaylistOrder.PinnedThenRecent);
                if (pinned.Count > 0) pick = pinned[0];
            }
            Open(pick.Uri, pick.Name, 1);
        }

        /// <summary>Pin or unpin a playlist where the band reads its pins.</summary>
        public static void SetPinned(string uri, bool pinned)
        {
            string pinId = SidebarPinId.PlaylistPrefix + uri;
            string name = s_byUri.TryGetValue(uri, out var e) ? e.Name : HomePinVerbs.NameOf(pinId);
            if (Source == Theming.BandPinsSource.Home)
            {
                bool now = HomeBoardStore.Instance.IsPinned(pinId);
                if (pinned && !now) HomePinVerbs.Pin(pinId, name, e?.Image ?? "");
                else if (!pinned && now) HomePinVerbs.Unpin(pinId);
                return;
            }
            if (pinned && !Sidebar.IsPinned(pinId)) PinVerbs.Pin(pinId, name);
            else if (!pinned && Sidebar.IsPinned(pinId)) PinVerbs.Unpin(pinId);
        }

        static string? CurrentUriPeek() => Current.Peek() is { Kind: RouteKind.Playlist } r ? r.Subject.Text : null;

        /// <summary>The playlist the committed route opens (a click lights at once), or null. Tracked.</summary>
        public static string? CurrentUri() => Current.Value is { Kind: RouteKind.Playlist } r ? r.Subject.Text : null;

        /// <summary>The playlist whose page the band's row 2 shows (it follows the landing), or null. Tracked.</summary>
        public static string? OnScreenUri() => PageChromeChannel.OnScreenRoute() is { Kind: RouteKind.Playlist } r ? r.Subject.Text : null;

        /// <summary>The rootlist has answered (a failed ask counts: there is nothing coming to wait for). Tracked.</summary>
        public static bool Ready() => Sidebar.Model.Readiness.Value.Tree != NavReadiness.Pending;

        /// <summary>The jump key's words from its binding ("Ctrl P").</summary>
        public static string? JumpKeyWords() => Settings.Shortcuts.Words(Settings.Shortcuts.ChordOf(PlaylistJumpChord));

        /// <summary>The one record <see cref="BandProps.Playlists"/> carries.</summary>
        public static readonly BandPlaylists Band = new()
        {
            Items = Items,
            Ready = Ready,
            Current = CurrentUri,
            OnScreen = OnScreenUri,
            Playing = PlayingAny,
            OpenLast = OpenLast,
            OpenAll = OpenPlaylistJump,
            Create = static () => Sidebar.Model.CreatePlaylist(),
            JumpKey = JumpKeyWords,
            SetPinned = SetPinned,
            OtherPins = static () => Sidebar.Model.OtherBandPins(ShellCaps.PinCap(ShellCaps.Tracked), Source),
            // A track drag resting on the word opens the pivot, so its names can take the drop (the Zune desktop's spring-loaded drop targets).
            Spring = FluentGpu.Controls.Drop.Target<DragPayload>(Drag.Resource,
                springLoadOnly: true, springLoadMs: Drag.SpringLoadMs,
                onSpringLoad: static (_, _) => { if (CurrentUriPeek() is null) OpenLast(); },
                transparent: static p => !p.CanCopyTracks),
            Pump = static () =>
            {
                var m = Sidebar.Model;
                m.SyncAccount();
                m.Pump();
            },
        };

        // ══ the jump layer's session (and the card's playlists scope) ══════════════════════════════════════════════════

        /// <summary>One open jump layer over the list as it stood when it opened (pinned, then by when they last played).</summary>
        internal sealed class JumpSession : IPlaylistJumpSession
        {
            readonly List<Entry> _all;
            readonly List<Entry> _hits = new(64);
            readonly List<int> _match = new(64);
            readonly bool[] _letters = new bool[27];
            readonly List<Entry> _scratch = new(64);

            public JumpSession()
            {
                _all = new List<Entry>(Sorted(BandPlaylistOrder.PinnedThenRecent));
                for (int i = 0; i < _all.Count; i++)
                {
                    if (_all[i].Pinned) PinnedCount++;
                    _letters[LetterIndex(_all[i].Initial)] = true;
                }
            }

            static int LetterIndex(char c) => c is >= 'a' and <= 'z' ? c - 'a' + 1 : 0;

            public int Total => _all.Count;

            public int PinnedCount { get; }

            public int Filter(string query, char letter)
            {
                _hits.Clear();
                _match.Clear();
                string q = (query ?? "").Trim();
                MatchLength = q.Length;
                if (q.Length > 0)
                {
                    string ql = q.ToLowerInvariant();
                    // Names that start with the query first, then those that hold it, each in the list's own order.
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < _all.Count; i++)
                        {
                            int at = _all[i].NameLower.IndexOf(ql, StringComparison.Ordinal);
                            if (at < 0 || (pass == 0) != (at == 0)) continue;
                            _hits.Add(_all[i]);
                            _match.Add(at);
                        }
                    return _hits.Count;
                }
                if (letter != '\0')
                {
                    _scratch.Clear();
                    for (int i = 0; i < _all.Count; i++) if (_all[i].Initial == letter) _scratch.Add(_all[i]);
                    _scratch.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                    for (int i = 0; i < _scratch.Count; i++) { _hits.Add(_scratch[i]); _match.Add(-1); }
                    return _hits.Count;
                }
                for (int i = 0; i < _all.Count; i++) { _hits.Add(_all[i]); _match.Add(-1); }
                return _hits.Count;
            }

            public string NameAt(int index) => _hits[index].Name;

            public bool PinnedAt(int index) => _hits[index].Pinned;

            public string? OwnerAt(int index) => _hits[index].Owner is { Length: > 0 } o ? o : null;

            public string CountAt(int index) => _hits[index].Count;

            public int MatchAt(int index) => _match[index];

            public int MatchLength { get; private set; }

            public bool PlayingAt(int index) => PlayingIs(_hits[index].Uri);

            public bool HasLetter(char letter) => _letters[LetterIndex(letter == '#' ? '#' : char.ToLowerInvariant(letter))];

            public void Open(int index)
            {
                if ((uint)index >= (uint)_hits.Count) return;
                var e = _hits[index];
                Close();
                PlaylistList.Open(e.Uri, e.Name, 0);
            }

            public void Play(int index)
            {
                if ((uint)index >= (uint)_hits.Count) return;
                string uri = _hits[index].Uri;
                Close();
                Sidebar.Model.Play(uri);
            }

            public void Queue(int index)
            {
                if ((uint)index >= (uint)_hits.Count) return;
                var id = EntityUri.Parse(_hits[index].Uri);
                Close();
                if (id.IsValid) Actions.Services?.AddToQueue?.Invoke(id);
            }

            static void Close()
            {
                PaletteLayerOpen.Value = false;
                PaletteOpen.Value = false;
            }
        }
    }
}
