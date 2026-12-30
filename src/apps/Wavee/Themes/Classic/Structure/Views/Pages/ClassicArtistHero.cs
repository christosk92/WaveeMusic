// ── Themes/Classic/Structure/Views/Pages/ClassicArtistHero.cs — Classic's artist hero (themes plan 6.1, T10b1) ─────────────────
//
// From `Entities\Artist.UI.cs` §4.1 (`HeroBanner`, `HeroIdentity`, `HeroMeta`, `HeroActions`, `HeroArt`): the full-bleed hero, in two layers of the page's pinned head
// (`ClassicArtistHead`): the photograph under its veil (`Photograph`), which lies behind the band, and the copy with the actions (`Copy`). On the horizontal tiers the copy
// stands on the photograph; on the stacked tiers the photograph is a band of its own over it. Every piece of the copy stands in the box that says what becomes of it as the
// page scrolls (`ShyStage`).
//
// The hero is built for the live page AND for the derived shimmer (the skeleton deriver cannot run a component), which has no Play: no veil, the actions as their shapes,
// everything standing still (`AtRest`). The sub-tiers, the heights, the arms and the copy measures are Classic's tier records (`Rules\Tiers.Artist.cs`, TC6: the core
// latches the metrics through them); the photograph's arithmetic is `ArtistHeroLayout` (core); what the hero SAYS is `Artist.HeroText` (core facts).

using System.Globalization;
using FluentGpu;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Scroll.Effects;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's artist hero.</summary>
internal static class ClassicArtistHero
{
    /// <summary>What the hero is built from: the artist's facts and art, the page's STRUCTURE width (the width it lands at while a docking panel's slide resizes it: it picks
    /// the form, the photograph's decode and the veil), the metrics the core latched with the tier's <paramref name="Form"/> for them, and the page column's widest
    /// (<paramref name="ColumnMax"/>).</summary>
    internal readonly record struct Page(Artist.HeroText Text, string Uri, string? PhotoUrl, string? PaletteUrl, uint HeaderAccent, float Width, ArtistHeroMetrics Metrics,
        ClassicArtistHeroForm Form, ColorF Accent, float ColumnMax, Acts Acts)
    {
        /// <summary>The loading shimmer's hero.</summary>
        public bool Shimmer => Acts.Play is null;

        /// <summary>The page column's inset at a <paramref name="width"/>-wide page: the gutter plus half of what the page's measure leaves
        /// (<see cref="ClassicArtistLayout.ColumnInset"/>), so the copy lines up with the magazine.</summary>
        public float InsetAt(float width) => Metrics.Gutter + MathF.Max(0f, (width - ColumnMax) * 0.5f);
    }

    /// <summary>The hero's verbs: Play, Shuffle, Radio and the More button's menu (none on the skeleton arm).</summary>
    internal readonly record struct Acts(Action? Play, Action? Shuffle, Action? Radio, Func<ContextMenuModel?>? Menu);

    /// <summary>The whole hero, standing still: the loading shimmer's.</summary>
    public static Element AtRest(in Page p) => new BoxEl
    {
        Height = p.Metrics.MinHeight, ZStack = true, Children = [Photograph(in p, ShyStage.AtRest), Copy(in p, ShyStage.AtRest)],
    };

    static readonly string[] s_armKeys = ["artist-hero:photo", "artist-hero:photo", "artist-hero:field", "artist-hero:overlay"];

    /// <summary>One arm on screen under its COMPOSITION's key: the centred and the bottom arms are one tree (the photo arm, its copy centred or at the foot), so a
    /// crossing between them (1008, 1920, the Short cap at 680) keeps every part and moves the copy; a crossing to the field or the overlay, genuinely different trees,
    /// cross-fades the two in the layer's z-stack under the declared tier swap.</summary>
    static BoxEl Arm(ClassicArtistHeroForm form, Element composition) => new()
    {
        Key = s_armKeys[(int)form.Arm], Direction = 1, MinWidth = 0f,
        Enter = ClassicArtistTiers.ArmFade, Exit = ClassicArtistTiers.ArmFade, Transition = ClassicArtistTiers.ArmFadeMotion, Children = [composition],
    };

    // ── the photograph ───────────────────────────────────────────────────────────────────────

