// ── Themes/WinUi/Structure/Views/Detail/WinUiDetailHero.cs — WinUI's detail hero, its sticky bar and its loading band (themes plan 6.2; P6 W6a) ──────────
//
// `Detail.Hero` is item 0 of the core's vertical list: a plain box the table pins with `Sticky(0)` and collapses with `Collapse` around the view this file draws.
// The view draws ONE page identity in two places, and the scroll takes its pieces from the one to the other (`CommonShyTravel`):
//
//   · THE EXPANDED HERO (boards W-Album, -Small, -Huge, -Huge4K): the cover (r8, the card shadow) beside the words, grown to their height
//     (WinUiHeroBalance: the owner's "so ugly the space below the image", 2026-11-29), bottom-aligned while they fit beside it: the eyebrow,
//     the title (Title Large 40/52), the billed artists with their avatars and the meta on one line, the action row; under it the table's own list bar (Find,
//     the order, Filter, Select). The action row is one row: it folds into its "..." rather than wrapping. A SHORT window (under 720 tall, W-Shell-Short) draws the short form: a 104 cover, the title 28/36, no eyebrow.
//     AT COMPACT, in a window of any height, the cover BLEEDS (owner, 2026-12-31; `WinUiDetailBleed.cs`): it lies behind the words, edge to edge, and melts into the page under
//     them. They start at the gutter: the title, a list's description, one line of facts with what the eyebrow says elsewhere in it, the actions.
//   · THE STICKY BAR (W-Shell-Short): 48 tall, once the hero has collapsed: a 32 cover, the title over the byline and the page's own buttons, over the
//     window's own ground (NO PLATE: the rows are cut under it, so nothing needs hiding; owner, 2026-11-18) with a hairline under it. The core's collapse distance is the hero's measured height less these 48 (`DetailTierLayout.BandHeight`): over it the cover
//     shrinks into the bar's (one that bleeds goes up with the page, and the bar's fades in), the title and the facts become its two lines and the buttons slide to its
//     end (owner, 2026-12-30: the Record Room's shy header).
//     It takes hits only once the table's chrome has stuck (the engaged edge, `CompactInteractive`).
//
// The numbers are `WinUiDetailRules` and the tier's `WinUiDetailTier`; the form (tall, short, bleeding) is the tier's and the window's height (`TierFacts.Height`).
// LOADING: the hero list has no loading band (audit B7 r2); while the page's header is unread the hero shimmers its words in place (`SkeletonWords`: the same
// rows at the same sizes, unfilled) beside the real cover and list bar, and the header's landing eases the hero's height, the rows riding it.

using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Effects;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using HeroParts = Wavee.Detail.HeroParts;
using ShyRules = Wavee.Themes.Common.CommonShyHeaderRules;
using VerticalLayout = Wavee.Detail.VerticalLayout;
using VerticalSpec = Wavee.Detail.VerticalSpec;

namespace Wavee.Themes.WinUi;

internal static partial class WinUiDetailFrame
{
    // ══ 1. THE HERO ═════════════════════════════════════════════════════════════════════════════════════════════════════════

    static readonly LayoutTransition HeroGeometryMotion = new(
        TransitionChannels.Bounds, TransitionDynamics.Tween(280f, Easing.SmoothOut), SizeMode.ScaleCorrect);

    static readonly LayoutTransition HeroReflowMotion = new(
        TransitionChannels.Position | TransitionChannels.Size, TransitionDynamics.Tween(280f, Easing.SmoothOut), SizeMode.Reveal);

