// ── Shell/Shell.Chrome.cs ──────────────────────────────────────────────────────────────────────────────────────────
// The named partial of Shell.cs (§2's "a file that passes its budget by 30 % gets a NAMED partial", declared on the
// first day of the wave per §8 G4): the whole-shell responsive breakpoints, the merged 48-DIP chrome row's PRESSURE
// ALLOCATOR, and the tab workspace with its persisted pinned subset.
//
// Role: CORE
// Owner: I
// Wave: 4
// Budget: 750 lines (inside Shell.cs's 2,100)
// Spec: ch 18 §8 (ShellResponsiveLayout 247 · MergedChromeLayout 192 · TabWorkspace 246 · WorkspaceTabsPersistence 55)

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wavee.Theming;

namespace Wavee;

public static partial class Shell
{
    // ══ 1. WHOLE-SHELL BREAKPOINTS ══════════════════════════════════════════════════════════════════════════════════
    //
    // Pure, and HYSTERETIC by construction, so a boundary crossing during a pointer resize commits ONE structural
    // change instead of oscillating on adjacent frames.

    public static class Layout
    {
        public const float ToolbarNarrowEnterW = 520f;

        // ── the MERGED chrome row (one 48-DIP title bar: tabs · window-centred search · identity) ────────────────────
        //
        // The row is allocated by SPACE ACCOUNTING (`Chrome.Resolve`), not by a hand-authored threshold table: the
        // FIXED BUDGET below is subtracted from the window width and what is left is handed out in ONE priority order
        // — every tab at its 110-DIP floor first, then the search, then the tabs widen with whatever is still spare.
        // The only width THRESHOLDS left are the three identity toggles (name · actions · forward), which are cheap
        // fixed-width bits; their COST feeds the budget so the accounting stays honest across their bands.
        //
        // Hysteresis: a PROMOTION is re-resolved at (width − reserve) and a DEMOTION happens immediately. That single
        // reserve makes every structural decision sticky without a per-stage current/leave pair. 40 DIP is
        // deliberately the SAME band width the retired two-row toolbar's hysteresis used (520 → 560).
        public const float ChromePromotionHysteresisW = 40f;

        /// <summary>The profile NAME beside the avatar — the LOWEST-priority item in the row, and so the first thing to
        /// go. It is a PERMISSION, not a decision: see <see cref="ChromeActionsEnterW"/>.</summary>
        public const float ChromeNameEnterW = 1360f;

        /// <summary>The ONE "actions in row" stage — bell · friends · pin enter the trailing island
        /// TOGETHER at this width. 1200, not the old friends-only 1000: three 44-DIP buttons
        /// would starve the search field of a 1000-wide window with two tabs. Below it every one of the three FOLDS
        /// rather than vanishing — bell and friends become profile-menu rows, and pin simply drops from the row (the
        /// tab/page context menu still offers it).
        /// <para><b>A threshold is a PERMISSION, never a decision (#88).</b> This number and
        /// <see cref="ChromeNameEnterW"/> used to be raw: crossing 1200 added 176 DIP of fixed cost in ONE step with
        /// nothing asking whether the row could afford them, so WIDENING the window could take the search field away
        /// (three tabs lost it across ≈[1200, 1244), four across ≈[1200, 1354)) and the excess landed on the clipped
        /// tabs island. Both are now BUDGET-CHECKED in <see cref="Chrome.StageFor"/>: the width only makes the stage
        /// eligible, and it is entered only when the row can still seat the search at
        /// <see cref="ChromeSearchMinW"/> and the tabs at their required extent beside it.</para></summary>
        public const float ChromeActionsEnterW = 1200f;

        /// <summary>Forward hides below the SAME 520/560 band the old toolbar used for its primary nav — the raw
        /// threshold is <see cref="ToolbarNarrowEnterW"/> and the 40-DIP promotion reserve reproduces 560. There is no
        /// overflow to catch it: Alt+Right and the mouse back button still reach it while it is off-screen.</summary>
        public const float ChromeForwardEnterW = ToolbarNarrowEnterW;

        // ── the FIXED BUDGET: every DIP of the row that is neither a tab nor the search ───────────────────────────────
        // These are the row's REAL laid-out widths, read off the code that draws them. Each names its source so a
        // retune there is caught here; `Chrome.FixedBudget` is the single consumer.

        /// <summary>The title bar's lead column before the tabs island: its own 2-DIP root padding + the built-in pane
        /// toggle (40 wide, and the margin override keeps the 44-DIP advance the stock 2-a-side margin had) + the
        /// 14-DIP left header pad. Wavee sets no icon, title or subtitle, so nothing else is in there.</summary>
        public const float ChromeBarLeadW = 60f;

        /// <summary>One island affordance's advance: a 40-DIP bar-nav button + 2+2 margin. Back, Forward and every
        /// trailing action button (bell, friends, pin) are all exactly this.</summary>
        public const float ChromeNavButtonW = 44f;

        /// <summary>The tab strip's PERMANENTLY reserved "+" slot (32 wide, no margin in text mode). It is mounted at
        /// every width even while invisible — the reason the old hand-tuned keep steps over-evicted.</summary>
        public const float ChromeAddSlotW = 32f;

        /// <summary>The profile chip with the avatar alone (4 + a 24-DIP picture + 4). The unread badge is a
        /// zero-footprint overlay, so it never enters the budget.
        /// <para>This is ONE of the identity chip's four forms — see <see cref="Chrome.ChipWidth"/>. It used to be the
        /// only one the budget knew, which under-reserved the row by 50-70 DIP for the whole of a sign-in or a resume
        /// (more than the 16 DIP of gutter cushion), so a narrow window genuinely overflowed into the tabs island
        /// exactly while "Connecting" or "Reconnect" was on screen. (#88)</para></summary>
        public const float ChromeProfileChipW = 32f;

        /// <summary>The "Connecting" caption chip: 8 + 8 of padding around a secondary caption. A nominal sized for the
        /// longest shipped label — the same nominal discipline as <see cref="ChromeProfileNameW"/>, and the same
        /// reason (a localised string cannot be measured from a constant); the gutters absorb the rest.</summary>
        public const float ChromeConnectingChipW = 90f;

        /// <summary>The "Sign in" accent button: an 11+11 <c>ButtonPadding</c> and a 1+1 border around a 14 pt label.</summary>
        public const float ChromeSignInChipW = 84f;

        /// <summary>The "Reconnect" accent button — the SAME control as <see cref="ChromeSignInChipW"/> with the longer
        /// verb, so it is budgeted separately rather than folded in: 16 DIP of difference is the whole gutter
        /// cushion.</summary>
        public const float ChromeReconnectChipW = 100f;

        /// <summary>What "show the name" ADDS to that chip while the account's name is not known yet (the skeleton bar's
        /// form): the 8-DIP gap + a nominal caption + the extra 6 DIP of right padding the named form carries. Once the name
        /// is known the row charges the MEASURED name instead (<see cref="Chrome.PricedName"/>), up to the budget's
        /// <c>ProfileNameW</c>.</summary>
        public const float ChromeProfileNameW = 90f;

        /// <summary>The most the named form may add (the budget's <c>ProfileNameW</c>): a caption of up to 160 DIP plus its
        /// <see cref="ChromeProfileNameChrome"/>. A bound for a pathological name, never a nominal: the row charges what the
        /// account's name measures (a 76-DIP nominal cap cut "Wavee Listener", 79.66, with half the bar empty).</summary>
        public const float ChromeProfileNameMaxW = 160f + ChromeProfileNameChrome;

        /// <summary>What the named form adds around the caption: the 8-DIP gap and the 6 DIP of extra right padding
        /// (<c>Actions.ProfileRules.NameCap</c>'s difference).</summary>
        public const float ChromeProfileNameChrome = 14f;

        /// <summary>The minimum grabbable seam before the caption-adjacent search icon. This used to read 4 and claim
        /// the strip yields to the XS spacing — it does not: the title bar PINS it at 48 under merged mode, and the
        /// band is emitted <c>Grow=0, Shrink=0</c> even with the elastic tabs lane. The budget was therefore
        /// under-reserving by 44 DIP, biasing every threshold computed against <see cref="Chrome.FixedBudget"/>
        /// optimistic — the search field appeared to fit 44 DIP sooner than the row could actually give it. (#88)</summary>
        public const float ChromeMinDragStripW = 48f;

