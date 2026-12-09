// ── Themes/Common/CommonDownloads.cs — the downloads page, one copy for every theme (`Pages.Downloads`, transfer plan 12.1-12.3) ──────────────
//
// The transfer engine's page: the head (the download glyph, the title, the counts, Pause all; four figure tiles; the overall bar), at most one
// banner, the All / Problems / Recent issues selector, then the grouped rows or the issue log. EVERY word it shows is the core's (`Downloads`,
// `Screens\DownloadsPage.Host.cs`); this file only lays them out, in the host theme's roles, case and control styles.
//
// Rules it keeps (owner):
//   A ROW NEVER MOVES WHEN ITS STATE CHANGES. Every column has a fixed width (the plan's sketch: bar 160, size 150, status 190, actions 170). A row
//     that starts swaps the content of its status box (a chip, or the speed and the time left) in place, by a bound presence; nothing around it
//     shifts. Pause all and Resume all share one width, so the counts beside it stay.
//   STATE AT REST. A waiting row shows why in a chip without hover; a group says Pause or Resume on its header.
//   ONE HOME PER VERB. Pause all on the head only; Pause / Resume a group on its header only; Cancel, Retry and Download now on the row only.
//   ZERO ALLOCATION ON A TICK. The figures (bytes, speed, time left) are BOUND: a bar's fill is a bound width, a figure a bound text over a cached
//     string by quantised key. The row template runs ONCE per persistent slot of the virtualized list; what differs per item is a thunk over the
//     slot's item signal, so a recycle or a tick re-renders nothing.
//
// TIERS (`CommonDownloadsLayout`, Rules\Tiers.cs): Compact is one column (the head stacks, two tiles a row, an item takes two lines, every target is
// 40 DIP); at Compact and at Short height the head scrolls with the list as its first, persistent item, otherwise it is pinned over it. Every tier is
// one column capped at the page's max width (the Huge fill rule).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Text;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Rules = Wavee.Themes.Common.CommonDownloadsRules;

namespace Wavee.Themes.Common;

/// <summary>The downloads page.</summary>
internal static class CommonDownloads
{
    /// <summary>The registered template of <see cref="ViewKeys.DownloadsPage"/>.</summary>
    public static Element Template(DownloadsPageProps props, in ViewContext ctx)
    {
        var hooks = ctx.Hooks;
        var view = hooks.UseSignal(props.View.Peek());
        var labels = hooks.UseRef<(TextCase Case, string[] Words)?>(null);
        // 1 Hz: a "Retrying in 12 s" chip re-asks its words (a signal write; only a chip on a retrying row reads it).
        var tick = hooks.UseSignal(0);
        hooks.UseInterval(() => tick.Value = tick.Peek() + 1, Rules.CountdownMs);
        // The 4 Hz figures run while the page is shown: on at mount, off when it is parked or leaves.
        var watching = hooks.UseRef(false);
        hooks.UseEffect(() =>
        {
            Watch(props, watching, true);
            return () => Watch(props, watching, false);
        }, DepKey.Empty);
        hooks.UseActivation(onActivated: () => Watch(props, watching, true), onDeactivated: () => Watch(props, watching, false));

        // Built once per mount and casing: a fresh array per render would re-push the selector's props. The selector draws its own words, so
        // the style's navigation case is applied to them here (Zune's pivot words are lowercase, WinUI's and Classic's as written).
        TextCase wordCase = R.Case.For(LabelKind.Navigation);
        if (labels.Value is not { } words || words.Case != wordCase)
            labels.Value = words = (wordCase,
            [
                TextCaseMap.Apply(Loc.Get(Strings.Downloads.View.All), wordCase), TextCaseMap.Apply(Loc.Get(Strings.Downloads.View.Problems), wordCase),
                TextCaseMap.Apply(Loc.Get(Strings.Downloads.View.Issues), wordCase),
            ]);

        var layout = CommonDownloadsLayout.For(ctx.Tier());
        int shown = view.Value;
        // Emptiness only: the rows themselves are bound inside the list, so a structure event re-renders nothing here.
        bool noRows = hooks.UseComputed(() => props.Rows.Value.Count == 0).Value;
        bool noIssues = hooks.UseComputed(() => props.Issues.Value.Count == 0).Value;

        // The list is built once per form (the head in it or over it): its bound source, its stateful layout and its slot template stay.
        var listRef = hooks.UseRef<(bool Scrolls, string[] Words, Element List)?>(null);
        if (listRef.Value is not { } cached || cached.Scrolls != layout.HeaderScrolls || !ReferenceEquals(cached.Words, words.Words))
            listRef.Value = cached = (layout.HeaderScrolls, words.Words, List(props, layout.HeaderScrolls, words.Words, view, tick));

        var head = Embed.Comp(new HeadProps(props, words.Words, view), static () => new DownloadsHead());
        Element body = shown == 2
            ? (noIssues ? Vacancy(empty: false) : Embed.Comp(new IssuesProps(props), static () => new DownloadsIssues()))
            : noRows ? Vacancy(empty: shown == 0) : cached.List;
        bool inList = layout.HeaderScrolls && shown != 2 && !noRows;

        Element[] page = inList
            ? [new BoxEl { Grow = 1f, Shrink = 1f, MinHeight = 0f, Direction = 1, Children = [body] }]
            : layout.HeaderScrolls
                ? [Ui.ScrollView(new BoxEl { Direction = 1, Children = [head, Inset(body, grow: false)] }) with { Grow = 1f }]
                : [head, Inset(body, grow: true)];
        // The form (head pinned, or head in the list) is a keyed arm: a tier crossing between the two is the declared cross-fade; within a form
        // a crossing only re-flows it. The first arm arrives with the page, so it has no entrance of its own (null, never a default terminal).
        string arm = layout.HeaderScrolls ? Rules.ScrollsKey : Rules.PinnedKey;
        var lastArm = hooks.UseRef<string?>(null);
        EnterExit? enter = lastArm.Value is { } seen && seen != arm ? Rules.FormSwap : null;
        lastArm.Value = arm;
        // A row holding ONE column between the page gutters: the column stops growing at the tier's max width and keeps the page's left edge (the
        // Huge fill rule). The gutters are spacers that ease to a tier's new width, so the column glides instead of snapping.
        return new BoxEl
        {
            Grow = 1f, Direction = 0, MinWidth = 0f, MinHeight = 0f,
            Children =
            [
                Gutter(Rules.GutterStartKey, layout.Gutter),
                new BoxEl
                {
                    Key = arm, Enter = enter, Exit = Rules.FormSwap, Transition = Rules.FormSwapMotion,
                    Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, MaxWidth = layout.MaxWidth, Children = page,
                },
                Gutter(Rules.GutterEndKey, layout.Gutter),
            ],
        };
    }