    /// <summary>The expanded hero's height across a tier crossing (the short form under 720 tall, a wider window's larger cover): it eases through REAL
    /// layout, so the list rows under the hero (the table hosts it as its item 0) ride it frame by frame instead of stepping the whole change at once.</summary>
    static readonly LayoutTransition HeroHeightMotion = new(
        TransitionChannels.Size, TransitionDynamics.Tween(280f, Easing.SmoothOut), Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

    /// <summary>A part that glides in place alone: how far a bleeding cover stands above the page's top (it goes by the hero's height, and glides with it), the words' column
    /// (<see cref="Words"/>), and a row of the hero while the page is scrolled (<see cref="Arranges"/>).</summary>
    static readonly LayoutTransition HeroPlaceMotion = new(TransitionChannels.Position, TransitionDynamics.Tween(280f, Easing.SmoothOut));

    /// <summary>How a row of the hero goes over to another arrangement. Its size is a clip that eases, so while the pieces are on their ways into the bar, outside their rows, it
    /// glides in place alone; once they stand in the bar it does not glide at all.</summary>
    static LayoutTransition? Arranges(ShyStage stage) => stage.Pinned ? null : stage.UnderWay ? HeroPlaceMotion : HeroReflowMotion;

    /// <summary>The hero's style, as the table reads it (<see cref="StyleKeys.DetailHero"/>): no loading band (the words shimmer in place, audit B7 r2); the
    /// list's page inset eases through real layout when a tier changes it (audit B9: the rows, the chrome and the tail ride it instead of stepping).</summary>
    public static readonly DetailHeroStyle HeroStyle = new() { InsetMotion = WinUiDiscoveryMotion.WidthReflow };

    /// <summary>The registered template of <see cref="ViewKeys.DetailHero"/>.</summary>
    public static Element HeroTemplate(DetailHeroProps p, in ViewContext ctx) => Embed.Comp(p, static () => new HeroHost());

    /// <summary>The hero host: the expanded presentation and the stuck bar.</summary>
    sealed class HeroHost : Component, IPropsHost
    {
        DetailHeroProps? _latest;
        readonly Signal<DetailHeroProps?> _props = new(null);
        readonly Action<RectF> _measure;
        readonly Func<bool> _headerPending;
        float _lastMeasuredH;
        Detail.HeldLines _held;
        // THE BALANCE AND THE FOLD (WinUiHeroBalance): the switches' last answers (a roomier form comes back only past its hold), the title's line breaks
        // per size (probed once per title), the labels' probed widths, and the probe's seam.
        bool _stepped;
        int _fold = -1;
        bool _bled, _swapped;
        // What a bleeding head's facts line has left out for want of room (KindOf): how many of the eyebrow's words, and an own list's "Saved".
        int _cut;
        bool _chipOut;
        InputHooks? _hooks;
        Func<float, float, int>? _linesAt;
        // Whose facts line the last render drew, and did it stand without names (the ones that come now join it: Facts)?
        EntityUri _factsOf;
        bool _nameless;
        readonly TitleBreaks _large = new(), _step = new();
        readonly Dictionary<string, float> _labelW = new(StringComparer.Ordinal);
        // The travel into the bar: the pieces' boxes and their ways. The table pins and collapses the hero itself.
        readonly ShyStage _stage = new();
        readonly Action<bool> _reopenCover;

        public HeroHost()
        {
            _measure = Measure;
            _reopenCover = CommonShyHeader.Reopen(() => _stage.Gone.Peek(), () => Context.Scene, () => _hooks, _stage.ToTop);
            // The words' loading gate: the page's header has not answered (reading the props signal subscribes the region's effect to the next push).
            _headerPending = () => _props.Value?.Spec.Identity.HeaderPending ?? false;
        }

        public void ApplyProps(object props)
        {
            _latest = (DetailHeroProps)props;
            _props.Value = _latest;
        }

        void Measure(RectF r)
        {
            if (r.H <= 1f) return;
            _stage.Grows(r.H);
            if (MathF.Abs(r.H - _lastMeasuredH) <= 1f) return;
            _lastMeasuredH = r.H;
            _latest?.Parts.OnHeroMeasured?.Invoke(r.H);   // the table republishes its collapse height
        }

        public override Element Render()
        {
            _ = _props.Value;
            // The tiers this hero is drawn in (its root's facts), never the process's last window.
            var tiers = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
            var p = _latest!;
            var spec = p.Spec;
            var parts = p.Parts;
            var id = spec.Identity;
            var tier = WinUiDetailTiers.Of(in tiers);
            var form = WinUiDetailTiers.HeroOf(in tiers);
            bool rendered = WinUiDetailRules.Rendered(Context);
            float inset = tier.InsetX;
            bool compactCanHit = parts.CompactInteractive.Value;   // subscribe: the stuck edge moves input ownership
            float availW = parts.ColumnWidth > 0f ? parts.ColumnWidth : VerticalLayout.FallbackW;
            float row = MathF.Max(0f, availW - 2f * inset);
            _hooks = UseContext(InputHooks.Current);   // the probe's seam (the host's fonts and strings)
            var foldParts = FoldParts(spec, tier);
            // The cover behind the words (Compact): where they start. The window's height is read live (the tiers keep the one of their last crossing), and only a height that
            // changes the picture's room draws the hero again.
            var window = UseContextSignal(Viewport.Size);
            var shortBy = UseComputed(() => WinUiCoverBleed.ShortBy(window.Value.Height));
            float room = form.Bleeds ? WinUiCoverBleed.RoomOf(availW, shortBy.Value) : 0f;

            // ── the words' column, row by row (each keyed; a late row fades up, every row FLIPs) ──
            float avatar = form.AvatarFor(id.Kind);
            var rows = new List<Element>(6);
            string description = HomeCards.PlainText(id.DescriptionHtml);
            // How far the cover may sink beside words taller than it: the eyebrow's row (the cover's top no lower than the title's; Compose).
            string eyebrow = form.Eyebrow ? EyebrowOf(id, form, description) : "";
            _held.Note(id);
            float eyebrowH = eyebrow.Length > 0 || form.Eyebrow && _held.Eyebrow ? (ChipRow(id, spec.Config) ? form.ChipHeight : form.EyebrowLine) : 0f;
            float hang = eyebrowH > 0f ? eyebrowH + form.InfoGap : 0f;
            bool hasDescription = form.Description && id.Kind == DetailKind.Playlist
                && (id.EditableMetadata && spec.Slots.Description is not null || description.Length > 0);
            var faces = FacesOf(id);
            // A bleeding head says what the eyebrow says elsewhere in its one line of facts, and an own list's "Saved" at the end of it.
            bool chips = form.Bleeds && ChipRow(id, spec.Config);
            string kind = form.Bleeds ? KindOf(id, faces, avatar, row, ref chips) : "";
            Element? chip = chips ? WinUiDetailKit.SavedMark(WinUiDetailKit.SaveTargetOf(id).Text, form.ChipHeight) : null;
            bool settled = !id.MetaSettling && !id.MetaLoading && !(form.Bleeds && id.EyebrowLoading);
            bool hasFacts = faces is { Count: > 0 } || id.MetaLoading || id.Meta is { Length: > 0 } || kind.Length > 0 || spec.Slots.Status is not null;
            bool joins = faces is { Count: > 0 } && _nameless && _factsOf.Equals(id.Subject);
            (_factsOf, _nameless) = (id.Subject, id.MetaStands && faces is not { Count: > 0 });
            bool pulses = Pulses(spec);

            // ── THE BALANCE (WinUiHeroBalance): the cover grows to the words' height and the title steps down the ramp where it needs a third line; THE FOLD:
            // the action row stays one row, folding Share, then the words, then Tune into the "..." as its measure narrows ──
            var balance = form.Bleeds
                ? new WinUiHeroBalance.Result(form.Cover, form.TitleSize, form.TitleLine, 1, 0f, false)
                : WinUiHeroBalance.Solve(form, row, new WinUiHeroBalance.Rows(eyebrowH, hasDescription ? WinUiDetailRules.DescriptionLine : 0f,
                    hasFacts ? form.FactsRow(avatar) : 0f, pulses ? Controls.FlipCompactRowHeight : 0f, form.ActionTop + tier.Target),
                    _linesAt ??= LinesAt, _stepped);
            _stepped = balance.Stepped;
            float measure = form.Bleeds ? row : MathF.Max(0f, row - balance.Cover - form.Gap);
            if (_bled != form.Bleeds) { _swapped |= rendered; _fold = -1; _bled = form.Bleeds; }
            _fold = WinUiHeroBalance.Choose(in foldParts, measure, worded: !form.Bleeds, _fold);
            var fold = WinUiHeroBalance.Forms(!form.Bleeds)[_fold];

            // ── THE TRAVEL (ShyStage): the pieces' ways into the sticky bar from where they are laid out now. None while the header is unread or motion is
            // reduced: the hero then slides away whole and the bar fades in over it. A hero that has mostly left does not glide to a new arrangement (a tier crossed
            // while the page is scrolled): its buttons stand in the bar, and a glide of the rows they are laid out in would carry them out of it ──
            float heroH = parts.HeroHeight > 1f ? parts.HeroHeight : Detail.HeroBandHeight(spec, availW);
            float cd = VerticalLayout.CollapseDistance(heroH, WinUiDetailRules.BandHeight);
            string? byline = BylineOf(id, kind);
            bool selecting = parts.SelectionBar is not null && parts.SelectionVisible.Value;
            _stage.Drive(this, UseContext(ScrollCtx.Nearest), null, WinUiShyBar.Geometry(availW, inset), cd, id.HeaderPending ? null : stage => new ShyHead(
                stage.WeighTitle(id.Title, TitleRun(id.Title, balance.TitleSize, balance.TitleLine), WinUiShyBar.TitleRun(id.Title)), balance.TitleLine,
                byline is null ? default : stage.WeighFacts(byline, FactsRun(byline), WinUiShyBar.BylineRun(byline)))
            {
                HasActions = HasActions(id, spec.Config, spec.Actions, tier), HasFacts = hasFacts && !id.ArtistsLoading && spec.Slots.Status is null, HasNames = faces is { Count: > 0 },
                HasExtra = spec.Insights is not null, PlayTail = tier.Target + WinUiDetailRules.SplitDivider, Selecting = selecting,
                // A cover that bleeds does not shrink into the bar: the bar's own sets off from over the title and fades in on its way. One that comes back beside the words (the
                // window became wider) has not been laid out yet: until then it sets off from where it will stand, or the head would lose its way for a frame.
                CoverFirst = form.Bleeds, CoverFrom = form.Bleeds ? stage.FaceFrom(form.InfoGap, form.EyebrowLine)
                    : stage.RestOf(ShyPiece.Cover) is null ? new RectF(inset, form.TopInset, balance.Cover, balance.Cover) : null,
            });

            if (eyebrow.Length > 0)
                rows.Add(Block("hero-eyebrow", _stage.Lead("hero-eyebrow:way", ChipRow(id, spec.Config)
                    ? WinUiDetailKit.EyebrowWithChip(eyebrow, form, WinUiDetailKit.SaveTargetOf(id).Text)
                    : WinUiDetailKit.EyebrowRun(eyebrow, form)), _stage, late: true, formPiece: true, _swapped));
            else if (eyebrowH > 0f)
                rows.Add(Reserved("hero-eyebrow:held", eyebrowH));
            rows.Add(Block("hero-title", _stage.Title("hero-title:way", TitleRun(spec.Identity.Title, balance.TitleSize, balance.TitleLine),
                TitleOf(spec, balance.TitleSize, balance.TitleLine, _stage)), _stage));
            // The description under the title (W-Playlist: the owner's own list edits it in place, "Add an optional description" while empty; W-PlaylistFollowed: the
            // list's own words). It lands with the header, as the title does.
            if (hasDescription)
            {
                Element words = id.EditableMetadata && spec.Slots.Description is { } editDescription
                    ? _stage.Edits(editDescription(measure))
                    : Controls.TextHandOver(description, WinUiDetailKit.DescriptionRun(description, QuietInk(form)));
                rows.Add(Block("hero-description", _stage.Words("hero-description:way", words), _stage, late: true, formPiece: true, _swapped));
            }
            // THE RESERVED LINES (the owner's recording: the title jumped 37 up when "50 songs · 519.6K saves" arrived, the buttons rode the facts after it). A line
            // the page can still fill (a meta loading, an owner, billed artists) holds its fixed box from the first frame; its words fade in inside it, and a
            // later fact (the duration) fills in place. Nothing above or below it ever moves.
            // The line FILLS ONCE (the owner's recording: "1494 songs · 49.8K saves", then the owner and "· 98 hr 18 min" a moment later, three pop-ins):
            // while a part of it is still on its way (the count held with the list, Identity.MetaLoading; the duration or the owner, Identity.MetaSettling) the box
            // stays reserved and empty, and the words fade in whole.
            // The billed names lead the facts: while THEY are on their way (Identity.ArtistsLoading) the row itself is reserved, at the height it will have, and comes in
            // whole, on one fade. Filled in place, the names pushed the count aside.
            // On its way into the bar the line becomes the byline; a status (or a head with no byline) leaves with the words.
            if (id.ArtistsLoading)
                rows.Add(Reserved("hero-attribution:held", form.FactsRow(avatar)));
            else if (hasFacts)
                rows.Add(Block("hero-attribution", _stage.Facts("hero-attribution:way",
                    FactsOrStatus(faces, joins, kind, id.Meta, settled, avatar, measure, form, chip, spec.Slots.Status, _stage)), _stage));
            // A daylist's strip under the facts (its countdown, or "Your next daylist is running late"): the page's pulse slot, as Classic's rail draws it.
            if (pulses) rows.Add(Block("hero-daylist", _stage.Words("hero-daylist:way", PulseRow(spec.Slots.Pulse!())), _stage));
            rows.Add(Block("hero-actions", Actions(id, spec.Config, spec.Actions, spec.PlayAll, tier, form, fold, _stage), _stage));

            Element? cover = form.Bleeds ? null : _stage.Cover("hero-cover:way", Cover(spec.Identity, spec.Slots, spec.Actions, balance.Cover));
            // A head not read yet (audit B7 r2: blank reserved lines beside a live Play) shimmers its words in place: the loading band's own rows at their
            // sizes, the Play split and the verbs as bones, one cross-dissolve when the header answers; the cover and the list bar stay real.
            Element hero = Compose(form, new Edges4(inset, form.Bleeds ? room : form.TopInset, inset, 0f), cover, rendered, rows.ToArray(),
                toolbar: ToolbarOf(parts, tier, form, _stage), hang, _stage, pending: _headerPending, shimmer: () => SkeletonWords(spec, tier, form, avatar, fold));

            // Over a bleeding cover the head's boxes let the pointer through to it, down to where the words start.
            Element expanded = new BoxEl { Direction = 1, Animate = HeroHeightMotion, OnBoundsChanged = _measure, HitTestPassThrough = form.Bleeds, Children = [hero] };

            // ── the STICKY BAR: the title over the byline, the buttons on the right; NO scrolling of its own (the offset model: the rows are clipped under it) ──
            float barFrom = VerticalLayout.CompactRevealStart(cd), barRise = Design.Reduced ? 0f : Spacing.XS;
            Element normalBar = WinUiShyBar.Of(_stage, BarOf(spec, byline, tier.Target) with { CoverHidden = form.Bleeds });
            bool travels = _stage.Travel is not null;
            Element barContent = normalBar;
            if (parts.SelectionBar is { } selectionBar)
            {
                var selectionVisible = parts.SelectionVisible;
                BoxEl selectionBand = new()
                {
                    Direction = 1, Width = availW, Height = WinUiDetailRules.BandHeight, Padding = new Edges4(inset, 0f, inset, 0f),
                    Justify = FlexJustify.Center, HitTestVisible = compactCanHit, Children = [selectionBar],
                };
                // Over a head that travels the bar's own pieces come one by one; the selection's commands come in whole, as the buttons make room for them.
                if (travels) selectionBand = selectionBand.Reveal(barFrom, cd - barFrom, barRise);
                barContent = new BoxEl
                {
                    ZStack = true, Width = availW, Height = WinUiDetailRules.BandHeight,
                    Children = [Flow.Show(() => !selectionVisible.Value, normalBar), Flow.Show(() => selectionVisible.Value, selectionBand)],
                };
            }

            // Input ownership crosses WITH the bar: it takes hits only once stuck, or piece by piece as the hero's own pieces hand over to it (ShyStage). It lies UNDER the
            // hero: the buttons that have come down to it are the hero's. At the page's top the cover that bleeds under it has the pointer.
            BoxEl compact = new()
            {
                Key = "hero-bar", ZStack = true, Width = availW, Height = WinUiDetailRules.BandHeight,
                HitTestVisible = travels && form.Bleeds ? Prop.Of(() => _stage.Moved.Value) : travels || compactCanHit, HitTestPassThrough = true,
                // The colour is asked for under every form: a window that becomes narrow has it at once.
                Children = [WinUiShyBar.Ground(_stage, InTint(id, (tint, _) => WinUiShyBar.Tint(form.Bleeds ? tint : null))), barContent],
            };
            BoxEl presentation = ZStack(expanded) with { Key = "hero-page", Direction = 1, HitTestVisible = travels || !compactCanHit, HitTestPassThrough = form.Bleeds };
            if (!travels)
            {
                // The hero slides away whole: it rides the scroll back out of the pinned hero, fades over the tail of it and stops eating clicks at the bar's edge.
                compact = compact.Reveal(barFrom, cd - barFrom, barRise);
                presentation = presentation.Parallax(0.0, cd, 0f, -cd).Fade(VerticalLayout.ExpandedFadeStart(cd), cd, 1f, 0f);
            }
            Element[] layers = form.Bleeds ? [Bleed(id, spec.Slots, spec.Actions, availW, room, rendered, cd, _reopenCover, _stage), compact, presentation] : [compact, presentation];
            return ZStack(layers) with { Direction = 1, OnRealized = _stage.At!.Head };
        }

        /// <summary>What the eyebrow says elsewhere, as a bleeding head's one line of facts has room for it between the names and the meta: "Album · 2002"; of a list only what the
        /// page does not say by itself ("public"). Where the line is too long for its <paramref name="measure"/> these words leave it, the first one first, and then an own list's
        /// "Saved" (<paramref name="chip"/>); they come back past the fold's hold.</summary>
        string KindOf(Detail.Identity id, IReadOnlyList<Controls.Face>? faces, float avatar, float measure, ref bool chip)
        {
            const string and = WinUiDetailRules.MetaLead;
            string said = EyebrowOf(id);
            if (id.Kind == DetailKind.Playlist)
            {
                string kind = Loc.Get(Strings.Nav.Playlist);
                said = string.Equals(said, kind, StringComparison.Ordinal) ? "" : said.StartsWith(kind + and, StringComparison.Ordinal) ? said[(kind.Length + and.Length)..] : said;
            }
            float room = measure - WinUiDetailRules.FoldSlack;
            if (faces is { Count: > 0 }) room -= (avatar > 0f ? avatar + WinUiDetailRules.AvatarGap : 0f) + LabelW(NamesOf(faces) + and);
            if (id.Meta is { Length: > 0 } meta) room -= LabelW(and + meta);
            float chipW = chip ? WinUiDetailRules.ChipChrome + LabelW(Loc.Get(Strings.Menu.Saved)) : 0f;
            if (chip) _chipOut = chipW > room - (_chipOut ? WinUiDetailRules.FoldHold : 0f);
            chip &= !_chipOut;
            if (chip) room -= chipW;
            if (said.Length == 0) return said;
            string[] words = said.Split(and);
            int left = 0;
            while (left < words.Length && LabelW(said) > room - (left < _cut ? WinUiDetailRules.FoldHold : 0f)) said = string.Join(and, words[++left..]);
            _cut = left;
            return said;
        }

        /// <summary>Does the button row hold anything beside Play?</summary>
        static bool HasActions(Detail.Identity id, Detail.Config cfg, Detail.FrameActions acts, WinUiDetailTier tier)
            => WinUiDetailKit.FixedActionCount(id, cfg.Heart != HeartMode.None, acts, acts.Invite is not null, acts.Tune is not null && TuneInHero(tier)) > 0;

        /// <summary>The title's lines at <paramref name="size"/> over <paramref name="measure"/> (<see cref="WinUiHeroBalance.Solve"/>'s probe): 0 while the page has
        /// no title yet, -1 where no text seam can measure it. Its two breaks are probed once per title and size, so a resize reads two numbers.</summary>
        int LinesAt(float size, float measure)
        {
            string title = _latest?.Spec.Identity.Title ?? "";
            if (title.Length == 0) return 0;
            var slot = _large.Size == size ? _large : _step.Size == size ? _step : (_large.Title is null || _large.Size == 0f ? _large : _step);
            if (!string.Equals(slot.Title, title, StringComparison.Ordinal) || slot.Size != size)
            {
                slot.Title = title;
                slot.Size = size;
                TextEl run = TitleRun(title, size, size);
                slot.Measured = TextProbe.TryMeasure(_hooks, run, title, float.PositiveInfinity, out _, out float one);
                slot.Breaks = slot.Measured
                    ? WinUiHeroBalance.BreaksOf(one, w => TextProbe.TryMeasure(_hooks, run, title, w, out int n, out _) ? n : 1)
                    : default;
            }
            // A renamable title (the owner's list: the page's title slot) wraps narrower than the column by its pencil's slot.
            float wrapAt = _latest!.Spec.Slots.Title is not null ? measure - EditableLabel.WrapInset(size) : measure;
            return slot.Measured ? WinUiHeroBalance.LinesOf(in slot.Breaks, wrapAt) : -1;
        }

        /// <summary>The action row's parts as the fold weighs them: the labels probed in the row's type, the chrome from the rules; the Play and Save words at the
        /// wider of their two states (Pause, Saved), so a press never needs a refold.</summary>
        WinUiHeroBalance.Parts FoldParts(VerticalSpec spec, WinUiDetailTier tier)
        {
            var id = spec.Identity;
            var acts = spec.Actions;
            float target = tier.Target;
            float play = WinUiDetailRules.PlayChrome(target) + MathF.Max(LabelW(Loc.Get(Strings.Detail.Play)), LabelW(Loc.Get(Strings.Home.Pause)));
            float shuffle = acts.Shuffle is null ? 0f
                : WinUiDetailRules.ButtonChrome + LabelW(Loc.Get(Strings.Detail.Shuffle)) + (ShuffleGlyph(tier, id.Kind) ? WinUiDetailRules.GlyphChrome : 0f);
            float save = spec.Config.Heart == HeartMode.None ? 0f
                : WinUiDetailRules.ToggleChrome + MathF.Max(LabelW(Loc.Get(Strings.Menu.Save)), LabelW(Loc.Get(Strings.Menu.Saved)));
            float invite = acts.Invite is null ? 0f
                : WinUiDetailRules.ButtonChrome + WinUiDetailRules.GlyphChrome + LabelW(Loc.Get(Strings.Detail.Edit.Invite));
            float tune = acts.Tune is not null && TuneInHero(tier) ? WinUiDetailRules.TuneChrome + LabelW(Loc.Get(Strings.Detail.Tuning.Tune)) : 0f;
            return new(play, shuffle, save, invite, tune, WinUiDetailKit.ShareActionFor(id) is not null, acts.More is not null, target);
        }

        /// <summary>A label's width in the action row's type, probed once.</summary>
        float LabelW(string label)
        {
            if (_labelW.TryGetValue(label, out float w)) return w;
            w = TextProbe.TryMeasure(_hooks, Body(label), label, float.PositiveInfinity, out _, out float probed) ? probed : WinUiHeroBalance.LabelFallback(label);
            _labelW[label] = w;
            return w;
        }
    }

    /// <summary>One title's probed breaks at one size (<see cref="HeroHost"/> keeps two: Title Large and its step).</summary>
    sealed class TitleBreaks
    {
        public string? Title;
        public float Size;
        public bool Measured;
        public WinUiHeroBalance.Breaks Breaks;
    }

    // ══ 2. THE PARTS ════════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A keyed block: a position-only FLIP (not while the hero's pieces stand in the bar), a fade-up entrance when it can arrive late; a piece only some forms
    /// draw (<paramref name="formPiece"/>) leaves on the form swap's fade, and comes in on it once the head has <paramref name="swapped"/> forms.</summary>
    static BoxEl Block(string key, Element child, ShyStage stage, bool late = false, bool formPiece = false, bool swapped = false) => stage.Holds(new BoxEl
    {
        Key = key, Direction = 1, Layout = stage.Pinned ? null : WinUiDetailKit.Shove, Enter = formPiece && swapped ? WinUiDetailRules.FormSwap : late ? WinUiDetailKit.FadeUp : (EnterExit?)null,
        Exit = formPiece ? WinUiDetailRules.FormSwap : (EnterExit?)null, Children = [child],
    });

    /// <summary>A row whose words are all still on their way: its height, empty. The words' own row takes the place, whole, on its own entrance.</summary>
    static BoxEl Reserved(string key, float height) => new() { Key = key, Height = height, Shrink = 0f, MinWidth = 0f };

    /// <summary>The facts line, or the page's status IN ITS PLACE while it has one (Local Files' first scan, #240 S4; board FirstScan: "Reading your music ·
    /// 1,930 of 4,812" stands where "On this device · 0 songs" stands, its bar under it): ONE slot whose two layers cross-fade, its height the facts row's
    /// reserved one. The status' bar hangs below the line into the air above the actions (the slot never grows), so the words column, the cover beside it and
    /// the rows under it never move when the status comes or goes.</summary>
    static Element FactsOrStatus(IReadOnlyList<Controls.Face>? faces, bool joins, string kind, string? meta, bool settled, float avatar, float measure,
        WinUiHeroForm form, Element? chip, Func<float, bool, Element>? status, ShyStage stage)
    {
        Element facts = Facts(faces, joins, kind, meta, settled, avatar, measure, form, chip, stage);
        Element layer = status is null
            ? new BoxEl { Key = "hero-facts-layer", Direction = 1, MinWidth = 0f, Enter = WinUiDetailKit.FadeUp, Exit = WinUiDetailRules.FormSwap, Children = [facts] }
            : new BoxEl { Key = "hero-status", Direction = 1, MinWidth = 0f, Enter = WinUiDetailKit.FadeUp, Exit = WinUiDetailRules.FormSwap, Children = [status(measure, true)] };
        return new BoxEl { Key = "hero-facts-slot", ZStack = true, MinWidth = 0f, Height = form.FactsRow(avatar), Children = [layer] };
    }

    /// <summary>The facts under the title, one line in every form (audit B9): the portraits where the form has them, the billed names, the meta ("Artist, Artist · 15 songs ·
    /// 57 min", W-Album). Over a bleeding cover the eyebrow's words stand between the two (<paramref name="kind"/>) and an own list's "Saved" at the end. The names and the meta
    /// are the same keyed nodes in every form, so a crossing glides them between the arrangements instead of rebuilding the line; what one form alone has fades.
    /// <para>THE RESERVED LINE: it holds its fixed box from the first frame until its facts have settled; the words fade up inside, whole.</para>
    /// <para>NAMES THAT JOIN A STANDING LINE (<paramref name="joins"/>: a list's owner, asked for again when the connection came back): the words step aside for them
    /// and stay readable; the portrait, the name and the dot come in after that, on the beat changed words hand over on (<see cref="Controls.TextHandOver"/>), so no name
    /// lies over a word.</para></summary>
    static Element Facts(IReadOnlyList<Controls.Face>? faces, bool joins, string kind, string? meta, bool settled, float avatar, float measure, WinUiHeroForm form,
        Element? chip, ShyStage stage)
    {
        LayoutTransition? glide = stage.Pinned ? null : HeroReflowMotion;
        // The bar's byline has neither portraits nor a chip: they leave as the names set off.
        ScrollEffect[]? early = stage.Travel is { } way ? [ScrollEffect.Fade(0.0, way.Times.Way(ShyRules.FacesGone), 1f, 0f)] : null;
        bool hasFaces = faces is { Count: > 0 };
        bool hasMeta = meta is { Length: > 0 };
        float height = form.FactsRow(avatar);
        // A row line that has not filled yet stands EMPTY in its reserved row: no lines at all. Its lines used to stand as empty boxes, so when
        // the facts filled, the meta line glided from the row's start to its place beside the names, under the names fading in ("Spotify" over
        // "50 songs" for two frames). Mounted together on the fill, the names and the meta fade up where they belong.
        if (!settled || !hasFaces && !hasMeta && kind.Length == 0)
            return new BoxEl { Key = "hero-facts", Direction = 0, Height = height, Shrink = 0f, MinWidth = 0f, MaxWidth = measure };
        ColorF ink = QuietInk(form);
        EnterExit enter = joins ? WinUiDetailRules.FormSwap with { DelayMs = MotionTok.ControlFast.DurationMs } : WinUiDetailRules.FormSwap;
        // The " · " before a piece is its own: a tier crossing restyles the runs in place instead of handing their words over (a hand-over is a rebuild, for a change of WORDS).
        BoxEl Lead(string key, EnterExit comes) => new()
        {
            Key = key, Shrink = 0f, Enter = comes, Exit = WinUiDetailRules.FormSwap, Children = [FactsRun(WinUiDetailRules.MetaLead) with { Color = ink }],
        };
        var kids = new List<Element>(5);
        if (avatar > 0f && hasFaces)
            kids.Add(new BoxEl
            {
                Key = "hero-avatars", Shrink = 0f, Margin = new Edges4(0f, 0f, WinUiDetailRules.AvatarGap, 0f), Enter = enter, Exit = WinUiDetailRules.FormSwap,
                // Rings part the portraits of a pile on the page's ground; over a bleeding cover there is one, and no such ground.
                Children = [CommonShyHeader.Mover(null, WinUiDetailKit.AvatarPile(faces!, avatar, ringed: !form.Bleeds), early)],
            });
        kids.Add(stage.Names(new BoxEl
        {
            Key = "hero-names-line", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 1f, MinWidth = 0f, MaxWidth = measure, Layout = glide,
            // The name has an entrance of its own only when it joins a standing line; otherwise it comes in with the line (hero-facts-layer).
            Children = hasFaces ? [new BoxEl { Key = "hero-names", Direction = 0, Shrink = 1f, MinWidth = 0f, Enter = joins ? enter : null, Children = [WinUiDetailKit.Names(faces!, ink)] }] : [],
        }));
        if (kind.Length > 0)
        {
            Element words = Controls.TextHandOver(kind, FactsRun(kind) with { Key = "hero-kind-run", Color = ink });
            kids.Add(new BoxEl
            {
                Key = "hero-kind", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, Layout = glide, Enter = WinUiDetailRules.FormSwap, Exit = WinUiDetailRules.FormSwap,
                Children = hasFaces ? [Lead("hero-kind-lead", enter), words] : [words],
            });
        }
        // A meta that changes in place (Mix turning on: "· Mixed · 7 of 9 transitions edited") hands its words over instead of snapping.
        var metaRun = new List<Element>(2);
        if (hasMeta && (hasFaces || kind.Length > 0)) metaRun.Add(Lead("hero-meta-lead", enter));
        // The box round it gives way beside the dot, so a line with too little room ends at the column's edge.
        if (hasMeta)
            metaRun.Add(new BoxEl
            {
                Key = "hero-meta-words", Direction = 1, Shrink = 1f, MinWidth = 0f,
                Children =
                [
                    Controls.TextHandOver(meta!, FactsRun(meta!) with
                    {
                        Key = "hero-meta-run", Enter = WinUiDetailKit.FadeUp, Color = ink, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f, Shrink = 1f,
                    }),
                ],
            });
        // The names shrink, this does not: only what they cannot give (NamesFloor) is taken off it.
        float beside = hasFaces ? (avatar > 0f ? avatar + WinUiDetailRules.AvatarGap : 0f) + WinUiDetailRules.NamesFloor : 0f;
        kids.Add(new BoxEl
        {
            Key = "hero-meta-line", Direction = 0, AlignItems = FlexAlign.Center, Shrink = 0f, MinWidth = 0f, MaxWidth = MathF.Max(0f, measure - beside), Layout = glide,
            Children = metaRun.ToArray(),
        });
        if (chip is not null)
            kids.Add(new BoxEl
            {
                Key = "hero-facts-chip", Shrink = 0f, Margin = new Edges4(WinUiDetailRules.ChipAfterWords, 0f, 0f, 0f), Layout = glide,
                Enter = WinUiDetailRules.FormSwap, Exit = WinUiDetailRules.FormSwap, Children = [CommonShyHeader.Mover(null, chip, early)],
            });
        return new BoxEl
        {
            Key = "hero-facts", Direction = 0, AlignItems = FlexAlign.Center, Height = height, Shrink = 0f, MinWidth = 0f, MaxWidth = measure, Layout = glide,
            Children = kids.ToArray(),
        };
    }

    /// <summary>A run of the facts line: the words between and after the names, and what the travel weighs the byline against.</summary>
    static TextEl FactsRun(string words) => new(words)
    {
        Size = WinUiDetailRules.AttributionSize, LineHeight = WinUiDetailRules.AttributionLine, Color = Tok.TextSecondary, MaxLines = 1, Wrap = TextWrap.NoWrap,
    };

    /// <summary>The ink of the words under the title: the page's second one; over a bleeding cover the melt's.</summary>
    internal static ColorF QuietInk(WinUiHeroForm form) => form.Bleeds ? WinUiCoverBleed.Ink(R.IsLight) : Tok.TextSecondary;

    /// <summary>The eyebrow's words: "Playlist · public" for a public list (W-Playlist), else the page's.</summary>
    static string EyebrowOf(Detail.Identity id)
        => id.Kind == DetailKind.Playlist && id.IsPublic && !id.Collaborative ? Loc.Get(Strings.Nav.PlaylistPublic) : id.Eyebrow;

    /// <summary>The same on the eyebrow's own row: where the form draws no description line, a followed list's description rides it ("Playlist · The hottest 50.",
    /// W-PlaylistFollowed-Small).</summary>
    static string EyebrowOf(Detail.Identity id, WinUiHeroForm form, string description)
    {
        string eyebrow = EyebrowOf(id);
        if (!form.Description && id.Kind == DetailKind.Playlist && !id.EditableMetadata && description.Length > 0)
            eyebrow = eyebrow.Length > 0 ? eyebrow + WinUiDetailRules.MetaLead + description : description;
        return eyebrow;
    }

    /// <summary>Does the head carry the "Saved" chip (after the eyebrow, or at the end of a bleeding head's facts)? A playlist with no save toggle of its own in the hero (the owner's list: W-Playlist's "[✓ Saved]"); a followed
    /// list says it with its Saved toggle instead (W-PlaylistFollowed), so the chip never repeats it.</summary>
    static bool ChipRow(Detail.Identity id, Detail.Config cfg) => id.Kind == DetailKind.Playlist && cfg.Heart == HeartMode.None && id.Subject.Provider == EntityProvider.Spotify;

    /// <summary>The faces the attribution line leads with: the billed artists, or a playlist's owner (W-Playlist: the owner's portrait and name, a link, before the
    /// facts).</summary>
    static IReadOnlyList<Controls.Face>? FacesOf(Detail.Identity id)
    {
        if (id.Artists is { Count: > 0 } artists) return artists;
        if (id.Kind == DetailKind.Playlist && id.OwnerName is { Length: > 0 } owner)
            return [new Controls.Face(owner, id.OwnerImageUrl, id.Owner.IsValid ? DetailVerbs.OpenOwner(id.Owner, owner) : null)];
        return null;
    }

    /// <summary>The title: Title Large (40/52; 28/36 at Compact and in a short window), semibold, wrapping to at most two lines.</summary>
    static Element TitleOf(VerticalSpec spec, float size, float line, ShyStage stage)
        => spec.Slots.Title is { } edit ? stage.Edits(edit(size, line)) : TitleRun(spec.Identity.Title, size, line);

    /// <summary>The title's run: the one the hero draws and the one the balance probes (its lines at a measure).</summary>
    static TextEl TitleRun(string title, float size, float line) => R.Type.DetailHero(title) with
    {
        Size = size, LineHeight = line, Weight = 600, Color = Tok.TextPrimary,
        Wrap = TextWrap.WrapWholeWords, MaxLines = WinUiDetailRules.TitleMaxLines, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f,
        Key = "hero-title:text",
    };

    /// <summary>Does the hero draw a daylist strip: a list with a daylist window and the page's pulse slot (the core's presence flag, <c>HeroFlags.Pulse</c>).</summary>
    static bool Pulses(VerticalSpec spec) => spec.Identity.DaylistExpiresAtMs > 0 && spec.Slots.Pulse is not null;

    /// <summary>The daylist strip's row: at least the flip cells' height whatever face it shows, so the loading band reserves it to the DIP.</summary>
    static BoxEl PulseRow(Element strip) => new()
    {
        Direction = 0, MinHeight = Controls.FlipCompactRowHeight, AlignItems = FlexAlign.Center, MinWidth = 0f, Children = [strip],
    };

    /// <summary>The cover beside the words: the page's own (a slot) or the artwork, r8 with the card shadow, a click where the page gives one.</summary>
    static Element Cover(Detail.Identity id, Detail.FrameSlots slots, Detail.FrameActions acts, float art)
    {
        BoxEl cover = new()
        {
            Key = "hero-cover",
            Width = art, Height = art, Shrink = 0f,
            Corners = CornerRadius4.All(WinUiDetailRules.CoverRadius), Shadow = Elevation.Card, ClipToBounds = true,
            Animate = HeroGeometryMotion, TransformOriginX = 0f, TransformOriginY = 0f,
            Draggable = acts.CoverDrag is { } drag ? Drag.Source(drag) : null,
            // A page's own cover (a slot: the generated covers) is not tagged; the artwork is the connected navigation flight's dest (Design.MorphKeys.ForUri).
            Children = [slots.Cover?.Invoke(art) ?? Controls.Artwork(id.CoverUrl, art, art, WinUiDetailRules.CoverRadius, decodePx: WinUiDetailRules.CoverDecode(art),
                connect: Design.MorphKeys.ForUri(id.Subject.Text))],
        };
        return Clicks(cover, acts);
    }

    /// <summary>The click a page gives its cover, with the focus and the cursor that go with it.</summary>
    static BoxEl Clicks(BoxEl cover, Detail.FrameActions acts)
    {
        var mode = SurfaceRules.Ownership(inSlot: false, hasClick: acts.CoverClick is not null);
        return !mode.OwnsClick ? cover : cover with
        {
            OnClick = acts.CoverClick, Role = mode.Role, Focusable = mode.OwnsFocus,
            FocusVisualMargin = Design.FocusInsetBordered, Cursor = SurfaceRules.Cursor(in mode),
        };
    }

    /// <summary>The action row: the Play split, then Shuffle, Save, Tune, Share and "...", in the <paramref name="fold"/>'s form (WinUiHeroBalance): a folded
    /// Tune leads the "..." menu and a folded Share is the menu's own Share (added where the page's menu has none), so both stay one click from the row.</summary>
    static Element Actions(Detail.Identity id, Detail.Config cfg, Detail.FrameActions acts, Action? playAll, WinUiDetailTier tier,
        WinUiHeroForm form, WinUiHeroBalance.Fold fold, ShyStage stage)
    {
        float target = tier.Target;
        Element primary = WinUiDetailKit.PlaySplit(id.Subject, playAll ?? DetailVerbs.PlayContext(id.Subject), target, enabled: !id.Empty);
        Action? tune = TuneInHero(tier) ? acts.Tune : null;
        Action? share = WinUiDetailKit.ShareActionFor(id);
        bool foldTune = fold.Tune && tune is not null && acts.More is not null;
        bool foldShare = fold.Share && share is not null && acts.More is not null;
        var shown = foldTune || foldShare ? acts with { More = FoldedMore(acts.More!, foldTune ? tune : null, foldShare ? share : null) } : acts;
        IReadOnlyList<Element> fixedGroup = WinUiDetailKit.FixedActions("vhero-", id, cfg.Heart != HeartMode.None, shown, target, fold.Words,
            shuffleGlyph: ShuffleGlyph(tier, id.Kind), invite: acts.Invite, tune: tune, foldTune: foldTune, foldShare: foldShare);
        // Two boxes travel: Play, and the others as one. They go together where the bar has room for the row; where it has not, the others leave (and the split,
        // where the bar's own Play goes on without its menu half).
        BoxEl play = stage.Play("vhero-play", primary);
        Element[] others = fixedGroup.Count == 0 ? [] : [stage.Others(new BoxEl
        {
            Key = "vhero-others", Direction = 0, Gap = WinUiDetailRules.ActionGap, AlignItems = FlexAlign.Center, Shrink = 0f, Children = [.. fixedGroup],
        })];
        return stage.Holds(WinUiDetailKit.ActionRow("vhero-actions", play, others, form.ActionTop, still: stage.Pinned));
    }

    /// <summary>The "..." menu with the folded actions in it: Tune first (one separator under it), Share at the end where the page's menu has no
    /// Share of its own.</summary>
    static Func<ContextMenuModel?> FoldedMore(Func<ContextMenuModel?> more, Action? tune, Action? share) => () =>
    {
        if (more() is not { } model) return null;
        string shareLabel = Loc.Get(Strings.Menu.Share);
        bool hasShare = false;
        foreach (var r in model.Rows) hasShare |= r.Label == shareLabel;
        var rows = new List<MenuFlyoutItem>(model.Rows.Count + 4);
        if (tune is not null)
        {
            rows.Add(new MenuFlyoutItem(Loc.Get(Strings.Detail.Tuning.Tune), Icons.RefineSparkle, Invoke: tune));
            if (model.Rows.Count > 0) rows.Add(MenuFlyoutItem.Separator);
        }
        rows.AddRange(model.Rows);
        if (share is not null && !hasShare)
        {
            if (rows.Count > 0) rows.Add(MenuFlyoutItem.Separator);
            rows.Add(new MenuFlyoutItem(shareLabel, ActionIcons.Resolve(ActionIcons.Share), Invoke: share));
        }
        return model with { Rows = rows };
    };

    /// <summary>Does the worded Shuffle wear its glyph? Not on a list's Standard and Small heroes (W-Playlist, W-PlaylistFollowed, W-LikedSongs); the Huge boards,
    /// the albums and the glyph-only Compact keep it.</summary>
    static bool ShuffleGlyph(WinUiDetailTier tier, DetailKind kind)
        => !(kind is DetailKind.Playlist or DetailKind.Liked) || tier.Tier is not (WidthTier.Small or WidthTier.Standard);

    /// <summary>Is a playlist's Tune the hero's action at this tier (<see cref="DetailTableTier.TuneInHero"/>; the list bar leaves it out then)?</summary>
    static bool TuneInHero(WinUiDetailTier tier) => tier.Core.Table.TuneInHero;

    /// <summary>The table's list bar under the hero (Find, the order, Filter, Select), on the page inset; null reserves its row. It rides up with the page as the hero
    /// collapses and fades before the buttons pass it.</summary>
    static Element ToolbarOf(HeroParts parts, WinUiDetailTier tier, WinUiHeroForm form, ShyStage stage)
        => new BoxEl
        {
            // It FLIPs with the cover and the words (a form change moves it: the short form's smaller cover and title): laid out at its new place at
            // once, it sat under the still-shrinking cover on the 720 crossing.
            Key = "hero-toolbar", Direction = 1, Margin = new Edges4(0f, form.ListGap, 0f, 0f), Animate = Arranges(stage),
            Padding = new Edges4(MathF.Max(0f, tier.InsetX - WinUiDetailRules.BarInset), 0f, MathF.Max(0f, tier.InsetX - WinUiDetailRules.BarInset), 0f),
            // A list with no list bar at all (its body is the page: the DJ) reserves no row; the list gap above stays the head's air.
            Children = parts.NoListBar ? []
                : [stage.Leaves("hero-toolbar:way", parts.Toolbar ?? new BoxEl { Height = VerticalLayout.ToolbarRowHeight })],
        };

    /// <summary>The words' loading boundary: the words once the header has answered, else their shimmer (<see cref="SkeletonWords"/>), one cross-dissolve
    /// when it lands. Each side is the words' own column (the info box's gap and alignment). Rows that come or go (a description the data brings, another form) move the others, and
    /// the whole column where it stands on the cover's foot: each glides to its place, and what follows the words rides the hero's own height. The region eases no height itself: at
    /// its old height it stood lower on that foot, so the words leapt when a window became wider, and its clip cut out the pieces that had left it for the bar.</summary>
    static readonly Func<bool> s_never = static () => false;

    static Element Words(WinUiHeroForm form, Element[] words, Func<bool> pending, Func<Element[]> shimmer, ShyStage stage)
    {
        Element Column(Element[] kids) => stage.Holds(new BoxEl { Direction = 1, Gap = form.InfoGap, MinWidth = 0f, AlignSelf = FlexAlign.Stretch, Children = kids });
        return new SkelRegionEl(
            Pending: pending, Failed: s_never,
            Content: () => Column(words),
            ShimmerSource: () => Column(shimmer()),
            OnFailed: null, Reveal: SkelReveal.FadeOnly, Style: Design.Skeleton, Group: null, SmoothResize: false)
        {
            Layout = stage.Pinned ? null : HeroPlaceMotion,
        };
    }

    /// <summary>The hero's arrangement from its parts: the words beside the cover (bottom-aligned while they fit beside it, top-aligned once taller), or alone from the gutter
    /// where it bleeds behind them (no <paramref name="cover"/> here: the top of the <paramref name="padding"/> is its room); then the toolbar.</summary>
    static Element Compose(WinUiHeroForm form, Edges4 padding, Element? cover, bool rendered, Element[] words, Element toolbar, float hang, ShyStage stage,
        Func<bool>? pending = null, Func<Element[]>? shimmer = null)
    {
        LayoutTransition? glide = Arranges(stage);
        // The words FLIP with the cover's resize (the same 280 ms): laid out at the new cover's edge at once, they sat on the still-shrinking cover
        // (W1920 widening and narrowing) until it caught up.
        Element info = stage.Holds(new BoxEl
        {
            Key = "hero-words", Direction = 1, Gap = form.InfoGap, Animate = glide, Justify = FlexJustify.End, Grow = 1f, Basis = 0f, MinWidth = 0f,
            Children = pending is null || shimmer is null ? words : [Words(form, words, pending, shimmer, stage)],
        });
        // The row STRETCHES its two sides to the taller one. The balance (WinUiHeroBalance) grows the cover to the words' height, so the two sides
        // meet; where they still differ: words shorter than the cover stand on its foot (the info's End justify, W-Album).
        // Words taller than it sink the cover to the action row's foot only while they overrun it by the eyebrow's row at most (W-Playlist's words stand a
        // hair taller than the cover); past that the spacer stops growing and the cover hangs level with the title, not a cover's height under the eyebrow
        // beside a two-line title, the description, the facts, a daylist's strip and the actions (owner screenshot 2026-10-26).
        Element row = stage.Holds(new BoxEl
        {
            Direction = 0, Gap = form.Gap, Animate = glide, MinWidth = 0f,
            Children = cover is null ? [info] :
            [
                stage.Holds(new BoxEl
                {
                    Key = "hero-cover-column", Direction = 1, Shrink = 0f, Layout = stage.Pinned ? null : WinUiDetailKit.Shove with { ExitDynamics = WinUiDetailRules.CoverLeaves },
                    Enter = WinUiDetailRules.CoverEnter(rendered), Exit = WinUiDetailRules.FormSwap, Children = [new BoxEl { Grow = 1f, MaxHeight = hang }, cover],
                }),
                info,
            ],
        });
        return new BoxEl
        {
            Direction = 1, Animate = glide, HitTestPassThrough = form.Bleeds,
            Children = [new BoxEl { Direction = 1, Padding = padding, MinWidth = 0f, HitTestPassThrough = form.Bleeds, Children = [row] }, toolbar],
        };
    }

    // ══ 3. THE STICKY BAR ═══════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What the page puts in WinUI's pinned bar (<see cref="WinUiShyBar"/>): its cover, its title, the billed names and the meta, the insights entry where it has
    /// facts, and a Play.</summary>
    static WinUiShyBar.Content BarOf(VerticalSpec spec, string? byline, float target)
    {
        var id = spec.Identity;
        // The page's own small cover first: a generated one (Liked Songs' treatment, a playlist's mosaic) has no image url, and the url
        // alone drew an empty tile (the owner, 2026-11-15: "liked songs here in winui is empty blob"). The playlist's slot hands over like
        // the hero's (a regenerated Mix lands a new cover in place), as the url arm does: never a blank square between the two.
        Element art = spec.Slots.CompactCover?.Invoke(WinUiDetailRules.BandCover)
            ?? Controls.ArtworkHandOver(id.CoverUrl, WinUiDetailRules.BandCover, WinUiDetailRules.BandCover, WinUiDetailRules.BandCoverRadius, decodePx: WinUiDetailRules.BandCoverDecode);
        Action play = spec.PlayAll ?? DetailVerbs.PlayContext(id.Subject);
        return new WinUiShyBar.Content(id.Title, byline, art, WinUiDetailRules.BandCoverRadius,
            () => Button.Create(Loc.Get(Strings.Detail.Play), play, ButtonAppearance.Accent, isEnabled: !id.Empty && !id.HeaderPending) with
            {
                Key = "bar:play", Shrink = 0f, Padding = new Edges4(WinUiDetailRules.BandPlayPad, 0f, WinUiDetailRules.BandPlayPad, 0f),
            })
        {
            Extra = spec.Insights is { } insights ? Detail.InsightsBandAction(insights) : null,
            OwnPlay = () => WinUiDetailKit.PlayAlone(id.Subject, play, target, enabled: !id.Empty),
        };
    }

    /// <summary>The bar's second line: the names, the eyebrow's words where the facts line has them (<paramref name="kind"/>) and the meta (W-Shell-Short: "Edward Maya, Vika
    /// Jigulina · 15 songs · 57 min"); null where the page has nothing to say there.</summary>
    static string? BylineOf(Detail.Identity id, string kind)
    {
        string? meta = kind.Length == 0 ? id.Meta : id.Meta is { Length: > 0 } rest ? kind + WinUiDetailRules.MetaLead + rest : kind;
        if (Detail.Text.Byline(id.OwnerName, meta, id.Eyebrow) is not { Length: > 0 } words) return null;
        if (id.Artists is not { Count: > 0 } artists) return words;
        return meta is { Length: > 0 } ? NamesOf(artists) + WinUiDetailRules.MetaLead + meta : NamesOf(artists);
    }

    /// <summary>The names as one run (<see cref="WinUiDetailKit.Names"/> draws them as links).</summary>
    static string NamesOf(IReadOnlyList<Controls.Face> faces)
    {
        if (faces.Count == 1) return faces[0].Name;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < faces.Count; i++) sb.Append(i > 0 ? ", " : "").Append(faces[i].Name);
        return sb.ToString();
    }

