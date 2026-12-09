// ── Themes/Zune/Structure/Views/Library/ZuneLibraryPage.Head.cs — the library's head: sort, view, find, count (themes plan 6.3; P5 Z7) ───────
//
// Boards Z-Library-*: one row of WORDS under the band, 28 tall, 24 between groups, 13 type: "sort" and the kind's words (the lit one primary; a re-tap of it flips the
// direction and a chevron says which way), a rule, "view" with grid and list (and a "…" menu for the compact variants and the S/M/L steps), then at the end the find
// field (a bottom rule, no plate) and the count. Podcasts' first group is its mode words (followed shows · your episodes). Small draws the sort as ONE button with its
// menu (the active word and a chevron); Compact stacks the head in two 40-tall rows (every control a target). The count is a BOUND text: a row landing re-fires one
// property instead of the head.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using K = Wavee.Themes.Zune.ZuneLibraryKit;
using LR = Wavee.Themes.Zune.ZuneLibraryRules;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Zune;

internal static partial class ZuneLibraryPage
{
    static readonly string[] s_noSuggest = [];

    /// <summary>The head. ONE tree per arm; the tier record's heights and the sort's form are live (the sort button and the kind's words swap under the shared cross-fade).</summary>
    static Element Head(LibraryPageProps p, PageCache c)
    {
        var l = c.Layout;
        // (With the pinned "your episodes" row the head keeps its find field and count in both bodies.)
        bool saved = p.SavedEpisodesMode && p.Episodes is null;
        Element lead = Lead(p, l);
        Element? find = saved ? null : Find(p, l);
        Element? count = saved ? null : Count(p, l.CountArtists);
        // (Beside the pinned "your episodes" row the view is the "..." menu alone: grid and list stay reachable without drawing words the board does not.)
        var viewLayout = p.Episodes is not null ? l with { MenuOnlyView = true } : l;
        Element? view = saved ? null : Embed.Comp(viewLayout, () => new ViewWords(p.View(), p.Size())) with { Key = "lib:view" };

        if (l.Single)
        {
            // Compact: row one the sort and the view, row two the find field and the count; every control 40. On the Short rung (330-699 tall) the head is ONE row: the sort
            // button, the find field and the view's "..." menu (it carries every view); the count goes. Rows are keyed so the crossing keeps the first row and fades the second.
            // (Podcasts' two mode words fill the first row, so its head keeps two rows: its view is still the menu alone.)
            if (l.OneRow && !p.IsPodcasts)
            {
                var one = new List<Element>(3) { lead };
                if (find is not null) one.Add(find.Value);
                else one.Add(new BoxEl { Grow = 1f, MinWidth = 0f });
                if (view is not null) one.Add(view.Value);
                return new BoxEl
                {
                    Key = LR.HeadKey, Direction = 1, Gap = l.HeadGap, Shrink = 0f, MinWidth = 0f, Animate = Design.Reveal.Resize,
                    Children = [new BoxEl { Key = "lib:head:r1", Direction = 0, AlignItems = FlexAlign.Center, Gap = l.HeadGap, MinWidth = 0f, Height = l.HeadH, Children = one.ToArray() }],
                };
            }
            var first = new List<Element>(3) { lead, new BoxEl { Grow = 1f, MinWidth = 0f } };
            if (view is not null) first.Add(view.Value);
            var second = new List<Element>(2);
            if (find is not null) second.Add(find.Value);
            if (count is not null) second.Add(count.Value);
            var rows = new List<Element>(2)
            {
                new BoxEl { Key = "lib:head:r1", Direction = 0, AlignItems = FlexAlign.Center, Gap = l.HeadGap, MinWidth = 0f, Height = l.HeadH, Children = first.ToArray() },
            };
            if (second.Count > 0)
                rows.Add(new BoxEl
                {
                    Key = "lib:head:r2", Direction = 0, AlignItems = FlexAlign.Center, Gap = l.HeadGap, MinWidth = 0f, Height = l.HeadH,
                    Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade, Children = second.ToArray(),
                });
            return new BoxEl { Key = LR.HeadKey, Direction = 1, Gap = l.HeadGap, Shrink = 0f, MinWidth = 0f, Animate = Design.Reveal.Resize, Children = rows.ToArray() };
        }

        var kids = new List<Element>(6) { lead };
        if (view is not null) { kids.Add(K.Divider()); kids.Add(view.Value); }
        kids.Add(new BoxEl { Grow = 1f, MinWidth = 0f });
        if (find is not null) kids.Add(find.Value);
        if (count is not null) kids.Add(count.Value);
        // The head's height is the tier's (Small 32, Standard 28): it eases on a crossing, so the columns under it ride it.
        return new BoxEl
        {
            Key = LR.HeadKey, Direction = 0, Height = l.HeadH, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = LR.GroupGap, MinWidth = 0f,
            Animate = ZuneMotion.HeightResize, Children = kids.ToArray(),
        };
    }

