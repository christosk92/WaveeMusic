// ── Themes/WinUi/Structure/Views/Artist/WinUiArtistHero.cs — WinUI's artist hero card (themes plan 6.2; P6 W6a) ───────────────────────────────────────
//
// Board W-Artist (and -Compact / -Small / -Huge / -Huge4K): a r8 CARD inside the page's inset, 200 / 220 / 260 / 420 tall (the tier record, `WinUiArtistRules`), not a
// full-bleed banner. The photograph has a veil, a stable title line and a separate row for Play, Follow, Shuffle, Artist radio and the menu.
// At Compact the actions stand under the card.
//
// These are the hero's PARTS. The live page's head (`WinUiArtistHead`) pins them and takes them into its bar: the photograph is therefore a clipped layer of its own that
// goes up with the page, and the words and the buttons stand over it, unclipped, each in a box that travels (`ShyStage`). The derived shimmer builds the same card (the
// skeleton deriver cannot run a view slot): a null `play` is the skeleton arm, whose text runs are bars at their line boxes and whose actions are shapes.

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's artist hero card.</summary>
internal static class WinUiArtistHero
{
    static readonly Action s_noop = static () => { };

    /// <summary>The hero's verbs (all null on the skeleton arm).</summary>
    internal readonly record struct Acts(Action? Play, Action? Shuffle, Action? Radio, Func<ContextMenuModel?>? Menu);

    /// <summary>The card for a <paramref name="cardW"/>-wide band in window tier <paramref name="tier"/>: the photograph (flat neutral without one), the veil, the copy
    /// and, at every tier but Compact, the actions inside it. At Compact the actions are <see cref="CompactActionsSlot"/>, the page's row under the card.
    /// <paramref name="latch"/>: whether the card has been drawn once (<see cref="WinUiArtistLatch.HeroLive"/>); null on the skeleton arm.</summary>
    public static Element Card(in Artist.HeroText text, string uri, string? photoUrl, float cardW, WidthTier tier, in Acts acts, ShyStage stage, WinUiArtistLatch? latch)
    {
        var form = WinUiArtistRules.HeroOf(tier);
        float height = form.Height;
        bool compact = tier == WidthTier.Compact;
        bool shimmer = acts.Play is null;
        float w = MathF.Max(1f, cardW);

        float actionsHeight = compact ? 0f : WinUiDetailRules.Target + WinUiArtistRules.ActionsTop;
        Element media = shimmer
            ? new BoxEl { Width = w, Height = height, Corners = CornerRadius4.All(WinUiArtistRules.HeroRadius) }
            : photoUrl is { Length: > 0 } source
                ? Embed.Comp(new PhotoProps(source, text, form, w, actionsHeight, stage.Travel?.Drift(WinUiDetailRules.InsetTopOf(tier))), static () => new PhotoHost()) with { Key = "heroart:" + uri }
                : Veil(form);
        var bottom = new List<Element>(2) { Copy(in text, form, shimmer, stage) };
        if (!compact)
            bottom.Add(stage.Holds(new BoxEl
            {
                Key = "artist-hero-actions:card", Shrink = 0f, AlignSelf = FlexAlign.Start, Margin = new Edges4(0f, WinUiArtistRules.ActionsTop, 0f, 0f),
                Layout = Unclipped(latch is { HeroLive: true } ? WinUiArtistMotion.CardActions : WinUiArtistMotion.CardActionsLanding, stage.Pinned),
                Children = [Actions(text.Name, uri, acts, WinUiDetailRules.Target, words: tier >= WidthTier.Huge, plated: true, stage)],
            }));
        BoxEl photo = new()
        {
            Key = "artist-hero", Height = height, ZStack = true, ClipToBounds = true, Animate = WinUiArtistMotion.HeroHeight, OnRealized = latch?.MarkHeroLive,
            Corners = CornerRadius4.All(WinUiArtistRules.HeroRadius), Fill = Prop.Of(static () => Tok.FillCardDefault),
            Children = [media],
        };
        Element overlay = stage.Holds(new BoxEl
        {
            Key = "artist-hero:words", Direction = 1, Justify = FlexJustify.End, Padding = new Edges4(form.InsetX, 0f, form.InsetX, form.Bottom), Children = bottom.ToArray(),
        });
        return stage.Holds(new BoxEl { Key = "artist-hero:stage", ZStack = true, MinWidth = 0f, Children = [stage.Photo("artist-hero:photo", photo), overlay] });
    }