    // ══ 4. THE WORDS, LOADING ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The words' rows while the header is unread: the eyebrow, the title, the attribution, the daylist strip and the action row, unfilled boxes at the loaded rows'
    /// sizes, shimmered in place of the words.</summary>
    static Element[] SkeletonWords(VerticalSpec spec, WinUiDetailTier tier, WinUiHeroForm form, float avatar, WinUiHeroBalance.Fold fold)
    {
        var id = spec.Identity;
        var rows = new List<Element>(5);
        // The eyebrow's bone stands in the row the loaded eyebrow holds (the chip's height where the list can carry one).
        if (form.Eyebrow)
            rows.Add(ChipRow(id, spec.Config)
                ? new BoxEl { Direction = 0, AlignItems = FlexAlign.Center, Height = form.ChipHeight, Children = [Bone(WinUiDetailRules.SkelEyebrowW, form.EyebrowLine)] }
                : Bone(WinUiDetailRules.SkelEyebrowW, form.EyebrowLine));
        // The title's line box as the engine draws it: its natural box when that is taller than the form's line (28/36 draws 37.24).
        rows.Add(Bone(WinUiDetailRules.SkelTitleW(form), MathF.Max(form.TitleLine, form.TitleSize * VerticalLayout.NaturalLineRatio)));
        rows.Add(new BoxEl
        {
            // The loaded hero's reserved facts box, to the DIP (WinUiHeroForm.FactsRow): the swap to the loaded hero moves nothing.
            Height = form.FactsRow(avatar), Direction = 0, AlignItems = FlexAlign.Center, Gap = WinUiDetailRules.AvatarGap, AlignSelf = FlexAlign.Start,
            Children =
            [
                .. avatar > 0f ? [new BoxEl { Width = avatar, Height = avatar, Shrink = 0f, Corners = CornerRadius4.All(avatar / 2f) }] : Array.Empty<Element>(),
                new BoxEl { Width = WinUiDetailRules.SkelNameW, Height = WinUiDetailRules.AttributionLine, Corners = CornerRadius4.All(WinUiDetailRules.BoneRadius) },
            ],
        });
        if (Pulses(spec)) rows.Add(PulseRow(Bone(WinUiDetailRules.SkelNameW, WinUiDetailRules.AttributionLine)));
        rows.Add(SkeletonActions(spec, tier, form, fold));
        return rows.ToArray();
    }

