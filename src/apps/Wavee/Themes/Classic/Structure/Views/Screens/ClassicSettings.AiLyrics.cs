// ── Themes/Classic/Structure/Views/Screens/ClassicSettings.AiLyrics.cs — the on-device AI lyrics card (themes plan 6.1, T11b; settings rework 7.1) ──
//
// From `AiLyrics\AiLyrics.UI.Settings.cs` (plan docs/plans/wavee/ai-lyrics-sync-implementation.md §4.3): the `lyrics.ai` dial's card in Lyrics & Now playing ›
// Lyrics, right after the blur row.
//
// ONE component bound to AiLyrics.Current. It only reads signals and calls the host's verbs: no file, no task, no wait. It is built with the page's own row grammar (Item,
// the dials' glyphs, ConfirmThen, CardSpacing); the master switch is the AI module's own verb and the three behaviour switches are their dials
// (`lyrics.ai.wordSync`, `.plainText`, `.batterySaver`), their per-language and per-file verbs stay the module's (`AiLyrics.InstallLanguage` / `RemoveLanguage` /
// `OpenFolder` / `RemoveFiles`). The Ready expander's items are keyed as their dials and its open state is the page's cell for `lyrics.ai`, so a link to one of
// them opens the expander and glides the item in.
//
// THREE RATES, THREE BINDINGS (a 10 Hz download never re-renders the page, and never even re-renders this card):
//   • the card's SHAPE (phase, error, sizes, the file label…) is a UseComputed over Current: an equality-gated memo, so
//     the card re-renders only when what it draws as structure changes;
//   • the bars bind FloatSignals written by a passive effect (compositor/relayout only, the fill eased by a reflow
//     PartFill, ClassicSetup.SignIn.cs LoginStepBar precedent);
//   • the "12.3 / 84.0 MB · 4.2 MB/s · 18 s left" line is a TextEl bound to a static Func (relayout of one run).
//
// NO LAYOUT JUMPS: every phase is ONE SettingsCard (Ready: ONE SettingsExpander) in a keyed arm that fades in (Dy 4) and
// out, inside a column whose height reflows (MotionTok.ControlNormal) so the sections below glide instead of jumping.
// While Ready the column drops its reflow: the expander animates its own disclosure, and a second reflow on the parent
// would chase it frame by frame. A language's Download (or its Try again) swaps the tall open expander for the short
// Downloading card under the user's scroll offset, which would leave the card above the view: the swap that a click in the
// card started glides the card back into view (a minimal move; no move when it is still on screen).

using FluentGpu;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;
using AiS = Wavee.Strings.Settings.Lyrics.Ai;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Classic;

internal static partial class ClassicSettings
{
    /// <summary>The Settings card (Appearance › Lyrics, right after the blur row). Its own component: progress and phase
    /// changes re-render only the card.</summary>
    static Element AiLyricsCard(SettingsBodyRow row)
        => Embed.Comp(new AiCardProps(row.Explain), static () => new AiLyricsCardView()) with { Key = "appearance.ai-lyrics" };

    /// <summary>The card's props: the master dial's explanation badge (the card draws it beside the switch).</summary>
    sealed record AiCardProps(SettingsExplainInfo? Explain);

    /// <summary>The card. Every static it needs lives here, so nothing runs in the page's own type initializer.</summary>
    sealed class AiLyricsCardView : SettingsComponent
    {
        const float AiBarWidth = ClassicSettingsRules.AiBarWidth;

        // ── stable statics (no per-render delegate or spec allocation) ─────────────────────────────────────────────────

        static readonly EnterExit s_aiEnter = new(Dy: 4f, Opacity: 0f, Active: true);
        static readonly EnterExit s_aiExit = new(Opacity: 0f, Active: true);