        /// <summary>The Compact row's drag strip (the title bar's <c>TitleBarSpacing.MinDragStrip</c> there): 16, so a narrow window seats its buttons.</summary>
        public const float ChromeCompactDragStripW = 16f;

        /// <summary>The caption cluster: 3 × 46.</summary>
        public const float ChromeCaptionClusterW = 138f;

        /// <summary>Reserved on EACH flank of the centre island so the search never butts against the tab strip or the
        /// identity cluster. The bar's two grow bands split the real leftover between them; this is only the floor
        /// that keeps the two clusters from touching when the row is full.</summary>
        public const float ChromeGutterMinW = 8f;

        /// <summary>Search and tab widths snap DOWN to this. The ladder is continuous in width, and a signal that
        /// moved on every device pixel would re-render the bar (and re-push its non-client regions) per pixel of a
        /// resize drag. Snapping DOWN also keeps the allocation inside the budget by construction.</summary>
        public const float ChromeWidthQuantumW = 10f;

        // Search: a real field between min and max, else the click-expanding magnifier. These are the only two numbers
        // the search ladder has — everything between them is whatever space is left over.
        //
        // <see cref="ChromeSearchMinW"/> is a HARD FLOOR in both directions, and both halves matter (#88): the row may
        // not choose the field unless the centre lane can seat 280 (<see cref="Chrome.SearchLane"/>), and the field is
        // never LAID OUT below 280 either (<see cref="Chrome.FieldWidthFor"/>). The old ladder honoured only the first
        // half by accident — it compared the tab lane against <see cref="Chrome.PreferredSearchWidth"/>, which clamps
        // UP to 280, so a row with 90 DIP to spare still "wanted" 280 — and nothing at all enforced the second, so the
        // view's own `min(SearchWidth, measuredAvail)` could seat the field at any width whatsoever and clip it.
        public const float ChromeSearchMaxW = 420f;
        public const float ChromeSearchMinW = 280f;
        public const float ChromeSearchWidthRatio = 0.28f;

        /// <summary>What the focused field grows by (tuned F6: +80 on focus), and the clearance it keeps inside the room
        /// between the tabs and the trailing island (<c>min(rest + 80, room − 12)</c>), so it never covers a tab or the avatar.</summary>
        public const float ChromeSearchFocusGrowW = 80f;

        /// <inheritdoc cref="ChromeSearchFocusGrowW"/>
        public const float ChromeSearchFocusClearW = 12f;

        /// <summary>The MINIMUM GUARANTEED form of the search: a magnifier that CLICK-expands, styled as a bar-nav
        /// island button (40 + 2+2). Tabs are measured against THIS, not against the field — the search yields all the
        /// way to an icon before a single tab is evicted.</summary>
        public const float ChromeSearchIconW = 44f;

        // Tabs: the FLOOR is what the allocator counts with (a text tab narrower than this is unreadable); the CAP is
        // what a tab may grow to once the search is comfortable and there is still surplus.
        public const float ChromeTabMaxW = 200f;

        /// <summary>The Huge row's search and tab caps (board C-TitleBar: a 480 search, 240 tabs from 1920).</summary>
        public const float ChromeHugeSearchMaxW = 480f, ChromeHugeTabMaxW = 240f;
        public const float ChromeTabMinW = 110f;
        public const float ChromePinnedTabW = 40f;
        public const float ChromeTabViewportMinW = 32f;

        public static float DrawerRestingOpacity(bool open) => open ? 1f : 0f;
        public static float DrawerRestingTranslateX(bool open, float width) => open ? 0f : -width;
    }

    // ══ 2. THE MERGED CHROME ROW'S ALLOCATOR ════════════════════════════════════════════════════════════════════════

    /// <summary>Which shape the merged row's search takes at this width.</summary>
    public enum MergedSearchMode : byte { Field, Icon }

