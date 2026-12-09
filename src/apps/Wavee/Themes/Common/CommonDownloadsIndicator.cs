// ── Themes/Common/CommonDownloadsIndicator.cs — the global downloads indicator and its flyout (`Shell.DownloadsIndicator`, visuals concept 4b) ──
//
// The user can always see what downloads are doing, from any page, without opening the Downloads page: one indicator per window, at a fixed
// slot every route shows, and a flyout on click. The shell places it per theme (`Downloads.Indicator(form)`):
//
//   NavRow     WinUI's sidebar footer: a nav row pinned above Settings. Its 16-DIP glyph is the overall progress ring, its subline
//              "3 of 41 · 12.4 MB/s". Two lines tall in every state, so nothing moves.
//   Button     the titlebar's right group (Classic always; WinUI with the sidebar collapsed or at Compact): a square icon button, the glyph in
//              a progress ring, a count badge.
//   WordLine   Zune's band, before the profile word: "downloading 3 · 34%" over a 2-DIP line track the width of the words. Its width is
//              reserved at Idle (the words go, their place stays).
//   Disc       Zune at Compact: an outline ring disc whose ring is the progress.
//
// States (the core's `DownloadsActivity` and words): Idle (the plain entry), Active (ring, count, speed), Blocked (pause bars, the reason),
// Attention (a critical dot, "2 need attention"), Offline ("Waiting for connection · 41"), Finished ("Downloaded · 12 songs" for 4 s, the Downloaded
// mark; M5).
//
// The flyout (360 wide, the popup's own chrome, so Zune's is its flat square): the overall line and bar, Speed · Time left · Free on C:, the three
// running items with name, bar and percent, "+38 waiting", at most one banner line, then Pause all / Resume all and Open Downloads.
//
// Every figure is BOUND to the board's live slots (cached words by quantised key); the ring re-renders only per 2 % of progress.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Rules = Wavee.Themes.Common.CommonDownloadsRules;

namespace Wavee.Themes.Common;

/// <summary>The global downloads indicator.</summary>
internal static class CommonDownloadsIndicator
{
    /// <summary>The registered template of <see cref="ViewKeys.DownloadsIndicator"/>.</summary>
    public static Element Template(DownloadsIndicatorProps props, in ViewContext ctx)
        => Embed.Comp(props, static () => new DownloadsIndicatorView());
}

/// <summary>The indicator in its form, and the flyout it opens.</summary>
internal sealed class DownloadsIndicatorView : CommonTierComponent
{
    NodeHandle _anchor = NodeHandle.Null;
    OverlayHandle? _flyout;
    IOverlayService? _overlay;
    DownloadsIndicatorProps? _props;
    Action<NodeHandle>? _realize;
    Action? _toggle;

    public override Element Render()
    {
        var p = UseProps<DownloadsIndicatorProps>();
        _props = p;
        _overlay = UseContext(Overlay.Service);
        _realize ??= h => _anchor = h;
        _toggle ??= Toggle;

        // It stands on every page: it watches the 4 Hz figures while it is mounted and active.
        var watching = UseRef(false);
        UseEffect(() =>
        {
            Watch(p, watching, true);
            return () => Watch(p, watching, false);
        }, DepKey.Empty);
        UseActivation(onActivated: () => Watch(p, watching, true), onDeactivated: () => Watch(p, watching, false));

        // The ring follows the overall fraction in 2 % steps: a determinate ring re-renders its arc per change, so a tick must not reach it.
        var ring = UseFloatSignal(0f);
        UseSignalEffect(() =>
        {
            float q = MathF.Round(p.Total.Fraction.Value * Rules.RingSteps) / Rules.RingSteps;
            if (q != ring.Peek()) ring.Value = q;
        });

        DownloadsTotals t = p.Totals.Value;
        float target = CommonTiers.Target(ReadTier().Window);
        return p.Form switch
        {
            DownloadsIndicatorForm.NavRow => NavRow(p, t, ring),
            DownloadsIndicatorForm.WordLine => WordLine(p, t),
            DownloadsIndicatorForm.Disc => Disc(t, ring, target),
            _ => ButtonForm(t, ring, target),
        };
    }