    static void Watch(DownloadsPageProps props, Ref<bool> watching, bool on)
    {
        if (watching.Value == on) return;
        watching.Value = on;
        props.Watching(on);
    }

    static BoxEl Gutter(string key, float width)
        => new() { Key = key, Width = width, MinWidth = 0f, Shrink = 0f, HitTestVisible = false, Layout = Rules.GutterEase };

    static BoxEl Inset(Element body, bool grow) => new()
    {
        Direction = 1, Grow = grow ? 1f : 0f, Shrink = grow ? 1f : 0f, MinHeight = 0f,
        Padding = new Edges4(0f, 0f, 0f, Spacing.XXL), Children = [body],
    };

    /// <summary>Nothing downloading (the page's own vacancy), or a view with nothing in it ("No problems").</summary>
    static Element Vacancy(bool empty) => new BoxEl
    {
        Key = Rules.EmptyKey, Direction = 1, Grow = 1f, MinHeight = 0f,
        Children =
        [
            empty
                ? Controls.Vacancy(Controls.VacancyVoice.Empty, Controls.VacancyScale.Page,
                    Loc.Get(Strings.Downloads.Empty.Title), Loc.Get(Strings.Downloads.Empty.Caption))
                : Controls.Vacancy(Controls.VacancyVoice.NoMatch, Controls.VacancyScale.Page, Loc.Get(Strings.Downloads.NoProblems)),
        ],
    };

    // ── the list ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The virtualized list of groups and items, with the head as its first, persistent item when the head scrolls with it.</summary>
    static Element List(DownloadsPageProps props, bool headInList, string[] labels, Signal<int> view, Signal<int> tick)
    {
        int prefix = headInList ? 1 : 0;
        var env = new SlotEnv(props, tick, prefix, new HeadProps(props, labels, view));
        var source = BoundItems.Project(props.Rows, rows => rows.Count + prefix, (rows, i) => i < prefix ? default : rows[i - prefix], default(DownloadsRow));
        IReadSignal<IReadOnlyList<DownloadsRow>> rows = props.Rows;
        Func<int, float> extentOf = i =>
        {
            if (i < prefix) return Rules.HeadEstimate;
            var r = rows.Peek();
            int k = i - prefix;
            if ((uint)k >= (uint)r.Count) return Rules.RowOneLine;
            return r[k].Kind != DownloadsRowKind.Item ? Rules.GroupExtent : env.RowExtent;
        };
        return new BoxEl
        {
            Key = Rules.ListKey, Direction = 1, Grow = 1f, Shrink = 1f, MinHeight = 0f,
            Children =
            [
                ItemsView.CreateBound(source, scope => Embed.Comp(() => new DownloadsSlot(scope, env)),
                    RepeatLayout.Extents(extentOf, Rules.RowOneLine),
                    new ListOptions<DownloadsRow>
                    {
                        SelectionMode = ItemsSelectionMode.None,
                        // A slot keeps its role for life: the head, a group or an item each recycle in a pool of their own.
                        ContentType = i =>
                        {
                            if (i < prefix) return 2;
                            var r = rows.Peek();
                            int k = i - prefix;
                            return (uint)k < (uint)r.Count && r[k].Kind != DownloadsRowKind.Item ? 1 : 0;
                        },
                        PersistentPrefixCount = prefix,
                        Grow = 1f,
                        Scroll = new ScrollOptions { ScrollKey = Rules.ListKey },
                    }),
            ],
        };
    }

