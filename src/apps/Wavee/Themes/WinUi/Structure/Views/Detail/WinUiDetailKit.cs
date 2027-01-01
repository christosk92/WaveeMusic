// ── Themes/WinUi/Structure/Views/Detail/WinUiDetailKit.cs — the pieces WinUI's detail views share (themes plan 6.2; P6 W6a) ─────────────────────────────
//
// The hero's action row (boards W-Album, -Compact, -Huge): [Play split] 8 [Shuffle] 8 [Save] 8 [Share] 8 [...] on one wrap, the labelled words from Small up and
// glyphs alone at Compact (the 40 targets); the Play SplitButton (the accent fill, a 1-px divider at 20 %, the "More ways to play" menu); the billed-artist
// attribution (avatars with a ring, the names as links in the accent, the meta); the keyed rows' FLIP; the More button; the save and share verbs.
// Derived from Classic's `ClassicDetailKit` / `ClassicPlaySplit` (a theme may not reference another theme, WVTH001), retuned to the boards: the system
// accent (WinUI paints no artwork accent), 32 controls with an r4 corner, words beside the glyphs.

using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using RailArtistLine = Wavee.Detail.RailArtistLine;
using RailArtistMode = Wavee.Detail.RailArtistMode;
using Skeleton = Wavee.Detail.Skeleton;

namespace Wavee.Themes.WinUi;

/// <summary>The shared pictures of WinUI's detail views.</summary>
internal static partial class WinUiDetailKit
{
    // ══ 1. THE KEYED ROWS ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A late row's entrance: it fades up when it arrives after the frame.</summary>
    public static readonly EnterExit FadeUp = new(Opacity: 0f, Active: true);

    /// <summary>The position-only FLIP a keyed row takes when a row above it arrives or leaves.</summary>
    public static readonly LayoutTransition Shove = new(TransitionChannels.Position,
        TransitionDynamics.Tween(Expressive.Fast, Easing.SmoothOut));

    /// <summary>A keyed row that exists in both models: it only ever gets pushed.</summary>
    public static BoxEl Row(string key, Element child) => new() { Key = key, Direction = 1, Layout = Shove, Children = [child] };

    /// <summary>A keyed row that can arrive LATE: fades up on insert, FLIPs on later shoves.</summary>
    public static BoxEl LateRow(string key, Element child) => new() { Key = key, Direction = 1, Layout = Shove, Enter = FadeUp, Children = [child] };

    // ══ 2. THE PLAY SPLIT ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The detail header's Play split for <paramref name="subject"/>: <paramref name="play"/> on the left half (Play, or Pause while this subject plays),
    /// the "More ways to play" menu on the chevron half; <paramref name="height"/> is the tier's target (32, 40 at Compact). The accent is the system's. Keyed on
    /// the subject alone (audit B9: never on a size): a tier crossing keeps the control and reflows it to its new height.</summary>
    public static Element PlaySplit(EntityUri subject, Action play, float height, bool enabled = true)
        => Embed.Comp(new PlaySplitProps(subject, play, height, enabled), static () => new PlaySplitHost())
            with { Key = "ctxplay:" + subject.Text };

    /// <summary>The split's first half alone, a button of its own: the narrow sticky bar's Play, the picture the split's half made on its way there.</summary>
    public static Element PlayAlone(EntityUri subject, Action play, float height, bool enabled)
        => Embed.Comp(new PlaySplitProps(subject, play, height, enabled, Menu: false), static () => new PlaySplitHost())
            with { Key = "barplay:" + subject.Text };

    /// <summary>The split's inputs: <see cref="Enabled"/> false (a list known to hold nothing) greys both halves, never hides them. Equality is the
    /// values a render reads (the verb is the page's latest).</summary>
    sealed record PlaySplitProps(EntityUri Subject, Action Play, float Height, bool Enabled, bool Menu = true)
    {
        public bool Equals(PlaySplitProps? o)
            => o is not null && Subject.Equals(o.Subject) && Height == o.Height && Enabled == o.Enabled && Menu == o.Menu;
        public override int GetHashCode() => HashCode.Combine(Subject, Height, Enabled, Menu);
    }

    sealed class PlaySplitHost : Component
    {
        PlaySplitProps _p = null!;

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
            _toggle ??= ToggleMenu;
            _capture ??= h => _anchor = h;
            _keys ??= OnKey;