    /// <summary><paramref name="ease"/>, without the clip a row wears while its height eases once what it holds stands in the bar.</summary>
    static LayoutTransition Unclipped(LayoutTransition ease, bool pinned) => pinned ? ease with { ReflowUnclipped = true } : ease;

    static Element Veil(WinUiArtistHeroForm form) => new BoxEl
    {
        Height = form.Veil, AlignSelf = FlexAlign.End, HitTestVisible = false, Layout = WinUiArtistMotion.HeroHeight,
        Gradient = GradientDown(new GradientStop(0f, WinUiArtistRules.VeilClear), new GradientStop(1f, WinUiArtistRules.VeilEdge)),
    };

    /// <summary><paramref name="Drift"/>: how the picture falls behind its frame as the page scrolls.</summary>
    sealed record PhotoProps(string Url, Artist.HeroText Text, WinUiArtistHeroForm Form, float Width, float ActionsHeight, ScrollEffect? Drift);

    // The bitmap and tone analysis run independently. Keep the chosen crop when the bitmap lands so late face analysis cannot move it.
    sealed class PhotoHost : Component
    {
        string? _url;
        bool _latched;
        PhotoSubject? _subject;

        public override Element Render()
        {
            var p = UseProps<PhotoProps>();
            if (_url != p.Url)
            {
                _url = p.Url;
                _latched = false;
                _subject = null;
            }
            var image = UseImage(p.Url, WinUiArtistRules.PhotoDecode);
            if (!_latched)
            {
                _subject = Palette.Subject(p.Url);
                _latched = image.State is ImageState.Ready or ImageState.Failed;
            }
            var form = p.Form;
            var crop = _subject is { Faces: true } faces
                ? new MediaScrim.Crop(faces.X, faces.Y, WinUiArtistRules.PhotoFacesAtX,
                    CopyTop(p.Text, form, p.ActionsHeight) * WinUiArtistRules.PhotoFacesAboveCopy / form.Height)
                : default;
            crop = crop.OrCentred;
            // The backdrop is the photograph cover-fitted to the whole card, blurred: the boost reads the copy's lines against this crop. The sharp photograph
            // keeps the card's right end at the width that shows at least PhotoMinShown of its height, and feathers its left edge into the backdrop. Its width
            // and feather are continuous in the card's width: where the cover crop already shows enough, it spans the card and the feather is zero.
            float sharpW = SharpWidth(p, image);
            float feather = MathF.Max(0f, MathF.Min(WinUiArtistRules.PhotoFeather * sharpW, p.Width - sharpW));
            Element backdrop = Image(p.Url, ImageFit.Cover, decodePx: WinUiArtistRules.PhotoDecode, placeholder: ColorF.Transparent) with
            {
                AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch,
                FocusX = crop.FocusX, FocusY = crop.FocusY, FocusFrameX = crop.FrameX, FocusFrameY = crop.FrameY,
                BakedBlur = new BakedBlurSpec(WinUiArtistRules.PhotoBackdropSigma, WinUiArtistRules.PhotoBackdropScale),
            };
            Element photo = Image(p.Url, ImageFit.Cover, decodePx: WinUiArtistRules.PhotoDecode, placeholder: ColorF.Transparent) with
            {
                Width = sharpW, AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.End,
                FocusX = crop.FocusX, FocusY = crop.FocusY, FocusFrameX = crop.FrameX, FocusFrameY = crop.FrameY,
                Mask = feather > 0f ? new ImageMaskSpec(EdgeMask.Left, feather, 0f, 0f, 0f) : null,
            };
            // The veil and the boost are the frame's: they stay under the words while the picture drifts.
            BoxEl picture = ZStack(backdrop, photo) with { Key = "artist-hero:picture" };
            return ZStack(p.Drift is { } drift ? picture.OnScroll(drift) : picture, Veil(form), Controls.ScrimBoost(BoostOf(p.Text, p.Url, form, p.Width, p.ActionsHeight, crop)))
                with { HitTestVisible = false };
        }

        /// <summary>The sharp photograph's width: the card's, or narrower where a cover fit to the card would show less than
        /// <see cref="WinUiArtistRules.PhotoMinShown"/> of the photograph's height. The card's until the bitmap lands (its size is unknown).</summary>
        float SharpWidth(PhotoProps p, ImageBinding image)
        {
            float w = MathF.Max(1f, p.Width);
            if (!image.IsReady || Context.Images is not { } images) return w;
            var (iw, ih) = images.SizeOf(image.Handle);
            if (iw <= 0 || ih <= 0) return w;
            return MathF.Min(w, p.Form.Height * iw / ih / WinUiArtistRules.PhotoMinShown);
        }
    }