    /// <summary>What every slot of one list shares. <see cref="RowExtent"/> follows the tier (written by the slots, read by the list's extents).</summary>
    internal sealed class SlotEnv(DownloadsPageProps props, Signal<int> tick, int prefix, HeadProps head)
    {
        public readonly DownloadsPageProps Props = props;
        public readonly Signal<int> Tick = tick;
        public readonly int Prefix = prefix;
        public readonly HeadProps Head = head;
        public float RowExtent = Rules.RowOneLine;
    }

    // ── shared pieces ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A progress bar in the theme's own bar style (its heights, radii and track ink): a fill of a BOUND width over the rest of the track.
    /// <paramref name="width"/> NaN stretches (the head's bar); the bar is a layout boundary, so a tick relayouts only itself.</summary>
    internal static BoxEl Bar(Prop<float> fillWidth, Prop<ColorF> fill, float width, Action<RectF>? onBounds = null, string? key = null)
    {
        var s = ProgressBar.DefaultStyle;
        bool stretch = float.IsNaN(width);
        return new BoxEl
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Height = s.Height, IsolateLayout = true, MinWidth = 0f,
            Width = stretch ? float.NaN : width, Grow = stretch ? 1f : 0f, Shrink = 0f,
            OnBoundsChanged = onBounds,
            Children =
            [
                new BoxEl { Width = fillWidth, Height = s.Height, Shrink = 0f, Corners = CornerRadius4.All(s.IndicatorRadius), Fill = fill },
                new BoxEl { Grow = 1f, Shrink = 1f, MinWidth = 0f, Height = s.TrackHeight, Corners = CornerRadius4.All(s.TrackRadius), Fill = s.TrackFill },
            ],
        };
    }

    /// <summary>A reason chip: the tone's ink on the tone's plate (neutral: the secondary ink on the subtle plate), words and tone BOUND.</summary>
    internal static BoxEl Chip(Prop<string> words, Func<DownloadsTone> tone, Prop<bool> visible) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Height = Rules.ChipHeight, Shrink = 1f, MinWidth = 0f,
        Padding = new Edges4(Rules.ChipPadX, 0f, Rules.ChipPadX, 0f), Corners = Radii.ControlAll,
        Fill = Prop.Of(() => tone() switch
        {
            DownloadsTone.Critical => Tok.SystemFillCritical with { A = Rules.ChipToneAlpha },
            DownloadsTone.Caution => Tok.SystemFillCaution with { A = Rules.ChipToneAlpha },
            _ => Tok.FillSubtleSecondary,
        }),
        Visible = visible,
        Children =
        [
            R.Type.DenseMeta("") with
            {
                Text = words, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Case = R.Case.For(LabelKind.Label),
                Color = Prop.Of(() => tone() switch
                {
                    DownloadsTone.Critical => Tok.SystemFillCritical,
                    DownloadsTone.Caution => Tok.SystemFillCaution,
                    _ => Tok.TextSecondary,
                }),
            },
        ],
    };

    /// <summary>A row's verb at the tier's target: the stock small button above Compact, the Large one at Compact.</summary>
    internal static BoxEl Verb(string label, Action click, float target)
        => target > 0f ? CommonTouch.Button(label, click, target) : FluentGpu.Controls.Button.Create(label, click, size: ControlSize.Small);

    /// <summary>A count pill ("3 downloading").</summary>
    internal static BoxEl Pill(string words, bool critical) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Height = Rules.PillHeight, Shrink = 0f,
        Padding = new Edges4(Spacing.S, 0f, Spacing.S, 0f), Corners = Radii.FullAll,
        Fill = critical ? Tok.SystemFillCritical with { A = Rules.ChipToneAlpha } : Tok.FillSubtleSecondary,
        Children =
        [
            new TextEl(words)
            {
                Size = Rules.SmallTextSize, LineHeight = Rules.SmallTextLine, Weight = Rules.PillWeight, Case = R.Case.For(LabelKind.Label),
                Color = critical ? Tok.SystemFillCritical : Tok.TextPrimary,
            },
        ],
    };
}

/// <summary>The head block's props: the page, and the selector's words and signal.</summary>
internal sealed record HeadProps(DownloadsPageProps Page, string[] Labels, Signal<int> View);