    /// <summary>The photograph and the veil its form lays over it, from the hero's top: it goes up with the page and fades.</summary>
    public static Element Photograph(in Page p, ShyStage stage)
    {
        ArtistHeroMetrics m = p.Metrics;
        float photoH = ArtistHeroLayout.PhotoHeightFor(m);
        // W4b: no url ⇒ HeroArt is NOT mounted; the flat theme neutral stands in (never a cover tint — ch 08 §4 row 6b).
        // KEYED ON THE ARTIST, NOT THE URL (ch 08 BUG E #2): the caller already latches which art identity is showing
        // (Detail.CoverLatch.PreferVisible), so the url itself still changes CDN size/rendition across a render — a
        // key on `src` would remount HeroArt (and its zoom/settle state) on every one of those, undoing the latch. The
        // url instead reaches the mounted instance live as a re-pushed prop (HeroArtProps + UseProps), exactly like the
        // wash and veil below.
        // ch 08 BUG F: WATCHED, not the raw `R.Layer.ArtPlaceholder` ColorF — the same frozen-placeholder defect as
        // PersonPicture's fill (the pick avatar, ClassicArtistPick). No url here means no tint EITHER way (the "never a
        // cover tint" rule above still holds — Design.WatchedPlaceholder(null) resolves to the same flat neutral), but
        // it is now a live-bound Prop like every other art slot's placeholder instead of a value baked in at this
        // render, so a future caller of this arm with a real (still-ungrading) url repaints instead of staying grey.
        Element art = p.PhotoUrl is { Length: > 0 } src
            ? Embed.Comp(new HeroArtProps(src, MathF.Max(1f, p.Width), photoH), static () => new HeroArt()) with { Key = "heroart:" + p.Uri }
            : new BoxEl { Height = photoH, Fill = Design.WatchedPlaceholder(p.PhotoUrl) };
        // The photograph's band eases its height through real layout when a crossing changes it (the Short cap at 680, the 1920 edge): it crops the
        // photograph (laid out at the height it was first decoded for) down or up with the hero's own reveal, so no void opens under a photo that
        // already stood at its new height while the hero and the magazine under it still eased.
        Element media = new BoxEl
        {
            Height = photoH, ZStack = true, ClipToBounds = true, Animate = ClassicTierMotion.HeightReflow,
            TransformOriginX = 0.5f, TransformOriginY = 0f,
            EdgeFade = new EdgeFadeSpec(EdgeMask.Bottom, ArtistHeroLayout.PhotoFadeBandFor(photoH)),
            Children = [art],
        }.StretchFromTop().ParallaxY(ArtistHeroLayout.PhotoParallaxFraction, photoH);
        Element? veil = p.Shimmer ? null : p.Form.Arm switch
        {
            ClassicArtistHeroArm.Field => null,   // no type sits on the photograph (ch 08 §0 #2)
            ClassicArtistHeroArm.Overlay => BandVeil(in p, photoH),
            _ => SideVeil(in p),
        };
        return new BoxEl
        {
            ZStack = true, MinWidth = 0f,
            Children = [Arm(p.Form, stage.Photo("artist-hero:art", new BoxEl { ZStack = true, MinWidth = 0f, Children = veil is null ? [media] : [media, veil] }))],
        };
    }

    /// <summary>The photo arms' veil: horizontal, solved for this photograph, falling off over the copy (<see cref="SolvedVeil"/>).</summary>
    static Element SideVeil(in Page p)
    {
        ArtistHeroMetrics m = p.Metrics;
        ClassicArtistHeroForm form = p.Form;
        float w = MathF.Max(1f, p.Width), height = m.MinHeight, edge = p.InsetAt(w);
        // A cover-keyed leaf: a late grading swaps the gradient without rebuilding the banner (ch 08 §4 row 3).
        // HeaderAccent (row.HeaderAccent) is the raw payload rung the page passes through from the artist row.
        // The veil stretches WITH the photo on a top overpan (the same top-anchored StretchFromTop): a fixed veil
        // over a growing photo left an unveiled band above the hero's top edge.
        return new BoxEl
        {
            // Eases its height with the photograph's band on a crossing, the veil stretched over it (its stretch arm), so no strip of the
            // photograph shows unveiled while the hero's height eases.
            // The top of the hero carries no copy: the veil fades in over the form's share of it, so the photograph shows there. Linear, so the
            // veil starts rising at the very edge: a smoothstep left a bare strip that read as a veil cut short.
            Height = height, ZStack = true, HitTestVisible = false, Animate = ClassicTierMotion.HeightReflow,
            TransformOriginX = 0.5f, TransformOriginY = 0f,
            EdgeFade = form.VeilFadeTop > 0f ? new EdgeFadeSpec(EdgeMask.Top, 0f, form.VeilFadeTop * height, 0f, 0f, FadeFalloff.Linear) : null,
            // The copy may stand anywhere in its padded box (centred, or at the foot): the solve reads the photograph under all of it, below
            // the veil's top fade.
            Children =
            [
                Embed.Comp(new SolvedVeilProps(p.PhotoUrl, p.PaletteUrl, p.Uri, p.HeaderAccent, w, height, edge,
                                               edge + ClassicArtistRules.HeroCopyWidth(w, in m, form, edge),
                                               MathF.Max(form.VeilFadeTop * height, Spacing.XXL), height - (form.Arm == ClassicArtistHeroArm.Bottom ? form.CopyBottom : Spacing.XXL),
                                               ClassicArtistRules.HeroVeilHold(w, in m, form, edge)),
                           static () => new SolvedVeil()) with { Key = "artist-veil:" + p.Uri },
            ],
        }.StretchFromTop();
    }

