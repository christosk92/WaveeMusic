// ── Themes/Common/CommonDownloadsMarks.cs — the download marks and the header Download control (visuals concept sections 2, 3 and 4.1) ──
//
// THE MARK (section 2). One glyph in the existing 14-DIP slot (2-DIP ring, 8-DIP glyph; a theme passes its own sizes):
//   Cached       the old "On this PC" ring in the row's ink (shown only where the cache plays: Q1 outcome B hides it offline)
//   Waiting      a tertiary ring with a small clock
//   Downloading  the ring IS the progress: a faint track, the accent arc clockwise from 12 o'clock, the arrow inside
//   Downloaded   a filled accent disc with the on-accent arrow
//   Paused       a secondary ring with the pause bars
//   Attention    a critical ring with "!"
// A row's mark is a small component (`Row`) that reads the row's entity through a thunk (a bound table's recycled row), so an
// inventory change re-renders the mark alone, never the row; the progress re-renders only per step (a memo quantises it).
// The sync marks outrank it in the same slot (offline plan 10.5): the theme passes the suppression.
//
// THE CONTROL (sections 3 and 4.1). One home for the verb: the header's Download control, in the theme's form:
//   Worded   WinUI: a bordered button with the mark and the state's words, as wide as its widest state ("Downloading 100%")
//   Square   Classic (and WinUI's glyph fold): a square icon button whose glyph is the mark; the tooltip names the state
//   Disc     Zune: an outline ring disc whose ring is the progress, with the state's lowercase word reserved at its widest
//   Mark     the Compact header: the state mark only (the verb is in the More menu: `WithDownloadRow`)
//   Ring     an episode row (visuals 4.5): no plate, the mark itself is the button (Off: an outline ring with the arrow), its words the tooltip and
//            the accessible name; always there at rest while the provider downloads episodes, and no slot at all while it does not
// Pressing it downloads (Off), retries (Needs attention), or opens the remove confirm under it (every other state; an episode that is
// not stored yet cancels at once). It is not drawn where no provider offers downloads. Every word is the core's (OfflineUi).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Rules = Wavee.Themes.Common.CommonDownloadsRules;

namespace Wavee.Themes.Common;

/// <summary>The header control's shape per theme.</summary>
internal enum DownloadControlForm : byte { Worded, Square, Disc, Mark, Ring, Framed }

/// <summary>What a <see cref="DownloadControlForm.Framed"/> control hands its theme's frame: the state's glyph (the row mark at the theme's look; Off the
/// plain arrow), its words, the press and the anchor (the frame sets them as its root's OnClick and OnRealized, so the remove confirm stands under it),
/// and whether it takes a press (an Unavailable episode does not).</summary>
internal readonly record struct DownloadControlFrame(Element Glyph, string Label, Action Press, Action<NodeHandle> Realized, bool Enabled);

/// <summary>A mark's geometry: the slot's edge, the ring's stroke and the glyph's size (a theme's own list rules), and the theme's arrow (Zune keeps its
/// U+E74B; null: <c>Icons.Download</c>).</summary>
internal readonly record struct DownloadMarkLook(float Edge, float Ring, float Glyph, string? Arrow = null)
{
    public string ArrowGlyph => Arrow ?? Icons.Download;
}