    static BoxEl Bone(float width, float height) => new()
    {
        Width = width, Height = height, Corners = CornerRadius4.All(WinUiDetailRules.BoneRadius), AlignSelf = FlexAlign.Start,
    };

    /// <summary>The action row while loading: the split's box, then exactly the buttons the loaded row will lay out in the same fold.</summary>
    static Element SkeletonActions(VerticalSpec spec, WinUiDetailTier tier, WinUiHeroForm form, WinUiHeroBalance.Fold fold)
    {
        float h = tier.Target;
        var kids = new List<Element>(5)
        {
            new BoxEl { Width = WinUiDetailRules.SkelPlayW, Height = h, Shrink = 0f, Corners = Radii.ControlAll },
        };
        bool more = spec.Actions.More is not null;
        bool tune = spec.Actions.Tune is not null && TuneInHero(tier) && !(fold.Tune && more);
        int count = WinUiDetailKit.FixedActionCount(spec.Identity, spec.Config.Heart != HeartMode.None, spec.Actions,
            invite: spec.Actions.Invite is not null, tune: tune)
            - (fold.Share && more && WinUiDetailKit.ShareActionFor(spec.Identity) is not null ? 1 : 0);
        for (int i = 0; i < count; i++)
            kids.Add(new BoxEl { Width = i < 2 && fold.Words ? WinUiDetailRules.SkelShuffleW : h, Height = h, Shrink = 0f, Corners = Radii.ControlAll });
        return WinUiDetailKit.ActionRow("vhero-skel-actions", kids[0], kids.GetRange(1, kids.Count - 1), form.ActionTop);
    }
}
