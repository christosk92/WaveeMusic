// ── Themes/WinUi/Structure/Views/Artist/WinUiArtistPivot.cs — WinUI's artist pivot (themes plan 6.2; P6 W6a) ─────────────────────────────────────────
//
// A SelectorBar (Overview · Albums · Singles & EPs · Compilations · Appears on · About; 14/20 words, 40 tall items, the accent pill under the lit one), sticky under the head's 48 bar on
// the content layer with a hairline at its foot, on the tier's inset. The tabs after Overview are the core's pivot destinations (`ArtistPageProps.Pivot`, in the plan's order); Overview
// scrolls home. The lit tab is the scroll spy's answer (`ArtistPageProps.Active`, -2 above the first section = Overview). Its own height (the 40 items and the 1-px hairline, 41) under the
// bar's is what `ArtistTierPolicy.BandClearance` answers, so a click parks the section exactly under it and the spy measures from the same edge.
//
// ONE PILL stands under the lit tab and slides to the next one (`PivotHost`): the stock bar's pill belongs to its item, so it could only leave one tab and open under another.
//
// Each tab is a keyed child of its own component; the bar re-renders only when the lit tab or the tab set changes (it reads `Active` alone), never per scroll step.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

internal static class WinUiArtistPivot
{
    /// <summary>The sticky bar. A box around the component (a sticky with no scope clamps to its immediate parent, the page column: a component's own root never pins).
    /// The box inside it is the part that settles in with the page (<see cref="WinUiArtistMotion"/>): the sticky box's own pose is the scroll's.</summary>
    public static Element Bar(ArtistPageProps p, float inset, WinUiArtistLatch latch)
    {
        var labels = new string[p.Pivot.Count + 1];
        labels[0] = Loc.Get(Strings.Theme.Winui.Detail.Overview);
        int at = 1;
        for (int i = 0; i < p.Sections.Count && at < labels.Length; i++)
        {
            var slot = p.Sections[i];
            if (slot.Anchor is null) continue;
            labels[at] = slot.Section switch
            {
                ArtistSection.AppearsOn => Loc.Get(Strings.Artist.AppearsOn),
                ArtistSection.Biography => Loc.Get(Strings.Theme.Winui.Detail.About),
                _ => p.Pivot[at - 1].Label,
            };
            at++;
        }
        for (; at < labels.Length; at++) labels[at] = p.Pivot[at - 1].Label;
        var clicks = new Action[labels.Length];
        clicks[0] = p.ScrollToTop;
        for (int i = 1; i < clicks.Length; i++) clicks[i] = p.Pivot[i - 1].OnClick;
        return new BoxEl
        {
            Key = "artist-pivot-sticky", Direction = 1, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Key = "artist-pivot-part", Direction = 1, MinWidth = 0f, OnRealized = latch.OnPart[WinUiArtistLatch.Tabs],
                    Layout = latch.Landing ? WinUiArtistMotion.OpenTabs : null,
                    Children = [Embed.Comp(new PivotProps(labels, clicks, p.Active, inset), static () => new PivotHost()) with { Key = "artist-pivot" }],
                },
            ],
        }.Sticky(WinUiDetailRules.BandHeight);
    }

    sealed record PivotProps(string[] Labels, Action[] Clicks, IReadSignal<int> Active, float Inset)
    {
        public bool Equals(PivotProps? o)
        {
            if (ReferenceEquals(this, o)) return true;
            if (o is null || !ReferenceEquals(Active, o.Active) || Inset != o.Inset || Labels.Length != o.Labels.Length) return false;
            for (int i = 0; i < Labels.Length; i++)
                if (!string.Equals(Labels[i], o.Labels[i], StringComparison.Ordinal)) return false;
            return true;
        }

        public override int GetHashCode() => HashCode.Combine(Labels.Length, Active, Inset);
    }

    sealed class PivotHost : Component, IPropsHost
    {
        PivotProps? _latest;
        readonly Signal<PivotProps?> _props = new(null);
        Action<int>? _change;
        /// <summary>The one pill's place: its lead inside the strip, -1 until the lit tab has been laid out.</summary>
        readonly Signal<float> _pillX = new(-1f);
        readonly Dictionary<string, NodeHandle> _items = [];
        string[] _keys = [];
        NodeHandle _strip;
        TemplateParts? _parts;

        public void ApplyProps(object props)
        {
            _latest = (PivotProps)props;
            _props.Value = _latest;
        }

        public override Element Render()
        {
            _ = _props.Value;
            var p = _latest!;
            // The lit tab: the spy's section plus Overview's slot; nothing lit above the first section lights Overview.
            int active = p.Active.Value;
            int selected = active >= 0 && active + 1 < p.Labels.Length ? active + 1 : 0;
            _change ??= i => { if (_latest is { } live && (uint)i < (uint)live.Clicks.Length) live.Clicks[i](); };
            var style = new SelectorBarStyle
            {
                ShowPill = false, RestColor = Tok.TextSecondary, SelectedColor = Tok.TextPrimary, ItemHeight = WinUiArtistRules.PivotItemHeight,
                ItemPadding = WinUiArtistRules.PivotItemPadding, ItemGap = WinUiArtistRules.PivotGap,
            };
            // The word stands clear of the pill's place at the item's foot (W-Artist: the bar 3 tall, 8 above the item's bottom, 4 under the word). The pill is
            // no part of an item: one pill for the strip slides to the lit tab, whose place is read off the live items (their real words) after layout.
            _parts ??= new TemplateParts
            {
                [SelectorBar.PartItem] = e => e with
                {
                    Justify = FlexJustify.End,
                    Padding = new Edges4(0f, 0f, 0f, WinUiArtistRules.PivotPillLift + WinUiArtistRules.PivotPillHeight + WinUiArtistRules.PivotPillGap),
                    OnRealized = h => _items[e.Key!] = h,
                },
            };
            if (_keys.Length != p.Labels.Length)
            {
                _keys = new string[p.Labels.Length];
                for (int i = 0; i < _keys.Length; i++) _keys[i] = "artist-tab:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            var measured = new HashCode();
            measured.Add(selected);
            measured.Add(Tok.Epoch);
            foreach (string label in p.Labels) measured.Add(label);
            UseLayoutEffect(() =>
            {
                var scene = Context.Scene;
                if (scene is null || !scene.IsLive(_strip) || !_items.TryGetValue(_keys[selected], out var item) || !scene.IsLive(item)) return;
                RectF tab = scene.AbsoluteRect(item);
                _pillX.SetIfChanged(tab.X - scene.AbsoluteRect(_strip).X + (tab.W - WinUiArtistRules.PivotPillWidth) / 2f);
            }, DepKey.From(measured.ToHashCode()));
            float pillX = _pillX.Value;
            Element pill = new BoxEl
            {
                Key = "artist-pivot-pill", HitTestVisible = false, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Start,
                Width = WinUiArtistRules.PivotPillWidth, Height = WinUiArtistRules.PivotPillHeight, Corners = CornerRadius4.All(1f), Fill = Tok.AccentDefault,
                Margin = new Edges4(MathF.Max(0f, pillX), 0f, 0f, WinUiArtistRules.PivotPillFoot), Visible = pillX >= 0f,
                Layout = Design.Reduced ? null : WinUiArtistMotion.PivotPill,
            };
            // A FRESH signal per render: the spy, not the control, is the truth; a click scrolls and the spy then lights the tab.
            Element bar = SelectorBar.Create(p.Labels, new Signal<int>(selected), onChange: _change, style: style, parts: _parts, itemKeys: _keys);
            Element scroller = new ScrollEl
            {
                Horizontal = true, ContentSized = true, Grow = 1f, Basis = 0f, MinWidth = 0f,
                SuppressScrollBar = true, AutoEdgeFade = true, EdgeCues = ScrollEdgeCues.None,
                Content = new BoxEl
                {
                    ZStack = true, Shrink = 0f, Height = WinUiArtistRules.PivotItemHeight, OnRealized = h => _strip = h, Children = [bar, pill],
                },
            };
            // NO FILL: the band paints nothing of its own (an opaque stand-in read lighter than the translucent page layer over Mica, edge to edge); the
            // page's content cuts itself at the band's lower edge instead (`StickyClip(PivotClearance)` on the magazine, `WinUiArtistPage`).
            // The page's side insets are spacers that ease (a crossing changes them), never padding.
            return WinUiArtistPage.Inset("artist-pivot", p.Inset, new BoxEl
            {
                Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
                Children =
                [
                    new BoxEl { Direction = 0, Height = WinUiArtistRules.PivotItemHeight, MinWidth = 0f, Children = [scroller] },
                    new BoxEl { Height = WinUiArtistRules.PivotHairline, AlignSelf = FlexAlign.Stretch, Fill = Prop.Of(static () => Tok.StrokeDividerDefault) },
                ],
            });
        }
    }
}
