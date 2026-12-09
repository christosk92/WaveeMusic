// ── Themes/WinUi/Structure/Views/Screens/WinUiSettings.Body.Lyrics.cs — Lyrics & Now playing's WinUI cards: the sliders, the faces, the AI lyrics card ───────
//
// The lyrics blur (0..100, 0 turns it off), the full screen's sensitivity, sync offset and artist dimming are sliders over each dial's own range (the
// registry carries no range). The player style's finish, the full screen's spectrum and the mini player's face word their choices here (the finishes and the
// faces are the player styles' names; the spectrum the stage options' words). The on-device AI lyrics card (plan docs/plans/wavee/ai-lyrics-sync-implementation.md
// §4.3) is ONE component bound to AiLyrics.Current: it only reads signals and calls the host's verbs (no file, no task, no wait). Its master switch is the AI
// module's own verb; its three behaviour switches are the child dials' writers; the per-language and per-file verbs stay the module's.
//
// THREE RATES, THREE BINDINGS (a 10 Hz download never re-renders the page, and never even re-renders the card):
//   • the card's SHAPE (phase, error, sizes, the file label…) is a UseComputed over Current: an equality-gated memo, so the card re-renders only when what it
//     draws as structure changes;
//   • the bars bind FloatSignals written by a passive effect (compositor/relayout only, the fill eased by a reflow PartFill);
//   • the "12.3 / 84.0 MB · 4.2 MB/s · 18 s left" line is a description bound to a static Func (relayout of one run).
// NO LAYOUT JUMPS: every phase is ONE card (Ready: ONE expander) in a keyed arm that fades in (Dy 4) and out, inside a column whose height reflows
// (MotionTok.ControlNormal) so the rows below glide instead of jumping. While Ready the column drops its reflow: the expander animates its own disclosure.
// A language's Download (or its Try again) swaps the tall open expander for the short Downloading card under the user's scroll offset, which would leave the
// card above the view: the swap that a click in the card started glides the card back into view (a minimal move; none when it is still on screen).

using System.Globalization;
using FluentGpu;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;
using AiS = Wavee.Strings.Settings.Lyrics.Ai;

namespace Wavee.Themes.WinUi;

internal static partial class WinUiSettings
{
    // ══ 1. THE SLIDERS ════════════════════════════════════════════════════════════════════════════════════════════

    static readonly Slider.SliderOptions s_lyricsBlurOptions = new()
    {
        Min = 0f, Max = 100f, Step = 1f, TickFrequency = 25f, IsThumbToolTipEnabled = true,
        ThumbToolTipValueConverter = static v => ((int)MathF.Round(v)).ToString(CultureInfo.InvariantCulture) + "%",
    };
    static readonly Slider.SliderOptions s_stageSensitivityOptions = new()
    {
        Min = 0.3f, Max = 1.5f, Step = 0.05f, TickFrequency = 0.3f, IsThumbToolTipEnabled = true,
        ThumbToolTipValueConverter = static v => ((int)MathF.Round(v * 100f)).ToString(CultureInfo.InvariantCulture) + "%",
    };
    static readonly Slider.SliderOptions s_stageSyncOptions = new()
    {
        Min = -500f, Max = 500f, Step = 10f, TickFrequency = 250f, IsThumbToolTipEnabled = true,
        ThumbToolTipValueConverter = static v => ((int)MathF.Round(v)).ToString(CultureInfo.InvariantCulture) + " ms",
    };
    static readonly Slider.SliderOptions s_heroDimOptions = s_lyricsBlurOptions;

    /// <summary>The lyrics blur: the 0..100 slider (0 turns the blur off).</summary>
    static Element LyricsBlurCard(RowCtx x) => DialCard(BaseCard(x, DialSlider(x.Row, s_lyricsBlurOptions, WinUiSettingsRules.SliderLength)));

    /// <summary>The full screen visualizer's sensitivity (30 % to 150 %).</summary>
    static Element StageSensitivityCard(RowCtx x) => DialCard(BaseCard(x, DialSlider(x.Row, s_stageSensitivityOptions, WinUiSettingsRules.SliderLength)));

    /// <summary>The full screen lyrics' sync offset (-500 to 500 ms).</summary>
    static Element StageSyncCard(RowCtx x) => DialCard(BaseCard(x, DialSlider(x.Row, s_stageSyncOptions, WinUiSettingsRules.SliderLength)));

    /// <summary>The artist layout's photo dimming (0..100).</summary>
    static Element HeroDimCard(RowCtx x) => DialCard(BaseCard(x, DialSlider(x.Row, s_heroDimOptions, WinUiSettingsRules.SliderLength)));

