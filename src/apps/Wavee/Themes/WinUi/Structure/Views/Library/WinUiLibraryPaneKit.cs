// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryPaneKit.cs — the parts of the library's podcast and book column ("album head") ───────────────
//
// The owner (2026-12-30): "podcasts here is too ugly. just a plain list sure but its ugly. i would expect also a clear way to go to the Podcast show
// page". Of three concepts the album head was picked: the column is headed as a library album is, and the list under it stays a simple list.
//
//   head      ONE plate that opens the page: the cover · "Podcast · Weekly" · the name · the publisher · "19 episodes · 7 to go"
//   commands  the play button · what it plays ("Up next · Salt Roads" over its bar and the time left) · "..." · "Open show ↗", where an album has
//             "Open album ↗"; in a narrow column what it plays and the "..." take the line under the button
//   bar       what the two fold into as the list scrolls (`ShyStage`): the cover, the name over what is next, the play button, the same link
//   disc      a row's play button, always shown: a ring while in progress, a check once played, the accent while it plays
//
// THE WAY INTO THE BAR is every page head's: the cover, the name and the buttons travel, the rest leaves. The plate under them goes up with the page. Where the bar has
// no room for the play button beside the name, a disc stands for it, and the link docks as the bar's own on the same words (`WinUiLibraryBarEnd`).
//
// Values over their arguments: no hooks and no signals of their own beside the leaves that follow the deck (`WinUiPodcastPlayLeaf`), so the show's
// column and the book's draw the same parts. The numbers are `WinUiLibraryPaneRules`; what the tier decides is `WinUiLibraryPaneLayout`.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;

namespace Wavee.Themes.WinUi;

/// <summary>What the column's head says about the show or the book.</summary>
/// <param name="Uri">The subject (its cover's flight key).</param>
/// <param name="ArtUrl">The cover; null while it is unknown.</param>
/// <param name="Eyebrow">"Podcast · Weekly" / "Audiobook".</param>
/// <param name="Name">The name, one line.</param>
/// <param name="By">The publisher / "By the author".</param>
/// <param name="Meta">"19 episodes · 7 to go" / "12 hr 30 min · 24 chapters".</param>
internal sealed record WinUiLibraryPaneHead(string Uri, string? ArtUrl, string Eyebrow, string Name, string By, string Meta);

/// <summary>What the play button plays, and where the listener is in it.</summary>
/// <param name="Label">The button's word at rest ("Resume").</param>
/// <param name="Accent">The accent button; a standard one when there is nothing new to play.</param>
/// <param name="Lead">"Up next" or "Chapter 9", before the title; "" where the title stands alone ("You're all caught up").</param>
/// <param name="Title">The episode or chapter.</param>
/// <param name="Sub">"2 hr 22 min left" beside the bar, or "14 Nov · 1 hr 17 min"; "" where there is nothing to add.</param>
/// <param name="Progress">0..1 with a bar; below 0 none.</param>
internal sealed record WinUiLibraryPaneUp(string Label, bool Accent, string Lead, string Title, string Sub, float Progress)
{
    /// <summary>The lead names what plays ("Chapter 9"), so it stands while it does; "Up next" reads "Now playing" then.</summary>
    public bool LeadStands { get; init; }
    /// <summary>The button starts something over that is finished: it has the repeat sign.</summary>
    public bool Again { get; init; }
    /// <summary>Nothing here can be played, it can be bought: the button opens the shop, and beside it stands the price.</summary>
    public bool Buys { get; init; }
    /// <summary>What a disc for it shows: a ring while it is in progress, the repeat sign where the button has it.</summary>
    public PodcastRowState State => Again ? PodcastRowState.Played : Progress >= 0f ? PodcastRowState.InProgress : PodcastRowState.Unplayed;

    public string LeadOf(bool playing) => Lead.Length == 0 || LeadStands || !playing ? Lead : Loc.Get(Strings.Player.NowPlaying);
}

