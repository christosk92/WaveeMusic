// ── Themes/Zune/Structure/Views/Screens/ZuneSettings.Ai.cs — the on-device AI lyrics card (themes plan 6.3, Z8b; settings rework phase 4) ─────────────
//
// Lyrics & Now playing › Lyrics, where the `lyrics.ai` dial lives. ONE component bound to `AiLyrics.Current`: it only reads signals and calls the module's verbs
// (no file, no task, no wait). The master switch is the module's own verb and the three behaviour switches are the dial's children (`lyrics.ai.wordSync`,
// `lyrics.ai.plainText`, `lyrics.ai.batterySaver`, each keyed as its row); the per-language and per-file verbs stay the module's (`InstallLanguage`,
// `RemoveLanguage`, `OpenFolder`, `RemoveFiles`), drawn as the `lyrics.ai.languages` and `lyrics.ai.files` rows.
//
// The phase decides the main row's words and controls: off / unavailable (the switch alone, greyed with its reason), the one-time download offer, downloading
// (the live line, the bar, pause and cancel), paused, preparing (the first compile, by weight), ready (the switch on, then the three behaviour switches, the
// languages and the files) and the failure. The rows of one phase are the same two nodes whatever the phase (the main row and the extras below it), so a phase
// change re-words the row in place and the ready extras come and go below it: nothing above or beside them moves. A language's Download (or its Try again)
// takes the extras away under the user's scroll offset, which would leave the main row above the view: the phase change that a click in the rows started glides
// the rows back into view (a minimal move; none when they are still on screen).

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming;
using static FluentGpu.Dsl.Ui;
using Wavee.Theming.Contracts;
using AiS = Wavee.Strings.Settings.Lyrics.Ai;
using Z = Wavee.Themes.Zune.ZuneSettingsRules;

namespace Wavee.Themes.Zune;

internal static partial class ZuneSettings
{
    sealed record AiArgs(SettingsBodyRow Row, SettingsArrival Focus);

    /// <summary>The AI lyrics rows. Its own component: progress and phase changes re-render only these rows.</summary>
    sealed class AiLyricsRow : ZuneScreenComponent
    {
        AiArgs _args = null!;
        SettingsArrival _mainFocus = SettingsArrival.None;

        static string[]? s_langOrder;
        static long[]? s_langBytes;

        readonly Signal<bool> _removeDeferred = new(false);
        readonly Signal<bool> _details = new(false);
        readonly Signal<bool> _langDetails = new(false);

        /// <summary>A language's install was started from inside the rows: the next phase change brings them into view.</summary>
        static bool s_follow;

        NodeHandle _column;
        readonly Action<NodeHandle> _columnRealized;

        public AiLyricsRow() => _columnRealized = h => _column = h;

