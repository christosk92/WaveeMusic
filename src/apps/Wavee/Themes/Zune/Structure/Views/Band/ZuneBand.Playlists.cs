// ── Themes/Zune/Structure/Views/Band/ZuneBand.Playlists.cs — the band's playlists pivot (concept 1, owner-approved 2026-11-29) ────────────────
//
// Board C1-Pivot (scratch/zuneplaylists). The core hands the band the user's playlists (`BandProps.Playlists`, the playlists pivot (2026-11-29)); the option
// (`playlistsPivot`, Settings › Appearance › Zune options › Band, beside "pins in the band") turns the pivot on:
//
//   THE WORD   "playlists", row 1's last word. Switched on it fades in while its slot opens from 0 (`ZunePlaylistsRules.WordMotion`), so no other word
//              moves; off, the reverse. Beside it (Small and up), while the word is hovered or focused, the jump layer's key, spelled from its
//              binding (`BandPlaylists.JumpKey`), in the search pill's "ctrl f" chip (its slot reserved, so it moves nothing); under it the pins' playing dot while a playlist is the playing context. A click opens the playlist played
//              last; a track drag resting on it springs the pivot open (`BandPlaylists.Spring`); its menu hides the pivot.
//   ROW 2      lit (the page on screen is a playlist), the playlists in the "lead with" order, as many as the tier holds, scrolling on one line;
//              the lit one at the selected weight. The order is TAKEN WHEN THE PIVOT LIGHTS and kept while it stays lit (a
//              playlist played or renamed never reshuffles the row under the pointer; one added joins at the end). Then "all N" (the jump layer, only
//              when the row does not hold them all), "new playlist", "edit" (the tray) and the page's actions. A name opens its playlist (the pivot slide: one to
//              the right comes in from the right); Left / Right flick to the neighbour, the focus following; Home / End reach the first name and
//              "all"; a letter moves the focus to the next name it starts. A song dropped on a name is added to that playlist.
//   THE TRAY   "edit" folds a tray down under the band (no dialog): the pinned playlists, then the recent ones, each with its pin toggle; the pivot's
//              switch (the option itself, written as Settings writes it, so it switches back on in place); the "lead with" pills. "done" folds it.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using P = Wavee.Themes.Zune.ZunePlaylistsRules;

namespace Wavee.Themes.Zune;

internal sealed partial class ZuneBand
{
    /// <summary>The "playlists" word has the keyboard focus (its key hint shows, as on hover).</summary>
    readonly Signal<bool> _wordFocus = new(false);

    /// <summary>The tray is open (row 2's "edit").</summary>
    readonly Signal<bool> _trayOpen = new(false);

    /// <summary>Row 1 with the playlists word: the core's destinations and a fifth one, rebuilt only when the core's list instance moves.</summary>
    IReadOnlyList<BandDestination>? _withFor, _with;

    /// <summary>The row-2 order taken when the pivot lit (uris), the lead it was taken under, the list it was taken from.</summary>
    readonly List<string> _snap = new(32);
    IReadOnlyList<BandPlaylist>? _snapFrom;
    BandPlaylistOrder _snapOrder;
    bool _snapLit;
    readonly List<BandPlaylist> _row = new(32);
    readonly Dictionary<string, BandPlaylist> _byUri = new(StringComparer.Ordinal);
    readonly ScrollHandle _playlistNamesScroll = new();

    /// <summary>The last actions a playlist page published on the pivot (held as a shimmer while the next page's are coming).</summary>
    IReadOnlyList<PageAction>? _heldActions;

    /// <summary>The name the keyboard just flicked to: the focus moves to it once it is lit and realized.</summary>
    string? _refocus;

    IReadOnlyList<BandDestination> WithPlaylists(IReadOnlyList<BandDestination> core, BandPlaylists pl)
    {
        if (_with is not null && ReferenceEquals(core, _withFor)) return _with;
        var list = new List<BandDestination>(core.Count + 1);
        list.AddRange(core);
        list.Add(new BandDestination(P.PivotId, Loc.Get(Strings.Theme.Zune.Band.Playlists), Icons.MusicNote, pl.OpenLast));
        _withFor = core;
        _with = list;
        return list;
    }

    /// <summary>The page on screen is a playlist (the tray stays open over it with the pivot switched off). Tracked.</summary>
    static bool PlaylistsReach(BandPlaylists pl) => pl.OnScreen() is not null;