/// <summary>The column's verbs. ONE per column, its delegates stable: they read what they act on when they run.</summary>
internal sealed class WinUiLibraryPaneVerbs
{
    /// <summary>The play button's press, and whether what it plays is on the deck and playing (tracked).</summary>
    public required Action Play { get; init; }
    public required Func<bool> Pausing { get; init; }
    /// <summary>Opens the show's or the book's own page, under <see cref="OpenLabel"/>'s word.</summary>
    public required Action Open { get; init; }
    public required Func<string> OpenLabel { get; init; }
    /// <summary>The "..." and a right-click on the head.</summary>
    public required Func<ContextMenuModel?> Menu { get; init; }
    /// <summary>The head drags as the show or the book. Null: it does not drag.</summary>
    public DragSource? Drag { get; init; }
}

/// <summary>The parts of the library's podcast and book column.</summary>
internal static class WinUiLibraryPaneKit
{
    // ══ 1. THE HEAD ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The head: one plate, as tall as its record states, that opens the page, its pieces in <paramref name="stage"/>'s boxes. The pointer finds the plate
    /// wherever it is on it, until the page has moved on. <paramref name="live"/> false (the loading twin): the same tree with nothing to press.</summary>
    public static BoxEl Head(WinUiLibraryPaneHead h, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, IOverlayService? overlay, bool live, ShyStage stage)
    {
        BoxEl pieces = stage.Holds(new BoxEl
        {
            Key = "lib-head:pieces", Direction = 0, Gap = lay.CoverGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Padding = new Edges4(P.Hang, P.HeadPadY, P.Hang, P.HeadPadY),
            Children = [stage.Cover("lib-head:art", Cover(h, lay)), Words(h, lay, stage)],
        });
        BoxEl plate = new() { Key = "lib-head", ZStack = true, Shrink = 0f, MinWidth = 0f, Height = lay.PlateH, Children = live ? [Face(h, v, lay, stage), pieces] : [pieces] };
        if (!live) return plate;
        plate = plate with
        {
            Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleTransparent, PressedFill = Tok.FillSubtleTransparent, Cursor = CursorId.Hand,
            TabStop = false, OnClick = v.Open, Draggable = v.Drag, HitTestVisible = Prop.Of(() => !stage.Gone.Value),
        };
        return overlay is null || Controls.IsNullOverlay(overlay) ? plate : ContextSheets.Attach(plate, overlay, v.Menu);
    }

    /// <summary>What is seen of the plate, under what stands on it: its hover fill and the keyboard's ring go up with the page.</summary>
    static BoxEl Face(WinUiLibraryPaneHead h, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, ShyStage stage) => stage.Leaves("lib-head:face", new BoxEl
    {
        ZStack = true, MinWidth = 0f, Height = lay.PlateH, HitTestVisible = false,
        Children =
        [
            new BoxEl { Corners = Radii.CardAll, Fill = Tok.FillSubtleSecondary, Opacity = 0f, HoverOpacity = 1f, PressedOpacity = P.PlatePressed },
            new BoxEl
            {
                Key = "lib-head:stop", Corners = Radii.CardAll, Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleTransparent, PressedFill = Tok.FillSubtleTransparent,
                Role = AutomationRole.Button, AutomationName = h.Name, Focusable = true, FocusVisualMargin = Design.FocusInsetRow, OnClick = v.Open,
            },
        ],
    });

    /// <summary>The cover; its edge steps with the form, so it eases.</summary>
    static BoxEl Cover(WinUiLibraryPaneHead h, WinUiLibraryPaneLayout lay) => new()
    {
        Key = "lib-head:cover", Width = lay.Cover, Height = lay.Cover, Shrink = 0f, Corners = Radii.CardAll, ClipToBounds = true, Shadow = Elevation.Card,
        Layout = WinUiDiscoveryMotion.SizeReflow,
        Children =
        [
            Controls.Artwork(h.ArtUrl, lay.Cover, lay.Cover, P.CoverRadius, decodePx: P.CoverDecode, keepWhileHidden: true,
                connect: h.Uri.Length > 0 ? Design.MorphKeys.ForUri(h.Uri) : null),
        ],
    };