    /// <summary>The overlay arm's veil (C-Artist-Compact): vertical, over the photograph's band.</summary>
    static Element BandVeil(in Page p, float photoH) => new BoxEl
    {
        Height = photoH, ZStack = true, HitTestVisible = false,
        // Held from the copy's top down: on a bright photograph the Verified line sat on the veil's thin ramp (2.3 : 1). The stretch arm:
        // it takes the band's box, whatever width the page has.
        Children = [Palette.ArtistHeroVeil(p.PaletteUrl, vertical: true, float.NaN, float.NaN, key: "artist-veil:" + p.Uri, payloadAccent: p.HeaderAccent,
                                           hold: ClassicArtistRules.OverlayVeilHold)],
    };

    // ── the copy ───────────────────────────────────────────────────────────────────────────

    /// <summary>The copy and the actions in their form: on the photograph, centred or at the bottom-left (the photo arms); under it (the field arm); or on its band's foot
    /// with the actions a row of their own under it, at the Compact targets (the overlay arm, C-Artist-Compact).</summary>
    public static Element Copy(in Page p, ShyStage stage)
    {
        ArtistHeroMetrics m = p.Metrics;
        ClassicArtistHeroForm form = p.Form;
        float height = m.MinHeight, photoH = ArtistHeroLayout.PhotoHeightFor(m), width = MathF.Max(1f, stage.Bar.Width > 0f ? stage.Bar.Width : p.Width);
        Element copy;
        if (form.Arm == ClassicArtistHeroArm.Field)
            copy = new BoxEl
            {
                Height = height, Direction = 1, MinWidth = 0f,
                Children =
                [
                    // The photograph's place: it eases with the photograph.
                    stage.Holds(new BoxEl { Height = photoH, Shrink = 0f, Animate = ClassicTierMotion.HeightReflow }).Skeletonized(false),
                    Column(in p, stage, new BoxEl
                    {
                        Direction = 1, Justify = FlexJustify.End, AlignItems = FlexAlign.Start, Children = [Identity(in p, width, stage, actions: true)],
                    }, Spacing.M, Spacing.XL) with { Grow = 1f, MinHeight = 0f },
                ],
            };
        else if (form.Arm == ClassicArtistHeroArm.Overlay)
            copy = new BoxEl
            {
                Height = height, Direction = 1, MinWidth = 0f, Gap = ClassicArtistTiers.OverlayActionsGap,
                Children =
                [
                    Column(in p, stage, new BoxEl
                    {
                        Height = photoH, Direction = 1, Justify = FlexJustify.End, AlignItems = FlexAlign.Start, Children = [Identity(in p, width, stage, actions: false)],
                    }, Spacing.M, form.CopyBottom),
                    Column(in p, stage, new BoxEl { Direction = 0, Children = [Actions(in p, stage)] }, 0f, 0f),
                ],
            };
        else
        {
            bool bottom = form.Arm == ClassicArtistHeroArm.Bottom;
            copy = Column(in p, stage, new BoxEl
            {
                Height = height, Direction = 1, Justify = bottom ? FlexJustify.End : FlexJustify.Center, AlignItems = FlexAlign.Start,
                Children = [Identity(in p, width, stage, actions: true)],
            }, Spacing.XXL, bottom ? form.CopyBottom : Spacing.XXL);
        }
        // A tier crossing eases the hero's height on the detail hero's tween (280 ms SmoothOut) THROUGH REAL LAYOUT, so the collapse edge, which
        // cuts the head at the laid-out height, the photograph's band and the magazine under it all move with it. A revealed height (the
        // presented extent easing over a layout already at its new height) left the collapse cut at the new height at once: a 152 DIP void opened
        // between the photograph and the magazine still gliding up to it (the Short cap at 680).
        return stage.Holds(new BoxEl
        {
            Direction = 1, Height = height, ZStack = true, Animate = ClassicTierMotion.HeightReflow, Children = [stage.Holds(Arm(form, copy) with { Height = height })],
        });
    }