    /// <summary>The boost's reading of this card: the copy's line bands from the card's foot up (the meta, the name in its natural line box, the Verified
    /// line), the 62 % veil as the floor, the ceiling.</summary>
    static Controls.ScrimBoostProps BoostOf(in Artist.HeroText text, string photoUrl, WinUiArtistHeroForm form, float w, float actionsHeight, MediaScrim.Crop crop)
    {
        float height = form.Height;
        float left = form.InsetX, right = form.InsetX + MathF.Min(WinUiArtistTiers.CopyMax, MathF.Max(1f, w - 2f * form.InsetX));
        float metaTop = height - form.Bottom - form.MetaLine - actionsHeight;
        float nameBox = NameBox(form);
        float nameTop = metaTop - WinUiArtistRules.CopyGap - nameBox;
        float verifiedTop = nameTop - WinUiArtistRules.CopyGap - WinUiArtistRules.VerifiedLine;
        var bands = new List<MediaScrim.Band>(3)
        {
            MediaScrim.Band.Line(left, right, metaTop, form.MetaLine, form.MetaSize),
            MediaScrim.Band.Line(left, right, nameTop, nameBox, form.NameSize, 600),
        };
        if (text.Verified) bands.Add(MediaScrim.Band.Line(left, right, verifiedTop, WinUiArtistRules.VerifiedLine, WinUiArtistRules.VerifiedSize));
        var floor = new MediaScrim.Floor(height - form.Veil, form.Veil, WinUiArtistRules.VeilEdge.A);
        return new Controls.ScrimBoostProps(photoUrl, w, height, bands.ToArray(), floor, WinUiArtistRules.BoostCeiling, text.Verified ? verifiedTop : nameTop, crop);
    }

    /// <summary>Where the card's copy starts (its Verified line, else the name), from the card's top: the band above it is the photograph's.</summary>
    static float CopyTop(in Artist.HeroText text, WinUiArtistHeroForm form, float actionsHeight)
    {
        float metaTop = form.Height - form.Bottom - form.MetaLine - actionsHeight;
        float nameTop = metaTop - WinUiArtistRules.CopyGap - NameBox(form);
        return text.Verified ? nameTop - WinUiArtistRules.CopyGap - WinUiArtistRules.VerifiedLine : nameTop;
    }

    /// <summary>The Compact page's actions row under the card: Play, Follow, Shuffle, radio, then "..." at the row's end, every target 40. It stands in a slot
    /// that is in the head at every tier and eases its height (empty above Compact), and it cross-fades with the card's plated actions
    /// (<see cref="WinUiArtistMotion.ActionsSwap"/>).</summary>
    public static Element CompactActionsSlot(string name, string uri, in Acts acts, bool compact, ShyStage stage) => stage.Holds(new BoxEl
    {
        Key = "artist-actions:slot", Direction = 1, MinWidth = 0f, Layout = Unclipped(WinUiArtistMotion.HeroHeight, stage.Pinned),
        Children = compact
            ? [stage.Holds(new BoxEl
            {
                Key = "artist-actions", Direction = 0, MinWidth = 0f, Margin = new Edges4(0f, WinUiArtistRules.ActionsRowTop, 0f, 0f),
                Enter = WinUiArtistMotion.ActionsSwap, Exit = WinUiArtistMotion.ActionsSwap, Transition = WinUiArtistMotion.ActionsSwapMotion,
                Children = [Actions(name, uri, acts, WinUiDetailRules.CompactTarget, words: false, plated: false, stage)],
            }).Skeletonized(false)]
            : [],
    }).Skeletonized(false);

    // ── the copy ──

    static float NameBox(WinUiArtistHeroForm form) => MathF.Max(form.NameLine, form.NameSize * WinUiArtistRules.NameNaturalLine);