    static TextEl NameOf(string name, WinUiLibraryPaneLayout lay) => Line(R.Type.PageHero(name) with { Size = lay.NameSize, LineHeight = lay.NameLine }) with
    {
        Color = Tok.TextPrimary, HoverColor = Tok.AccentTextPrimary, BrushTransitionMs = Design.Motion.Faster,
    };

    /// <summary>The four lines, each as tall as its type whether or not its words are known yet: nothing moves when they land.</summary>
    static BoxEl Words(WinUiLibraryPaneHead h, WinUiLibraryPaneLayout lay, ShyStage stage)
    {
        TextEl eyebrow = Line(R.Type.Eyebrow(h.Eyebrow)) with { Color = Tok.TextTertiary };
        TextEl name = NameOf(h.Name, lay);
        TextEl by = Line(BodyStrong(h.By)) with { Color = Tok.TextSecondary };
        return stage.Holds(new BoxEl
        {
            Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Justify = FlexJustify.Center,
            Children =
            [
                stage.Lead("lib-head:eyebrow", eyebrow with { Height = eyebrow.LineHeight }),
                // A name too long for its line says the rest of itself on hover.
                stage.Holds(new BoxEl
                {
                    Key = "lib-head:name", Direction = 1, Height = lay.NameLine, MinWidth = 0f, Layout = Eases(stage),
                    Children = [stage.Title("lib-head:title", name, Controls.TrimTip(name, h.Name, name))],
                }),
                stage.Words("lib-head:under", new BoxEl
                {
                    Direction = 1, MinWidth = 0f,
                    Children =
                    [
                        by with { Height = by.LineHeight },
                        Line(new TextEl(h.Meta) { Size = P.MetaSize, LineHeight = P.MetaLine, Color = Tok.TextTertiary }) with
                        {
                            Height = P.MetaLine, Margin = new Edges4(0f, P.MetaTop, 0f, 0f),
                        },
                    ],
                }),
            ],
        });
    }

    static TextEl Line(TextEl text) => WinUiLibraryRow.Line(text);

    /// <summary>A row of the head whose height steps with the form: it eases, without the clip it wears meanwhile once what it holds stands in the bar.</summary>
    static LayoutTransition Eases(ShyStage stage) => WinUiDiscoveryMotion.HeightReflow with { ReflowUnclipped = stage.Pinned };

    // ══ 2. THE COMMAND ROW ══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The play button, what it plays, the "..." and the way to the page. What it plays is the row's one elastic lane: the verbs keep their
    /// width. Where the column has no room for it there (<see cref="WinUiLibraryPaneLayout.Stacked"/>), it takes the line under the row, the "..." at
    /// its end; the button and the link keep their place. <paramref name="up"/> null: nothing to play (a show with no episodes). <paramref name="end"/>: what the bar
    /// takes of the row.</summary>
    public static Element Commands(WinUiLibraryPaneUp? up, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, bool live, ShyStage stage, WinUiLibraryBarEnd end)
    {
        bool under = lay.Stacked && up is not null;
        var row = new List<Element>(3);
        if (up is not null)
        {
            Element play = live ? WinUiPodcastPlayLeaf.Of("lib-head:play:leaf", v.Pausing, pausing => PlayButton("lib-head:play", up, v, lay, pausing))
                : PlayButton("lib-head:play", up, v, lay, false).Skel(Plate(P.PlayMinW, lay.Target, Radii.ControlAll));
            BoxEl way = BarPlays(up, end) ? stage.Play("lib-head:play:way", play) : stage.Other("lib-head:play:way", play);
            row.Add(stage.At is { } at ? way with { OnRealized = at.At(ShyPiece.Play) } : way);
        }
        row.Add(stage.Holds(new BoxEl
        {
            Key = "lib-head:lane", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = under ? [] : [Next("lib-head:beside", up, v, lay, live, stage)],
        }));
        // The two that do not wait for the episodes (the "..." and the link) stand in the loading state as themselves, and stay put when the rest lands.
        row.Add(Way(Held(Door("lib-head:open", v, lay.Target), live), stage, end));
        return stage.Holds(new BoxEl
        {
            Key = "lib-head:commands", Direction = 1, Shrink = 0f, MinWidth = 0f, Height = lay.CommandsH, Layout = Eases(stage),
            Children =
            [
                stage.Holds(new BoxEl
                {
                    Key = "lib-head:row", Direction = 0, Gap = P.CommandGap, AlignItems = FlexAlign.Center, Shrink = 0f, MinWidth = 0f, Height = lay.CommandH,
                    Padding = new Edges4(0f, P.CommandTop, 0f, 0f), Layout = Eases(stage), Children = row.ToArray(),
                }),
                stage.Holds(new BoxEl
                {
                    Key = "lib-head:line", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, Justify = FlexJustify.Center,
                    Children = under ? [Next("lib-head:below", up, v, lay, live, stage)] : [],
                }),
            ],
        });
    }