    // ══ 2. THE WORDED CHOICES ═════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The player style's finish (Vinyl, Pocket): the style's finishes by name.</summary>
    static Element FinishCard(RowCtx x)
    {
        var style = Rail.PlayerCatalog.ById(Rail.PlayerPrefs.StylePeek());
        var labels = new string[style.Finishes.Length];
        for (int i = 0; i < labels.Length; i++) labels[i] = Loc.Get(style.Finishes[i].LabelKey);
        return DialCard(BaseCard(x, labels.Length == 0 ? null : DialCombo(x.Row, labels, WinUiSettingsRules.NpvComboWidth)));
    }

    /// <summary>The spectrum under the cover (the large-art and centred layouts): Bars · Ring · Line · Off, the stage options' words.</summary>
    static Element SpectrumCard(RowCtx x)
    {
        var row = x.Row;
        var dial = row.Dial;
        string[] labels = row.Choices.Length > 0 ? [.. row.Choices]
            : [Loc.Get(Strings.Stage.Spectrum.Bars), Loc.Get(Strings.Stage.Spectrum.Ring), Loc.Get(Strings.Stage.Spectrum.Line), Loc.Get(Strings.Stage.Spectrum.Off)];
        Element control = Selector(labels, new Signal<int>(row.Value is int at ? at : -1), i =>
        {
            if (dial.Writer.Choose is { } choose && choose(i)) Settings.Bump();
        });
        return DialCard(BaseCard(x, control));
    }

    /// <summary>The mini player's face: the player styles' names and Lyrics, in a combo (the generic picker would be as wide as the style list's words).</summary>
    static Element MiniFaceCard(RowCtx x) => DialCard(BaseCard(x, DialCombo(x.Row, x.Row.Choices, WinUiSettingsRules.NpvComboWidth)));

    // ══ 3. THE ON-DEVICE AI LYRICS CARD ═══════════════════════════════════════════════════════════════════════════

    /// <summary>The Settings card (Appearance › Lyrics, right after the blur row). Its own component: progress and phase
    /// changes re-render only the card.</summary>
    static Element AiLyricsCard(RowCtx x)
        => Embed.Comp(new AiCardProps(x), static () => new AiLyricsCardView()) with { Key = "appearance.ai-lyrics" };

    sealed record AiCardProps(RowCtx X);

    /// <summary>The card. Every static it needs lives here, so nothing runs in the page's own type initializer.</summary>
    sealed class AiLyricsCardView : SettingsComponent
    {
        const float AiBarWidth = WinUiSettingsRules.AiBarWidth;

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

        static string[]? s_aiLangOrder;
        static long[]? s_aiLangBytes;

        /// <summary>A language's install was started from inside the card: the next phase change brings the card into view.</summary>
        static bool s_aiFollow;

        NodeHandle _column;
        readonly Action<NodeHandle> _columnRealized;

        public AiLyricsCardView() => _columnRealized = h => _column = h;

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
            var x = UseProps<AiCardProps>().X;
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
            // The Ready expander's open state lives with the row's host: it survives the arm swap (a language download swaps the arm out
            // and back) but not a remount, so a theme switch mounts the page collapsed like a fresh navigation (Q26); a link to one of
            // its rows opens it (the arrival).
            var expanded = x.Expanded;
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
                AiLyrics.SetupPhase.NeedsSetup => AiArm("ai:setup", NeedsSetupCard(x, st)),
                AiLyrics.SetupPhase.Downloading => AiArm("ai:download", DownloadingCard(x, shape, st, download)),
                AiLyrics.SetupPhase.Paused => AiArm("ai:paused", PausedCard(x, st, download)),
                AiLyrics.SetupPhase.Preparing => AiArm("ai:prepare", PreparingCard(x, shape, prepare)),
                // a language whose download failed says so under the card (the installed languages keep working); it arrives
                // with the Ready arm itself (the download's arm swaps out), and its Details glide (the bar's own height reflow)
                AiLyrics.SetupPhase.Ready => st.LanguageFailure.IsSet
                    ? AiArm("ai:ready", ReadyExpander(x, st, expanded), LanguageFailureBar(st.LanguageFailure, langDetails, setLangDetails))
                    : AiArm("ai:ready", ReadyExpander(x, st, expanded)),
                AiLyrics.SetupPhase.Error => AiArm("ai:error", ErrorBar(st, details, setDetails), MasterCard(x, st, on: true)),
                // Unknown (before the boot scan), Unavailable and Off share one shape: the switch only changes state.
                _ => AiArm("ai:off", MasterCard(x, st, on: false)),
            };