        static readonly LayoutTransition s_aiHeightReflow = new(TransitionChannels.Size, MotionTok.ControlNormal.ToDynamics(),
            Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

        /// <summary>The determinate fill eases between progress writes instead of stepping (LoginStepBar precedent).</summary>
        static readonly TemplateParts s_aiFillEase = new()
        {
            [ProgressBar.PartFill] = b => b with
            {
                Layout = new LayoutTransition(TransitionChannels.Size, MotionTok.ControlNormal.ToDynamics(),
                    Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Width),
            },
        };

        /// <summary>The download line, bound live: the card's description re-reads Current on every progress write without
        /// re-rendering anything.</summary>
        static readonly Func<string> s_aiDownloadLine = static () => AiDownloadLine(AiLyrics.Current.Value);

        static readonly TemplateParts s_aiLiveDescription = AiLiveDescription();

        static readonly Func<AiCardShape> s_aiShapeOf = static () => AiCardShape.Of(AiLyrics.Current.Value);

        static readonly Func<Action?> s_aiMarkVisible = static () =>
        {
            AiLyrics.SettingsCardVisible = true;
            return s_aiMarkHidden;
        };
        static readonly Action s_aiMarkHidden = static () => AiLyrics.SettingsCardVisible = false;
        static readonly Action s_aiOnActivated = static () => AiLyrics.SettingsCardVisible = true;

        /// <summary>Some files were in use at Remove and go at the next start: say so until then (or until dismissed).</summary>
        static readonly Signal<bool> s_aiRemoveDeferred = new(false);

        static readonly Action<bool> s_aiSetEnabled = static on => AiLyrics.SetEnabled(on);
        static readonly Action s_aiStartDownload = static () => AiLyrics.StartDownload();
        static readonly Action<bool> s_aiOnRemoved = static deferred => { if (deferred) s_aiRemoveDeferred.Value = true; };
        static readonly Action s_aiDismissDeferred = static () => s_aiRemoveDeferred.Value = false;

        /// <summary>The master dial's badge this render (set from the props before an arm builds).</summary>
        static SettingsExplainInfo? s_aiExplain;

        static string[]? s_aiLangOrder;
        static long[]? s_aiLangBytes;

        /// <summary>A language's install was started from inside the card: the next phase change brings the card into view.</summary>
        static bool s_aiFollow;

        NodeHandle _column;
        readonly Action<NodeHandle> _columnRealized;

        public AiLyricsCardView() => _columnRealized = h => _column = h;

        static TemplateParts AiLiveDescription()
        {
            var parts = new TemplateParts();
            parts.Set<TextEl>(SettingsCard.PartDescription, static t => t with { Text = Prop.Of(s_aiDownloadLine) });
            return parts;
        }

        /// <summary>What the card draws as STRUCTURE. Progress bytes, speed and prepare weights are deliberately absent: they
        /// reach the screen through bindings, so a progress write leaves this value equal and the memo silent.</summary>
        readonly record struct AiCardShape(
            AiLyrics.SetupPhase Phase, bool Unknown, AiLyrics.Availability Availability, bool Enabled,
            string NpuName, string NpuDriver, AiLyrics.SetupError Error, string ErrorDetail,
            long InstalledBytes, IReadOnlyList<string> Languages, long PendingDownloadBytes,
            string DownloadLabel, bool DownloadIndeterminate,
            int PrepareDone, int PrepareTotal, bool Recompile, bool Finishing, AiLyrics.LanguageFailure LanguageFailure)
        {
            public static AiCardShape Of(in AiLyrics.Status s) => new(
                s.Phase, s == AiLyrics.Status.Unknown, s.Availability, s.Enabled,
                s.NpuName, s.NpuDriver, s.Error, s.ErrorDetail,
                s.InstalledBytes, s.Languages, s.PendingDownloadBytes,
                s.Phase == AiLyrics.SetupPhase.Downloading ? s.Download.Label : "",
                s.Phase == AiLyrics.SetupPhase.Downloading && AiIndeterminate(s.Download),
                s.Prepare.Done, s.Prepare.Total, s.Prepare.Recompile, s.Prepare.Finishing, s.LanguageFailure);
        }

        public override Element Render()
        {
            UseLayout();
            var props = UseProps<AiCardProps>();
            s_aiExplain = props.Explain;
            // UNCONDITIONAL hooks, fixed order.
            UseEffect(s_aiMarkVisible, DepKey.Empty);
            UseActivation(onActivated: s_aiOnActivated, onDeactivated: s_aiMarkHidden);
            var shape = UseComputed(s_aiShapeOf).Value;
            var st0 = AiLyrics.Current.Peek();
            var download = UseFloatSignal(AiDownloadFraction(st0));
            var prepare = UseFloatSignal(AiPrepareFraction(st0));
            UseEffect(() =>
            {
                var s = AiLyrics.Current.Value;
                download.Value = AiDownloadFraction(s);
                prepare.Value = AiPrepareFraction(s);
            });
            var (details, setDetails) = UseState(false);
            var (langDetails, setLangDetails) = UseState(false);
            // The Ready expander's open state is the page's cell for the dial: it survives the arm swap (a language download swaps the arm out and back)
            // but not a page remount, so a theme switch mounts the page collapsed like a fresh navigation (Q26); a link to one of its items opens it.
            var expanded = ExpandCell("lyrics.ai", false);
            _ = SettingsFacts.AiLyricsEpoch.Value;
            bool deferred = s_aiRemoveDeferred.Value;
            var phase = shape.Phase;
            UseLayoutEffect(() =>
            {
                bool follow = s_aiFollow;
                s_aiFollow = false;
                if (follow && phase != AiLyrics.SetupPhase.Ready)
                    Context.Scene?.BringIntoView(_column, float.NaN, Design.Reduced ? ScrollMove.Immediate : ScrollMove.Glide, ScrollEdgeCueResolver.DefaultBandDip);
            }, DepKey.From((int)phase));

            // The full status for the values the shape leaves out (read without subscribing: the shape is the trigger).
            var st = AiLyrics.Current.Peek();

            Element arm = shape.Phase switch
            {
                AiLyrics.SetupPhase.NeedsSetup => AiArm("ai:setup", NeedsSetupCard(st)),
                AiLyrics.SetupPhase.Downloading => AiArm("ai:download", DownloadingCard(shape, st, download)),
                AiLyrics.SetupPhase.Paused => AiArm("ai:paused", PausedCard(st, download)),
                AiLyrics.SetupPhase.Preparing => AiArm("ai:prepare", PreparingCard(shape, prepare)),
                // a language whose download failed says so under the card (the installed languages keep working); it arrives
                // with the Ready arm itself (the download's arm swaps out), and its Details glide (the bar's own height reflow)
                AiLyrics.SetupPhase.Ready => st.LanguageFailure.IsSet
                    ? AiArm("ai:ready", ReadyExpander(st, expanded), LanguageFailureBar(st.LanguageFailure, langDetails, setLangDetails))
                    : AiArm("ai:ready", ReadyExpander(st, expanded)),
                AiLyrics.SetupPhase.Error => AiArm("ai:error", ErrorBar(st, details, setDetails), MasterCard(st, on: true)),
                // Unknown (before the boot scan), Unavailable and Off share one shape: the switch only changes state.
                _ => AiArm("ai:off", MasterCard(st, on: false)),
            };

            bool showDeferred = deferred && shape.Phase is AiLyrics.SetupPhase.Off or AiLyrics.SetupPhase.NeedsSetup;
            var kids = new Element[showDeferred ? 2 : 1];
            kids[0] = arm;
            if (showDeferred)
                kids[1] = AiArm("ai:deferred", InfoBar.Create(InfoBarSeverity.Informational, "", Loc.Get(AiS.RemoveDeferred),
                    onClose: s_aiDismissDeferred, isClosable: true));

            return new BoxEl
            {
                Direction = 1, Gap = ClassicSettingsRules.CardSpacing, AlignSelf = FlexAlign.Stretch, OnRealized = _columnRealized,
                Layout = shape.Phase == AiLyrics.SetupPhase.Ready ? null : (LayoutTransition?)s_aiHeightReflow,
                Children = kids,
            };
        }

        // ── the arms ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Unknown / Unavailable / Off (switch off; disabled with the reason when the PC cannot run it), and the
        /// card under the Error bar (switch on, so the feature can still be turned off from there).</summary>
        static Element MasterCard(in AiLyrics.Status st, bool on)
        {
            bool unknown = st == AiLyrics.Status.Unknown;
            if (!on && (unknown || st.Phase == AiLyrics.SetupPhase.Unavailable))
                return AiCard(Loc.Get(AiS.Title),
                    Loc.Get(unknown ? AiS.Sub : AiLyrics.Rules.UnavailableKey(st.Availability)),
                    AiSwitch(false, enabled: false));
            return AiCard(Loc.Get(AiS.Title), Loc.Get(AiS.Sub), AiSwitch(on || st.Enabled, enabled: true));
        }

        /// <summary>The one-time download offer: the size, Download (asking first on a metered link), the switch still on.</summary>
        static Element NeedsSetupCard(in AiLyrics.Status st) => AiCard(
            Loc.Get(AiS.Setup.Title),
            AiS.Setup.Sub(AiLyrics.Rules.FormatBytes(st.PendingDownloadBytes)),
            AiRow(
                AccentButton(Loc.Get(AiS.Setup.Action),
                    static () => AiDownloadThen(AiLyrics.Current.Peek().PendingDownloadBytes, s_aiStartDownload)),
                AiSwitch(true, enabled: true)));

        /// <summary>The file being fetched, the live "done / total · speed/s · eta" line, the bar (sweeping while the host
        /// checks or verifies), Pause and Cancel.</summary>
        static Element DownloadingCard(in AiCardShape shape, in AiLyrics.Status st, FloatSignal fraction)
        {
            Element bar = shape.DownloadIndeterminate
                ? ProgressBar.Indeterminate(AiBarWidth)
                : ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Normal, s_aiFillEase);
            string header = shape.DownloadLabel.Length > 0
                ? AiS.Downloading.Title(shape.DownloadLabel)
                : Loc.Get(AiS.Setup.Title);
            return AiCard(header, AiDownloadLine(st),
                AiRow(bar,
                    LinkButton(Loc.Get(AiS.Pause), static () => AiLyrics.PauseDownload()),
                    LinkButton(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())),
                s_aiLiveDescription);
        }