    /// <summary>The bar has the play button, or a disc for it. (It has none for the way to buy a book, where the button itself does not come along.)</summary>
    static bool BarPlays(WinUiLibraryPaneUp up, WinUiLibraryBarEnd end) => end == WinUiLibraryBarEnd.Row || !up.Buys;

    /// <summary>The link's way into the bar: beside the play button, or as the bar's own. One box, measured as either, so a crossing never mounts it anew.</summary>
    static BoxEl Way(Element link, ShyStage stage, WinUiLibraryBarEnd end)
    {
        BoxEl way = end == WinUiLibraryBarEnd.Row
            ? stage.Others(new BoxEl { Key = "lib-head:open:way", Direction = 1, Shrink = 0f, MinWidth = 0f, Children = [link] }) : stage.Follow("lib-head:open:way", link);
        return stage.At is not { } at ? way : way with { OnRealized = node => { at.At(ShyPiece.Actions)(node); at.At(ShyPiece.Follow)(node); } };
    }

    /// <summary>What the button plays and the "...": they move between the row and the line under it on the shared cross-fade, and leave as the page scrolls.</summary>
    static Element Next(string key, WinUiLibraryPaneUp? up, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, bool live, ShyStage stage) => stage.Holds(new BoxEl
    {
        Key = key, Direction = 1, MinWidth = 0f,
        Enter = WinUiDiscoveryMotion.SwapFade, Exit = WinUiDiscoveryMotion.SwapFade, Transition = WinUiDiscoveryMotion.SwapFadeMotion,
        Children =
        [
            stage.Beside(key + ":way", new BoxEl
            {
                Direction = 0, Gap = P.CommandGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
                Children =
                [
                    new BoxEl
                    {
                        Key = "lib-head:up", Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f,
                        Children = up is null ? [] : [live ? WinUiPodcastPlayLeaf.Of("lib-head:up:leaf", v.Pausing, pausing => UpWords(up, pausing)) : UpWords(up, false)],
                    },
                    Held(More("lib-head:more", v.Menu, lay), live),
                ],
            }),
        ],
    });

    static Element Held(Element part, bool live) => live ? part : part.SkelHeld(part);

    /// <summary>A control in the loading state: its plate (the derived one keeps a control's glyph and word and drops the plate they stand on).</summary>
    public static BoxEl Plate(float width, float height, CornerRadius4 corners) => new()
    {
        Width = width, Height = height, Shrink = 0f, Corners = corners, Fill = SkeletonStyle.Default.BarColor, HitTestVisible = false,
    };