/// <summary>The head block: the title row and the counts, Pause all, the four figure tiles, the overall bar, the banner and the selector. It
/// re-renders on the totals (events); the figures inside it are bound.</summary>
internal sealed class DownloadsHead : CommonTierComponent
{
    public override Element Render()
    {
        var p = UseProps<HeadProps>();
        var page = p.Page;
        var layout = CommonDownloadsLayout.For(ReadTier());
        DownloadsTotals t = page.Totals.Value;

        // The overall bar spans its column: its fill is the fraction of the track's measured width (written on a resize, never per tick).
        var trackWidth = UseFloatSignal(0f);
        var onTrack = UseRef<Action<RectF>?>(null);
        onTrack.Value ??= r => { if (r.W != trackWidth.Peek()) trackWidth.Value = r.W; };
        var total = page.Total;

        Element pauseAll = CommonTouch.Button(
            Loc.Get(t.PausedAll ? Strings.Downloads.ResumeAll : Strings.Downloads.PauseAll),
            () => page.PauseAll(!page.Totals.Peek().PausedAll), layout.Target) with { MinWidth = Rules.PauseAllWidth };
        var pills = new List<Element>(3)
        {
            CommonDownloads.Pill(t.RunningText, critical: false),
            CommonDownloads.Pill(t.WaitingText, critical: false),
        };
        if (t.ProblemsText.Length > 0) pills.Add(CommonDownloads.Pill(t.ProblemsText, critical: true));

        Element title = new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Grow = 1f, Shrink = 1f, MinWidth = 0f,
            Children =
            [
                Ui.Icon(Icons.Download, Rules.TitleGlyphSize, Tok.TextPrimary),
                R.Type.PageHero(Loc.Get(Strings.Nav.Downloads)) with
                {
                    Grow = 1f, Shrink = 1f, MinWidth = 0f, Wrap = TextWrap.Wrap, MaxLines = Rules.TitleLines, Trim = TextTrim.CharacterEllipsis,
                    Case = R.Case.For(LabelKind.Heading),
                },
            ],
        };