    /// <summary>Pure pressure allocator for the single 48-DIP chrome row. Themes can reserve search space before
    /// laying out scrolling tabs. Structural promotions carry the standard 40-DIP reserve; demotions are immediate.
    /// <para><b>Do not replace this with an <c>if (width &lt; X)</c> ladder.</b> Every threshold that remains
    /// (1360 / 1200 / 520) is a COST INPUT to the budget, not a layout branch.</para>
    /// <para><b>The seating invariant (#88).</b> Whenever <see cref="SearchMode"/> is
    /// <see cref="MergedSearchMode.Field"/>, the fixed islands, field width, and required tab room fit in the row.
    /// A reserved search prices one readable tab, leaving the full extent to the scrolling viewport.
    /// <see cref="FieldWidthFor"/> keeps the published width between the field's own minimum and maximum.</para>
    /// <para><b>Monotonicity (#88).</b> For a fixed tab extent and chip form, WIDENING the window can never demote the
    /// search. Every stage promotion is budget-checked, so it is entered only when the row still seats
    /// <see cref="Layout.ChromeSearchMinW"/> and the tabs beside its own new cost — a threshold is a PERMISSION, not a
    /// decision.</para>
    /// <para><b>Form and width are two different questions (#88).</b> <see cref="SearchMode"/> answers "which shape is
    /// on screen"; <see cref="SearchWidth"/>/<see cref="FieldWidthFor"/> answer "how wide is it". Asking both with one
    /// method that re-reads the form fresh on every call is wrong for a MOUNTED component: the mount/unmount decision (<c>CenterIsland</c>) and the mounted field's own
    /// re-render are driven by different signals and so can observe the allocator a frame apart. A field view must
    /// therefore never be reachable from the icon branch — it asks <see cref="FieldWidthFor"/> directly, which clamps
    /// the icon form's own 44 back up to the floor instead of trusting it (the clipped "Sear" stub of #88 was the two
    /// questions asked with one method).</para></summary>
    public readonly record struct Chrome(
        bool ShowName,
        bool ShowActions,
        bool ShowForward,
        bool ShowBack,
        bool ShowNewTab,
        bool ShowTrailing,
        // WHICH identity chip the trailing island is showing, so the budget charges the form actually on screen instead
        // of always assuming the 32-DIP avatar. Part of the record's identity on purpose: an auth transition
        // (Connecting → Profile, Live → Reconnect) IS a re-allocation of the row, and the view reads the form back off
        // this value, so the element tree can never disagree with the budget that sized it. (#88)
        FrameRules.ChipForm Chip,
        MergedSearchMode SearchMode,
        float SearchWidth,
        // The tabs viewport's RESERVED width (navigation and add buttons excluded — the row adds those on top). Issue #88: the box used
        // to HUG the tab strip's own measured content, so a title swinging inside the strip's min/max (or a tab count
        // change) shoved the centred search box by up to half the swing. This is a QUANTISED, content-independent
        // stand-in for that hug — sized off the measured natural extent, clamped to whatever the row can actually spare,
        // and held across resolves with a WIDEN-IMMEDIATELY / NARROW-AFTER-hysteresis shape: the OPPOSITE polarity
        // from the boolean stages below (which promote late, demote at once), because here it is GROWTH that must
        // never clip a longer title and SHRINKING that must not reclaim space only to hand it straight back.
        float LeadClusterW,
        // The width the FIELD is laid out at while it has focus or its suggestions are open (tuned F6): the rest width plus the
        // budget's focus growth, held inside the room between the tabs island and the trailing island less the focus clearance,
        // and never below the rest width. The room counts the RESERVED tab cluster, so widening spends only the two drag bands
        // and the tabs never move. Focus is not an input to Resolve: focusing the field never republishes the allocation.
        // In the icon form it is the icon's own width.
        float SearchExpandW = 0f,
        // The tabs island is ONE tab-count button instead of the strip (the budget's `TabsAsCount`: Classic's Compact title bar,
        // C-TitleBar's "≡, Back, Search, tab count"). The island is budgeted at one nav button and carries no "+" slot.
        bool TabCount = false,
        // The widest a strip tab grows under the budget the row was allocated by (Classic's Huge budget lets tabs grow wider).
        float TabMaxW = 0f,
        // The count form's button is OUT of the row: the window is too narrow to seat it whole beside the search icon and the captions (a
        // Compact window at the 300-DIP floor). It drops whole, as Back does, instead of being clipped into a sliver (TC2).
        bool TabsHidden = false,
        // What the row charged for the account's name (Chrome.PricedName: the measured name and its chrome, or the nominal before it is
        // known), so the chip caps its caption at exactly the room the allocator gave it. 0: a row resolved before this existed.
        float ProfileNameW = 0f)
    {
        /// <summary>The width the row charges for the named form: the account name's measured <paramref name="naturalName"/> plus its
        /// <see cref="Layout.ChromeProfileNameChrome"/> once the name is known (above 0), else the nominal <see cref="Layout.ChromeProfileNameW"/>;
        /// never above the budget's <paramref name="max"/> (<c>ChromeBudget.ProfileNameW</c>).</summary>
        public static float PricedName(float naturalName, float max)
            => MathF.Min(max, naturalName > 0f ? MathF.Ceiling(naturalName) + Layout.ChromeProfileNameChrome : Layout.ChromeProfileNameW);

        /// <summary>The name caption's cap on the chip: what <see cref="ProfileNameW"/> charged less the chrome around it (the nominal's
        /// for a row resolved without a price).</summary>
        public float ProfileNameCap => Actions.ProfileRules.NameCap(ProfileNameW > 0f ? ProfileNameW : Layout.ChromeProfileNameW);

        /// <summary>Below the threshold: bell and friends become profile-menu rows (pin simply drops — the tab/page
        /// context menu still offers it).</summary>
        public bool ActionsInMenu => !ShowActions;

        /// <summary>The PRE-MEASURE seed only (<c>Shell.Host</c>'s initial <c>ChromeLayout</c> value, and tests):
        /// <see cref="EstimatedTabExtent"/> assumes every tab sits at its 110-DIP floor, which is optimistic by up to
        /// 90 DIP per tab. That is the RIGHT direction — the seed only ever moves the extent UP as the strip measures
        /// itself — but a call site that HAS the measured extent must use <see cref="Resolve(float, float, Chrome?,
        /// FrameRules.ChipForm, ChromeBudget)"/> instead, which is what the shell's viewport effect does.</summary>
        public static Chrome FromWidth(float width, int tabCount,
            FrameRules.ChipForm chip = FrameRules.ChipForm.Profile, ChromeBudget? budget = null)
            => Resolve(width, EstimatedTabExtent(tabCount, 0, budget), null, chip, budget);

        /// <inheritdoc cref="FromWidth"/>
        public static Chrome Resolve(float width, int tabCount, Chrome? previous = null,
            FrameRules.ChipForm chip = FrameRules.ChipForm.Profile, ChromeBudget? budget = null)
            => Resolve(width, EstimatedTabExtent(tabCount, 0, budget), previous, chip, budget);

        /// <param name="width">The row's width.</param>
        /// <param name="naturalTabExtent">The strip's measured natural extent.</param>
        /// <param name="previous">The allocation on screen (the hysteresis memory); null for a fresh resolve.</param>
        /// <param name="chip">The identity chip's form.</param>
        /// <param name="budget">The budget (null = the active one).</param>
        /// <param name="tabs">The structure offers tabs (<c>ShellCapabilities.Tabs</c>, P5 ZK). False: the row has no tab island at all (no
        /// strip, no count button, no "+" slot) and prices none, so the search and the identity get its room.</param>
        /// <param name="resized">The width moved since <paramref name="previous"/> was resolved. The promotion reserve exists to stop a
        /// stage blinking while a resize drag hovers at its threshold, so it holds a stage back only then. At an unchanged width a
        /// stage that fits is admitted at once: the chip settling from "Connecting" to the avatar after sign-in, the name landing, a
        /// tab closing or a tier's budget must not leave bell, friends and pin hidden until the next resize (the reserve used to).</param>
        public static Chrome Resolve(float width, float naturalTabExtent, Chrome? previous = null,
            FrameRules.ChipForm chip = FrameRules.ChipForm.Profile, ChromeBudget? budget = null, bool tabs = true, bool resized = true)
        {
            var b = ShellPolicy.BudgetOr(budget);
            // No tabs: the count form's arithmetic with nothing to seat (no "+" slot, a zero island, a viewport floor of zero), and the
            // island is never admitted below (StageFor's `tabs`).
            if (!tabs) b = b with { TabsAsCount = true, TabViewportMinW = 0f };
            width = MathF.Max(0f, width);
            // The count form's island is one nav button whatever the strip would measure.
            naturalTabExtent = !tabs ? 0f : b.TabsAsCount ? b.NavButtonW : MathF.Max(b.TabViewportMinW, naturalTabExtent);
            var candidate = StageFor(width, naturalTabExtent, chip, b, tabs);
            if (previous is not { } old) return Compose(width, naturalTabExtent, in candidate, chip, null, b);
            if (!resized) return Compose(width, naturalTabExtent, in candidate, chip, old.LeadClusterW, b);

            var reserved = StageFor(MathF.Max(0f, width - b.PromotionHysteresisW), naturalTabExtent, chip, b, tabs);
            var held = new Stage(
                candidate.Name && (old.ShowName || reserved.Name),
                candidate.Actions && (old.ShowActions || reserved.Actions),
                candidate.Forward && (old.ShowForward || reserved.Forward),
                candidate.Back && (old.ShowBack || reserved.Back),
                candidate.NewTab && (old.ShowNewTab || reserved.NewTab),
                candidate.Trailing && (old.ShowTrailing || reserved.Trailing),
                candidate.Field && (old.SearchMode == MergedSearchMode.Field || reserved.Field),
                candidate.Tabs && (!old.TabsHidden || reserved.Tabs));
            return Compose(width, naturalTabExtent, in held, chip, old.LeadClusterW, b);
        }

        public float FixedBudgetFor(ChromeBudget? budget = null)
            => FixedBudget(ShowName, ShowActions, ShowForward, ShowBack, ShowNewTab, ShowTrailing, Chip, budget);

        public static float EstimatedTabExtent(int tabCount, int pinnedCount = 0, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            int open = Math.Max(1, tabCount);
            int pinned = Math.Clamp(pinnedCount, 0, open);
            return pinned * b.PinnedTabW + (open - pinned) * b.TabMinW;
        }

        /// <summary>Measured titles retain their full natural width whenever the window can fit them. Round UP so
        /// the quantisation itself never clips the last glyph or forces a needless horizontal scroll.</summary>
        public static float RequiredTabExtent(float naturalTabExtent, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return MathF.Max(b.TabViewportMinW, QuantiseUp(naturalTabExtent, b));
        }

        /// <summary>The island contains navigation and the add button beside the measured scrolling viewport.</summary>
        public float TabIslandWidth => TabIslandWidthFor();

        /// <summary><see cref="TabIslandWidth"/> over an explicit budget (null = the active one).</summary>
        public float TabIslandWidthFor(ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return LeadClusterW
                 + (ShowBack ? b.NavButtonW : 0f)
                 + (ShowForward ? b.NavButtonW : 0f)
                 + (ShowNewTab ? b.AddSlotW : 0f);
        }

        /// <summary>What the search WANTS at this window width — a DESIRE, never an entitlement. It clamps UP to
        /// <see cref="Layout.ChromeSearchMinW"/>, so on its own it says nothing about whether the row can seat a field;
        /// <see cref="SearchLane"/> is what answers that.</summary>
        public static float PreferredSearchWidth(float width, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return QuantiseDown(Math.Clamp(
                width * b.SearchWidthRatio,
                b.SearchMinW,
                b.SearchMaxW), b);
        }

        /// <summary>The DIPs the row can genuinely hand the centre island at this width, for this stage: the window
        /// minus the resolved fixed budget minus the tab lane's own required extent. This — not
        /// <see cref="PreferredSearchWidth"/> — is what the Field/Icon decision is made against, and it is what the
        /// field is then sized to. May be negative; the caller compares, it does not clamp. (#88)</summary>
        public static float SearchLane(float width, float naturalTabExtent,
            bool name, bool actionsInRow, bool forward, bool back, bool newTab, bool trailing,
            FrameRules.ChipForm chip = FrameRules.ChipForm.Profile, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return width
                 - FixedBudget(name, actionsInRow, forward, back, newTab, trailing, chip, b)
                 - SearchTabBudget(naturalTabExtent, b);
        }

        static float SearchTabBudget(float naturalTabExtent, ChromeBudget b)
            => b.ReserveSearchSpace && !b.TabsAsCount
                ? MathF.Max(b.TabMinW, b.TabViewportMinW)
                : RequiredTabExtent(naturalTabExtent, b);

        /// <summary>The width a FIELD is actually laid out at (at rest; <see cref="FocusedFieldWidth"/> while focused). This is the
        /// ONLY width computation a mounted field view may call — it never reads <see cref="SearchMode"/> and so it
        /// cannot answer 44, even when fed the icon form's own <see cref="SearchWidth"/> (<see cref="SearchWidthFor"/>
        /// publishes exactly 44 there): the clamp below floors it straight back up to
        /// <see cref="Layout.ChromeSearchMinW"/>. That is the form-vs-width split (#88) — "which shape is on screen" and
        /// "how wide is the field" are two different questions, and a FIELD asks only the second one.
        /// <para>The chrome row runs with the ELASTIC TABS LANE, which makes the bar's centre column
        /// <c>Grow=0, Shrink=0</c> — so the column HUGS the field and <c>TitleBar.CenterAvail</c> is a feedback of this
        /// very width, not an independent supply. A bare <c>min(SearchWidth, avail)</c> against it is therefore a
        /// one-way ratchet with no floor: one transient measurement (a mount-order frame, a mode flip, a frame where
        /// the animating tabs lane overran the row) latches the field at that width forever, because the only thing
        /// that could raise <c>avail</c> again is the field it already shrank. That is the clipped "Sear" stub.</para>
        /// <para>The rule: the ALLOCATOR is authoritative — it has already proved the row seats the published width
        /// (<c>FixedBudget + SearchWidth + RequiredTabExtent ≤ width</c>), and the result never leaves [min, max]. No
        /// measurement is read at all. #88 still honoured one at or above the minimum, to trim a field the row narrowed under;
        /// that was the same ratchet one floor up: after one narrower frame the field never WIDENED again (a window grown
        /// from 1180 to 1440 kept a 330 field where the allocation said 400). Tuned F6 drops it: the box follows the
        /// allocation in both directions.</para></summary>
        public static float FieldWidthFor(float searchWidth, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return Math.Clamp(searchWidth, b.SearchMinW, b.SearchMaxW);
        }

        /// <summary>The width the FOCUSED field is laid out at (tuned F6): the allocator's <see cref="SearchExpandW"/>, never
        /// below the rest width <paramref name="restW"/> (<see cref="FieldWidthFor"/>). Like the rest width it reads no
        /// measurement: the allocator already bounded <paramref name="expandW"/> by the room the row has. A non-finite allocation
        /// keeps the rest width.</summary>
        public static float FocusedFieldWidth(float expandW, float restW)
            => float.IsFinite(expandW) ? MathF.Max(expandW, restW) : restW;

        /// <summary>The row's non-tab, non-search DIPs. <paramref name="actionsInRow"/> reserves the budget's
        /// <c>RowActions</c> nav buttons at once (bell, friends, pin; a structure may state a fourth) REGARDLESS of whether pin actually applies to the current destination:
        /// a page that gains/loses a pin row must not reflow the whole trailing island, and an element tree that
        /// disagrees with the budget reflows the island on every navigation. There is no "…" reservation — Forward
        /// simply hides below its own threshold instead of moving to an overflow menu.
        /// <para>The global downloads indicator (visuals concept 4b) is one nav button charged at EVERY stage and in every state: it stands
        /// in the title bar's right group on every route (with the trailing island, or alone where the account lives in the drawer), and an
        /// idle indicator keeps its slot, so work starting or ending never re-allocates the row.</para></summary>
        public static float FixedBudget(bool name, bool actionsInRow, bool forward, bool back, bool newTab, bool trailing,
            FrameRules.ChipForm chip = FrameRules.ChipForm.Profile, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return b.BarLeadW
                 + (back ? b.NavButtonW : 0f)
                 + (forward ? b.NavButtonW : 0f)
                 + (newTab ? b.AddSlotW : 0f)
                 + (trailing ? ChipWidth(chip, b) : 0f)
                 + (trailing && name && chip == FrameRules.ChipForm.Profile ? b.ProfileNameW : 0f)
                 + (actionsInRow ? b.RowActions * b.NavButtonW : 0f)
                 + b.NavButtonW
                 + 2f * b.GutterMinW
                 + b.MinDragStripW
                 + b.CaptionClusterW;
        }

        /// <summary>What the identity chip really costs in the form <see cref="FrameRules.ChipFor"/> selects — the ONE
        /// place the row's four chips are priced. The budget used to know only the avatar's 32 DIP, which under-reserved
        /// the "Connecting" caption and the "Sign in"/"Reconnect" accent button by 52-68 DIP: more than the whole
        /// 16-DIP gutter cushion, so a narrow window overflowed into the clipped tabs island for the entire duration of
        /// a sign-in or a resume. (#88)
        /// <para>Only <see cref="FrameRules.ChipForm.Profile"/> can carry the display NAME — the other three forms are
        /// already a caption or a labelled button, so <see cref="Layout.ChromeProfileNameW"/> is charged with the avatar
        /// alone and the common path's flip widths are exactly where they were.</para></summary>
        public static float ChipWidth(FrameRules.ChipForm chip, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return chip switch
            {
                FrameRules.ChipForm.Connecting => b.ConnectingChipW,
                FrameRules.ChipForm.Reconnect => b.ReconnectChipW,
                FrameRules.ChipForm.SignIn => b.SignInChipW,
                _ => b.ProfileChipW,
            };
        }

        readonly record struct Stage(bool Name, bool Actions, bool Forward, bool Back, bool NewTab, bool Trailing, bool Field, bool Tabs = true);

        static Stage StageFor(float width, float naturalTabExtent, FrameRules.ChipForm chip, ChromeBudget b, bool tabsOffered = true)
        {
            bool name = false, actionsInRow = false;
            bool forward = width > b.ForwardEnterW;
            bool back = true, newTab = !b.TabsAsCount, trailing = !b.TrailingInDrawer;   // the count form has no strip, so no "+" slot; the drawer may carry the chip

            // The tab viewport is the last elastic lane. Under extreme pressure shed fixed islands before allowing it
            // to disappear; the captions and the compact search trigger never participate in that trade. Neither
            // optional island is bought yet, so this runs against the bare row — and it only ever binds far below the
            // narrowest width at which a field is possible at all (FixedBudget + 280 + one tab ≈ 780+).
            // The count form's island is one whole nav button, so that is what it must keep (a strip keeps its viewport's floor).
            // A structure without tabs has no island to keep at all.
            float essentialTabs = !tabsOffered ? 0f : b.TabsAsCount ? b.NavButtonW : b.TabViewportMinW;
            bool FitsEssential()
                => width - FixedBudget(name, actionsInRow, forward, back, newTab, trailing, chip, b) - b.SearchIconW
                   >= essentialTabs;
            if (!FitsEssential()) newTab = false;
            if (!FitsEssential()) trailing = false;
            if (!FitsEssential()) back = false;
            // The count form is one whole button or nothing: it needs its own nav-button width, never the strip's 32-DIP sliver.
            bool tabs = tabsOffered && (!b.TabsAsCount
                || width - FixedBudget(name, actionsInRow, forward, back, newTab, trailing, chip, b) - b.SearchIconW >= b.NavButtonW);

            // ── THE PROMOTION RULE (#88): a width threshold is a PERMISSION, not a decision ───────────────────────────
            //
            // The two optional islands used to enter on the raw width alone, which let a WIDER window buy 176 (actions)
            // or 90 (name) DIP of fixed cost out of the search's lane and demote the field to the magnifier — a window
            // that grew took the search box away, and the shortfall landed on the tabs island, which clips.
            //
            // Each is now admitted only when the row can still seat everything it had WITHOUT it: the search at its own
            // 280-DIP minimum and the tabs at their required extent, with the new cost already paid. That single test
            // also subsumes FitsEssential (a 280-DIP lane leaves far more than 32 beside the 44-DIP magnifier), and it
            // is MONOTONE in width — the lane grows with the window while the cost does not — so a promotion, once
            // affordable, stays affordable and the field it left standing is never taken away by widening.
            //
            // Order is the ladder's own priority, cheapest-to-lose last: the ACTIONS are considered first and the NAME
            // (the lowest-priority item in the row, and so the first to go) only on top of the decision above it. The
            // name therefore never appears while the three actions are still folded into the profile menu — and, because
            // its own gate is evaluated against the settled actions cost, it cannot flip back off as the window grows
            // past the actions' own entry.
            bool Affords(bool withName, bool withActions)
                => SearchLane(width, naturalTabExtent, withName, withActions, forward, back, newTab, trailing, chip, b)
                   >= b.SearchMinW;

            actionsInRow = width >= b.ActionsEnterW && Affords(false, true);
            // Only the avatar chip HAS a name column to open (the other three forms are already a caption or a labelled
            // button), so the stage is Profile-only and `FixedBudget` charges ChromeProfileNameW for that form alone.
            name = actionsInRow && chip == FrameRules.ChipForm.Profile
                && width >= b.NameEnterW && Affords(true, true);

            // THE HONEST FIELD TEST (#88). Ask what the centre lane can actually hand over, then ask whether that is at
            // least the field's own minimum. The previous form compared the leftover against `PreferredSearchWidth`,
            // which clamps UP to 280 — so it read as "is there room for the field's DESIRE", which happens to be the
            // same question only while the desire is exactly the minimum. Above 1000 DIP the desire runs ahead of the
            // minimum and the test became stricter than the row; the real damage was the other half of the contract
            // (`Compose` handing back 280+ whatever the lane was), which is what seated a clipped stub.
            float lane = SearchLane(width, naturalTabExtent, name, actionsInRow, forward, back, newTab, trailing, chip, b);
            bool field = lane >= b.SearchMinW;
            return new Stage(name, actionsInRow, forward, back, newTab, trailing, field, tabs);
        }

        static Chrome Compose(float width, float naturalTabExtent, in Stage stage, FrameRules.ChipForm chip,
            float? previousLeadClusterW, ChromeBudget b)
        {
            float searchWidth = SearchWidthFor(width, naturalTabExtent, in stage, chip, b);
            float lead = LeadClusterFor(width, naturalTabExtent, in stage, chip, searchWidth, previousLeadClusterW, b);
            float focusTabRoom = b.ReserveSearchSpace ? SearchTabBudget(naturalTabExtent, b) : lead;
            float expand = stage.Field ? ExpandWidthFor(width, in stage, chip, searchWidth, focusTabRoom, b) : searchWidth;
            return new Chrome(stage.Name, stage.Actions, stage.Forward, stage.Back, stage.NewTab, stage.Trailing, chip,
                stage.Field ? MergedSearchMode.Field : MergedSearchMode.Icon, searchWidth, lead, expand,
                b.TabsAsCount, b.TabMaxW, !stage.Tabs, b.ProfileNameW);
        }

        /// <summary>The focused field's width (tuned F6): <c>min(rest + grow, room − clear)</c>, quantised down, never below the
        /// rest width. The ROOM is the span the centre column and its two drag bands share: the window less the fixed budget
        /// (whose two gutter floors are given back, they ARE that span) and less the reserved tab cluster.</summary>
        static float ExpandWidthFor(float width, in Stage stage, FrameRules.ChipForm chip, float searchWidth, float lead, ChromeBudget b)
        {
            if (b.SearchFocusGrowW <= 0f) return searchWidth;
            float room = width - FixedBudget(stage.Name, stage.Actions, stage.Forward, stage.Back, stage.NewTab, stage.Trailing, chip, b)
                       + 2f * b.GutterMinW - lead;
            float expand = QuantiseDown(MathF.Min(searchWidth + b.SearchFocusGrowW, room - b.SearchFocusClearW), b);
            return MathF.Max(searchWidth, expand);
        }

        /// <summary>The field is sized to the LANE, capped by the desire and floored at the minimum — so the published
        /// <see cref="SearchWidth"/> is by construction a width the row can seat
        /// (<c>FixedBudget + SearchWidth + RequiredTabExtent ≤ width</c>), which is the invariant the view then trusts
        /// instead of second-guessing it against a measurement. (#88)</summary>
        static float SearchWidthFor(float width, float naturalTabExtent, in Stage stage, FrameRules.ChipForm chip, ChromeBudget b)
        {
            if (!stage.Field) return b.SearchIconW;
            float lane = SearchLane(width, naturalTabExtent,
                stage.Name, stage.Actions, stage.Forward, stage.Back, stage.NewTab, stage.Trailing, chip, b);
            return Math.Clamp(MathF.Min(PreferredSearchWidth(width, b), QuantiseDown(lane, b)),
                b.SearchMinW, b.SearchMaxW);
        }

        /// <summary>The tab lane's reserved width. Bounded by what the row can spare once the resolved fixed budget
        /// and search allotment are taken out — the SAME budget the boolean stages already pay, so this can never
        /// over-reserve and starve the row — and then held with the widen-now / narrow-later shape.</summary>
        static float LeadClusterFor(float width, float naturalTabExtent, in Stage stage, FrameRules.ChipForm chip,
            float searchWidth, float? previousLeadClusterW, ChromeBudget b)
        {
            // The count form's island is the one button, whole, or nothing (TC2): never a width the button would be clipped to.
            if (b.TabsAsCount) return stage.Tabs ? b.NavButtonW : 0f;
            float fixedBudget = FixedBudget(stage.Name, stage.Actions, stage.Forward, stage.Back, stage.NewTab, stage.Trailing, chip, b);
            float available = MathF.Max(b.TabViewportMinW, width - fixedBudget - searchWidth);
            if (b.ReserveSearchSpace) return available;
            float desired = MathF.Max(b.TabViewportMinW,
                MathF.Min(RequiredTabExtent(naturalTabExtent, b), available));
            float candidate = QuantiseDown(desired, b);
            float held = HeldLeadCluster(candidate, previousLeadClusterW, b);
            // A STRUCTURAL shrink of `available` (a window resize, or a stage losing a fixed island) always wins over
            // the hold — the hold exists to smooth CONTENT jitter at a fixed width, never to overflow the row.
            return MathF.Max(b.TabViewportMinW, MathF.Min(held, available));
        }

        /// <summary>WIDEN-IMMEDIATELY / NARROW-AFTER-<see cref="Layout.ChromePromotionHysteresisW"/>: a longer tab
        /// title must never clip (so growth is never delayed), but a shorter one must not yank the reservation back
        /// only to need it again next frame — the opposite polarity from the boolean stages, which hide overflow by
        /// NOT showing something yet, while this hides jitter by NOT giving space back yet.</summary>
        static float HeldLeadCluster(float candidate, float? previous, ChromeBudget b)
        {
            if (previous is not { } prev) return candidate;
            if (candidate >= prev) return candidate;
            return prev - candidate >= b.PromotionHysteresisW ? candidate : prev;
        }

        /// <summary>The tab strip's MEASURED natural extent, as the allocator consumes it: rounded UP to the
        /// width quantum and floored at one tab's minimum. The strip publishes its content extent on every re-measure;
        /// quantising here is what stops a sub-pixel title reflow from re-resolving the row.</summary>
        public static float TabExtentFromMetrics(float contentExtent, ChromeBudget? budget = null)
        {
            var b = ShellPolicy.BudgetOr(budget);
            return MathF.Max(b.TabMinW, QuantiseUp(contentExtent, b));
        }

        /// <summary>The UPWARD seed applied the instant a tab is added or unpinned, so the row can collapse the search in
        /// the same event turn instead of squeezing the new tab behind a stale measurement. Never lowers the measured
        /// value — the strip's own measurement does that.</summary>
        public static float SeedTabExtent(float measured, int tabCount, int pinnedCount, ChromeBudget? budget = null)
            => MathF.Max(measured, EstimatedTabExtent(tabCount, pinnedCount, budget));

        static float QuantiseDown(float value, ChromeBudget b)
            => MathF.Floor(value / b.WidthQuantumW) * b.WidthQuantumW;

        static float QuantiseUp(float value, ChromeBudget b)
            => MathF.Ceiling(value / b.WidthQuantumW) * b.WidthQuantumW;
    }