    /// <summary>The "..." (the head's, a row's): its box eases as the form steps its size.</summary>
    public static Element More(string key, Func<ContextMenuModel?> menu, WinUiLibraryPaneLayout lay) => new BoxEl
    {
        Key = key, Direction = 0, Width = lay.Target, Height = lay.Target, Shrink = 0f, BlocksDragArm = true, Layout = WinUiDiscoveryMotion.SizeReflow,
        Children = [WinUiDetailKit.MoreButton(menu, lay.Target)],
    };

    static Element PlayButton(string key, WinUiLibraryPaneUp up, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, bool pausing)
        => Button.Create(pausing ? Loc.Get(Strings.Podcast.Pages.Pause) : up.Label, v.Play, up.Accent ? ButtonAppearance.Accent : ButtonAppearance.Standard,
            glyph: pausing ? WinUiDetailRules.PauseSolid : up.Buys ? Icons.OpenInNewWindow : up.Again ? Icons.Refresh : WinUiDetailRules.PlaySolid) with
        {
            Key = key, Shrink = 0f, MinHeight = lay.Target, Height = lay.Target, Layout = WinUiDiscoveryMotion.HeightReflow, MinWidth = PlayWidth(up),
        };

    /// <summary>The play button is as wide as the longer of its two words from the start: the press that turns it into Pause moves nothing.</summary>
    static float PlayWidth(WinUiLibraryPaneUp up)
    {
        string pause = Loc.Get(Strings.Podcast.Pages.Pause);
        float word = MathF.Max(Controls.NaturalWidth(up.Label, Body(up.Label)), Controls.NaturalWidth(pause, Body(pause)));
        return float.IsFinite(word) ? MathF.Max(P.PlayMinW, MathF.Ceiling(word) + P.ButtonChrome) : P.PlayMinW;
    }

    /// <summary>"Up next · Salt Roads" ("Now playing" while it plays) over the bar and the time left, or over the date and the length.</summary>
    static Element UpWords(WinUiLibraryPaneUp up, bool pausing)
    {
        string lead = up.LeadOf(pausing);
        TextEl words = Line(lead.Length > 0 ? BodyStrong(up.Title) : Body(up.Title)) with { Color = Tok.TextPrimary };
        // A title too long for the row says the rest of itself on hover, as the name does.
        Element title = new BoxEl { Direction = 1, Shrink = 1f, MinWidth = 0f, Children = [Controls.TrimTip(words, up.Title, words)] };
        Element first = new BoxEl
        {
            Direction = 0, MinWidth = 0f,
            Children = lead.Length > 0 ? [Line(Body(lead + P.Dot)) with { Color = Tok.TextSecondary, Shrink = 0f }, title] : [title],
        };
        if (up.Sub.Length == 0 && up.Progress < 0f) return first;
        Element sub = Line(Caption(up.Sub)) with { Color = up.Progress >= 0f ? Tok.AccentTextPrimary : Tok.TextSecondary, Shrink = 1f };
        return new BoxEl
        {
            Direction = 1, MinWidth = 0f,
            Children =
            [
                first,
                new BoxEl
                {
                    Direction = 0, Gap = P.UpBarGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
                    Children = up.Progress >= 0f ? [Track("lib-head:bar", up.Progress), sub] : [sub],
                },
            ],
        };
    }

    /// <summary>A progress bar: the accent on the ring's track.</summary>
    static Element Track(string key, float progress) => new BoxEl
    {
        Key = key, Direction = 0, Width = P.UpBarW, Height = P.UpBarH, Shrink = 0f, ClipToBounds = true, HitTestVisible = false,
        Corners = CornerRadius4.All(P.UpBarH / 2f), Fill = Tok.StrokeControlStrongDefault with { A = P.TrackAlpha },
        Children =
        [
            new BoxEl { Grow = 1f, Fill = Tok.AccentDefault, TransformOriginX = 0f, Transform = Affine2D.Scale(MathF.Max(0.001f, Math.Clamp(progress, 0f, 1f)), 1f) },
        ],
    };