        /// <summary>Paused: what is already here, the bar held at its place in the caution colour, Resume and Cancel.</summary>
        static Element PausedCard(in AiLyrics.Status st, FloatSignal fraction) => AiCard(
            Loc.Get(AiS.Paused.Title),
            AiS.Paused.Sub(AiLyrics.Rules.FormatBytes(st.Download.Done), AiLyrics.Rules.FormatBytes(st.Download.Total)),
            AiRow(
                ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Paused, s_aiFillEase),
                StdButton(Loc.Get(AiS.Resume), static () => AiDownloadThen(AiRemainingBytes(), static () => AiLyrics.ResumeDownload())),
                LinkButton(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())));

        /// <summary>The first NPU compile: "x of y" (why, when a stale cache is rebuilt), the bar by compile weight.</summary>
        static Element PreparingCard(in AiCardShape shape, FloatSignal fraction)
        {
            string sub = shape.Finishing
                ? Loc.Get(AiS.Preparing.Finishing)
                : shape.Recompile
                    ? Loc.Get(AiS.Preparing.Again) + " " + AiS.Preparing.Sub(shape.PrepareDone, shape.PrepareTotal)
                    : AiS.Preparing.Sub(shape.PrepareDone, shape.PrepareTotal);
            Element bar = shape.PrepareTotal > 0
                ? ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Normal, s_aiFillEase)
                : ProgressBar.Indeterminate(AiBarWidth);
            return AiCard(Loc.Get(AiS.Preparing.Title), sub, bar);
        }

        /// <summary>Ready: the switch on, and inside the three behaviour switches, the languages and the files.</summary>
        static Element ReadyExpander(in AiLyrics.Status st, Signal<bool> expanded)
        {
            string ready = Loc.Get(AiS.Ready.Title);
            string description = st.NpuName.Length > 0
                ? ready + " · " + AiS.Ready.Sub(st.NpuName, st.NpuDriver)
                : ready;
            long installed = st.InstalledBytes;
            return SettingsExpander.Create(new SettingsExpander.Options
            {
                Header = Loc.Get(AiS.Title),
                Description = description,
                HeaderIcon = AiGlyph("lyrics.ai"),
                Content = Badged("lyrics.ai", s_aiExplain, AiSwitch(true, enabled: true)),
                Style = ToggleHeaderStyle(AiSwitch(true, enabled: true)),
                IsExpanded = expanded,
                Items =
                [
                    FrameOf("lyrics.ai.wordSync", Item(Loc.Get(AiS.WordSync), Loc.Get(AiS.WordSyncSub),
                        AiPrefSwitch(Dial("lyrics.ai.wordSync")), icon: AiGlyph("lyrics.ai.wordSync"))),
                    FrameOf("lyrics.ai.plainText", Item(Loc.Get(AiS.PlainText), Loc.Get(AiS.PlainTextSub),
                        AiPrefSwitch(Dial("lyrics.ai.plainText")), icon: AiGlyph("lyrics.ai.plainText"))),
                    FrameOf("lyrics.ai.batterySaver", Item(Loc.Get(AiS.BatterySaver), Loc.Get(AiS.BatterySaverSub),
                        AiPrefSwitch(Dial("lyrics.ai.batterySaver")), icon: AiGlyph("lyrics.ai.batterySaver"))),
                    FrameOf("lyrics.ai.languages", Item(Loc.Get(AiS.Languages), AiS.LanguagesSub(AiLyrics.Rules.FormatBytes(AiAverageLanguageBytes())),
                        AiLanguages(st.Languages), icon: AiGlyph("lyrics.ai.languages"))),
                    FrameOf("lyrics.ai.files", Item(Loc.Get(AiS.Files), AiS.FilesSub(AiLyrics.Rules.FormatBytes(installed)),
                        AiRow(
                            LinkButton(Loc.Get(AiS.OpenFolder), static () => AiLyrics.OpenFolder()),
                            StdButton(Loc.Get(AiS.Remove), () => AiConfirmRemove(installed))),
                        icon: AiGlyph("lyrics.ai.files"))),
                ],
            });
        }

        /// <summary>The failure: its one sentence, the raw detail behind "Details", and the recovery the kind allows. A first
        /// setup that stopped on one language's file names that language ("Couldn't download Japanese") and says why.</summary>
        static Element ErrorBar(in AiLyrics.Status st, bool details, Action<bool> setDetails)
        {
            var error = st.Error;
            var language = st.LanguageFailure;
            string detail = AiDetail(st.ErrorDetail);
            long installed = st.InstalledBytes;
            var actions = new List<Element>(3);
            if (detail.Length > 0)
                actions.Add(LinkButton(Loc.Get(AiS.Details), () => setDetails(!details)) with { Key = "ai:details" });
            if (AiLyrics.Rules.ErrorOffersRemove(error))
                actions.Add(StdButton(Loc.Get(AiS.Remove), () => AiConfirmRemove(installed)));
            if (AiLyrics.Rules.ErrorOffersRetry(error))
                actions.Add(AccentButton(Loc.Get(AiS.Retry), static () =>
                {
                    // a download error downloads again: the same metered question as Download (a model error does not)
                    if (AiLyrics.Rules.RetryLoadsModels(AiLyrics.Current.Peek().Error)) AiLyrics.Retry();
                    else AiDownloadThen(AiRemainingBytes(), static () => AiLyrics.Retry());
                }) with { Key = "ai:retry" });
            return InfoBar.Create(InfoBarSeverity.Error,
                language.IsSet ? AiS.LangError.Title(AiLyrics.LanguageName(language.Language)) : Loc.Get(AiLyrics.Rules.ErrorKey(error)),
                language.IsSet ? Loc.Get(AiLyrics.Rules.LanguageErrorKey(error)) : "",
                isClosable: false,
                actionButton: actions.Count == 0 ? null : AiRow(actions.ToArray()),
                content: AiDetailArea(detail, details));
        }

        /// <summary>One language's download failed while the feature is ready: which language, why in plain words, the raw
        /// detail (the URL) behind "Details", and Try again for THAT language. The installed languages are not mentioned:
        /// they keep working.</summary>
        static Element LanguageFailureBar(AiLyrics.LanguageFailure failure, bool details, Action<bool> setDetails)
        {
            string lang = failure.Language;
            string detail = AiDetail(failure.Detail);
            var actions = new List<Element>(2);
            if (detail.Length > 0)
                actions.Add(LinkButton(Loc.Get(AiS.Details), () => setDetails(!details)) with { Key = "ai:details" });
            actions.Add(AccentButton(Loc.Get(AiS.Retry), () =>
            {
                setDetails(false);                                                 // the next failure opens with its details shut
                AiDownloadThen(AiLanguageBytes(lang), () => AiInstallFollowed(lang));
            }) with { Key = "ai:retry" });
            return new BoxEl
            {
                Key = "ai:lang-failed", Direction = 1, AlignSelf = FlexAlign.Stretch, Layout = s_aiHeightReflow,
                Children =
                [
                    InfoBar.Create(InfoBarSeverity.Error,
                        AiS.LangError.Title(AiLyrics.LanguageName(lang)),
                        Loc.Get(AiLyrics.Rules.LanguageErrorKey(failure.Kind)),
                        isClosable: false,
                        actionButton: AiRow(actions.ToArray()),
                        content: AiDetailArea(detail, details)),
                ],
            };
        }

        /// <summary>The raw detail behind "Details", in the bar's content area under its title, reason and buttons: opening it only grows
        /// the bar (its own height ease), so the title, the reason and the buttons keep their places (in the message it re-wrapped the row
        /// into the stacked form and the buttons jumped under it). Always present, empty while shut, so the bar's structure never changes.</summary>
        static Element AiDetailArea(string detail, bool open) => new BoxEl
        {
            // its height eases on the bar's own resize curve, so the detail opens in step with the bar around it (no clip: the bar's
            // plate grows on the same curve, and a clip here cut the text's side bearings)
            Key = "ai:detail", Direction = 1, MinWidth = 0f, Shrink = 1f, Layout = MotionRecipes.CardResizeHeight,
            Padding = open && detail.Length > 0 ? new Edges4(0f, 0f, 0f, Spacing.M) : default,
            Children = open && detail.Length > 0
                ? [new TextEl(AiS.Error.Detail(detail)) { Size = InfoBar.DefaultStyle.MessageSize, Color = InfoBar.DefaultStyle.TextColor, Wrap = TextWrap.Wrap, MinWidth = 0f, Shrink = 1f }]
                : [],
        };

        // ── small builders ──────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>A keyed arm: the phase's one card fades in (rising 4 DIP) and the previous one fades out under it.</summary>
        static Element AiArm(string key, params Element[] body) => new BoxEl
        {
            Key = key, Direction = 1, Gap = ClassicSettingsRules.CardSpacing, AlignSelf = FlexAlign.Stretch,
            Enter = s_aiEnter, Exit = s_aiExit, Transition = MotionTok.StandardEnter,
            Children = body,
        };

        /// <summary>The card shape every non-Ready phase shares; the header icon is always the Windows AI sparkle.</summary>
        static Element AiCard(string header, string? description, Element? content, TemplateParts? parts = null)
            => SettingsCard.Create(new SettingsCard.Options
            {
                Header = header,
                Description = description,
                HeaderIcon = AiGlyph("lyrics.ai"),
                Content = Badged("lyrics.ai", s_aiExplain, content),
                IsActionIconVisible = false,
                Parts = parts,
            });

        /// <summary>A dial's glyph (the Windows AI sparkle for the card itself).</summary>
        static string? AiGlyph(string dialId) => GlyphOf(Dial(dialId));

        static Element AiRow(params Element[] children) => new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.S, Children = children,
        };

        /// <summary>The master switch. Each arm mounts its own (the arms are keyed per phase), so the fresh signal's value
        /// is the truth at mount; a gesture writes it and the host's answer swaps the arm.</summary>
        static Element AiSwitch(bool on, bool enabled)
            => Toggle(new Signal<bool>(on), onChange: enabled ? s_aiSetEnabled : null, isEnabled: enabled);

        /// <summary>A behaviour switch: the row's writer (written through the AI preferences' one setter, so the driver's epoch re-evaluates the song).</summary>
        static Element AiPrefSwitch(SettingsDial row)
            => Toggle(new Signal<bool>(row.Current is true), onChange: on => row.Writer.Toggle!(on));

        /// <summary>One row per aligner language in the pack: name, Installed (✓) or its size, and Download / Remove. The last
        /// installed language cannot be removed (the host refuses it too).</summary>
        static Element AiLanguages(IReadOnlyList<string> installed)
        {
            AiEnsureLanguages();
            var order = s_aiLangOrder!;
            var bytes = s_aiLangBytes!;
            var rows = new Element[order.Length];
            for (int i = 0; i < order.Length; i++)
                rows[i] = AiLanguageRow(order[i], bytes[i], AiContains(installed, order[i]), installed.Count > 1);
            return new BoxEl { Direction = 1, Gap = Spacing.XXS, AlignItems = FlexAlign.End, Children = rows };
        }

        static Element AiLanguageRow(string lang, long bytes, bool isInstalled, bool canRemove)
        {
            Element status = isInstalled
                ? AiRow(Icon(Icons.Accept, 12f, Tok.AccentDefault), Caption(Loc.Get(AiS.Lang.Installed)))
                : Caption(AiLyrics.Rules.FormatBytes(bytes));
            Element action = isInstalled
                ? canRemove ? LinkButton(Loc.Get(AiS.Lang.Remove), () => AiLyrics.RemoveLanguage(lang)) : new BoxEl()
                : StdButton(Loc.Get(AiS.Lang.Download), () => AiDownloadThen(bytes, () => AiInstallFollowed(lang)));
            return new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, MinHeight = ClassicSettingsRules.AiLanguageRowHeight,
                Children =
                [
                    new BoxEl
                    {
                        Width = ClassicSettingsRules.AiLanguageNameWidth, Shrink = 0f,
                        Children = [new TextEl(AiLyrics.LanguageName(lang)) { Size = ClassicSettingsRules.AiLanguageNameSize, LineHeight = ClassicSettingsRules.AiLanguageNameLineHeight, Color = Tok.TextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis }],
                    },
                    new BoxEl { Width = ClassicSettingsRules.AiLanguageStatusWidth, Shrink = 0f, Children = [status] },
                    new BoxEl { Width = ClassicSettingsRules.AiLanguageActionWidth, Shrink = 0f, Direction = 0, Justify = FlexJustify.End, Children = [action] },
                ],
            };
        }

        /// <summary>A language's install from inside the card: the arm that replaces the Ready card is brought into view.</summary>
        static void AiInstallFollowed(string lang)
        {
            s_aiFollow = true;
            AiLyrics.InstallLanguage(lang);
        }

        // ── verbs with a question first ─────────────────────────────────────────────────────────────────────────────────

        /// <summary>A download above the metered threshold asks first (the ONE confirm shape, Cancel the default).</summary>
        /// <summary>What a resumed download still fetches: the paused progress when there is one, else the pending total.</summary>
        static long AiRemainingBytes()
        {
            var st = AiLyrics.Current.Peek();
            long left = st.Download.Total - st.Download.Done;
            return left > 0 ? left : st.PendingDownloadBytes;
        }

        static void AiDownloadThen(long bytes, Action start)
        {
            if (AiLyrics.Rules.NeedsMeteredConfirm(Platform.Network.IsMetered, bytes))
                ConfirmThen(Loc.Get(AiS.Metered.Title), AiS.Metered.Body(AiLyrics.Rules.FormatBytes(bytes)),
                    Loc.Get(AiS.Metered.Confirm), start);
            else
                start();
        }

        /// <summary>N11: Remove confirms; files still in use go at the next start and the card says so.</summary>
        static void AiConfirmRemove(long bytes)
            => ConfirmThen(Loc.Get(AiS.RemoveConfirm.Title), AiS.RemoveConfirm.Body(AiLyrics.Rules.FormatBytes(bytes)),
                Loc.Get(AiS.RemoveConfirm.Action), static () => AiLyrics.RemoveFiles(s_aiOnRemoved));

        // ── pure helpers ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The bar sweeps while the total is unknown or the host is checking / verifying. Installing keeps the
        /// determinate fill (it follows each file, so switching would flicker the bar once per file).</summary>
        static bool AiIndeterminate(in AiLyrics.DownloadProgress d)
            => d.Phase is AiLyrics.DownloadPhase.Checking or AiLyrics.DownloadPhase.Verifying || d.Total <= 0;

        static float AiDownloadFraction(in AiLyrics.Status s)
            => s.Download.Total > 0 ? (float)Math.Clamp((double)s.Download.Done / s.Download.Total, 0, 1) : 0f;

        static float AiPrepareFraction(in AiLyrics.Status s)
            => (float)AiLyrics.Rules.PrepareFraction(s.Prepare.WeightDone, s.Prepare.WeightTotal, s.Prepare.Done, s.Prepare.Total);

        /// <summary>"12.3 / 84.0 MB · 4.2 MB/s · 18 s left", or the step's own word while it checks, verifies or installs, or
        /// why the download waits ("No connection", "Not enough space": the transfer engine's gate, which lifts by itself).</summary>
        static string AiDownloadLine(in AiLyrics.Status s)
        {
            var d = s.Download;
            if (d.Waiting.Length > 0) return d.Waiting;
            switch (d.Phase)
            {
                case AiLyrics.DownloadPhase.Checking: return Loc.Get(AiS.Checking);
                case AiLyrics.DownloadPhase.Verifying: return Loc.Get(AiS.Verifying);
                case AiLyrics.DownloadPhase.Installing: return Loc.Get(AiS.Installing);
            }
            string metric = AiS.Downloading.Metric(AiLyrics.Rules.FormatBytes(d.Done), AiLyrics.Rules.FormatBytes(d.Total),
                AiLyrics.Rules.FormatBytes((long)Math.Max(0, d.BytesPerSecond)));
            string etaKey = AiLyrics.Rules.EtaKey(AiLyrics.Rules.EtaSeconds(d.Done, d.Total, d.BytesPerSecond), out int n);
            return metric + " · " + (n > 0 ? Loc.Format(etaKey, ("n", n)) : Loc.Get(etaKey));
        }

        /// <summary>The host's raw detail ("1.2 GB|C:\" for a full disk) as one readable line.</summary>
        static string AiDetail(string raw)
            => string.IsNullOrWhiteSpace(raw)
                ? ""
                : string.Join(" · ", raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        static bool AiContains(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The pack's languages in the manifest's order (the one order of every theme and of the host,
        /// <see cref="AiLyrics.PackManifest.LanguageOrder"/>) and each one's download size — read once from the embedded
        /// manifest (in memory; no disk).</summary>
        static void AiEnsureLanguages()
        {
            if (s_aiLangOrder is not null) return;
            var langs = AiLyrics.PackManifest.Embedded.Languages;
            var order = AiLyrics.PackManifest.Embedded.LanguageOrder;
            var bytes = new long[order.Count];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = AiLyrics.Pack.DownloadBytes(langs[order[i]]);
            s_aiLangBytes = bytes;
            s_aiLangOrder = [.. order];
        }

        /// <summary>One pack language's download size (what its Try again fetches at most).</summary>
        static long AiLanguageBytes(string lang)
        {
            AiEnsureLanguages();
            int i = Array.IndexOf(s_aiLangOrder!, lang);
            return i >= 0 ? s_aiLangBytes![i] : 0;
        }

        static long AiAverageLanguageBytes()
        {
            AiEnsureLanguages();
            var bytes = s_aiLangBytes!;
            if (bytes.Length == 0) return 0;
            long sum = 0;
            for (int i = 0; i < bytes.Length; i++) sum += bytes[i];
            return sum / bytes.Length;
        }
    }
}