    // ══ 3. THE TAB WORKSPACE ════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>One open browser-style tab: a stable identity, the route it currently shows, and whether it survives
    /// the session (pinned tabs are the only cross-session subset).</summary>
    public sealed record WorkspaceTab(int Id, Route Route, bool Pinned);

    /// <summary>What the shell must do with its route after a workspace op. <see cref="Restore"/> is a tab SWITCH:
    /// show the tab's page as it was — no history push, no origin write. <see cref="Push"/> is a real navigation (a
    /// new tab opening on a fresh route). <see cref="None"/> leaves the route alone.</summary>
    public enum TabNavIntent : byte { None, Restore, Push }

    public readonly record struct TabNavResult(TabNavIntent Intent, Route? Route, int ActiveIndex);

    /// <summary>The shell's tab list + which tab is active, as a pure model. <see cref="ActiveId"/> is the ONE source
    /// of truth for "which tab is showing": the strip's own <c>SelectedIndex</c> cell is a PROJECTION the shell
    /// re-asserts after every op, so the engine control pre-writing it before it raises its selection event (its
    /// documented controlled-prop idiom) can never make an activation look like a no-op. That pre-write is exactly
    /// what made the old shell early-return on "selection unchanged" and leave the content on the previous tab's page.
    /// <para>Ids are minted once and never reused, so drag/reorder/pin moves keep every tab's identity (the keep-alive
    /// slot key and the strip's item key are both built from it).</para>
    /// <para><b>Collapsed (P5 ZK, owner Q4).</b> Under a structure without tabs (<c>ShellCapabilities.Tabs</c> false) the workspace is
    /// <see cref="Collapse">collapsed</see> to its active tab: <see cref="Tabs"/> holds that tab alone and the others are PARKED, in
    /// their order, with their ids and pins. Every navigation still lands on the active tab, "open in a new tab" navigates in place
    /// (<see cref="Open"/>), and the ops that would add, close, reorder or pin a tab are refused. The persisted subset is the WHOLE
    /// workspace (<see cref="PinnedSnapshot"/>), so a parked pin is never dropped from the settings file, and <see cref="Expand"/> puts
    /// every parked tab back around the active one when a structure with tabs comes back.</para></summary>
    public sealed class TabWorkspace
    {
        readonly List<WorkspaceTab> _tabs = [];
        int _nextId = 1;

