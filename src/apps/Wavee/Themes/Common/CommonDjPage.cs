// ── Themes/Common/CommonDjPage.cs — the AI DJ's page: the DJ as a living station, never a track table ──────────────────────────────
//
// One layout, two voices (CommonDjPageRules.cs). Each theme registers ViewKeys.DjPage with a template that hands this file its look for the
// tier (WinUiDjPage, ZuneDjPage, ClassicDjPage).
//
//   ┌ aurora: the set's covers' colours, three soft blobs; only their opacity moves; a set change cross-fades ─────────────────────┐
//   │ ( orb )   ● DJ is talking  [Vibes]  DJ · Today's set, a new one at midnight          the sweep crosses here once per pick    │
//   │  breath   DJ                                                                                                                  │
//   │  level    Alright, I'm keeping it upbeat for you. You had Kris Kross Amsterdam…   (reserved: CaptionHeight)                 │
//   │  swell    [✦ Let DJ pick]  ← its border beam                                                                                  │
//   └───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
//   This set  Vibes · 5 songs                                     Earlier in this set  Today
//   ┌ lamp ─ Now playing · song 1 of 5 ─────────────────┐ ♡         10:32 Welcome  “Hey, it's your DJ.”
//   └────────────────────────────────────────────────────┘           10:33 Based on recent listening …
//   Up next in this set  [▪ I Like Me Better] [▪ …] [▪ …] [▪ …]        ● Now  Vibes
//   After this set › From the past
//
// The heights the live states share are reserved (the state line, the title, the caption's three lines, Now playing, Up next), so
// talking, playing and switching swap their contents in place, cross-fading, and nothing reflows while the DJ is on air. Before it is (Idle,
// Unavailable, Offline) the page holds only what it shows: the caption, the set card and the actions hug their contents, and the parts
// with nothing in them yet (Up next, Earlier in this set) are not drawn; going on air eases every part to its place (TierMove), never a snap.

using System.Collections.Immutable;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using static FluentGpu.Dsl.Ui;
using D = Wavee.Themes.Common.CommonDjPageRules;

namespace Wavee.Themes.Common;

internal static class CommonDjPage
{
    /// <summary>The page in <paramref name="look"/>.</summary>
    public static Element Page(DjPageProps p, CommonDjLook look)
        => new BoxEl
        {
            Direction = 1, Grow = 1f, MinWidth = 0f, MinHeight = 0f,
            Children = [Embed.Comp(new PageProps(p.Host, p.RouteKey, look), static () => new PageView())],
        };

    sealed record PageProps(IDjPageHost Host, string RouteKey, CommonDjLook Look);

    static readonly EnterExit s_fade = new(Opacity: 0f, Active: true);

    sealed class PageView : Component
    {
        public override Element Render()
        {
            var p = UseProps<PageProps>();
            IDjPageHost host = p.Host;
            CommonDjLook look = p.Look;
            DjPhase phase = host.Phase.Value;
            DjStation st = host.Station.Value;
            bool moving = host.Moving.Value;
            bool canPick = host.CanPick.Value;
            var lastPhase = UseRef(DjPhase.Idle);
            var epoch = UseRef(0);
            if (phase == DjPhase.Switching && lastPhase.Value != DjPhase.Switching) epoch.Value++;
            lastPhase.Value = phase;
            bool floating = look.TitleAbove && look.OrbTrails;

            var page = new BoxEl
            {
                Key = D.PageKey, ZStack = true, MinWidth = 0f, ClipToBounds = true, Layout = D.TierMove,
                Children =
                [
                    Aurora(st, look, phase, moving),
                    Sweep(look, phase, epoch.Value),
                    // No floating orb: an empty slot of no size (a stretched one would only follow the page's height about).
                    floating ? FloatingOrb(host, look, phase, moving)
                        : new BoxEl { Key = "dj.orb.none", Width = 0f, Height = 0f, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, HitTestVisible = false },
                    new BoxEl
                    {
                        Direction = 1, MinWidth = 0f, Padding = new Edges4(look.Gutter, look.Top, look.Gutter, look.Bottom),
                        Children = look.TitleAbove
                            ? [BigTitle(host, look), Hero(host, st, look, phase, moving, canPick) with { Margin = new Edges4(0f, look.TitleBelow, 0f, 0f) }, Lower(host, st, look, phase, moving)]
                            : [Hero(host, st, look, phase, moving, canPick), Lower(host, st, look, phase, moving)],
                    },
                ],
            };
            return new ScrollEl { Key = D.ScrollKey, Content = page, Grow = 1f, MinHeight = 0f, ScrollKey = "dj:" + p.RouteKey };
        }
    }

    // ══ THE AURORA AND THE SWEEP ══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The set's colours as three soft blobs behind the hero: one layer per set, keyed by it, so a set change cross-fades the two.</summary>
    static Element Aurora(DjStation st, CommonDjLook look, DjPhase phase, bool moving)
    {
        ImmutableArray<ColorF> colors = st.SetColors;
        float w = look.AuroraWidth, h = look.AuroraHeight;
        float dim = phase is DjPhase.Unavailable or DjPhase.Offline ? D.IdleAlpha : 1f;
        var blobs = new Element[3];
        for (int i = 0; i < 3; i++)
        {
            ColorF c = i < colors.Length ? colors[i] : Tok.AccentDefault;
            var blob = new BoxEl
            {
                Width = D.BlobW[i] * w, Height = D.BlobH[i] * h, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start,
                OffsetX = D.BlobX[i] * w, OffsetY = D.BlobY[i] * h, HitTestVisible = false,
                Gradient = RadialGradient(new GradientStop(0f, c with { A = look.AuroraAlpha }), new GradientStop(1f, c with { A = 0f })),
            };
            blobs[i] = CommonDjFx.Loop(blob with { Key = "dj.blob" + i }, AnimChannel.Opacity, CommonDjFx.Blob, D.BlobMs[i], moving && phase != DjPhase.Unavailable,
                D.BlobLow, delay: D.BlobDelay[i]);
        }
        var layer = new BoxEl
        {
            Key = "dj.aurora." + (st.SetKey.Length > 0 ? st.SetKey : "idle"), ZStack = true, Width = w, Height = h, HitTestVisible = false, Opacity = dim,
            Enter = new EnterExit(Opacity: 0f, Active: true), Exit = new EnterExit(Opacity: 0f, Active: true),
            Transition = MotionTokenDef.Eased(Motion.ReducedMotion ? D.ReducedMs : D.SetFadeMs, Easing.FluentStandard, ReducedMotionPolicy.KeepFade),
            Children = blobs,
        };
        return new BoxEl
        {
            Key = D.AuroraKey, ZStack = true, Height = h, MinWidth = 0f, AlignSelf = FlexAlign.Start, ClipToBounds = true, HitTestVisible = false,
            Children = [layer],
        };
    }

    /// <summary>The one light sweep across the hero, once per pick.</summary>
    static Element Sweep(CommonDjLook look, DjPhase phase, int epoch)
    {
        var band = new BoxEl
        {
            Key = D.SweepKey, Width = look.AuroraWidth, Height = look.AuroraHeight, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start,
            HitTestVisible = false, Opacity = 0f,
            Gradient = LinearGradient(10f, new GradientStop(0.3f, D.White(0f)), new GradientStop(0.48f, D.White(D.SweepEdge)),
                new GradientStop(0.5f, D.White(D.SweepPeak)), new GradientStop(0.7f, D.White(0f))),
        };
        return CommonDjFx.Once(band, AnimChannel.Opacity, CommonDjFx.SweepFade, D.SweepMs, phase == DjPhase.Switching, epoch, 0f,
            AnimChannel.TranslateX, CommonDjFx.SweepTravel(look.AuroraWidth));
    }

    // ══ THE HERO ═══════════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element BigTitle(IDjPageHost host, CommonDjLook look)
        => new BoxEl
        {
            Direction = 0, MinWidth = 0f, Height = look.TitleRow > 0f ? look.TitleRow : float.NaN, AlignItems = FlexAlign.Start,
            Children = [look.Title(Loc.Get(Strings.Player.DjPage.YourDj)) with
            {
                Key = look.TitleKey.Length > 0 ? look.TitleKey : null, MaxLines = 1, MinWidth = 0f, Shrink = 1f, Case = R.Case.For(LabelKind.Navigation),
            }],
        };

