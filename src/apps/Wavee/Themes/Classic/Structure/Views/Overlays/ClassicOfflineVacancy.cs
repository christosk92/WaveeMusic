// ── Themes/Classic/Structure/Views/Overlays/ClassicOfflineVacancy.cs — Classic's `Overlay.OfflineVacancy` (tuned Classic X1) ───────────
//
// The offline voice of a page that has NOTHING saved (board C-Offline, OfflineVacancies; offline plan 10.7): the page's error vacancy speaks it
// while the shell's strip is up (the core decides: `Shell.FrameRules.VoiceNow`). A page with its content saved keeps its rows under the strip
// instead. The title follows the state ("You're offline", "Network sign-in needed", "Can't reach {provider}", "Offline mode is on") as a BIND, so
// the vacancy stays mounted while the state moves; the sentence and the way out are the route's (the core's). The strip owns Retry, so while it
// is up the core passes none and the vacancy offers navigation only.
//
//   centred column  gap 4, lifted 120 above the centre
//   ├─ the cloud-off glyph, 40, tertiary
//   ├─ "You're offline"                                            the page-hero rung (28/36/600), 12 below the glyph
//   ├─ "<Page> isn't saved on this PC yet. …"                      the metadata rung, at most 360 wide, wrapping
//   └─ [ Go online ] [ Retry ]  Go to Your Library | Open local files   Offline mode's accent (only in the mode), the standard button (none while the
//                                                                       strip is up) and a link, 12 apart, 16 below

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.Classic;

/// <summary>Wavee Classic's offline vacancy.</summary>
internal static class ClassicOfflineVacancy
{
    /// <summary>The registered template of <see cref="ViewKeys.OverlayOfflineVacancy"/>.</summary>
    public static Element Template(OfflineVacancyProps props, in ViewContext ctx)
    {
        var facts = ctx.Tier();
        var tier = ClassicOverlayTiers.For(facts.Window);
        bool glyph = ClassicOverlayTiers.VacancyShowsGlyph(facts.Height);   // a Short window gives the decoration up: the words and the actions fit its 210 DIP
        string caption = props.Body ?? (props.Page.Length > 0 ? Strings.Common.OfflineNeeds(props.Page) : Loc.Get(Strings.Common.OfflineNeedsAny));
        Prop<string> title = props.Title is { } bound ? Prop.Of(bound) : Loc.Get(Strings.Common.OfflineTitle);
        var kids = new List<Element>(4);
        if (glyph) kids.Add(Icon(ClassicOverlayRules.OfflineGlyph, ClassicOverlayRules.OfflineVacancyGlyph, Tok.TextTertiary));
        kids.AddRange(new Element[]
        {
            // Compact (board C-Offline-Compact): the 20/28 rung, not the page hero.
            (tier.VacancyQuietTitle ? Subtitle("") : R.Type.PageHero("")) with
            {
                Text = title, Wrap = TextWrap.Wrap, Margin = new Edges4(0f, glyph ? ClassicOverlayRules.OfflineVacancyTitleTop : 0f, 0f, 0f),
            },
            R.Type.TrackMeta(caption) with { Wrap = TextWrap.Wrap, MaxWidth = ClassicOverlayRules.OfflineVacancyCaptionMaxW },
        });

        // The actions: one row at the standard bands; a column of 40-tall targets at Compact (Retry at least 120 wide, the link a full-height tap area).
        float target = tier.VacancyActionHeight;
        var actions = new List<Element>(3);
        // Offline mode's first action (offline plan 10.7, board OfflineVacancies: the accent "Go online" before the way out), shown while the state is the
        // mode: a bound Visible, as the vacancy stays mounted while the state moves.
        if (props is { OnGoOnline: { } goOnline, GoOnlineLabel: { } goLabel })
        {
            var on = Button.Accent(goLabel, goOnline);
            on = target > 0f ? on with { MinWidth = ClassicOverlayRules.OfflineVacancyRetryMinW, Height = target, MinHeight = target, Justify = FlexJustify.Center } : on;
            actions.Add(on with { Key = "offline-vacancy:go-online", Visible = props.GoOnlineShown is { } shown ? Prop.Of(shown) : true });
        }
        if (props.OnRetry is not null)
        {
            var retry = Button.Standard(Loc.Get(Strings.Common.Retry), props.OnRetry);
            actions.Add(target > 0f ? retry with { MinWidth = ClassicOverlayRules.OfflineVacancyRetryMinW, Height = target, MinHeight = target, Justify = FlexJustify.Center } : retry);
        }
        (string Label, Action Go)? way = props is { OnAction: { } go, ActionLabel: { } label } ? (label, go)
            : props.GoToLibrary is { } lib ? (Loc.Get(Strings.Common.GoToLibrary), lib) : null;
        if (way is { } w)
        {
            var link = HyperlinkButton.Create(w.Label, w.Go);
            actions.Add(target > 0f ? link with { MinHeight = target, Justify = FlexJustify.Center, AlignItems = FlexAlign.Center } : link);
        }
        if (actions.Count > 0)
            kids.Add(new BoxEl
            {
                Key = "offline-vacancy:actions",
                Direction = tier.VacancyActionsStack ? (byte)1 : (byte)0, AlignItems = FlexAlign.Center,
                Gap = tier.VacancyActionsStack ? ClassicOverlayRules.OfflineVacancyStackGap : ClassicOverlayRules.OfflineVacancyActionsGap,
                Margin = new Edges4(0f, ClassicOverlayRules.OfflineVacancyActionsTop, 0f, 0f),
                Children = actions.ToArray(),
            });

        return new BoxEl
        {
            Key = "offline-vacancy",
            Direction = 1, Grow = 1f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Gap = ClassicOverlayRules.OfflineVacancyGap,
            Padding = new Edges4(tier.VacancyPadX, 0f, tier.VacancyPadX, tier.VacancyLiftAt(facts.Height)),
            Children = kids.ToArray(),
        };
    }
}
