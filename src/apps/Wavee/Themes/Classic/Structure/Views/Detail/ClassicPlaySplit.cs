// ── Themes/Classic/Structure/Views/Detail/ClassicPlaySplit.cs — the detail page's Play split and its action row (tuned Classic D1, D2, D20) ──
//
// THE ONE HEADER PLAY (D20): every detail header (the rail, the vertical hero, the show header) leads with ONE accent control,
// [Play 88 │ ⌄ 32]: the page accent IS the fill (`Controls.AccentFillPalette`, with its contrast floor, D13), one elevation border
// round the whole control, an opaque divider (a 20-DIP hairline of the label ink, never a gap), a 12-DIP chevron, and the menu
// "More ways to play" (Add to queue · Play next · Start radio, `DetailVerbs.PlayMenu`). The label follows playback (Play ▶ /
// Pause ⏸ while this subject is the one playing), so a flip re-renders THIS control and not the rail around it.
//
// The halves are stock accent buttons (focus ring, Space/Enter, the 83 ms brush ramp) with their own border dropped; the joined
// border is an overlay above both, so the halves' fills never cover it. Down / F4 on the control opens the menu, as WinUI's
// SplitButton does.
//
// THE ACTION ROW (D1): [split] 12 [Shuffle] 8 [♥] 8 [Share] 8 [⋯], one wrap, 8 apart both ways. Shuffle is the bordered standard
// button (the board's control fill and stroke), the heart is quiet (no plate), Share and ⋯ are the plain 32 icon buttons. The heart
// is the page's (Save for an album, Follow / Unfollow for a playlist; an owned playlist has none, `Config.Heart`).

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;
using RailLayout = Wavee.Detail.RailLayout;

namespace Wavee.Themes.Classic;

internal static partial class ClassicDetailKit
{
    // ══ THE PLAY SPLIT ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The detail header's Play split for <paramref name="subject"/>: <paramref name="play"/> on the left half, the "More
    /// ways to play" menu on the ⌄. <paramref name="accent"/> is read every render (a palette that lands later re-tints it).
    /// Keyed on the subject alone (audit B9: never on a size): the props re-push, so the latest verb and accent are the ones a press reads.
    /// <para><paramref name="height"/> above the tuned 32 (the Compact hero's 40 targets, board C-Album-Compact: [Play 96 │ ⌄ 40]) grows both halves
    /// by the difference; a tier crossing keeps the one control and reflows it to its new size.</para></summary>
    /// <remarks><paramref name="enabled"/> false (nothing on the page plays now, offline-app-behaviour 8.3): both halves draw disabled, same size.</remarks>
    public static Element PlaySplit(EntityUri subject, Func<ColorF> accent, Action play, float height = 0f, bool enabled = true)
        => Embed.Comp(new PlaySplitProps(subject, accent, play, MathF.Max(Controls.ButtonHeight, height), enabled), static () => new PlaySplitHost())
            with { Key = "ctxplay:" + subject.Text };

    /// <summary>The split's inputs. Equality is the values a render reads by value (the subject and the height); the accent and the verb are read
    /// through the latest props, so a re-push with a fresh delegate costs no render.</summary>
    sealed record PlaySplitProps(EntityUri Subject, Func<ColorF> Accent, Action Play, float Height, bool Enabled)
    {
        public bool Equals(PlaySplitProps? o) => o is not null && Subject.Equals(o.Subject) && Height == o.Height && Enabled == o.Enabled;
        public override int GetHashCode() => HashCode.Combine(Subject, Height, Enabled);
    }

    sealed class PlaySplitHost : Component
    {
        PlaySplitProps _p = null!;
        Action? _play;
        EntityUri Subject => _p.Subject;
        Func<ColorF> Accent => _p.Accent;
        float Height => _p.Height;

        readonly Signal<bool> _open = new(false);
        IOverlayService? _overlay;
        NodeHandle _anchor;
        OverlayHandle? _menu;
        Action? _toggle;
        Action<NodeHandle>? _capture;
        Action<KeyEventArgs>? _keys;

