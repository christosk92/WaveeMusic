// ── Themes/Common/CommonStageArtist.cs — the artist of the song, beside the full-screen player's picture ───────────────────────
//
// Who sings, and what is known of the song: the name, how many listen, a tour, the biography, Follow and the way to the artist's page; the artist's popular
// songs; the song's own facts and the people who made it; photos; where the listeners are; who else their fans hear.
//
// Each part reads its own tables (`StageArtistPaneProps`), so what arrives late draws that part alone, and a part with nothing to say takes no room: the air
// over a part belongs to it.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using Q = Wavee.Themes.Common.CommonStageQueue;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageArtist
{
    public static Element Template(StageArtistPaneProps props, in ViewContext ctx) => Embed.Comp(props, static () => new Panel());

    /// <summary>What every part stands on: the panel, whom it is about, its width, the unit of its type and of its rows, and how far the rows' plates reach past
    /// the text.</summary>
    sealed record Part(StageArtistPaneProps Pane, int Artist, int Track, float W, float U, float RowU, float Bleed);

    sealed class Panel : Component
    {
        Stage.Layout _l;

        public override Element Render()
        {
            var pane = UseProps<StageArtistPaneProps>();
            var st = pane.Stage;
            var l = CommonStagePanel.Standing(st, ref _l);
            var target = pane.Target();   // first: a change of account points the reads below at other tables
            int artist = target.Artist, track = target.Track;
            UseEffect(() => pane.Demand(artist, track), DepKey.From(artist, track, (int)target.Epoch, 0));
            float bleed = CommonStagePanel.Bleed(in l), u = l.TextU;
            if (!target.Valid)
                return new BoxEl { Padding = new Edges4(bleed, 0f, bleed, 0f), Children = [StageStyle.Active.Heading.One(pane.Unlisted(), u, st.Colours.Value.Ink)] };

            var part = new Part(pane, artist, track, l.Panel.W, u, l.ListU, bleed);
            return new ScrollEl
            {
                Grow = 1f, MinHeight = 0f, AutoEdgeFade = true, ScrollKey = "stageartist", Margin = new Edges4(0f, 0f, -S.BarLane, 0f),
                Content = new BoxEl
                {
                    Direction = 1, Padding = new Edges4(bleed, 0f, bleed + S.BarLane, MathF.Round(S.SectionTop * u)),
                    Children =
                    [
                        Embed.Comp(part, static () => new Name()) with { Key = "artist:name" },
                        Embed.Comp(part, static () => new About()) with { Key = "artist:about" },
                        Embed.Comp(part, static () => new Actions()) with { Key = "artist:actions" },
                        Embed.Comp(part, static () => new Popular()) with { Key = "artist:popular" },
                        Embed.Comp(part, static () => new Song()) with { Key = "artist:song" },
                        Embed.Comp(part, static () => new Photos()) with { Key = "artist:photos" },
                        Embed.Comp(part, static () => new Cities()) with { Key = "artist:cities" },
                        Embed.Comp(part, static () => new Fans()) with { Key = "artist:fans" },
                    ],
                },
            };
        }
    }

    static BoxEl Nothing() => new() { HitTestVisible = false };

    /// <summary>A part under its heading.</summary>
    static Element Section(Part p, in PlayerColours c, string title, params Element[] body) => new BoxEl
    {
        Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, MathF.Round(S.SectionTop * p.U), 0f, 0f),
        Children = [StageStyle.Active.Heading.One(title, p.U, c.Ink) with { Margin = new Edges4(0f, 0f, 0f, MathF.Round(S.HeadingGap * p.U)) }, .. body],
    };

    /// <summary>A row's plate reaches past the text on both sides.</summary>
    static BoxEl Plate(Part p, StageStyle style, in PlayerColours c, Action? click) => new()
    {
        Direction = 0, AlignItems = FlexAlign.Center, Gap = MathF.Round(S.RowGap * p.RowU), Margin = new Edges4(-p.Bleed, 0f, -p.Bleed, 0f), Padding = new Edges4(p.Bleed, 0f, p.Bleed, 0f),
        Corners = CornerRadius4.All(style.RowCorner), Fill = ColorF.Transparent, HoverFill = click is null ? ColorF.Transparent : c.Wash, PressedFill = click is null ? ColorF.Transparent : c.Press,
        BrushTransitionMs = S.AnswerMs, Role = click is null ? AutomationRole.Text : AutomationRole.Button, Focusable = click is not null, AllowFocusOnInteraction = false,
        Cursor = click is null ? null : CursorId.Hand, OnClick = click,
    };

    /// <summary>The mark of a verified artist: a tick on a disc in the accent.</summary>
    static BoxEl Badge(float side, in PlayerColours c) => new()
    {
        Width = side, Height = side, Shrink = 0f, Corners = Radii.Circle(side), Fill = c.Accent, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Children = [P.GlyphOf(Icons.Accept, MathF.Round(S.BadgeGlyph * side), c.OnAccent)],
    };

    /// <summary>The name, how many listen, and a tour that is on.</summary>
    sealed class Name : Component
    {
        public override Element Render()
        {
            var p = UseProps<Part>();
            var c = p.Pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            if (p.Pane.Header(p.Artist) is not { } f) return Nothing();
            var lines = new List<Element>(3);
            var name = style.Name.Set(f.Name, p.U, c.Ink) with { Wrap = TextWrap.Wrap, MaxLines = S.NameLines, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f };
            lines.Add(!f.Verified ? name : new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = MathF.Round(S.SignGap * p.U), MinWidth = 0f,
                Children = [name, Controls.Named(Badge(MathF.Round(S.BadgeSize * style.Name.Size.At(p.U)), in c), Loc.Get(Strings.Artist.Verified))],
            });
            if (f.Meta.Length > 0) lines.Add(style.Text.One(f.Meta, p.U, c.Soft) with { Margin = new Edges4(0f, MathF.Round(S.TextGap * p.U), 0f, 0f) });
            if (f.TourHeadline is { } tour)
                lines.Add(new BoxEl
                {
                    Direction = 0, Gap = MathF.Round(S.SignGap * p.U), MinWidth = 0f, Margin = new Edges4(0f, MathF.Round(S.TextGap * p.U), 0f, 0f),
                    Children = f.TourEyebrow.Length > 0
                        ? [style.Text.One(f.TourEyebrow, p.U, c.Accent) with { Shrink = 0f }, style.Text.One(tour, p.U, c.Soft)]
                        : [style.Text.One(tour, p.U, c.Soft)],
                });
            return new BoxEl { Direction = 1, MinWidth = 0f, Children = lines.ToArray() };
        }
    }

    /// <summary>The biography: its first lines, and the whole of it on a press. Open belongs to the artist it was opened for.</summary>
    sealed class About : Component
    {
        readonly Signal<int> _openFor = new(0);
        readonly Action _toggle;
        readonly Action<string> _link;
        Action<string>? _begin;
        Part? _p;

        public About()
        {
            _toggle = () => { if (_p is { } p) _openFor.Value = _openFor.Peek() == p.Artist ? 0 : p.Artist; };
            _link = key => _p?.Pane.OpenLink(_begin, key);
        }

        public override Element Render()
        {
            _begin = UseContext(SharedTransition.Begin);
            var p = _p = UseProps<Part>();
            var c = p.Pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            if (p.Pane.About(p.Artist) is not { Bio.Length: > 0 } facts) return Nothing();
            float size = style.Text.Size.At(p.U), width = MathF.Min(p.W, MathF.Round(S.TextMeasure * size));
            bool cut = Stage.ArtistRules.BioClamps(facts.BioChars, width, size, Stage.ArtistRules.BioLines), open = _openFor.Value == p.Artist;
            Element text = Controls.RichText(facts.Bio, size, c.Soft, c.Accent, width, cut && !open ? Stage.ArtistRules.BioLines : 0, _link);
            if (text.Is(out SpanTextEl spans)) text = spans with { LineHeight = MathF.Round(size * S.TextLeading) };
            return new BoxEl
            {
                Direction = 1, MinWidth = 0f, Padding = new Edges4(0f, MathF.Round(S.TextGap * p.U), 0f, 0f),
                Children = !cut ? [text] :
                [
                    text,
                    new BoxEl
                    {
                        AlignSelf = FlexAlign.Start, MinHeight = S.Reach, Justify = FlexJustify.Center, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = _toggle,
                        Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                        Children = [style.Text.One(Loc.Get(open ? Strings.Stage.Artist.ShowLess : Strings.Stage.Artist.ReadMore), p.U, c.Ink) with { Weight = 600, HoverColor = c.Accent }],
                    },
                ],
            };
        }
    }

    /// <summary>Follow, and the artist's page.</summary>
    sealed class Actions : Component
    {
        readonly Action _go;
        readonly Func<ToggleButton.Style, ToggleButton.Style> _look;
        Action<string>? _begin;
        Part? _p;

        public Actions()
        {
            _go = () => _p?.Pane.GoToArtist(_begin, _p.Artist);
            _look = Look;
        }

        /// <summary>Follow in the song's colours; asked by the button's own render, so it follows them.</summary>
        ToggleButton.Style Look(ToggleButton.Style style)
        {
            if (_p is not { } p) return style;
            var st = p.Pane.Stage;
            var c = st.Colours.Value;
            float u = st.Layout.Value.TextU, size = S.ActionText.At(u), height = S.ActionH.At(u);
            return style with
            {
                CornerRadius = StageStyle.Active.ButtonCorner(height), MinHeight = height, FontSize = size, Padding = new Edges4(MathF.Round(S.ActionPad * size), 0f, MathF.Round(S.ActionPad * size), 0f), BorderWidth = 0f,
                OnBackground = c.Wash, OnHover = c.Press, OnPressed = c.Press, OnForeground = c.Accent, OnPressedForeground = c.Accent,
                OffBackground = c.Wash, OffHover = c.Press, OffPressed = c.Press, OffForeground = c.Ink, OffPressedForeground = c.Ink,
            };
        }

        public override Element Render()
        {
            _begin = UseContext(SharedTransition.Begin);
            var p = _p = UseProps<Part>();
            var c = p.Pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            if (p.Pane.Header(p.Artist) is not { } f) return Nothing();
            string uri = f.Uri, name = f.Name;
            float size = S.ActionText.At(p.U), height = S.ActionH.At(p.U);
            var buttons = new List<Element>(2);
            if (uri.Length > 0)
                buttons.Add(Embed.Comp(() => new Controls.FollowToggle { Uri = uri, Name = name, Restyle = _look }) with { Key = "stage-follow:" + uri });
            buttons.Add(new BoxEl
            {
                Key = "artist:go", Height = height, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Padding = new Edges4(MathF.Round(S.ActionPad * size), 0f, MathF.Round(S.ActionPad * size), 0f),
                Corners = CornerRadius4.All(style.ButtonCorner(height)), Fill = ColorF.Transparent, HoverFill = c.Wash, PressedFill = c.Press, BrushTransitionMs = S.AnswerMs,
                Role = AutomationRole.Hyperlink, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = _go,
                Children = [style.Text.One(Loc.Get(Strings.Stage.GoToArtist), p.U, c.Ink) with { Size = size, Weight = 600 }],
            });
            return new BoxEl
            {
                Direction = 0, Wrap = true, Gap = MathF.Round(S.SignGap * p.U), AlignItems = FlexAlign.Center, Padding = new Edges4(0f, MathF.Round(S.ActionTop * p.U), 0f, 0f), Children = buttons.ToArray(),
            };
        }
    }

    /// <summary>The artist's most played songs. The one that plays is marked; a press plays the list from there.</summary>
    sealed class Popular : Component
    {
        public override Element Render()
        {
            var p = UseProps<Part>();
            var c = p.Pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            var f = p.Pane.Popular(p.Artist);
            var pane = p.Pane;
            int artist = p.Artist;
            UseEffect(() => pane.EnsurePopular(artist), DepKey.From(artist, (int)f.Version, (int)f.Epoch, 0));
            if (f.Rows.Count == 0) return Nothing();
            float cover = MathF.Round(S.RowCover.At(p.RowU)), height = cover + 2f * MathF.Round(S.RowPad * p.RowU);
            var rows = new Element[f.Rows.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = f.Rows[i];
                var parts = new List<Element>(4);
                if (f.ShowArt) parts.Add(Controls.Artwork(row.ImageUrl, cover, cover, S.RowCoverCorner * style.PictureCorner));
                parts.Add(Q.Names(style, p.RowU, in c, row.Title, row.Plays, row.Explicit, film: false, row.Now ? c.Accent : c.Ink));
                if (row.Playing) parts.Add(P.GlyphOf(Icons.Volume, style.RowMeta.Size.At(p.RowU), c.Accent) with { Shrink = 0f });
                parts.Add(Q.Time(style, p.RowU, in c, row.Duration) with { Shrink = 0f });
                rows[i] = Plate(p, style, in c, row.Click) with { Key = "popular:" + i, Height = height, Children = parts.ToArray() };
            }
            return Section(p, in c, Loc.Get(Strings.Stage.Artist.Popular), rows);
        }
    }

    /// <summary>The song itself: when it came out, how it moves, how it is streamed; and who made it, each with a page where Spotify has one.</summary>
    sealed class Song : Component
    {
        public override Element Render()
        {
            var begin = UseContext(SharedTransition.Begin);
            var p = UseProps<Part>();
            var pane = p.Pane;
            var c = pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            var facts = pane.Facts();
            var people = pane.Song(p.Track);
            var body = new List<Element>(2);
            if (facts.Count > 0)
            {
                var words = new Element[facts.Count];
                for (int i = 0; i < words.Length; i++) words[i] = style.Text.Set(facts[i], p.U, c.Soft) with { Wrap = TextWrap.NoWrap };
                body.Add(new BoxEl { Key = "song:facts", Direction = 0, Wrap = true, Gap = MathF.Round(S.FactGap * style.Text.Size.At(p.U)), Children = words });
            }
            if (people is { Count: > 0 })
            {
                var rows = new Element[people.Count];
                for (int i = 0; i < rows.Length; i++)
                {
                    var person = people[i];
                    int slot = person.ArtistSlot;
                    rows[i] = Plate(p, style, in c, slot > 0 ? () => pane.GoToArtist(begin, slot) : null) with
                    {
                        Key = "credit:" + i, MinHeight = MathF.Max(S.Reach, MathF.Round(S.CreditRow * p.RowU)), Justify = FlexJustify.SpaceBetween,
                        Children =
                        [
                            style.RowTitle.One(person.Name, p.RowU, c.Ink) with { Size = style.Text.Size.At(p.U) },
                            style.RowMeta.One(Strings.Stage.Artist.Roles(person.Roles), p.RowU, c.Soft) with { TextAlign = TextAlign.End },
                        ],
                    };
                }
                body.Add(new BoxEl { Key = "song:people", Direction = 1, MinWidth = 0f, Margin = new Edges4(0f, facts.Count > 0 ? MathF.Round(S.TextGap * p.U) : 0f, 0f, 0f), Children = rows });
            }
            return body.Count == 0 ? Nothing() : Section(p, in c, Loc.Get(Strings.Stage.Artist.ThisSong), body.ToArray());
        }
    }

    sealed class Photos : Component
    {
        public override Element Render()
        {
            var p = UseProps<Part>();
            var style = StageStyle.Active;
            if (p.Pane.About(p.Artist) is not { GalleryUrls.Count: > 0 } facts) return Nothing();
            int n = facts.GalleryUrls.Count;
            float gap = MathF.Round(S.TileGap * p.U), side = Stage.ArtistRules.TileW(p.W, gap, Math.Max(n, S.PhotosLeast));
            var photos = new Element[n];
            for (int i = 0; i < n; i++) photos[i] = new BoxEl { Key = "photo:" + i, Shrink = 0f, HitTestVisible = false, Children = [Controls.Artwork(facts.GalleryUrls[i], side, side, S.TileCorner * style.PictureCorner)] };
            return new BoxEl { Direction = 0, Gap = gap, Padding = new Edges4(0f, MathF.Round(S.SectionTop * p.U), 0f, 0f), Children = photos };
        }
    }

    /// <summary>The cities with the most listeners, each on a line as long as its share of the first.</summary>
    sealed class Cities : Component
    {
        public override Element Render()
        {
            var p = UseProps<Part>();
            var c = p.Pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            if (p.Pane.Cities(p.Artist) is not { Count: > 0 } cities) return Nothing();
            var rows = new Element[cities.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                float share = MathF.Max(S.ShareLeast, cities[i].Fraction);
                var bar = new BoxEl { Height = S.ShareBar, Basis = 0f, Corners = CornerRadius4.All(style.RowCorner > 0f ? S.ShareBar / 2f : 0f) };
                rows[i] = new BoxEl
                {
                    Key = "city:" + i, Direction = 1, Gap = MathF.Round(S.TextGap * p.U), MinWidth = 0f, Margin = new Edges4(0f, i == 0 ? 0f : MathF.Round(S.HeadingGap * p.U), 0f, 0f),
                    Children =
                    [
                        new BoxEl
                        {
                            Direction = 0, Justify = FlexJustify.SpaceBetween, Gap = S.TailGap, MinWidth = 0f,
                            Children = [style.Text.One(cities[i].City, p.U, c.Ink), style.Text.One(cities[i].Listeners, p.U, c.Soft) with { Shrink = 0f }],
                        },
                        new BoxEl { Direction = 0, Corners = bar.Corners, ClipToBounds = true, Fill = c.Wash, Children = [bar with { Grow = share, Fill = c.Accent }, bar with { Grow = MathF.Max(0f, 1f - share) }] },
                    ],
                };
            }
            return Section(p, in c, Loc.Get(Strings.Stage.Artist.TopCities), rows);
        }
    }

    /// <summary>Other artists their fans hear, as many as stand side by side.</summary>
    sealed class Fans : Component
    {
        public override Element Render()
        {
            var begin = UseContext(SharedTransition.Begin);
            var p = UseProps<Part>();
            var pane = p.Pane;
            var c = pane.Stage.Colours.Value;
            var style = StageStyle.Active;
            var f = pane.Fans(p.Artist);
            int artist = p.Artist;
            UseEffect(() => pane.EnsureRelated(artist), DepKey.From(artist, (int)f.Version, (int)f.Epoch, 0));
            float side = MathF.Round(S.FanSide.At(p.U)), gap = MathF.Round(S.TileGap * p.U);
            int n = Math.Min(Stage.ArtistRules.FitCount(p.W, side, gap, f.Total, Stage.ArtistRules.FansMax), f.Fans.Count);
            if (n == 0) return Nothing();
            var fans = new Element[n];
            for (int i = 0; i < n; i++)
            {
                var fan = f.Fans[i];
                int slot = fan.Slot;
                fans[i] = new BoxEl
                {
                    Key = "fan:" + slot, Direction = 1, Width = side, Shrink = 0f, Gap = MathF.Round(S.TextGap * p.U), Role = AutomationRole.Hyperlink, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand,
                    Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent, OnClick = () => pane.GoToArtist(begin, slot),
                    Children =
                    [
                        Controls.Artwork(fan.ImageUrl, side, side, style.RowCorner > 0f ? side / 2f : 0f),
                        style.Label.One(fan.Name, p.U, c.Soft) with { HoverColor = c.Ink, TextAlign = style.RowCorner > 0f ? TextAlign.Center : TextAlign.Start },
                    ],
                };
            }
            return Section(p, in c, Loc.Get(Strings.Stage.Artist.FansAlsoLike), new BoxEl { Direction = 0, Gap = gap, MinWidth = 0f, Children = fans });
        }
    }
}