            // A list known to hold nothing keeps the split in place, greyed (the palette's disabled fill and ink), both halves inert.
            bool enabled = _p.Enabled;
            ColorF fill = enabled ? Tok.AccentDefault : Tok.AccentDisabled;
            ColorF ink = enabled ? ColorContrast.PickContrast(fill) : Tok.TextOnAccentDisabled;
            bool pause = enabled && PlayRelation.ShowsPause(_p.Subject.Text);
            bool open = _open.Value;
            var palette = Controls.AccentFillPalette(Tok.AccentDefault);
            float r = Radii.Control, h = _p.Height;
            bool wide = h > Controls.ButtonHeight;
            float pad = wide ? WinUiDetailRules.PlayPadCompact : WinUiDetailRules.PlayPad;

            BoxEl playHalf = Controls.PrimaryButton(Loc.Get(pause ? Strings.Home.Pause : Strings.Detail.Play), _p.Play, Tok.AccentDefault,
                pause ? WinUiDetailRules.PauseSolid : WinUiDetailRules.PlaySolid, isEnabled: enabled) with
            {
                Key = "split:play", MinWidth = 0f, Height = h, Shrink = 0f, Padding = new Edges4(pad, 0f, pad, 0f), Gap = WinUiDetailRules.PlayGap,
                Corners = _p.Menu ? new CornerRadius4(r, 0f, 0f, r) : Radii.ControlAll,
                BorderWidth = 0f, BorderBrush = null, HoverBorderBrush = null, PressedBorderBrush = null,
            };

            BoxEl menuHalf = Button.Create("", _toggle, ButtonAppearance.Accent,
                style: Button.DefaultStyle(ButtonAppearance.Accent, palette: palette) with { MinHeight = h }, isEnabled: enabled) with
            {
                Key = "split:menu", Width = h, Height = h, MinWidth = 0f, Shrink = 0f, Padding = default, Gap = 0f,
                Justify = FlexJustify.Center, AlignItems = FlexAlign.Center,
                Corners = new CornerRadius4(0f, r, r, 0f),
                BorderWidth = 0f, BorderBrush = null, HoverBorderBrush = null, PressedBorderBrush = null,
                Fill = open ? palette.Background.Pressed : fill,
                Children =
                [
                    Icon(Icons.ChevronDown, WinUiDetailRules.SplitChevronGlyph, ink) with { PressedColor = ink with { A = Controls.OnFillSecondaryAlpha(ink) } },
                ],
            };

            // The divider sits ON the accent: a full-height strip of the fill with the hairline centred in it.
            Element divider = new BoxEl
            {
                Width = WinUiDetailRules.SplitDivider, Height = h, Shrink = 0f, Fill = fill, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Children = [new BoxEl { Width = WinUiDetailRules.SplitDivider, Height = h, Fill = ink with { A = WinUiDetailRules.SplitDividerInk } }],
            };

            return new BoxEl
            {
                ZStack = true, Shrink = 0f, Height = h, AlignSelf = FlexAlign.Start,
                // A tier's target changes its height (32 ↔ the Compact 40): the same control reflows to it.
                Layout = WinUiDiscoveryMotion.Reflow,
                OnRealized = _capture, OnKeyDown = _keys,
                Children =
                [
                    new BoxEl
                    {
                        Key = "split:halves", Direction = 0, AlignItems = FlexAlign.Center, Height = h,
                        Corners = Radii.ControlAll, ClipToBounds = true,
                        Children = _p.Menu ? [playHalf, divider, ToolTip.Wrap(menuHalf, Loc.Get(Strings.Detail.MoreWaysToPlay))] : [playHalf],
                    },
                    new BoxEl
                    {
                        Key = "split:border", HitTestVisible = false, Corners = Radii.ControlAll,
                        BorderWidth = enabled ? 1f : 0f, BorderBrush = Tok.AccentControlElevationBorder,
                    },
                ],
            };
        }

        void OnKey(KeyEventArgs e)
        {
            if (!_p.Menu || e.KeyCode is not (Keys.Down or Keys.F4)) return;
            ToggleMenu();
            e.Handled = true;
        }