    /// <summary><paramref name="body"/> in the page column, by layout: a full-width row that centres it, grown to the page's width up to the page's measure, the gutter
    /// either side as its padding (with <paramref name="top"/> and <paramref name="bottom"/>). Its own flex settings ride the body.</summary>
    static BoxEl Column(in Page p, ShyStage stage, BoxEl body, float top, float bottom) => stage.Holds(new BoxEl
    {
        Direction = 0, Justify = FlexJustify.Center, MinWidth = 0f,
        Children = [stage.Holds(body with { Grow = 1f, Basis = 0f, MinWidth = 0f, MaxWidth = p.ColumnMax, Padding = new Edges4(p.Metrics.Gutter, top, p.Metrics.Gutter, bottom) })],
    });

    /// <summary>Verified · name · first sentence · meta, then (on every arm but the overlay) the action row (Hero.cs:34-95), on a <paramref name="width"/>-wide page as it is
    /// laid out now: the copy's measure and the Display name's step follow it while a docking panel slides or the window is dragged.</summary>
    static Element Identity(in Page p, float width, ShyStage stage, bool actions)
    {
        Artist.HeroText text = p.Text;
        ArtistHeroMetrics m = p.Metrics;
        ClassicArtistHeroForm form = p.Form;
        // The skeleton arm (no play) states every text run as its LINES: the deriver turns a text leaf into a bar 0.72 of its size tall, so the
        // copy came out ~70 DIP short of the loaded one at Wide (an 84/96 name became a 60 bar, each 14/20 line a 10 one) and, centred on the
        // photo, every bar and the action row stood off the words (tuned Classic X2).
        bool shimmer = p.Shimmer;
        Element verified = text.Verified && form.Details
            ? new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S,
                Children =
                [
                    InfoBadge.Icon(Icons.Accept, color: p.Accent),
                    // Primary on the overlay arm (no action row: the copy sits on the photograph's veil, where secondary read 3.7 : 1).
                    Lines(Caption(Loc.Get(Strings.Artist.Verified)) with { Color = actions ? Tok.TextSecondary : Tok.TextPrimary }, 1, shimmer),
                ],
            }
            : new BoxEl();
        TextEl name = NameRun(text.Name, form, width);

        // The lead is a COMMIT-computed column (ch 08 GAP 3): the hero never strips HTML on a render.
        Element bio = text.Lead.Length == 0 || form.BioLines <= 0
            ? new BoxEl()
            : Lines(Body(text.Lead) with
            {
                Color = Tok.TextSecondary, Wrap = form.BioLines > 1 ? TextWrap.Wrap : TextWrap.NoWrap, MaxLines = form.BioLines,
                Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, MaxWidth = form.BioMax,
            }, Math.Min(form.BioLines, ClassicArtistRules.HeroLeadSkeletonLines), shimmer);

        // Meta stays ONE horizontal row on the photo arms and wraps on the overlay band; only the Narrow field stacks it.
        Element meta = form.Details
            ? Meta(in text, stacked: form.Tier == ArtistHeroTier.Narrow && form.Arm == ClassicArtistHeroArm.Field,
                   wrap: form.Arm == ClassicArtistHeroArm.Overlay, shimmer)
            : new BoxEl();