    /// <summary>The name's run: the one the card draws and the one the plan weighs the bar's title against.</summary>
    public static TextEl NameRun(string name, WinUiArtistHeroForm form) => R.Type.ArtistDisplay(name) with
    {
        // Keep the baseline independent of panel width. Long names fit down to the tier floor and disclose the full text on hover.
        Size = form.NameSize, Height = NameBox(form), LineHeight = form.NameLine, MinSize = MathF.Min(WinUiArtistRules.NameFloor, form.NameSize), Weight = 600,
        Color = R.OnMedia.Ink, Wrap = TextWrap.WrapWholeWords, MaxLines = 1,
        Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    /// <summary>The meta's run, as <see cref="NameRun"/>.</summary>
    public static TextEl MetaRun(string meta, WinUiArtistHeroForm form) => new(meta)
    {
        Size = form.MetaSize, LineHeight = form.MetaLine, Color = R.OnMedia.Ink,
        MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
    };

    static Element Copy(in Artist.HeroText text, WinUiArtistHeroForm form, bool shimmer, ShyStage stage)
    {
        Element verified = text.Verified
            ? new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiArtistRules.SealGap,
                Children =
                [
                    Seal(),
                    Lines(new TextEl(Loc.Get(Strings.Artist.Verified))
                    {
                        Size = WinUiArtistRules.VerifiedSize, LineHeight = WinUiArtistRules.VerifiedLine, Color = R.OnMedia.Ink,
                    }, shimmer),
                ],
            }
            : new BoxEl();
        // Over the photograph the words are in the on-media ink; once it has gone from under them they are the page's own.
        TextEl name = NameRun(text.Name, form), meta = MetaRun(MetaOf(in text, form), form);
        // The meta stays in the primary ink until the bar's own (secondary) takes over: a part of the photograph is still under it.
        if (stage.Paper) (name, meta) = (name with { Color = Tok.TextPrimary }, meta with { Color = Tok.TextPrimary });
        (name, meta) = (name with { BrushTransitionMs = WinUiArtistMotion.InkMs }, meta with { BrushTransitionMs = WinUiArtistMotion.InkMs });
        return stage.Holds(new BoxEl
        {
            Key = "artist-hero-copy", Direction = 1, Gap = WinUiArtistRules.CopyGap, MinWidth = 0f, MaxWidth = WinUiArtistTiers.CopyMax,
            Children =
            [
                stage.Lead("artist-hero:verified", verified),
                stage.Title("artist-hero:name", name, shimmer ? Lines(name, true) : Controls.TrimmedTitle(name, text.Name)),
                stage.Facts("artist-hero:meta", meta.Text.Value.Length == 0 ? new BoxEl { Height = form.MetaLine } : Lines(meta, shimmer)),
            ],
        });
    }

    /// <summary>The accent seal with its check (the board: a 14 round accent with a black check).</summary>
    static Element Seal() => new BoxEl
    {
        Width = WinUiArtistRules.SealSize, Height = WinUiArtistRules.SealSize, Shrink = 0f, Corners = CornerRadius4.All(WinUiArtistRules.SealSize / 2f),
        Fill = Prop.Of(static () => Tok.AccentDefault), AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Children = [Icon(Icons.Accept, WinUiArtistRules.SealGlyph, ColorContrast.PickContrast(Tok.AccentDefault))],
    };

    /// <summary>"20,577,457 monthly listeners · #112 in the world": Body 14 in the on-media ink (the board's Text 1 is white over the photograph); a zero stat drops its run.
    /// Empty: the artist has none (the card keeps the line's room).</summary>
    public static string MetaOf(in Artist.HeroText text, WinUiArtistHeroForm form)
    {
        var parts = new List<string>(3);
        if (text.Monthly > 0)
            parts.Add(Strings.Theme.Winui.Detail.MonthlyListeners(count: text.Monthly.ToString("N0", CultureInfo.CurrentCulture)));
        if (text.Rank > 0 && form.RankInMeta) parts.Add(Strings.Artist.WorldRank(text.Rank.ToString(CultureInfo.CurrentCulture)));
        if (text.Monthly == 0 && text.Followers > 0)
            parts.Add(text.Followers.ToString("N0", CultureInfo.CurrentCulture) + " " + Loc.Get(Strings.Artist.MetaFollowers).ToLowerInvariant());
        return string.Join(WinUiDetailRules.MetaLead, parts);
    }

    /// <summary>The skeleton arm states a run as its line box (the deriver paints a bar per text leaf at 0.72 of its size, which came out short of the loaded copy).</summary>
    static Element Lines(Element run, bool shimmer)
    {
        if (!shimmer || !run.Is(out TextEl t)) return run;
        return new BoxEl { Height = !float.IsNaN(t.Height) ? t.Height : float.IsNaN(t.LineHeight) ? t.Size : t.LineHeight,
            MinWidth = 0f, Width = WinUiArtistRules.ShimmerLineW, Corners = CornerRadius4.All(WinUiDetailRules.BoneRadius) };
    }