    static void Watch(DownloadsIndicatorProps p, Ref<bool> watching, bool on)
    {
        if (watching.Value == on) return;
        watching.Value = on;
        p.Watching(on);
    }

    void Toggle()
    {
        if (_flyout is { IsOpen: true } open) { open.Close(); return; }
        if (_overlay is not { } overlay || _props is not { } props) return;
        OverlayHandle? opened = null;
        var flyout = new FlyoutProps(props, () => opened?.Close());
        FlyoutPlacement placement = props.Form switch
        {
            DownloadsIndicatorForm.NavRow => FlyoutPlacement.RightEdgeAlignedBottom,
            _ => FlyoutPlacement.BottomEdgeAlignedRight,
        };
        opened = overlay.Open(() => _anchor, () => Embed.Comp(flyout, static () => new DownloadsFlyout()), placement,
            // A card of words and verbs, not a menu: the popup's own chrome (each theme's flyout plate), kept inside the window.
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = true });
        _flyout = opened;
        opened.ClosedAction = () => { if (ReferenceEquals(_flyout, opened)) _flyout = null; };
    }

    /// <summary>The 16-DIP glyph: the progress ring while something runs, pause bars while everything waits, the plain download glyph otherwise.</summary>
    static Element Glyph(DownloadsActivity activity, FloatSignal ring, float size) => activity switch
    {
        DownloadsActivity.Active => ProgressRing.Create(ring, size, track: Tok.FillSubtleSecondary),
        DownloadsActivity.Blocked => Ui.Icon(Icons.Pause, size, Tok.TextSecondary),
        DownloadsActivity.Offline => Ui.Icon(Icons.Clock, size, Tok.TextSecondary),
        // Just finished (M5): the Downloaded mark, the accent disc, for the note's few seconds.
        DownloadsActivity.Finished => CommonDownloadsMarks.Glyph(DownloadMark.Downloaded, 1f, new DownloadMarkLook(size, Rules.HeaderRing, Rules.HeaderGlyph),
            Prop.Of(static () => Tok.TextSecondary)),
        _ => Ui.Icon(Icons.Download, size, Tok.TextPrimary),
    };

    static BoxEl Dot() => new()
    {
        Width = Rules.DotSize, Height = Rules.DotSize, Shrink = 0f, Corners = Radii.FullAll, Fill = Tok.SystemFillCritical,
    };

    // ── NavRow (WinUI's sidebar footer) ───────────────────────────────────────────────────────────────────────────────

    Element NavRow(DownloadsIndicatorProps p, in DownloadsTotals t, FloatSignal ring)
    {
        var total = p.Total;
        Func<int, string> speed = p.SpeedText;
        bool active = t.Activity == DownloadsActivity.Active;
        // The subline is reserved in every state (an empty line at Idle), so the row is always two lines tall.
        var sub = new List<Element>(3)
        {
            R.Type.DenseMeta(t.ActivityText) with
            {
                Color = t.Activity == DownloadsActivity.Attention ? Tok.SystemFillCritical : Tok.TextSecondary, MaxLines = 1, Shrink = 0f,
                Case = R.Case.For(LabelKind.Label),
            },
        };
        if (active)
        {
            sub.Add(R.Type.DenseMeta(" · ") with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f });
            sub.Add(R.Type.DenseMeta("") with
            {
                Text = Prop.Of(() => speed(total.SpeedKey.Value)), Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            });
        }
        TextEl label = R.Type.DenseMeta(" ");
        return new BoxEl
        {
            // The glyph and the label stand on the pane's own row columns (Settings' below it: the glyph 12 in, the label 16 after it).
            Key = Rules.IndicatorKey, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.L, Height = Rules.NavRowHeight, MinWidth = 0f,
            Padding = new Edges4(Spacing.M, 0f, Spacing.M, 0f), Corners = Radii.ControlAll,
            Role = AutomationRole.Button, Focusable = true, OnClick = _toggle, OnRealized = _realize,
            Children =
            [
                new BoxEl
                {
                    ZStack = true, Width = Rules.GlyphSize, Height = Rules.GlyphSize, Shrink = 0f,
                    Children = t.Activity == DownloadsActivity.Attention
                        ? [Glyph(t.Activity, ring, Rules.GlyphSize), Dot() with { AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.End }]
                        : [Glyph(t.Activity, ring, Rules.GlyphSize)],
                },
                new BoxEl
                {
                    Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f,
                    Children =
                    [
                        R.Type.DenseTitle(Loc.Get(Strings.Nav.Downloads)) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Case = R.Case.For(LabelKind.Navigation) },
                        new BoxEl { Direction = 0, MinWidth = 0f, MinHeight = label.LineHeight, Children = sub.ToArray() },
                    ],
                },
            ],
        }.Interactive(Interaction.Subtle);
    }

    // ── Button (a titlebar's right group) ─────────────────────────────────────────────────────────────────────────────

    Element ButtonForm(in DownloadsTotals t, FloatSignal ring, float target)
    {
        float edge = target > 0f ? target : Rules.ButtonEdge;
        int count = t.Activity switch
        {
            DownloadsActivity.Active => t.Running,
            DownloadsActivity.Attention => t.Problems,
            DownloadsActivity.Idle => 0,
            _ => t.Waiting,
        };
        var layers = new List<Element>(2)
        {
            new BoxEl
            {
                Width = edge, Height = edge, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = Radii.ControlAll,
                Fill = Tok.FillSubtleSecondary, HoverFill = Tok.FillSubtleTertiary, PressedFill = Tok.FillSubtleTertiary,
                Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = _toggle, OnRealized = _realize,
                Children = [Glyph(t.Activity, ring, Rules.GlyphSize)],
            },
        };
        if (count > 0)
            layers.Add(Badge(count, t.Activity) with { AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.End, Margin = new Edges4(0f, Rules.BadgeOverhang, Rules.BadgeOverhang, 0f) });
        return new BoxEl
        {
            Key = Rules.IndicatorKey, ZStack = true, Width = edge, Height = edge, Shrink = 0f,
            Children = layers.ToArray(),
        };
    }

    static BoxEl Badge(int count, DownloadsActivity activity) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, MinWidth = Rules.BadgeEdge, Height = Rules.BadgeEdge,
        Padding = new Edges4(Spacing.XS, 0f, Spacing.XS, 0f), Corners = Radii.FullAll, HitTestVisible = false,
        Fill = activity switch
        {
            DownloadsActivity.Active => Tok.AccentDefault,
            DownloadsActivity.Attention => Tok.SystemFillCritical,
            _ => Tok.TextTertiary,
        },
        Children = [new TextEl(FormatCache.Int(count)) { Size = Rules.BadgeTextSize, LineHeight = Rules.BadgeEdge, Weight = Rules.BadgeWeight, Color = Tok.TextOnAccentPrimary }],
    };

    // ── WordLine (Zune's band) ────────────────────────────────────────────────────────────────────────────────────────

    Element WordLine(DownloadsIndicatorProps p, in DownloadsTotals t)
    {
        var total = p.Total;
        Func<int, string> percent = p.PercentText;
        bool idle = t.Activity == DownloadsActivity.Idle;
        bool active = t.Activity == DownloadsActivity.Active;
        var words = new List<Element>(2)
        {
            R.Type.DenseMeta(active ? Strings.Downloads.Indicator.Word(t.Running) : t.ActivityText) with
            {
                Color = t.Activity == DownloadsActivity.Attention ? Tok.SystemFillCritical : Tok.TextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis,
                Shrink = 1f, MinWidth = 0f, Case = R.Case.For(LabelKind.Label),
            },
        };
        if (active)
            words.Add(R.Type.DenseMeta("") with
            {
                Text = Prop.Of(() => percent((int)(total.Fraction.Value * 100f))), Color = Tok.TextPrimary, MaxLines = 1, Shrink = 0f,
            });
        return new BoxEl
        {
            // The whole slot is the target: the 180 wide and a button tall, the words and the track centred in it.
            Key = Rules.IndicatorKey, Width = Rules.WordLineWidth, MinHeight = Rules.ButtonEdge, Shrink = 0f, Direction = 1, Justify = FlexJustify.Center, AlignItems = FlexAlign.End,
            // Idle: the words go and their place stays (nothing in the band moves).
            Opacity = idle ? 0f : 1f, HitTestVisible = !idle,
            Role = AutomationRole.Button, Focusable = !idle, Cursor = CursorId.Hand, OnClick = _toggle, OnRealized = _realize,
            Children =
            [
                new BoxEl
                {
                    Direction = 1, Gap = Rules.WordLineGap, Width = Rules.WordLineWidth, AlignItems = FlexAlign.End,
                    Children =
                    [
                        new BoxEl { Direction = 0, MinWidth = 0f, Children = words.ToArray() },
                        // The line track under the slot (the theme's bar style: Zune's square 2-DIP line), accent while it runs.
                        CommonDownloads.Bar(Prop.Of(() => total.Fraction.Value * Rules.WordLineWidth), Prop.Of(static () => Tok.AccentDefault), Rules.WordLineWidth),
                    ],
                },
            ],
        };
    }

    // ── Disc (Zune at Compact) ────────────────────────────────────────────────────────────────────────────────────────

    Element Disc(in DownloadsTotals t, FloatSignal ring, float target)
    {
        float edge = MathF.Max(target, Rules.DiscEdge);
        return new BoxEl
        {
            Key = Rules.IndicatorKey, ZStack = true, Width = edge, Height = edge, Shrink = 0f,
            Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = _toggle, OnRealized = _realize,
            Children =
            [
                t.Activity == DownloadsActivity.Active
                    ? ProgressRing.Create(ring, Rules.DiscEdge, track: Tok.StrokeControlStrongDefault)
                    : new BoxEl { Width = Rules.DiscEdge, Height = Rules.DiscEdge, Corners = Radii.FullAll, BorderWidth = Rules.DiscStroke, BorderColor = Tok.StrokeControlStrongDefault },
                new BoxEl
                {
                    Width = edge, Height = edge, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Children = [t.Activity switch
                    {
                        DownloadsActivity.Blocked => Ui.Icon(Icons.Pause, Rules.GlyphSize, Tok.TextPrimary),
                        DownloadsActivity.Finished => Glyph(t.Activity, ring, Rules.GlyphSize),
                        _ => Ui.Icon(Icons.Download, Rules.GlyphSize, Tok.TextPrimary),
                    }],
                },
            ],
        };
    }
}