            bool showDeferred = deferred && shape.Phase is AiLyrics.SetupPhase.Off or AiLyrics.SetupPhase.NeedsSetup;
            var kids = new Element[showDeferred ? 2 : 1];
            kids[0] = arm;
            if (showDeferred)
                kids[1] = AiArm("ai:deferred", InfoBar.Create(InfoBarSeverity.Informational, "", Loc.Get(AiS.RemoveDeferred),
                    onClose: s_aiDismissDeferred, isClosable: true));

            return new BoxEl
            {
                Direction = 1, Gap = WinUiSettingsRules.CardSpacing, AlignSelf = FlexAlign.Stretch, OnRealized = _columnRealized,
                Layout = shape.Phase == AiLyrics.SetupPhase.Ready ? null : (LayoutTransition?)s_aiHeightReflow,
                Children = kids,
            };
        }

        // ── the arms ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>Unknown / Unavailable / Off (switch off; disabled with the reason when the PC cannot run it), and the
        /// card under the Error bar (switch on, so the feature can still be turned off from there).</summary>
        static Element MasterCard(RowCtx x, in AiLyrics.Status st, bool on)
        {
            bool unknown = st == AiLyrics.Status.Unknown;
            if (!on && (unknown || st.Phase == AiLyrics.SetupPhase.Unavailable))
                return AiCard(x, Loc.Get(AiS.Title),
                    Loc.Get(unknown ? AiS.Sub : AiLyrics.Rules.UnavailableKey(st.Availability)),
                    AiSwitch(false, enabled: false));
            return AiCard(x, Loc.Get(AiS.Title), Loc.Get(AiS.Sub), AiSwitch(on || st.Enabled, enabled: true));
        }

        /// <summary>The one-time download offer: the size, Download (asking first on a metered link), the switch still on.</summary>
        static Element NeedsSetupCard(RowCtx x, in AiLyrics.Status st) => AiCard(x, 
            Loc.Get(AiS.Setup.Title),
            AiS.Setup.Sub(AiLyrics.Rules.FormatBytes(st.PendingDownloadBytes)),
            AiRow(
                AccentButton(Loc.Get(AiS.Setup.Action),
                    static () => AiDownloadThen(AiLyrics.Current.Peek().PendingDownloadBytes, s_aiStartDownload)),
                AiSwitch(true, enabled: true)));

        /// <summary>The file being fetched, the live "done / total · speed/s · eta" line, the bar (sweeping while the host
        /// checks or verifies), Pause and Cancel.</summary>
        static Element DownloadingCard(RowCtx x, in AiCardShape shape, in AiLyrics.Status st, FloatSignal fraction)
        {
            Element bar = shape.DownloadIndeterminate
                ? ProgressBar.Indeterminate(AiBarWidth)
                : ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Normal, s_aiFillEase);
            string header = shape.DownloadLabel.Length > 0
                ? AiS.Downloading.Title(shape.DownloadLabel)
                : Loc.Get(AiS.Setup.Title);
            return AiCard(x, header, AiDownloadLine(st),
                AiRow(bar,
                    LinkButton(Loc.Get(AiS.Pause), static () => AiLyrics.PauseDownload()),
                    LinkButton(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())),
                Prop.Of(s_aiDownloadLine));
        }

        /// <summary>Paused: what is already here, the bar held at its place in the caution colour, Resume and Cancel.</summary>
        static Element PausedCard(RowCtx x, in AiLyrics.Status st, FloatSignal fraction) => AiCard(x, 
            Loc.Get(AiS.Paused.Title),
            AiS.Paused.Sub(AiLyrics.Rules.FormatBytes(st.Download.Done), AiLyrics.Rules.FormatBytes(st.Download.Total)),
            AiRow(
                ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Paused, s_aiFillEase),
                StdButton(Loc.Get(AiS.Resume), static () => AiDownloadThen(AiRemainingBytes(), static () => AiLyrics.ResumeDownload())),
                LinkButton(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())));

        /// <summary>The first NPU compile: "x of y" (why, when a stale cache is rebuilt), the bar by compile weight.</summary>
        static Element PreparingCard(RowCtx x, in AiCardShape shape, FloatSignal fraction)
        {
            string sub = shape.Finishing
                ? Loc.Get(AiS.Preparing.Finishing)
                : shape.Recompile
                    ? Loc.Get(AiS.Preparing.Again) + " " + AiS.Preparing.Sub(shape.PrepareDone, shape.PrepareTotal)
                    : AiS.Preparing.Sub(shape.PrepareDone, shape.PrepareTotal);
            Element bar = shape.PrepareTotal > 0
                ? ProgressBar.Create(fraction, AiBarWidth, ProgressBarState.Normal, s_aiFillEase)
                : ProgressBar.Indeterminate(AiBarWidth);
            return AiCard(x, Loc.Get(AiS.Preparing.Title), sub, bar);
        }

        /// <summary>Ready: the switch on, and inside the three behaviour switches, the languages and the files, each hosted as its child dial (a link to
        /// "word-by-word" opens the expander and lands on its row).</summary>
        static Element ReadyExpander(RowCtx x, in AiLyrics.Status st, Signal<bool> expanded)
        {
            string ready = Loc.Get(AiS.Ready.Title);
            string description = st.NpuName.Length > 0
                ? ready + " · " + AiS.Ready.Sub(st.NpuName, st.NpuDriver)
                : ready;
            long installed = st.InstalledBytes;
            var items = new List<Element>(5)
            {
                AiPrefItem(x, "lyrics.ai.wordSync", Loc.Get(AiS.WordSync), Loc.Get(AiS.WordSyncSub)),
                AiPrefItem(x, "lyrics.ai.plainText", Loc.Get(AiS.PlainText), Loc.Get(AiS.PlainTextSub)),
                AiPrefItem(x, "lyrics.ai.batterySaver", Loc.Get(AiS.BatterySaver), Loc.Get(AiS.BatterySaverSub)),
                HostedItem(x, "lyrics.ai.languages", PlainItem(Loc.Get(AiS.Languages), AiS.LanguagesSub(AiLyrics.Rules.FormatBytes(AiAverageLanguageBytes())),
                    AiLanguages(st.Languages))),
                HostedItem(x, "lyrics.ai.files", PlainItem(Loc.Get(AiS.Files), AiS.FilesSub(AiLyrics.Rules.FormatBytes(installed)),
                    AiRow(
                        LinkButton(Loc.Get(AiS.OpenFolder), static () => AiLyrics.OpenFolder()),
                        StdButton(Loc.Get(AiS.Remove), () => AiConfirmRemove(installed))))),
            };
            var header = BaseCard(x, AiSwitch(true, enabled: true)) with { Label = Loc.Get(AiS.Title), Description = description };
            return Expander(header, items, expanded);
        }

        /// <summary>A behaviour switch's item: the child dial's switch (written through the AI preferences' one setter), hosted.</summary>
        static Element AiPrefItem(RowCtx x, string id, string label, string sub)
        {
            var child = Child(x, id);
            var dial = child?.Dial ?? Dial(id);
            return HostedItem(x, id, PlainItem(label, sub, AiPrefSwitch(dial)));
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
            Key = key, Direction = 1, Gap = WinUiSettingsRules.CardSpacing, AlignSelf = FlexAlign.Stretch,
            Enter = s_aiEnter, Exit = s_aiExit, Transition = MotionTok.StandardEnter,
            Children = body,
        };

        /// <summary>The card shape every non-Ready phase shares: the row card of the AI lyrics dial (its badge after the label), a bound description
        /// for the download's live line.</summary>
        static Element AiCard(RowCtx x, string header, string? description, Element? content, Prop<string>? live = null)
            => DialCard(BaseCard(x, content) with { Label = header, Description = description, LiveDescription = live });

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
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Spacing.M, MinHeight = WinUiSettingsRules.AiLanguageRowHeight,
                Children =
                [
                    new BoxEl
                    {
                        Width = WinUiSettingsRules.AiLanguageNameWidth, Shrink = 0f,
                        Children = [new TextEl(AiLyrics.LanguageName(lang)) { Size = WinUiSettingsRules.AiLanguageNameSize, LineHeight = WinUiSettingsRules.AiLanguageNameLineHeight, Color = Tok.TextPrimary, MaxLines = 1, Trim = TextTrim.CharacterEllipsis }],
                    },
                    new BoxEl { Width = WinUiSettingsRules.AiLanguageStatusWidth, Shrink = 0f, Children = [status] },
                    new BoxEl { Width = WinUiSettingsRules.AiLanguageActionWidth, Shrink = 0f, Direction = 0, Justify = FlexJustify.End, Children = [action] },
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

        /// <summary>"12.3 / 84.0 MB · 4.2 MB/s · 18 s left", or the step's own word while it checks, verifies or installs.</summary>
        static string AiDownloadLine(in AiLyrics.Status s)
        {
            var d = s.Download;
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