/// <summary>The download marks and the header control.</summary>
internal static class CommonDownloadsMarks
{
    // ══ the glyph ════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The mark <paramref name="mark"/> at <paramref name="look"/>, the ring at <paramref name="fraction"/> while downloading. The cache's
    /// ring and the waiting and paused rings take <paramref name="ink"/> (the row's subline ink, the accent on the playing row).</summary>
    public static BoxEl Glyph(DownloadMark mark, float fraction, DownloadMarkLook look, Prop<ColorF> ink)
    {
        float e = look.Edge;
        BoxEl Ring(Prop<ColorF> color, string glyph, Prop<ColorF> glyphInk) => new()
        {
            Width = e, Height = e, Shrink = 0f, Corners = Radii.Circle(e), BorderWidth = look.Ring, BorderColor = color,
            AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
            Children = [Ui.Icon(glyph, look.Glyph) with { Color = glyphInk }],
        };
        switch (mark)
        {
            case DownloadMark.Cached:
                return Ring(ink, look.ArrowGlyph, ink);
            case DownloadMark.Waiting:
                return Ring(Prop.Of(static () => Tok.TextTertiary), Icons.Clock, Prop.Of(static () => Tok.TextTertiary));
            case DownloadMark.Paused:
                return Ring(Prop.Of(static () => Tok.TextSecondary), Icons.Pause, Prop.Of(static () => Tok.TextSecondary));
            case DownloadMark.Attention:
                return Ring(Prop.Of(static () => Tok.SystemFillCritical), Icons.Important, Prop.Of(static () => Tok.SystemFillCritical));
            case DownloadMark.Downloaded:
                return new BoxEl
                {
                    Width = e, Height = e, Shrink = 0f, Corners = Radii.Circle(e), Fill = Tok.AccentDefault, HitTestVisible = false,
                    AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Children = [Ui.Icon(look.ArrowGlyph, look.Glyph) with { Color = Tok.TextOnAccentPrimary }],
                };
            case DownloadMark.Downloading:
            {
                float sweep = Math.Clamp(fraction, 0f, 1f) * 360f;
                // Starting (nothing stored yet): a short accent arc says it moves (the concept's indeterminate start).
                if (sweep < Rules.MarkMinSweep) sweep = Rules.MarkMinSweep;
                return new BoxEl
                {
                    ZStack = true, Width = e, Height = e, Shrink = 0f, HitTestVisible = false,
                    Children =
                    [
                        new BoxEl { Width = e, Height = e, Arc = new ArcSpec(TrackInk, look.Ring, 0f, 360f, RoundCaps: false) },
                        new BoxEl { Width = e, Height = e, Arc = new ArcSpec(Tok.AccentDefault, look.Ring, 0f, sweep) },
                        new BoxEl
                        {
                            Width = e, Height = e, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                            Children = [Ui.Icon(look.ArrowGlyph, look.Glyph) with { Color = Tok.TextSecondary }],
                        },
                    ],
                };
            }
            default:
                return new BoxEl { Width = 0f, Height = 0f, Visible = false };
        }
    }

    /// <summary>The tooltip of a mark ("Downloaded", "Waiting to download", "On this PC").</summary>
    public static string Tip(DownloadMark mark) => mark switch
    {
        DownloadMark.Cached => Loc.Get(Strings.Track.OnThisPc),
        DownloadMark.Waiting => Loc.Get(Strings.Downloads.Mark.Waiting),
        DownloadMark.Downloading => Loc.Get(Strings.Downloads.Mark.Downloading),
        DownloadMark.Downloaded => Loc.Get(Strings.Downloads.Mark.Downloaded),
        DownloadMark.Paused => Loc.Get(Strings.Downloads.Mark.Paused),
        DownloadMark.Attention => Loc.Get(Strings.Downloads.Mark.Attention),
        _ => "",
    };

    /// <summary>The Downloading ring's track (visuals 2: "track in 12-18 % ink"); the accent arc rides it from 12 o'clock with round caps.</summary>
    static ColorF TrackInk => Tok.TextPrimary with { A = Tok.TextPrimary.A * Rules.MarkTrackAlpha };

    /// <summary>The sidebar's trailing collection mark (section 4.6: 12 DIP).</summary>
    public static DownloadMarkLook SidebarLook => new(Rules.SidebarMark, Rules.SidebarRing, Rules.SidebarGlyph);