    /// <summary>The head's first group: Podcasts' mode words, the sort button (Small, Compact, the grouped albums under the pane's rung), or the kind's sort words. The button and the words are different trees in ONE
    /// slot: a crossing swaps them under the shared cross-fade in a slot that RESERVES the row's height, so nothing under it jumps. Only the kinds that can show either form swap
    /// (Podcasts keeps its mode words at every tier).</summary>
    static Element Lead(LibraryPageProps p, ZuneLibraryLayout l)
    {
        if (p.IsPodcasts && p.Episodes is null)
            return Embed.Comp(l, () => new ModeWords(p.PodcastsMode())) with { Key = "lib:lead:mode" };
        // Small's sort button, and the grouped albums' wherever that page stands in Small's arrangement (its pane stepped aside under the rung): their five words
        // with the view, the find field and the count run past a 1008 page. The other kinds' words fit there and stay words.
        bool menu = l.SortMenu || (HasGroups(p) && !p.PaneBeside);
        Element form = menu
            ? Embed.Comp(l, () => new SortButton(p.Entity, p.Sort(), p.Desc())) with { Key = "lib:lead:button" }
            : Embed.Comp(l, () => new SortWords(p.Entity, p.Sort(), p.Desc())) with { Key = "lib:lead:words" };
        // The slot's ONE child is an unkeyed column that holds the keyed form: the engine reconciles a slot's lone child in place (key ignored), which would patch the
        // button into the words instead of swapping them; a children LIST matches by key, so the leaving form exits and the entering one enters.
        // The slot's own width eases between the two forms (the words' and the button's), so the view words after it slide instead of jumping.
        return new BoxEl
        {
            Key = "lib:lead", Direction = 1, MinWidth = 0f, MinHeight = l.HeadH, Shrink = 0f, Animate = LR.ColumnResize,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, MinWidth = 0f,
                    Children = [form with { Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade }],
                },
            ],
        };
    }

    /// <summary>The find field: a plain field with the magnifier, the library's filter signal. A bottom rule in the board; the engine's field is the Zune control style's.</summary>
    static Element Find(LibraryPageProps p, ZuneLibraryLayout l)
        => l.Single ? FindPill(p, l) : FindRule(p, l);

    /// <summary>The split pages' find field (Z-Library-*): the magnifier, then a plain field with a 1-DIP bottom rule and no plate, "find in albums", 120 / 160 / 220 wide.</summary>
    static Element FindRule(LibraryPageProps p, ZuneLibraryLayout l)
        => new BoxEl
        {
            Key = "lib:find", Direction = 0, AlignItems = FlexAlign.Center, Gap = LR.FindGap, Shrink = 0f, MinWidth = 0f, Height = l.HeadH,
            Children =
            [
                Icon(Icons.Search, LR.FindGlyph, Tok.TextTertiary),
                TextBox.Create(p.Filter(), options: new TextBox.TextBoxOptions
                {
                    Placeholder = Strings.Theme.Zune.Collection.Library.FindIn(p.Title.ToLower(System.Globalization.CultureInfo.CurrentCulture)), Width = l.FindW, Height = l.HeadH,
                    // The tier's width (120 / 160 / 220) eases on a crossing: the field follows its prop and the row beside it rides the ease.
                    WidthTransition = LR.ColumnResize,
                }),
            ],
        };

    static Element FindPill(LibraryPageProps p, ZuneLibraryLayout l)
        => new BoxEl
        {
            Key = "lib:find", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, Basis = LR.FindW, Grow = l.Single ? 1f : 0f,
            Children =
            [
                AutoSuggestBox.Create(s_noSuggest, Loc.Get(Strings.Library.Filter), text: p.Filter(), queryIcon: Icons.Search, grow: 1f,
                    maxFillWidth: LR.FindW, minHeight: l.HeadH, cornerRadius: R.Shape.For(ShapeRole.Control)),
            ],
        };

    /// <summary>The count as ONE bound text (the host's "312 albums") in a box whose width eases: Huge's albums count adds its artists ("312 albums · 184 artists"),
    /// so a crossing changes the words; the box is pinned to the row's end (its words right-aligned, clipped while it eases), and the find field beside it slides.</summary>
    static Element Count(LibraryPageProps p, bool withArtists) => new BoxEl
    {
        Key = "lib:count", Direction = 0, Justify = FlexJustify.End, AlignItems = FlexAlign.Center, Shrink = 0f, ClipToBounds = true, Animate = LR.ColumnResize,
        Children =
        [
            R.Type.DenseMeta("") with
            {
                // The board's "312 albums": the number and the kind's noun, one ICU plural per kind ("1 album", "18 albums"), cased by the label role.
                // Offline (plan 10.4): the stamp joins the count ("128 albums · updated 3 days ago").
                Text = Prop.Of(() => p.CountKnown.Current() ? CountWords(p, p.Count.Current(), withArtists) + (p.StampTail?.Current() ?? "") : ""), Case = R.Case.For(LabelKind.Label), Color = Tok.TextTertiary, MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f,
            },
        ],
    };

    static string CountWords(LibraryPageProps p, int n, bool withArtists)
    {
        string words = p.Entity switch
        {
            EntityKind.Artist => Strings.Theme.Zune.Collection.Library.CountArtists(n),
            EntityKind.Show => p.IsPodcasts ? Strings.Theme.Zune.Collection.Library.CountShows(n) : Strings.Theme.Zune.Collection.Library.CountAudiobooks(n),
            _ => Strings.Theme.Zune.Collection.Library.CountAlbums(n),
        };
        // Huge's albums head also counts the artists of the groups column ("312 albums · 184 artists").
        if (!withArtists || p.Groups is not { } groups) return words;
        var set = groups.Read();
        return Strings.Theme.Zune.Collection.Library.CountAlbums(set.TotalAlbums) + " · " + Strings.Theme.Zune.Collection.Library.CountArtists(set.Rows.Count);
    }

    // ══ THE SORT WORDS ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"sort" and the kind's words in rail order, each carrying its PERSISTED code (codes are not positions). The lit word is the clamped signal; tapping it flips the
    /// direction (a chevron after it says which way); another word resets to ascending. The signals are the page's INSTANCES, read here so the words follow them.</summary>
    sealed class SortWords(EntityKind kind, Signal<int> sort, Signal<bool> desc) : Component
    {
        public override Element Render()
        {
            float height = UseProps<ZuneLibraryLayout>().HeadH;
            var current = LibraryWordRail.Clamp(kind, sort.Value);
            bool descending = desc.Value;
            var codes = LibraryWordRail.WordsFor(kind);
            var kids = new Element[codes.Length + 1];
            kids[0] = K.LabelText(Loc.Get(Strings.Theme.Zune.Collection.Library.Sort));
            for (int i = 0; i < codes.Length; i++)
            {
                var word = codes[i];
                int code = (int)word;
                bool on = word == current;
                kids[i + 1] = K.Word("lib:sort:" + code.ToString(System.Globalization.CultureInfo.InvariantCulture), Loc.Get(LibraryWordRail.WordKey(word)), on, () =>
                {
                    if (code == (int)LibraryWordRail.Clamp(kind, sort.Peek())) desc.Value = !desc.Peek();
                    else { sort.Value = code; desc.Value = false; }
                }, height, on ? (descending ? Icons.ChevronUp : Icons.ChevronDown) : null);
            }
            return new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = LR.WordGap, MinWidth = 0f, Shrink = 0f, Children = kids };
        }
    }

    /// <summary>The sort as ONE button (the board's "recently added ▾"): the active word and a chevron saying which way, opening a radio menu of the kind's words. Picking the
    /// active word flips the direction, any other resets it to ascending, exactly as the words do.</summary>
    sealed class SortButton(EntityKind kind, Signal<int> sort, Signal<bool> desc) : Component
    {
        NodeHandle _anchor;
        OverlayHandle? _handle;

        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            float height = UseProps<ZuneLibraryLayout>().HeadH;
            var current = LibraryWordRail.Clamp(kind, sort.Value);
            bool descending = desc.Value;

            void Flyout()
            {
                if (Controls.IsNullOverlay(overlay)) return;
                if (_handle is { IsOpen: true } open) { open.Close(); return; }
                _handle = overlay.Open(
                    () => _anchor,
                    () => MenuFlyout.Create(Items(), () => _handle?.Close(), size: OverlayFit.MenuSize),
                    FlyoutPlacement.BottomEdgeAlignedLeft,
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = false });
                _handle.ClosedAction = () => _handle = null;
            }

            return new BoxEl
            {
                Key = "lib:sort", Direction = 0, AlignItems = FlexAlign.Center, Gap = LR.WordChevronGap, Shrink = 0f, Height = height,
                Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, OnClick = Flyout, OnRealized = h => _anchor = h,
                Children =
                [
                    K.WordText(Loc.Get(LibraryWordRail.WordKey(current)), active: true),
                    Icon(descending ? Icons.ChevronUp : Icons.ChevronDown, LR.ChevronGlyph, Tok.TextTertiary),
                ],
            };
        }

        IReadOnlyList<MenuFlyoutItem> Items()
        {
            var words = LibraryWordRail.WordsFor(kind);
            var items = new MenuFlyoutItem[words.Length];
            int active = (int)LibraryWordRail.Clamp(kind, sort.Peek());
            for (int i = 0; i < items.Length; i++)
            {
                var word = words[i];
                int code = (int)word;
                items[i] = MenuFlyoutItem.RadioItem(Loc.Get(LibraryWordRail.WordKey(word)), code == active, () =>
                {
                    if (code == (int)LibraryWordRail.Clamp(kind, sort.Peek())) desc.Value = !desc.Peek();
                    else { sort.Value = code; desc.Value = false; }
                });
            }
            return items;
        }
    }

    /// <summary>Podcasts' two mode words (followed shows · your episodes); the selection is the persisted signal, read here so the words follow it.</summary>
    sealed class ModeWords(Signal<int> mode) : Component
    {
        public override Element Render()
        {
            float height = UseProps<ZuneLibraryLayout>().HeadH;
            int selected = mode.Value;
            return new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = LR.WordGap, MinWidth = 0f, Shrink = 0f,
                Children =
                [
                    K.Word("lib:mode:0", Loc.Get(Strings.Podcast.Reader.FollowedShows), selected == 0, () => mode.Value = 0, height),
                    K.Word("lib:mode:1", Loc.Get(Strings.Podcast.Reader.YourEpisodes), selected == 1, () => mode.Value = 1, height),
                ],
            };
        }
    }

    // ══ THE VIEW WORDS ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"view", then grid and list (each keeps whichever compactness the persisted code already carried), then a "…" opening the four views and the S/M/L steps as a
    /// radio menu. View codes stay 0..3 and stay persisted.</summary>
    sealed class ViewWords(Signal<int> view, Signal<int> size) : Component
    {
        NodeHandle _anchor;
        OverlayHandle? _handle;

        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            float height = UseProps<ZuneLibraryLayout>().HeadH;
            int v = view.Value;   // subscribe: the lit word follows the persisted code
            _ = size.Value;
            bool grid = User.IsGridView(v);

            void Flyout()
            {
                if (Controls.IsNullOverlay(overlay)) return;
                if (_handle is { IsOpen: true } open) { open.Close(); return; }
                _handle = overlay.Open(
                    () => _anchor,
                    () => MenuFlyout.Create(Items(), () => _handle?.Close(), size: OverlayFit.MenuSize),
                    FlyoutPlacement.BottomEdgeAlignedRight,
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = false });
                _handle.ClosedAction = () => _handle = null;
            }

            // The Short Compact head carries the "..." menu alone (its radio items hold every view); the words fade out of the row, the menu keeps its node.
            bool menuOnly = UseProps<ZuneLibraryLayout>().ViewMenuOnly;
            var more = new BoxEl
            {
                Key = "lib:view:more", Width = Math.Max(LR.ViewMoreEdge, height), Height = height, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Cursor = CursorId.Hand, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, OnClick = Flyout,
                Children = [Icon(Icons.More, LR.ViewMoreGlyph, Tok.TextSecondary)],
            };
            Element[] kids = menuOnly
                ? [more]
                :
                [
                    K.LabelText(Loc.Get(Strings.Theme.Zune.Collection.Library.View)) with { Key = "lib:view:label", Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade },
                    K.Word("lib:view:grid", Loc.Get(Strings.Library.View.Grid), grid, () => view.Value = User.IsCompactView(view.Peek()) ? 2 : 3, height) with { Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade },
                    K.Word("lib:view:list", Loc.Get(Strings.Library.View.List), !grid, () => view.Value = User.IsCompactView(view.Peek()) ? 0 : 1, height) with { Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade },
                    more,
                ];
            return new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = LR.WordGap, MinWidth = 0f, Shrink = 0f, OnRealized = h => _anchor = h,
                Children = kids,
            };
        }

        IReadOnlyList<MenuFlyoutItem> Items()
        {
            int v = view.Peek(), s = size.Peek();
            bool grid = User.IsGridView(v);
            string[] views = [Strings.Library.View.CompactList, Strings.Library.View.List, Strings.Library.View.CompactGrid, Strings.Library.View.Grid];
            string[] sizes = [Strings.Theme.Zune.Collection.Library.SizeSmall, Strings.Theme.Zune.Collection.Library.SizeMedium, Strings.Theme.Zune.Collection.Library.SizeLarge];
            var items = new List<MenuFlyoutItem>(views.Length + sizes.Length + 1);
            for (int i = 0; i < views.Length; i++)
            {
                int code = i;
                items.Add(MenuFlyoutItem.RadioItem(Loc.Get(views[i]), v == code, () => view.Value = code));
            }
            items.Add(MenuFlyoutItem.Separator);
            for (int i = 0; i < sizes.Length; i++)
            {
                int step = i;
                items.Add(MenuFlyoutItem.RadioItem(Loc.Get(sizes[i]), s == step, () => size.Value = step, enabled: grid));
            }
            return items;
        }
    }
}