        var kids = new List<Element>(7);
        if (layout.Compact)
        {
            kids.Add(title);
            kids.Add(new BoxEl { Direction = 0, Wrap = true, Gap = Spacing.S, AlignItems = FlexAlign.Center, Children = pills.ToArray() });
            kids.Add(pauseAll);
        }
        else
        {
            pills.Add(pauseAll);
            kids.Add(new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S,
                Children = [title, new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Shrink = 0f, Children = pills.ToArray() }],
            });
        }

        kids.Add(Tiles(page, t, layout));
        kids.Add(CommonDownloads.Bar(
            Prop.Of(() => total.Fraction.Value * trackWidth.Value), Prop.Of(static () => Tok.AccentDefault), float.NaN, onTrack.Value, Rules.TotalKey));
        if (t.Banner != DownloadsBanner.None) kids.Add(Banner(page, t));
        // Compact: every word is a whole touch target, however short (Zune's lowercase "all" is narrower than the 40 floor).
        TemplateParts? itemParts = null;
        if (layout.Target > 0f)
        {
            float target = layout.Target;
            itemParts = new TemplateParts();
            itemParts[SelectorBar.PartItem] = b => b with { MinWidth = target };
        }
        kids.Add(SelectorBar.Create(p.Labels, p.View, onChange: page.SetView, parts: itemParts,
            style: layout.Target > 0f ? new SelectorBarStyle { ItemHeight = layout.Target } : null) with { Key = Rules.ViewsKey });

        return new BoxEl
        {
            Key = Rules.HeadKey, Direction = 1, Gap = Spacing.M,
            // No fill: the head inherits the content ground.
            Padding = new Edges4(0f, Spacing.L, 0f, Spacing.M),
            Children = kids.ToArray(),
        };
    }

    /// <summary>The four figure tiles in one card: Speed, Downloaded, Time left, Free on C:. Equal shares of a capped row, so a figure's words
    /// never move a tile. Two a row at Compact, where a figure's tail (" of 1.8 GB") takes its own line under the figure: half a narrow column
    /// cannot hold "137 MB of 1.8 GB" in a display face (Zune's, which never shrinks), and an ellipsis there hid the total. Every tile in that
    /// row reserves the line, so the figures and the labels stay level and a growing figure never moves anything.</summary>
    static Element Tiles(DownloadsPageProps page, in DownloadsTotals t, CommonDownloadsLayout layout)
    {
        var total = page.Total;
        Func<int, string> speed = page.SpeedText, eta = page.EtaText;
        Func<long, string> bytes = page.BytesText;
        int perRow = Math.Max(1, layout.TilesPerRow);
        bool stack = layout.Compact;
        // Stacked, the row holding the Downloaded tile (its tail) reserves the tail line in each of its tiles.
        bool TailRow(int index) => stack && index / perRow == 1 / perRow;
        Element[] tiles =
        [
            Tile(0, Prop.Of(() => speed(total.SpeedKey.Value)), "", Loc.Get(Strings.Downloads.Figure.Speed), TailRow(0)),
            Tile(1, Prop.Of(() => bytes(total.DoneKey.Value)), t.TotalText, Loc.Get(Strings.Downloads.Figure.Done), TailRow(1)),
            Tile(2, Prop.Of(() => eta(total.EtaKey.Value)), "", Loc.Get(Strings.Downloads.Figure.TimeLeft), TailRow(2)),
            Tile(3, t.FreeText, "", t.FreeLabel, TailRow(3)),
        ];
        var rows = new List<Element>(4);
        for (int start = 0; start < tiles.Length; start += perRow)
        {
            if (start > 0) rows.Add(new BoxEl { Height = Rules.TileBorder, Fill = Tok.StrokeCardDefault });
            var cells = new List<Element>(perRow * 2);
            for (int k = start; k < Math.Min(tiles.Length, start + perRow); k++)
            {
                if (k > start) cells.Add(new BoxEl { Width = Rules.TileBorder, Fill = Tok.StrokeCardDefault, Shrink = 0f });
                cells.Add(tiles[k]);
            }
            rows.Add(new BoxEl { Direction = 0, Children = cells.ToArray() });
        }
        return new BoxEl
        {
            Direction = 1, MaxWidth = Rules.TilesMaxWidth, MinWidth = 0f,
            Corners = CornerRadius4.All(Radii.Card), Fill = Tok.FillCardSecondary, BorderWidth = Rules.TileBorder, BorderColor = Tok.StrokeCardDefault,
            ClipToBounds = true, Children = rows.ToArray(),
        };
    }

    /// <summary>One tile: the BOUND figure (and its static tail, " of 6.2 GB") over its label. The figure's line is reserved, so an unknown time
    /// left ("") keeps the tile's height. <paramref name="tailLine"/>: the tail stands on its own line under the figure (Compact), reserved empty in
    /// a tile with no tail.</summary>
    static BoxEl Tile(int index, Prop<string> value, string tail, string label, bool tailLine)
    {
        TextEl figure = R.Type.Heading("") with { Text = value, MaxLines = 1, Shrink = 0f };
        var line = new List<Element>(2) { figure };
        Element? under = null;
        if (tailLine)
            under = tail.Length > 0
                ? R.Type.Heading(tail.TrimStart()) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Color = Tok.TextSecondary }
                : new BoxEl { Height = figure.LineHeight, Shrink = 0f };
        else if (tail.Length > 0)
            line.Add(R.Type.Heading(tail) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Color = Tok.TextSecondary });
        var kids = new List<Element>(3) { new BoxEl { Direction = 0, MinHeight = figure.LineHeight, MinWidth = 0f, Children = line.ToArray() } };
        if (under is not null) kids.Add(under);
        kids.Add(R.Type.DenseMeta(label) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Case = R.Case.For(LabelKind.Label) });
        return new BoxEl
        {
            Key = Rules.FigureKey + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, Gap = Spacing.XXS,
            Padding = new Edges4(Spacing.L, Spacing.M, Spacing.L, Spacing.M),
            Children = kids.ToArray(),
        };
    }

    /// <summary>The one banner (transfer plan 12.3): the stock InfoBar at the banner's severity, not closable, with its one action. It mounts and
    /// unmounts under the drawer reveal, so the rows below ride its height instead of snapping.</summary>
    static Element Banner(DownloadsPageProps page, in DownloadsTotals t)
    {
        InfoBarSeverity severity = t.Banner switch
        {
            DownloadsBanner.Storage or DownloadsBanner.SignIn => InfoBarSeverity.Error,
            DownloadsBanner.Portal or DownloadsBanner.Offline => InfoBarSeverity.Warning,
            _ => InfoBarSeverity.Informational,
        };
        Element? action = t.BannerAction.Length > 0 ? FluentGpu.Controls.Button.Create(t.BannerAction, page.BannerAct) : null;
        return new BoxEl
        {
            Key = Rules.BannerKey, Direction = 1, ClipToBounds = true, MinWidth = 0f, Animate = Design.Reveal.Drawer,
            Children = [InfoBar.Create(severity, t.BannerTitle, t.BannerText, isClosable: false, actionButton: action)],
        };
    }
}

/// <summary>One persistent slot of the list: the head, a group header or an item, by its pool (the list's content type), so a recycle never
/// changes its role. Everything that differs per item is BOUND to the slot's item signal.</summary>
internal sealed class DownloadsSlot(BoundItemScope<DownloadsRow> scope, CommonDownloads.SlotEnv env) : CommonTierComponent
{
    enum Role : byte { Head, Group, Item }