        /// <summary>The whole workspace as it stood when it collapsed (the active tab at its place), or null while it is not collapsed.</summary>
        List<WorkspaceTab>? _parked;

        public IReadOnlyList<WorkspaceTab> Tabs => _tabs;

        /// <summary>The workspace is collapsed to its active tab (a structure without tabs is active).</summary>
        public bool Collapsed => _parked is not null;

        /// <summary>How many tabs are parked behind the active one while collapsed (0 otherwise).</summary>
        public int ParkedCount => _parked is { } parked ? Math.Max(0, parked.Count - 1) : 0;

        /// <summary>Collapse to the active tab and park the others (a structure without tabs became active). False when it already was.
        /// Never a route intent: the active tab and its page stay exactly as they are, and <see cref="PinnedRevision"/> does not move
        /// (the persisted subset is the whole workspace either way).</summary>
        public bool Collapse()
        {
            if (_parked is not null) return false;
            _parked = new List<WorkspaceTab>(_tabs);
            var active = Active;
            _tabs.Clear();
            _tabs.Add(active);
            return true;
        }

        /// <summary>Put every parked tab back, in its order, around the active tab (a structure with tabs became active). The active tab
        /// stays active and keeps the route it has now. False when the workspace was not collapsed. Never a route intent.</summary>
        public bool Expand()
        {
            if (_parked is null) return false;
            var whole = WholeWorkspace();
            _parked = null;
            _tabs.Clear();
            _tabs.AddRange(whole);   // no pin or selection moved while collapsed, so the last-selected pin stands as it is
            return true;
        }

