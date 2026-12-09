// ── Entities/User.Page.Playlists.Master.cs — the playlists library as master-detail (themes P5 Z7; Z-Library-Playlists*) ───────────────────────
//
// A structure that draws the playlists page as the board does asks for it with `LibraryTierPolicy.PlaylistsMasterDetail`: the rootlist GROUPED (made by you, made for you,
// followed; a folder and its children stay together) beside the picked playlist's pane (its cover, who made it, the verbs, then its songs as the shared embedded table). The list is
// the same data the flat page reads (`Sidebar.Model.Rootlist`, the cover, the subtitle words, the persisted folder expansion), so the two pictures never disagree. Core-drawn in the
// active style's roles, like the flat page. A structure that does not ask (Classic) keeps the flat list exactly as it was.
//
// THE PANE is a small core host (`PlaylistPane`): it asks for the playlist's identity, opens its list through the one open rule (`ListOpen.Open`, the surface the page uses), asks
// for the rows it shows, and hands the embedded table a playlist source with the same deposit and reorder actions as the detail page.

using System.Runtime.InteropServices;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Reconciler;
using FluentGpu.Scene;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee;

public readonly partial struct User
{
    /// <summary>The master-detail's numbers: the list column per content tier, the gap, the pane's cover, the group label's slot.</summary>
    public static class LibraryPlaylistsMasterRules
    {
        public const string ListColumnKey = "library-playlists-master-list", PaneKey = "library-playlists-master-pane", GroupPrefix = "library-playlists-group:";

        /// <summary>The grouped list's scroll-restore key (composed under the tab's <c>Shell.PageScrollScope</c>).</summary>
        public const string ScrollKey = "library-playlists:master";

        /// <summary>The list column's width at Small / Standard / Huge (the boards' 240 / 340 / 380) and the gap to the pane.</summary>
        public const float ListSmall = 240f, ListStandard = 340f, ListHuge = 380f, GapSmall = 24f, GapStandard = 40f;

        /// <summary>The pane's cover edge, its gap to the words, the verb row's top, the title slot.</summary>
        public const float HeadH = 28f, BodyGap = 16f, Cover = 150f, CoverGap = 20f, VerbsTop = 12f, HeaderBottom = 12f;

        /// <summary>The head's find field: its rest width, the floor it narrows to on a narrow page (its placeholder still whole), the magnifier and its gap.</summary>
        public const float FindW = 160f, FindMinW = 112f, FindGlyph = 14f, FindGap = 8f;

        /// <summary>The selected row's plate corner is the cover role's; a group label's slot is a row high so the list keeps one pitch.</summary>
        public const int Groups = 3;
    }

    /// <summary>Which group a rootlist entry stands under: made by you (yours, and the folders), made for you (Spotify's), followed (the rest).</summary>
    static int PlaylistGroupOf(in SidebarLibraryEntry e) => e.Kind == SidebarEntryKind.Folder ? 0
        : e.Flavor switch { SidebarPlaylistFlavor.ByYou => 0, SidebarPlaylistFlavor.BySpotify => 1, _ => 2 };

    sealed partial class LibraryPlaylistsPage
    {
        /// <summary>The picked playlist's entry id, PERSISTED like every library kind's selection (<c>library.playlists.selected</c>, seeded here so
        /// frame one is the saved pick): a page the keep-alive evicted, or a new launch, comes back on the playlist the user left.</summary>
        readonly Signal<string> _picked = new(Platform.Settings.Get(Platform.Keys.LibrarySelected(PersistKind)));
        readonly Signal<string> _find = new("");
        /// <summary>The find field's width: its rest, or what its slot leaves it on a narrow page (value-gated, from the slot's measure).</summary>
        readonly Signal<float> _findW = new(LibraryPlaylistsMasterRules.FindW);
        readonly Action<RectF> _measureFind;

        void MeasureFind(RectF r)
        {
            float w = MathF.Max(LibraryPlaylistsMasterRules.FindMinW, r.W - LibraryPlaylistsMasterRules.FindGlyph - LibraryPlaylistsMasterRules.FindGap);
            if (MathF.Abs(w - _findW.Peek()) > 0.5f) _findW.Value = w;
        }
        /// <summary>Huge's group labels are the 22 light heading (the board), narrower tiers' the small tertiary word.</summary>
        bool _bigGroups;
        /// <summary>The page's sort word (a <see cref="SidebarLibrarySort"/> code: recents, recently added, alphabetical, custom order), persisted like every library sort.</summary>
        readonly Signal<int> _sort = new(Platform.Settings.Get(Platform.Keys.LibrarySort("playlists")));
        readonly List<SidebarLibraryEntry> _grouped = new(64);
        readonly List<int> _groupHeads = new(4);

        /// <summary>The visible rows grouped by provenance: every group's rows in the rootlist's own order, a folder's children following it (they take its group). Group
        /// heads are returned as the index in <see cref="_grouped"/> they stand before (-1 entries are never stored).</summary>
        void Group()
        {
            _grouped.Clear();
            _groupHeads.Clear();
            var sort = (SidebarLibrarySort)Math.Clamp(_sort.Value, 0, (int)SidebarLibrarySort.CustomOrder);
            for (int g = 0; g < LibraryPlaylistsMasterRules.Groups; g++)
            {
                int start = _grouped.Count;
                // A block is a top-level entry and its folder's children; the sort word orders the blocks by their head.
                var blocks = new List<List<SidebarLibraryEntry>>();
                int current = -1;
                for (int i = 0; i < _rows.Count; i++)
                {
                    var e = _rows[i];
                    if (e.Depth == 0) current = PlaylistGroupOf(in e);
                    if (current != g) continue;
                    if (e.Depth == 0 || blocks.Count == 0) blocks.Add(new List<SidebarLibraryEntry>(2));
                    blocks[^1].Add(e);
                }
                blocks.Sort((a, b) => CompareBlocks(sort, a[0], b[0]));
                foreach (var block in blocks) _grouped.AddRange(block);
                _groupHeads.Add(_grouped.Count > start ? start : -1);
            }
        }

        static int CompareBlocks(SidebarLibrarySort sort, in SidebarLibraryEntry a, in SidebarLibraryEntry b)
        {
            int c = sort switch
            {
                SidebarLibrarySort.Alphabetical => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
                SidebarLibrarySort.RecentlyAdded => b.SortStamp.CompareTo(a.SortStamp),
                SidebarLibrarySort.CustomOrder => a.SourceOrder.CompareTo(b.SourceOrder),
                _ => b.LastVisitedTicksUtc.CompareTo(a.LastVisitedTicksUtc),
            };
            return c != 0 ? c : a.SourceOrder.CompareTo(b.SourceOrder);
        }

        static readonly SidebarLibrarySort[] s_sortWords =
            [SidebarLibrarySort.Recents, SidebarLibrarySort.RecentlyAdded, SidebarLibrarySort.Alphabetical, SidebarLibrarySort.CustomOrder];

        /// <summary>The sort's two forms (the words, the button) cross-fade as one declared swap while their slot eases its width, so what follows slides.</summary>
        static readonly EnterExit s_sortSwap = SwapFamilies.Declare("Library.Playlists.SortSwap", new EnterExit(Opacity: 0f, Active: true));

        /// <summary>The page's two arrangements (the one-column list, the master-detail) cross-fade on a crossing: one declared swap, opacity only.</summary>
        static readonly EnterExit s_armFade = SwapFamilies.Declare("Library.Playlists.Arm", new EnterExit(Opacity: 0f, Active: true));

        static readonly LayoutTransition s_armSwap = new(TransitionChannels.Opacity, MotionTok.ContentResize.ToDynamics(),
            Enter: s_armFade, Exit: s_armFade, ExitDynamics: MotionTok.ContentResize.ToDynamics());

        static readonly LayoutTransition s_sortSlotResize = new(TransitionChannels.Size, MotionTok.ContentResize.ToDynamics(), Size: SizeMode.Reflow);

        /// <summary>A declared width that a tier changes (the gutters, the list column, the gap): it eases through real layout on the content-resize motion.</summary>
        static readonly LayoutTransition s_columnResize = new(TransitionChannels.Size, MotionTok.ContentResize.ToDynamics(), Size: SizeMode.Reflow, Axes: SizeAxes.Width);

        /// <summary>An empty strut <paramref name="width"/> wide whose width eases (a page gutter, the gap beside the list column).</summary>
        static BoxEl EasedStrut(float width) => new() { Width = width, Shrink = 0f, HitTestVisible = false, Animate = s_columnResize };

        /// <summary>Picks a sort word and persists it like every library sort.</summary>
        static void PickSort(Signal<int> sort, SidebarLibrarySort word)
        {
            sort.Value = (int)word;
            Platform.Settings.Set(Platform.Keys.LibrarySort("playlists"), (int)word);
        }

        /// <summary>The board's head: "sort" and its four words (the lit one primary), or under the layout ladder's pane rung the sort as ONE button (Z-Library-Playlists-Small:
        /// the lit word and a chevron opening the words as a radio menu), then the two create words, then the "Downloaded" chip (only while something is
        /// downloaded: it takes the spacer's room, so nothing before it moves), the find field and the count at the end.</summary>
        Element MasterHead(NavModel model, string count, bool sortMenu, Element? chip = null)
        {
            // The slot's ONE child is an unkeyed column holding the keyed form: a slot's lone child reconciles in place (its key ignored), a children list matches by
            // key, so the leaving form exits and the entering one enters.
            Element form = sortMenu
                ? Embed.Comp(new SortButtonProps(_sort), static () => new SortButton()) with { Key = "library-playlists-sort-button" }
                : SortWords();
            var kids = new List<Element>(7)
            {
                new BoxEl
                {
                    Key = "library-playlists-sort-slot", Direction = 1, MinWidth = 0f, Shrink = 0f, MinHeight = LibraryPlaylistsMasterRules.HeadH, Animate = s_sortSlotResize,
                    Children = [new BoxEl { Direction = 1, MinWidth = 0f, Children = [form with { Enter = s_sortSwap, Exit = s_sortSwap }] }],
                },
                Word(LibraryPlaylistsRules.NewPlaylistKey, Loc.Get(Strings.Sidebar.CreatePlaylistTooltip), () => model.CreatePlaylist(null, true)),
                Word(LibraryPlaylistsRules.NewFolderKey, Loc.Get(Strings.Sidebar.CreateFolder), () => model.CreateFolder(null)),
                new BoxEl { Grow = 1f, MinWidth = 0f },
            };
            if (chip is not null) kids.Add(chip);
            kids.AddRange(new Element[]
            {
                // The find field is the head's give: it rests at its width and narrows toward its floor where the head would run past a narrow Small page (the
                // magnifier and the field follow the slot the row leaves it).
                new BoxEl
                {
                    Key = "library-playlists-find", Direction = 0, AlignItems = FlexAlign.Center, Gap = LibraryPlaylistsMasterRules.FindGap, Height = LibraryPlaylistsMasterRules.HeadH,
                    Basis = LibraryPlaylistsMasterRules.FindGlyph + LibraryPlaylistsMasterRules.FindGap + LibraryPlaylistsMasterRules.FindW, Shrink = 1f,
                    MinWidth = LibraryPlaylistsMasterRules.FindGlyph + LibraryPlaylistsMasterRules.FindGap + LibraryPlaylistsMasterRules.FindMinW,
                    OnBoundsChanged = _measureFind,
                    Children =
                    [
                        Icon(Icons.Search, LibraryPlaylistsMasterRules.FindGlyph, Tok.TextTertiary),
                        Embed.Comp(new FindFieldProps(_find, _findW), static () => new FindField()),
                    ],
                },
                R.Type.DenseMeta("") with { Text = Prop.Of(() => count + Detail.LibraryStamp.Current()), Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
            });
            return new BoxEl
            {
                Direction = 0, Height = LibraryPlaylistsMasterRules.HeadH, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = 24f, MinWidth = 0f, Children = kids.ToArray(),
            };
        }

        /// <summary>The find field at the width its slot leaves it (the slot's measured width less the magnifier).</summary>
        sealed record FindFieldProps(Signal<string> Find, IReadSignal<float> Width);

        sealed class FindField : Component
        {
            public override Element Render()
            {
                var (find, width) = UseProps<FindFieldProps>();
                return TextBox.Create(find, options: new TextBox.TextBoxOptions
                {
                    Placeholder = Strings.Theme.Zune.Collection.Library.FindIn(Loc.Get(Strings.Sidebar.Playlists).ToLower(System.Globalization.CultureInfo.CurrentCulture)),
                    Width = width.Value, Height = LibraryPlaylistsMasterRules.HeadH,
                });
            }
        }

        /// <summary>"sort by" and the four words, the lit one primary.</summary>
        BoxEl SortWords()
        {
            int current = _sort.Value;
            var sort = _sort;
            var kids = new List<Element>(5)
            {
                R.Type.DenseMeta(Loc.Get(Strings.Library.SortBy)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
            };
            foreach (var word in s_sortWords)
            {
                var w = word;
                bool on = (int)w == current;
                kids.Add(new BoxEl
                {
                    Key = "library-playlists-sort:" + (int)w, Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Height = LibraryPlaylistsMasterRules.HeadH,
                    Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false,
                    OnClick = () => PickSort(sort, w),
                    Children =
                    [
                        R.Type.DenseMeta(Loc.Get(SidebarLibraryHeadRules.SortKey(w))) with
                        {
                            Color = on ? Tok.TextPrimary : Tok.TextSecondary, HoverColor = Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1, Wrap = TextWrap.NoWrap,
                        },
                    ],
                });
            }
            return new BoxEl
            {
                Key = "library-playlists-sort-words", Direction = 0, AlignItems = FlexAlign.Center, Gap = 24f, MinWidth = 0f, Shrink = 0f, Height = LibraryPlaylistsMasterRules.HeadH,
                Children = kids.ToArray(),
            };
        }

        /// <summary>The page's sort signal (the button reads it, so the lit word follows it).</summary>
        sealed record SortButtonProps(Signal<int> Sort);

        /// <summary>The sort as ONE button (the board's "recently played ▾"): the lit word and a chevron, opening the four words as a radio menu.</summary>
        sealed class SortButton : Component
        {
            NodeHandle _anchor;
            OverlayHandle? _handle;

            public override Element Render()
            {
                var sort = UseProps<SortButtonProps>().Sort;
                var overlay = UseContext(Overlay.Service);
                var current = (SidebarLibrarySort)Math.Clamp(sort.Value, 0, (int)SidebarLibrarySort.CustomOrder);

                void Flyout()
                {
                    if (Controls.IsNullOverlay(overlay)) return;
                    if (_handle is { IsOpen: true } open) { open.Close(); return; }
                    _handle = overlay.Open(
                        () => _anchor,
                        () => MenuFlyout.Create(Items(sort), () => _handle?.Close(), size: OverlayFit.MenuSize),
                        FlyoutPlacement.BottomEdgeAlignedLeft,
                        new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = false });
                    _handle.ClosedAction = () => _handle = null;
                }

                return new BoxEl
                {
                    Key = "library-playlists-sort", Direction = 0, AlignItems = FlexAlign.Center, Gap = 4f, Shrink = 0f, Height = LibraryPlaylistsMasterRules.HeadH,
                    Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, OnClick = Flyout, OnRealized = h => _anchor = h,
                    Children =
                    [
                        R.Type.DenseMeta(Loc.Get(SidebarLibraryHeadRules.SortKey(current))) with
                        {
                            Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1, Wrap = TextWrap.NoWrap,
                        },
                        Icon(Icons.ChevronDown, 10f, Tok.TextTertiary),
                    ],
                };
            }

            static IReadOnlyList<MenuFlyoutItem> Items(Signal<int> sort)
            {
                var items = new MenuFlyoutItem[s_sortWords.Length];
                int active = sort.Peek();
                for (int i = 0; i < items.Length; i++)
                {
                    var w = s_sortWords[i];
                    items[i] = MenuFlyoutItem.RadioItem(Loc.Get(SidebarLibraryHeadRules.SortKey(w)), (int)w == active, () => PickSort(sort, w));
                }
                return items;
            }
        }

        string PickedKey()
        {
            string key = _picked.Value;
            for (int i = 0; i < _grouped.Count; i++) if (Pickable(_grouped[i]) && _grouped[i].Id == key) return key;
            for (int i = 0; i < _grouped.Count; i++) if (Pickable(_grouped[i])) return _grouped[i].Id;
            return "";
        }

        /// <summary>Can the pane show this entry? A playlist, not a folder, and not the AI DJ: the DJ is a station with no rows of its own
        /// (Entities/Dj.Page.cs), so its row OPENS the DJ page (the one the DJ's route draws everywhere else) instead of standing in the pane as a
        /// list that cannot load.</summary>
        static bool Pickable(in SidebarLibraryEntry e) => !e.IsFolder && !IsDjEntry(in e);

        /// <summary>Is <paramref name="e"/> the AI DJ's list (the one test the DJ's route makes, <see cref="DjScreen.Is"/>)?</summary>
        static bool IsDjEntry(in SidebarLibraryEntry e) => e.Kind == SidebarEntryKind.Playlist && e.Uri.Length > 0 && DjScreen.Is(EntityUri.Parse(e.Uri));

        /// <summary>A pick: the pane shows it and the selection persists (<see cref="_picked"/>).</summary>
        void Pick(string id)
        {
            _picked.Value = id;
            Platform.Settings.Set(Platform.Keys.LibrarySelected(PersistKind), id);
        }

        /// <summary>The persisted key segment of this page's selection (<c>library.playlists.*</c>, beside its sort).</summary>
        const string PersistKind = "playlists";

        /// <summary>The master-detail body under the head: the grouped list column, the pane.</summary>
        Element Master(NavModel model, float listW, float gap)
        {
            _bigGroups = listW >= LibraryPlaylistsMasterRules.ListHuge;
            Group();
            string picked = PickedKey();
            // The list's items: a group label, then its rows (every item one row high, so the virtual list keeps one pitch).
            var items = new List<(int Group, int Index)>(_grouped.Count + LibraryPlaylistsMasterRules.Groups);
            for (int g = 0; g < _groupHeads.Count; g++)
            {
                if (_groupHeads[g] < 0) continue;
                items.Add((g, -1));
                int end = g + 1 < _groupHeads.Count ? NextHead(g + 1) : _grouped.Count;
                for (int i = _groupHeads[g]; i < end; i++) items.Add((g, i));
            }
            var snapshot = items.ToArray();
            var grouped = _grouped.ToArray();
            var overlay = _overlay;
            Element list = new VirtualListEl
            {
                ItemCount = snapshot.Length,
                ItemLayout = new StackVirtualLayout(LibraryPlaylistsRules.RowH),
                RenderItem = i => (uint)i < (uint)snapshot.Length ? Item(model, snapshot[i], grouped, picked, overlay) : new BoxEl(),
                KeyOf = i => (uint)i < (uint)snapshot.Length
                    ? (snapshot[i].Index < 0 ? LibraryPlaylistsMasterRules.GroupPrefix + snapshot[i].Group : grouped[snapshot[i].Index].Id)
                    : i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Grow = 1f, Shrink = 1f, MinHeight = 0f, AlignSelf = FlexAlign.Stretch,
                // Keyed: a row keeps its node when the rootlist changes under it (a delete, a create, a move) instead of the positional
                // diff handing a playlist row's node to a group label, whose shape differs.
                KeyedIdentity = true,
                // The list's place comes back with the page (a Back after the keep-alive let it go, a new launch), as every library list's does: keyed
                // under the tab's scroll scope, one key per arrangement (the grouped list's items are not the flat list's).
                ScrollKey = _scrollScope + LibraryPlaylistsMasterRules.ScrollKey,
            } with { Key = LibraryPlaylistsRules.ListKey };

            Element pane = picked.Length == 0
                ? new BoxEl { Key = LibraryPlaylistsMasterRules.PaneKey, Grow = 1f, Basis = 0f }
                : new BoxEl
                {
                    Key = LibraryPlaylistsMasterRules.PaneKey, Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
                    Children = [Embed.Comp(new PlaylistPaneProps(EntryOf(picked)), static () => new PlaylistPane()) with { Key = "playlist-pane:" + picked }],
                };
            // The list column's width (240 / 340 / 380 by tier) and the gap (24 / 40) ease through real layout, so a crossing slides the pane beside them
            // instead of stepping it; the gap is a strut (a Gap cannot ease).
            // Basis 0: the body takes the height the page leaves it, never its content's. On its content's basis the pane's placeholder (a table not yet a
            // scroller, every row laid out) stretched both columns past the page while a list loaded and dropped them back at once when its rows landed.
            return new BoxEl
            {
                Direction = 0, Grow = 1f, Basis = 0f, MinHeight = 0f, MinWidth = 0f, AlignItems = FlexAlign.Stretch, Margin = new Edges4(0f, LibraryPlaylistsMasterRules.BodyGap, 0f, 0f),
                Children =
                [
                    new BoxEl
                    {
                        Key = LibraryPlaylistsMasterRules.ListColumnKey, Direction = 1, Width = listW, Shrink = 0f, MinHeight = 0f, ClipToBounds = true,
                        Animate = s_columnResize, Children = [list],
                    },
                    EasedStrut(gap),
                    pane,
                ],
            };
        }

        int NextHead(int from)
        {
            for (int g = from; g < _groupHeads.Count; g++) if (_groupHeads[g] >= 0) return _groupHeads[g];
            return _grouped.Count;
        }

        SidebarLibraryEntry EntryOf(string id)
        {
            for (int i = 0; i < _grouped.Count; i++) if (_grouped[i].Id == id) return _grouped[i];
            return default;
        }

        Element Item(NavModel model, (int Group, int Index) item, SidebarLibraryEntry[] grouped, string picked, IOverlayService? overlay)
        {
            if (item.Index < 0)
                return new BoxEl
                {
                    Direction = 0, Height = LibraryPlaylistsRules.RowH, AlignItems = FlexAlign.End, Padding = new Edges4(0f, 0f, 0f, 8f), HitTestVisible = false,
                    Children =
                    [
                        _bigGroups
                            ? R.Type.QuickplayHead(GroupLabel(item.Group)) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap }
                            : R.Type.MicroMeta(GroupLabel(item.Group)) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap },
                    ],
                };
            var e = grouped[item.Index];
            // The AI DJ is a station, not a list: its row opens the DJ's page (its route draws it, Playlist.PageFor), never the pane.
            if (IsDjEntry(in e))
            {
                string route = e.RouteKey ?? "", name = e.Name;
                return MasterRow(model, in e, selected: false, pick: () => { if (route.Length > 0) model.Navigate(route, name); }, press: null, overlay: null);
            }
            string id = e.Id, uri = e.Uri;
            // The press opens the list (PlaylistPane.Open): a list never opened this session is read back from the disk while the button is down,
            // so the pane the release mounts finds its rows on hand instead of standing on its placeholder for the few frames that read takes.
            return MasterRow(model, in e, selected: !e.IsFolder && id == picked, pick: () => Pick(id),
                press: e.IsFolder ? null : () => PlaylistPane.Open(uri), overlay);
        }

        static string GroupLabel(int group) => group switch
        {
            0 => Loc.Get(Strings.Library.PlaylistGroup.MadeByYou),
            1 => Loc.Get(Strings.Library.PlaylistGroup.MadeForYou),
            _ => Loc.Get(Strings.Library.PlaylistGroup.Followed),
        };

        /// <summary>One row of the grouped list. With <paramref name="overlay"/>, its right-click opens the row's menu (<see cref="Sidebar.PaneView.LibraryMenu"/>).</summary>
        static Element MasterRow(NavModel model, in SidebarLibraryEntry e, bool selected, Action pick, Action? press, IOverlayService? overlay)
        {
            bool folder = e.IsFolder;
            string id = e.Id, name = e.Name, folderId = e.FolderId;
            bool open = folder && Sidebar.IsFolderExpanded(folderId);
            string? sub = Sidebar.PaneText.SubtitleOf(in e);
            Element title = name.Length > 0
                ? R.Type.TrackTitle(name) with { Color = selected ? Tok.AccentTextPrimary : Tok.TextPrimary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f }
                : Controls.PendingBar(160f, 14f);
            var words = new List<Element>(2) { title };
            if (sub is { Length: > 0 })
                words.Add(R.Type.MicroMeta(sub) with { Color = Tok.TextTertiary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f });
            var kids = new List<Element>(3)
            {
                Sidebar.Cover.ForEntry(in e, LibraryPlaylistsRules.Art),
                new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = 1f, Children = words.ToArray() },
            };
            if (folder) kids.Add(Icon(open ? Icons.ChevronDown : Icons.ChevronRight, 12f, Tok.TextTertiary));
            var row = new BoxEl
            {
                Key = LibraryPlaylistsRules.RowPrefix + id, Direction = 0, Height = LibraryPlaylistsRules.RowH, AlignItems = FlexAlign.Center,
                Gap = LibraryPlaylistsRules.ArtGap, MinWidth = 0f, Corners = R.Shape.All(ShapeRole.Cover),
                Fill = selected ? Tok.FillSubtleTertiary : ColorF.Transparent,
                // The art leads on the column's line, under the group label (Z-Library-Playlists: both at the gutter); the selected plate starts there too.
                Padding = new Edges4(e.Depth * LibraryPlaylistsRules.Indent, 0f, 8f, 0f),
                Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true,
                OnClick = folder ? () => model.ToggleFolder(folderId) : pick,
                OnPointerPressed = press is null ? null : args => { if (args.Button == 0) press(); },
                DropTarget = e.CanEdit ? Shell.PlaylistList.DropOf(e.Uri, name) : null,
                Children = kids.ToArray(),
            }.Interactive(Interaction.Subtle);
            if (overlay is null || Controls.IsNullOverlay(overlay)) return row;
            var entry = e;
            return row.WithContextMenu(overlay, () => Sidebar.PaneView.LibraryMenu(in entry, overlay));
        }
    }

    // ══ THE PANE ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The picked playlist's rootlist entry (its name, cover, owner words, uri). Equality by id: a re-push of the same playlist is not a new pane.</summary>
    sealed record PlaylistPaneProps(SidebarLibraryEntry Entry)
    {
        public bool Equals(PlaylistPaneProps? o) => o is not null && Entry.Id == o.Entry.Id && Entry.Name == o.Entry.Name && Entry.ChildCount == o.Entry.ChildCount;
        public override int GetHashCode() => HashCode.Combine(Entry.Id, Entry.Name, Entry.ChildCount);
    }

    sealed class PlaylistPane : Component
    {
        static readonly Track.TableProfile s_profile = Track.TableProfile.From(Detail.Config.Playlist with { Heart = HeartMode.None, Recommendations = false });

        int _slot = Table.None;
        readonly Track.TableProfile _profile;

        public PlaylistPane()
        {
            _profile = s_profile with
            {
                Editable = () => new Playlist(_slot) is { IsValid: true, Editable: true },
                Deposit = (payload, at) => Playlist.DepositTracks(new Playlist(_slot), payload, at),
                MoveRows = (rows, at) => Spotify.PlaylistEdits.MoveRows(new Playlist(_slot), rows, at),
            };
        }

        public override Element Render()
        {
            var e = UseProps<PlaylistPaneProps>().Entry;
            uint epoch = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Playlists.Changed.Value; _ = scope.Edges.PlaylistTracks.Changed.Value; _ = scope.Tracks.Changed.Value;
            _slot = e.Uri.Length > 0 && scope.Playlists.TryGetSlot(EntityId.Parse(e.Uri), out int s) ? s : Table.None;
            UseEffect(Demand, DepKey.From(_slot, (int)epoch));
            UseEffect(DemandRows);

            var pl = new Playlist(_slot);
            string route = e.RouteKey ?? "", name = e.Name;
            Action play = () => { var p = new Playlist(_slot); if (p.IsValid) Playback.PlayOrToggleContext(p.Id); };
            Action shuffle = () => { var p = new Playlist(_slot); if (!p.IsValid) return; Playback.SetShuffle(true); Playback.PlayContext(p.Id); };
            Action open = () => { if (route.Length > 0) Sidebar.Model.Navigate(route, name); };
            string meta = e.Creator.Length > 0 ? e.Creator : "";
            string? count = Sidebar.PaneText.SubtitleOf(in e);
            if (count is { Length: > 0 }) meta = meta.Length > 0 ? meta + " · " + count : count;

            // A theme may draw the head in its own voice (StyleKeys.LibraryPlaylistHead, contract 1.62); the neutral head otherwise.
            var registry = UseContext(global::FluentGpu.Theming.ViewRegistry.Context);
            var overlay = UseContext(Overlay.Service);
            bool more = !Controls.IsNullOverlay(overlay);
            var entry = e;
            Element header = registry is not null && registry.TryGetStyle(StyleKeys.LibraryPlaylistHead, out var headStyle)
                ? headStyle.Head(new LibraryPlaylistHeadArgs(edge => Sidebar.Cover.ForEntry(in entry, edge), name, meta, play, shuffle, open, more))
                : new BoxEl
            {
                Direction = 0, Gap = LibraryPlaylistsMasterRules.CoverGap, AlignItems = FlexAlign.Center, Shrink = 0f, MinWidth = 0f,
                Padding = new Edges4(0f, 0f, 0f, LibraryPlaylistsMasterRules.HeaderBottom),
                Children =
                [
                    Sidebar.Cover.ForEntry(in e, LibraryPlaylistsMasterRules.Cover),
                    new BoxEl
                    {
                        Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Gap = 4f,
                        Children =
                        [
                            R.Type.QuickplayHead(name) with { Color = Tok.TextPrimary, MaxLines = 2, Wrap = TextWrap.WrapWholeWords, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                            R.Type.DenseMeta(meta) with { Color = Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                            new BoxEl
                            {
                                Direction = 0, Gap = 12f, AlignItems = FlexAlign.Center, Padding = new Edges4(0f, LibraryPlaylistsMasterRules.VerbsTop, 0f, 0f), Shrink = 0f, MinWidth = 0f,
                                Children =
                                [
                                    Button.Accent(Loc.Get(Strings.Home.Play), play),
                                    Button.Standard(Loc.Get(Strings.Detail.Shuffle), shuffle),
                                    Button.Standard(Loc.Get(Strings.Library.OpenPlaylist), open),
                                    .. (more ? new Element[] { Button.Standard(Loc.Get(Strings.Common.More), static () => { }) with { OnClick = null, ClickRequestsContext = true } } : []),
                                ],
                            },
                        ],
                    },
                ],
            };
            // A row that turned out to be the DJ only once its own answer landed (the master never picks a known one) has no rows to list.
            Element rows = pl.IsValid && !pl.IsDj
                ? Track.Table(new Track.TableArgs
                {
                    Source = Track.TableSource.ForPlaylist(pl), Profile = _profile, ShowToolbar = false, Embedded = true,
                    ScrollKey = "library-playlists-pane:" + e.Id,
                })
                : new BoxEl();
            return new BoxEl
            {
                Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
                DropTarget = pl.IsValid && !pl.IsDj && pl.Editable ? Shell.PlaylistList.DropOf(e.Uri, name) : null,
                Children = [MenuAround(header, overlay, entry), new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinHeight = 0f, MinWidth = 0f, Children = [rows] }],
            };
        }

        /// <summary>The head with the playlist's menu attached: its right-click and its More button (a click that requests the context menu) open it.</summary>
        static Element MenuAround(Element header, IOverlayService overlay, SidebarLibraryEntry entry)
        {
            if (Controls.IsNullOverlay(overlay)) return header;
            return new BoxEl { Direction = 1, Shrink = 0f, MinWidth = 0f, Children = [header] }
                .WithContextMenu(overlay, () => Sidebar.PaneView.LibraryMenu(in entry, overlay));
        }

        /// <summary>Once per playlist per scope: its identity, and its list through the page's own open rule.</summary>
        void Demand() => Open(new Playlist(_slot));

        /// <summary>Open the list a master row names (<paramref name="uri"/>) ahead of its pick: the row's press. The same open the pane makes when it mounts,
        /// so the pane's own open then JOINS it (ListOpenPolicy: one revalidation per list at a time) and asks nothing twice.</summary>
        internal static void Open(string uri)
        {
            if (uri.Length == 0 || Entities.Current is not { } scope) return;
            if (scope.Playlists.TryGetSlot(EntityId.Parse(uri), out int slot)) Open(new Playlist(slot));
        }

        /// <summary>Its identity, and its list through the page's own open rule (<see cref="ListOpen.Open"/>): an Unknown list goes to the disk first.</summary>
        static void Open(Playlist pl)
        {
            if (!pl.IsValid || pl.IsDj) return;
            Entities.Ensure(pl, PlaylistFields.Identity | PlaylistFields.Visibility | PlaylistFields.Saves | PlaylistFields.TrackCount);
            ListOpen.Open(pl, ListOpenPolicy.Surface.Page);
        }

        /// <summary>As the list lands: the rows it shows, and the next page of a partial one.</summary>
        void DemandRows()
        {
            _ = Entities.ScopeEpoch.Value;
            var scope = Entities.Current;
            _ = scope.Edges.PlaylistTracks.Changed.Value;
            _ = scope.Playlists.Changed.Value;
            var pl = new Playlist(_slot);
            if (!pl.IsValid) return;
            var slots = pl.TrackSlots;
            if (slots.Length > 0)
                Entities.Ensure(MemoryMarshal.Cast<int, Track>(slots), TrackFields.Row | TrackFields.Audio | TrackFields.Tags | TrackFields.Video);
            if (pl.MembershipState == EdgeState.Partial) Entities.EnsureEdge(FetchEdge.PlaylistTracks, pl.Slot, pl.TrackSlots.Length);
            pl.Refold();
        }
    }
}