    /// <summary>"Open show ↗": the library's one way to a subject's page, in the album pane's words and place. <paramref name="word"/> false (a bar with no room for
    /// it): the glyph, which says its word on hover.</summary>
    static Element Door(string key, WinUiLibraryPaneVerbs v, float height, bool word)
        => word ? Door(key, v, height) : Controls.Named(Door(key, v, height) with
        {
            Width = height, Padding = default, Justify = FlexJustify.Center, Layout = WinUiDiscoveryMotion.SizeReflow,
            Children = [Icon(Icons.OpenInNewWindow, P.DoorGlyph, Tok.AccentTextPrimary)],
        }, v.OpenLabel());

    static float DoorWidth(WinUiLibraryPaneVerbs v)
    {
        string word = v.OpenLabel();
        return MathF.Ceiling(Controls.NaturalWidth(word, R.Type.DenseMeta(word))) + P.DoorGap + P.DoorGlyph + 2f * P.DoorPadX;
    }

    /// <inheritdoc cref="Door(string, WinUiLibraryPaneVerbs, float, bool)"/>
    public static BoxEl Door(string key, WinUiLibraryPaneVerbs v, float height) => new()
    {
        Key = key, Direction = 0, Gap = P.DoorGap, AlignItems = FlexAlign.Center, Height = height, Shrink = 0f, Corners = Radii.ControlAll,
        Layout = WinUiDiscoveryMotion.HeightReflow,
        Padding = new Edges4(P.DoorPadX, 0f, P.DoorPadX, 0f),
        Fill = Tok.FillSubtleTransparent, HoverFill = Tok.FillSubtleSecondary, PressedFill = Tok.FillSubtleTertiary, BrushTransitionMs = Design.Motion.Faster,
        Role = AutomationRole.Hyperlink, Focusable = true, Cursor = CursorId.Hand, OnClick = v.Open,
        Children =
        [
            R.Type.DenseMeta(v.OpenLabel()) with { Color = Tok.AccentTextPrimary, HoverColor = Tok.AccentTextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap, Shrink = 0f },
            Icon(Icons.OpenInNewWindow, P.DoorGlyph, Tok.AccentTextPrimary),
        ],
    };

    // ══ 3. A ROW'S DISC ═════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The play button of a row, shown at rest: a ring as far round as the listener is, a check once played (play again while the row is
    /// hovered), the accent and Pause while it plays. An episode that cannot be played has it off.</summary>
    public static Element Disc(string key, PodcastRowState state, float progress, bool playing, bool off, float size, float slop, bool hover, Action play)
    {
        bool ring = state == PodcastRowState.InProgress && !playing, played = state == PodcastRowState.Played && !playing;
        string glyph = playing ? WinUiDetailRules.PauseSolid : played ? hover && !off ? Icons.Refresh : Icons.Check : WinUiDetailRules.PlaySolid;
        string name = Loc.Get(playing ? Strings.Podcast.Pages.Pause : ring ? Strings.Podcast.Pages.Resume : played ? Strings.Podcast.Pages.PlayAgain
            : Strings.Podcast.Pages.Play);
        ColorF ink = off ? Tok.TextDisabled : playing ? Tok.TextOnAccentPrimary : played && !hover ? Tok.TextTertiary : Tok.TextPrimary;
        ColorF fill = playing ? Tok.AccentDefault : ring || played ? Tok.FillSubtleTransparent : off ? Tok.FillControlDisabled : Tok.FillControlDefault;
        var layers = new List<Element>(2);
        if (ring)
            layers.Add(new BoxEl
            {
                Width = size, Height = size, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, HitTestVisible = false,
                // The determinate ring keeps its mount value: a new resting position mounts a new ring.
                Children =
                [
                    ProgressRing.Determinate(progress, size, foreground: Tok.AccentDefault, track: Tok.StrokeControlStrongDefault with { A = P.TrackAlpha }) with
                    {
                        Key = "ring:" + progress.ToString("0.000", CultureInfo.InvariantCulture),
                    },
                ],
            });
        layers.Add(new BoxEl
        {
            Width = size, Height = size, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, HitTestVisible = false,
            Justify = FlexJustify.Center, AlignItems = FlexAlign.Center, Children = [Icon(glyph, P.DiscGlyph, ink)],
        });
        return Controls.Named(new BoxEl
        {
            Key = key, ZStack = true, Width = size, Height = size, Shrink = 0f, Corners = CornerRadius4.All(size / 2f), Layout = WinUiDiscoveryMotion.SizeReflow,
            HitSlop = Edges4.All(slop), BlocksDragArm = true,
            Fill = fill, HoverFill = playing ? Tok.AccentSecondary : Tok.FillControlSecondary,
            PressedFill = playing ? Tok.AccentTertiary : Tok.FillControlTertiary, BrushTransitionMs = Design.Motion.Faster,
            BorderWidth = played ? 1f : 0f, BorderBrush = played ? Tok.ControlElevationBorder : null,
            Role = AutomationRole.Button, Focusable = true, IsEnabled = !off, OnClick = play, Children = layers.ToArray(),
        }, name);
    }