        public override Element Render()
        {
            _p = UseProps<PlaySplitProps>();
            _overlay = UseContext(Overlay.Service);
            _play ??= () => _p.Play();
            _toggle ??= ToggleMenu;
            _capture ??= h => _anchor = h;
            _keys ??= OnKey;

            ColorF fill = Accent();
            ColorF ink = ColorContrast.PickContrast(fill);
            bool pause = PlayRelation.ShowsPause(Subject.Text);
            bool open = _open.Value;
            var palette = Controls.AccentFillPalette(fill);
            float r = Radii.Control;
            float h = Height, grow = MathF.Max(0f, h - Controls.ButtonHeight);

            BoxEl playHalf = Controls.PrimaryButton(Loc.Get(pause ? Strings.Home.Pause : Strings.Detail.Play), _play, fill,
                pause ? Icons.Pause : Icons.Play, isEnabled: _p.Enabled) with
            {
                Key = "split:play", MinWidth = RailLayout.PlayHalf + grow, Height = h, Shrink = 0f,
                Corners = new CornerRadius4(r, 0f, 0f, r),
                BorderWidth = 0f, BorderBrush = null, HoverBorderBrush = null, PressedBorderBrush = null,
            };

            BoxEl menuHalf = Button.Create("", _toggle, ButtonAppearance.Accent,
                style: Button.DefaultStyle(ButtonAppearance.Accent, palette: palette) with { MinHeight = h }, isEnabled: _p.Enabled) with
            {
                Key = "split:menu", Width = RailLayout.MenuHalf + grow, Height = h, MinWidth = 0f, Shrink = 0f, Padding = default, Gap = 0f,
                Justify = FlexJustify.Center, AlignItems = FlexAlign.Center,
                Corners = new CornerRadius4(0f, r, r, 0f),
                BorderWidth = 0f, BorderBrush = null, HoverBorderBrush = null, PressedBorderBrush = null,
                // The menu's own open state holds the pressed fill, as the stock SplitButton's half does.
                Fill = open ? palette.Background.Pressed : fill,
                Children =
                [
                    Icon(Icons.ChevronDown, ClassicDetailKitLayout.SplitChevronGlyph, ink with { A = ClassicDetailKitLayout.SplitChevronInk }) with
                    {
                        PressedColor = ink with { A = Controls.OnFillSecondaryAlpha(ink) },
                    },
                ],
            };

            // The divider sits ON the accent: a full-height strip of the fill with the hairline centred in it.
            Element divider = new BoxEl
            {
                Width = RailLayout.SplitDivider, Height = h, Shrink = 0f, Fill = fill,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children =
                [
                    new BoxEl
                    {
                        Width = RailLayout.SplitDivider, Height = ClassicDetailKitLayout.SplitDividerHeight,
                        Fill = ink with { A = ClassicDetailKitLayout.SplitDividerInk },
                    },
                ],
            };

            return new BoxEl
            {
                ZStack = true, Shrink = 0f, Height = h,
                Margin = new Edges4(0f, 0f, RailLayout.SplitTrail, 0f),
                // A tier's target changes its height (32 ↔ the Compact 40): the same control reflows to it.
                Layout = ClassicTierMotion.Reflow,
                OnRealized = _capture, OnKeyDown = _keys,
                Children =
                [
                    new BoxEl
                    {
                        Key = "split:halves", Direction = 0, AlignItems = FlexAlign.Center, Height = h,
                        Corners = Radii.ControlAll, ClipToBounds = true,
                        Children = [playHalf, divider, ToolTip.Wrap(menuHalf, Loc.Get(Strings.Detail.MoreWaysToPlay))],
                    },
                    // ONE elevation border round the whole control, above both halves (D2: no second outline on the chevron).
                    new BoxEl
                    {
                        Key = "split:border", HitTestVisible = false, Corners = Radii.ControlAll,
                        BorderWidth = 1f, BorderBrush = Tok.AccentControlElevationBorder,
                    },
                ],
            };
        }

        void OnKey(KeyEventArgs e)
        {
            if (e.KeyCode is not (Keys.Down or Keys.F4)) return;
            ToggleMenu();
            e.Handled = true;
        }

        /// <summary>The menu anchored under the whole control; a second press closes it. Built at open, so its verbs read the
        /// subject's members as they are then.</summary>
        void ToggleMenu()
        {
            if (_menu is { IsOpen: true } shown) { shown.Close(); return; }
            if (Controls.IsNullOverlay(_overlay)) return;
            var items = DetailVerbs.PlayMenu(Subject);
            OverlayHandle? opened = null;
            opened = _overlay.Open(() => _anchor, () => MenuFlyout.Create(items, () => opened?.Close(), size: OverlayFit.MenuSize), FlyoutPlacement.BottomLeft,
                new PopupOptions(FocusTrap: true) { ConstrainToRootBounds = false });
            _menu = opened;
            opened.ClosedAction = () =>
            {
                if (!ReferenceEquals(_menu, opened)) return;
                _menu = null;
                _open.Value = false;
            };
            _open.Value = true;
        }
    }

    // ══ THE ACTION ROW ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>How many buttons <see cref="FixedActions"/> lays out for the same inputs: the vertical hero's skeleton and the rail's reserve exactly these
    /// (tuned Classic X2), so a page without a heart or a link does not shimmer a square it never draws.</summary>
    public static int FixedActionCount(Detail.Identity id, bool heart, Detail.FrameActions acts)
        => (acts.Shuffle is not null ? 1 : 0) + (heart ? 1 : 0) + (ShareActionFor(id) is not null ? 1 : 0) + (acts.More is not null ? 1 : 0)
         + (Common.CommonDownloadsMarks.Offered(id.Subject) ? 1 : 0);