        public override Element Render()
        {
            var k = new ZuneKit(UseLayout());
            _args = UseProps<AiArgs>();
            // The module paints its status only while this card is visible, so it can stop work nobody is watching.
            UseEffect(static () =>
            {
                AiLyrics.SettingsCardVisible = true;
                return (Action?)(static () => AiLyrics.SettingsCardVisible = false);
            }, DepKey.Empty);
            UseActivation(onActivated: static () => AiLyrics.SettingsCardVisible = true, onDeactivated: static () => AiLyrics.SettingsCardVisible = false);
            _ = SettingsFacts.AiLyricsEpoch.Value;
            var st = AiLyrics.Current.Value;
            var phase = st.Phase;
            UseLayoutEffect(() =>
            {
                bool follow = s_follow;
                s_follow = false;
                if (follow && phase != AiLyrics.SetupPhase.Ready)
                    Context.Scene?.BringIntoView(_column, float.NaN, Design.Reduced ? ScrollMove.Immediate : ScrollMove.Glide, ScrollEdgeCueResolver.DefaultBandDip);
            }, DepKey.From((int)phase));
            // A link to one of the card's switches while the card is in a phase that does not draw them lands on the main row (the arrival's fallback), so
            // the main row's label is the one that lights.
            var focus = _args.Focus;
            _mainFocus = st.Phase != AiLyrics.SetupPhase.Ready && string.Equals(focus.Parent, _args.Row.Id, StringComparison.Ordinal)
                ? focus with { DialId = _args.Row.Id } : focus;
            bool unknown = st == AiLyrics.Status.Unknown;
            var kids = new List<Element>(8);

            switch (st.Phase)
            {
                case AiLyrics.SetupPhase.NeedsSetup:
                    kids.Add(MainRow(k, Loc.Get(AiS.Setup.Title), AiS.Setup.Sub(AiLyrics.Rules.FormatBytes(st.PendingDownloadBytes)),
                        k.Cmd(Loc.Get(AiS.Setup.Action), () => DownloadThen(st.PendingDownloadBytes, static () => AiLyrics.StartDownload()), accent: true),
                        Master(k, true, true)));
                    break;
                case AiLyrics.SetupPhase.Downloading:
                    kids.Add(MainRow(k, st.Download.Label.Length > 0 ? AiS.Downloading.Title(st.Download.Label) : Loc.Get(AiS.Setup.Title), DownloadLine(st),
                        DownloadBar(st), k.Cmd(Loc.Get(AiS.Pause), static () => AiLyrics.PauseDownload()),
                        k.Cmd(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())));
                    break;
                case AiLyrics.SetupPhase.Paused:
                    kids.Add(MainRow(k, Loc.Get(AiS.Paused.Title), AiS.Paused.Sub(AiLyrics.Rules.FormatBytes(st.Download.Done), AiLyrics.Rules.FormatBytes(st.Download.Total)),
                        ZuneKit.Bar(Fraction(st.Download.Done, st.Download.Total), Z.AiBarWidth, ProgressBarState.Paused),
                        k.Cmd(Loc.Get(AiS.Resume), () => DownloadThen(Remaining(st), static () => AiLyrics.ResumeDownload()), accent: true),
                        k.Cmd(Loc.Get(AiS.Cancel), static () => AiLyrics.CancelDownload())));
                    break;
                case AiLyrics.SetupPhase.Preparing:
                    kids.Add(MainRow(k, Loc.Get(AiS.Preparing.Title), PrepareLine(st), PrepareBar(st)));
                    break;
                case AiLyrics.SetupPhase.Ready:
                    kids.Add(MainRow(k, Loc.Get(AiS.Title),
                        st.NpuName.Length > 0 ? Loc.Get(AiS.Ready.Title) + " · " + AiS.Ready.Sub(st.NpuName, st.NpuDriver) : Loc.Get(AiS.Ready.Title),
                        Master(k, true, true)));
                    foreach (var child in _args.Row.Children)
                        if (child.Kind == SettingsRowKind.Toggle) kids.Add(ChildToggle(k, child));
                    kids.Add(ChildRow(k, LanguagesDial, Loc.Get(AiS.Languages), AiS.LanguagesSub(AiLyrics.Rules.FormatBytes(AverageLanguageBytes())),
                        Languages(k, st.Languages)));
                    // a language whose download failed says so right under the languages (the installed ones keep working)
                    if (st.LanguageFailure.IsSet) kids.Add(LanguageFailureBar(k, st.LanguageFailure));
                    long installed = st.InstalledBytes;
                    kids.Add(ChildRow(k, FilesDial, Loc.Get(AiS.Files), AiS.FilesSub(AiLyrics.Rules.FormatBytes(installed)),
                        new BoxEl
                        {
                            Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.ControlGap, Wrap = true, MinWidth = 0f,
                            Children =
                            [
                                k.Cmd(Loc.Get(AiS.OpenFolder), static () => AiLyrics.OpenFolder()),
                                k.Cmd(Loc.Get(AiS.Remove), () => ConfirmRemove(installed)),
                            ],
                        }));
                    break;
                case AiLyrics.SetupPhase.Error:
                    kids.Add(MainRow(k, Loc.Get(AiS.Title), Loc.Get(AiS.Sub), Master(k, true, true)));
                    kids.Add(ErrorBar(k, st));
                    break;
                default:
                    // Unknown (before the boot scan), Unavailable and Off share one shape: the switch only changes state.
                    bool unavailable = unknown || st.Phase == AiLyrics.SetupPhase.Unavailable;
                    kids.Add(MainRow(k, Loc.Get(AiS.Title),
                        unavailable ? Loc.Get(unknown ? AiS.Sub : AiLyrics.Rules.UnavailableKey(st.Availability)) : Loc.Get(AiS.Sub),
                        Master(k, !unavailable && st.Enabled, !unavailable)));
                    break;
            }

            if (_removeDeferred.Value && st.Phase is AiLyrics.SetupPhase.Off or AiLyrics.SetupPhase.NeedsSetup)
                kids.Add(ZuneKit.Notice(InfoBarSeverity.Informational, "", Loc.Get(AiS.RemoveDeferred)) with { Key = "zs:ai:deferred" });

            return new BoxEl
            {
                Key = "zs:ai:rows", Direction = 1, Gap = Z.RowGap, AlignSelf = FlexAlign.Stretch, MinWidth = 0f, Animate = ZuneMotion.ColumnCollapse,
                OnRealized = _columnRealized,
                Children = kids.ToArray(),
            };
        }