        void ToggleMenu()
        {
            if (_menu is { IsOpen: true } shown) { shown.Close(); return; }
            if (Controls.IsNullOverlay(_overlay)) return;
            if (!_p.Enabled) return;
            var items = DetailVerbs.PlayMenu(_p.Subject);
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

    // ══ 3. THE ACTION ROW ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The fixed actions after the split: Shuffle (when the page offers it), Save (when the kind has a heart), Share (when the page has a link) and the
    /// "..." (when the page has a menu), each keyed under <paramref name="keyPrefix"/>. <paramref name="words"/>: Shuffle and Save carry their word (Small and up,
    /// W-Album); false: glyphs alone (W-Album-Compact). <paramref name="target"/> is the tier's 32 / 40.</summary>
    /// <para>A playlist's hero adds the board's pair (W-Playlist: Play · Shuffle · Invite · Tune · Share · ...): <paramref name="invite"/> (the people glyph and
    /// "Invite"; the glyph alone at Compact) and <paramref name="tune"/> (the word alone); null leaves either out. <paramref name="shuffleGlyph"/> false drops the
    /// worded Shuffle's glyph (W-Playlist, W-PlaylistFollowed, W-LikedSongs at Standard and Small; the Huge boards and the glyph-only Compact keep it).
    /// <paramref name="foldTune"/>, <paramref name="foldShare"/>: the hero has folded that one into the "..." (WinUiHeroBalance). It keeps its place in the row, out of sight, and comes back as the
    /// button it was: a window that becomes narrow folds Share for a moment on its way to the small head, which has room for it again.</para></summary>
    public static List<Element> FixedActions(string keyPrefix, Detail.Identity id, bool heart, Detail.FrameActions acts, float target, bool words,
        bool shuffleGlyph = true, Action? invite = null, Action? tune = null, bool foldTune = false, bool foldShare = false)
    {
        var actions = new List<Element>(6);
        // A list known to hold nothing keeps Shuffle in place, greyed, as it does Play.
        if (acts.Shuffle is { } shuffle)
            actions.Add(Controls.Named(BorderedAction(words && !shuffleGlyph ? null : Icons.Shuffle, Loc.Get(Strings.Detail.Shuffle), shuffle, target, words, enabled: !id.Empty)
                with { Key = keyPrefix + "shuffle:button" }, Loc.Get(Strings.Detail.Shuffle)) with { Key = keyPrefix + "shuffle" });
        if (heart)
        {
            string saveUri = SaveTargetOf(id).Text;
            string saveName = id.Title;
            // Keyed on the target alone (audit B9: never on the form): the word and the glyph-only form are props of the one control.
            actions.Add(Embed.Comp(new SaveProps(saveUri, saveName, target, words), static () => new SaveAction())
                with { Key = keyPrefix + "save:" + saveUri });
        }
        if (invite is not null)
            actions.Add(Controls.Named(BorderedAction(Icons.Friends, Loc.Get(Strings.Detail.Edit.Invite), invite, target, words) with { Key = keyPrefix + "invite:button" },
                Loc.Get(Strings.Detail.Edit.InviteCollaborators)) with { Key = keyPrefix + "invite" });
        if (tune is not null)
            actions.Add(Controls.Named(TuneAction(Loc.Get(Strings.Detail.Tuning.Tune), tune, target, words, acts.TuneLit?.Invoke() ?? false)
                with { Key = keyPrefix + "tune:button" }, Loc.Get(Strings.Detail.Tuning.Tooltip)) with { Key = keyPrefix + "tune", Visible = !foldTune });
        if (ShareActionFor(id) is { } shareAction)
            actions.Add(Controls.Named(Controls.IconAction(Icons.Share, shareAction, size: target) with { Key = keyPrefix + "share:button" }, Loc.Get(Strings.Menu.Share))
                with { Key = keyPrefix + "share", Visible = !foldShare });
        if (acts.More is { } more)
            actions.Add(MoreButton(more, target) with { Key = keyPrefix + "more:" + id.Subject.Text });
        return actions;
    }

    /// <summary>How many buttons <see cref="FixedActions"/> lays out for the same inputs (the skeleton reserves exactly these).</summary>
    public static int FixedActionCount(Detail.Identity id, bool heart, Detail.FrameActions acts, bool invite = false, bool tune = false)
        => (acts.Shuffle is not null ? 1 : 0) + (heart ? 1 : 0) + (invite ? 1 : 0) + (tune ? 1 : 0) + (ShareActionFor(id) is not null ? 1 : 0)
         + (acts.More is not null ? 1 : 0);

    /// <summary>The primary and the actions in ONE wrap, 8 apart. <paramref name="still"/>: it does not glide to a new place (its buttons stand in the sticky bar).</summary>
    public static BoxEl ActionRow(string key, Element primary, IReadOnlyList<Element> actions, float topMargin, bool still = false)
    {
        var kids = new Element[1 + actions.Count];
        kids[0] = primary;
        for (int i = 0; i < actions.Count; i++) kids[i + 1] = actions[i];
        return new BoxEl
        {
            Key = key, Layout = still ? null : Shove,
            Direction = 0, Wrap = true, Gap = WinUiDetailRules.ActionGap, AlignItems = FlexAlign.Center, Margin = new Edges4(0f, topMargin, 0f, 0f),
            Children = kids,
        };
    }

    /// <summary>Tune in the hero (W-Playlist: a bordered action like its neighbours): the sparkle in the accent and the word, or the sparkle alone. While
    /// <paramref name="lit"/> (tuned, or the strip open) it is softly filled and its word takes the accent too (<see cref="WinUiTuneRules"/>).</summary>
    static BoxEl TuneAction(string label, Action onClick, float target, bool word, bool lit)
    {
        Element glyph = Icon(Icons.RefineSparkle, WinUiDetailRules.ActionGlyph, WinUiTuneRules.Sparkle);
        return new BoxEl
        {
            Direction = 0, Gap = WinUiDetailRules.ActionWordGap, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Height = target, MinWidth = target, Shrink = 0f, Padding = word ? new Edges4(WinUiDetailRules.ActionPad, 0f, WinUiDetailRules.ActionPad, 0f) : default,
            Corners = Radii.ControlAll, Fill = lit ? R.Layer.RowHover : Tok.FillControlDefault, HoverFill = lit ? R.Layer.RowPressed : Tok.FillControlSecondary,
            PressedFill = Tok.FillControlTertiary, BorderBrush = Tok.ControlElevationBorder, BorderWidth = 1f,
            Role = AutomationRole.Button, Focusable = true, OnClick = onClick,
            Children = word ? [glyph, Body(label) with { Color = lit ? Tok.AccentTextPrimary : Tok.TextPrimary }] : [glyph],
        };
    }

    /// <summary>A bordered standard action (W-Album: the control fill, the elevation stroke, r4, 32 / 40 tall): the glyph and its word, or the glyph alone.</summary>
    static BoxEl BorderedAction(string? glyph, string label, Action onClick, float target, bool word, bool enabled = true)
    {
        if (!word)
            return Controls.IconAction(glyph ?? Icons.More, onClick, size: target, isEnabled: enabled) with
            {
                Fill = enabled ? Tok.FillControlDefault : Tok.FillControlDisabled, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
            };
        return Button.Create(label, onClick, ButtonAppearance.Standard, glyph: glyph, isEnabled: enabled) with { Height = target, MinWidth = 0f, Shrink = 0f };
    }

    /// <summary>The save toggle: the heart and "Save" (W-Album), "Saved" with the filled heart once it is; the glyph alone at Compact. A stock ToggleButton tinted
    /// by the system accent while it is on.</summary>
    sealed record SaveProps(string Uri, string Name, float Target, bool Word);

    sealed class SaveAction : Component
    {
        SaveProps _p = null!;
        string Uri => _p.Uri;
        string Name => _p.Name;
        float Target => _p.Target;
        bool Word => _p.Word;

        public override Element Render()
        {
            _p = UseProps<SaveProps>();
            var lib = Controls.Library;
            if (lib is null) return new BoxEl();
            bool on = lib.IsSaved(Uri);
            string label = Loc.Get(on ? Strings.Menu.Saved : Strings.Menu.Save);
            if (!Word)
            {
                BoxEl box = Controls.IconAction(on ? Icons.HeartFill : Icons.Heart, () => lib.ToggleSaved(Uri, Name), size: Target) with
                {
                    Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                    BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
                };
                return Controls.Named(box, label);
            }
            return ToggleButton.Controlled(Loc.Get(Strings.Menu.Save), on, _ => lib.ToggleSaved(Uri, Name),
                glyph: Icons.Heart, checkedGlyph: Icons.HeartFill, checkedLabel: Loc.Get(Strings.Menu.Saved),
                style: NeutralToggle(ControlSize.Medium), parts: s_noShrink);
        }
    }

    static readonly TemplateParts s_noShrink = new() { [ToggleButton.PartRoot] = static e => e with { Shrink = 0f, MinWidth = 0f } };

    /// <summary>WinUI's toggled STANDARD button (W-Album "Save", W-Artist "Follow", W-Album-Huge4K "Following"): the control fill, the elevation stroke and
    /// the primary text in both states; the checked state says itself through its word ("Saved", "Following") and its glyph (the filled heart), never an
    /// accent tint. The shared style's label swap and reflow are kept, so the wider word eases in.</summary>
    internal static ToggleButton.Style NeutralToggle(ControlSize size)
    {
        var s = ButtonRules.FollowStyle(Tok.AccentDefault, R.IsLight);
        s = s with
        {
            OnBackground = s.OffBackground, OnHover = s.OffHover, OnPressed = s.OffPressed, OnDisabledBackground = s.OffDisabledBackground,
            OnForeground = s.OffForeground, OnPressedForeground = s.OffPressedForeground, OnDisabledForeground = s.OffDisabledForeground,
            OnBorder = s.OffBorder, OnHoverBorder = s.OffHoverBorder, OnPressedBorder = s.OffPressedBorder, OnDisabledBorder = s.OffDisabledBorder,
            OnGlyphForeground = null, OffGlyphForeground = null, CheckedBackgroundSizing = s.BackgroundSizing,
        };
        if (size == ControlSize.Medium) return s;
        var m = ControlMetrics.For(size);
        return s with { MinHeight = m.MinHeight, Padding = m.Padding };
    }

    /// <summary>WinUI's Follow: "Follow" / "Following" on the neutral toggle (<see cref="NeutralToggle"/>; W-Artist draws no glyph). Keyed by the caller.
    /// <paramref name="plated"/>: on-media over the artist hero's photograph, in light and dark: the 70 % dark plate, its hairline and the on-media ink.</summary>
    public static Element Follow(string uri, string name, ControlSize size = ControlSize.Medium, bool plated = false)
        => uri.Length == 0
            ? ToggleButton.Controlled(Loc.Get(Strings.Artist.Follow), false, static _ => { }, style: FollowStyle(size, plated), parts: s_noShrink)
            : Embed.Comp(new FollowProps(uri, name, size, plated), static () => new FollowAction());

    static ToggleButton.Style FollowStyle(ControlSize size, bool plated)
    {
        var s = NeutralToggle(size);
        return plated ? Controls.OnMediaToggle(s, WinUiArtistRules.PlateFill, WinUiArtistRules.PlateStroke) : s;
    }

    /// <summary>Follow's re-pushed props: a tier crossing re-sizes the live button (Compact's 40 target), it never keeps its mount size.</summary>
    sealed record FollowProps(string Uri, string Name, ControlSize Size, bool Plated);

    sealed class FollowAction : Component
    {
        public override Element Render()
        {
            var p = UseProps<FollowProps>();
            var lib = Controls.Library;
            if (lib is null) return new BoxEl();
            bool on = lib.IsSaved(p.Uri);
            string uri = p.Uri, name = p.Name;
            return ToggleButton.Controlled(Loc.Get(Strings.Artist.Follow), on, _ => lib.ToggleSaved(uri, name),
                checkedLabel: Loc.Get(Strings.Artist.Following), style: FollowStyle(p.Size, p.Plated), parts: s_noShrink);
        }
    }

    // ══ 4. THE MORE BUTTON, THE SAVE TARGET AND THE SHARE ACTION ════════════════════════════════════════════════════════════

    /// <summary>The More button: its flyout is built lazily AT OPEN from the newest menu factory (ONE menu host per surface).
    /// <paramref name="look"/>: bare (the album hero, W-Album), the bordered standard button (the artist actions row, W-Artist-Compact's siblings) or the
    /// artist hero's dark plate over the photograph (W-Artist).</summary>
    public static Element MoreButton(Func<ContextMenuModel?> menu, float size, MoreLook look = MoreLook.Bare)
        => Embed.Comp(new MoreProps(size, menu, look), static () => new MoreHost());

    /// <summary>How the More button is dressed.</summary>
    internal enum MoreLook : byte { Bare, Bordered, Plated }

    sealed record MoreProps(float Size, Func<ContextMenuModel?> Menu, MoreLook Look)
    {
        public bool Equals(MoreProps? o) => o is not null && Size == o.Size && Look == o.Look;
        public override int GetHashCode() => HashCode.Combine(Size, Look);
    }

    static readonly ContextMenuOptions s_moreMenu = new()
    {
        PointerPlacement = FlyoutPlacement.BottomEdgeAlignedRight,
        KeyboardPlacement = FlyoutPlacement.BottomEdgeAlignedRight,
    };

    sealed class MoreHost : Component, IPropsHost
    {
        MoreProps? _latest;
        readonly Signal<MoreProps?> _props = new(null);
        readonly Func<ContextMenuModel?> _menu;

        public MoreHost() => _menu = () => _latest?.Menu();

        public void ApplyProps(object props)
        {
            _latest = (MoreProps)props;
            _props.Value = _latest;
        }

        public override Element Render()
        {
            _ = _props.Value;
            var p = _latest!;
            var overlay = UseContext(Overlay.Service);
            BoxEl button = p.Look == MoreLook.Plated
                ? Controls.OnMediaIconAction(Icons.More, null, p.Size, requestsContext: true, rest: WinUiArtistRules.PlateFill, stroke: WinUiArtistRules.PlateStroke)
                : Controls.IconAction(Icons.More, null, requestsContext: true, size: p.Size);
            if (p.Look == MoreLook.Bordered)
                button = button with
                {
                    Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary, BorderWidth = 1f,
                    BorderBrush = Tok.ControlElevationBorder,
                };
            if (!Controls.IsNullOverlay(overlay)) button = ContextSheets.Attach(button, overlay, _menu, s_moreMenu);
            return ToolTip.Wrap(button, Loc.Get(Strings.Common.More));
        }
    }

    /// <summary>The uri the Save heart saves: the identity's own save target, else its subject.</summary>
    public static EntityUri SaveTargetOf(Detail.Identity id) => id.SaveTarget.IsValid ? id.SaveTarget : id.Subject;

    /// <summary>Copy the page's web link with the confirmation toast, only when a clipboard seam exists.</summary>
    public static Action? ShareActionFor(Detail.Identity id)
    {
        if (id.ShareUrl is not { Length: > 0 } url) return null;
        return () =>
        {
            if (Actions.Services.Clipboard is not { } copy) return;
            copy(url);
            _ = Notify.Say(Loc.Get(Strings.Menu.LinkCopied), InfoBarSeverity.Success);
        };
    }

    // ══ 5. THE ATTRIBUTION ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The billed artists as links in the accent, each its own click, separated by commas.</summary>
    static TextSpan[] ArtistSpans(IReadOnlyList<Controls.Face> artists)
    {
        var spans = new TextSpan[artists.Count * 2 - 1];
        int at = 0;
        for (int i = 0; i < artists.Count; i++)
        {
            if (i > 0) spans[at++] = new TextSpan(", ");
            var face = artists[i];
            spans[at++] = new TextSpan(face.Name, Weight: 400, Color: Tok.AccentTextPrimary, OnClick: face.OnClick);
        }
        return spans;
    }

    /// <summary>The billed names as one run of links (the hero's facts line), the commas between them in the line's <paramref name="ink"/>.</summary>
    public static SpanTextEl Names(IReadOnlyList<Controls.Face> artists, ColorF ink)
        => new(ArtistSpans(artists))
        {
            Size = WinUiDetailRules.AttributionSize, LineHeight = WinUiDetailRules.AttributionLine, Color = ink,
            Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
        };

    /// <summary>The billed artists' portraits, overlapping, each in a ring of the page's ground (<paramref name="ringed"/>).</summary>
    public static BoxEl AvatarPile(IReadOnlyList<Controls.Face> artists, float avatar, bool ringed)
    {
        int shown = Math.Min(artists.Count, WinUiDetailRules.AvatarMax);
        var kids = new Element[shown];
        float ring = ringed ? WinUiDetailRules.AvatarRing : 0f, outer = avatar + 2f * ring;
        for (int i = 0; i < shown; i++)
        {
            var face = artists[i];
            kids[i] = new BoxEl
            {
                Key = "avatar:" + i.ToString(CultureInfo.InvariantCulture),
                Width = outer, Height = outer, Shrink = 0f, Corners = CornerRadius4.All(outer / 2f),
                Fill = ringed ? Prop.Of(static () => R.Layer.FileArea) : ColorF.Transparent, Padding = Edges4.All(ring),
                Margin = new Edges4(i == 0 ? 0f : -WinUiDetailRules.AvatarOverlap, 0f, 0f, 0f),
                Children = [PersonPicture.Create("", avatar, displayName: face.Name, imageSourcePath: face.ImageUrl)],
            };
        }
        return new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Children = kids };
    }

