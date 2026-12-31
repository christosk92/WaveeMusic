// ── Themes/Common/CommonStageTitle.cs — the song's name and its artists on the full-screen player ────────────────────────────
//
// The block's place is reserved at its tallest (`Stage.Layout.Title`), so a long name moves nothing around it: the lines stand on the block's foot, or in
// its middle beside a small picture. As a panel opens or closes the lines glide to their new place; a new song's words follow the old ones' (never two
// strings over each other: `Stage.TrackSwap`).
//
// A right-click opens the song's menu; the artists' line opens the artist's page (it leaves the full screen first).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using Wavee.Theming.Contracts;

using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageTitle
{
    public static Element Block(StageTitleProps p) => Embed.Comp(p, static () => new Title());

    sealed class Title : Component
    {
        static readonly LayoutTransition s_glide = new(TransitionChannels.Position, TransitionDynamics.Tween(S.GlideMs, S.Glide));

        Stage.Box _place;
        bool _centred, _glides;
        EntityRef _song;

        public override Element Render()
        {
            var p = UseProps<StageTitleProps>();
            var st = p.Stage;
            var k = StageLook.Of(st);
            var overlay = UseContext(Overlay.Service);
            var song = st.Shown.Value;
            string name = p.Title();
            var place = k.L.Title;
            bool centred = k.L.TitleCentred;
            // the lines glide for a new place, never for a new song: another name's width moves a centred block, and the words change by their own swap
            if (song != _song) _glides = false;
            else if (place != _place || centred != _centred) _glides = true;
            (_song, _place, _centred) = (song, place, centred);

            var voice = k.Style.Title(name);
            var title = Name(in k, voice, name, place.W, centred, p.Marquee());
            var artists = Embed.Comp(new Artists.Props(st, Stage.HoldArtists(st, p.Artists), p.OpenArtist, centred), static () => new Artists());
            var lines = new BoxEl
            {
                Direction = 1, Gap = S.ArtistGap * k.U, MinWidth = 0f, AlignItems = centred ? FlexAlign.Center : FlexAlign.Stretch,
                Children = k.Style.ArtistAbove ? [artists, title] : [title, artists],
            }.WithContextMenu(overlay, () => Menu(p), new ContextMenuOptions { OnClosed = _ => st.MenuOpen(false) });
            // the padding is the place: the lines' own box is measured in the stage itself, so its glide covers the whole way
            return Stage.Layer with
            {
                Children =
                [
                    new BoxEl
                    {
                        AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, Direction = 1, HitTestPassThrough = true,
                        Padding = new Edges4(place.X, place.Y, MathF.Max(0f, k.L.W - place.Right), MathF.Max(0f, k.L.H - place.Bottom)),
                        Justify = k.L.TitleStands == Stage.TitleStand.Foot ? FlexJustify.End : FlexJustify.Center, AlignItems = centred ? FlexAlign.Center : FlexAlign.Start,
                        Children =
                        [
                            new BoxEl
                            {
                                Key = "title:lines", Direction = 1, MinWidth = 0f, MaxWidth = k.Style.TitleBleeds ? float.NaN : place.W, Shrink = 0f, Layout = _glides ? s_glide : null,
                                Children = [Stage.TrackSwap(Stage.SwapKey(song), lines)],
                            },
                        ],
                    },
                ],
            };
        }

        static ContextMenuModel? Menu(StageTitleProps p)
        {
            var menu = p.NowPlayingMenu();
            if (menu is { } model && ContextMenu.HasAnyEnabled(model)) p.Stage.MenuOpen(true);
            return menu;
        }
    }

    /// <summary>The song's name: two lines at most and then an ellipsis, or one line that runs off the screen in a theme that sets it that way. With the
    /// marquee setting a name longer than its two lines hold scrolls on one.</summary>
    static Element Name(in StageLook k, StageText voice, string name, float width, bool centred, bool marquee)
    {
        float size = voice.Size.At(k.U);
        if (k.Style.TitleBleeds)
            return voice.Set(name, k.U, k.C.Ink) with { Wrap = TextWrap.NoWrap, MaxLines = 1, Margin = new Edges4(voice.Tracking * 0.001f * size, 0f, 0f, 0f) };
        if (marquee && name.Length * S.GlyphShare * size > S.TitleLines * width)
        {
            var face = voice.Set(name, k.U, k.C.Ink);
            return new BoxEl
            {
                Direction = 0, Width = width, MinWidth = 0f,
                Children = [Marquee.Of(name, new Marquee.Style
                {
                    FontSize = size, LineHeight = size * voice.Leading, Weight = voice.Weight, FontFamily = face.FontFamily, CharSpacing = voice.Tracking, Foreground = k.C.Ink,
                    Speed = S.MarqueeEms * size, FadeBand = S.MarqueeFade,
                })],
            };
        }
        return voice.Set(name, k.U, k.C.Ink) with
        {
            Wrap = TextWrap.Wrap, MaxLines = S.TitleLines, Trim = TextTrim.CharacterEllipsis, TextAlign = centred ? TextAlign.Center : TextAlign.Start, MinWidth = 0f, MaxWidth = width,
        };
    }

    /// <summary>Every billed artist, on one line; and for a song without words, that it has none (the panel's word stays chosen for the next song).</summary>
    sealed class Artists : Component
    {
        public sealed record Props(Stage.StageCtx Stage, Func<StageArtistsFacts> Facts, Action<Action<string>?> Open, bool Centred);

        public override Element Render()
        {
            var p = UseProps<Props>();
            var st = p.Stage;
            var k = StageLook.Of(st);
            var begin = UseContext(SharedTransition.Begin);
            var facts = p.Facts();
            var voice = k.Style.Artist;
            var c = k.C;
            // on a photograph no accent is sure to read: the line is the ink there
            bool accent = k.Style.ArtistAbove && !Stage.PictureRules.DarkensStage(st.PictureNow.Value, st.Pane.Value, st.Kind.Value);
            ColorF rest = accent ? c.Accent : k.Style.ArtistAbove ? c.Ink : c.Soft, over = accent ? c.Ink : c.Accent;
            bool wordless = st.Words.Value == Stage.LyricState.None && !st.PicturesOpen.Value
                && (st.PictureNow.Value == Stage.PictureKind.Video ? st.VideoPanelPicked.Value : st.PanelPicked.Value) == Stage.PaneKind.Lyrics;
            float em = voice.Size.At(k.U);
            if (facts.Line.Length == 0) return new BoxEl { Height = voice.LineAt(k.U), HitTestVisible = false };
            var link = new BoxEl
            {
                Direction = 0, Shrink = 1f, MinWidth = 0f, Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Role = facts.Enabled ? AutomationRole.Hyperlink : AutomationRole.Text, Focusable = facts.Enabled, AllowFocusOnInteraction = false,
                Cursor = facts.Enabled ? CursorId.Hand : null, OnClick = facts.Enabled ? () => p.Open(begin) : null,
                Children = [voice.One(facts.Line, k.U, rest) with { HoverColor = facts.Enabled ? over : rest, BrushTransitionMs = S.AnswerMs }],
            };
            return new BoxEl
            {
                Direction = 0, MinWidth = 0f, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = p.Centred ? FlexJustify.Center : FlexJustify.Start, Gap = S.NoteGap * em, HitTestPassThrough = true,
                Children = wordless ? [link, voice.One(Loc.Get(Strings.Stage.Panel.NoLyrics), k.U, c.Dim, S.NoteSize) with { Shrink = 0f }] : [link],
            };
        }
    }
}