        /// <summary>The main row: ONE node in every phase (its words and controls change), keyed as the dial's row, with its "see it" and its clip.</summary>
        Element MainRow(ZuneKit k, string title, string? hint, params Element[] controls)
        {
            var row = _args.Row;
            string key = SettingsKeys.ZuneRow(row.Id);
            BoxEl line = k.Row(key, LabelOf(_mainFocus, row.Id, ZuneText.Label(title)), hint, new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.ControlGap, Wrap = true, MinWidth = 0f, Children = controls,
            }, after: row.Explain is not null ? SeeIt(k, row.Id) : null);
            if (row.Explain is not { } info) return line with { OnRealized = NoteRow(row.Id) };
            return new BoxEl
            {
                Key = key, Direction = 1, AlignSelf = FlexAlign.Stretch, MinWidth = 0f, OnRealized = NoteRow(row.Id),
                Children = [line with { Key = key + ":line" }, ExplainSlot(info)],
            };
        }

        /// <summary>A behaviour switch (a child dial): its words, its switch through its writer, keyed as its row.</summary>
        Element ChildToggle(ZuneKit k, SettingsBodyRow child)
        {
            var writer = child.Writer;
            return k.Row(SettingsKeys.ZuneRow(child.Id), LabelOf(_args.Focus, child.Id, ZuneText.Label(child.Label)), child.Description,
                k.Switch(child.Value is true, on => { if (writer.Toggle?.Invoke(on) == true) Settings.Bump(); }, child.Enabled), child.Enabled)
                with { OnRealized = NoteRow(child.Id) };
        }

        /// <summary>A row of the card's own (the languages, the files), keyed as its dial's row.</summary>
        Element ChildRow(ZuneKit k, string dialId, string title, string? hint, Element control)
            => k.Row(SettingsKeys.ZuneRow(dialId), LabelOf(_args.Focus, dialId, ZuneText.Label(title)), hint, control) with { OnRealized = NoteRow(dialId) };

        /// <summary>The master switch: the module's own verb. A fresh signal per render carries the live value.</summary>
        static Element Master(ZuneKit k, bool on, bool enabled)
            => k.Switch(on, enabled ? static v => AiLyrics.SetEnabled(v) : null, enabled);

        const string LanguagesDial = "lyrics.ai.languages", FilesDial = "lyrics.ai.files";

        /// <summary>The failure. A first setup that stopped on one language's file names that language and says why.</summary>
        Element ErrorBar(ZuneKit k, in AiLyrics.Status st)
        {
            var error = st.Error;
            var language = st.LanguageFailure;
            string detail = Detail(st.ErrorDetail);
            long installed = st.InstalledBytes;
            var actions = new List<Element>(3);
            if (detail.Length > 0) actions.Add(k.Cmd(Loc.Get(AiS.Details), () => _details.Value = !_details.Peek()) with { Key = "zs:ai:details" });
            if (AiLyrics.Rules.ErrorOffersRemove(error)) actions.Add(k.Cmd(Loc.Get(AiS.Remove), () => ConfirmRemove(installed)));
            if (AiLyrics.Rules.ErrorOffersRetry(error))
                actions.Add(k.Cmd(Loc.Get(AiS.Retry), static () =>
                {
                    // a download error downloads again: the same metered question as Download (a model error does not)
                    if (AiLyrics.Rules.RetryLoadsModels(AiLyrics.Current.Peek().Error)) AiLyrics.Retry();
                    else DownloadThen(Remaining(AiLyrics.Current.Peek()), static () => AiLyrics.Retry());
                }, accent: true) with { Key = "zs:ai:retry" });
            string shown = _details.Value && detail.Length > 0 ? AiS.Error.Detail(detail) : "";
            return ZuneKit.Notice(InfoBarSeverity.Error,
                language.IsSet ? AiS.LangError.Title(AiLyrics.LanguageName(language.Language)) : Loc.Get(AiLyrics.Rules.ErrorKey(error)),
                language.IsSet ? Join(Loc.Get(AiLyrics.Rules.LanguageErrorKey(error)), shown) : shown,
                actions.Count == 0 ? null : new BoxEl { Direction = 0, Gap = Z.ControlGap, AlignItems = FlexAlign.Center, Children = actions.ToArray() })
                with { Key = "zs:ai:error" };
        }