    /// <summary>The eyebrow row of a list that can carry the "Saved" chip (W-Playlist: "Playlist · public  [✓ Saved]"): the words, then the chip 8 after them while
    /// <paramref name="saveUri"/> is in the library. The row holds the chip's height whether or not it shows, so saving or removing the list moves nothing.</summary>
    public static Element EyebrowWithChip(string text, WinUiHeroForm form, string saveUri) => new BoxEl
    {
        Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiDetailRules.ChipAfterWords, Height = form.ChipHeight, MinWidth = 0f,
        Children = [EyebrowRun(text, form) with { Shrink = 1f }, SavedMark(saveUri, form.ChipHeight)],
    };

    /// <summary>The "Saved" chip of <paramref name="saveUri"/>, <paramref name="height"/> tall.</summary>
    public static Element SavedMark(string saveUri, float height)
        => Embed.Comp(() => new SavedChip { Uri = saveUri, Height = height }) with { Key = "hero-chip:" + saveUri };

    /// <summary>The "Saved" chip: a 10 check and the word (12) on the control fill, 0 6 padding, r4; nothing while the list is not saved.</summary>
    sealed class SavedChip : Component
    {
        public required string Uri { get; init; }
        public required float Height { get; init; }

        public override Element Render()
        {
            var lib = Controls.Library;
            if (lib is null || !lib.IsSaved(Uri)) return new BoxEl();
            return new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiDetailRules.ChipGap, Height = Height, Shrink = 0f,
                Padding = new Edges4(WinUiDetailRules.ChipPad, 0f, WinUiDetailRules.ChipPad, 0f), Corners = CornerRadius4.All(WinUiDetailRules.ChipRadius),
                Fill = Tok.FillControlDefault,
                Children =
                [
                    Icon(Icons.Check, WinUiDetailRules.ChipCheck) with { Color = Tok.TextPrimary },
                    new TextEl(Loc.Get(Strings.Menu.Saved)) { Size = WinUiDetailRules.MetaSize, LineHeight = WinUiDetailRules.MetaLine, Color = Tok.TextPrimary, MaxLines = 1 },
                ],
            };
        }
    }

    /// <summary>The description line (W-Playlist, W-PlaylistFollowed): Body 14/20 in the hero's quiet <paramref name="ink"/>, one line, ellipsized.</summary>
    public static TextEl DescriptionRun(string text, ColorF ink) => new(text)
    {
        Size = WinUiDetailRules.DescriptionSize, LineHeight = WinUiDetailRules.DescriptionLine, Color = ink, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    /// <summary>The eyebrow: Caption in Text 2 (the size and line are the tier's), one line.</summary>
    public static TextEl EyebrowRun(string text, WinUiHeroForm form) => new(text)
    {
        Size = form.EyebrowSize, LineHeight = form.EyebrowLine, Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    // ══ 6. THE BILLED-ARTIST LINE BOX (the album's AlbumArtistLine key) ═════════════════════════════════════════════════════

    const string LocRailMoreArtists = "detail.row.moreArtists";

    /// <summary>The line box's height ease: real layout, so the rows under it reflow with it.</summary>
    static readonly LayoutTransition ArtistLineReflow = new(TransitionChannels.Size, MotionTok.ContentResize.ToDynamics(),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);
    static readonly EnterExit ArtistFaceFade = new(Opacity: 0f, Active: true);

    /// <summary>The billed-artist line in one mode: the ONE look both the default line and the album's own (<c>Album.FacePileHost</c>) paint. The NAME is
    /// what survives: <see cref="RailArtistLine"/> drops the faces first (Wide: pile + names, Medium: the lead face + names on two lines + "+N", Narrow:
    /// names only), and the chevron follows the text in every mode. Nothing under the pointer moves on hover (the plate is a fill); a mode change never
    /// snaps: the line box eases its height, the face slots are keyed per mode and cross-fade in place, and the names glide to their new position
    /// (<see cref="Shove"/>).</summary>
    public static Element ArtistLineBox(RailArtistMode mode, ArtistLineSpec s)
    {
        var kids = new List<Element>(4);
        if (s.Faces.Count > 0)
        {
            if (mode == RailArtistMode.Wide)
                kids.Add(FaceSlot("faces:pile", Controls.FacePile(s.Faces, RailArtistLine.WideFaces, s.Overflow)));
            else if (mode == RailArtistMode.Medium)
            {
                var lead = s.Faces[0];
                kids.Add(FaceSlot("faces:lead", PersonPicture.Create("", Skeleton.OwnerAvatar, displayName: lead.Name, imageSourcePath: lead.ImageUrl)));
            }
        }

        bool wide = mode == RailArtistMode.Wide;
        kids.Add(new BoxEl
        {
            Key = "names", Direction = 0, Shrink = 1f, MinWidth = 0f, Layout = Shove,
            Children =
            [
                new TextEl(s.Names)
                {
                    Size = WinUiDetailRules.ArtistNamesSize, LineHeight = RailArtistLine.TextLine, Weight = 600, Color = Tok.AccentTextPrimary,
                    MinWidth = 0f, Shrink = 1f,
                    MaxLines = wide ? 1 : 2, Wrap = wide ? TextWrap.NoWrap : TextWrap.WrapWholeWords,
                    Trim = TextTrim.CharacterEllipsis,
                },
            ],
        });
        int plus = mode == RailArtistMode.Medium ? RailArtistLine.PlusN(s.Count, 1) : 0;
        if (plus > 0)
            kids.Add(new TextEl(Loc.Format(LocRailMoreArtists, ("count", plus)))
            {
                Key = "plus", Size = WinUiDetailRules.ArtistPlusSize, LineHeight = WinUiDetailRules.ArtistPlusLine, Weight = 600,
                Color = Tok.TextTertiary, Shrink = 0f, MaxLines = 1,
            });
        if (s.Menu) kids.Add(new BoxEl
        {
            Key = "chevron", Shrink = 0f, AlignItems = FlexAlign.Center, Layout = Shove,
            Children = [Icon(Icons.ChevronDownSmall, 8f, Tok.TextTertiary)],
        });

        bool live = s.Click is not null;
        Element trigger = new BoxEl
        {
            Key = "trigger",
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Shrink = 1f, MinWidth = 0f, MaxWidth = s.Width,
            Padding = new Edges4(WinUiDetailRules.ArtistTriggerPadX, RailArtistLine.PadY, WinUiDetailRules.ArtistTriggerPadX, RailArtistLine.PadY),
            Corners = CornerRadius4.All(Radii.Card),
            Fill = ColorF.Transparent,
            HoverFill = live ? Tok.FillCardDefault : ColorF.Transparent, PressedFill = live ? Tok.FillSubtleTertiary : ColorF.Transparent,
            Role = !live ? AutomationRole.None : s.Menu ? AutomationRole.Button : AutomationRole.Hyperlink,
            Focusable = live, Cursor = live ? CursorId.Hand : (CursorId?)null,
            FocusVisualMargin = Design.FocusInsetRow,
            OnClick = s.Click, OnKeyDown = s.OnKey, OnRealized = s.OnRealized,
            Children = kids.ToArray(),
        };
        // The tooltip wrapper shrink-wraps to the trigger, whose MaxWidth is the line's measure: it can never outgrow the row.
        if (s.Menu) trigger = ToolTip.Wrap(trigger, s.Tip);

        return new BoxEl
        {
            Key = "artist-line", Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f, MaxWidth = s.Width,
            MinHeight = RailArtistLine.HeightOf(mode), ClipToBounds = true, Animate = ArtistLineReflow,
            Children = [trigger],
        };
    }

    /// <summary>One mode's face slot: keyed per look, so a width step cross-fades the faces in place.</summary>
    static Element FaceSlot(string key, Element faces) => new BoxEl
    {
        Key = key, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Children = [faces],
        Enter = ArtistFaceFade, Exit = ArtistFaceFade, Transition = MotionTok.ControlFaster,   // Design.Motion.Faster (83 ms)
    };
}