    /// <summary>The fixed action group after the split (D1): Shuffle (when the page offers it), the heart (when the kind has
    /// one), Share (when the page has a link) and the ⋯ (when the page has a menu), each keyed under <paramref name="keyPrefix"/>. The Download square
    /// (M5, the Header board: a 32 square between Shuffle and Share whose glyph is the state mark) stands before Share where a provider offers downloads;
    /// <paramref name="compact"/> (no room for the square) puts the state mark after the ⋯ and the verb in the ⋯ menu.</summary>
    public static List<Element> FixedActions(string keyPrefix, Detail.Identity id, bool heart, Detail.FrameActions acts, Func<ColorF> accent,
        float box = RailLayout.FabSize, bool playable = true, bool compact = false)
    {
        var actions = new List<Element>(5);
        bool download = Common.CommonDownloadsMarks.Offered(id.Subject);
        // Shuffle draws disabled, same size, while nothing on the page plays now (offline-app-behaviour 8.3).
        if (acts.Shuffle is { } shuffle)
            actions.Add(Controls.Named(ShuffleButton(shuffle, box, playable) with { Key = keyPrefix + "shuffle:button" }, Loc.Get(Strings.Detail.Shuffle))
                with { Key = keyPrefix + "shuffle" });
        if (heart)
        {
            string saveUri = SaveTargetOf(id).Text;
            string saveName = id.Title;
            actions.Add(Embed.Comp(() => new Controls.SaveButton { Uri = saveUri, Name = saveName, Glyph = 16f, Box = box, Accent = accent })
                with { Key = keyPrefix + "save:" + saveUri });
        }
        if (download && !compact)
            actions.Add(Common.CommonDownloadsMarks.Control(id.Subject, Common.DownloadControlForm.Square, box, ClassicTrackRowLayout.HeaderMark)
                with { Key = keyPrefix + "download:" + id.Subject.Text });
        if (ShareActionFor(id) is { } share)
            actions.Add(Controls.Named(Fab(Icons.Share, share, box) with { Key = keyPrefix + "share:button" }, Loc.Get(Strings.Menu.Share))
                with { Key = keyPrefix + "share" });
        if (acts.More is { } more)
            actions.Add(MoreButton(download && compact ? Common.CommonDownloadsMarks.WithDownloadRow(more, id.Subject) : more, box)
                with { Key = keyPrefix + "more:" + id.Subject.Text });
        if (download && compact)
            actions.Add(Common.CommonDownloadsMarks.Control(id.Subject, Common.DownloadControlForm.Mark, box, ClassicTrackRowLayout.HeaderMark)
                with { Key = keyPrefix + "download-mark" });
        return actions;
    }

    /// <summary>The primary and the actions in ONE wrap, 8 apart both ways (the split's own trailing margin makes its 12). The actions are ONE group that
    /// wraps as a unit (production's rail: "the fixed FAB GROUP that wraps as a unit"): where the primary and all of them do not fit one line, the
    /// whole group takes the next, never the ⋯ alone under the rest. A <paramref name="breakWidth"/> (the row's content measure) puts a zero-height break
    /// of that width after the primary, so the group starts its own line at any width (C-Album-Small: the board's full-basis break, 8 on either side of
    /// it); the break and the group are keyed, so the actions keep their nodes and shove into place on a crossing.</summary>
    public static BoxEl ActionRow(string key, Element primary, IReadOnlyList<Element> actions, float topMargin, float breakWidth = 0f)
    {
        var group = new Element[actions.Count];
        for (int i = 0; i < actions.Count; i++) group[i] = actions[i];
        Element fabs = new BoxEl
        {
            Key = key + ":actions", Direction = 0, Gap = RailLayout.FabGap, AlignItems = FlexAlign.Center, Shrink = 0f, Children = group,
        };
        Element[] kids = breakWidth > 0f
            ? [primary, new BoxEl { Key = key + ":break", Width = breakWidth, Height = 0f, Shrink = 0f }, fabs]
            : [primary, fabs];
        return new BoxEl
        {
            Key = key, Layout = Shove,
            Direction = 0, Wrap = true, Gap = RailLayout.FabGap, AlignItems = FlexAlign.Center,
            Margin = new Edges4(0f, topMargin, 0f, 0f),
            Children = kids,
        };
    }

    /// <summary>Shuffle beside the split: the standard 32/r4 icon button on the control fill with its elevation stroke, the
    /// plate that says "a second way to play" next to the accent one.</summary>
    static BoxEl ShuffleButton(Action shuffle, float box, bool enabled) => Controls.IconAction(Icons.Shuffle, shuffle, size: box, isEnabled: enabled) with
    {
        Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
        BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
    };
}