        /// <summary>The workspace as a structure with tabs would show it: the parked tabs with the live active tab at its place (pins kept
        /// a prefix), or the live list when nothing is parked.</summary>
        List<WorkspaceTab> WholeWorkspace()
        {
            if (_parked is not { } parked) return _tabs;
            var live = _tabs[0];
            var whole = new List<WorkspaceTab>(parked.Count + 1);
            bool placed = false;
            for (int i = 0; i < parked.Count; i++)
            {
                if (parked[i].Id == live.Id) { whole.Add(live); placed = true; }
                else whole.Add(parked[i]);
            }
            if (!placed) whole.Add(live);
            // Pins are always the leading block: a stable partition, in case the live tab's pin differs from its parked copy.
            var ordered = new List<WorkspaceTab>(whole.Count);
            foreach (var t in whole) if (t.Pinned) ordered.Add(t);
            foreach (var t in whole) if (!t.Pinned) ordered.Add(t);
            return ordered;
        }
        public int Count => _tabs.Count;
        public int ActiveId { get; private set; }
        public int ActiveIndex => IndexOf(ActiveId);
        public WorkspaceTab Active => _tabs[ActiveIndex];

        /// <summary>The pinned tab that was selected most recently — the one a cold start reopens on. Survives
        /// switching to an UNPINNED tab (that is the whole point: the session-only tab is gone next launch, this one
        /// is not).</summary>
        public int LastSelectedPinnedId { get; private set; } = -1;

        /// <summary>Bumped whenever the PERSISTED subset changes (pinned membership/order, a pinned tab's route, or
        /// <see cref="LastSelectedPinnedId"/>). The shell compares it against the revision it last saved, so every op
        /// that touches pins persists them and no op that does not pays for a settings write.</summary>
        public int PinnedRevision { get; private set; }

        public TabWorkspace() => SeedHome();

        public int IndexOf(int id)
        {
            for (int i = 0; i < _tabs.Count; i++) if (_tabs[i].Id == id) return i;
            return -1;
        }

        /// <summary>Open a new tab on <paramref name="route"/> and make it active. An unpinned tab appends at the end;
        /// a pinned one joins the end of the pinned block (pins are always a prefix). Always a
        /// <see cref="TabNavIntent.Push"/>: the route is a new place, so it belongs on the back stack.</summary>
        public TabNavResult Open(Route route, bool pinned = false)
        {
            // Collapsed: there is no tab to open, so the route opens IN PLACE on the active tab (still a real navigation).
            if (_parked is not null) return new TabNavResult(TabNavIntent.Push, route, ActiveIndex);
            var tab = new WorkspaceTab(_nextId++, route, pinned);
            int at = pinned ? PinnedBoundary() : _tabs.Count;
            _tabs.Insert(at, tab);
            ActiveId = tab.Id;
            if (pinned) { LastSelectedPinnedId = tab.Id; PinnedRevision++; }
            return new TabNavResult(TabNavIntent.Push, route, at);
        }

        /// <summary>Open a new tab on <paramref name="route"/> BEHIND the active one (P6 WK, tabs Off with the workspace kept): the tab joins
        /// the workspace where <see cref="Open"/> would put it, but the active tab, its page and the back stack do not move. Never a route
        /// intent (<see cref="TabNavIntent.None"/>; the active index is re-reported, as an insert before it may shift it). Collapsed: refused
        /// (there is no workspace to add to).</summary>
        public TabNavResult OpenInBackground(Route route, bool pinned = false)
        {
            if (_parked is not null) return None();
            var tab = new WorkspaceTab(_nextId++, route, pinned);
            int at = pinned ? PinnedBoundary() : _tabs.Count;
            _tabs.Insert(at, tab);
            if (pinned) PinnedRevision++;
            return None();
        }

        /// <summary>Ctrl+Tab / Ctrl+Shift+Tab (P6 WK): activate the tab <paramref name="delta"/> places from the active one, wrapping at
        /// both ends. A one-tab workspace (or a collapsed one) answers <see cref="TabNavIntent.None"/>.</summary>
        public TabNavResult Cycle(int delta)
        {
            int n = _tabs.Count;
            if (n <= 1 || delta == 0) return None();
            int next = ((ActiveIndex + delta) % n + n) % n;
            return Activate(next);
        }