    static BandPlaylistOrder OrderOf(ZunePlaylistsLead lead) => lead switch
    {
        ZunePlaylistsLead.Recent => BandPlaylistOrder.Recent,
        ZunePlaylistsLead.MyOrder => BandPlaylistOrder.MyOrder,
        _ => BandPlaylistOrder.PinnedThenRecent,
    };

    // ── row 1: the word ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The "playlists" word: a pivot (<see cref="Pivot"/>'s tab), with the key hint beside it and the playing dot under it, entering and leaving
    /// with its slot's width; its menu hides the pivot; a track drag resting on it springs the pivot open.</summary>
    Element PlaylistsWord(BandDestination d, BandPlaylists pl, bool lit, bool tabStop, int slot, ZuneBandLayout rec, ZuneBandType type,
        Action<BandTabRow, int, KeyEventArgs> key, bool carousel, IOverlayService overlay)
    {
        var tab = (BoxEl)Pivot(d, lit, tabStop, slot, rec, type, key, carousel);
        var kids = new List<Element>(3) { tab.Children[0] };
        // The jump layer's key, from its binding: a quiet chip beside the word (the search pill's "ctrl f"), shown only while the word is hovered or has
        // the keyboard focus (owner, 2026-11-29), fading in and out. Its slot is always reserved, so its coming moves nothing; none at Compact (the touch
        // tier, no hover). Two layers in that slot: the hover reveal (the house's: a child's HoverOpacity follows its container's hover, as a pin's play disc does) and the focus one.
        if (P.HintShown(rec.Tier) && pl.JumpKey() is { Length: > 0 } words)
        {
            var focus = _wordFocus;
            kids.Add(new BoxEl
            {
                Key = P.HintKey, Direction = 0, ZStack = true, Shrink = 0f, AlignItems = FlexAlign.Center, HitTestVisible = false,
                Margin = new Edges4(P.HintGap, 0f, 0f, 0f),
                Children =
                [
                    HintChip(words) with { Opacity = 0f, HoverOpacity = 1f, Transition = P.HintFade },
                    HintChip(words) with { Opacity = Prop.Of(() => focus.Value ? 1f : 0f), Transition = P.HintFade },
                ],
            });
        }
        var row = new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Children = kids.ToArray() };
        // The pins' playing dot, under the word, while a playlist is the playing context.
        var dot = new BoxEl
        {
            Key = P.DotKey, Width = P.DotSize, Height = P.DotSize, Corners = CornerRadius4.All(P.DotSize / 2f), HitTestVisible = false,
            JustifySelf = FlexAlign.Center, AlignSelf = FlexAlign.End, Margin = new Edges4(0f, 0f, 0f, P.DotFoot),
            Fill = Prop.Of(() => pl.Playing() ? Tok.AccentDefault : ColorF.Transparent),
        };
        var wordFocus = _wordFocus;
        var box = tab with
        {
            ZStack = true, Direction = 0,
            OnFocusChanged = f => wordFocus.Value = f,
            Animate = Design.Reduced ? null : carousel ? P.WordMotionInCarousel : P.WordMotion,
            DropTarget = pl.Spring,
            Children = [row, dot],
        };
        if (!Controls.IsNullOverlay(overlay)) box = box.WithContextMenu(overlay, () => PivotMenu(pl.Create));
        return box;
    }

    /// <summary>The key hint's chip: the binding's words in the micro voice, Zune-cased, in a divider ring.</summary>
    BoxEl HintChip(string words) => new()
    {
        Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, HitTestVisible = false,
        Padding = P.HintPad, BorderWidth = P.HintRing, BorderColor = Tok.StrokeDividerDefault,
        Children =
        [
            R.Type.MicroMeta(words) with
            {
                Color = Prop.Of(_restInk!), Case = R.Case.For(LabelKind.Label), MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f,
            },
        ],
    };

    static ContextMenuModel PivotMenu(Action? create)
    {
        var hide = new MenuFlyoutItem(Loc.Get(Strings.Theme.Zune.Band.HidePivot), Icons.Remove, true, static () => WritePivot(false));
        return new ContextMenuModel(create is null
            ? [hide]
            : [new MenuFlyoutItem(Loc.Get(Strings.Detail.NewPlaylist), Icons.Add, true, create), hide]);
    }

    /// <summary>The pivot's option, written from the band (its in-place home).</summary>
    static void WritePivot(bool on)
    {
        if (SettingsSpec.TryResolve(SettingsSpec.ThemeOptionPrefix + ZuneStructure.PlaylistsPivotQualifiedId, out SettingsDial dial, out _))
            dial.WriteToggle(on, SettingsSurfaces.BandTray);
    }

    /// <summary>The lead option, written from the tray.</summary>
    static void WriteLead(ZunePlaylistsLead lead)
    {
        if (SettingsSpec.TryResolve(SettingsSpec.ThemeOptionPrefix + ZuneStructure.PlaylistsLeadQualifiedId, out SettingsDial dial, out _))
            dial.WriteChoice((int)lead, SettingsSurfaces.BandTray);
    }

    // ── row 2: the playlists ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The row's playlists: the lead order as it stood when the pivot lit, the ones added since at the end, at most the tier's cap (the lit one
    /// always among them). Plain fields: the render keeps the order, it writes no signal.</summary>
    IReadOnlyList<BandPlaylist> RowOf(BandPlaylists pl, string litUri, WidthTier window, out int total)
    {
        var order = OrderOf(ZuneOptions.PlaylistsLead());
        var items = pl.Items(order);
        total = items.Count;
        if (!_snapLit || order != _snapOrder)
        {
            _snap.Clear();
            for (int i = 0; i < items.Count; i++) _snap.Add(items[i].Uri);
            _snapLit = true;
            _snapOrder = order;
            _snapFrom = items;
        }
        _byUri.Clear();
        for (int i = 0; i < items.Count; i++) _byUri[items[i].Uri] = items[i];
        if (!ReferenceEquals(items, _snapFrom))
        {
            // The list moved under a lit pivot: keep the order the user arrived to, drop what left, append what came.
            var kept = new HashSet<string>(StringComparer.Ordinal);
            for (int i = _snap.Count - 1; i >= 0; i--)
                if (!_byUri.ContainsKey(_snap[i]) || !kept.Add(_snap[i])) _snap.RemoveAt(i);
            for (int i = 0; i < items.Count; i++)
                if (kept.Add(items[i].Uri)) _snap.Add(items[i].Uri);
            _snapFrom = items;
        }
        _row.Clear();
        int cap = P.RowCap(window);
        bool litIn = false;
        for (int i = 0; i < _snap.Count && _row.Count < cap; i++)
        {
            var it = _byUri[_snap[i]];
            _row.Add(it);
            if (string.Equals(it.Uri, litUri, StringComparison.Ordinal)) litIn = true;
        }
        // The page on screen is always in its row (a playlist opened from elsewhere past the cap joins at its end).
        if (!litIn && _byUri.TryGetValue(litUri, out var shown)) _row.Add(shown);
        return _row;
    }

    /// <summary>Row 2 on the pivot: the scrolling playlist tabs, "new playlist", "all N", "edit", then the page's actions. The same row element and
    /// keys as the page's own row 2, so the band's entrance, exit and page-synced swap apply; its swap layer is keyed by the pivot alone, so a flick
    /// from one playlist to the next keeps the row and moves only the weight.</summary>
    Element PlaylistsRow2(BandPlaylists pl, string litUri, IReadOnlyList<PageAction> actions, ZuneBandLayout rec, ZuneBandType type,
        bool actionsPending, bool pagePending, WidthTier window, InputHooks hooks)
    {
        IReadOnlyList<BandPlaylist> row = RowOf(pl, litUri, window, out int total);
        var nodes = _views;
        int at = -1;
        for (int i = 0; i < row.Count; i++) if (string.Equals(row[i].Uri, litUri, StringComparison.Ordinal)) { at = i; break; }
        // Where row 1 rotates (Compact), row 2 does too: the lit playlist leads, the ones before it following at the end, so it is on screen on the
        // 400-wide touch row; a flick slides the names round to the new lead (their position slide).
        if (rec.Rotate && at > 0)
        {
            var rotated = new BandPlaylist[row.Count];
            for (int i = 0; i < row.Count; i++) rotated[i] = row[(at + i) % row.Count];
            row = rotated;
            at = 0;
        }
        bool all = total > row.Count;

        // The rotating row (Compact) is a cycle, as row 1 is there: Left from the lead steps to the last name.
        bool cyclic = rec.Rotate;

        void Focus(string id)
        {
            if (nodes.HandleOf(id) is { IsNull: false } n) (hooks.MoveFocusVisual ?? hooks.RestoreFocus)?.Invoke(n);
        }

        void OnNameKey(int slot, KeyEventArgs e)
        {
            if (e.Handled || e.Mods != KeyModifiers.None) return;
            switch (e.KeyCode)
            {
                case Keys.Left when slot > 0 || (cyclic && row.Count > 1):
                    e.Handled = true;
                    _refocus = row[(slot - 1 + row.Count) % row.Count].Uri;
                    row[(slot - 1 + row.Count) % row.Count].Go(-1);
                    return;
                case Keys.Right when slot < row.Count - 1 || (cyclic && row.Count > 1):
                    e.Handled = true;
                    _refocus = row[(slot + 1) % row.Count].Uri;
                    row[(slot + 1) % row.Count].Go(1);
                    return;
                case Keys.Left or Keys.Right:
                    e.Handled = true;
                    return;
                case Keys.Home:
                    e.Handled = true;
                    if (row.Count > 0) Focus(P.NameKeyPrefix + row[0].Uri);
                    return;
                case Keys.End:
                    e.Handled = true;
                    Focus(all ? P.AllKey : P.EditKey);
                    return;
            }
            // A letter moves the focus to the next name that starts with it (after this one, round to the start).
            if (e.KeyCode is >= Keys.A and <= Keys.Z && row.Count > 0)
            {
                char c = (char)('a' + (e.KeyCode - Keys.A));
                for (int k = 1; k <= row.Count; k++)
                {
                    var next = row[(slot + k) % row.Count];
                    if (next.Name.Length > 0 && char.ToLowerInvariant(next.Name[0]) == c) { e.Handled = true; Focus(P.NameKeyPrefix + next.Uri); return; }
                }
            }
        }

        // Reveal a selected tab beyond the visible names, then follow keyboard navigation with focus.
        UseLayoutEffect(() =>
        {
            if (rec.Rotate)
                _playlistNamesScroll.ScrollTo(0, ScrollMove.Immediate);
            else if (Context.Scene is { } scene && nodes.HandleOf(P.NameKeyPrefix + litUri) is { IsNull: false } selected
                && scene.IsLive(selected))
                scene.BringIntoView(selected, move: Design.Reduced ? ScrollMove.Immediate : ScrollMove.Glide);
            if (_refocus is not { } want || !string.Equals(want, litUri, StringComparison.Ordinal)) return;
            _refocus = null;
            Focus(P.NameKeyPrefix + want);
        }, DepKey.Combine(litUri, DepKey.From((int)window, total)));

        var run = new Element[row.Count];
        for (int i = 0; i < row.Count; i++)
        {
            var it = row[i];
            bool isLit = i == at;
            int slot = i;
            string id = P.NameKeyPrefix + it.Uri;
            nodes.Add(id);
            var text = SubText(R.Type.SubPivot(it.Name), type) with
            {
                Color = isLit ? Tok.TextPrimary : Tok.TextSecondary, HoverColor = Tok.TextPrimary,
                // A playlist's name in its own casing (A10: names are never re-cased).
                Case = TextCase.AsWritten, MaxLines = 1, Shrink = 0f,
            };
            var bold = text with { Weight = (ushort)R.Type.FacetCompactStyle.SelectedWeight };
            Element word = isLit ? bold : new BoxEl
            {
                Direction = 0, ZStack = true, AlignItems = FlexAlign.Center, Shrink = 0f,
                Children = [new BoxEl { Opacity = 0f, HitTestVisible = false, Shrink = 0f, Children = [bold] }, text],
            };
            int step = at < 0 ? 0 : i > at ? 1 : i < at ? -1 : 0;
            var go = it.Go;
            run[i] = new BoxEl
            {
                Key = id, Direction = 1, Height = rec.Row2H, Shrink = 0f,
                HitSlop = new Edges4(P.NameSlop(rec), 0f, P.NameSlop(rec), 0f),
                Role = AutomationRole.Tab, Focusable = true, TabStop = isLit || (at < 0 && i == 0), AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
                OnClick = isLit ? null : () => go(step),
                OnKeyDown = e => OnNameKey(slot, e),
                OnRealized = h => nodes.Realized(id, h),
                Animate = Design.Reduced ? null : ZuneMotion.PivotSlide,
                // A song dropped on the name is added to the playlist (an editable one; the core's deposit).
                DropTarget = it.Drop,
                Children =
                [
                    new BoxEl { Grow = 1f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Children = [word] },
                    new BoxEl { Height = ZuneBandRules.UnderlineH, Shrink = 0f, HitTestVisible = false },
                ],
            };
        }

        Element names = new ScrollEl
        {
            Horizontal = true, Height = rec.Row2H, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f,
            Margin = new Edges4(-ZuneBandRules.Row2SlopRoom, 0f, 0f, 0f),
            Handle = _playlistNamesScroll, EdgeCues = ScrollEdgeCues.None, SuppressScrollBar = true,
            Content = new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = rec.Row2Gap, Height = rec.Row2H, Shrink = 0f,
                Padding = new Edges4(ZuneBandRules.Row2SlopRoom, 0f, 0f, 0f),
                Children = run,
            },
        };

        var tail = new List<Element>(3);
        if (pl.Create is { } create)
        {
            string label = Loc.Get(Strings.Detail.NewPlaylist);
            if (rec.Narrow)
                tail.Add(ToolTip.Wrap(new BoxEl
                {
                    Key = P.CreateKey, Width = rec.Row2H, Height = rec.Row2H, Shrink = 0f,
                    AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Role = AutomationRole.Button, AutomationName = label, Focusable = true, Cursor = CursorId.Hand,
                    OnClick = create,
                    Children = [Ui.Icon(Icons.Add, P.PinGlyph, Tok.TextSecondary)],
                }.Interactive(Interaction.Subtle), label));
            else
                tail.Add(RowWord(P.CreateKey, label, lit: false, accent: false, create, rec, type, nodes) with { TabStop = true });
        }
        if (all)
        {
            nodes.Add(P.AllKey);
            tail.Add(RowWord(P.AllKey, Strings.Theme.Zune.Band.AllPlaylists(total), lit: false, accent: false, pl.OpenAll, rec, type, nodes));
        }
        nodes.Add(P.EditKey);
        bool open = _trayOpen.Value;
        tail.Add(EditWord(open, rec, type, nodes));
        // A flick lands on a page that has not published its actions yet: the leaving playlist's stand as a shimmer of their own shapes until the
        // new ones come (not interactive), so "all" and "edit" never jump by the actions' width for a frame. When the new set differs (a save pill),
        // the tail and the actions cross-fade in place, keyed by the set's ids (the page's chrome lands after the frame's motion capture, so a slide
        // there would snap; a swap layer is what row 2 itself does).
        if (actions.Count > 0) _heldActions = actions;
        else if (pagePending && _heldActions is { Count: > 0 } held) { actions = held; actionsPending = true; }
        var ends = new List<Element>(2) { new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = rec.Row2Gap, Shrink = 0f, Children = tail.ToArray() } };
        if (actions.Count > 0) ends.Add(Actions(actions, _photo, actionsPending));
        var sig = new System.Text.StringBuilder(32);
        for (int i = 0; i < actions.Count; i++) sig.Append(actions[i].Id).Append(',');
        var kids = new List<Element>(2)
        {
            names,
            new BoxEl
            {
                // The swap's slot draws nothing: only its layers show, and they cross-fade in place.
                Direction = 0, ZStack = true, Shrink = 0f, AlignItems = FlexAlign.Center,
                Children =
                [
                    new BoxEl
                    {
                        Key = P.TailKey + ":" + (sig.Length > 0 ? sig.ToString(0, sig.Length - 1) : "none"), Direction = 0, AlignItems = FlexAlign.Center, Gap = rec.Row2Gap, Shrink = 0f,
                        Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade,
                        Children = ends.ToArray(),
                    },
                ],
            },
        };
        return new BoxEl
        {
            Key = ZuneBandRules.Row2Key, Direction = 0, AlignItems = FlexAlign.Center, Height = rec.Row2H, Shrink = 0f, MinWidth = 0f, ZStack = true,
            Enter = Design.Reduced ? null : ZuneBandRules.Row2Enter, Exit = Design.Reduced ? null : ZuneBandRules.Row2Exit,
            Children =
            [
                new BoxEl
                {
                    Key = ZuneBandRules.Row2Key + ":" + P.PivotId, Grow = 1f, Direction = 0, AlignItems = FlexAlign.Center,
                    Height = rec.Row2H, MinWidth = 0f, Gap = rec.Row2Gap,
                    Enter = ZuneMotion.SwapFade, Exit = ZuneMotion.SwapFade,
                    Children = kids.ToArray(),
                },
            ],
        };
    }

    /// <summary>One word of row 2's tail ("all N"): a button in the views' voice.</summary>
    static BoxEl RowWord(string key, string label, bool lit, bool accent, Action go, ZuneBandLayout rec, ZuneBandType type, BandTabRow nodes)
    {
        var text = SubText(R.Type.SubPivot(label), type) with
        {
            Color = accent ? R.Ink.AccentDecor : lit ? Tok.TextPrimary : Tok.TextSecondary, HoverColor = accent ? R.Ink.AccentDecor : Tok.TextPrimary,
            Weight = accent ? (ushort)R.Type.FacetCompactStyle.SelectedWeight : (ushort)R.Type.FacetCompactStyle.RestWeight,
            Case = R.Case.For(LabelKind.Navigation), MaxLines = 1, Shrink = 0f,
        };
        return new BoxEl
        {
            Key = key, Direction = 0, Height = rec.Row2H, Shrink = 0f, AlignItems = FlexAlign.Center,
            HitSlop = new Edges4(rec.ViewSlopX, 0f, rec.ViewSlopX, 0f),
            Role = AutomationRole.Button, Focusable = true, TabStop = false, AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
            OnClick = go,
            OnRealized = h => nodes.Realized(key, h),
            Children = [text],
        };
    }

    /// <summary>"edit" (the tray folded) or "done" (open, in the accent): both words stand in one slot, the other unseen, so the slot never changes width.</summary>
    Element EditWord(bool open, ZuneBandLayout rec, ZuneBandType type, BandTabRow nodes)
    {
        var trayOpen = _trayOpen;
        TextEl Word(string label, bool accent) => SubText(R.Type.SubPivot(label), type) with
        {
            Color = accent ? R.Ink.AccentDecor : Tok.TextSecondary, HoverColor = accent ? R.Ink.AccentDecor : Tok.TextPrimary,
            Weight = accent ? (ushort)R.Type.FacetCompactStyle.SelectedWeight : (ushort)R.Type.FacetCompactStyle.RestWeight,
            Case = R.Case.For(LabelKind.Navigation), MaxLines = 1, Shrink = 0f,
        };
        return new BoxEl
        {
            Key = P.EditKey, Direction = 0, Height = rec.Row2H, Shrink = 0f, AlignItems = FlexAlign.Center, ZStack = true,
            HitSlop = new Edges4(rec.ViewSlopX, 0f, rec.ViewSlopX, 0f),
            Role = AutomationRole.Button, Focusable = true, TabStop = false, AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
            OnClick = () => trayOpen.Value = !trayOpen.Peek(),
            OnRealized = h => nodes.Realized(P.EditKey, h),
            Children =
            [
                new BoxEl { Opacity = open ? 0f : 1f, HitTestVisible = false, AlignSelf = FlexAlign.Center, Children = [Word(Loc.Get(Strings.Theme.Zune.Band.Edit), accent: false)] },
                new BoxEl { Opacity = open ? 1f : 0f, HitTestVisible = false, AlignSelf = FlexAlign.Center, Children = [Word(Loc.Get(Strings.Theme.Zune.Band.Done), accent: true)] },
            ],
        };
    }

    // ── the tray ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The tray's slot under the rows: always mounted (a crossing or the first open moves nothing); the tray inside it comes and goes whole, its
    /// height revealed as the band slot eases (the page follows). The tray closes when it has nothing to stand over.</summary>
    Element TraySlot(BandPlaylists? pl, ZuneBandLayout rec, WidthTier window, bool pivotOn)
    {
        bool shown = pl is not null;
        var trayOpen = _trayOpen;
        // The tray outlives no playlist page: leaving one folds it (an effect: a render never writes a signal).
        UseEffect(() => { if (!shown && trayOpen.Peek()) trayOpen.Value = false; }, shown ? 1 : 0);
        return new BoxEl
        {
            Direction = 0, Shrink = 0f, MinWidth = 0f, ClipToBounds = true, Justify = FlexJustify.Center,
            // The band's column (the insets and the page cap, as the rows have them): the tray stands at the rows' x.
            Children = shown
                ? [
                    Inset(rec.Inset),
                    new BoxEl
                    {
                        Direction = 1, Grow = 1f, Shrink = 1f, Basis = 0f, MinWidth = 0f, MaxWidth = ZuneFrameRules.PageCap, AlignItems = FlexAlign.Stretch,
                        Children = [Tray(pl!, rec, window, pivotOn)],
                    },
                    Inset(rec.Row2End),
                ]
                : [],
        };
    }

    Element Tray(BandPlaylists pl, ZuneBandLayout rec, WidthTier window, bool pivotOn)
    {
        var items = pl.Items(BandPlaylistOrder.PinnedThenRecent);
        var pinned = new List<Element>(8);
        var recent = new List<Element>(P.TrayRecent);
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it.Pinned) pinned.Add(TrayRow(it, pl));
            else if (recent.Count < P.TrayRecent) recent.Add(TrayRow(it, pl));
        }
        var kids = new List<Element>(pinned.Count + recent.Count + 6);
        if (pinned.Count > 0)
        {
            kids.Add(Caption(Loc.Get(Strings.Theme.Zune.Band.TrayPinned)));
            kids.AddRange(pinned);
        }
        if (recent.Count > 0)
        {
            kids.Add(Caption(Loc.Get(Strings.Theme.Zune.Band.TrayRecent)));
            kids.AddRange(recent);
        }
        kids.Add(new BoxEl
        {
            Height = 1f, Shrink = 0f, Margin = new Edges4(0f, P.TrayRuleGap, 0f, P.TrayRuleGap), HitTestVisible = false,
            Fill = Prop.Of(static () => Tok.StrokeDividerDefault),
        });
        // The pivot's switch: the option itself (switched off here, the tray stays over the playlist so it switches back on in place).
        kids.Add(new BoxEl
        {
            Key = P.TraySwitchKey, Direction = 0, AlignItems = FlexAlign.Center, MinHeight = P.TraySwitchH, Shrink = 0f, MinWidth = 0f,
            Children =
            [
                new BoxEl
                {
                    Grow = 1f, Shrink = 1f, MinWidth = 0f,
                    Children = [R.Type.TrackTitle(Loc.Get(Strings.Theme.Zune.Band.TrayShow)) with { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
                },
                ToggleSwitch.Create(new Signal<bool>(pivotOn), static on => WritePivot(on)),
            ],
        });
        // The "lead with" pills (the lead option), and "done".
        var lead = ZuneOptions.PlaylistsLead();
        float pillH = window == WidthTier.Compact ? P.PillHCompact : P.PillH;
        var pills = new List<Element>(5)
        {
            R.Type.DenseMeta(Loc.Get(Strings.Theme.Zune.Band.TrayLead)) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1, Shrink = 0f, Margin = new Edges4(0f, 0f, 4f, 0f) },
            Pill(ZunePlaylistsLead.PinnedThenRecent, Strings.Theme.Zune.Options.PlaylistsLeadPinned, lead, pillH, pivotOn),
            Pill(ZunePlaylistsLead.Recent, Strings.Theme.Zune.Options.PlaylistsLeadRecent, lead, pillH, pivotOn),
            Pill(ZunePlaylistsLead.MyOrder, Strings.Theme.Zune.Options.PlaylistsLeadMyOrder, lead, pillH, pivotOn),
        };
        kids.Add(new ScrollEl
        {
            Horizontal = true, SuppressScrollBar = true, AutoEdgeFade = true, MinWidth = 0f, Shrink = 0f,
            Content = new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = P.PillGap, MinHeight = P.TraySwitchH, Shrink = 0f, Children = pills.ToArray() },
        });
        var trayOpen = _trayOpen;
        // With the pivot switched off, row 2 is the page's own and carries no "done": the tray closes from its own foot.
        if (!pivotOn) kids.Add(new BoxEl
        {
            Direction = 0, Justify = FlexJustify.End, Shrink = 0f,
            Children =
            [
                new BoxEl
                {
                    Key = P.TrayDoneKey, Direction = 0, AlignItems = FlexAlign.Center, MinHeight = P.TraySwitchH, MinWidth = P.PinHit, Justify = FlexJustify.End, Shrink = 0f,
                    Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, OnClick = () => trayOpen.Value = false,
                    Children = [R.Type.SubPivot(Loc.Get(Strings.Theme.Zune.Band.Done)) with { Color = R.Ink.AccentDecor, Weight = (ushort)R.Type.FacetCompactStyle.SelectedWeight, Case = R.Case.For(LabelKind.Command), MaxLines = 1 }],
                },
            ],
        });
        return new BoxEl
        {
            Key = P.TrayKey, Direction = 1, Shrink = 0f, MinWidth = 0f, MaxWidth = window >= WidthTier.Standard ? P.TrayMaxW : float.PositiveInfinity,
            Padding = new Edges4(0f, P.TrayPadY, 0f, P.TrayPadY),
            Enter = Design.Reduced ? null : ZuneMotion.SwapFade, Exit = Design.Reduced ? null : ZuneMotion.SwapFade,
            Children = kids.ToArray(),
        };
    }

    static Element Caption(string text) => new BoxEl
    {
        Height = P.TrayCaptionH, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f,
        Children = [R.Type.DenseMeta(text) with { Color = Tok.TextSecondary, Case = R.Case.For(LabelKind.Label), MaxLines = 1 }],
    };

    /// <summary>One playlist of the tray: its cover, its name, its pin (a toggle: pinned in the accent, else the outline).</summary>
    static Element TrayRow(BandPlaylist it, BandPlaylists pl)
    {
        string uri = it.Uri;
        bool pinned = it.Pinned;
        return new BoxEl
        {
            Key = P.TrayRowKeyPrefix + uri, Direction = 0, AlignItems = FlexAlign.Center, Gap = P.TrayCoverGap, MinHeight = P.TrayRowH, Shrink = 0f, MinWidth = 0f,
            Children =
            [
                Controls.Artwork(it.Image, P.TrayCover, P.TrayCover, R.Shape.For(ShapeRole.PinArt), decodePx: P.TrayCoverPx),
                new BoxEl
                {
                    Grow = 1f, Shrink = 1f, MinWidth = 0f,
                    Children = [R.Type.TrackTitle(it.Name) with { Color = Tok.TextPrimary, Case = TextCase.AsWritten, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }],
                },
                ToolTip.Wrap(new BoxEl
                {
                    Key = P.TrayPinKeyPrefix + uri, Width = P.PinHit, Height = P.PinHit, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                    Role = AutomationRole.Button, Focusable = true, Cursor = CursorId.Hand, Corners = CornerRadius4.All(P.PinHit / 2f),
                    HoverFill = R.Layer.ChromeHover, PressedFill = R.Layer.ChromePressed,
                    OnClick = () => pl.SetPinned(uri, !pinned),
                    Children =
                    [
                        new TextEl(Icons.Pin)
                        {
                            Size = P.PinGlyph, FontFamily = Tok.Definition.Fonts.Icon, Color = pinned ? Tok.AccentDefault : Tok.TextSecondary,
                        },
                    ],
                }, pinned ? Strings.Theme.Zune.Band.Unpin(it.Name) : Strings.Theme.Zune.Band.Pin(it.Name)),
            ],
        };
    }

    /// <summary>A "lead with" pill: the accent while it is the lead, the hover layer otherwise.</summary>
    static Element Pill(ZunePlaylistsLead value, string labelKey, ZunePlaylistsLead current, float h, bool enabled)
    {
        bool on = value == current;
        var fill = on ? Tok.AccentDefault : R.Layer.ChromeHover;
        return new BoxEl
        {
            Key = P.TrayLeadKeyPrefix + (int)value, Direction = 0, AlignItems = FlexAlign.Center, Height = h, Shrink = 0f, Padding = P.PillPad,
            Fill = fill, HoverFill = on ? fill : R.Layer.ChromePressed, PressedFill = fill,
            Opacity = enabled ? 1f : ZuneBandRules.DisabledOpacity,
            Role = AutomationRole.RadioButton, Focusable = enabled, Cursor = enabled ? CursorId.Hand : CursorId.Arrow,
            OnClick = enabled ? () => WriteLead(value) : null,
            Children = [R.Type.DenseTitle(Loc.Get(labelKey)) with { Color = on ? ColorContrast.PickContrast(Tok.AccentDefault) : Tok.TextPrimary, Case = R.Case.For(LabelKind.Command), MaxLines = 1 }],
        };
    }
}
