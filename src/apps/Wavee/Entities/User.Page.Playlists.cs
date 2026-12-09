// ── Entities/User.Page.Playlists.cs — the library's playlists list (RouteKind.LibraryPlaylists; themes P5 Z7) ─────────────────────────
//
// A structure without a nav tree (Zune: the band is the navigation) has nowhere to list the user's playlists and folders: the sidebar's
// Playlists section is the only place, and its pane does not mount. This is the page for them, one of the library's row-2 kinds
// (`User.LibraryChromeViews`: liked · playlists · albums · artists · podcasts · audiobooks).
//
// CORE-DRAWN, one picture for every structure: it reads the SAME data the sidebar plans from (`Sidebar.Model.Rootlist`, the rootlist tree
// depth-first with its folders and their depths, hydrated by the binder the model pumps), the same cover (`Sidebar.Cover`), the same
// subtitle words (`Sidebar.PaneText.SubtitleOf`), the same folder expansion (`Sidebar.Model.ToggleFolder`, persisted) and the same create
// verbs. Its look is the active style's roles (`R.Type`, `R.Shape`, `R.Case`, the page gutter of `StyleMetrics`), so it reads as Zune under
// Zune and as Classic under Classic. Classic has no link to it (its sidebar lists them) but it works if navigated to.
//
// The model's pump normally runs from the docked pane's effect; with no pane (Zune) this page starts it, so the rootlist loads here.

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
    /// <summary>Registers the playlists list as the page of <see cref="Shell.RouteKind.LibraryPlaylists"/> (the lazy group of one, <c>Shell.InstallLazyGroupFor</c>).</summary>
    public static void InstallLibraryPlaylists() => Shell.SetPage(Shell.RouteKind.LibraryPlaylists, LibraryPlaylistsFor);

    /// <summary><see cref="Shell.RouteKind.LibraryPlaylists"/>: one component keyed by the route's name.</summary>
    public static Element LibraryPlaylistsFor(in Shell.Route route)
        => Embed.Comp(static () => new LibraryPlaylistsPage()) with { Key = "library-playlists:" + Shell.NameOf(route) };

    /// <summary>The numbers of the playlists list.</summary>
    public static class LibraryPlaylistsRules
    {
        /// <summary>The node keys: the page's column, the list, the two create words, and the page's two arrangements (the one-column list, the master-detail),
        /// which cross-fade as a declared swap.</summary>
        public const string ColumnKey = "library-playlists-column", ListKey = "library-playlists-list",
            NewPlaylistKey = "library-playlists-new-playlist", NewFolderKey = "library-playlists-new-folder", RowPrefix = "library-playlists-row:",
            ListArmKey = "library-playlists-arm:list", SplitArmKey = "library-playlists-arm:split",
            DownloadedChipKey = "library-playlists-downloaded";

        /// <summary>The one-column list's scroll-restore key (composed under the tab's <c>Shell.PageScrollScope</c>; the grouped list keeps its own).</summary>
        public const string ScrollKey = "library-playlists:list";

        /// <summary>A row, its art, the gap between art and words, the indent a folder level adds, the head's height.</summary>
        public const float RowH = 52f, Art = 40f, ArtGap = 12f, Indent = 20f, HeadH = 40f;

        /// <summary>The column's cap and the page's top.</summary>
        public const float ColumnMax = 760f, PageTop = 8f, PageBottom = 16f;

        /// <summary>The seed rows the shimmer draws.</summary>
        public const int ShimmerRows = 8;

        /// <summary>The "Downloaded" chip's height at Compact: the 40 DIP touch floor (the stock chip is 32).</summary>
        public const float ChipCompactH = 40f;
    }

    sealed partial class LibraryPlaylistsPage : Component
    {
        readonly List<SidebarLibraryEntry> _rows = new(64);
        int _playlists, _folders;
        /// <summary>The "Downloaded" chip is on (boards Library, visuals concept section 4 place 7): the list shows only the playlists with a download.
        /// Not persisted; it answers only while the chip shows (a provider bound and something downloaded).</summary>
        readonly Signal<bool> _downloadedOnly = new(false);
        readonly Action _toggleDownloaded;
        /// <summary>The page's own measured width (value-gated) and the seed its layout tier reads before the first measure: the viewport less the frame's chrome.</summary>
        readonly Signal<float> _pageW = new(0f);
        readonly Action<RectF> _measurePage;
        readonly Func<float> _pageSeed;
        IReadSignal<ThemeFacts>? _seedFacts;
        IReadSignal<Size2>? _seedViewport;
        /// <summary>The tab's scroll scope (<see cref="Shell.PageScrollScope"/>), composed onto the lists' restore keys.</summary>
        string _scrollScope = "";
        /// <summary>The overlay host the master rows open their menus on (read each render).</summary>
        IOverlayService? _overlay;

        public LibraryPlaylistsPage()
        {
            _toggleDownloaded = () => _downloadedOnly.Value = !_downloadedOnly.Peek();
            _measurePage = r => { if (r.W > 0f && r.W != _pageW.Peek()) _pageW.Value = r.W; };
            _measureFind = MeasureFind;
            _pageSeed = () =>
            {
                float seed = Detail.Breakpoints.EstimatePageWidth((_seedFacts ?? ThemeHost.Facts).Peek().Tiers, _seedViewport?.Peek().Width ?? 0f);
                return seed > 0f ? seed : float.PositiveInfinity;
            };
        }

        public override Element Render()
        {
            var model = Sidebar.Model;
            _scrollScope = UseContext(Shell.PageScrollScope);
            _overlay = UseContext(Overlay.Service);
            // The pane's job when it is mounted; idempotent, so both may run.
            UseSignalEffect(static () =>
            {
                var m = Sidebar.Model;
                m.SyncAccount();
                m.Pump();
            });
            _ = model.LibraryItems.Version.Value;
            _ = model.InputVersion.Value;
            _ = model.BinderEpoch.Value;
            _ = Sidebar.FolderVersion.Value;
            var readiness = model.Readiness.Value.Tree;

            var tiers = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
            float gutter = tiers.Policy is null ? ThemeHost.Metrics.Value.Gutter : tiers.Window switch
            {
                WidthTier.Compact => 16f,
                WidthTier.Small => 24f,
                _ => ThemeHost.Metrics.Value.Gutter,
            };

            // The library's LAYOUT ladder over this page's own measured width (the albums page's, `LibraryLadders`): under the structure's pane rung the master head
            // folds its sort words into one button, as the grouped albums' head does there (their words, the create words, the find field and the count run past a
            // narrow Standard page; Small's board draws the button).
            _seedFacts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal));
            _seedViewport = UseContextSignal(Viewport.Size);
            var layout = UseTier(LibraryLadders.Of(ShellPolicy.Now.Tiers), TierSource.Measured(_pageW, _pageSeed));

            bool wantMaster = ShellPolicy.Tracked.LibraryTiers.PlaylistsMasterDetail;
            // The "Downloaded" chip: only while the bound provider downloads and a playlist here has a download; the filter answers only while it shows.
            int downloaded = OfflineUi.DownloadsOffered ? CountDownloaded(model.Rootlist) : 0;
            bool downloadedOnly = downloaded > 0 && _downloadedOnly.Value;
            Collect(model.Rootlist, wantMaster ? _find.Value.Trim() : "", downloadedOnly);
            Element? chip = downloaded > 0 ? DownloadedChip(downloaded, downloadedOnly, tiers.Window == WidthTier.Compact) : null;
            // The empty-list placeholder below is hand-built, not a Skel region: it reports to the page's LoadingScope itself, so the page's loading
            // bar counts it like any other pending placeholder.
            UsePendingClaim(readiness == NavReadiness.Pending && _rows.Count == 0);
            // The grouped master-detail (the structure asked, and the content is not one column wide): the list column and the playlist pane share the width the flat page caps.
            var content = tiers.Content;
            bool master = ShellPolicy.Tracked.LibraryTiers.PlaylistsMasterDetail && content >= WidthTier.Small && _rows.Count > 0;
            Element body;
            if (master)
            {
                float listW = content >= WidthTier.Huge ? LibraryPlaylistsMasterRules.ListHuge : content == WidthTier.Small ? LibraryPlaylistsMasterRules.ListSmall : LibraryPlaylistsMasterRules.ListStandard;
                float gap = content == WidthTier.Small ? LibraryPlaylistsMasterRules.GapSmall : LibraryPlaylistsMasterRules.GapStandard;
                body = Master(model, listW, gap);
            }
            else if (_rows.Count == 0)
            {
                body = readiness switch
                {
                    NavReadiness.Failed => Controls.Vacancy(Controls.VacancyVoice.Error, onAction: model.Invalidate),
                    NavReadiness.Pending => Shimmer(),
                    _ => Controls.Vacancy(Controls.VacancyVoice.Empty, Controls.VacancyScale.Page, title: Loc.Get(Strings.Sidebar.Empty.Playlists), subtitle: ""),
                };
                body = new BoxEl { Direction = 1, Grow = 1f, MinHeight = 0f, AlignItems = FlexAlign.Stretch, Children = [body] };
            }
            else
            {
                var rows = _rows.ToArray();
                body = new VirtualListEl
                {
                    ItemCount = rows.Length,
                    ItemLayout = new StackVirtualLayout(LibraryPlaylistsRules.RowH),
                    RenderItem = i => (uint)i < (uint)rows.Length ? Row(model, in rows[i]) : new BoxEl(),
                    KeyOf = i => (uint)i < (uint)rows.Length ? rows[i].Id : i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    // Keyed: a row keeps its node when the rows change under it (the "Downloaded" chip's filter, a folder opened or closed), instead of
                    // the positional diff handing a playlist row's node to a folder row, whose shape differs (as the master list's).
                    KeyedIdentity = true,
                    Grow = 1f, Shrink = 1f, MinHeight = 0f, AlignSelf = FlexAlign.Stretch,
                    ScrollKey = _scrollScope + LibraryPlaylistsRules.ScrollKey,
                } with { Key = LibraryPlaylistsRules.ListKey };
            }

            // The page's side gutters are spacers whose widths ease (a padding cannot): a tier that changes the gutter (24 at Small, the theme's from
            // Standard) slides the head and the columns instead of stepping them.
            return new BoxEl
            {
                Key = LibraryPlaylistsRules.ColumnKey, Direction = 0, Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, AlignItems = FlexAlign.Stretch,
                Padding = new Edges4(0f, LibraryPlaylistsRules.PageTop, 0f, LibraryPlaylistsRules.PageBottom), OnBoundsChanged = _measurePage,
                Children =
                [
                    EasedStrut(gutter),
                    new BoxEl
                    {
                        // The flat list's cap is the column's own (the gutters stand outside it), so a gutter that changes never moves the cap at once.
                        Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, AlignItems = FlexAlign.Stretch,
                        MaxWidth = master ? float.NaN : LibraryPlaylistsRules.ColumnMax,
                        // The two arrangements (Zune: the one-column list under Small, the grouped master-detail from Small) are different heads over different
                        // lists (the rootlist's folders, the groups), so a crossing cross-fades them as one declared swap: the arriving arm reveals over the
                        // leaving one as an exit orphan, never a snap (audit FU2: the list and its rows were rebuilt at once and the create words jumped 125).
                        Children =
                        [
                            new BoxEl
                            {
                                Key = master ? LibraryPlaylistsRules.SplitArmKey : LibraryPlaylistsRules.ListArmKey, Animate = s_armSwap,
                                Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, MinHeight = 0f, AlignItems = FlexAlign.Stretch,
                                Children =
                                [
                                    master
                                        ? MasterHead(model, Strings.Library.PlaylistsCount(_playlists, _folders), sortMenu: layout.Value < ShellPolicy.Tracked.LibraryTiers.PaneFromLayout, chip)
                                        : Head(model, null, chip),
                                    body,
                                ],
                            },
                        ],
                    },
                    EasedStrut(gutter),
                ],
            };
        }

        /// <summary>The visible rows: the rootlist tree depth-first, a collapsed folder's children left out; counts for the head. A filter (the master-detail's find field) lists every
        /// playlist whose name matches, folders and their collapse set aside; <paramref name="downloadedOnly"/> (the "Downloaded" chip) lists every playlist with a
        /// download the same way.</summary>
        void Collect(IReadOnlyList<SidebarLibraryEntry>? tree, string filter = "", bool downloadedOnly = false)
        {
            _rows.Clear();
            _playlists = _folders = 0;
            if (tree is null) return;
            int skipBelow = -1;
            for (int i = 0; i < tree.Count; i++)
            {
                var e = tree[i];
                if (e.Kind is not (SidebarEntryKind.Playlist or SidebarEntryKind.Folder)) continue;
                if (e.IsFolder) _folders++; else _playlists++;
                if (filter.Length > 0 || downloadedOnly)
                {
                    if (!e.IsFolder && (filter.Length == 0 || e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                        && (!downloadedOnly || OfflineUi.HasDownload(e.Uri)))
                        _rows.Add(e with { Depth = 0 });
                    continue;
                }
                if (skipBelow >= 0)
                {
                    if (e.Depth > skipBelow) continue;
                    skipBelow = -1;
                }
                _rows.Add(e);
                if (e.IsFolder && !Sidebar.IsFolderExpanded(e.FolderId)) skipBelow = e.Depth;
            }
        }

        /// <summary>How many of the rootlist's playlists have a download (a tracked read of the inventory's structure, never of live figures).</summary>
        static int CountDownloaded(IReadOnlyList<SidebarLibraryEntry>? tree)
        {
            if (tree is null) return 0;
            int n = 0;
            for (int i = 0; i < tree.Count; i++)
                if (tree[i].Kind == SidebarEntryKind.Playlist && OfflineUi.HasDownload(tree[i].Uri)) n++;
            return n;
        }

        /// <summary>The "Downloaded · 5" chip: the house filter chip (<see cref="Controls.Chip"/>, the stock ToggleButton), checked while it filters. At Compact
        /// it stands 40 tall, the touch floor.</summary>
        Element DownloadedChip(int count, bool on, bool compact) => new BoxEl
        {
            Key = LibraryPlaylistsRules.DownloadedChipKey, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
            Children = [Controls.Chip(Strings.Library.DownloadedFilter(count), on, true, _toggleDownloaded, compact ? s_chipCompact : s_chip)],
        };

        /// <summary>The chip's label in the style's command case (Zune writes its head words lower case: "downloaded · 3").</summary>
        static readonly TemplateParts s_chip = ChipParts(compact: false);

        /// <summary>The chip at Compact: its root held at its width (as <see cref="Controls.RootNoShrink"/>) and 40 tall, its label as <see cref="s_chip"/>.</summary>
        static readonly TemplateParts s_chipCompact = ChipParts(compact: true);

        static TemplateParts ChipParts(bool compact)
        {
            var parts = new TemplateParts();
            // Read at render (a theme switch re-runs it), never captured: the style's command case for the label.
            parts.Set<TextEl>(ToggleButton.PartLabel, l => l with { Case = R.Case.For(LabelKind.Command) });
            if (compact) parts.Set<BoxEl>(ToggleButton.PartRoot, b => b with { Shrink = 0f, MinHeight = LibraryPlaylistsRules.ChipCompactH });
            return parts;
        }

        // ── the head: the create words (and the "Downloaded" chip at its end) ──

        static Element Head(NavModel model, string? count, Element? chip = null) => new BoxEl
        {
            Direction = 0, Height = LibraryPlaylistsRules.HeadH, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = 24f, MinWidth = 0f,
            Children = count is null
                ? chip is null
                    ?
                    [
                        Word(LibraryPlaylistsRules.NewPlaylistKey, Loc.Get(Strings.Sidebar.CreatePlaylistTooltip), () => model.CreatePlaylist(null, true)),
                        Word(LibraryPlaylistsRules.NewFolderKey, Loc.Get(Strings.Sidebar.CreateFolder), () => model.CreateFolder(null)),
                    ]
                    :
                    [
                        Word(LibraryPlaylistsRules.NewPlaylistKey, Loc.Get(Strings.Sidebar.CreatePlaylistTooltip), () => model.CreatePlaylist(null, true)),
                        Word(LibraryPlaylistsRules.NewFolderKey, Loc.Get(Strings.Sidebar.CreateFolder), () => model.CreateFolder(null)),
                        new BoxEl { Grow = 1f, MinWidth = 0f },
                        chip,
                    ]
                :
                [
                    Word(LibraryPlaylistsRules.NewPlaylistKey, Loc.Get(Strings.Sidebar.CreatePlaylistTooltip), () => model.CreatePlaylist(null, true)),
                    Word(LibraryPlaylistsRules.NewFolderKey, Loc.Get(Strings.Sidebar.CreateFolder), () => model.CreateFolder(null)),
                    new BoxEl { Grow = 1f, MinWidth = 0f },
                    R.Type.DenseMeta(count) with { Color = Tok.TextTertiary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
                ],
        };

        static Element Word(string key, string text, Action go) => new BoxEl
        {
            Key = key, Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Height = LibraryPlaylistsRules.HeadH,
            Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, OnClick = go,
            Children =
            [
                R.Type.DenseMeta(text) with
                {
                    Color = Tok.TextSecondary, HoverColor = Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1, Wrap = TextWrap.NoWrap,
                },
            ],
        };

        // ── a row ──

        static Element Row(NavModel model, in SidebarLibraryEntry e)
        {
            bool folder = e.IsFolder;
            string id = e.Id, route = e.RouteKey ?? "", name = e.Name, folderId = e.FolderId;
            bool open = folder && Sidebar.IsFolderExpanded(folderId);
            string? sub = Sidebar.PaneText.SubtitleOf(in e);

            Element title = name.Length > 0
                ? R.Type.TrackTitle(name) with { Color = Tok.TextPrimary, MaxLines = 1, Wrap = TextWrap.NoWrap, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f }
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

            return new BoxEl
            {
                Key = LibraryPlaylistsRules.RowPrefix + id, Direction = 0, Height = LibraryPlaylistsRules.RowH, AlignItems = FlexAlign.Center,
                Gap = LibraryPlaylistsRules.ArtGap, MinWidth = 0f,
                Padding = new Edges4(e.Depth * LibraryPlaylistsRules.Indent, 0f, 8f, 0f),
                Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true,
                OnClick = folder ? () => model.ToggleFolder(folderId) : () => { if (route.Length > 0) model.Navigate(route, name); },
                DropTarget = e.CanEdit ? Shell.PlaylistList.DropOf(e.Uri, name) : null,
                Children = kids.ToArray(),
            }.Interactive(Interaction.Subtle);
        }

        // ── the shimmer ──

        static Element Shimmer()
        {
            var rows = new Element[LibraryPlaylistsRules.ShimmerRows];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new BoxEl
                {
                    Direction = 0, Height = LibraryPlaylistsRules.RowH, AlignItems = FlexAlign.Center, Gap = LibraryPlaylistsRules.ArtGap, MinWidth = 0f,
                    Children =
                    [
                        Controls.PendingBar(LibraryPlaylistsRules.Art, LibraryPlaylistsRules.Art),
                        new BoxEl
                        {
                            Direction = 1, Grow = 1f, Basis = 0f, Gap = 4f, MinWidth = 0f,
                            Children = [Controls.PendingBar(180f, 14f), Controls.PendingBar(90f, 12f)],
                        },
                    ],
                };
            return new BoxEl { Direction = 1, AlignItems = FlexAlign.Stretch, Children = rows };
        }
    }
}