        /// <summary>Make the tab at <paramref name="index"/> active. The index is whatever the caller has in hand (the
        /// strip's click index, a spring-load's id lookup) — never trusted as "already selected": only
        /// <see cref="ActiveId"/> decides that. Out of range → <see cref="TabNavIntent.None"/>.</summary>
        public TabNavResult Activate(int index)
        {
            if ((uint)index >= (uint)_tabs.Count) return None();
            var tab = _tabs[index];
            if (tab.Id == ActiveId) return None();
            ActiveId = tab.Id;
            if (tab.Pinned && LastSelectedPinnedId != tab.Id) { LastSelectedPinnedId = tab.Id; PinnedRevision++; }
            return new TabNavResult(TabNavIntent.Restore, tab.Route, index);
        }

        public TabNavResult ActivateById(int id) => Activate(IndexOf(id));

        /// <summary>The active tab as an index into the PINNED block, or −1 when the active tab is session-only — what the
        /// session document persists (G-258). Never the tab id: ids are minted per process (<c>_nextId</c> restarts at 1),
        /// so a persisted id can name an unrelated tab on the next launch.</summary>
        public int ActivePinnedIndex
        {
            get
            {
                // Collapsed: the index in the whole workspace, which is what the next launch restores.
                var tabs = WholeWorkspace();
                int index = -1;
                for (int i = 0; i < tabs.Count; i++) if (tabs[i].Id == ActiveId) { index = i; break; }
                return index >= 0 && tabs[index].Pinned ? index : -1;   // pins are a prefix: the index IS the pinned index
            }
        }

        /// <summary>Re-select a PINNED tab by its index in the pinned block WITHOUT a route intent — the cold-start session
        /// restore, which already knows the route it is about to put on the tab (<see cref="RestoreActiveRoute"/>). Does
        /// not touch <see cref="LastSelectedPinnedId"/>: restore must not rewrite pins. False when there is no such pin
        /// (−1 = the session's tab was session-only, or the pins changed since), leaving the pinned default selected.</summary>
        public bool TrySelectPinned(int pinnedIndex)
        {
            if (_parked is not null) return false;   // a cold restore runs before any structure collapses the workspace
            if ((uint)pinnedIndex >= (uint)PinnedBoundary()) return false;
            ActiveId = _tabs[pinnedIndex].Id;
            return true;
        }

        /// <summary>Close the tab at <paramref name="index"/>. The LAST tab is never closed. Closing the ACTIVE tab
        /// selects its right neighbour (else the left one) and restores that tab's route; closing a BACKGROUND tab
        /// changes nothing the user is looking at, so it is <see cref="TabNavIntent.None"/>.</summary>
        public TabNavResult Close(int index)
        {
            if (_parked is not null || _tabs.Count <= 1 || (uint)index >= (uint)_tabs.Count) return None();
            var closing = _tabs[index];
            bool wasActive = closing.Id == ActiveId;
            _tabs.RemoveAt(index);
            if (closing.Pinned) PinnedRevision++;
            if (!wasActive)
            {
                ReconcileLastPinned();
                return None();
            }
            int next = Math.Min(index, _tabs.Count - 1);
            ActiveId = _tabs[next].Id;
            ReconcileLastPinned();
            return new TabNavResult(TabNavIntent.Restore, _tabs[next].Route, next);
        }

        public TabNavResult CloseById(int id) => Close(IndexOf(id));

        /// <summary>Close every tab <paramref name="remove"/> selects (the "close others / to the right / all
        /// unpinned" menu). An emptied workspace reseeds a Home tab. The active tab, when it survives, stays where it
        /// is; when it went, the tab now at its old index (clamped) takes over.</summary>
        public TabNavResult CloseWhere(Func<WorkspaceTab, bool> remove)
        {
            if (_parked is not null) return None();   // collapsed: the parked tabs are kept, and the one live tab is never closed
            int oldIndex = ActiveIndex;
            bool activeGone = false;
            for (int i = _tabs.Count - 1; i >= 0; i--)
            {
                var tab = _tabs[i];
                if (!remove(tab)) continue;
                _tabs.RemoveAt(i);
                if (tab.Pinned) PinnedRevision++;
                if (tab.Id == ActiveId) activeGone = true;
            }
            if (_tabs.Count == 0)
            {
                SeedHome();
                ReconcileLastPinned();
                return new TabNavResult(TabNavIntent.Restore, _tabs[0].Route, 0);
            }
            if (!activeGone)
            {
                ReconcileLastPinned();
                return None();
            }
            int next = Math.Clamp(oldIndex, 0, _tabs.Count - 1);
            ActiveId = _tabs[next].Id;
            ReconcileLastPinned();
            return new TabNavResult(TabNavIntent.Restore, _tabs[next].Route, next);
        }

        /// <summary>Pin/unpin a tab: it moves to the pinned boundary (pins are always the leading block) and keeps its
        /// identity, so the active tab stays active even when its index changes. Never a route intent.</summary>
        public TabNavResult SetPinned(int id, bool pinned)
        {
            int index = IndexOf(id);
            if (_parked is not null || index < 0 || _tabs[index].Pinned == pinned) return None();
            var tab = _tabs[index] with { Pinned = pinned };
            _tabs.RemoveAt(index);
            _tabs.Insert(PinnedBoundary(), tab);
            if (pinned && id == ActiveId) LastSelectedPinnedId = id;
            else if (!pinned && LastSelectedPinnedId == id) LastSelectedPinnedId = FirstPinnedId();
            PinnedRevision++;
            return None();
        }

        /// <summary>Every navigation lands on the ACTIVE tab (browser semantics: the tab follows the page). Returns
        /// whether that tab is pinned, i.e. whether the persisted subset just changed.</summary>
        public bool SetActiveRoute(Route route)
        {
            int index = ActiveIndex;
            var tab = _tabs[index];
            if (!SameSlot(tab.Route, route) || tab.Route.ArtistVisit != route.ArtistVisit)
                _tabs[index] = tab with { Route = route };
            if (tab.Pinned) PinnedRevision++;
            return tab.Pinned;
        }

        /// <summary>Cold start, the session half (G-258): the restored route lands on the ACTIVE tab, so the strip's label
        /// names the page on screen instead of the seeded Home — the same "the tab follows the page" rule
        /// <see cref="SetActiveRoute"/> applies to a navigation, but WITHOUT bumping <see cref="PinnedRevision"/>: restore
        /// must not rewrite pins (0.2.9 <c>RestoreSessionNav</c>). Returns the active tab's id.</summary>
        public int RestoreActiveRoute(Route route)
        {
            int index = ActiveIndex;
            var tab = _tabs[index];
            if (!SameSlot(tab.Route, route)) _tabs[index] = tab with { Route = route };
            return tab.Id;
        }

        /// <summary>Cold start: replace the workspace with the persisted pins (routes run through
        /// <see cref="Shell.Parse"/>, so a legacy key in the settings file never reaches the router) and select the
        /// one that was last selected. No pins → a single Home tab. Returns the active tab's route.</summary>
        public Route RestorePinned(in WorkspaceTabsSnapshot snapshot)
        {
            _parked = null;   // a restore replaces the whole workspace; the active structure collapses it again if it has no tabs
            _tabs.Clear();
            for (int i = 0; i < snapshot.Tabs.Length; i++)
            {
                var saved = snapshot.Tabs[i];
                _tabs.Add(new WorkspaceTab(_nextId++, Parse(saved.Route, saved.Arg ?? ""), Pinned: true));
            }
            if (_tabs.Count == 0)
            {
                SeedHome();
                LastSelectedPinnedId = -1;
                return _tabs[0].Route;
            }
            int selected = Math.Clamp(snapshot.LastSelected, 0, _tabs.Count - 1);
            ActiveId = _tabs[selected].Id;
            LastSelectedPinnedId = ActiveId;
            return _tabs[selected].Route;
        }

        /// <summary>The persisted subset: pinned tabs in order + which of them is <see cref="LastSelectedPinnedId"/>
        /// (the first pin when none is). Round-trips through <see cref="WorkspaceTabs"/>.</summary>
        public WorkspaceTabsSnapshot PinnedSnapshot()
        {
            var pins = new List<PersistedTab>();
            int selected = -1;
            var tabs = WholeWorkspace();   // collapsed: the parked pins are persisted too (owner Q4)
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                if (!tab.Pinned) continue;
                if (tab.Id == LastSelectedPinnedId) selected = pins.Count;
                pins.Add(new PersistedTab(NameOf(tab.Route), ArgOf(tab.Route)));
            }
            if (pins.Count > 0 && selected < 0) selected = 0;
            return new WorkspaceTabsSnapshot(pins.ToArray(), selected);
        }