    // ══ a row's mark ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A row's mark in the 14 slot: <paramref name="id"/> and <paramref name="cached"/> are read TRACKED (a bound row's presentation),
    /// <paramref name="suppressed"/> hides it (a sync mark holds the slot, or the slot is not drawn in this row's form). <paramref name="after"/> is
    /// the gap the slot keeps before the text that follows it (0 where the parent's gap does it).</summary>
    /// The presence is a bound flip on a plain box around the component: a hidden mark leaves the line's flow, so it costs no gap (a component's
    /// empty root, or a flip on the component element, still would).
    public static Element Row(Func<EntityId> id, Func<bool> cached, Func<bool> suppressed, DownloadMarkLook look, Prop<ColorF> ink, float after = 0f)
        => new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
            Visible = Prop.Of(() => !suppressed() && OfflineUi.MarkOf(id(), cached()) != DownloadMark.None),
            Children = [Embed.Comp(new RowMarkProps(id, cached, suppressed, look, ink, after), static () => new RowMark())],
        };

    /// <summary>A library row's collection mark (the sidebar's trailing 12, the band tile's corner badge): read TRACKED from the uri.</summary>
    public static Element Collection(string uri, DownloadMarkLook look)
        => new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
            Visible = Prop.Of(() => OfflineUi.CollectionMark(uri) != DownloadMark.None),
            Children = [Embed.Comp(new CollectionMarkProps(uri, look), static () => new CollectionMark())],
        };

    internal sealed record RowMarkProps(Func<EntityId> Id, Func<bool> Cached, Func<bool> Suppressed, DownloadMarkLook Look, Prop<ColorF> Ink, float After)
    {
        // Thunks and binds are stable per row: compare the look only, so a parent re-render never re-renders the mark.
        public bool Equals(RowMarkProps? o) => o is not null && Look == o.Look && After == o.After && ReferenceEquals(Id, o.Id);
        public override int GetHashCode() => Look.GetHashCode();
    }

    sealed class RowMark : Component
    {
        public override Element Render()
        {
            var p = UseProps<RowMarkProps>();
            // The mark and its ring step, as ONE memo: a 4 Hz figure that stays inside its step re-renders nothing.
            var state = UseComputed(() =>
            {
                if (p.Suppressed()) return (DownloadMark.None, 0);
                EntityId id = p.Id();
                DownloadMark m = OfflineUi.MarkOf(id, p.Cached());
                int step = m == DownloadMark.Downloading ? (int)(OfflineUi.FractionOf(id, Rules.MarkSteps) * Rules.MarkSteps) : 0;
                return (m, step);
            });
            (DownloadMark mark, int s) = state.Value;
            if (mark == DownloadMark.None) return new BoxEl { Visible = false };
            BoxEl glyph = Glyph(mark, s / (float)Rules.MarkSteps, p.Look, p.Ink);
            return ToolTip.Wrap(glyph with { HitTestVisible = true, Margin = new Edges4(0f, 0f, p.After, 0f) }, Tip(mark));
        }
    }

    internal sealed record CollectionMarkProps(string Uri, DownloadMarkLook Look);

    sealed class CollectionMark : Component
    {
        public override Element Render()
        {
            var p = UseProps<CollectionMarkProps>();
            var state = UseComputed(() =>
            {
                DownloadMark m = OfflineUi.CollectionMark(p.Uri);
                int step = m == DownloadMark.Downloading ? (int)(OfflineUi.CollectionFraction(p.Uri, Rules.MarkSteps) * Rules.MarkSteps) : 0;
                return (m, step);
            });
            (DownloadMark mark, int s) = state.Value;
            if (mark == DownloadMark.None) return new BoxEl { Visible = false };
            return ToolTip.Wrap(Glyph(mark, s / (float)Rules.MarkSteps, p.Look, Prop.Of(static () => Tok.TextSecondary)) with { HitTestVisible = true }, Tip(mark));
        }
    }

    // ══ the header control ═══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The header's Download control for <paramref name="page"/> in <paramref name="form"/> at <paramref name="target"/> (the tier's button
    /// height; a Zune disc's edge). <paramref name="look"/> is the mark's geometry inside it; <paramref name="labelStyle"/> the words' type (Worded,
    /// Disc). Keyed by the caller.</summary>
    public static Element Control(EntityUri page, DownloadControlForm form, float target, DownloadMarkLook look, TextEl? labelStyle = null,
        float discRing = 0f, float labelGap = 0f)
        => Embed.Comp(new ControlProps(page, form, target, look, labelStyle, discRing, labelGap), static () => new DownloadControl());

    /// <summary>Is the control drawn on <paramref name="page"/> (a kind that carries it and a bound provider that offers downloads)? Not tracked:
    /// for a layout's width budget, read at the hero's render.</summary>
    public static bool Offered(EntityUri page) => OfflineUi.CarriesControl(page.Kind) && Offline.Binding is not null;

    /// <summary>An episode row's download button (visuals 4.5: left of the row's "…") for the episode <paramref name="episodeUri"/> reads (TRACKED:
    /// a recycled row's thunk follows its rebind; keep it stable per row), in a <paramref name="target"/> square. The slot is there only while the
    /// bound provider downloads episodes (a bound flip on a plain box: no provider, no slot and no gap); inside it the button is there at rest in
    /// every state. Keyed <paramref name="key"/>.</summary>
    public static Element EpisodeButton(Func<string> episodeUri, float target, string key, DownloadMarkLook? look = null)
        => new BoxEl
        {
            Key = key, Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center,
            Visible = Prop.Of(() => OfflineUi.EpisodesOffered && EpisodeOf(episodeUri()).IsValid),
            Children = [Embed.Comp(new ControlProps(default, DownloadControlForm.Ring, target, look ?? EpisodeLook, null, 0f, 0f) { PageOf = () => EpisodeOf(episodeUri()) },
                static () => new DownloadControl())],
        };

    /// <summary>An episode page's download control (visuals 4.5: the action row, between Mark as played and Share) in <paramref name="form"/>, in the
    /// same slot rule as the row button: no provider, no slot. <paramref name="frame"/> draws a <see cref="DownloadControlForm.Framed"/> control in the
    /// theme's own command look.</summary>
    public static Element EpisodeControl(string episodeUri, DownloadControlForm form, float target, DownloadMarkLook look, string key, TextEl? labelStyle = null,
        Func<DownloadControlFrame, Element>? frame = null)
    {
        EntityUri page = EpisodeOf(episodeUri);
        if (!page.IsValid) return new BoxEl { Visible = false };
        return new BoxEl
        {
            Key = key, Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Visible = Prop.Of(static () => OfflineUi.EpisodesOffered),
            Children = [Embed.Comp(new ControlProps(page, form, target, look, labelStyle, 0f, 0f) { Frame = frame }, static () => new DownloadControl())],
        };
    }

    /// <summary>The widest words the control can wear in <paramref name="style"/> (a frame reserves it: no state moves its neighbours).</summary>
    public static float LabelWidth(TextEl style)
    {
        float widest = 0f;
        foreach (string label in OfflineUi.LabelsForWidth())
        {
            float w = Controls.NaturalWidth(label, style);
            if (!float.IsNaN(w) && w > widest) widest = w;
        }
        return MathF.Ceiling(widest > 0f ? widest : Rules.ControlFallbackLabel);
    }

    /// <summary>The episode a uri names, or an invalid uri for anything else.</summary>
    static EntityUri EpisodeOf(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return default;
        EntityUri page = EntityUri.Parse(uri);
        return page.IsValid && page.Kind == EntityKind.Episode ? page : default;
    }

    /// <summary>The episode button's mark (20 in a 32 target).</summary>
    public static DownloadMarkLook EpisodeLook => new(Rules.EpisodeMark, Rules.EpisodeRing, Rules.EpisodeGlyph);

    /// <summary>An episode's download needs attention (the row's date lane then says "Failed" in the critical ink). TRACKED.</summary>
    public static bool EpisodeFailed(string episodeUri)
    {
        EntityUri page = EntityUri.Parse(episodeUri);
        return page.IsValid && page.Kind == EntityKind.Episode && OfflineUi.HeaderOf(page).Phase == OfflineHeaderPhase.Attention;
    }

    /// <summary>The worded control's width: its widest label in <paramref name="style"/> plus the chrome (the mark, the gap and the padding).</summary>
    public static float WordedWidth(TextEl style, float markEdge)
    {
        float widest = 0f;
        foreach (string label in OfflineUi.LabelsForWidth())
        {
            float w = Controls.NaturalWidth(label, style);
            if (!float.IsNaN(w) && w > widest) widest = w;
        }
        if (widest <= 0f) widest = Rules.ControlFallbackLabel;
        return MathF.Ceiling(widest + markEdge + Rules.ControlGap + 2f * Rules.ControlPadX + 2f * Rules.ControlBorder);
    }

    /// <summary>The page's More menu with the download verb in it (the Compact header, where the control shows the state mark only): "Download",
    /// "Retry download" or "Remove download" (a menu row is already the second, deliberate step of a press: it removes at once). The menu
    /// unchanged where the page carries no control.</summary>
    public static Func<ContextMenuModel?> WithDownloadRow(Func<ContextMenuModel?> menu, EntityUri page) => () =>
    {
        var model = menu();
        if (model is not { } m || !Offered(page)) return model;
        OfflineHeader h = OfflineUi.HeaderOf(page);
        if (!h.Shown || h.Phase == OfflineHeaderPhase.Unavailable) return model;
        MenuFlyoutItem row = h.Phase switch
        {
            OfflineHeaderPhase.Off => new(Loc.Get(Strings.Downloads.Control.Download), Icons.Download, true, () => OfflineUi.Download(page)),
            OfflineHeaderPhase.Attention => new(Loc.Get(Strings.Downloads.Control.Retry), Icons.Refresh, true, () => OfflineUi.Retry(page)),
            _ => new(Loc.Get(Strings.Downloads.Control.Remove), Icons.Delete, true, () => OfflineUi.Remove(page)),
        };
        var rows = new List<MenuFlyoutItem>(m.Rows.Count + 2) { row };
        if (m.Rows.Count > 0) Actions.Menu.OpenGroup(rows);
        for (int i = 0; i < m.Rows.Count; i++) rows.Add(m.Rows[i]);
        return m with { Rows = rows };
    };

    internal sealed record ControlProps(EntityUri Page, DownloadControlForm Form, float Target, DownloadMarkLook Look, TextEl? LabelStyle, float DiscRing, float LabelGap)
    {
        /// <summary>The page read through a thunk (TRACKED: an episode row that a recycled slot rebinds); null: <see cref="Page"/>.</summary>
        public Func<EntityUri>? PageOf { get; init; }
        /// <summary>The theme's frame for <see cref="DownloadControlForm.Framed"/>.</summary>
        public Func<DownloadControlFrame, Element>? Frame { get; init; }

        /// <summary>The page now (tracked when the caller tracks).</summary>
        public EntityUri Current => PageOf?.Invoke() ?? Page;
    }

    sealed class DownloadControl : CommonTierComponent
    {
        NodeHandle _anchor = NodeHandle.Null;
        OverlayHandle? _confirm;
        Action<NodeHandle>? _realize;
        Action? _press;
        ControlProps? _p;
        IOverlayService? _overlay;

        public override Element Render()
        {
            var p = UseProps<ControlProps>();
            _p = p;
            _overlay = UseContext(Overlay.Service);
            _realize ??= h => _anchor = h;
            _press ??= Press;
            var state = UseComputed(() =>
            {
                OfflineHeader h = OfflineUi.HeaderOf(p.Current);
                int step = (int)(h.Fraction * Rules.MarkSteps);
                return (h.Phase, h.Label, step);
            });
            (OfflineHeaderPhase phase, string label, int s) = state.Value;
            if (phase == OfflineHeaderPhase.Hidden) return new BoxEl { Visible = false };
            if (p.Form == DownloadControlForm.Ring) return RingButton(p, phase, label, s / (float)Rules.MarkSteps);
            if (p.Form == DownloadControlForm.Framed && p.Frame is { } frame)
            {
                DownloadMark m = MarkOfPhase(phase);
                Element g = m == DownloadMark.None
                    ? Ui.Icon(p.Look.ArrowGlyph, p.Look.Edge) with { Color = phase == OfflineHeaderPhase.Unavailable ? Tok.TextDisabled : Tok.TextPrimary }
                    : Glyph(m, s / (float)Rules.MarkSteps, p.Look, Prop.Of(static () => Tok.TextSecondary));
                return frame(new DownloadControlFrame(g, label, _press!, _realize!, phase != OfflineHeaderPhase.Unavailable));
            }
            DownloadMark mark = phase switch
            {
                OfflineHeaderPhase.Waiting => DownloadMark.Waiting,
                OfflineHeaderPhase.Downloading => DownloadMark.Downloading,
                OfflineHeaderPhase.Downloaded => DownloadMark.Downloaded,
                OfflineHeaderPhase.Paused => DownloadMark.Paused,
                OfflineHeaderPhase.Attention => DownloadMark.Attention,
                _ => DownloadMark.None,
            };
            float fraction = s / (float)Rules.MarkSteps;
            // Off draws the plain download glyph at the mark's place.
            Element glyph = mark == DownloadMark.None
                ? Ui.Icon(p.Look.ArrowGlyph, p.Look.Edge) with { Color = Tok.TextPrimary }
                : Glyph(mark, fraction, p.Look, Prop.Of(static () => Tok.TextSecondary));
            return p.Form switch
            {
                DownloadControlForm.Worded => Worded(p, glyph, label),
                DownloadControlForm.Disc => Disc(p, mark, fraction, label),
                DownloadControlForm.Mark => mark == DownloadMark.None ? new BoxEl { Visible = false } : Controls.Named(new BoxEl
                {
                    Width = p.Target, Height = p.Target, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Children = [glyph],
                }, label),
                _ => Square(p, glyph, label),
            };
        }

        BoxEl Chrome(BoxEl box) => box with
        {
            Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = _press, OnRealized = _realize,
        };

        Element Worded(ControlProps p, Element glyph, string label)
        {
            TextEl style = p.LabelStyle ?? R.Type.DenseTitle("");
            return Chrome(new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Rules.ControlGap, Height = p.Target, Shrink = 0f,
                Width = WordedWidth(style, p.Look.Edge), Padding = new Edges4(Rules.ControlPadX, 0f, Rules.ControlPadX, 0f),
                Corners = Radii.ControlAll, Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                BorderWidth = Rules.ControlBorder, BorderBrush = Tok.ControlElevationBorder,
                Children = [glyph, style with { Text = label, Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
            });
        }

        Element Square(ControlProps p, Element glyph, string label)
            => ToolTip.Wrap(Chrome(new BoxEl
            {
                Width = p.Target, Height = p.Target, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Corners = Radii.ControlAll, Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                BorderWidth = Rules.ControlBorder, BorderBrush = Tok.ControlElevationBorder,
                Children = [glyph],
            }), label);

        /// <summary>Zune's ring disc: the outline ring is the progress (accent over a faint track while downloading, the accent ring when
        /// downloaded, the critical ring when it needs attention), the state's glyph inside, its lowercase word beside it, reserved at its widest.</summary>
        Element Disc(ControlProps p, DownloadMark mark, float fraction, string label)
        {
            float e = p.Target, ring = p.DiscRing > 0f ? p.DiscRing : Rules.DiscStroke;
            Prop<ColorF> rim = mark switch
            {
                DownloadMark.Downloaded => Prop.Of(static () => Tok.AccentDefault),
                DownloadMark.Attention => Prop.Of(static () => Tok.SystemFillCritical),
                _ => Prop.Of(static () => Tok.TextPrimary),
            };
            string inner = mark switch
            {
                DownloadMark.Waiting => Icons.Clock,
                DownloadMark.Paused => Icons.Pause,
                DownloadMark.Attention => Icons.Important,
                _ => p.Look.ArrowGlyph,
            };
            var layers = new List<Element>(3);
            if (mark == DownloadMark.Downloading)
            {
                layers.Add(new BoxEl { Width = e, Height = e, Arc = new ArcSpec(TrackInk, ring, 0f, 360f, RoundCaps: false) });
                layers.Add(new BoxEl { Width = e, Height = e, Arc = new ArcSpec(Tok.AccentDefault, ring, 0f, MathF.Max(Rules.MarkMinSweep, fraction * 360f)) });
            }
            else layers.Add(new BoxEl { Width = e, Height = e, Corners = Radii.Circle(e), BorderWidth = ring, BorderColor = rim });
            layers.Add(new BoxEl
            {
                Width = e, Height = e, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children = [Ui.Icon(inner, p.Look.Glyph) with { Color = mark == DownloadMark.Downloaded ? Prop.Of(static () => Tok.AccentDefault) : rim }],
            });
            var kids = new List<Element>(2) { new BoxEl { ZStack = true, Width = e, Height = e, Shrink = 0f, Children = layers.ToArray() } };
            if (p.LabelStyle is { } style)
            {
                TextEl word = style with { Text = label, MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f };
                kids.Add(new BoxEl
                {
                    Width = WordedWidth(word, 0f) - Rules.ControlGap - 2f * Rules.ControlPadX - 2f * Rules.ControlBorder, Shrink = 0f, Direction = 0,
                    Children = [word],
                });
            }
            return Controls.Named(Chrome(new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = p.LabelGap, Shrink = 0f, MinHeight = e, Children = kids.ToArray(),
            }), label);
        }

        /// <summary>An episode row's button: the mark is the button (no plate; the hover tint is the house subtle fill). Off draws an outline ring with
        /// the arrow; Unavailable the same, dimmed and disabled.</summary>
        static DownloadMark MarkOfPhase(OfflineHeaderPhase phase) => phase switch
        {
            OfflineHeaderPhase.Waiting => DownloadMark.Waiting,
            OfflineHeaderPhase.Downloading => DownloadMark.Downloading,
            OfflineHeaderPhase.Downloaded => DownloadMark.Downloaded,
            OfflineHeaderPhase.Paused => DownloadMark.Paused,
            OfflineHeaderPhase.Attention => DownloadMark.Attention,
            _ => DownloadMark.None,
        };

        Element RingButton(ControlProps p, OfflineHeaderPhase phase, string label, float fraction)
        {
            DownloadMark mark = MarkOfPhase(phase);
            bool enabled = phase != OfflineHeaderPhase.Unavailable;
            float e = p.Look.Edge;
            Element glyph = mark == DownloadMark.None
                ? new BoxEl
                {
                    Width = e, Height = e, Shrink = 0f, Corners = Radii.Circle(e), BorderWidth = p.Look.Ring, BorderColor = Tok.TextSecondary,
                    AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
                    Children = [Ui.Icon(p.Look.ArrowGlyph, p.Look.Glyph) with { Color = Tok.TextSecondary }],
                }
                : Glyph(mark, fraction, p.Look, Prop.Of(static () => Tok.TextSecondary));
            BoxEl box = new()
            {
                Width = p.Target, Height = p.Target, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Corners = Radii.ControlAll,
                Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary,
                Opacity = enabled ? 1f : Rules.UnavailableOpacity, Children = [glyph],
            };
            return Controls.Named(enabled ? Chrome(box) : box with { Role = AutomationRole.Button }, label);
        }

        void Press()
        {
            if (_p is not { } p) return;
            EntityUri page = p.Current;
            if (OfflineUi.Press(page)) return;
            OpenConfirm(p, page);
        }

        /// <summary>The remove confirm under the control: "Remove download?", what goes, [Remove] [Cancel].</summary>
        void OpenConfirm(ControlProps p, EntityUri page)
        {
            if (_confirm is { IsOpen: true } open) { open.Close(); return; }
            if (_overlay is not { } overlay) return;
            OverlayHandle? opened = null;
            var props = new ConfirmProps(page, () => opened?.Close());
            opened = overlay.Open(() => _anchor, () => Embed.Comp(props, static () => new RemoveConfirm()), FlyoutPlacement.BottomEdgeAlignedLeft,
                new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = true });
            _confirm = opened;
            opened.ClosedAction = () => { if (ReferenceEquals(_confirm, opened)) _confirm = null; };
        }
    }

    internal sealed record ConfirmProps(EntityUri Page, Action Close);

    /// <summary>The remove confirm's card (the popup's own chrome: each theme's flyout plate, Zune's flat square).</summary>
    sealed class RemoveConfirm : CommonTierComponent
    {
        public override Element Render()
        {
            var p = UseProps<ConfirmProps>();
            float target = CommonTiers.Target(ReadTier().Window);
            (string title, string text) = OfflineUi.RemoveWords(p.Page);
            EntityUri page = p.Page;
            Action close = p.Close;
            return new BoxEl
            {
                Key = Rules.ConfirmKey, Direction = 1, Gap = Spacing.M, Width = Rules.ConfirmWidth, Padding = Edges4.All(Rules.FlyoutPad),
                Children =
                [
                    R.Type.DenseTitle(title) with { Case = R.Case.For(LabelKind.Heading), MaxLines = 1 },
                    R.Type.DenseMeta(text) with { Color = Tok.TextSecondary, Wrap = TextWrap.WrapWholeWords, Case = R.Case.For(LabelKind.Label) },
                    new BoxEl
                    {
                        Direction = 0, Gap = Spacing.S, MinWidth = 0f,
                        Children =
                        [
                            CommonTouch.Button(Loc.Get(Strings.Downloads.Control.ConfirmRemove), () => { close(); OfflineUi.Remove(page); }, target, accent: true)
                                with { Grow = 1f, Basis = 0f, MinWidth = 0f, Key = Rules.ConfirmKey + ":remove" },
                            CommonTouch.Button(Loc.Get(Strings.Downloads.Control.Cancel), close, target) with { Grow = 1f, Basis = 0f, MinWidth = 0f },
                        ],
                    },
                ],
            };
        }
    }
}
