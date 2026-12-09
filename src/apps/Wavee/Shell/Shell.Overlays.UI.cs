// ── Shell/Shell.Overlays.UI.cs ─────────────────────────────────────────────────────────────────────────────────────
// the CORE side of the overlays: the profile chip's host and the account menu's rows (what exists and what each does) + the Play ▸
// cascade, the logout confirm's popup, the play-a-link card's state, the playback-runtime banner's gate, the digital-signature
// dialog's opener, the in-app toast decision sites, and the mount of +Screens/Setup.UI.Runtime.cs (the setup card's body is not here
// — A18). THE PICTURES are the structure's since T11a (`Overlay.ProfileChip`, `.ProfileMenu`, `.RuntimeBanner`, `.Toast`,
// `Dialog.LogoutConfirm`, `.PlayLink`, `.Signature`; Classic's are `Themes\Classic\Structure\Views\Overlays` and `Views\Dialogs`).
//
// Role: UI
// Owner: I
// Wave: 4
// Budget: 1700 lines
// Spec: ch 19 §9.4 (1,700 of its Shell.UI.cs +2,000 share; the note under the table restated it 1,500 → 2,000 when the panel landed)
//
// THE TWO MOUNT POINTS. `Shell.Overlays()` is one full-window, hit-test-pass-through lane for the frame's ZStack (owner
// I1 places it above the page column and below the palette): the floating runtime banner, top-centred and clear of the
// 48-DIP chrome row, plus the zero-size watchers that must live INSIDE the overlay host — the update-lifecycle toast,
// the runtime-missing toast, the setup-request door, and the binder that fills `Actions.Services`' overlay-bound seams.
// `Shell.ProfileChip()` is the trailing island's account chip (owner I1 places it; it reads `ChromeLayout` itself).
//
// THE SEAMS THIS FILE LEAVES FOR LATER WAVES (each a null-safe static, so a build without the owner still runs):
//   · `PickAndPlayFile`       — owner O's local-file verb. Null ⇒ the whole `Play ▸` row is ABSENT (never disabled).
//   · `PlayLinkRouter.Modules` / `Match` — owner T's module host: the match-capable modules, and the router. Null router ⇒
//                                the dialog answers "Nothing installed can play this link." in place.
//   · `NotificationsLauncher` — owner I1's panel launcher, re-anchored to the chip when the ladder folds the bell.
//   · `ReportDialogOpener`    — owner R's report dialog (`wavee://open?route=report`).
// The update toast's action button routes through `Notify.UpdateCommand` (G-092) via `Notify.VerbFor` — NOT a second
// seam of its own: 0.2.9-era `UpdateVerb` and the panel row's `Notify.UpdateCommand` were two doors an update host
// would have had to fill, and with neither wired an update toast's button did nothing.
// The runtime banner reads `Setup.Runtime` (`+Screens/Setup.UI.Runtime.cs`), whose host the SHELL half installs.

using System.Threading.Tasks;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using ViewSlots = FluentGpu.Theming.Slots;

namespace Wavee;

public static partial class Shell
{
    // ══ 1. THE MOUNT POINTS ════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The overlay lane: the runtime banner and the in-host watchers.</summary>
    // MOUNT POINT (stage B contract)
    public static Element Overlays() => Embed.Comp(() => new OverlaysLayer());

    /// <summary>The trailing island's account chip (and its menu). Not in the stage-B table: owner I1's merged chrome row
    /// mounts it where 0.2.9's `MergedChromeRow.Trailing` put `ProfileMenu`.</summary>
    // MOUNT POINT (stage B contract)
    public static Element ProfileChip() => Embed.Comp(() => new ProfileChipCore());

    /// <summary>The account chip in the nav drawer's account row (TC2: a Compact title bar carries none), with the same menu.</summary>
    public static Element DrawerProfileChip() => Embed.Comp(() => new ProfileChipCore(drawer: true));

    // ══ 2. THE SEAMS ═══════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>"Play ▸ File…" — pick a local file and play it (owner O). Null ⇒ no `Play ▸` row at all.</summary>
    public static Action? PickAndPlayFile;

    /// <summary>Owner I1's notification-panel launcher: (overlay, anchor thunk, the handle cell).</summary>
    public static Action<IOverlayService, Func<NodeHandle>, Ref<OverlayHandle?>>? NotificationsLauncher;

    /// <summary>Owner R's report dialog: (overlay, kind arg).</summary>
    public static Action<IOverlayService, string>? ReportDialogOpener;

    // ══ 3. THE OVERLAY LAYER ═══════════════════════════════════════════════════════════════════════════════════════

    sealed class OverlaysLayer : Component
    {
        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            var hooks = UseContext(InputHooks.Current);
            var post = UsePost();

            // The seams that need the REAL overlay service / hooks / post, filled once from inside the overlay host (the
            // 0.2.9 `ActionServicesOverlayBinder`). A confirm-required bound action refuses to run without them. The
            // wiring is the composition root's (`App.BindOverlayServices`); this is where the host's values exist.
            UseEffect(() => App.BindOverlayServices(overlay, hooks, post), DepKey.Empty);

            // The structure's per-band fit of the overlays the core composes (TC9): hand over the live viewport (a dialog opens from a handler, outside any render)
            // and dock the engine's toast lane above the bar. Reading the facts here is what re-docks it when a tier crosses.
            OverlayFit.Bind(UseContextSignal(Viewport.Size));
            OverlayFit.Toasts(Theming.ThemeHost.Facts.Value.Policies.PlayerBar.Height);