        /// <summary>How many tabs are pinned (always a prefix).</summary>
        public int PinnedCount => PinnedBoundary();

        /// <summary>Closable is a RULE, not a hover: a pinned tab never shows ⓧ, and neither does the last tab.</summary>
        public static bool IsClosable(WorkspaceTab tab, int tabCount) => !tab.Pinned && tabCount > 1;

        /// <summary>"Close all unpinned tabs" is enabled while ANY tab is unpinned.</summary>
        public bool HasAnyUnpinned()
        {
            for (int i = 0; i < _tabs.Count; i++) if (!_tabs[i].Pinned) return true;
            return false;
        }

        /// <summary>"Close other tabs" is enabled while an unpinned tab other than <paramref name="id"/> exists.</summary>
        public bool HasOtherUnpinned(int id)
        {
            for (int i = 0; i < _tabs.Count; i++) if (_tabs[i].Id != id && !_tabs[i].Pinned) return true;
            return false;
        }

        /// <summary>"Close tabs to the right" is enabled while an unpinned tab sits right of <paramref name="index"/>.</summary>
        public bool HasUnpinnedToRight(int index)
        {
            for (int i = Math.Max(0, index + 1); i < _tabs.Count; i++) if (!_tabs[i].Pinned) return true;
            return false;
        }

        TabNavResult None() => new(TabNavIntent.None, null, ActiveIndex);

        void SeedHome()
        {
            var home = new WorkspaceTab(_nextId++, new Route(RouteKind.Home), Pinned: false);
            _tabs.Add(home);
            ActiveId = home.Id;
        }

        int PinnedBoundary()
        {
            int boundary = 0;
            while (boundary < _tabs.Count && _tabs[boundary].Pinned) boundary++;
            return boundary;
        }

        int FirstPinnedId()
        {
            for (int i = 0; i < _tabs.Count; i++) if (_tabs[i].Pinned) return _tabs[i].Id;
            return -1;
        }

        /// <summary>After a removal or a selection: the active tab, when pinned, IS the last-selected pin; otherwise
        /// the remembered one must still exist, else the first pin (or none) stands in.</summary>
        void ReconcileLastPinned()
        {
            int before = LastSelectedPinnedId;
            var active = Active;
            if (active.Pinned) LastSelectedPinnedId = active.Id;
            else if (IndexOf(LastSelectedPinnedId) < 0) LastSelectedPinnedId = FirstPinnedId();
            if (LastSelectedPinnedId != before) PinnedRevision++;
        }
    }

    /// <summary>THE TABS CAPABILITY (P5 ZK, owner Q4): a structure without tabs collapses the workspace to its active tab (the others
    /// parked and still persisted), one with tabs puts them back. The frame runs it from an effect over the active capabilities, so it
    /// lands inside the theme transaction that changed them (a switch, or an option that turns tabs off in place). Nothing navigates:
    /// the page on screen stays. Returns whether the workspace changed.</summary>
    internal static bool FollowTabsCapability(bool tabs)
    {
        if (!(tabs ? Tabs.Expand() : Tabs.Collapse())) return false;
        SelectedTab.Value = Tabs.ActiveIndex;
        TabsVersion.Value++;
        return true;
    }

    /// <summary>WHEN the strip relabels. A navigation commits <c>Motion</c>, <c>Current</c> and the tab's route in ONE
    /// flush, but the page it replaces is still on screen for its exit leg (<see cref="Design.Nav.ExitDurationMs"/>) —
    /// so a tab labelled from its own route names the NEXT page while the previous one is still leaving, one frame
    /// (and then 90 ms) ahead of the content. The strip therefore labels the active tab from <c>Shell.Shown</c>, the
    /// route the content host reports once the exit leg has run, and only falls back to the tab's own route when the
    /// staged route is not about that tab.</summary>
    public static class TabLabelStaging
    {
        /// <summary>The route the tab's label and glyph come from. <paramref name="shown"/> wins when it is a real route
        /// on the SAME tab (a tab id is 1-based; a Tab of 0 is a route that never went through a commit — the boot Home,
        /// a restored pin — and must not claim every other un-normalised tab); otherwise the tab's own route stands.
        /// The pin id and the drop target keep the tab's route regardless — they describe the DESTINATION, not what
        /// is on screen right now.</summary>
        public static Route LabelRoute(in Route tabRoute, in Route shown)
            => !shown.IsNone && shown.Tab != 0 && shown.Tab == tabRoute.Tab ? shown : tabRoute;

        /// <summary>How long the label lags the commit: the exit leg, exactly. The OS reduced-motion
        /// preference runs no exit leg, so there the label lands with the page (the next timer tick).</summary>
        public static float DelayMs(bool reducedMotion)
            => reducedMotion ? 0f : Design.Nav.ExitDurationMs;
    }

    // ══ 4. THE PINNED SUBSET'S CODEC ════════════════════════════════════════════════════════════════════════════════

    /// <summary>One persisted tab: the opaque route key + its display arg, exactly the pair 0.2.9 wrote.</summary>
    public sealed record PersistedTab(string Route, string? Arg);

    /// <summary>The decoded pinned subset.</summary>
    public readonly record struct WorkspaceTabsSnapshot(PersistedTab[] Tabs, int LastSelected);

    /// <summary>AOT-safe codec for the pinned subset of the shell workspace. Ordinary tabs are deliberately
    /// session-only. v1; caps 128 tabs / 1024-char route / 4096-char arg; a corrupt or too-new document decodes to an
    /// EMPTY set rather than throwing.</summary>
    public static class WorkspaceTabs
    {
        public const int CurrentVersion = 1;
        public const int MaxTabs = 128;
        public const int MaxRouteChars = 1024;
        public const int MaxArgChars = 4096;

        public static WorkspaceTabsSnapshot Decode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new WorkspaceTabsSnapshot([], -1);
            try
            {
                var doc = JsonSerializer.Deserialize(raw, WorkspaceTabsJson.Default.WorkspaceTabsDocument);
                if (doc is null || doc.Version != CurrentVersion || doc.Tabs is null)
                    return new WorkspaceTabsSnapshot([], -1);
                var valid = new List<PersistedTab>(Math.Min(doc.Tabs.Length, MaxTabs));
                int selected = -1;
                for (int i = 0; i < doc.Tabs.Length && valid.Count < MaxTabs; i++)
                {
                    var tab = doc.Tabs[i];
                    if (tab is null || string.IsNullOrWhiteSpace(tab.Route) || tab.Route.Length > MaxRouteChars
                        || (tab.Arg?.Length ?? 0) > MaxArgChars) continue;
                    if (i == doc.LastSelected) selected = valid.Count;
                    valid.Add(new PersistedTab(tab.Route, tab.Arg));
                }
                if (selected >= valid.Count) selected = valid.Count > 0 ? 0 : -1;
                return new WorkspaceTabsSnapshot(valid.ToArray(), selected);
            }
            catch (Exception)
            {
                return new WorkspaceTabsSnapshot([], -1);
            }
        }

        public static string Encode(IReadOnlyList<PersistedTab> tabs, int lastSelected)
        {
            int count = Math.Min(tabs.Count, MaxTabs);
            var copy = new PersistedTab[count];
            for (int i = 0; i < count; i++) copy[i] = tabs[i];
            int selected = count == 0 ? -1 : Math.Clamp(lastSelected, 0, count - 1);
            return JsonSerializer.Serialize(
                new WorkspaceTabsDocument(CurrentVersion, selected, copy),
                WorkspaceTabsJson.Default.WorkspaceTabsDocument);
        }

        public static string Encode(in WorkspaceTabsSnapshot snapshot) => Encode(snapshot.Tabs, snapshot.LastSelected);
    }

}

/// <summary>The persisted pinned-tab document (v1). Namespace level, not nested: a source-generated
/// <c>JsonSerializerContext</c> cannot live inside a STATIC class.</summary>
internal sealed record WorkspaceTabsDocument(int Version, int LastSelected, Shell.PersistedTab[] Tabs);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WorkspaceTabsDocument))]
internal sealed partial class WorkspaceTabsJson : JsonSerializerContext;