    /// <summary>A played row's disc where there is nothing to press (a fold's): the check on its outline, or the outline alone while not all of it is played.</summary>
    public static Element Mark(string key, bool played, float size) => new BoxEl
    {
        Key = key, Direction = 0, Width = size, Height = size, Shrink = 0f, Corners = CornerRadius4.All(size / 2f), Layout = WinUiDiscoveryMotion.SizeReflow,
        AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder, HitTestVisible = false,
        Children = played ? [Icon(Icons.Check, P.DiscGlyph, Tok.TextTertiary)] : [],
    };

    // ══ 4. THE LIST'S HEAD, AND THE BAR IT GOES INTO ════════════════════════════════════════════════════════════════════════

    /// <summary>A part between the column's two lines: spacers that ease as a crossing moves them (a padding snaps). <paramref name="hang"/>: the part is
    /// a plate that reaches past the lines on both sides. As tall as the part; a list item grows it across its slot.</summary>
    public static BoxEl Guttered(string key, float lead, float trail, Element body, float air = 0f, bool hang = false)
    {
        float reach = hang ? P.Hang : 0f;
        return new BoxEl
        {
            Direction = 0, MinWidth = 0f, Shrink = 0f, AlignItems = FlexAlign.Stretch, Padding = new Edges4(0f, air, 0f, air),
            Children =
            [
                WinUiDiscoveryMotion.AirH(key + ":lead", MathF.Max(0f, lead - reach)),
                new BoxEl { Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, Children = [body] },
                WinUiDiscoveryMotion.AirH(key + ":trail", MathF.Max(0f, trail - reach)),
            ],
        };
    }

    /// <summary>The open head: the plate over the command row.</summary>
    public static BoxEl Open(Element head, Element commands, WinUiLibraryPaneLayout lay, ShyStage stage) => stage.Holds(new BoxEl
    {
        // The form steps the head's height: it eases through real layout, so the rows under it ride it.
        Key = "lib-head:body", Direction = 1, MinWidth = 0f, Layout = Eases(stage),
        Children =
        [
            stage.Holds(new BoxEl
            {
                Direction = 1, MinWidth = 0f, Height = lay.HeadH, Shrink = 0f,
                Children =
                [
                    WinUiDiscoveryMotion.AirV("lib-head:top", lay.Top), head,
                    stage.Holds(new BoxEl { Direction = 1, MinWidth = 0f, Shrink = 0f, Padding = new Edges4(P.Hang, 0f, P.Hang, 0f), Children = [commands] }),
                ],
            }),
        ],
    });