    static BoxEl Hero(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase, bool moving, bool canPick)
    {
        bool floating = look.TitleAbove && look.OrbTrails;
        Element orb = floating ? new BoxEl { Key = "dj.orb.floats" } : Orb(host, look, phase, moving);
        var text = new List<Element>(4) { StateLine(host, st, look, phase, moving) };
        if (!look.TitleAbove)
            text.Add(look.Title(host.Name) with { Key = "dj.title", MaxLines = 1, Margin = new Edges4(0f, look.TitleGap, 0f, 0f) });
        Element caption = Caption(host, st, look, phase);
        Element actions = Actions(host, look, phase, moving, canPick);
        if (look.HeroStacked)
        {
            // Compact: the orb beside the state line and the title; the caption and the actions run the full width under them.
            var top = new BoxEl
            {
                // The stacked hero's top row leads on the gutter (its orb), so it carries the title key the guide reads.
                Key = look.TitleKey.Length > 0 ? look.TitleKey : "dj.hero.top", Direction = 0, Gap = look.HeroGap, AlignItems = FlexAlign.Center, MinWidth = 0f,
                Children = look.OrbTrails
                    ? [new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [.. text] }, orb]
                    : [orb, new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [.. text] }],
            };
            return Form(new BoxEl { Key = "dj.hero.stacked", Direction = 1, MinWidth = 0f, Children = [top, caption, actions] });
        }
        text.Add(caption);
        text.Add(actions);
        var column = new BoxEl
        {
            Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, MaxWidth = look.TextMaxWidth > 0f ? look.TextMaxWidth : float.PositiveInfinity, Children = [.. text],
        };
        if (floating) return Form(new BoxEl { Key = "dj.hero.wide", Direction = 0, MinWidth = 0f, Children = [column] });
        // Fluent: the orb's slot is the page's lead (on the gutter, the title past it), so it carries the title key the guide reads.
        Element lead = new BoxEl { Key = look.TitleKey.Length > 0 ? look.TitleKey : "dj.hero.lead", Shrink = 0f, Children = [orb] };
        return Form(new BoxEl
        {
            Key = "dj.hero.wide", Direction = 0, Gap = look.HeroGap, AlignItems = FlexAlign.Start, MinWidth = 0f,
            Children = look.OrbTrails ? [column, lead] : [lead, column],
        });
    }

    /// <summary>The hero in its form (side by side, or stacked at Compact): a keyed child of a slot, so the form change at a tier edge is a
    /// declared cross-fade (<see cref="D.FormSwap"/>) and the slot's height eases; within a form a crossing only re-flows it.</summary>
    static BoxEl Form(BoxEl form)
        => new()
        {
            Key = D.HeroKey, ZStack = true, MinWidth = 0f, Layout = D.TierMove,
            Children = [form with { Enter = D.FormSwap, Exit = D.FormSwap, Layout = D.TierMove }],
        };

    // ── the orb (Effects board 1) ──

    /// <summary>Metro's orb, floating at the page's top end over the title's row.</summary>
    static Element FloatingOrb(IDjPageHost host, CommonDjLook look, DjPhase phase, bool moving)
        => new BoxEl
        {
            Key = "dj.orb.float", AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.End, Margin = new Edges4(0f, look.OrbTop, look.OrbEnd, 0f),
            Children = [Orb(host, look, phase, moving)],
        };

    /// <summary>The DJ's presence: its own three colours on a disc, breathing; its reach follows the output level; it swells while the DJ
    /// talks and contracts once when it switches. Its glow follows the state and the level; two rings pulse while it talks.</summary>
    static Element Orb(IDjPageHost host, CommonDjLook look, DjPhase phase, bool moving)
    {
        float size = look.Orb, slot = look.OrbSlot;
        ImmutableArray<ColorF> c = host.Colors;
        ColorF top = c.Length > 0 ? c[0] : Tok.AccentDefault, mid = c.Length > 1 ? c[1] : top, bottom = c.Length > 2 ? c[2] : mid;
        bool live = phase is DjPhase.Talking or DjPhase.Playing or DjPhase.Switching;
        bool talking = phase == DjPhase.Talking;
        bool still = phase is DjPhase.Unavailable or DjPhase.Offline;

        var disc = new BoxEl
        {
            Width = size, Height = size, ZStack = true, Corners = CornerRadius4.All(size / 2f), HitTestVisible = false,
            BorderWidth = 1f, BorderColor = D.White(D.OrbEdgeAlpha),
            // The halo: a soft light of the DJ's middle colour round the disc (it breathes and swells with it).
            Shadow = new ShadowSpec(size * D.HaloBlur, 0f, 0f, mid with { A = D.HaloAlpha }),
            Gradient = GradientDown(new GradientStop(0f, top), new GradientStop(0.46f, mid), new GradientStop(1f, bottom)),
            Children =
            [
                new BoxEl
                {
                    Width = size, Height = size, Corners = CornerRadius4.All(size / 2f),
                    Gradient = RadialGradient(new Point2(0.5f, D.DeepY), new Point2(D.DeepReach, D.DeepReach),
                        new GradientStop(0f, D.Deep(D.DeepAlpha)), new GradientStop(1f, D.Deep(0f))),
                },
                new BoxEl
                {
                    Width = size, Height = size, Corners = CornerRadius4.All(size / 2f),
                    Gradient = RadialGradient(new Point2(0.5f, D.HighlightY), new Point2(D.HighlightReach, D.HighlightReach),
                        new GradientStop(0f, D.White(D.HighlightAlpha)), new GradientStop(1f, D.White(0f))),
                },
                new BoxEl
                {
                    Width = size * D.InnerRing, Height = size * D.InnerRing, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center,
                    Corners = CornerRadius4.All(size * D.InnerRing / 2f), BorderWidth = 1f, BorderColor = D.White(D.InnerRingAlpha),
                },
            ],
        };
        // The level's reach (innermost), the breath, then the state's swell (outermost): each its own node.
        Element reach = CommonDjFx.Drive(new BoxEl { Key = "dj.orb.reach", Children = [disc] }, AnimChannel.ScaleX, CommonDjFx.Reach, host.Level,
            moving && live, 1f, AnimChannel.ScaleY);
        Element breath = CommonDjFx.Loop(new BoxEl { Key = "dj.orb.breath", Children = [reach] }, AnimChannel.ScaleX, CommonDjFx.Breath, D.BreathMs,
            moving && !still, 1f, AnimChannel.ScaleY);
        float swell = talking ? D.TalkScale : phase == DjPhase.Switching ? D.SwitchScale : 1f;
        Element body = CommonDjFx.Toward(new BoxEl
        {
            Key = "dj.orb.swell", Children = [breath], AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center,
        }, AnimChannel.ScaleX, swell, D.StateMs, AnimChannel.ScaleY);

        float glowSize = size * D.GlowSpan;
        float glowAlpha = still ? 0f : talking ? D.GlowTalk : phase == DjPhase.Switching ? D.GlowSwitch : D.GlowRest;
        var glowBox = new BoxEl
        {
            Width = glowSize, Height = glowSize, HitTestVisible = false,
            Gradient = RadialGradient(new GradientStop(0f, mid with { A = 0.3f }), new GradientStop(0.6f, bottom with { A = 0.1f }), new GradientStop(1f, bottom with { A = 0f })),
        };
        Element glowLevel = CommonDjFx.Drive(new BoxEl { Key = "dj.orb.glow.level", Children = [glowBox] }, AnimChannel.Opacity, CommonDjFx.GlowLevel,
            host.Level, moving && live, 1f);
        Element glow = CommonDjFx.Toward(new BoxEl
        {
            Key = "dj.orb.glow", Children = [glowLevel], AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, HitTestVisible = false,
        }, AnimChannel.Opacity, glowAlpha, D.StateMs);

        Element Ring(string key, float scale, float delay) => CommonDjFx.Loop(new BoxEl
        {
            Key = key, Width = size * scale, Height = size * scale, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, HitTestVisible = false,
            Corners = CornerRadius4.All(size * scale / 2f), BorderWidth = D.RingStroke, Opacity = 0f,
            BorderColor = look.Voice == DjVoice.Metro ? D.White(D.VoiceRingAlpha) : mid with { A = 0.6f },
        }, AnimChannel.Opacity, CommonDjFx.Ripple, D.RippleMs, moving && talking, 0f, delay: delay);

        // The thin ring a little outside the disc (the concept's 216 round a 200 orb): lit while the DJ is on air; while it talks the voice
        // ring takes its place.
        Element ring = CommonDjFx.Toward(new BoxEl
        {
            Key = "dj.orb.halo", Width = size * D.VoiceRing, Height = size * D.VoiceRing, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center,
            HitTestVisible = false, Corners = CornerRadius4.All(size * D.VoiceRing / 2f), BorderWidth = 1f, BorderColor = mid with { A = D.HaloRingAlpha },
        }, AnimChannel.Opacity, still || talking ? 0f : 1f, D.StateMs);
        Element voice = CommonDjFx.Toward(new BoxEl
        {
            Key = "dj.orb.voice", Width = size * D.VoiceRing, Height = size * D.VoiceRing, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center,
            HitTestVisible = false, Corners = CornerRadius4.All(size * D.VoiceRing / 2f), BorderWidth = D.RingStroke,
            BorderColor = look.Voice == DjVoice.Metro ? Tok.AccentDefault : top with { A = D.VoiceRingAlpha },
        }, AnimChannel.Opacity, talking ? 1f : 0f, D.VoiceMs);

        string label = Loc.Get(phase switch
        {
            DjPhase.Talking => Strings.Player.DjPage.OrbTalking,
            DjPhase.Switching => Strings.Player.DjPage.OrbSwitching,
            DjPhase.Playing => Strings.Player.DjPage.OrbPlaying,
            DjPhase.Loading => Strings.Player.DjPage.OrbReady,
            _ => Strings.Player.DjPage.OrbIdle,
        });
        float rest = phase switch { DjPhase.Unavailable => D.IdleAlpha, DjPhase.Offline => D.OfflineAlpha, _ => 1f };
        return CommonDjFx.Toward(new BoxEl
        {
            Key = D.OrbKey, Width = slot, Height = slot, Shrink = 0f, ZStack = true,
            Children = [glow, Ring("dj.orb.ring.near", D.RippleNear, 0f), Ring("dj.orb.ring.far", D.RippleFar, D.RippleMs / 2f), ring, body, voice],
        }, AnimChannel.Opacity, rest, D.StateMs);
    }

    // ── the state line ──

    static Element StateLine(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase, bool moving)
    {
        bool talking = phase == DjPhase.Talking;
        string state = Loc.Get(phase switch
        {
            DjPhase.Talking => Strings.Player.DjPage.Talking,
            DjPhase.Switching => Strings.Player.DjPage.Switching,
            DjPhase.Playing => Strings.Player.DjPage.OnAir,
            DjPhase.Loading => Strings.Player.DjPage.GettingReady,
            _ => Strings.Player.DjPage.Ready,
        });
        Element mark = talking ? Meter(look, moving) : Dot(look, moving && phase is DjPhase.Playing or DjPhase.Switching);
        var kids = new List<Element>(4);
        if (look.Voice == DjVoice.Fluent)
        {
            ColorF fill = talking ? D.Green(D.PillTalk) : phase == DjPhase.Switching ? D.White(D.PillSwitch) : Tok.FillSubtleSecondary;
            kids.Add(new BoxEl
            {
                Height = D.PillHeight, MinWidth = D.PillMinWidth, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Shrink = 0f,
                Padding = new Edges4(D.PillPadX, 0f, D.PillPadX, 0f), Corners = CornerRadius4.All(D.PillRadius), Fill = fill, BrushTransitionMs = D.DissolveMs,
                Children = [mark, look.Small(state) with { Weight = 600, Color = Tok.TextPrimary, MaxLines = 1 }],
            });
            if (st.Segment.Length > 0 && look.StateChips)
                kids.Add(new BoxEl
                {
                    Height = D.PillHeight, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Padding = new Edges4(D.PillPadX, 0f, D.PillPadX, 0f),
                    Corners = CornerRadius4.All(D.ChipRadius), Fill = Tok.FillControlDefault, BorderWidth = 1f, BorderColor = Tok.StrokeControlDefault,
                    Children = [look.Small(st.Segment) with { MaxLines = 1 }],
                });
            if (look.StateChips) kids.Add(look.Small(Strings.Player.DjPage.Subtitle(host.Name)) with
            {
                Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f,
            });
        }
        else
        {
            kids.Add(mark);
            kids.Add(look.Label(state) with { Color = Tok.AccentTextPrimary, MaxLines = 1, Shrink = 0f, Case = R.Case.For(LabelKind.Label) });
            if (st.Segment.Length > 0)
                kids.Add(look.Label("· " + st.Segment) with
                {
                    Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Case = R.Case.For(LabelKind.Label),
                });
        }
        return new BoxEl
        {
            Key = D.StateKey, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Height = look.StateHeight, MinWidth = 0f, ClipToBounds = true,
            Children = [.. kids],
        };
    }

    /// <summary>The live dot: its opacity pulses while the DJ plays.</summary>
    static Element Dot(CommonDjLook look, bool run)
        => CommonDjFx.Loop(new BoxEl
        {
            Key = "dj.state.dot", Width = D.DotSize, Height = D.DotSize, Shrink = 0f, Corners = CornerRadius4.All(D.DotSize / 2f),
            Fill = look.Voice == DjVoice.Metro ? Tok.AccentDefault : D.Green(),
        }, AnimChannel.Opacity, CommonDjFx.Pulse, D.DotMs, run, 1f);

    /// <summary>The talking meter: four bars whose opacity pulses in turn (never their height: the loops move only light).</summary>
    static Element Meter(CommonDjLook look, bool run)
    {
        var bars = new Element[D.BarHeights.Length];
        ColorF ink = look.Voice == DjVoice.Metro ? Tok.AccentDefault : D.Green();
        for (int i = 0; i < bars.Length; i++)
            bars[i] = CommonDjFx.Loop(new BoxEl
            {
                Key = "dj.state.bar" + i, Width = D.BarWidth, Height = D.BarHeights[i], Shrink = 0f, Corners = CornerRadius4.All(D.BarWidth / 2f), Fill = ink,
            }, AnimChannel.Opacity, CommonDjFx.Bar, D.BarMs, run, 1f, delay: i * D.BarStagger);
        return new BoxEl { Key = "dj.state.meter", Direction = 0, AlignItems = FlexAlign.Center, Gap = D.BarWidth, Shrink = 0f, Children = bars };
    }

    // ── the caption (Effects board 3) ──

    /// <summary>The DJ's words in the reserved caption block: revealed word by word while it talks (paced over its clip, each word resolving
    /// from a blur), settled to secondary text while the song plays, "Switching it up…" while it switches; the states' message otherwise.</summary>
    static Element Caption(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase)
    {
        Element body;
        switch (phase)
        {
            case DjPhase.Loading:
                body = Message(look, Loc.Get(Strings.Player.DjPage.ReadyTitle), Loc.Get(Strings.Player.DjPage.ReadyBody), "dj.cap.ready");
                break;
            case DjPhase.Unavailable when host.StartFailed:
                body = Message(look, Loc.Get(Strings.Player.DjPage.FailedTitle), Loc.Get(Strings.Player.DjPage.FailedBody), "dj.cap.failed");
                break;
            case DjPhase.Unavailable:
                body = Message(look, Loc.Get(Strings.Player.DjPage.UnavailableTitle), Loc.Get(Strings.Player.DjPage.UnavailableBody), "dj.cap.unavailable");
                break;
            case DjPhase.Offline:
                body = Message(look, Loc.Get(Strings.Player.DjPage.OfflineTitle), Loc.Get(Strings.Player.DjPage.OfflineBody), "dj.cap.offline");
                break;
            case DjPhase.Idle:
                body = Words("dj.cap.idle", [new DjWord(host.CardWords)], look, reveal: false, 0, 0, settled: false, split: true);
                break;
            default:
            {
                bool talking = phase == DjPhase.Talking;
                Element words = st.Words.Length == 0
                    ? new BoxEl { Key = "dj.cap.none" }
                    : Words("dj.cap:" + st.CaptionKey, st.Words, look, reveal: talking, st.CaptionMs, talking ? host.CaptionElapsedMs() : 0, settled: !talking);
                bool switching = phase == DjPhase.Switching;
                float slide = look.Voice == DjVoice.Metro && switching ? D.PivotSlide : 0f;
                // The words come back only once "Switching it up…" has gone: never two lines of words on one another.
                float back = switching ? 0f : D.DissolveMs;
                Element held = CommonDjFx.Toward(new BoxEl { Key = "dj.cap.words", Direction = 1, MinWidth = 0f, Children = [words] },
                    AnimChannel.Opacity, switching ? 0f : 1f, D.WordMs, delay: back);
                Element slid = CommonDjFx.Toward(new BoxEl { Key = "dj.cap.slide", Direction = 1, MinWidth = 0f, Children = [held] },
                    AnimChannel.TranslateX, slide, D.WordMs, delay: back);
                Element note = CommonDjFx.Toward(new BoxEl
                {
                    Key = "dj.cap.switch", Direction = 1, MinWidth = 0f, HitTestVisible = false,
                    Children = [look.Caption(Loc.Get(Strings.Player.DjPage.SwitchingCaption)) with { Color = Tok.TextSecondary, MaxLines = 1, Case = R.Case.For(LabelKind.Label) }],
                }, AnimChannel.Opacity, switching ? 1f : 0f, D.DissolveMs);
                body = new BoxEl { Key = "dj.cap.live", ZStack = true, MinWidth = 0f, Children = [slid, note] };
                break;
            }
        }
        // On air the block keeps its three lines whatever the DJ says (a new narration never moves the actions); before that it hugs
        // the state's own words, and going on air eases it open (TierMove).
        bool onAir = phase is DjPhase.Talking or DjPhase.Playing or DjPhase.Switching;
        return new BoxEl
        {
            Key = D.CaptionKey, Direction = 1, Height = onAir ? look.CaptionHeight : float.NaN, MinWidth = 0f, Layout = D.TierMove,
            Margin = new Edges4(0f, look.CaptionGap, 0f, 0f),   // unclipped: the budget keeps the words inside, and the pivot slide may leave it
            Role = AutomationRole.Text,
            // One keyed child per kind of content, so a state change cross-fades in place.
            Children = [new BoxEl { Key = "dj.cap.slot", ZStack = true, MinWidth = 0f, Children = [body with { Enter = s_fade, Exit = s_fade }] }],
        };
    }

    /// <summary>A state's two lines in the caption block: its title and its body.</summary>
    static BoxEl Message(CommonDjLook look, string title, string body, string key)
        => new()
        {
            Key = key, Direction = 1, Gap = Spacing.XS, MinWidth = 0f,
            Children =
            [
                look.MessageTitle(title) with { MaxLines = 2, Wrap = TextWrap.Wrap, MinWidth = 0f, Case = R.Case.For(LabelKind.Heading) },
                look.Body(body) with { Color = Tok.TextSecondary, MaxLines = 3, Wrap = TextWrap.Wrap, MinWidth = 0f },
            ],
        };

    /// <summary>The caption's runs as one wrapping flow of word boxes. <paramref name="reveal"/>: each word resolves at its paced time
    /// (weighted by its length over <paramref name="ms"/>, less what <paramref name="elapsed"/> already spoke); the runs past the block's
    /// character budget are left out and the last shown ends on an ellipsis. <paramref name="split"/>: one plain run is split into words.</summary>
    static BoxEl Words(string key, ImmutableArray<DjWord> runs, CommonDjLook look, bool reveal, int ms, int elapsed, bool settled, bool split = false)
    {
        var words = new List<DjWord>(runs.Length + 8);
        foreach (DjWord run in runs)
        {
            if (split && run.Open is null)
                foreach (string part in run.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)) words.Add(new DjWord(part));
            else words.Add(run);
        }
        int budget = look.CaptionChars, used = 0, shown = 0, total = 0;
        foreach (DjWord w in words) total += w.Text.Length + 1;
        for (; shown < words.Count; shown++)
        {
            used += words[shown].Text.Length + 1;
            if (used > budget) break;
        }
        float pace = reveal && total > 0 ? ms * D.PaceShare / total : 0f;
        var kids = new Element[shown];
        int before = 0;
        var dynamics = MotionTokenDef.Eased(D.WordMs, Easing.FluentDecelerate, ReducedMotionPolicy.KeepFade);
        for (int i = 0; i < shown; i++)
        {
            DjWord w = words[i];
            // A run that is only punctuation (". " after a name) sits against the run before it: that one takes no space.
            bool tight = i + 1 < shown && IsPunctuation(words[i + 1].Text);
            string text = (i == shown - 1 && shown < words.Count ? w.Text + "…" : w.Text) + (tight ? "" : " ");
            ColorF ink = w.Open is not null ? Tok.AccentTextPrimary : settled ? Tok.TextSecondary : Tok.TextPrimary;
            var t = look.Caption(text) with { Color = ink, BrushTransitionMs = D.SettleMs, MaxLines = 1 };
            float delay = MathF.Max(0f, before * pace - elapsed);
            before += w.Text.Length + 1;
            var box = new BoxEl { Key = "w" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Shrink = 0f, Children = [t] };
            if (w.Open is { } open) box = box with { OnClick = open, Cursor = CursorId.Hand, Role = AutomationRole.Hyperlink};
            if (reveal && !Motion.ReducedMotion)
                box = box with { Enter = new EnterExit(Opacity: 0f, Blur: D.WordBlur, Active: true, DelayMs: delay), Transition = dynamics };
            kids[i] = box;
        }
        return new BoxEl { Key = key, Direction = 0, Wrap = true, MinWidth = 0f, AlignItems = FlexAlign.Start, Children = kids };
    }

    static bool IsPunctuation(string text)
    {
        foreach (char c in text) if (!char.IsPunctuation(c)) return false;
        return text.Length > 0;
    }

    // ── the actions (Effects board 5) ──

    static Element Actions(IDjPageHost host, CommonDjLook look, DjPhase phase, bool moving, bool canPick)
    {
        Element primary = phase switch
        {
            DjPhase.Idle => PrimaryButton(host.Start, Icons.Play, Loc.Get(Strings.Player.DjPage.Start), look, true, moving, beam: false),
            DjPhase.Offline => SecondaryButton(host.GoDownloads, Loc.Get(Strings.Player.DjPage.GoLocal), look),
            DjPhase.Unavailable when host.StartFailed => PrimaryButton(host.Start, Icons.Play, Loc.Get(Strings.Player.DjPage.TryAgain), look, true, moving, beam: false),
            DjPhase.Unavailable => new BoxEl { Key = "dj.pick.none" },
            _ => PrimaryButton(host.Pick, null, phase == DjPhase.Switching ? Loc.Get(Strings.Player.DjPage.Switching) : host.PickLabel, look,
                canPick && phase is DjPhase.Talking or DjPhase.Playing, moving && phase is DjPhase.Talking or DjPhase.Playing, beam: true),
        };
        // The DJ list's own actions (Pin, Share, Add to queue: its container menu) sit beside the button, where the concept's "⋯" is.
        bool more = look.Voice == DjVoice.Fluent && host.Menu is not null && phase is not (DjPhase.Unavailable or DjPhase.Offline);
        return new BoxEl
        {
            Key = D.ActionsKey, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Height = look.ActionsHeight, MinWidth = 0f, Layout = D.TierMove,
            Margin = new Edges4(0f, look.ActionsGap, 0f, 0f),
            Children = more ? [primary, Embed.Comp(new MoreProps(host.Menu!, look.ActionsHeight), static () => new MoreHost())] : [primary],
        };
    }

    /// <summary>"Let DJ pick" (or "Start your DJ"): Fluent's accent button with its border beam; Metro's accent disc and its label, the beam an
    /// arc round the disc.</summary>
    static Element PrimaryButton(Action press, string? glyph, string label, CommonDjLook look, bool enabled, bool beamRuns, bool beam)
    {
        float h = look.ActionsHeight;
        if (look.Voice == DjVoice.Metro)
        {
            var disc = new BoxEl
            {
                Width = h, Height = h, Shrink = 0f, ZStack = true, Corners = CornerRadius4.All(h / 2f), Fill = enabled ? Tok.AccentDefault : Tok.FillSubtleSecondary,
                BrushTransitionMs = D.DissolveMs,
                Children =
                [
                    new BoxEl
                    {
                        AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center,
                        Children = [Mark(glyph, enabled ? Tok.TextOnAccentPrimary : Tok.TextDisabled)],
                    },
                    beam ? Beam(h, h, h / 2f, 0f, beamRuns && enabled, Tok.TextPrimary) : new BoxEl(),
                ],
            };
            return new BoxEl
            {
                Key = D.PickKey, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Height = h, Shrink = 0f, OnClick = enabled ? press : null,
                Cursor = enabled ? CursorId.Hand : CursorId.Arrow, Role = AutomationRole.Button, IsEnabled = enabled,
                Fill = ColorF.Transparent, HoverFill = ColorF.Transparent, PressedFill = ColorF.Transparent,
                Children = [disc, look.Label(label) with { MaxLines = 1, Case = R.Case.For(LabelKind.Command), Color = enabled ? Tok.TextPrimary : Tok.TextDisabled }],
            };
        }
        float w = look.PickWidth;
        var button = new BoxEl
        {
            Width = w > 0f ? w : float.NaN, Height = h, Grow = w > 0f ? 0f : 1f, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Gap = Spacing.S, Padding = new Edges4(Spacing.L, 0f, Spacing.L, 0f), Corners = CornerRadius4.All(look.PickCorner),
            Fill = enabled ? Tok.AccentDefault : Tok.FillControlDefault, HoverFill = enabled ? Tok.AccentSecondary : Tok.FillControlDefault,
            PressedFill = enabled ? Tok.AccentTertiary : Tok.FillControlDefault, BorderWidth = enabled ? 0f : 1f, BorderColor = Tok.StrokeControlDefault,
            BrushTransitionMs = D.DissolveMs, OnClick = enabled ? press : null, Cursor = enabled ? CursorId.Hand : CursorId.Arrow, IsEnabled = enabled,
            Role = AutomationRole.Button,
            Children =
            [
                Mark(glyph, enabled ? Tok.TextOnAccentPrimary : Tok.TextDisabled),
                look.Label(label) with { Weight = 600, MaxLines = 1, Color = enabled ? Tok.TextOnAccentPrimary : Tok.TextDisabled, Case = R.Case.For(LabelKind.Command) },
            ],
        };
        if (!beam || w <= 0f) return button with { Key = D.PickKey };
        return new BoxEl
        {
            Key = D.PickKey, ZStack = true, Width = w, Height = h, Shrink = 0f,
            Children = [button, Beam(w + D.BeamInset * 2f, h + D.BeamInset * 2f, look.PickCorner + D.BeamInset, D.BeamInset, beamRuns && enabled, D.Green())],
        };
    }

    sealed record MoreProps(Func<ContextMenuModel?> Menu, float Size)
    {
        public bool Equals(MoreProps? o) => o is not null && Size == o.Size;
        public override int GetHashCode() => Size.GetHashCode();
    }

    static readonly ContextMenuOptions s_moreMenu = new()
    {
        PointerPlacement = FlyoutPlacement.BottomEdgeAlignedLeft,
        KeyboardPlacement = FlyoutPlacement.BottomEdgeAlignedLeft,
    };

    /// <summary>The "⋯" beside "Let DJ pick": the house icon action at the actions' height, its flyout the DJ list's menu, built at open.</summary>
    sealed class MoreHost : Component
    {
        public override Element Render()
        {
            var p = UseProps<MoreProps>();
            var overlay = UseContext(Overlay.Service);
            BoxEl button = Controls.IconAction(Icons.More, null, requestsContext: true, size: p.Size) with { Key = "dj.more" };
            if (!Controls.IsNullOverlay(overlay)) button = ContextSheets.Attach(button, overlay, p.Menu, s_moreMenu);
            return ToolTip.Wrap(button, Loc.Get(Strings.Common.More));
        }
    }

    /// <summary>A button's mark: the glyph, or (null) the DJ's sparkle.</summary>
    static Element Mark(string? glyph, ColorF ink)
        => glyph is not null
            ? Icon(glyph, Spacing.L, ink)
            : new PathEl { Geometry = D.Sparkle, Width = D.SparkleBox, Height = D.SparkleBox, ViewBoxW = D.SparkleBox, ViewBoxH = D.SparkleBox, Shrink = 0f, Fill = ink };

    static Element SecondaryButton(Action press, string label, CommonDjLook look)
    {
        float h = look.ActionsHeight;
        return new BoxEl
        {
            Key = "dj.secondary", Height = h, Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Padding = new Edges4(Spacing.L, 0f, Spacing.L, 0f),
            Corners = CornerRadius4.All(look.PickCorner), BorderWidth = 1f, BorderColor = Tok.StrokeControlDefault, OnClick = press, Cursor = CursorId.Hand,
            Role = AutomationRole.Button,
            Children = [look.Label(label) with { MaxLines = 1, Case = R.Case.For(LabelKind.Command) }],
        }.Interactive(Interaction.Control);
    }

    /// <summary>The border beam: a short light travelling round a <paramref name="w"/> × <paramref name="h"/> outline (the path traced twice and
    /// trimmed to a window that laps it), one lap per <see cref="D.BeamMs"/>; it rests (unlit) while it may not run. The outline stands
    /// <paramref name="inset"/> outside the button on every side: laid at the stack's top-left and drawn back by the inset (a layer larger
    /// than its stack is laid from the stack's start, never centred over it: a centred one sat the inset twice over to the right and below).</summary>
    static Element Beam(float w, float h, float r, float inset, bool run, ColorF ink)
    {
        // The path itself is the looping node: its two trim channels carry the light round the outline (a wrapper box has no trim).
        var path = new PathEl
        {
            Key = "dj.beam.lap", Geometry = CommonDjFx.BeamPath(w, h, r), Width = w, Height = h, ViewBoxW = w, ViewBoxH = h, Shrink = 0f, TrimMode = 1,
            TrimStart = 0f, TrimEnd = D.BeamDash / 2f, StrokeColor = ink, Stroke = new StrokeStyle(D.BeamStroke, LineCap.Round, LineJoin.Round),
        };
        return new BoxEl
        {
            Key = "dj.beam", Width = w, Height = h, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, OffsetX = -inset, OffsetY = -inset,
            HitTestVisible = false,
            Opacity = run ? D.BeamAlpha : 0f,
            Children = [CommonDjFx.Loop(path, AnimChannel.StrokeTrimStart, CommonDjFx.BeamStart, D.BeamMs, run, 0f, AnimChannel.StrokeTrimEnd, CommonDjFx.BeamEnd)],
        };
    }

    // ══ THE LOWER HALF ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    static Element Lower(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase, bool moving)
    {
        Element body = phase switch
        {
            DjPhase.Unavailable => new BoxEl { Key = "dj.lower.none" },
            DjPhase.Offline => (Earlier(st, look, phase, moving, withNow: false) ?? new BoxEl()) with { Key = "dj.lower.offline" },
            DjPhase.Loading => Ready(host, look),
            _ => Live(host, st, look, phase, moving),
        };
        return new BoxEl
        {
            Key = D.LowerKey, Direction = 1, MinWidth = 0f, Margin = new Edges4(0f, look.LowerGap, 0f, 0f), Layout = D.TierMove,
            Children = [new BoxEl { Key = "dj.lower.slot", ZStack = true, MinWidth = 0f, Children = [body with { Enter = s_fade, Exit = s_fade }] }],
        };
    }

    /// <summary>Getting ready: the live layout's own shape over a placeholder station, as flat placeholders, shown only after a second.</summary>
    static BoxEl Ready(IDjPageHost host, CommonDjLook look)
    {
        var placeholder = DjStation.Empty with
        {
            Segment = "      ", NowIndex = 1, SetSize = 5,
            Now = new DjSong("ph", "            ", "        ", ""),
            Next = [.. Enumerable.Range(0, Math.Max(1, look.NextCount)).Select(i => new DjSong("ph" + i, "          ", "      ", ""))],
            NextSegment = "        ",
        };
        var region = new SkelRegionEl(
            Pending: static () => true, Failed: static () => false, Content: () => new BoxEl(),
            ShimmerSource: () => Live(host, placeholder, look, DjPhase.Loading, moving: false),
            OnFailed: null, Reveal: SkelReveal.FadeOnly, Style: SkeletonStyle.Default, Group: null, SmoothResize: false);
        return new BoxEl
        {
            Key = "dj.lower.ready", Direction = 1, MinWidth = 0f,
            Enter = new EnterExit(Opacity: 0f, Active: true, DelayMs: Motion.ReducedMotion ? 0f : D.ReadyDelayMs),
            Children = [region],
        };
    }

    /// <summary>This set, Up next, After this set and Earlier in this set, arranged by the look's columns.</summary>
    static BoxEl Live(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase, bool moving)
    {
        bool hidden = phase == DjPhase.Switching;
        Element now = NowBlock(host, st, look, phase, moving, hidden);
        // Up next keeps its place while the DJ is on (or getting ready): its songs land in it without moving anything. Before, nothing
        // is lined up and it is not drawn (it held a heading's and four rows' worth of air under the set card).
        Element? next = phase == DjPhase.Idle && st.Next.Length == 0 && st.NextSegment.Length == 0 ? null : NextBlock(st, look, hidden);
        Element? earlier = Earlier(st, look, phase, moving, withNow: true);
        // ONE tree per voice at every tier (a crossing only re-flows it, never rebuilds it): Fluent [This set (Now playing, Up next) · Earlier],
        // Metro [Now playing · Up next · Earlier]; the record says whether they stand side by side and how wide. Side by side, a column
        // with nothing in it yet keeps its width (the set card never re-flows when Earlier fills); in one column it is left out.
        bool row = look.Columns != DjColumns.One;
        BoxEl Col(string key, float width, bool grow, params Element?[] kids)
        {
            var list = new List<Element>(kids.Length);
            foreach (Element? k in kids) if (k is not null) list.Add(k);
            return new()
            {
                Key = key, Direction = 1, MinWidth = 0f, Gap = look.BlockGap, Layout = D.TierMove, Enter = s_fade, Exit = s_fade,
                Width = row && width > 0f ? width : float.NaN, Grow = row && grow ? 1f : 0f, Shrink = row ? (grow ? 1f : 0f) : 1f, Children = [.. list],
            };
        }
        var cols = new List<Element>(3);
        if (look.Voice == DjVoice.Fluent)
        {
            cols.Add(Col("dj.col.set", 0f, true, now, next));
            if (row || earlier is not null) cols.Add(Col("dj.col.earlier", look.SideWidth, false, earlier));
        }
        else
        {
            cols.Add(Col("dj.col.now", look.NowWidth, false, now));
            if (row || next is not null) cols.Add(Col("dj.col.next", look.NextWidth, false, next));
            if (row || earlier is not null) cols.Add(Col("dj.col.earlier", 0f, true, earlier));
        }
        return new BoxEl
        {
            Key = "dj.lower.live", Direction = (byte)(row ? 0 : 1), Gap = row ? look.ColumnGap : look.BlockGap,
            AlignItems = row ? FlexAlign.Start : FlexAlign.Stretch, MinWidth = 0f, Layout = D.TierMove, Children = [.. cols],
        };
    }

    static BoxEl Heading(CommonDjLook look, string title, string meta, string key)
        => new BoxEl
        {
            Key = key, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Height = look.HeadingHeight, MinWidth = 0f,
            Children = meta.Length > 0
                ? [look.Heading(title) with { MaxLines = 1, Shrink = 0f, Case = R.Case.For(LabelKind.Heading) },
                   look.Body(meta) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f }]
                : [look.Heading(title) with { MaxLines = 1, Shrink = 1f, MinWidth = 0f, Trim = TextTrim.CharacterEllipsis, Case = R.Case.For(LabelKind.Heading) }],
        };

    // ── Now playing (with the lamp, Effects board 4) ──

    static Element NowBlock(IDjPageHost host, DjStation st, CommonDjLook look, DjPhase phase, bool moving, bool hidden)
    {
        DjSong? song = st.Now;
        bool fluent = look.Voice == DjVoice.Fluent;
        string heading = fluent ? Loc.Get(Strings.Player.DjPage.ThisSet) : Loc.Get(Strings.Player.DjPage.NowPlayingHead);
        string meta = fluent && st.Segment.Length > 0 && st.SetSize > 0 ? Strings.Player.DjPage.SetSongs(st.Segment, st.SetSize.ToString(System.Globalization.CultureInfo.CurrentCulture)) : "";
        string place = st.NowIndex > 0 && st.SetSize > 0
            ? (st.TalkingOver && fluent ? Strings.Player.DjPage.TalkingOver(st.NowIndex.ToString(System.Globalization.CultureInfo.CurrentCulture), st.SetSize.ToString(System.Globalization.CultureInfo.CurrentCulture))
                : Strings.Player.DjPage.NowPlaying(st.NowIndex.ToString(System.Globalization.CultureInfo.CurrentCulture), st.SetSize.ToString(System.Globalization.CultureInfo.CurrentCulture)))
            : song is not null ? Loc.Get(Strings.Player.DjPage.NowPlayingHead) : Loc.Get(Strings.Player.DjNotStarted);
        if (!fluent && st.Segment.Length > 0 && st.NowIndex > 0) place = st.Segment + " · " + place;

        var art = new BoxEl
        {
            Width = look.NowArt, Height = look.NowArt, Shrink = 0f, Corners = CornerRadius4.All(look.ArtCorner), ClipToBounds = true, Fill = Tok.FillSubtleSecondary,
            Children = song is { Art.Length: > 0 } ? [Image(song.Art, look.NowArt, look.NowArt, look.ArtCorner, Tok.FillSubtleSecondary)] : [],
        };
        var rail = new BoxEl
        {
            Width = look.RailWidth, Height = look.RailThickness, Shrink = 1f, MinWidth = 0f, Corners = CornerRadius4.All(look.RailThickness / 2f), Fill = D.White(D.RailTrack),
            ClipToBounds = true,
            Children =
            [
                new BoxEl
                {
                    Width = look.RailWidth, Height = look.RailThickness, Fill = Tok.AccentDefault, Corners = CornerRadius4.All(look.RailThickness / 2f),
                    Transform = Prop.Of(() => Affine2D.Scale(host.Progress(), 1f)),
                },
            ],
        };
        var time = new TextEl("") { Text = Prop.Of(() => host.Time()), Size = look.Small("").Size, Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f };
        var lines = new List<Element>(5)
        {
            look.Small(place) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f },
            Named(look.NowTitle(Line(song?.Title ?? "", 16)) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f }, song?.Name),
        };
        if (song is not null && (song.Artist.Length > 0 || song.Name is { IsLoading: true }))
        {
            var artist = Named(look.Body(Line(song.Artist, 18)) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f }, song.Name);
            lines.Add(song.OpenArtist is { } open
                ? new BoxEl { Direction = 0, MinWidth = 0f, OnClick = open, Cursor = CursorId.Hand, Role = AutomationRole.Hyperlink, Children = [artist] }
                : artist);
        }
        // Fluent: the time beside the rail; Metro: under it (the concept's "0:57 · -2:08" line).
        lines.Add(fluent
            ? new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, MinWidth = 0f, Margin = new Edges4(0f, Spacing.S, 0f, 0f), Children = [rail, time] }
            : new BoxEl { Direction = 1, Gap = Spacing.XS, MinWidth = 0f, Margin = new Edges4(0f, Spacing.M, 0f, 0f), Children = [rail, time] });
        var text = new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Justify = FlexJustify.Center, Children = [.. lines] };
        var heart = new BoxEl
        {
            Key = D.HeartKey, Width = look.ActionsHeight, Height = look.ActionsHeight, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            OnClick = song is null ? null : host.ToggleSave, Cursor = CursorId.Hand, Role = AutomationRole.Button,
            Corners = CornerRadius4.All(Radii.Control),
            Children = [Embed.Comp(new HeartProps(host.Saved), static () => new HeartGlyph())],
        }.Interactive(Interaction.Subtle);

        var content = new BoxEl
        {
            Direction = 0, Gap = Spacing.L, AlignItems = FlexAlign.Center, MinWidth = 0f, Grow = 1f,
            Padding = fluent ? Edges4.All(look.NowPad) : default,
            Children = fluent ? [art, text, heart] : [art, text],
        };
        if (song is null)
            content = new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f, Grow = 1f, Padding = fluent ? Edges4.All(look.NowPad) : default,
                Children = [look.Body(place) with { Color = Tok.TextSecondary, MaxLines = 3, Wrap = TextWrap.Wrap, MinWidth = 0f, Shrink = 1f }],
            };
        Element dissolving = Dissolve(content, "dj.now.body", hidden, look);
        // The card keeps Now playing's height while the DJ is on (or getting ready); before, it holds one line of words and hugs them.
        bool reserve = song is not null || phase is DjPhase.Talking or DjPhase.Playing or DjPhase.Switching or DjPhase.Loading;
        var card = new BoxEl
        {
            Key = D.NowKey, Direction = 0, Height = reserve ? look.NowHeight : float.NaN, MinWidth = 0f, ClipToBounds = true, Layout = D.TierMove,
            Corners = fluent ? CornerRadius4.All(look.CardCorner) : default, Fill = fluent ? Tok.FillCardDefault : ColorF.Transparent,
            BorderWidth = fluent ? 1f : 0f, BorderColor = fluent ? Tok.StrokeCardDefault : ColorF.Transparent,
            Children = [dissolving],
        };
        ImmutableArray<ColorF> dj = host.Colors;
        // The lamp hangs from the card's top edge in a slot of no height: it lights the card and never sizes it (a hugging card stays one
        // line tall; the cone reaches past it only at its resting light).
        Element block = look.Lamp
            ? new BoxEl
            {
                ZStack = true, MinWidth = 0f,
                Children =
                [
                    card,
                    new BoxEl
                    {
                        Key = "dj.lamp.slot", Height = 0f, MinWidth = 0f, AlignSelf = FlexAlign.Start, Direction = 0, Justify = FlexJustify.Center,
                        AlignItems = FlexAlign.Start, HitTestVisible = false, Children = [Lamp(look, phase, dj.Length > 1 ? dj[1] : Tok.AccentDefault)],
                    },
                ],
            }
            : card;
        return new BoxEl
        {
            Key = D.SetKey, Direction = 1, Gap = look.HeadingGap, MinWidth = 0f,
            Children = [Heading(look, heading, meta, "dj.set.head"), block],
        };
    }

    sealed record HeartProps(Func<bool> Saved);

    sealed class HeartGlyph : Component
    {
        public override Element Render()
        {
            var p = UseProps<HeartProps>();
            bool saved = p.Saved();
            return Icon(saved ? Icons.HeartFill : Icons.Heart, Spacing.L, saved ? Tok.AccentDefault : Tok.TextPrimary);
        }
    }

    /// <summary>The lamp: light falling from the hero onto the song the DJ chose (a cone in the DJ's teal under a glowing line); dim while it
    /// talks, full once the song carries the room.</summary>
    static Element Lamp(CommonDjLook look, DjPhase phase, ColorF teal)
    {
        float to = phase == DjPhase.Playing ? D.LampPlaying : phase == DjPhase.Talking ? D.LampTalking : D.LampRest;
        float half = look.LampWidth / 2f;
        ColorF mint = ColorF.Lerp(teal, D.White(1f), 0.6f);
        var lamp = new BoxEl
        {
            Key = "dj.lamp", Width = look.LampWidth, Height = look.LampThrow, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Center, HitTestVisible = false,
            ZStack = true,
            Children =
            [
                new BoxEl
                {
                    Width = look.LampWidth, Height = look.LampThrow, ClipPath = CommonDjFx.ConePath(look.LampWidth, look.LampThrow), ClipPathViewBoxW = look.LampWidth, ClipPathViewBoxH = look.LampThrow,
                    Gradient = GradientDown(new GradientStop(0f, teal with { A = D.LampCone }), new GradientStop(0.6f, teal with { A = D.ConeMid }),
                        new GradientStop(1f, teal with { A = 0f })),
                },
                new BoxEl
                {
                    Width = look.LampWidth, Height = D.LampLine, AlignSelf = FlexAlign.Start, Direction = 0,
                    Shadow = new ShadowSpec(D.LampGlow, 0f, 0f, teal with { A = D.LampGlowAlpha }),
                    Children =
                    [
                        new BoxEl { Width = half, Height = D.LampLine, Gradient = GradientRight(new GradientStop(0f, teal with { A = 0f }), new GradientStop(0.6f, teal), new GradientStop(1f, mint)) },
                        new BoxEl { Width = half, Height = D.LampLine, Gradient = GradientRight(new GradientStop(0f, mint), new GradientStop(0.4f, teal), new GradientStop(1f, teal with { A = 0f })) },
                    ],
                },
            ],
        };
        return CommonDjFx.Toward(lamp, AnimChannel.Opacity, to, D.StateMs);
    }

    /// <summary><paramref name="content"/> on its own layer, dissolving (opacity, a blur) while the DJ switches and resolving after.</summary>
    static Element Dissolve(BoxEl content, string key, bool hidden, CommonDjLook look)
    {
        float slide = look.Voice == DjVoice.Metro && hidden ? D.PartSlide : 0f;
        Element fade = CommonDjFx.Toward(new BoxEl { Key = key, Direction = 1, Grow = 1f, MinWidth = 0f, Blur = hidden && !Motion.ReducedMotion ? D.DissolveBlur : 0f,
            Children = [content] }, AnimChannel.Opacity, hidden ? 0f : 1f, D.DissolveMs);
        return CommonDjFx.Toward(new BoxEl { Key = key + ".slide", Direction = 1, Grow = 1f, MinWidth = 0f, Children = [fade] }, AnimChannel.TranslateX, slide, D.DissolveMs);
    }

    // ── Up next and After this set ──

    static Element NextBlock(DjStation st, CommonDjLook look, bool hidden)
    {
        bool fluent = look.Voice == DjVoice.Fluent;
        int count = Math.Min(st.Next.Length, look.NextCount);
        var items = new Element[look.NextCount];
        for (int i = 0; i < look.NextCount; i++)
            items[i] = i < count ? NextItem(st.Next[i], i, st.NowIndex, look) : NextSlot(new BoxEl { Key = "dj.next.gap" + i, Height = look.NextItemHeight, MinWidth = 0f }, look);
        var list = new BoxEl
        {
            Direction = (byte)(look.NextTiles ? 0 : 1), Gap = look.NextGap, MinWidth = 0f,
            Children = items,
        };
        Element body = Dissolve(list, "dj.next.body", hidden, look);
        var kids = new List<Element>(3)
        {
            // The heading keeps its line while the set is not known yet (nothing moves when it arrives); it reads only once there are songs.
            (fluent ? new BoxEl { Key = "dj.next.head", MinWidth = 0f, Children = [look.Body(Loc.Get(Strings.Player.DjPage.UpNext)) with { Weight = 600, MaxLines = 1, Case = R.Case.For(LabelKind.Heading) }] }
                    : Heading(look, Loc.Get(Strings.Player.DjPage.UpNextHead), "", "dj.next.head")) with { Opacity = count > 0 ? 1f : 0f },
            body,
        };
        if (st.NextSegment.Length > 0)
            kids.Add(new BoxEl
            {
                Key = D.AfterKey, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f,
                Children =
                [
                    look.Small(Loc.Get(Strings.Player.DjPage.AfterSet)) with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f, Case = R.Case.For(LabelKind.Label) },
                    look.Small("›") with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                    look.Body(st.NextSegment) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Case = R.Case.For(LabelKind.Label) },
                ],
            });
        return new BoxEl { Key = D.NextKey, Direction = 1, Gap = look.HeadingGap, MinWidth = 0f, Children = [.. kids] };
    }

    static Element NextItem(DjSong song, int i, int nowIndex, CommonDjLook look)
    {
        bool metro = look.Voice == DjVoice.Metro;
        var title = Named(look.SongTitle(Line(song.Title)) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f }, song.Name);
        var artist = Named(look.Small(Line(song.Artist, 10)) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f }, song.Name);
        Element lead = metro
            ? look.Numeral((nowIndex + i + 1).ToString(System.Globalization.CultureInfo.CurrentCulture)) with { Color = Tok.TextTertiary, MaxLines = 1, Width = look.NextArt, Shrink = 0f }
            : new BoxEl
            {
                Width = look.NextArt, Height = look.NextArt, Shrink = 0f, Corners = CornerRadius4.All(look.ArtCorner), ClipToBounds = true, Fill = Tok.FillSubtleSecondary,
                Children = song.Art.Length > 0 ? [Image(song.Art, look.NextArt, look.NextArt, look.ArtCorner, Tok.FillSubtleSecondary)] : [],
            };
        Element words = metro
            ? new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Grow = 1f, Shrink = 1f, MinWidth = 0f,
                Children = [new BoxEl { Shrink = 0f, MinWidth = 0f, MaxWidth = look.NextItemWidth * 0.6f, Children = [title] }, new BoxEl { Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [artist] }],
            }
            : new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [title, artist] };
        return NextSlot(new BoxEl
        {
            Key = "dj.next." + song.Key, Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, Height = look.NextItemHeight, MinWidth = 0f,
            OnClick = song.Play, Cursor = song.Play is null ? CursorId.Arrow : CursorId.Hand,
            Role = AutomationRole.Button, Corners = CornerRadius4.All(look.ArtCorner),
            Layout = LayoutTransition.Slide, Enter = s_fade, Exit = s_fade,
            Children = [lead, words],
        }.Interactive(Interaction.Subtle), look);
    }

    /// <summary>An Up next tile's share of its row (tiles: the row's width in equal parts, never a fixed width that leaves the rest of the
    /// row empty; rows: the full width).</summary>
    static BoxEl NextSlot(BoxEl item, CommonDjLook look)
        => look.NextTiles ? item with { Width = 0f, Grow = 1f, Shrink = 1f, MaxWidth = look.NextItemWidth * 2f } : item with { Shrink = 0f };

    /// <summary>A song's name line: while its name is loading (<paramref name="name"/> Pending) a shimmer of the line at its loaded size,
    /// revealed in place when the name lands.</summary>
    static Element Named(TextEl line, Loadable<bool>? name)
        => name is null ? line : new BoxEl { Direction = 1, MinWidth = 0f, Shrink = 1f, ClipToBounds = true, Children = [line.Pending(name)] };   // the bar stays in its tile

    /// <summary>A name line's words: while there are none yet, figure spaces about a name's length, so the line keeps its height and its
    /// shimmer bar a name's width (then the name).</summary>
    static string Line(string text, int placeholder = 14) => text.Length > 0 ? text : new string(' ', placeholder);

    // ── Earlier in this set ──

    /// <summary>Earlier in this set: the sets heard today and the one on air. Null when there is none yet (an empty heading is no section).</summary>
    static BoxEl? Earlier(DjStation st, CommonDjLook look, DjPhase phase, bool moving, bool withNow)
    {
        bool fluent = look.Voice == DjVoice.Fluent;
        var rows = new List<Element>(st.Earlier.Length + 1);
        foreach (DjEarlier e in st.Earlier) rows.Add(EarlierRow(e, look));
        if (withNow && st.Segment.Length > 0) rows.Add(NowRow(st, look, moving && phase is DjPhase.Playing or DjPhase.Talking));
        if (rows.Count == 0) return null;
        var kids = new List<Element>(2)
        {
            Heading(look, Loc.Get(fluent ? Strings.Player.DjPage.Earlier : Strings.Player.DjPage.EarlierHead), fluent ? Loc.Get(Strings.Player.DjPage.Today) : "", "dj.earlier.head"),
        };
        kids.Add(new BoxEl
        {
            Key = "dj.earlier.rows", Direction = 1, MinWidth = 0f, Animate = Design.Reveal.Resize,
            Children = [.. rows],
        });
        return new BoxEl { Key = D.EarlierKey, Direction = 1, Gap = look.HeadingGap, MinWidth = 0f, Children = [.. kids] };
    }

    static Element EarlierRow(DjEarlier e, CommonDjLook look)
    {
        bool fluent = look.Voice == DjVoice.Fluent;
        var text = new List<Element>(3);
        if (fluent)
        {
            text.Add(new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, MinWidth = 0f,
                Children =
                [
                    look.Small(e.Time) with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                    look.Body(e.Label) with { Weight = 600, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                ],
            });
            if (e.Quote.Length > 0) text.Add(look.Small(e.Quote) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f });
            if (e.Arts.Length > 0)
            {
                var arts = new Element[e.Arts.Length];
                for (int k = 0; k < arts.Length; k++) arts[k] = Image(e.Arts[k], look.EarlierArt, look.EarlierArt, look.ArtCorner / 2f, Tok.FillSubtleSecondary);
                text.Add(new BoxEl { Direction = 0, Gap = Spacing.XS, Margin = new Edges4(0f, Spacing.XS, 0f, 0f), Children = arts });
            }
            return new BoxEl
            {
                Key = "dj.earlier." + e.Key, Direction = 0, Height = look.EarlierRow, MinWidth = 0f, ClipToBounds = true, Enter = s_fade, Layout = LayoutTransition.Slide,
                Children =
                [
                    TimelineMark(look, false, false),
                    new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [.. text] },
                ],
            };
        }
        text.Add(look.Body(e.Label) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Case = R.Case.For(LabelKind.Label) });
        if (e.Quote.Length > 0) text.Add(look.Small(e.Quote) with { Color = Tok.TextSecondary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f });
        return new BoxEl
        {
            Key = "dj.earlier." + e.Key, Direction = 0, Gap = Spacing.M, Height = look.EarlierRow, MinWidth = 0f, ClipToBounds = true, AlignItems = FlexAlign.Start,
            Enter = s_fade, Layout = LayoutTransition.Slide,
            Children =
            [
                look.Numeral(e.Time) with { Color = Tok.TextTertiary, MaxLines = 1, Width = look.NextArt * 1.8f, Shrink = 0f },
                new BoxEl { Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = [.. text] },
            ],
        };
    }

    static Element NowRow(DjStation st, CommonDjLook look, bool run)
    {
        if (look.Voice == DjVoice.Fluent)
            return new BoxEl
            {
                Key = "dj.earlier.now", Direction = 0, Height = look.EarlierNow, MinWidth = 0f, Layout = LayoutTransition.Slide,
                Children =
                [
                    TimelineMark(look, true, run),
                    new BoxEl
                    {
                        Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Grow = 1f, Shrink = 1f, MinWidth = 0f, AlignSelf = FlexAlign.Start,
                        Children =
                        [
                            look.Small(Loc.Get(Strings.Player.DjPage.Now)) with { Color = Tok.TextSecondary, MaxLines = 1, Shrink = 0f },
                            look.Body(st.Segment) with { Weight = 600, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f },
                        ],
                    },
                ],
            };
        return new BoxEl
        {
            Key = "dj.earlier.now", Direction = 0, Gap = Spacing.M, Height = look.EarlierNow, AlignItems = FlexAlign.Center, MinWidth = 0f, Layout = LayoutTransition.Slide,
            Children =
            [
                look.Numeral(Loc.Get(Strings.Player.DjPage.Now)) with { Color = Tok.AccentTextPrimary, MaxLines = 1, Width = look.NextArt * 1.8f, Shrink = 0f, Case = R.Case.For(LabelKind.Label) },
                look.Body(st.Segment) with { Color = Tok.AccentTextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, Shrink = 1f, MinWidth = 0f, Case = R.Case.For(LabelKind.Label) },
            ],
        };
    }

    /// <summary>The timeline's rule and dot (Fluent): a hollow dot for a set heard, the DJ's green pulsing for Now.</summary>
    static Element TimelineMark(CommonDjLook look, bool now, bool run)
    {
        BoxEl dot = new()
        {
            Key = now ? "dj.timeline.now" : null, Width = D.TimelineDot, Height = D.TimelineDot, Corners = CornerRadius4.All(D.TimelineDot / 2f),
            Fill = now ? D.Green() : Tok.FillSolidBase, BorderWidth = now ? 0f : 1f, BorderColor = Tok.TextTertiary, Margin = new Edges4(0f, Spacing.XS, 0f, 0f),
        };
        Element mark = now ? CommonDjFx.Loop(dot, AnimChannel.Opacity, CommonDjFx.Pulse, D.DotMs, run, 1f) : dot;
        return new BoxEl
        {
            Width = D.TimelineInset, Shrink = 0f, ZStack = true, AlignSelf = FlexAlign.Stretch,
            Children = now
                ? [mark]
                : [new BoxEl { Width = D.TimelineRule, Fill = D.White(D.TimelineRuleAlpha), AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Start,
                       Margin = new Edges4((D.TimelineDot - D.TimelineRule) / 2f, 0f, 0f, 0f) }, mark],
        };
    }
}