    // ── the actions ──

    /// <summary>Play · Follow · Shuffle · Artist radio · "...". <paramref name="plated"/>: each non-accent action rides the 70 % dark plate with its hairline (over the photograph,
    /// while it is there: the same buttons are the page's own once it has gone from under them).
    /// <paramref name="words"/>: Shuffle and radio carry their words (Huge). Never skeleton content: the row stands as shapes only through its Play.
    /// <para>Two boxes travel into the bar: Play, and the others as one. They go together where the bar has room for the row; where it has not, the others leave.</para></summary>
    static Element Actions(string name, string uri, in Acts acts, float target, bool words, bool plated, ShyStage stage)
    {
        bool spring = !plated;
        plated &= !stage.Paper;
        var size = target > WinUiDetailRules.Target ? ControlSize.Large : ControlSize.Medium;
        Element play = Controls.PlayButton(Tok.AccentDefault, acts.Play ?? s_noop, size, Loc.Get(Strings.Artist.Play));
        // Follow is WinUI's neutral toggle (W-Artist: "Follow" on the same dark plate as Shuffle and radio over the photograph).
        Element follow = uri.Length == 0
            ? WinUiDetailKit.Follow("", name, size, plated)
            : WinUiDetailKit.Follow(uri, name, size, plated) with { Key = "artist-follow:" + uri };
        Element shuffle = Control(Icons.Shuffle, Loc.Get(Strings.Detail.Shuffle), acts.Shuffle, target, words, plated);
        Element radio = Control(Icons.RadioTower, Loc.Get(Strings.Theme.Winui.Detail.ArtistRadio), acts.Radio, target, words, plated);
        var kids = new List<Element>(5) { follow, shuffle, radio };
        if (acts.Menu is { } menu) kids.Add(WinUiDetailKit.MoreButton(menu, target, plated ? WinUiDetailKit.MoreLook.Plated : WinUiDetailKit.MoreLook.Bordered) with { Key = "artist-more:" + uri });
        else kids.Add(new BoxEl { Width = target, Height = target, Shrink = 0f });
        if (spring) kids.Insert(kids.Count - 1, new BoxEl { Key = "artist-actions:spring", Grow = 1f, MinWidth = 0f });
        BoxEl others = stage.Others(new BoxEl
        {
            Key = "artist-hero:others", Direction = 0, Gap = WinUiArtistRules.ActionsGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Grow = spring ? 1f : 0f, Children = kids.ToArray(),
        });
        return stage.Holds(new BoxEl
        {
            Key = "artist-hero-actions", Direction = 0, Gap = WinUiArtistRules.ActionsGap, AlignItems = FlexAlign.Center, MinWidth = 0f, Grow = spring ? 1f : 0f,
            Children = [stage.Play("artist-hero:play", play), others],
        }).Skeletonized(false);
    }

    /// <summary>A secondary action: the glyph and its word (Huge) or the glyph alone, on the control fill (plated: on-media, the 70 % dark plate and the
    /// on-media ink over the photograph in light and dark, hover and press down the on-media scrim ramp).</summary>
    static Element Control(string glyph, string label, Action? onClick, float target, bool word, bool plated)
    {
        Action click = onClick ?? s_noop;
        BoxEl box = (word, plated) switch
        {
            (true, true) => Button.Create(label, click, ButtonAppearance.Standard, glyph: glyph,
                palette: Controls.OnMediaPlatePalette(WinUiArtistRules.PlateFill, WinUiArtistRules.PlateStroke)) with { Height = target, MinWidth = 0f, Shrink = 0f },
            (true, false) => Button.Create(label, click, ButtonAppearance.Standard, glyph: glyph) with { Height = target, MinWidth = 0f, Shrink = 0f },
            (false, true) => Controls.OnMediaIconAction(glyph, click, size: target, rest: WinUiArtistRules.PlateFill, stroke: WinUiArtistRules.PlateStroke),
            _ => Controls.IconAction(glyph, click, size: target) with
            {
                Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                BorderWidth = 1f, BorderBrush = Tok.ControlElevationBorder,
            },
        };
        return Controls.Named(box, label);
    }
}