    readonly BoundItemScope<DownloadsRow> _scope = scope;
    readonly CommonDownloads.SlotEnv _env = env;

    public override Element Render()
    {
        var layout = CommonDownloadsLayout.For(ReadTier());
        _env.RowExtent = layout.RowExtent;
        var scope = _scope;
        int prefix = _env.Prefix;
        Role role = UseComputed(() => scope.Index.Value < prefix ? Role.Head
            : scope.Item.Value.Kind != DownloadsRowKind.Item ? Role.Group : Role.Item).Value;
        Element body = role switch
        {
            Role.Head => Embed.Comp(_env.Head, static () => new DownloadsHead()),
            Role.Group => Group(layout),
            _ => layout.Compact ? ItemTwoLines(layout) : ItemOneLine(layout),
        };
        // A plain wrapper: the slot's own root ignores a key, the row inside keeps its family key.
        return new BoxEl { Direction = 1, MinWidth = 0f, Children = [body] };
    }

    // ── a group header: the label, a rule, "2 of 5", Pause or Resume ─────────────────────────────────────────────────

    Element Group(CommonDownloadsLayout layout)
    {
        IReadSignal<DownloadsRow> item = _scope.Item;
        DownloadsPageProps props = _env.Props;
        // A downloaded collection (M5) shares the group's slot: the Downloaded mark before its title, its count, and no verb (Remove download is the
        // collection page's own verb: one home per verb).
        Prop<bool> paused = Prop.Of(() => item.Value.Paused && item.Value.Kind == DownloadsRowKind.Group),
            running = Prop.Of(() => !item.Value.Paused && item.Value.Kind == DownloadsRowKind.Group);
        Prop<bool> collection = Prop.Of(() => item.Value.Kind == DownloadsRowKind.Collection);
        Action pause = () => props.PauseGroup(item.Peek().Id, true), resume = () => props.PauseGroup(item.Peek().Id, false);
        // A line a page stands for (a downloaded collection, a show's new episodes, an offline collection's group) opens it: the mark, the label, the
        // rule and the count are one link; the verbs stay their own.
        // (A row built as `default` carries no link at all: null reads as none.)
        Action open = () => { if (item.Peek().Link is { Length: > 0 } link) props.Open?.Invoke(link); };
        Prop<bool> linked = Prop.Of(() => item.Value.Link is { Length: > 0 } && props.Open is not null);
        Element[] verbs = layout.Compact
            ?
            [
                CommonTouch.IconButton(Icons.Pause, pause, layout.Target) with { Visible = running },
                CommonTouch.IconButton(Icons.Play, resume, layout.Target) with { Visible = paused },
            ]
            :
            [
                CommonDownloads.Verb(Loc.Get(Strings.Downloads.Pause), pause, layout.Target) with { Visible = running },
                CommonDownloads.Verb(Loc.Get(Strings.Downloads.Resume), resume, layout.Target) with { Visible = paused },
            ];
        return new BoxEl
        {
            Key = "downloads:group", Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Height = Rules.GroupExtent, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Key = "downloads:open", Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Grow = 1f, Shrink = 1f, MinWidth = 0f,
                    AlignSelf = FlexAlign.Stretch, Role = AutomationRole.Hyperlink, Cursor = CursorId.Hand, Focusable = true, OnClick = open,
                    HitTestVisible = linked, Corners = Radii.ControlAll,
                    Children =
                    [
                        ToolTip.Wrap(CommonDownloadsMarks.Glyph(DownloadMark.Downloaded, 1f, CommonDownloadsMarks.SidebarLook, Prop.Of(static () => Tok.TextSecondary))
                            with { HitTestVisible = true }, Loc.Get(Strings.Downloads.Page.Downloaded)) with { Visible = collection },
                        R.Type.Eyebrow("") with
                        {
                            Text = Prop.Of(() => item.Value.Title), Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label),
                            MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
                        },
                        new BoxEl { Grow = 1f, Height = Rules.RuleThickness, MinWidth = 0f, Fill = Tok.StrokeDividerDefault },
                        R.Type.DenseMeta("") with { Text = Prop.Of(() => item.Value.CountText), Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                    ],
                },
                new BoxEl
                {
                    Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center, Shrink = 0f,
                    Width = layout.Compact ? float.NaN : Rules.GroupVerbWidth, Children = verbs,
                },
            ],
        };
    }

    // ── an item on one line: name · bar · size · status · actions (the plan's fixed columns) ─────────────────────────────

    Element ItemOneLine(CommonDownloadsLayout layout)
    {
        IReadSignal<DownloadsRow> item = _scope.Item;
        DownloadsPageProps props = _env.Props;
        IReadOnlyList<DownloadsLive> live = props.Live;
        Func<int, string> speed = props.SpeedText, eta = props.EtaText;
        Prop<bool> runs = Prop.Of(() => item.Value.LiveSlot >= 0), waits = Prop.Of(() => item.Value.LiveSlot < 0);
        return new BoxEl
        {
            Key = "downloads:row", Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.L, Height = layout.RowExtent, MinWidth = 0f,
            Children =
            [
                Title(item),
                CommonDownloads.Bar(FillWidth(item, live, Rules.BarWidth), FillInk(item), Rules.BarWidth),
                new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Width = Rules.SizeWidth, Shrink = 0f, MinWidth = 0f, Children = Size(item, live, props) },
                new BoxEl
                {
                    // The status box: a chip at rest OR the figures while it runs, in one fixed width.
                    Direction = 0, AlignItems = FlexAlign.Center, Width = Rules.StatusWidth, Shrink = 0f, MinWidth = 0f,
                    Children =
                    [
                        CommonDownloads.Chip(ChipWords(item), () => item.Value.Tone, waits),
                        new BoxEl
                        {
                            Direction = 0, AlignItems = FlexAlign.Center, Grow = 1f, Shrink = 1f, MinWidth = 0f, Visible = runs,
                            Children =
                            [
                                Meta(Prop.Of(() => { int s = item.Value.LiveSlot; return (uint)s < (uint)live.Count ? speed(live[s].SpeedKey.Value) : ""; }), Tok.TextPrimary)
                                    with { Width = Rules.SpeedWidth },
                                Meta(Prop.Of(() => { int s = item.Value.LiveSlot; return (uint)s < (uint)live.Count ? eta(live[s].EtaKey.Value) : ""; }), Tok.TextSecondary)
                                    with { Grow = 1f, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis },
                            ],
                        },
                    ],
                },
                new BoxEl
                {
                    Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center, Gap = Spacing.S, Width = Rules.ActionsWidth, Shrink = 0f,
                    Children = [.. Verbs(item, props, layout.Target), Cancel(item, props, layout.Target)],
                },
            ],
        };
    }

    // ── an item on two lines (Compact): name, the verb and Cancel; then the bar and figures, or the chip ─────────────────

    Element ItemTwoLines(CommonDownloadsLayout layout)
    {
        IReadSignal<DownloadsRow> item = _scope.Item;
        DownloadsPageProps props = _env.Props;
        IReadOnlyList<DownloadsLive> live = props.Live;
        Func<int, string> speed = props.SpeedText;
        Prop<bool> runs = Prop.Of(() => item.Value.LiveSlot >= 0), waits = Prop.Of(() => item.Value.LiveSlot < 0);
        Element[] figures =
        [
            CommonDownloads.Bar(FillWidth(item, live, Rules.CompactBarWidth), FillInk(item), Rules.CompactBarWidth),
            new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, Children = Size(item, live, props) },
            Meta("·", Tok.TextSecondary),
            Meta(Prop.Of(() => { int s = item.Value.LiveSlot; return (uint)s < (uint)live.Count ? speed(live[s].SpeedKey.Value) : ""; }), Tok.TextSecondary),
        ];
        return new BoxEl
        {
            Key = "downloads:row", Direction = 1, Justify = FlexJustify.Center, Height = layout.RowExtent, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f,
                    Children = [Title(item), .. Verbs(item, props, layout.Target), Cancel(item, props, layout.Target)],
                },
                new BoxEl
                {
                    Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f, Height = Rules.ChipHeight,
                    Children =
                    [
                        new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f, Shrink = 1f, Visible = runs, Children = figures },
                        CommonDownloads.Chip(ChipWords(item), () => item.Value.Tone, waits),
                    ],
                },
            ],
        };
    }

    // ── cells ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    static TextEl Title(IReadSignal<DownloadsRow> item)
        => R.Type.DenseTitle("") with { Text = Prop.Of(() => item.Value.Title), Grow = 1f, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis };

    static TextEl Meta(Prop<string> text, ColorF ink)
        => R.Type.DenseMeta("") with { Text = text, Color = ink, MaxLines = 1, Shrink = 0f };

    /// <summary>"412 MB" (BOUND: the live slot's done bytes while it runs, the resume point otherwise) and " of 1.1 GB".</summary>
    static Element[] Size(IReadSignal<DownloadsRow> item, IReadOnlyList<DownloadsLive> live, DownloadsPageProps props)
    {
        Func<long, string> bytes = props.BytesText;
        return
        [
            Meta(Prop.Of(() => { var r = item.Value; return (uint)r.LiveSlot < (uint)live.Count ? bytes(live[r.LiveSlot].DoneKey.Value) : r.DoneText; }), Tok.TextSecondary),
            R.Type.DenseMeta("") with
            {
                Text = Prop.Of(() => item.Value.TotalText), Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            },
        ];
    }

    /// <summary>The bar's fill: the live fraction while it runs, the resume point's otherwise.</summary>
    static Prop<float> FillWidth(IReadSignal<DownloadsRow> item, IReadOnlyList<DownloadsLive> live, float width)
        => Prop.Of(() =>
        {
            var r = item.Value;
            float f = (uint)r.LiveSlot < (uint)live.Count ? live[r.LiveSlot].Fraction.Value : r.Fraction;
            return Math.Clamp(f, 0f, 1f) * width;
        });

    static Prop<ColorF> FillInk(IReadSignal<DownloadsRow> item)
        => Prop.Of(() =>
        {
            var r = item.Value;
            return r.State == DownloadsRowState.Failed ? Tok.SystemFillCritical : r.LiveSlot >= 0 ? Tok.AccentDefault : Tok.TextTertiary;
        });

    /// <summary>The chip's words: the core's, or a counting-down "Retrying in 12 s" re-asked once a second.</summary>
    Prop<string> ChipWords(IReadSignal<DownloadsRow> item)
    {
        Signal<int> tick = _env.Tick;
        Func<long, string> retry = _env.Props.RetryText;
        return Prop.Of(() =>
        {
            var r = item.Value;
            if (r.RetryAtUtcMs <= 0) return r.Chip;
            _ = tick.Value;
            return retry(r.RetryAtUtcMs);
        });
    }

    /// <summary>The row verb beside Cancel (Download now, Retry): one per action, shown by a bound presence. Resume is the group header's.</summary>
    static Element[] Verbs(IReadSignal<DownloadsRow> item, DownloadsPageProps props, float target)
    {
        Action now = () => props.Act(item.Peek().Id, DownloadsRowAction.DownloadNow);
        Action retry = () => props.Act(item.Peek().Id, DownloadsRowAction.Retry);
        return
        [
            CommonDownloads.Verb(Loc.Get(Strings.Downloads.DownloadNow), now, target) with { Visible = Prop.Of(() => item.Value.Action == DownloadsRowAction.DownloadNow) },
            CommonDownloads.Verb(Loc.Get(Strings.Downloads.Retry), retry, target) with { Visible = Prop.Of(() => item.Value.Action == DownloadsRowAction.Retry) },
        ];
    }

    static Element Cancel(IReadSignal<DownloadsRow> item, DownloadsPageProps props, float target)
        => ToolTip.WrapStable(() => CommonTouch.IconButton(Icons.Cancel, () => props.Cancel(item.Peek().Id), target), Loc.Get(Strings.Downloads.Cancel));
}