            return new BoxEl
            {
                Grow = 1f, HitTestPassThrough = true,
                Direction = 1, Justify = FlexJustify.Start, AlignItems = FlexAlign.Center,
                Padding = new Edges4(0f, Setup.RuntimeRules.BannerTopPad, 0f, 0f),
                Children =
                [
                    Embed.Comp(() => new RuntimeBannerChrome()),
                    Hints.HomeBanner(),                               // the Home InfoBar hints (#8, #9): floats under the banner, never reflows the page
                    Hints.Watcher(),                                  // the hint facts that follow signals (Shell/Hints.UI.cs)
                    Embed.Comp(() => new UpdateToastWatcher()),
                    Embed.Comp(() => new RuntimeToastWatcher()),
                    Embed.Comp(() => new PlaybackFailureToastWatcher()),
                    Setup.SignInDoor(),                               // opens the sign-in surface on request or on a fresh SignInRequired (B5)
                    // Mount order is load-bearing (ch 28 §9.3.8; crash-diagnostics-implementation.md §D "Component
                    // tree"): the crash prompt (Crash.Chrome) sets ReleaseNotes.CrashNoticeThisLaunch before the
                    // after-update plate (ReleaseNotes.AfterUpdateChrome) reads it — so the wizard chrome, THEN the
                    // report chrome, THEN the crash chrome, THEN the after-update chrome.
                    Setup.WizardChrome(),
                    Feedback.Chrome(),
                    Crash.Chrome(),
                    ReleaseNotes.AfterUpdateChrome(),
                    MixLessonDoors.Chrome(),                          // #48 Mix: opens the Learn Mix dialog on a door's request (Entities/Mix.Lesson.Host.cs)
                    // The rate & star card (rate-nudge-implementation.md §5.2): after the after-update chrome, so the session is known; LAST,
                    // because its full-bleed, pass-through lane takes what is left of the window and floats the card bottom right over the page.
                    RateNudge.Chrome(),
                ],
            };
        }
    }

    // ══ 4. THE PLAYBACK-RUNTIME BANNER AND ITS GATE (ch 19 W22/W23, §6.8) ═════════════════════════════════════════

    /// <summary>The banner's host + the setup-request watcher. Floats; never reflows the page. No motion: gated off it is a bare
    /// zero-footprint box (`Overlay.RuntimeBanner` draws both).</summary>
    [CoreHost]
    sealed class RuntimeBannerChrome : Component
    {
        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            var post = UsePost();
            var facts = Setup.Runtime.Status.Value;
            _ = Setup.Runtime.BannerEpoch.Value;            // settings writes are not signals — the epoch is the subscription
            bool covering = Setup.Runtime.WizardCovering.Value;
            bool dismissed = Platform.Settings.Get(Platform.Keys.PlaybackRuntimeSetupDismissed);
            bool pending = Platform.Settings.Get(Platform.Keys.SetupPending);
            bool show = OverlayGates.ShowsRuntimeBanner(facts.Issue, dismissed, covering, pending);

            int request = Setup.Runtime.OpenRequest.Value;
            var lastRequest = UseRef(request);
            var modal = UseRef<OverlayHandle?>(null);

            void OpenSetup(string door)
            {
                if (modal.Value is { IsOpen: true }) return;   // one card at a time
                Log.Event(WaveeLogLevel.Info, "ui", "runtime.banner.open_setup", "Playback runtime setup requested", null, -1, null,
                    WaveeLogField.Of("issue", facts.Issue.ToString()), WaveeLogField.Of("dismissed", dismissed),
                    WaveeLogField.Of("door", door));
                var h = Setup.OpenRuntimeCard(overlay, post);
                modal.Value = h;
                h.ClosedAction = () => modal.Value = null;
            }

            UseEffect(() =>
            {
                if (request == lastRequest.Value) return;
                lastRequest.Value = request;
                Log.Event(WaveeLogLevel.Debug, "ui", "runtime.banner.request", "Playback runtime setup request signal changed",
                    null, -1, null, WaveeLogField.Of("request", request));
                OpenSetup("request");
            }, DepKey.From(request));

            return ViewSlots.View(ViewKeys.OverlayRuntimeBanner, new RuntimeBannerProps
            {
                Show = show,
                Message = show ? Loc.Get(Setup.RuntimeRules.BannerLocKey(facts.Issue)) : "",
                Dismiss = s_dismissBanner,
                SetUp = () => OpenSetup("banner"),
            });
        }

        static readonly Action s_dismissBanner = static () => Setup.Runtime.Dismiss("banner");
    }

    /// <summary>The runtime-missing toast (0.2.9 `LiveSessionHost:637`, the third door): when a track fails because the
    /// local runtime is missing and a host could fix it, one Warning card with "Set up". Suppressed while the wizard is
    /// asking the same question, and while the banner is already on screen saying it.</summary>
    sealed class RuntimeToastWatcher : Component
    {
        public override Element Render()
        {
            UseEffect(() =>
            {
                var fault = Playback.Error.Value;
                if (fault != Playback.Fault.RuntimeMissing || Setup.Runtime.Host is null) return;
                bool pending = Platform.Settings.Get(Platform.Keys.SetupPending);
                if (!OverlayGates.ShowsRuntimeMissingToast(fault, hostInstalled: true, Setup.Runtime.WizardCovering.Peek(), pending,
                        Setup.Runtime.Status.Peek().Issue, Platform.Settings.Get(Platform.Keys.PlaybackRuntimeSetupDismissed))) return;
                Notify.Say(Loc.Get(Strings.Playback.Runtime.Missing), InfoBarSeverity.Warning,
                    Loc.Get(Strings.Playback.Runtime.SetUp), Setup.Runtime.RequestOpen);
            });
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }
    }

    /// <summary>"Couldn't take over playback" / "Couldn't transfer playback": one toast per BUMP of the model's two failure
    /// counters (<see cref="Playback.ClaimRejectedCount"/>, <see cref="Playback.TransferFailedCount"/>). The decision — did a
    /// counter move, and which story wins — is <see cref="PlaybackFailureToasts.Between"/>; this only reads and says it.
    /// The baseline is taken at mount, so a remount never replays an old failure. A verb the device that owns playback
    /// refused (<see cref="Playback.LastRemoteRefusal"/>) is said here too, through <see cref="RemoteRefusalToasts"/>.</summary>
    sealed class PlaybackFailureToastWatcher : Component
    {
        public override Element Render()
        {
            var seen = UseRef((Claim: Playback.ClaimRejectedCount.Peek(), Transfer: Playback.TransferFailedCount.Peek()));
            UseEffect(() =>
            {
                uint claim = Playback.ClaimRejectedCount.Value, transfer = Playback.TransferFailedCount.Value;
                var failure = PlaybackFailureToasts.Between(seen.Value.Claim, claim, seen.Value.Transfer, transfer);
                seen.Value = (claim, transfer);
                switch (failure)
                {
                    case PlaybackFailure.ClaimRejected:
                        Notify.Say(Loc.Get(Strings.Player.TakeOverFailed), InfoBarSeverity.Warning, dedupeKey: "playback.claim.rejected");
                        break;
                    case PlaybackFailure.TransferFailed:
                        Notify.Say(Loc.Get(Strings.Player.TransferFailed), InfoBarSeverity.Warning, dedupeKey: "playback.transfer.failed");
                        break;
                }
            });
            // A refused forward (Playback.LastRemoteRefusal): one toast per refusal, at most one per kind a gap
            // (RemoteRefusalToasts). The baseline is the sequence at mount, so a remount never replays an old refusal.
            var remoteSeen = UseRef(Playback.LastRemoteRefusal.Peek().Seq);
            var remoteSaid = UseRef<long[]?>(null);
            UseEffect(() =>
            {
                Playback.RemoteRefusal refusal = Playback.LastRemoteRefusal.Value;
                if (refusal.Seq == remoteSeen.Value) return;
                remoteSeen.Value = refusal.Seq;
                long[] said = remoteSaid.Value ??= new long[byte.MaxValue + 1];
                long now = Environment.TickCount64;
                if (!RemoteRefusalToasts.Due(now, said[(int)refusal.Verb])) return;
                said[(int)refusal.Verb] = now;
                Notify.Say(RemoteRefusalToasts.Text(refusal.Verb, Playback.Devices.NameOf(refusal.Device)), InfoBarSeverity.Warning,
                    dedupeKey: RemoteRefusalToasts.DedupeKey(refusal.Verb));
            });
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }
    }

    // ══ 4b. THE DIGITAL-SIGNATURE DIALOG (ch 19 W33) ═══════════════════════════════════════════════════════════════

    /// <summary>The signature sheet: a SECOND, nested ContentDialog at rung 4 (548), because the setup dialog's width is
    /// set once at Show and cannot grow. A summary line under its verdict badge, a divider, nine label/value rows at
    /// 11/12, one Close. Opened from the setup card's Ready view and from Settings ▸ Playback (owner R).</summary>
    public static void OpenSignatureDialog(IOverlayService overlay, Setup.RuntimeFacts facts)
    {
        if (facts.Signature is not { } signature)
        {
            Notify.Say(Loc.Get(Strings.Playback.Runtime.ViewSignatureFailed), InfoBarSeverity.Warning);
            return;
        }
        Log.Event(WaveeLogLevel.Debug, "ui", "runtime.setup.signature_details", "Playback runtime signature details opened",
            null, -1, null, WaveeLogField.Of("subject", signature.Subject), WaveeLogField.Of("trust", signature.Trust.ToString()));
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(LocSignatureTitle);
            d.PrimaryText = "";
            d.SecondaryText = "";
            d.CloseText = Loc.Get(Strings.Common.Close);
            OverlayFit.Dialog(d, Setup.RuntimeRules.SignatureDialogWidth);
            d.DefaultButton = ContentDialog.DefaultBtn.Close;
            d.Content = ViewSlots.View(ViewKeys.DialogSignature, new SignatureSheetProps
            {
                Summary = Setup.RuntimeSignatureSummary(facts),
                Trusted = signature.Trust == Setup.RuntimeTrust.Trusted,
                Rows =
                [
                    new(Loc.Get(Strings.Runtime.Sig.Publisher), signature.Subject),
                    new(Loc.Get(Strings.Runtime.Sig.Issuer), signature.Issuer),
                    new(Loc.Get(Strings.Runtime.Sig.Trust), Loc.Get(Setup.RuntimeRules.TrustLocKey(signature.Trust))),
                    new(Loc.Get(Strings.Runtime.Sig.Reason), signature.Reason),
                    new(Loc.Get(Strings.Runtime.Sig.ValidFrom), Setup.RuntimeRules.SignatureDate(signature.ValidFrom)),
                    new(Loc.Get(Strings.Runtime.Sig.ValidTo), Setup.RuntimeRules.SignatureDate(signature.ValidTo)),
                    new(Loc.Get(Strings.Runtime.Sig.Thumbprint), signature.Thumbprint),
                    new(Loc.Get(Strings.Runtime.Sig.Pinned), Loc.Get(facts.PinnedFingerprint ? Strings.Runtime.Sig.Yes : Strings.Runtime.Sig.No)),
                    new(Loc.Get(Strings.Runtime.Sig.File), signature.FilePath),
                ],
            });
        });
    }

    /// <summary>New loc key (stageB-loc/I3.json): the sheet's title, "Digital signature" — hard-coded English in 0.2.9
    /// (ch 19 §6.10); the rest of the sheet's words already had `runtime.sig.*` keys.</summary>
    const string LocSignatureTitle = "runtime.sig.title";

    // ══ 5. THE UPDATE-LIFECYCLE TOAST (ch 19 §0 #11, W20; the decision is Notify.AppUpdateToasts) ═════════════════

    /// <summary>ONE card for the whole update lifecycle (dedupe key "update"): a planned toast only when the state MOVED;
    /// the download card mounted once with its bar BOUND to a float signal, so twenty progress ticks are twenty float
    /// writes, not twenty reconciles. The progress value is written BEFORE the plan early-out and before the dial check,
    /// so a card that appears mid-download starts at the right percentage.</summary>
    sealed class UpdateToastWatcher : Component
    {
        static ToastHandle? s_card;
        public override Element Render()
        {
            UseEffect(() =>
            {
                // The model remembers the previous snapshot, writes the bound progress first, plans the toast and applies the
                // dial (a silenced one kills it outright); this only shows what it answers.
                var next = Notify.Update.Value;
                var plan = UpdateToastModel.Shared.Advance(next, static () => Notify.Prefs.Level(NotifyTopic.AppUpdates));
                if (plan is null && next.State is not (AppUpdateState.None or AppUpdateState.Checking or AppUpdateState.Snoozed)) return;
                s_card?.Close();
                s_card = plan is { } replacement ? Show(replacement, next) : null;
            });
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }

        static ToastHandle Show(ToastPlan plan, AppUpdateSnapshot snapshot)
        {
            bool hasAction = plan.Actions.Length > 0;
            var first = hasAction ? plan.Actions[0] : default;
            bool downloading = snapshot.HasDownloadProgress;
            string title = plan.Title;
            // D29: through the ONE toast door (G-212) — a direct Toast.Show bypassed Notify.Say's announce rule.
            return Notify.Say(plan.Body, plan.Severity,
                actionLabel: hasAction ? Notify.AppUpdateToasts.Label(first) : null,
                onAction: hasAction ? () => UpdateToastModel.RunAction(first, snapshot, OpenWhatsNew) : null,
                dedupeKey: UpdateToastModel.ToastKey,
                durationMs: plan.Sticky ? 0f : UpdateToastModel.AutoDismissMs,
                title: title.Length > 0 ? title : null,
                // The padded custom card exists only while Downloading; Installing/Failed are standard sticky InfoBars
                // on the same key, so they replace the card's body in place.
                customContent: downloading ? () => UpdateProgressCard(title) : null);
        }

        static Element UpdateProgressCard(string title)
            => ViewSlots.View(ViewKeys.OverlayToast, new ToastCardProps { Title = title, Progress = UpdateToastModel.Shared.Progress });

        /// <summary>What's new on the toast: the notes of <paramref name="version"/>.</summary>
        static void OpenWhatsNew(string version) => GoTo(Parse("whatsnew", version));
    }

    // ══ 6. THE PROFILE CHIP AND ITS MENU (ch 19 W4–W7, §6.2) ═════════════════════════════════════════════════════

    /// <summary>The chip's host: the menu's overlay handle (open, toggle, light dismiss, focus trap), the anchor capture, the chrome
    /// ladder's flags and the Store-shot presentation switch. The picture is `Overlay.ProfileChip`.</summary>
    [CoreHost]
    sealed class ProfileChipCore(bool drawer = false) : Component
    {
        public override Element Render()
        {
            var overlay = UseContext(Overlay.Service);
            var anchor = UseRef<NodeHandle>(default);
            var handle = UseRef<OverlayHandle?>(null);
            var notifyHandle = UseRef<OverlayHandle?>(null);     // a SECOND handle: the panel re-anchored here never fights the menu's

            var layout = ChromeLayout.Value;                      // subscribe: the name column + the fold rows follow the ladder
            _ = Entities.ScopeEpoch.Value;   // FIRST (G-179): a scope switch re-points the table read below
            _ = Entities.Current.Users.Changed.Value;             // subscribe: the account's identity lands
            var identity = ReadIdentity();
            // Presentation mode (the Store shot): a generic picture and no name — a listing image carries no account data.
            bool presenting = FrameFacts.Presenting.Value;
            if (presenting) identity = new AccountIdentity(true, "", null);
            // The caption's cap is the room the row charged for it (the measured name, Chrome.PricedName), so a name the row seats is never cut.
            float nameCap = layout.ProfileNameCap;

            void Close() => handle.Value?.Close();

            void OpenMenu()
            {
                if (handle.Value is { IsOpen: true }) { Close(); return; }
                // One-shot at OPEN: the menu body is a thunk, so every live value is PEEKED here (the chip subscribes; the
                // menu body peeks — a subscription inside it would be a phantom dependency).
                var peekIdentity = ReadIdentity();
                bool actionsInMenu = ChromeLayout.Peek().ActionsInMenu;
                int unread = Notify.Unread.Peek();
                var tier = Spotify.Current.Tier;
                handle.Value = overlay.Open(
                    () => anchor.Value,
                    () => ProfileMenuContent(peekIdentity, tier, unread, actionsInMenu, overlay, Close,
                        () => NotificationsLauncher?.Invoke(overlay, () => anchor.Value, notifyHandle)),
                    drawer ? FlyoutPlacement.BottomEdgeAlignedLeft : FlyoutPlacement.BottomEdgeAlignedRight,
                    // MENU chrome, not flyout-presenter chrome: the anchored 250 ms MenuPopupThemeTransition unfold over a
                    // windowed DWM transient-acrylic popup — like every other menu in the shell.
                    new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Flyout)
                    {
                        ConstrainToRootBounds = false,
                    });
                OverlayService.Track(handle.Value);
                handle.Value.ClosedAction = () => handle.Value = null;
            }

            // A Settings "Also in" door asks for the menu (design 5.4): the title bar's chip opens it where it stands; with no title bar chip
            // mounted the door opened the narrow drawer, and the drawer's chip opens it. Every chip says it is mounted, so the door is handed out
            // only while one is (InContextDoors: no dead door).
            UseEffect(() =>
            {
                InContextDoors.ChipMounted(drawer, +1);
                return () => InContextDoors.ChipMounted(drawer, -1);
            }, DepKey.Empty);
            // The account's own row is asked for, not only read: nothing else Ensures it, and the welcome that fills it online never
            // comes offline. An offline start used to show the identity only when the page happened to be one of the account's own
            // playlists (its owner ask read the row off disk), so the chip stayed a skeleton on any other page. The disk leg answers
            // first; a row the store already knows sends nothing.
            UseSignalEffect(() =>
            {
                _ = Entities.ScopeEpoch.Value;
                var scope = Entities.Current;
                _ = scope.Users.Changed.Value;
                int me = scope.MeSlot;
                if (me > Table.None && me < scope.Users.Count && !scope.Users.Knows(me, (uint)UserFields.Identity))
                    Entities.Ensure(scope.Users, new ReadOnlySpan<int>(in me), (uint)UserFields.Identity);
            });
            var asked = UseRef(ProfileMenuRequest.Peek());
            UseSignalEffect(() =>
            {
                int n = ProfileMenuRequest.Value;
                if (n == asked.Value) return;
                asked.Value = n;
                if (drawer == ProfileMenuViaDrawer && !anchor.Value.IsNull && handle.Value is not { IsOpen: true }) OpenMenu();
            });

            return ViewSlots.View(ViewKeys.OverlayProfileChip, new ProfileChipProps
            {
                Known = identity.Known, Name = identity.Name, AvatarUrl = identity.AvatarUrl,
                ShowName = drawer || layout.ShowName, Presenting = presenting, NameCap = nameCap,
                Open = OpenMenu, Realized = h => anchor.Value = h, Drawer = drawer,
            });
        }
    }

    readonly record struct AccountIdentity(bool Known, string Name, string? AvatarUrl);

    /// <summary>Asks the title bar's profile chip to open its menu (a Settings "Also in" door to App mode or Private session, design 5.4).</summary>
    public static readonly FluentGpu.Signals.Signal<int> ProfileMenuRequest = new(0);

    /// <summary>Which chip answers the request: the narrow drawer's (the door opened the drawer) or the title bar's.</summary>
    internal static bool ProfileMenuViaDrawer;

    /// <summary>The signed-in account's display identity, from its user row — known only once the row carries the
    /// Identity group (the readiness predicate).</summary>
    static string s_measuredName = "";
    static float s_measuredNameW;
    static ChromeBudget? s_pricedFrom, s_priced;
    static float s_pricedW;

    /// <summary><paramref name="budget"/> with the account's name priced at what it MEASURES (<see cref="Chrome.PricedName"/>, up to the
    /// budget's <c>ProfileNameW</c>), for the row's allocator; the nominal while the name is not known. Subscribes the caller to the identity.
    /// The measure is the chip caption's (Classic and WinUI draw the name in <c>Ui.Caption</c>; Zune caps its own per tier). One budget object
    /// per (budget, name) pair, so a resize frame allocates nothing.</summary>
    internal static ChromeBudget PriceName(ChromeBudget budget)
    {
        _ = Entities.ScopeEpoch.Value;
        _ = Entities.Current.Users.Changed.Value;
        var identity = ReadIdentity();
        string name = identity.Known && !FrameFacts.Presenting.Value ? identity.Name : "";
        if (!string.Equals(name, s_measuredName, StringComparison.Ordinal))
        {
            float natural = name.Length == 0 ? 0f : Controls.NaturalWidth(name, FluentGpu.Dsl.Ui.Caption(""));
            s_measuredName = name;
            s_measuredNameW = float.IsFinite(natural) ? natural : 0f;     // no text seam (headless): the nominal
        }
        float priced = Chrome.PricedName(s_measuredNameW, budget.ProfileNameW);
        if (!ReferenceEquals(budget, s_pricedFrom) || priced != s_pricedW || s_priced is null)
        {
            s_pricedFrom = budget;
            s_pricedW = priced;
            s_priced = budget with { ProfileNameW = priced };
        }
        return s_priced;
    }

    static AccountIdentity ReadIdentity()
    {
        var me = User.Me;
        if (!me.IsValid || !me.Knows(UserFields.Identity)) return new AccountIdentity(false, "", null);
        return new AccountIdentity(true, Entities.Strings.Resolve(me.NameId), Controls.ArtUrl(me.ImageId));
    }

    /// <summary>The signed-in account as the Settings account section shows it: the name and avatar once the user row carries them (else null), and the plan.</summary>
    public static (string? Name, string? AvatarUrl, Spotify.Tier Tier) AccountSummary()
    {
        var identity = ReadIdentity();
        return (identity.Known ? identity.Name : null, identity.AvatarUrl, Spotify.Current.Tier);
    }

    /// <summary>The profile menu's "Log out" for another door (the Settings account section): the SAME confirm dialog, then the same sign-out.</summary>
    public static void OpenLogoutConfirm(IOverlayService? overlay)
    {
        if (overlay is not null) ConfirmLogout(overlay);
    }

    /// <summary>The account flyout: the rows in the row table's order (the body, the header over stock WinUI menu rows, is `Overlay.ProfileMenu`).</summary>
    static Element ProfileMenuContent(AccountIdentity identity, Spotify.Tier tier, int unread, bool actionsInMenu,
        IOverlayService overlay, Action close, Action openNotifications)
    {
        var table = Actions.ProfileRules.Rows(PickAndPlayFile is not null, actionsInMenu, NotificationsLauncher is not null,
            hasProfile: User.Me.IsValid);
        var items = new List<MenuFlyoutItem>(table.Length);
        for (int i = 0; i < table.Length; i++)
        {
            // Every row closes the menu FIRST, then acts (a modal opened over a closing menu would lose its focus restore).
            switch (table[i])
            {
                case Actions.ProfileRow.Profile:
                    // Own profile (#161): `User.Me` through the one composer, so --fake's bare account row routes too.
                    items.Add(new MenuFlyoutItem(Loc.Get(Strings.Person.List.Menu.Profile), Icons.Contact,
                        Invoke: () => { close(); GoTo(ProfileRoute.For(User.Me)); }));
                    break;
                case Actions.ProfileRow.Settings:
                    items.Add(new MenuFlyoutItem(Loc.Get(Strings.Auth.Settings), Icons.Settings,
                        Invoke: () => { close(); GoTo(new Route(RouteKind.Settings)); }));
                    break;
                case Actions.ProfileRow.Play:
                    items.Add(MenuFlyoutItem.SubMenu(Loc.Get(Strings.Play.Menu), PlayItems(overlay, close), Icons.MusicNote));
                    break;
                case Actions.ProfileRow.Separator:
                    items.Add(MenuFlyoutItem.Separator);
                    break;
                case Actions.ProfileRow.Notifications:
                    items.Add(new MenuFlyoutItem(
                        unread > 0 ? Strings.Notifications.OverflowTitle(unread) : Loc.Get(Strings.Notifications.Title),
                        Icons.Bell, Invoke: () => { close(); openNotifications(); }));
                    break;
                case Actions.ProfileRow.Friends:
                    items.Add(new MenuFlyoutItem(Loc.Get(Strings.Shell.Friends), Icons.Friends,
                        Invoke: () => { close(); Ui.Toggle(RailMode.Friends); }));
                    break;
                case Actions.ProfileRow.AppMode:
                    // App mode as the three-way choice Settings offers (design 5.4): the SAME dial and writer, so System is never lost
                    // to a light/dark flip.
                    AppModeItems(items);
                    break;
                case Actions.ProfileRow.PrivateSession:
                    // Private session (owner decision 7): the Settings switch's own writer; its state shows at rest.
                    bool privateOn = s_privateSession.Current is true;
                    items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Profile.PrivateSession), privateOn,
                        () => s_privateSession.WriteToggle(!privateOn, SettingsSurfaces.ProfileMenu), Icons.RevealPassword));
                    break;
                case Actions.ProfileRow.OfflineMode:
                    // Offline mode (offline plan §10.8): the Settings switch's own dial and writer, so both read Connectivity.OfflineModeOn and
                    // flip together; its state shows at rest. Peeked: the menu body is a one-shot thunk (see OpenMenu).
                    bool offlineOn = Connectivity.OfflineModeOn.Peek();
                    items.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Settings.Account.OfflineMode.Title), offlineOn,
                        () =>
                        {
                            close();
                            // The dial's writer asks its confirm over THIS overlay (the Settings page's may not be mounted).
                            s_offlineConfirmOverlay = overlay;
                            try { s_offlineMode.WriteToggle(!offlineOn, SettingsSurfaces.ProfileMenu); }
                            finally { s_offlineConfirmOverlay = null; }
                        }, Icons.ThisPc));
                    break;
                case Actions.ProfileRow.Support:
                    // The rate & star door (rate-nudge-implementation.md §6): a Store install rates, every other install stars; the same flow as
                    // the card's primary and the About door (RateNudge.DoorPrimary), never a second copy.
                    items.Add(new MenuFlyoutItem(
                        Loc.Get(RateNudge.DoorAsk(RateNudge.Channel) == RateNudge.Ask.Rate ? Strings.RateNudge.Door.Rate : Strings.RateNudge.Door.Star),
                        Icons.FavoriteStar, Invoke: () => { close(); RateNudge.DoorPrimary(); }));
                    break;
                case Actions.ProfileRow.LogOut:
                    items.Add(new MenuFlyoutItem(Loc.Get(Strings.Auth.LogOut), Icons.SignOut,
                        Invoke: () => { close(); ConfirmLogout(overlay); }));
                    break;
            }
        }

        return ViewSlots.View(ViewKeys.OverlayProfileMenu, new ProfileMenuProps
        {
            Known = identity.Known, Name = identity.Name, AvatarUrl = identity.AvatarUrl,
            ShowsTier = Actions.ProfileRules.ShowsTier(tier), Premium = tier == Spotify.Tier.Premium,
            Items = items, Close = close,
        });
    }

    static readonly SettingsDial s_appMode = SettingsSpec.Dial("appearance.appMode"), s_privateSession = SettingsSpec.Dial("account.privateSession"),
        s_offlineMode = SettingsSpec.Dial("account.offlineMode");

    /// <summary>The App mode group: its name, then System · Light · Dark as radio rows (the dial's own choices, its value checked), each
    /// written through the dial with the profile menu as the source.</summary>
    static void AppModeItems(List<MenuFlyoutItem> items)
    {
        int mode = s_appMode.Current is int m ? m : 0;
        items.Add(MenuFlyoutItem.Header(Loc.Get(s_appMode.TitleKey)));
        var choices = s_appMode.ChoiceKeys;
        IconRef[] glyphs = [Icons.ThisPc, Icons.Sun, Icons.Moon];
        for (int i = 0; i < choices.Count; i++)
        {
            int index = i;
            items.Add(MenuFlyoutItem.RadioItem(Loc.Get(choices[i]), i == mode, () => s_appMode.WriteChoice(index, SettingsSurfaces.ProfileMenu),
                i < glyphs.Length ? glyphs[i] : default));
        }
    }

    /// <summary>"Play ▸" — File… and Link…, then (behind a separator, only when any qualify) one Globe row per installed
    /// match-capable module, labelled by its own manifest.</summary>
    static MenuFlyoutItem[] PlayItems(IOverlayService overlay, Action close)
    {
        string generic = Loc.Get(Strings.Play.Placeholder);
        var items = new List<MenuFlyoutItem>(6)
        {
            new(Loc.Get(Strings.Play.File), Icons.Document, Invoke: () => { close(); PickAndPlayFile?.Invoke(); }),
            new(Loc.Get(Strings.Play.Link), Icons.Link, Invoke: () => { close(); OpenPlayLink(overlay, null, generic); }),
        };
        if (PlayLinkRouter.Modules?.Invoke() is { Count: > 0 } modules)
        {
            items.Add(MenuFlyoutItem.Separator);
            for (int i = 0; i < modules.Count; i++)
            {
                var module = modules[i];   // captured by value per row
                items.Add(new MenuFlyoutItem(module.MenuLabel, Icons.Globe,
                    Invoke: () => { close(); OpenPlayLink(overlay, module.Id, module.Placeholder); }));
            }
        }
        return items.ToArray();
    }

    // ══ 7. THE LOGOUT CONFIRM (ch 19 W8 — off-ladder on purpose) ══════════════════════════════════════════════════

    /// <summary>A bare Modal card, NOT a ContentDialog: no title band, no separator, no command-row fill (`Dialog.LogoutConfirm`
    /// draws it). Cancel closes it; Log out closes it, then signs out.</summary>
    static void ConfirmLogout(IOverlayService overlay)
    {
        OverlayHandle? h = null;
        h = overlay.Open(
            () => NodeHandle.Null,
            () => ViewSlots.View(ViewKeys.DialogLogoutConfirm, new LogoutConfirmProps
            {
                Cancel = () => h?.Close(),
                Confirm = () =>
                {
                    h?.Close();
                    FrameVerbs.Shared.LogOut();
                },
            }),
            FlyoutPlacement.BottomCenter,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.Modal, Chrome: PopupChrome.Modal));
    }

    // ══ 7b. OFFLINE MODE (offline plan §4.5, §10.8, Q16) ══════════════════════════════════════════════════════════

    /// <summary>Offline mode on or off, the ONE door both toggles (Settings › Account, the profile menu) and any later one go through:
    /// write <c>network.offlineMode</c>, then <see cref="Connectivity.SetOfflineMode"/>, whose <c>OfflineModeOn</c> both toggles show.
    /// Turning it ON while a song plays that this PC holds no copy of asks first (<see cref="Actions.OfflineModeRules"/>): "Turn on"
    /// applies it, Cancel or Escape leaves everything as it was and runs <paramref name="declined"/> (the Settings page re-reads, so
    /// its switch goes back). Returns true when the mode was set now; false when the confirm is open or nothing changed.</summary>
    public static bool RequestOfflineMode(bool on, IOverlayService? overlay, Action? declined = null)
    {
        if (s_offlineConfirmOverlay is { } asking) overlay = asking;   // a write from the profile menu confirms where the menu stood
        if (Controls.IsNullOverlay(overlay)) overlay = null;
        if (Connectivity.OfflineModeOn.Peek() == on) return false;
        // "Has a local copy" is the one playability rule asked for the Offline mode state (§8.1): a file on this PC, a linked file,
        // a ready download, or a cache the provider lets play offline.
        EntityRef playing = Playback.Current.Peek();
        bool localCopy = !playing.IsNone && Playback.Playability.Of(playing, NetState.OfflineMode) == Playable.Yes;
        if (overlay is null || !Actions.OfflineModeRules.NeedsConfirm(on, Playback.IsPlaying.Peek(), !playing.IsNone, localCopy))
        {
            ApplyOfflineMode(on);
            return true;
        }
        bool confirmed = false;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = Loc.Get(Strings.Settings.Account.OfflineMode.ConfirmTitle);
            d.Message = Loc.Get(Strings.Settings.Account.OfflineMode.ConfirmBody);
            d.PrimaryText = Loc.Get(Strings.Settings.Account.OfflineMode.ConfirmYes);
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.DefaultButton = ContentDialog.DefaultBtn.Close;   // Enter cancels: the song keeps playing unless the user says so
            OverlayFit.Dialog(d, Controls.DialogWidthCompact);
            d.PrimaryClick = () => { confirmed = true; ApplyOfflineMode(true); };
            d.Closed = _ => { if (!confirmed) declined?.Invoke(); };
        });
        return false;
    }

    /// <summary>The profile menu's overlay for the length of its write (UI thread): the dial's writer reaches the confirm through it.</summary>
    static IOverlayService? s_offlineConfirmOverlay;

    static void ApplyOfflineMode(bool on)
    {
        Platform.Settings.Set(Platform.Keys.OfflineMode, on);
        Connectivity.SetOfflineMode(on);
    }

    // ══ 8. THE PLAY-A-LINK DIALOG (ch 19 W9–W13, §6.7) ════════════════════════════════════════════════════════════

    /// <summary>Open the paste-a-link card. The clipboard is read HERE, once: it is an open-time fact, and a card that
    /// re-read it per render would fight the user's own edits. <paramref name="pinnedModuleId"/> non-null = the user
    /// picked that module's row, so only it is asked.</summary>
    public static void OpenPlayLink(IOverlayService? overlay, string? pinnedModuleId, string placeholder)
    {
        if (overlay is null) return;
        string seed = InputHooks.Current.Default.Clipboard is { } clip && clip.TryGetText(out string text)
            ? Actions.PlayLinkRules.PrefillFrom(text)
            : "";
        OverlayHandle? h = null;
        h = overlay.Open(
            () => NodeHandle.Null,
            () => Embed.Comp(() => new PlayLinkCardCore(pinnedModuleId, placeholder, seed, () => h?.Close())),
            FlyoutPlacement.BottomCenter,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.Modal, Chrome: PopupChrome.Modal));
    }

    /// <summary>The card. Every ctor value is an OPEN-TIME constant, so freezing them at mount is the contract; the only
    /// things that change while it is open are its own signals.</summary>
    [CoreHost]
    sealed class PlayLinkCardCore(string? pinnedModuleId, string placeholder, string seed, Action close) : Component
    {
        public override Element Render()
        {
            var text = UseSignal(seed);
            var status = UseSignal("");
            // The input that FAILED — a separate signal, so a post-failure edit cannot redirect the escape hatch.
            var failedInput = UseSignal("");
            var lookup = UseAsyncCommand(cancelOnUnmount: true);     // closing the card withdraws the question
            var post = UsePost();

            bool busy = lookup.IsRunning;
            string line = busy ? Loc.Get(Strings.Play.LookingUp) : status.Value;
            bool canPlay = !busy && Actions.PlayLinkRules.CanSubmit(text.Value);

            void Submit()
            {
                if (lookup.IsRunningNow) return;
                string input = Actions.PlayLinkRules.Normalize(text.Peek());
                if (input.Length == 0) return;
                if (PlayLinkRouter.Match is not { } match) { status.Value = Loc.Get(Strings.Play.NoOwner); return; }   // in place, never a toast
                status.Value = "";
                failedInput.Value = "";        // a new attempt retires the previous failure's escape hatch
                string? pinned = pinnedModuleId;
                lookup.Restart(async ct =>
                {
                    var found = await match(input, pinned, ct).ConfigureAwait(false);
                    post(() => Matched(found));
                }, Failed);
            }

            void Matched(LinkMatch? found)
            {
                if (found is null) { status.Value = Loc.Get(Strings.Play.NoOwner); return; }
                // The line the user sees settle is the fact the card acted on — set BEFORE the play.
                status.Value = Actions.PlayLinkRules.MatchStatus(found.ModuleName, found.Title, found.IsLive, Loc.Get(Strings.Play.Live));
                found.Play();
                close();
            }

            void Failed(Exception ex)
            {
                if (Actions.PlayLinkRules.IsCancelled(ex)) return;
                status.Value = "";
                failedInput.Value = Actions.PlayLinkRules.Normalize(text.Peek());
                // ONE failed play is ONE card: the shared key collapses this with the player's generic failure card.
                Notify.Say(Actions.PlayLinkRules.ErrorText(ex, Loc.Get(Strings.Play.Failed)), InfoBarSeverity.Error,
                    Loc.Get(Strings.Play.TryAgain), Submit, Actions.PlayLinkRules.FailureToastKey);
            }

            string escape = failedInput.Value;
            return ViewSlots.View(ViewKeys.DialogPlayLink, new PlayLinkProps
            {
                Placeholder = placeholder,
                Text = () => text,
                Status = line,
                CanPlay = canPlay,
                OffersBrowser = Actions.PlayLinkRules.IsWebUrl(escape),
                OpenInBrowser = () => OpenBrowser(escape),
                Cancel = close,
                Submit = Submit,
            });
        }
    }
}