    /// <summary>The scroll knobs of the column's list: its rows end at the foot of the bar. A row stands above that line only once the head stands in the bar (at rest
    /// the head reaches past it), so the cut never needs switching. The list's own edge does not fade: it would take the bar with it.</summary>
    public static ScrollOptions Scroll(string? key, ScrollHandle? handle) => new() { ScrollKey = key, Handle = handle, ItemClipTopInset = P.BarH, EdgeCues = ScrollEdgeCues.None };

    /// <summary>The bar of a head this wide, from plate edge to plate edge: its ends stand on the column's lines.</summary>
    public static ShyBar BarAt(float width) => WinUiShyBar.Geometry(width, P.Hang);

    /// <summary>What of the command row <paramref name="bar"/> has room for (<paramref name="now"/>: the last answer).</summary>
    public static WinUiLibraryBarEnd EndOf(in ShyBar bar, WinUiLibraryPaneUp? up, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, WinUiLibraryBarEnd now)
    {
        float room = bar.Width - bar.TextX - bar.Gap - bar.Inset, link = DoorWidth(v);
        // With nothing to play there is no row to take along: the link stands alone.
        return WinUiLibraryPaneTiers.BarEnd(room, up is null ? float.PositiveInfinity : PlayWidth(up) + bar.Gap + link,
            up is null or { Buys: true } ? link : lay.Disc + bar.Gap + link, now);
    }

    /// <summary>What the bar says under the name: what is next.</summary>
    public static string BarLine(WinUiLibraryPaneUp? up, bool pausing) => up is null ? "" : WinUiLibraryRowWords.Join(up.LeadOf(pausing), up.Title);

    /// <summary>What the head brings to the bar.</summary>
    public static ShyHead Brings(ShyStage stage, WinUiLibraryPaneHead h, WinUiLibraryPaneLayout lay, string line, WinUiLibraryBarEnd end)
        => new(stage.WeighTitle(h.Name, NameOf(h.Name, lay), WinUiShyBar.TitleRun(h.Name), fitted: true), lay.NameLine, line.Length > 0 ? ShyRun.BarOnly : default)
        {
            HasActions = end == WinUiLibraryBarEnd.Row, OwnButtons = end != WinUiLibraryBarEnd.Row,
        };

    /// <summary>The bar: the cover, the name over what is next (<paramref name="line"/>), and at its end what the head brings, or its own. Its disc always says what a
    /// press does, as a hovered row's: that a book is finished, the line says.</summary>
    public static Element Bar(ShyStage stage, WinUiLibraryPaneHead h, WinUiLibraryPaneUp? up, WinUiLibraryPaneVerbs v, WinUiLibraryPaneLayout lay, string line,
        WinUiLibraryBarEnd end)
    {
        Func<Element>? play = up is null || !BarPlays(up, end) ? null : () => WinUiPodcastPlayLeaf.Of("lib-bar:play:leaf", v.Pausing, pausing => end == WinUiLibraryBarEnd.Row
            ? PlayButton("lib-bar:play", up, v, lay, pausing) : Disc("lib-bar:play", up.State, up.Progress, pausing, off: false, lay.Disc, lay.DiscSlop, hover: true, v.Play));
        Func<Element> link = () => Door("lib-bar:open", v, lay.Target, word: end != WinUiLibraryBarEnd.Glyph);
        return WinUiShyBar.Of(stage, WinUiPodcastKit.BarContent(stage.Bar, h.ArtUrl, h.Name, line, () => new BoxEl
        {
            Key = "lib-bar:end", Direction = 0, Gap = stage.Bar.Gap, AlignItems = FlexAlign.Center, Shrink = 0f, Children = play is null ? [link()] : [play(), link()],
        }) with { OwnPlay = play, OwnFollow = link });
    }

    /// <summary>The air under the last row; the next page's ring stands in it while one is on its way.</summary>
    public static Element Foot(bool more) => new BoxEl
    {
        Key = "lib-foot", Direction = 0, Grow = 1f, Basis = 0f, Height = P.FootH, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Children = more ? [ProgressRing.Indeterminate(P.FootRing)] : [],
    };
}