/// <summary>The issue log's props.</summary>
internal sealed record IssuesProps(DownloadsPageProps Page);

/// <summary>Recent issues: a plain list of at most 50 lines, newest first, no virtual list (History's rule for a capped log), with Clear.</summary>
internal sealed class DownloadsIssues : CommonTierComponent
{
    public override Element Render()
    {
        var page = UseProps<IssuesProps>().Page;
        var layout = CommonDownloadsLayout.For(ReadTier());
        IReadOnlyList<DownloadsIssue> issues = page.Issues.Value;
        var rows = new List<Element>(issues.Count + 1)
        {
            new BoxEl
            {
                Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center,
                Children = [CommonDownloads.Verb(Loc.Get(Strings.Downloads.ClearIssues), page.ClearIssues, layout.Target)],
            },
        };
        for (int i = 0; i < issues.Count; i++) rows.Add(Line(issues[i], page, layout));
        return new BoxEl { Key = Rules.IssuesKey, Direction = 1, MinWidth = 0f, Children = rows.ToArray() };
    }

    static Element Line(in DownloadsIssue issue, DownloadsPageProps page, CommonDownloadsLayout layout)
    {
        string retryId = issue.RetryId;
        var kids = new List<Element>(4)
        {
            R.Type.DenseMeta(issue.Time) with { Color = Tok.TextTertiary, Width = Rules.IssueTimeWidth, Shrink = 0f, MaxLines = 1 },
            R.Type.DenseTitle(issue.Title) with
            {
                Width = layout.Compact ? Rules.CompactIssueTitleWidth : Rules.IssueTitleWidth, Shrink = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
            },
            R.Type.DenseMeta(issue.Text) with
            {
                Color = issue.Critical ? Tok.SystemFillCritical : Tok.TextSecondary, Grow = 1f, Shrink = 1f, MinWidth = 0f, Wrap = TextWrap.WrapWholeWords,
            },
        };
        if (retryId.Length > 0) kids.Add(CommonDownloads.Verb(Loc.Get(Strings.Downloads.Retry), () => page.Act(retryId, DownloadsRowAction.Retry), layout.Target));
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, MinHeight = Rules.IssueRowMin, MinWidth = 0f,
            Children =
            [
                new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Grow = 1f, MinWidth = 0f, Children = kids.ToArray() },
            ],
        };
    }
}