        /// <summary>One language's download failed while the feature is ready: which language, why in plain words, the raw
        /// detail (the URL) behind "Details", and Try again for THAT language.</summary>
        Element LanguageFailureBar(ZuneKit k, AiLyrics.LanguageFailure failure)
        {
            string lang = failure.Language;
            string detail = Detail(failure.Detail);
            var actions = new List<Element>(2);
            if (detail.Length > 0) actions.Add(k.Cmd(Loc.Get(AiS.Details), () => _langDetails.Value = !_langDetails.Peek()) with { Key = "zs:ai:details" });
            actions.Add(k.Cmd(Loc.Get(AiS.Retry), () =>
            {
                _langDetails.Value = false;                                        // the next failure opens with its details shut
                DownloadThen(LanguageBytes(lang), () => InstallFollowed(lang));
            }, accent: true) with { Key = "zs:ai:retry" });
            return ZuneKit.Notice(InfoBarSeverity.Error, AiS.LangError.Title(AiLyrics.LanguageName(lang)),
                Join(Loc.Get(AiLyrics.Rules.LanguageErrorKey(failure.Kind)), _langDetails.Value && detail.Length > 0 ? AiS.Error.Detail(detail) : ""),
                new BoxEl { Direction = 0, Gap = Z.ControlGap, AlignItems = FlexAlign.Center, Wrap = true, MinWidth = 0f, Children = actions.ToArray() })
                with { Key = "zs:ai:lang-failed" };
        }

        /// <summary>A language's install from inside the rows: the phase change it causes brings the rows into view.</summary>
        static void InstallFollowed(string lang)
        {
            s_follow = true;
            AiLyrics.InstallLanguage(lang);
        }

        static string Join(string a, string b) => b.Length == 0 ? a : a.Length == 0 ? b : a + " " + b;

        Element DownloadBar(in AiLyrics.Status st)
            => Indeterminate(st.Download) ? ProgressBar.Indeterminate(Z.AiBarWidth) : ZuneKit.Bar(Fraction(st.Download.Done, st.Download.Total), Z.AiBarWidth);

        static Element PrepareBar(in AiLyrics.Status st)
            => st.Prepare.Total > 0
                ? ZuneKit.Bar((float)AiLyrics.Rules.PrepareFraction(st.Prepare.WeightDone, st.Prepare.WeightTotal, st.Prepare.Done, st.Prepare.Total), Z.AiBarWidth)
                : ProgressBar.Indeterminate(Z.AiBarWidth);

        static string PrepareLine(in AiLyrics.Status st)
            => st.Prepare.Finishing
                ? Loc.Get(AiS.Preparing.Finishing)
                : st.Prepare.Recompile
                    ? Loc.Get(AiS.Preparing.Again) + " " + AiS.Preparing.Sub(st.Prepare.Done, st.Prepare.Total)
                    : AiS.Preparing.Sub(st.Prepare.Done, st.Prepare.Total);

        // ── languages ────────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>One line per aligner language in the pack: name, Installed or its size, and Download / Remove. The last installed language cannot be removed.</summary>
        Element Languages(ZuneKit k, IReadOnlyList<string> installed)
        {
            EnsureLanguages();
            var order = s_langOrder!;
            var bytes = s_langBytes!;
            var rows = new Element[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                string lang = order[i];
                long size = bytes[i];
                bool have = Contains(installed, lang);
                Element status = have
                    ? ZuneText.Meta(Loc.Get(AiS.Lang.Installed)) with { Color = R.Ink.AccentDecor }
                    : ZuneText.Meta(AiLyrics.Rules.FormatBytes(size));
                Element action = have
                    ? installed.Count > 1 ? k.Cmd(Loc.Get(AiS.Lang.Remove), () => AiLyrics.RemoveLanguage(lang)) : new BoxEl()
                    : k.Cmd(Loc.Get(AiS.Lang.Download), () => DownloadThen(size, () => InstallFollowed(lang)), accent: true);
                rows[i] = new BoxEl
                {
                    Key = "zs:ai:lang:" + lang, Direction = 0, AlignItems = FlexAlign.Center, Gap = Z.ControlGap, MinHeight = Z.AiLanguageRowHeight,
                    Children =
                    [
                        new BoxEl { Width = Z.AiLanguageNameWidth, Shrink = 0f, Children = [ZuneText.Label(AiLyrics.LanguageName(lang)) with { MaxLines = 1, Trim = TextTrim.CharacterEllipsis }] },
                        new BoxEl { Width = Z.AiLanguageStatusWidth, Shrink = 0f, Children = [status] },
                        action,
                    ],
                };
            }
            return new BoxEl { Direction = 1, Gap = Z.AiLanguageGap, MinWidth = 0f, Children = rows };
        }