/// <summary>The flyout's props: the indicator's, and the close of its own popup.</summary>
internal sealed record FlyoutProps(DownloadsIndicatorProps Indicator, Action Close);

/// <summary>The indicator's flyout (see the file header). Re-renders on the totals and the running items (events); the figures are bound.</summary>
internal sealed class DownloadsFlyout : CommonTierComponent
{
    public override Element Render()
    {
        var fp = UseProps<FlyoutProps>();
        var p = fp.Indicator;
        DownloadsTotals t = p.Totals.Value;
        IReadOnlyList<DownloadsRow> active = p.Active.Value;
        float target = CommonTiers.Target(ReadTier().Window);
        var viewport = UseContextSignal(Viewport.Size);
        float width = MathF.Max(0f, MathF.Min(Rules.FlyoutWidth, viewport.Value.Width - 2f * Spacing.L));
        float bar = MathF.Max(0f, width - 2f * Rules.FlyoutPad);
        var total = p.Total;
        Func<int, string> speed = p.SpeedText, eta = p.EtaText, percent = p.PercentText;
        Func<long, string> bytes = p.BytesText;

        var kids = new List<Element>(10)
        {
            // "Downloading 3 of 41 · 1.2 GB of 3.4 GB"
            new BoxEl
            {
                Direction = 0, MinWidth = 0f, Wrap = true,
                Children =
                [
                    R.Type.DenseTitle(t.Items > 0 ? t.FlyoutTitle : Loc.Get(Strings.Downloads.Empty.Title)) with { MaxLines = 1, Shrink = 0f, Case = R.Case.For(LabelKind.Heading) },
                    R.Type.DenseMeta(t.Items > 0 ? " · " : "") with { Color = Tok.TextSecondary, Shrink = 0f },
                    t.Items > 0
                        ? R.Type.DenseMeta("") with { Text = Prop.Of(() => bytes(total.DoneKey.Value)), Color = Tok.TextSecondary, Shrink = 0f }
                        : R.Type.DenseMeta(""),
                    R.Type.DenseMeta(t.TotalText) with { Color = Tok.TextSecondary, Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                ],
            },
            CommonDownloads.Bar(Prop.Of(() => total.Fraction.Value * bar), Prop.Of(static () => Tok.AccentDefault), bar),
            new BoxEl
            {
                Direction = 0, Gap = Spacing.S, MinWidth = 0f,
                Children =
                [
                    Figure(Prop.Of(() => speed(total.SpeedKey.Value)), Loc.Get(Strings.Downloads.Figure.Speed)),
                    Figure(Prop.Of(() => eta(total.EtaKey.Value)), Loc.Get(Strings.Downloads.Figure.TimeLeft)),
                    Figure(t.FreeText, t.FreeLabel),
                ],
            },
            new BoxEl { Height = Rules.TileBorder, Fill = Tok.StrokeDividerDefault },
        };
        IReadOnlyList<DownloadsLive> live = p.Live;
        for (int i = 0; i < active.Count; i++)
        {
            DownloadsRow row = active[i];
            int slot = row.LiveSlot;
            if ((uint)slot >= (uint)live.Count) continue;
            DownloadsLive l = live[slot];
            kids.Add(new BoxEl
            {
                Direction = 1, Gap = Spacing.XS, MinWidth = 0f,
                Children =
                [
                    new BoxEl
                    {
                        Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, MinWidth = 0f,
                        Children =
                        [
                            R.Type.DenseTitle(row.Title) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                            R.Type.DenseMeta(row.Group.Length > 0 ? " · " + row.Group : "") with
                            {
                                Color = Tok.TextTertiary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Grow = 1f,
                            },
                            R.Type.DenseMeta("") with { Text = Prop.Of(() => percent((int)(l.Fraction.Value * 100f))), Color = Tok.TextSecondary, Shrink = 0f },
                        ],
                    },
                    CommonDownloads.Bar(Prop.Of(() => l.Fraction.Value * bar), Prop.Of(static () => Tok.AccentDefault), bar),
                ],
            });
        }
        if (t.MoreText.Length > 0) kids.Add(R.Type.DenseMeta(t.MoreText) with { Color = Tok.TextSecondary });
        if (t.Banner != DownloadsBanner.None)
        {
            var line = new List<Element>(2)
            {
                R.Type.DenseMeta(t.BannerTitle) with { Grow = 1f, Shrink = 1f, MinWidth = 0f, Wrap = TextWrap.WrapWholeWords },
            };
            if (t.BannerAction.Length > 0) line.Add(CommonTouch.Link(t.BannerAction, p.BannerAct, target));
            kids.Add(new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f, Corners = Radii.ControlAll,
                Padding = new Edges4(Spacing.M, Spacing.S, Spacing.M, Spacing.S), Fill = Tok.FillSubtleSecondary,
                Children = line.ToArray(),
            });
        }
        Action close = fp.Close;
        kids.Add(new BoxEl
        {
            Direction = 0, Gap = Spacing.S, MinWidth = 0f,
            Children =
            [
                CommonTouch.Button(Loc.Get(t.PausedAll ? Strings.Downloads.ResumeAll : Strings.Downloads.PauseAll),
                    () => p.PauseAll(!p.Totals.Peek().PausedAll), target) with { Grow = 1f, Basis = 0f, MinWidth = 0f },
                CommonTouch.Button(Loc.Get(Strings.Downloads.Indicator.Open), () => { close(); p.Open(); }, target, accent: true) with { Grow = 1f, Basis = 0f, MinWidth = 0f },
            ],
        });
        return new BoxEl
        {
            Key = Rules.FlyoutKey, Direction = 1, Gap = Spacing.M, Width = width, MinWidth = 0f, Shrink = 0f,
            Padding = Edges4.All(Rules.FlyoutPad), Children = kids.ToArray(),
        };
    }

    static BoxEl Figure(Prop<string> value, string label)
    {
        TextEl figure = R.Type.DenseTitle("") with { Text = value, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f };
        return new BoxEl
        {
            Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
            Children =
            [
                new BoxEl { Direction = 0, MinHeight = figure.LineHeight, MinWidth = 0f, Children = [figure] },
                R.Type.DenseMeta(label) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Case = R.Case.For(LabelKind.Label) },
            ],
        };
    }
}