        BoxEl words = stage.Holds(new BoxEl
        {
            Direction = 1, Gap = form.CopyGap, MinWidth = 0f,
            Children =
            [
                stage.Lead("artist-hero:verified", verified),
                stage.Title("artist-hero:name", name, Lines(name, 1, shimmer)),
                stage.Words("artist-hero:bio", bio, passed: !form.Details),
                stage.Words("artist-hero:meta", meta, passed: true),
            ],
        });
        return stage.Holds(new BoxEl
        {
            // Moves (centred or at the foot) and changes its measure with the form inside the one photo arm: it reflows into its new box.
            Key = "artist-hero-copy", Direction = 1, Animate = shimmer || stage.Pinned ? null : ClassicTierMotion.Reflow,
            // D18: on the centred photo arm the copy ends near 56 % of the hero; the veil is solved over this column (SolvedVeil).
            Width = ClassicArtistRules.HeroCopyWidth(width, in m, form, p.InsetAt(width)),
            MaxWidth = m.CopyMaxWidth, MinWidth = 0f, Gap = Spacing.S,
            // The page-level SkelRegion owns the single reveal. A second hero-copy entrance here made the
            // already-revealed page flash and move for another frame when the overview landed.
            Children = actions ? [words, Actions(in p, stage)] : [words],
        });
    }

    /// <summary>The name as the form sets it on a <paramref name="width"/>-wide page. The photo arms' name is set one line first (it shrinks toward its floor before it
    /// wraps), and the Display name eases toward the Title step with the page's width (<see cref="FluidName"/>): a resize or the queue pane's drag never snaps it a size at the
    /// Wide edge, nor flips it between one big line and two.</summary>
    internal static TextEl NameRun(string name, ClassicArtistHeroForm form, float width) => (form.Name switch
    {
        ClassicArtistName.Display => FluidName(name, width) with { FitMode = TextFitMode.OneLineFirst },
        ClassicArtistName.Title => R.Type.ArtistTitle(name) with { FitMode = TextFitMode.OneLineFirst },
        _ => R.Type.ArtistCompactTitle(name),
    }) with
    {
        Color = Tok.TextPrimary, Wrap = TextWrap.Wrap, MaxLines = 2, MinWidth = 0f,
    };

    /// <summary>The Display name on a <paramref name="w"/>-wide page: every metric of <c>ArtistDisplay</c> eased toward <c>ArtistTitle</c>'s by
    /// <see cref="ClassicArtistTiers.HeroNameBlend"/> (the Display step on a Wide page, the Title step at the Medium edge), the auto-fit floor too.</summary>
    static TextEl FluidName(string name, float w)
    {
        TextEl display = R.Type.ArtistDisplay(name), title = R.Type.ArtistTitle(name);
        float k = ClassicArtistTiers.HeroNameBlend(w);
        return display with
        {
            Size = float.Lerp(title.Size, display.Size, k),
            LineHeight = float.Lerp(title.LineHeight, display.LineHeight, k),
            CharSpacing = float.Lerp(title.CharSpacing, display.CharSpacing, k),
            MinSize = float.Lerp(title.MinSize, display.MinSize, k),
        };
    }

    /// <summary>"#N in the world" (accent) · monthly listeners · followers — a zero stat drops its run (Hero.cs:236-259). Wrapped (the overlay band), its
    /// lines sit 4 apart and its runs 16 (C-Artist-Compact's <c>gap: 4px 16px</c>): the row's one gap is the line gap and each run carries the rest of the
    /// run gap as its trailing margin (a line's last margin only moves its break by that much, never a run).</summary>
    static Element Meta(in Artist.HeroText text, bool stacked, bool wrap, bool shimmer)
    {
        int count = (text.Rank > 0 ? 1 : 0) + (text.Monthly > 0 ? 1 : 0) + (text.Followers > 0 ? 1 : 0);
        var kids = new Element[count];
        int k = 0;
        if (text.Rank > 0)
            kids[k++] = Lines(BodyStrong(Strings.Artist.WorldRank(text.Rank.ToString(CultureInfo.CurrentCulture)))
                with { Color = Tok.AccentTextPrimary }, 1, shimmer);
        if (text.Monthly > 0)
            kids[k++] = Lines(Body(CountLabel(text.Monthly) + " " + Loc.Get(Strings.Artist.MetaMonthly)) with { Color = Tok.TextSecondary }, 1, shimmer);
        if (text.Followers > 0)
            kids[k++] = Lines(Body(CountLabel(text.Followers) + " " + Loc.Get(Strings.Artist.MetaFollowers)) with { Color = Tok.TextSecondary }, 1, shimmer);
        bool wrapped = wrap && !stacked;
        if (wrapped)
            for (int i = 0; i < kids.Length; i++)
                kids[i] = new BoxEl
                {
                    Direction = 0, MinWidth = 0f,
                    Margin = new Edges4(0f, 0f, ClassicArtistTiers.OverlayMetaColumnGap - ClassicArtistTiers.OverlayMetaRowGap, 0f),
                    Children = [kids[i]],
                };
        return new BoxEl
        {
            Direction = (byte)(stacked ? 1 : 0),
            AlignItems = stacked ? FlexAlign.Start : FlexAlign.Center,
            Gap = stacked ? Spacing.XS : wrapped ? ClassicArtistTiers.OverlayMetaRowGap : Spacing.L,
            Wrap = wrapped,
            MinWidth = 0f,
            Children = kids,
        };
    }

    /// <summary>Play (the cover's accent) · Shuffle · Follow · Radio; [Play, Follow] over [Shuffle, Radio] where one row does not fit; Play · Follow on the
    /// Short strip (Hero.cs:200-234). At the Compact targets every control is 40 tall and Shuffle is its glyph (C-Artist-Compact). Never skeleton content
    /// (ch 08 §9 #8). Keyed, so the tier tests find the row.
    /// <para>Workstream B grammar: [<see cref="Controls.PlayButton(ColorF,Action,string?,string?)"/>][Shuffle, a stock
    /// Standard <c>Button.Create</c>][<see cref="Controls.FollowToggle"/>][radio, <see cref="Controls.IconAction"/>], then (where the form shows it,
    /// C-Artist-Huge) the More button: the artist's menu, a same-size blank on the skeleton arm.</para></summary>
    static Element Actions(in Page p, ShyStage stage)
    {
        ClassicArtistHeroForm form = p.Form;
        string name = p.Text.Name, uri = p.Uri;
        Action? shuffle = p.Acts.Shuffle, radio = p.Acts.Radio;
        bool large = form.Target >= ClassicArtistTiers.CompactTarget;
        var size = large ? ControlSize.Large : ControlSize.Medium;
        Element play = stage.Play("artist-hero:play", Controls.PlayButton(p.Accent, p.Acts.Play ?? s_noop, size, Loc.Get(Strings.Artist.Play)));
        // Keyed on the uri: FollowToggle carries its uri as a mount-frozen field.
        Element follow = stage.Follow("artist-hero:follow", uri.Length == 0
            ? Controls.FollowToggle.SkeletonShape()
            : Embed.Comp(() => new Controls.FollowToggle { Uri = uri, Name = name, Size = size })
                with { Key = "artist-follow:" + uri, SkeletonProxy = s_followShape });
        if (form.Actions == ClassicHeroActions.Primary) return (Row(stage, play, follow) with { Key = "artist-hero-actions" }).Skeletonized(false);

        Element shuffleButton = stage.Other("artist-hero:shuffle", large
            ? Controls.Named(Controls.IconAction(Icons.Shuffle, shuffle, size: form.Target), Loc.Get(Strings.Detail.Shuffle))
            : Button.Create(Loc.Get(Strings.Detail.Shuffle), shuffle ?? s_noop, ButtonAppearance.Standard, glyph: Icons.Shuffle));
        Element radioButton = stage.Other("artist-hero:radio", Controls.Named(
            Controls.IconAction(Icons.RadioTower, radio, size: form.Target), Loc.Get(Strings.Artist.ArtistRadio)));
        if (form.Actions == ClassicHeroActions.TwoRows)
            return stage.Holds(new BoxEl
            {
                Key = "artist-hero-actions", Direction = 1, Gap = ClassicArtistTiers.ActionRowGap, Children = [Row(stage, play, follow), Row(stage, shuffleButton, radioButton)],
            }).Skeletonized(false);

        BoxEl row = form.More
            ? Row(stage, play, shuffleButton, follow, radioButton, stage.Other("artist-hero:more", MoreButton(p.Acts.Menu, form.Target, uri)))
            : Row(stage, play, shuffleButton, follow, radioButton);
        return (row with { Key = "artist-hero-actions" }).Skeletonized(false);
    }

    static BoxEl Row(ShyStage stage, params Element[] buttons)
        => stage.Holds(new BoxEl { Direction = 0, Gap = Spacing.S, AlignItems = FlexAlign.Center, Children = buttons });

    /// <summary>The hero's More button (C-Artist-Huge): the artist's menu at the form's edge, keyed on the uri so the tier tests find it; a same-size blank
    /// where there is no menu (the skeleton arm).</summary>
    static Element MoreButton(Func<ContextMenuModel?>? menu, float edge, string uri)
        => menu is null
            ? new BoxEl { Width = edge, Height = edge, Shrink = 0f, Corners = Radii.ControlAll }
            : ClassicDetailKit.MoreButton(menu, edge) with { Key = "artist-hero-more:" + uri };

    /// <summary>A text run as the loaded hero lays it out, for the skeleton arm: <paramref name="lines"/> line boxes of the run's own line height,
    /// one bar each. The live arm (and a run with no stated line height) is the run itself.</summary>
    static Element Lines(TextEl run, int lines, bool shimmer)
    {
        if (!shimmer || !(run.LineHeight > 0f)) return run;
        var boxes = new Element[Math.Max(1, lines)];
        for (int i = 0; i < boxes.Length; i++)
            boxes[i] = new BoxEl
            {
                Height = run.LineHeight, Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f,
                Children = [run with { MaxLines = 1, Wrap = TextWrap.NoWrap }],
            };
        return boxes.Length == 1 ? boxes[0] : new BoxEl { Direction = 1, MinWidth = 0f, Children = boxes };
    }

    static readonly Func<Element> s_followShape = static () => Controls.FollowToggle.SkeletonShape();
    static readonly Action s_noop = static () => { };

    /// <summary>A count in the current culture's grouping ("20,577,457"). Also the biography band's profile facts and the city bars'.</summary>
    internal static string CountLabel(long n) => n.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>What the solved veil reads: the photograph it veils, the palette art its tint comes from, the copy column (box DIP: its left and
    /// right edges, the band it may stand in) and the hold it keeps until the photograph is measured (the plate held to the column's edge).</summary>
    sealed record SolvedVeilProps(string? PhotoUrl, string? PaletteUrl, string Uri, uint HeaderAccent, float Width, float Height,
                                  float CopyLeft, float CopyRight, float CopyTop, float CopyBottom, float Hold);

    /// <summary>The photo arms' veil, solved per photograph (<c>Controls.SolveHeroVeilHold</c> over <c>Palette.Tone</c>'s map): as thin as 0.2's
    /// (0.92 to 30 % of the hero, the 0.35 shoulder at the copy's right edge, so the photograph shows behind the copy) wherever the copy's ink
    /// reads there, held further right only as far as the photograph makes it need (a bright photograph under light ink, a dark one under dark
    /// ink), never past the plate held to the copy's edge. The map lands in the same post as the subject the photograph's crop waits for, so the
    /// photograph enters under its solved veil; until then the veil holds the plate to the copy's edge over the flat placeholder. A component of
    /// its own so the measurement re-renders this leaf alone.</summary>
    sealed class SolvedVeil : Component
    {
        public override Element Render()
        {
            var p = UseProps<SolvedVeilProps>();
            float hold = p.Hold;
            if (!float.IsNaN(hold) && Palette.Tone(p.PhotoUrl) is { } map && Palette.Subject(p.PhotoUrl) is { } subject)
            {
                var crop = subject.Faces
                    ? new MediaScrim.Crop(subject.X, subject.Y, ClassicArtistRules.PhotoFacesAtX, ClassicArtistRules.PhotoFacesAtY)
                    : new MediaScrim.Crop(ClassicArtistRules.PhotoFocusX, ClassicArtistRules.PhotoFocusY, MediaScrim.Crop.Centred.FrameX, MediaScrim.Crop.Centred.FrameY);
                hold = Controls.SolveHeroVeilHold(map, p.Width, p.Height, crop, p.CopyLeft, p.CopyTop, p.CopyRight, p.CopyBottom,
                                                  Tok.TextSecondary, Tok.FillLayerDefault);
            }
            // The stretch arm: the veil takes the hero's box at whatever width the page has (the hold is a share of it, solved at the structure width).
            return Palette.ArtistHeroVeil(p.PaletteUrl, vertical: false, float.NaN, float.NaN, key: "artist-veil:" + p.Uri,
                                          payloadAccent: p.HeaderAccent, hold: hold);
        }
    }

    sealed record HeroArtProps(string Url, float Width, float PhotoHeight);

    /// <summary>The photograph: one gentle image-only entrance settle. The page keeps its shimmer until the overview, the measured width and
    /// the chart settle, and the photo owns its own entrance when its bitmap lands. The scale is owned by this keyed component and runs once per
    /// artist; it never restarts when a CDN rendition or window measurement changes. The decode size is latched at the first measured width so a
    /// resize cannot create a visible resize flash.</summary>
    sealed class HeroArt : Component
    {
        const float StartScale = 1f, RestScale = 1.03f, FrameScale = 1.02f, FrameLiftFraction = 0.02f;
        static readonly Keyframe[] s_enterScale =
            [new(0f, StartScale, Easing.Linear), new(1f, RestScale, Easing.FluentDecelerate)];
        static readonly Keyframe[] s_enterOpacity = [new(0f, 0f, Easing.Linear), new(1f, 1f, Easing.FluentDecelerate)];
        static readonly Keyframe[] s_restOpacity = [new(0f, 1f), new(1f, 1f)];

        public override Element Render()
        {
            var p = UseProps<HeroArtProps>();
            float width = MathF.Max(1f, p.Width);
            float height = MathF.Max(1f, p.PhotoHeight);

            var decode = UseRef((0, 0));
            if (decode.Value.Item1 <= 0 && width > 1f)
            {
                int decodeW = Math.Clamp((int)MathF.Round(width), 320, 1920);
                int decodeH = Math.Max(1, (int)MathF.Round(decodeW * (height / width)));
                decode.Value = (decodeW, decodeH);
            }
            int baseW = decode.Value.Item1 > 0 ? decode.Value.Item1 : (int)width;
            int baseH = decode.Value.Item2 > 0 ? decode.Value.Item2 : Math.Max(1, (int)height);
            // The zoom scale still reaches the decode budget (recomputed per render, outside the resize latch).
            float scale = UseContext(Viewport.Scale);
            int dw = Design.ImageDecodeScale.For(baseW, scale);
            int dh = Math.Max(1, Design.ImageDecodeScale.For(baseH, scale));
            float aspect = (float)dw / dh;

            // THE HERO OWNS ITS OWN ENTRANCE, and the page no longer waits for it (`ArtistReadiness.BodyReady`): the
            // copy, the chart and the rails reveal as soon as THEY are ready, and the photograph scales up from its
            // 1.00 start to its 1.03 rest and fades 0 -> 1 when its bitmap actually lands, however long that takes.
            //
            // This is what the page-wide wait was standing in for, badly. Blocking the whole reveal on the decode
            // meant a slow photo held an otherwise fully-known page at a shimmer; and when it did land, the page
            // reveal and the image fade were two animations over the same pixels (stillwrong.mp4). One owner, one
            // entrance, keyed on the ready EDGE so it plays once per photo and never re-runs on a plain re-render.
            var image = UseImage(p.Url, dw, dh, ImagePriority.Visible, blurHash: null, transition: ImageTransition.None);
            // The crop waits for the photograph's subject (faces place it; it always settles), so the entrance plays once, at the final crop;
            // until then the slot draws no bitmap (the decode above runs meanwhile).
            PhotoSubject? subject = Palette.Subject(p.Url);
            bool settled = subject is not null;
            bool faces = subject is { Faces: true };
            bool ready = settled && image.State is ImageState.Ready or ImageState.Failed;
            var zoom = UseRef(false);
            if (!zoom.Value && ready) zoom.Value = true;
            UseKeyframes(AnimChannel.ScaleX, zoom.Value ? s_enterScale : s_restScale,
                zoom.Value ? MotionTok.EmphasizedEnter.DurationMs : MotionTok.ControlFaster.DurationMs,
                loop: false, DepKey.From(zoom.Value));
            UseKeyframes(AnimChannel.ScaleY, zoom.Value ? s_enterScale : s_restScale,
                zoom.Value ? MotionTok.EmphasizedEnter.DurationMs : MotionTok.ControlFaster.DurationMs,
                loop: false, DepKey.From(zoom.Value));
            // Same ready edge as the scale settle. Reduced motion is a duration of 0, never a skipped call.
            float enterOpacityMs = Design.Reduced ? 0f : Design.Motion.Standard;
            UseKeyframes(AnimChannel.Opacity, zoom.Value ? s_enterOpacity : s_restOpacity,
                zoom.Value ? enterOpacityMs : MotionTok.ControlFaster.DurationMs,
                loop: false, DepKey.From(zoom.Value));

            return new BoxEl
            {
                // The band's height, eased with the band on a crossing (the same reflow), so the photograph fills the band frame by frame
                // whichever way the hero's height goes.
                Height = height, ZStack = true, ScaleX = 1f, ScaleY = 1f, Animate = ClassicTierMotion.HeightReflow,
                Children =
                [
                    new BoxEl
                    {
                        ZStack = true, ScaleX = FrameScale, ScaleY = FrameScale, OffsetY = -height * FrameLiftFraction,
                        Children =
                        [
                            // The FLAT theme neutral, never a cover tint: a 440-DIP tinted slab is a different design. Until the subject settles
                            // the slot shows that neutral alone (no source), as it does while the bitmap decodes.
                            Ui.Image(settled ? p.Url : "", ImageFit.Cover, aspect: aspect, decodePx: dw, corners: 0f,
                                     placeholder: R.Layer.ArtPlaceholder, blurHash: null, transition: ImageTransition.None)
                                with
                                {
                                    FocusX = faces ? subject!.Value.X : ClassicArtistRules.PhotoFocusX,
                                    FocusY = faces ? subject!.Value.Y : ClassicArtistRules.PhotoFocusY,
                                    FocusFrameX = faces ? ClassicArtistRules.PhotoFacesAtX : 0.5f,
                                    FocusFrameY = faces ? ClassicArtistRules.PhotoFacesAtY : 0.5f,
                                },
                        ],
                    },
                ],
            };
        }

        static readonly Keyframe[] s_restScale = [new(0f, RestScale), new(1f, RestScale)];
    }
}