        static bool Contains(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The pack's languages in the manifest's order (the one order of every theme and of the host, <see cref="AiLyrics.PackManifest.LanguageOrder"/>)
        /// and each one's download size, read once from the embedded manifest.</summary>
        static void EnsureLanguages()
        {
            if (s_langOrder is not null) return;
            var langs = AiLyrics.PackManifest.Embedded.Languages;
            var order = AiLyrics.PackManifest.Embedded.LanguageOrder;
            var bytes = new long[order.Count];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = AiLyrics.Pack.DownloadBytes(langs[order[i]]);
            s_langBytes = bytes;
            s_langOrder = [.. order];
        }

        /// <summary>One pack language's download size (what its Try again fetches at most).</summary>
        static long LanguageBytes(string lang)
        {
            EnsureLanguages();
            int i = Array.IndexOf(s_langOrder!, lang);
            return i >= 0 ? s_langBytes![i] : 0;
        }

        static long AverageLanguageBytes()
        {
            EnsureLanguages();
            var bytes = s_langBytes!;
            if (bytes.Length == 0) return 0;
            long sum = 0;
            for (int i = 0; i < bytes.Length; i++) sum += bytes[i];
            return sum / bytes.Length;
        }

        // ── verbs with a question first ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>A download above the metered threshold asks first (the ONE confirm shape, Cancel the default).</summary>
        static void DownloadThen(long bytes, Action start)
        {
            if (AiLyrics.Rules.NeedsMeteredConfirm(Platform.Network.IsMetered, bytes))
                ConfirmThen(Loc.Get(AiS.Metered.Title), AiS.Metered.Body(AiLyrics.Rules.FormatBytes(bytes)), Loc.Get(AiS.Metered.Confirm), start);
            else
                start();
        }

        /// <summary>Remove confirms; files still in use go at the next start and the rows say so.</summary>
        void ConfirmRemove(long bytes)
            => ConfirmThen(Loc.Get(AiS.RemoveConfirm.Title), AiS.RemoveConfirm.Body(AiLyrics.Rules.FormatBytes(bytes)), Loc.Get(AiS.RemoveConfirm.Action),
                () => AiLyrics.RemoveFiles(deferred => { if (deferred) _removeDeferred.Value = true; }));

        /// <summary>What a resumed download still fetches: the paused progress when there is one, else the pending total.</summary>
        static long Remaining(in AiLyrics.Status st)
        {
            long left = st.Download.Total - st.Download.Done;
            return left > 0 ? left : st.PendingDownloadBytes;
        }

        // ── pure helpers ─────────────────────────────────────────────────────────────────────────────────────────────────

        static bool Indeterminate(in AiLyrics.DownloadProgress d)
            => d.Phase is AiLyrics.DownloadPhase.Checking or AiLyrics.DownloadPhase.Verifying || d.Total <= 0;

        static float Fraction(long done, long total) => total > 0 ? (float)Math.Clamp((double)done / total, 0, 1) : 0f;

        /// <summary>"12.3 / 84.0 MB · 4.2 MB/s · 18 s left", or the step's own word while it checks, verifies or installs.</summary>
        static string DownloadLine(in AiLyrics.Status s)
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

        /// <summary>The host's raw detail ("1.2 GB|C:\" for a full disk) as one readable line. It rides in the bar's message, which wraps on
        /// whole words only, so a URL or a path gets a break opportunity (a zero-width space) after each separator: unbroken, a download's
        /// URL is wider than the bar at a narrow window and pushed the bar past the settings column.</summary>
        static string Detail(string raw)
            => string.IsNullOrWhiteSpace(raw) ? ""
                : string.Join(" · ", raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Replace("/", "/" + BreakHere, StringComparison.Ordinal).Replace("\\", "\\" + BreakHere, StringComparison.Ordinal);

        /// <summary>A line-break opportunity that draws nothing (U+200B, zero-width space).</summary>
        const char BreakHere = (char)0x200B;
    }
}
