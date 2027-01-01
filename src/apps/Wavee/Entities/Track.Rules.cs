// ── Entities/Track.Rules.cs ────────────────────────────────────────────────────────────────────────────────────────
// every pure rule of the track surface: the lane table, the tier + relief ladders (the density ladders are the style's, M3), the
// sort cycle, the command-bar fit, the filter model, the expanded-row facts, the shared number formats (incl. the exact
// key / camelot tables), the membership diff, the reorder rules, the right-click target resolver, not-yet-out
//
// Role: CORE
// Owner: M
// Wave: 4.5
// Budget: 1,200 lines — a NAMED partial of Track.cs, because Track.cs's 1,200 cannot hold the columns AND the rules
// Spec: ch 01 §8-§9, ch 04 §8 (plan §5 Wave 4.5, A2)
//
// ── WHAT THIS FILE IS ────────────────────────────────────────────────────────────────────────────────────────────────
//
// A VERBATIM port. Every constant, ladder, hysteresis band, yield order and reset threshold below is 0.2.9's, from
// `Features/Detail/{DetailTrackTableRules, DetailTrackCommandBarLayout, TrackFilterModel, TrackExpandedFacts,
// PlaylistReorderRules, DetailConfig (DetailFormat)}.cs`, `Components/{TrackRow.cs:101-166,578, MembershipDiff.cs}`,
// `DetailTracks.cs:626-681` and `Actions/TrackTargetResolver.cs`. Chapter 04 §9 names the one fidelity risk that has no
// wireframe: "the table's pure rules are re-derived instead of ported". They are 1,100 lines of tested decisions, and
// each number carries the measured reason it has (Plays 52 because "1.85B" is ~42 DIP at 14 px; Date 88 because the
// HEADER is wider than the value). Re-deriving any of them by eye reproduces the defect it closed.
//
// What CHANGED is the input shape, never the decision: 0.2.9 records become handles, interned strings, unix SECONDS in
// an `int` (0 = none) and the two closed rings (`Key`, `Camelot`) as one-based bytes. Everything here is pure — no
// engine UI type (the `SelectionModel` the resolver mutates is a plain model), no clock (a rule that needs "now" takes
// it), and no allocation on a path a row runs per recycle (`MembershipDiff.RowKeyMatches` compares in place,
// `FilterRow.Of` resolves interned strings and never concatenates, the key tables are lookups).

using System.Globalization;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using Wavee.Theming;

namespace Wavee;

public readonly partial struct Track
{
    // ══ 1. THE LANE TABLE AND THE COLUMN SET ═════════════════════════════════════════════════════════════════════════

    /// <summary>THE lane width table — read by the width tracks the grid is built from, by the cells that fill them and
    /// by the relief ladder that decides which yield; a metric the ladder computes from one number while the grid is
    /// built from another silently mis-predicts the squeeze. Every fixed width is its widest REALISTIC content plus optical
    /// margin at the Classic 14/20 caption or its 11 px uppercase header, whichever is larger.</summary>
    public static class Lane
    {
        /// <summary>The # ↔ play/pause lane — ONE number with <see cref="Heart"/>: at 36 beside the heart's 28 it read as
        /// a gutter with a number lost in it. Holds three digits, the 24-DIP transport and the header's "#" between its
        /// two <see cref="NumCaretSlot"/>s.</summary>
        public const float Num = 28f;
        /// <summary>The header's symmetric caret slot inside <see cref="Num"/> (the caret draws in the trailing one), so
        /// turning the sort indicator on never nudges the "#" off the numbers under it.</summary>
        public const float NumCaretSlot = 9f;
        /// <summary>Exactly the 28-DIP like hit target.</summary>
        public const float Heart = 28f;
        /// <summary>The TRAILING ♥ lane (<see cref="ColumnSet.HeartTrailing"/>), the one that sits just before the
        /// duration — 32, not <see cref="Heart"/>'s 28. The leading heart lives in the row's opening cluster, where 28 is
        /// already the gutter's rhythm; the trailing one stands against the duration clock and pays 2 DIP of air on each
        /// side of the SAME 28-DIP hit target, so the glyph never touches "3:47". A set carries exactly ONE of the two,
        /// so the two numbers can never both be in one grid.</summary>
        public const float HeartTrailing = 32f;
        /// <summary>The art lane — one number with <see cref="RowMetrics.ThumbSize"/>.</summary>
        public const float Thumb = 32f;
        /// <summary>Added by: a 24-DIP avatar + 8 gap + ~100 of name.</summary>
        public const float By = 132f;
        /// <summary>Sized to the "Date added" HEADER; "Sep 28, 2024" ≈ 86 at 14 px is why this is 88, not 76.</summary>
        public const float Date = 88f;
        /// <summary>"1.85B" is ~42 DIP at 14 px; the lane was 84 — the table's single biggest slack.</summary>
        public const float Plays = 52f;
        /// <summary>A 6-DIP swatch + "171.1" + "·" + one key token, with the 4-DIP gaps.</summary>
        public const float Tempo = 80f;
        /// <summary>"1:59:59" (an episode in a playlist), not just "59:59".</summary>
        public const float Duration = 52f;
        /// <summary>The duration lane of a set whose heart and "..." stand in it on row hover (<see cref="ColumnSet.HoverActions"/>): the time's 52 and room for the two 28 targets.</summary>
        public const float DurationHover = 64f;
        /// <summary>The trailing "…" lane (a 28-DIP button + air), revealed on row hover. There is no film lane any more
        /// (tuned Classic L3): a video is the small film glyph after the title, so the trailing lane is the same on a
        /// release with a video and one without.</summary>
        public const float Actions = 40f;
        /// <summary>The expand chevron's hit target.</summary>
        public const float Expand = 26f;

        // The identity STAR lanes: weights and a readable FLOOR each, ratio-consistent (120 : 90 : 90 == 1 : .75 : .75),
        // so a star pool equal to the floors' sum hands every identity lane exactly its floor.
        public const float TitleStar = 1f;
        public const float ArtistStar = 0.75f;
        public const float AlbumStar = 0.75f;
        /// <summary>~14 characters of BodyStrong 14/20 — below this the Title states nothing.</summary>
        public const float TitleFloor = 120f;
        /// <summary>Classic's Artist lane — ~11 characters of Caption 14/20, one billed name.</summary>
        public const float ArtistFloor = 90f;
        public const float AlbumFloor = 90f;
    }

    /// <summary>Which optional lanes a track row shows; #, Title and Duration are always present. Cell (and track) order:
    /// # · ♥ · thumb · Title · Artist · Album · AddedBy · DateAdded · Plays · Tempo · ♥(trailing) · Duration · Actions ·
    /// Expand.
    /// SHARED by the header and every row builder, and it is the width-track CACHE KEY (ch 01 §9): a value record with no
    /// mutable field, or the cache forks. <paramref name="Actions"/> is the hover "…" lane; <paramref name="Tier"/> is the width tier the set was built for,
    /// so header, rows and tracks derive the SAME padding/gap; <paramref name="Tempo"/> means "this surface wants BPM·Key"
    /// (the tier gate is <see cref="RowMetrics.ShowTempo"/>); <paramref name="Artist"/> is Classic's dedicated lane;
    /// <paramref name="Classic"/> rides with the shape so persistent rows re-skin live.
    /// <para><paramref name="HeartTrailing"/> is the library reader's row (<c>28 | 1fr | 32 | 52</c>): the SAME heart, on
    /// the RIGHT, immediately before the duration, at <see cref="Lane.HeartTrailing"/>. MUTUALLY EXCLUSIVE with
    /// <paramref name="Heart"/> — a row states its like once — and the gate both the width track and the cell read is
    /// <see cref="RowMetrics.ShowHeartTrailing"/>, which normalizes a set that asks for both by keeping the LEADING
    /// heart (the lane every existing surface already reserves). On the relief ladder it is the heart lane (it yields as
    /// one with the leading heart): the reader row sets it at one fixed width, a quiet table (Liked, D16) at every tier.</para>
    /// <para><paramref name="Quiet"/> is a collection's register (<see cref="Detail.Config.QuietRows"/>, Liked Songs, tuned Classic D16):
    /// the plates run the list's full width with no zebra, the header rule with them, the titles are regular weight and the heart
    /// shows only on the hovered (or focused) row — every row of the collection is liked, so a column of hearts says nothing.</para>
    /// <para><paramref name="Compact"/> is the structure's Compact row form (<c>DetailTableTier.CompactRows</c>, board C-TrackList compact): no column
    /// header (its hairline stays), and a Modern row states its duration in its subline instead of a lane of its own
    /// (<see cref="RowMetrics.ShowDuration"/>).</para>
    /// <para><paramref name="IndexHidden"/> drops the "#" lane (<c>DetailTableTier.ListIndex</c> false: a Modern list row at Compact, board C-TrackList
    /// compact, whose now-playing row is told by its accent title). The width track, the cell count, every row builder and the header read it.</para></summary>
    public readonly record struct ColumnSet(bool Album, bool By, bool Date, bool Plays, bool Heart, bool Thumb,
                                            bool Actions = true, int Tier = 0, bool Tempo = false, bool Expand = false,
                                            bool Artist = false, bool Classic = false, bool HeartTrailing = false,
                                            bool Quiet = false, bool Compact = false, bool IndexHidden = false, bool HoverActions = false, bool DurationKept = false, float DurationWidth = 0f,
                                            float HeartWidth = 0f, bool Notes = false);

    /// <summary>What the list is sorted by; <see cref="Index"/> = the context's own order. PERSISTED — new columns append
    /// and existing values never move.</summary>
    public enum SortColumn { Index, Title, Album, Duration, Artist, DateAdded, Plays }

    /// <summary>The sort state persisted per context (<c>Detail.SortKeys</c>).</summary>
    public readonly record struct SortSpec(SortColumn Column, bool Descending)
    {
        public static readonly SortSpec Default = new(SortColumn.Index, false);
    }

    /// <summary>The identity lanes a row style selects.</summary>
    public readonly record struct IdentityColumns(bool Thumb, bool Artist, bool ArtistInTitle);

    /// <summary>The trailing lanes: the one command lane ("…") and the versions chevron's lane.</summary>
    public readonly record struct TrailingColumns(bool Actions, bool Expand);

    /// <summary>The lanes a table draws, as pure geometry — the relief ladder's whole input beside the gap and inset. <paramref name="IndexHidden"/>:
    /// the set has no "#" lane (<see cref="ColumnSet.IndexHidden"/>).</summary>
    public readonly record struct Lanes(
        bool Heart, bool Thumb, bool Artist, bool Album, bool By, bool Date, bool Plays, bool Tempo,
        bool Actions, bool Expand, bool IndexHidden = false);

    // ══ 2. THE TABLE RULES: skins, ladders, the sort cycle, the relief ladder ════════════════════════════════════════

    /// <summary>Column and sort rules shared by the table renderer, the row and the tests.</summary>
    public static class TableRules
    {
        /// <summary>Classic's Artist lane survives one tier longer than Album and folds below 440 DIP (tier 4).</summary>
        public const int ClassicArtistFoldTier = 4;
        public const float ClassicHeaderHeight = 32f;
        /// <summary>Relief steps; step 0 is "none", each later step drops exactly one more lane (<see cref="Relieve"/>).</summary>
        public const int MaxRelief = 8;
        /// <summary>How much width a yielded lane must re-earn — the tier ladder's band and asymmetry: yield at once,
        /// re-admit with margin.</summary>
        public const float ReliefHysteresisDip = Detail.Breakpoints.TierHysteresisDip;

        public static IdentityColumns IdentityColumns(
            bool classic, bool showArtThumb, bool artworkHidden, bool showTrackArtist, int tier)
        {
            bool artist = classic && showTrackArtist && tier < ClassicArtistFoldTier;
            return new IdentityColumns(
                Thumb: !classic && showArtThumb && !artworkHidden && tier < 5,
                Artist: artist,
                ArtistInTitle: showTrackArtist && !artist);
        }

        public static float HeaderHeightFor(bool classic) => classic ? ClassicHeaderHeight : 36f;

        /// <summary>The column header's height for a set: none in the Compact row form (only its hairline stays, board C-TrackList compact).</summary>
        public static float HeaderHeightFor(in ColumnSet set) => set.Compact ? 0f : HeaderHeightFor(set.Classic);

        /// <summary>The rows the shimmer holds for before the list is allowed to show: the first page. A Partial edge
        /// whose first page (two rows) swapped the shimmer for a near-empty list that then filled row by row is the
        /// defect this bounds.</summary>
        public const int FirstPageRows = 12;

        /// <summary>Whether the table region shimmers instead of showing rows. Unknown ⇒ shimmer (nobody answered; never
        /// "empty"). Partial ⇒ shimmer until the first page is in — <see cref="FirstPageRows"/> rows, or every row of a
        /// list shorter than that (<paramref name="total"/> is clamped to ≥ <paramref name="count"/>, so an undeclared
        /// total cannot strand a short list). Complete / Failed ⇒ never: a complete list renders (even empty) and a failure
        /// becomes the Retry vacancy. Bounded, not a hang: the page re-asks the next page while Partial, so the count only
        /// grows toward the threshold or the edge turns Complete.</summary>
        public static bool RowsPending(EdgeState state, int count, int total) =>
            state == EdgeState.Unknown
            || (state == EdgeState.Partial && count < Math.Min(Math.Max(total, count), FirstPageRows));

        /// <summary>The whole reveal gate: the edge half above, AND the hot rows have settled. A tracklist edge answers
        /// with row ids first and the rows' own fields land in a later fetch, so a Complete edge whose first rows know
        /// nothing yet still shimmers — the real grid must never mount over rows with no data (the 2026-09-17 recording:
        /// zebra plates, blank titles and `—` durations for a beat). A Failed edge never waits on rows it does not have.
        /// <paramref name="hotSettled"/> is <see cref="RowUnsettled"/> folded over the first <see cref="HotRows"/>
        /// rows.</summary>
        public static bool RowsPending(EdgeState state, int count, int total, bool hotSettled) =>
            RowsPending(state, count, total) || (!hotSettled && state != EdgeState.Failed);

        /// <summary>The rows the reveal waits for: the first page, or every row of a shorter list. Source order — the
        /// row fetch goes out in that order and lands as one answer, so these are the rows the first frame paints.</summary>
        public static int HotRows(int count) => Math.Clamp(count, 0, FirstPageRows);

        /// <summary>Is a hot row still LOADING? Settled once it can paint its face (<c>Track.FaceReady</c>), or once an
        /// answer has been given and nothing is out for it — the disk saying "not here", a batch that did not name it, a
        /// terminal failure after the disk probe. A VIRGIN row (nobody has asked or answered, <paramref name="answered"/>
        /// false, nothing in flight) is still loading: the edge landed in this flush and the page's demand effect has not
        /// run yet, so the gate must not open on the frame between the two.</summary>
        public static bool RowUnsettled(bool knowsFace, bool inFlight, bool answered) =>
            !knowsFace && (inFlight || !answered);

        /// <summary>Does a mounted row paint as REAL? A valid row whose face is ready (<c>Track.FaceReady</c>); anything less
        /// keeps the placeholder of the same extent (the rows past the hot band that a later batch fills, a row scrolled to
        /// before its page arrived). The one rule the row component reads.</summary>
        public static bool RowHasData(bool isValid, bool knowsFace) => isValid && knowsFace;

        /// <summary>Does a row know what it PAINTS? Its face; and, where the structure reveals rows together
        /// (<paramref name="withCredits"/>: <c>ListPolicy.RowsRevealTogether</c>), its credit line too while an answer for it is
        /// still out. A disk-restored row whose credits the disk could not name knows its face but withholds
        /// <see cref="TrackFields.Artists"/> until its re-ask lands (<c>Store.VerifyRefs</c>): revealed on the face alone it
        /// painted its title, then its artists a moment later (the owner's recording). Nothing in flight (offline, a batch that did not name it) reveals at once, and a
        /// row the list has <paramref name="drawn"/> that way stays when the rest is asked again (the connection is back): it
        /// fills in place.</summary>
        public static bool RowPaints(bool knowsFace, bool knowsCredits, bool inFlight, bool withCredits, bool drawn = false) =>
            drawn || (knowsFace && (!withCredits || knowsCredits || !inFlight));

        /// <summary>Is nothing more coming for what a row paints (<paramref name="paint"/>: the state of its face and credits)?
        /// They are there, or the last ask for them ended without them (offline, an answer that did not name the row). A row
        /// nobody has asked yet is not final: its page asks right after the first paint, and it waits for that answer.</summary>
        public static bool RowFinal(GroupState paint) => paint == GroupState.Known || PageReadiness.Stopped(paint);

        /// <summary>Both row styles keep ONE trailing command lane (the hover "…") and the versions chevron's lane (the
        /// drawer restates what relief took away — a row affordance, not a skin flourish), under the same width gate.
        /// A video is never a lane (tuned Classic L3): it is the film glyph after the title, so the trailing lanes do not
        /// depend on what the rows carry and a release with a video lays its duration column out on the same DIP as one
        /// without.</summary>
        public static TrailingColumns TrailingColumns(bool showVersions, int tier)
        {
            bool hasTrailingRoom = tier < 6;
            return new TrailingColumns(hasTrailingRoom, showVersions && hasTrailingRoom);
        }

        /// <summary>Does a row SHOW the versions chevron (tuned Classic L1)? Only a track that has another rendition to
        /// open: its music video (the catalogue's kind-99 flag or a user override, or the counterpart it already resolved)
        /// or a known alternate in <c>Edges.TrackVersions</c>. Every other row keeps the lane empty — a chevron on every
        /// row read as navigation — and reaches its drawer through the menu's "Track details"
        /// (<see cref="ShowVersionsMenuItem"/>).</summary>
        public static bool HasVersionsOf(bool isTrack, bool hasVideo, bool hasCounterpart, int alternates) =>
            isTrack && (hasVideo || hasCounterpart || alternates > 0);

        /// <summary>"Track details" in the menu is a FALLBACK for a row with no visible chevron (no chevron lane, or a
        /// row with no versions to show in it), in either skin — never a second control beside a visible one.</summary>
        public static bool ShowVersionsMenuItem(bool showVersions, bool chevronShown, bool singleTrack) =>
            showVersions && singleTrack && !chevronShown;

        /// <summary>Does the list bar's Sort button wear the accent (tuned Classic D6)? Only while the sort differs from the PAGE'S
        /// default (an album's or playlist's own order, Liked's Date added newest first), the direction included.</summary>
        public static bool SortDiffersFromDefault(SortSpec current, SortSpec pageDefault) => !current.Equals(pageDefault);

        /// <summary>A Title header owns Artist only while Artist is folded into its subline.</summary>
        public static bool HeaderActive(SortColumn header, SortColumn active, bool artistColumn) =>
            header == active || (!artistColumn && header == SortColumn.Title && active == SortColumn.Artist);

        /// <summary>The header-click cycle. # flips while on Index, else resets; a dedicated Artist lane gets its own
        /// asc → desc → default; without it Title runs Title↑ → Title↓ → Artist↑ → Artist↓ → default.</summary>
        public static SortSpec NextSort(SortSpec cur, SortColumn clicked, bool artistColumn)
        {
            if (clicked == SortColumn.Index)
                return cur.Column == SortColumn.Index ? new SortSpec(SortColumn.Index, !cur.Descending) : SortSpec.Default;

            if (clicked == SortColumn.Title && !artistColumn)
            {
                if (cur.Column == SortColumn.Title)
                    return cur.Descending ? new SortSpec(SortColumn.Artist, false) : new SortSpec(SortColumn.Title, true);
                if (cur.Column == SortColumn.Artist)
                    return cur.Descending ? SortSpec.Default : new SortSpec(SortColumn.Artist, true);
                return new SortSpec(SortColumn.Title, false);
            }

            if (cur.Column == clicked) return cur.Descending ? SortSpec.Default : new SortSpec(clicked, true);
            return new SortSpec(clicked, false);
        }

        // ── the identity-first RELIEF LADDER ──────────────────────────────────────────────────────────────────────────
        // The tier keys on the pane's TOTAL width and cannot see what the identity lanes have LEFT, so every DIP of
        // pressure landed on Title/Artist (a 650-DIP Classic Liked table kept Plays + BPM·Key and paid with a 65-DIP
        // Title). Relief measures what the current lane set needs — fixed lanes, gaps, inset and the identity floors — and
        // yields trailing lanes, cheapest fact first, until the floors clear. It composes with the tier (only ever REMOVES
        // a lane the tier admitted), never touches #, Title, duration or the trailing lane, and shares the tier's
        // hysteresis grammar so the two ladders cannot disagree about the safe direction.

        /// <summary>The lanes surviving <paramref name="step"/> steps. YIELD ORDER: Plays (1) → BPM·key (2) → Added by (3)
        /// → Date added (4) → Album (5) → Artist (6) → art thumb (7) → ♥ (8).</summary>
        public static Lanes Relieve(in Lanes l, int step) => step <= 0 ? l : new Lanes(
            Heart: l.Heart && step < 8,
            Thumb: l.Thumb && step < 7,
            Artist: l.Artist && step < 6,
            Album: l.Album && step < 5,
            By: l.By && step < 3,
            Date: l.Date && step < 4,
            Plays: l.Plays && step < 1,
            Tempo: l.Tempo && step < 2,
            Actions: l.Actions, Expand: l.Expand, IndexHidden: l.IndexHidden);

        /// <summary>The narrowest width at which <paramref name="l"/> still clears the identity floors: fixed lanes at
        /// their <see cref="Lane"/> widths, identity lanes at their FLOORS, one gap between each pair and the grid's own
        /// padding on both sides. Title and duration are unconditional, so the seed carries both; the "#" lane unless the set drops it.</summary>
        public static float MinWidthFor(in Lanes l, float colGap, float padX)
        {
            float w = Lane.TitleFloor + Lane.Duration;
            int cols = 2;
            if (!l.IndexHidden) { w += Lane.Num; cols++; }
            if (l.Heart) { w += Lane.Heart; cols++; }
            if (l.Thumb) { w += Lane.Thumb; cols++; }
            if (l.Artist) { w += Lane.ArtistFloor; cols++; }
            if (l.Album) { w += Lane.AlbumFloor; cols++; }
            if (l.By) { w += Lane.By; cols++; }
            if (l.Date) { w += Lane.Date; cols++; }
            if (l.Plays) { w += Lane.Plays; cols++; }
            if (l.Tempo) { w += Lane.Tempo; cols++; }
            if (l.Actions) { w += Lane.Actions; cols++; }
            if (l.Expand) { w += Lane.Expand; cols++; }
            return w + (cols - 1) * colGap + padX * 2f;
        }

        /// <summary>The FEWEST steps that fit <paramref name="available"/>: 0 when the floors already clear (a wide table is
        /// untouched by construction), <see cref="MaxRelief"/> when nothing can. A width of 0 is "not measured yet".</summary>
        public static int NominalReliefFor(in Lanes l, float available, float colGap, float padX)
        {
            if (available <= 0f) return 0;
            for (int step = 0; step < MaxRelief; step++)
                if (MinWidthFor(Relieve(in l, step), colGap, padX) <= available) return step;
            return MaxRelief;
        }

        /// <summary>The nominal step with hysteresis: yield the moment a floor is breached, re-admit only once the width
        /// clears the threshold by <see cref="ReliefHysteresisDip"/>. <paramref name="initialized"/> false ⇒ nothing was
        /// measured yet, so take the nominal outright (the tier ladder's first-measure rule).</summary>
        public static int ReliefFor(in Lanes l, float available, float colGap, float padX, int prev, bool initialized = true)
        {
            if (available <= 0f) return prev;
            int nominal = NominalReliefFor(in l, available, colGap, padX);
            if (!initialized || nominal >= prev) return nominal;
            int eased = NominalReliefFor(in l, available - ReliefHysteresisDip, colGap, padX);
            return eased < prev ? eased : prev;
        }

        /// <summary>The set's lanes as the ladder sees them; Tempo goes through <see cref="RowMetrics.ShowTempo"/> so the
        /// metric measures the lane the grid will actually build (DetailTracks.cs:626).</summary>
        public static Lanes LanesOf(in ColumnSet s) => new(
            Heart: s.Heart || RowMetrics.ShowHeartTrailing(in s), Thumb: s.Thumb, Artist: s.Artist, Album: s.Album, By: s.By, Date: s.Date,
            Plays: s.Plays, Tempo: RowMetrics.ShowTempo(in s), Actions: s.Actions, Expand: s.Expand, IndexHidden: s.IndexHidden);

        /// <summary>The set with <paramref name="step"/> lanes yielded, applied in ONE place so header, rows, shimmer and
        /// tracks agree. Tempo is cleared only where the lane was actually up: the flag also means "this surface wants
        /// BPM·Key", and clearing it where the tier had already hidden the lane would fork the ColumnSet cache for no
        /// visible difference (DetailTracks.cs:650).</summary>
        public static ColumnSet ApplyRelief(in ColumnSet s, int step)
        {
            if (step <= 0) return s;
            var r = Relieve(LanesOf(in s), step);
            return s with
            {
                // The heart lane yields as one, leading or trailing (a quiet list's, D16).
                Heart = s.Heart && r.Heart, HeartTrailing = s.HeartTrailing && r.Heart, Thumb = r.Thumb, Artist = r.Artist, Album = r.Album, By = r.By, Date = r.Date,
                Plays = r.Plays, Tempo = s.Tempo && (r.Tempo || !RowMetrics.ShowTempo(in s)),
            };
        }
    }

    // ══ 3. ROW METRICS — the alignment invariant ═════════════════════════════════════════════════════════════════════

    /// <summary>The grid constants the header AND the rows read, keyed by the set's tier, so a heading sits over its values
    /// at every width by construction. A row's left inset is <c>PadXFor(tier) − RowInset</c> inside a <c>RowInset</c> skin
    /// margin, which sums to the header's padding; Classic and plain rows carry no margin and pay the full padding.</summary>
    public static class RowMetrics
    {
        /// <summary>Density Default.</summary>
        public const float RowHeight = 48f;
        public const float HeaderHeight = 36f;
        /// <summary>What a row grows by while it states its list's note under the subline (<see cref="ColumnSet.Notes"/>): the note's room, tall
        /// enough for the tallest note a structure draws (WinUI's small card: a 16 line in 3 + 3 of padding), a one-line note standing at its top.</summary>
        public const float NoteLine = 22f;
        public static float ColGap => Spacing.M;
        public static float PadX => Spacing.L;
        /// <summary>The rounded row-highlight inset (rows pad PadX − RowInset so columns stay header-aligned).</summary>
        public static float RowInset => Spacing.S;
        /// <summary>36 sat between two ladder rungs and broke DOWNWARD: the Compact row is 40 tall.</summary>
        public const float ThumbSize = Design.Size.Thumb32;
        public const float HeartCol = Lane.Heart;
        /// <summary>Where the drawer's connector rail sits inside its own left padding (TrackVersionsPanel.RailX): the
        /// caller subtracts it so the RAIL, not the gutter's edge, lands on the art centre.</summary>
        public const float RailOffset = 7f;

        /// <summary>The track rows' geometry at the active style's density (M3): the row heights of both skins, their art edges and the episode row's height (two title
        /// lines + a clamped two-line description + the meta line need more than a track row's single line, so its ladder sits a band above the track rows'). A
        /// TRACKED read of the style's metrics (`ThemeHost.Metrics`, which a window-tier change does not move): a density change re-runs whoever read it. The style publishes the ladders (`StyleMetrics.TrackRows`); before a
        /// composition publishes any it is <see cref="TrackRowMetrics.Standard"/>, the shell as it shipped.</summary>
        public static TrackRowMetrics Rows()
        {
            var rows = ThemeHost.Metrics.Value.TrackRows;
            return rows.IsUnset ? TrackRowMetrics.Standard : rows;
        }

        /// <summary>Full at wide tiers, tighter as the pane narrows; tier 0 is the unchanged constants. Never under the style's
        /// <see cref="StyleMetrics.RowPadXFloor"/> (Zune's 16: its Compact rows keep the board's gutter; audit B8). A tracked read of the
        /// style's metrics, like <see cref="Rows"/>.</summary>
        public static float PadXFor(int tier) => MathF.Max(tier <= 3 ? PadX : tier <= 5 ? Spacing.M : Spacing.S, ThemeHost.Metrics.Value.RowPadXFloor);
        public static float ColGapFor(int tier) => tier <= 4 ? ColGap : Spacing.S;

        /// <summary>BPM·Key shows only when asked AND tier ≤ 3 — read by the row AND the tracks, so they never disagree.</summary>
        public static bool ShowTempo(in ColumnSet set) => set.Tempo && set.Tier <= 3;

        /// <summary>The TRAILING ♥ lane, gated the one way the width track, the cell count and the cell all read — a
        /// mismatch between any two of them shifts every later column. <see cref="ColumnSet.Heart"/> and
        /// <see cref="ColumnSet.HeartTrailing"/> are mutually exclusive, and a set that asks for both NORMALIZES to the
        /// leading heart rather than throwing: the flags come from static per-surface sets, so the failure a throw would
        /// buy is a crash on a surface nobody exercised, while the normalization is one lane in one place.</summary>
        public static bool ShowHeartTrailing(in ColumnSet set) => set.HeartTrailing && !set.Heart;

        /// <summary>Does the set lay out a duration LANE? Every set but a Modern one in the Compact row form, whose subline states the duration
        /// ("artist · 3:20", board C-TrackList compact). The width track, the cell count, the cell and the header all read this one gate.</summary>
        public static bool ShowDuration(in ColumnSet set) => set.DurationKept || !(set.Compact && !set.Classic);

        /// <summary>The x of the row's ARTWORK CENTRE from the skin's left edge — the leading lanes (# · ♥) and their gaps
        /// plus half the art. DERIVED from the lane table, not a constant: the leading cluster is # alone, # + ♥, or
        /// # + ♥ + art depending on the tier, and the old hard-coded 52 landed mid-♥ at every wide tier. The drawer's rail
        /// descends from here ("these belong to that record"). Modern subtracts <see cref="RowInset"/> (its skin margin).</summary>
        public static float ArtCentreIndent(in ColumnSet set, float art)
        {
            float gap = ColGapFor(set.Tier);
            float x = PadXFor(set.Tier) - (set.Classic ? 0f : RowInset);   // the grid's own left pad
            bool lead = false;                                              // a lane laid out before the art (its gap follows it)
            if (!set.IndexHidden) { x += Lane.Num; lead = true; }
            if (set.Heart) { x += (lead ? gap : 0f) + HeartCol; lead = true; }
            float before = lead ? gap : 0f;
            return set.Thumb ? x + before + art / 2f : x + before;
        }

        /// <summary>The drawer's indent: the art centre less the rail's own offset, never negative (DetailTracks.cs:3347).</summary>
        public static float DrawerIndent(in ColumnSet set, float art) => MathF.Max(0f, ArtCentreIndent(in set, art) - RailOffset);
    }

    // ══ 4. THE SHARED FORMATS — one spelling per fact for the lane, the drawer and the facts strip ══════════════════

    public static class Format
    {
        /// <summary>Unknown is an em dash, never a zero: "0" and "0:00" read as facts.</summary>
        public const string Dash = "—";

        // The two closed rings as EXACT tables (ch 04 DATA GAPS). They agree with `Spotify.Decode.KeyCode` (1 = C … 12 = B,
        // sharps spelled '#', flats folded onto them) and `Spotify.Decode.CamelotCode` ("1A" → 1, "1B" → 2 … "12B" → 24);
        // both are ONE-BASED so the column's zero stays "unknown". TrackFormatTests round-trips every value.
        static readonly string[] s_keys = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        static readonly string[] s_camelot =
        [
            "1A", "1B", "2A", "2B", "3A", "3B", "4A", "4B", "5A", "5B", "6A", "6B",
            "7A", "7B", "8A", "8B", "9A", "9B", "10A", "10B", "11A", "11B", "12A", "12B",
        ];

        /// <summary>The tonic for a <c>TrackTable.Key</c> byte; null for 0 (unknown) or anything off the ring.</summary>
        public static string? KeyLabel(byte key) => key is >= 1 and <= 12 ? s_keys[key - 1] : null;

        /// <summary>The wheel slot for a <c>TrackTable.Camelot</c> byte; null for 0 (unknown) or anything off the wheel.</summary>
        public static string? CamelotLabel(byte camelot) => camelot is >= 1 and <= 24 ? s_camelot[camelot - 1] : null;

        // ── the row's three hot formats go through caches (fluentgpu rule 13: never format a number/duration/date per
        // recycle). ONE cache per call site, static — a per-row cache would defeat the point. The engine's
        // `FormatCache<TKey>` clears itself at `Capacity` (4,096) entries, so the key domain (every play count and every
        // date-added stamp a user scrolls past) stays bounded. Plays and Date-added read the CURRENT culture and the
        // localization table, so both caches are dropped when either flips — a test's invariant-culture scope must not be
        // handed a "1,85B" formatted under nl-NL a moment earlier, and a language change must not keep "Today" in English.
        static FormatCache<long> s_plays = FormatCache.Create<long>();
        static FormatCache<(int Added, int NowDay)> s_dateAdded = FormatCache.Create<(int Added, int NowDay)>();
        static FormatCache<(int At, int NowYear)> s_releaseDate = FormatCache.Create<(int At, int NowYear)>();
        static CultureInfo? s_cachesCulture;
        static int s_cachesEpoch;
        static readonly Func<long, string> s_playsFormat = FormatPlays;
        static readonly Func<(int Added, int NowDay), string> s_dateAddedFormat = FormatDateAdded;
        static readonly Func<(int At, int NowYear), string> s_releaseDateFormat = FormatReleaseDate;
        // `now` arrives as live unix seconds and changes once a second while thirteen rows share it inside one frame;
        // one memo of its local calendar day spares twelve of the thirteen zone conversions.
        static long s_nowMemoSeconds = long.MinValue;
        static int s_nowMemoDay;

        /// <summary>Live entries in the plays cache — informational (tests pin the bound), never read on the hot path.</summary>
        public static int PlaysCacheCount => s_plays.Count;
        /// <summary>Live entries in the date-added cache — informational (tests pin the bound).</summary>
        public static int DateAddedCacheCount => s_dateAdded.Count;
        /// <summary>Live entries in the release-date cache — informational (tests pin the bound).</summary>
        public static int ReleaseDateCacheCount => s_releaseDate.Count;

        /// <summary>Drops the culture-bound caches when the culture or the localization epoch moved since the last format.
        /// Reads <c>CultureEpoch.Value</c> — a SUBSCRIBING read, exactly what <c>Loc.Get</c> did on the uncached path — so
        /// a row printing "Today" still re-renders on a language flip although the hit no longer reaches <c>Loc.Get</c>.</summary>
        static void FreshenCultureCaches()
        {
            var culture = CultureInfo.CurrentCulture;
            int epoch = Localization.CultureEpoch.Value;
            if (ReferenceEquals(culture, s_cachesCulture) && epoch == s_cachesEpoch) return;
            s_cachesCulture = culture;
            s_cachesEpoch = epoch;
            s_plays = FormatCache.Create<long>();
            s_dateAdded = FormatCache.Create<(int Added, int NowDay)>();
            s_releaseDate = FormatCache.Create<(int At, int NowYear)>();
            s_nowMemoSeconds = long.MinValue;
        }

        /// <summary>THE compact stream count: "1.85B" / "11.8M" / "654.8K" / N0. The artist chart uses it always (the exact
        /// count goes in a tooltip). Current culture, as 0.2.9. Cached per count: the same count returns the same string
        /// instance until the culture moves.</summary>
        public static string PlaysLabel(long n)
        {
            FreshenCultureCaches();
            return s_plays.Get(n, s_playsFormat);
        }

        static string FormatPlays(long n) =>
            n >= 1_000_000_000 ? $"{n / 1_000_000_000f:0.##}B"
            : n >= 1_000_000 ? $"{n / 1_000_000f:0.#}M"
            : n >= 1_000 ? $"{n / 1_000f:0.#}K"
            : n.ToString("N0", CultureInfo.CurrentCulture);

        /// <summary>The CLOCK: "m:ss", or "h:mm:ss" past an hour. 0 ms spells "0:00" — a cell must use
        /// <see cref="DurationCell"/>. The engine's whole-second cache (<c>FormatCache.HhMmSs</c>): the same length
        /// returns the same string instance; a negative length clamps to "0:00" (every caller guards <c>ms &gt; 0</c>).</summary>
        public static string TrackTime(long ms) => FormatCache.DurationHhMmSs(ms);

        /// <summary>The duration CELL: 0 ms is "not known yet", never a zero-second track.</summary>
        public static string DurationCell(long ms) => ms > 0 ? TrackTime(ms) : Dash;

        /// <summary>"101" for a whole BPM, "101.5" when the fraction means something; invariant, because a comma decimal
        /// beside the key label reads as a list.</summary>
        public static string Bpm(double bpm)
        {
            double rounded = Math.Round(bpm, 1, MidpointRounding.AwayFromZero);
            return Math.Abs(rounded - Math.Round(rounded)) < 0.05
                ? ((int)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture)
                : rounded.ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>The Tempo lane's figure off the ×10 column. EMPTY (not "0", not a dash) until kind 222 lands, because a
        /// placeholder would flicker to a value a moment later (ch 01 §7).</summary>
        public static string TempoLabel(ushort tempoX10) => tempoX10 == 0 ? "" : Bpm(tempoX10 / 10d);

        /// <summary>"2 hr 59 min" / "47 min" (never "0 min").</summary>
        public static string TotalTime(long ms)
        {
            var t = TimeSpan.FromMilliseconds(ms);
            int h = (int)t.TotalHours, m = t.Minutes;
            return h >= 1 ? Strings.Detail.DurationHrMin(h, m) : Strings.Detail.DurationMin(Math.Max(1, m));
        }

        /// <summary>A not-yet-out row's release date in the duration lane: "4 Sep", or "4 Sep 2027" across a year (a bare
        /// day a year out reads as imminent). Local zone, current culture.</summary>
        public static string ShortDate(int unixSeconds, long nowUnixSeconds)
        {
            var local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
            return local.Year == LocalYear(nowUnixSeconds)
                ? local.ToString("d MMM", CultureInfo.CurrentCulture)
                : local.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        }

        /// <summary><see cref="ShortDate"/> cached on (stamp, now's local year) — the label is a pure function of those two.
        /// The bound duration lane's not-yet-out arm reads it on every rebind, so a hit must not format.</summary>
        public static string ReleaseDateLabel(int unixSeconds, long nowUnixSeconds)
        {
            FreshenCultureCaches();
            return s_releaseDate.Get((unixSeconds, LocalYear(nowUnixSeconds)), s_releaseDateFormat);
        }

        static string FormatReleaseDate((int At, int NowYear) key)
        {
            var local = DateTimeOffset.FromUnixTimeSeconds(key.At).ToLocalTime();
            return local.Year == key.NowYear
                ? local.ToString("d MMM", CultureInfo.CurrentCulture)
                : local.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        }

        /// <summary>The Date-added lane: "" for no stamp; relative for the last week (Today / Yesterday / N days ago), else
        /// absolute — same calendar year drops the year so the 88-DIP lane stays readable. Days count LOCAL calendar dates.
        /// Cached on (stamp, now's local day): the label is a pure function of those two, so the same stamp on the same
        /// day returns the same string instance however many times the clock ticks inside it.</summary>
        public static string DateAddedLabel(int unixSeconds, long nowUnixSeconds)
        {
            if (unixSeconds == 0) return "";
            FreshenCultureCaches();
            if (nowUnixSeconds != s_nowMemoSeconds)
            {
                s_nowMemoDay = LocalDay(nowUnixSeconds);
                s_nowMemoSeconds = nowUnixSeconds;
            }
            return s_dateAdded.Get((unixSeconds, s_nowMemoDay), s_dateAddedFormat);
        }

        static string FormatDateAdded((int Added, int NowDay) key)
        {
            var d = DateTimeOffset.FromUnixTimeSeconds(key.Added).ToLocalTime();
            var now = DateTime.SpecifyKind(new DateTime(key.NowDay * TimeSpan.TicksPerDay), DateTimeKind.Local);
            int days = (int)(now - d.Date).TotalDays;
            if (days <= 0) return Loc.Get(Strings.Detail.Today);
            if (days == 1) return Loc.Get(Strings.Detail.Yesterday);
            if (days < 7) return Strings.Detail.DaysAgo(days);
            return d.Year == now.Year
                ? d.ToString("MMM d", CultureInfo.CurrentCulture)
                : d.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
        }

        /// <summary>The LOCAL calendar day of a unix instant as a day number (ticks / day) — the date-added cache key.</summary>
        static int LocalDay(long unixSeconds)
            => (int)(DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().Date.Ticks / TimeSpan.TicksPerDay);

        /// <summary>The chart header's "last updated": always absolute (WHEN the chart rolled over, not how long ago).</summary>
        public static string ChartUpdatedDateLabel(long unixMs, long nowUnixSeconds)
        {
            if (unixMs <= 0) return "";
            var d = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
            return d.Year == LocalYear(nowUnixSeconds)
                ? d.ToString("MMM d", CultureInfo.CurrentCulture)
                : d.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
        }

        static int LocalYear(long unixSeconds) => DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().Year;
    }

    /// <summary>The row's credit-line discriminator: ONE 64-bit stamp over exactly what the row prints per billed artist —
    /// the slot, the interned name id (an interned id never changes its text, so a new id IS a new name) and whether the
    /// uri is known (the span's link-ness). The table row's presentation gate compares this instead of summing every
    /// credited artist's <c>Version</c>, which flipped on ANY field landing for ANY artist (a monthly-listener count, a
    /// header image) and re-rendered thirteen rows per publish. Order-sensitive (FNV-1a over the words with a shift-xor
    /// after each), so a re-billed order or a moved name reads as a change.</summary>
    public static class CreditStamp
    {
        /// <summary>The empty credit line — FNV-1a's 64-bit offset basis, so an unbilled row never equals any billed one.</summary>
        public const ulong Seed = 0xcbf29ce484222325UL;
        const ulong Prime = 0x100000001b3UL;

        /// <summary>Folds one billed artist into <paramref name="stamp"/>.</summary>
        public static ulong Add(ulong stamp, int slot, int nameId, bool link)
        {
            stamp = Mix(stamp, (uint)slot);
            stamp = Mix(stamp, (uint)nameId);
            return Mix(stamp, link ? 1u : 0u);
        }

        static ulong Mix(ulong h, uint word)
        {
            h = (h ^ word) * Prime;
            return h ^ (h >> 29);
        }
    }

    // ══ 5. NOT YET OUT — the one "is this row out yet?" predicate ═══════════════════════════════════════════════════

    /// <summary>Announced but not out: somebody RULED it unavailable and its release instant has not passed. The greyed
    /// row, the play gate, <c>PlayableOnly</c> and the facts strip all read this one rule. An UNRULED row is never
    /// not-yet-out (0.2.9's null ≠ Unavailable), and a passed <paramref name="availableAt"/> heals a stale verdict without
    /// a refetch (the release drop). <paramref name="availableAt"/> 0 = no instant.</summary>
    public static bool NotYetOutOf(bool availabilityKnown, bool unavailable, int availableAt, long nowUnixSeconds)
        => availabilityKnown && unavailable && !(availableAt != 0 && availableAt <= nowUnixSeconds);

    /// <inheritdoc cref="NotYetOutOf"/>
    /// <remarks>A row carrying a WITHHELD reason (<see cref="TrackFlags.WithheldMask"/>) is never not-yet-out: it is
    /// <see cref="Unplayable()"/>, and the two predicates never both answer true.</remarks>
    public bool NotYetOut(long nowUnixSeconds)
        => (FlagBits & (uint)TrackFlags.WithheldMask) == 0
           && NotYetOutOf(Knows(TrackFields.Availability), (FlagBits & (uint)TrackFlags.Unavailable) != 0, AvailableAt,
                          nowUnixSeconds);

    /// <summary>Ruled unavailable for good: the catalog said this row does not play for this account and market, and no
    /// date will heal it — either a terminal per-entity envelope verdict with NO release instant (withdrawn, gone), or a
    /// verdict that NAMES its reason (<paramref name="withheld"/>: region-locked, Premium only, restricted), which keeps its
    /// release date for the facts strip. The greyed row, the play gate and <c>PlayableOnly</c> treat it exactly like
    /// <see cref="NotYetOutOf"/>; the row states its reason (<see cref="UnplayableReason"/>) where a pending row states
    /// WHEN. An UNRULED row is never unplayable (a stray flag is not a verdict), and a ruled row with an instant and no
    /// reason is not-yet-out or out — never this.</summary>
    public static bool Unplayable(bool availabilityKnown, bool unavailable, int availableAt, bool withheld = false)
        => availabilityKnown && unavailable && (availableAt == 0 || withheld);

    /// <inheritdoc cref="Unplayable(bool,bool,int,bool)"/>
    public bool Unplayable()
        => Unplayable(Knows(TrackFields.Availability), (FlagBits & (uint)TrackFlags.Unavailable) != 0, AvailableAt,
                      (FlagBits & (uint)TrackFlags.WithheldMask) != 0);

    /// <summary>Why an <see cref="Unplayable()"/> row does not play: <see cref="UnavailableWhy.Region"/> ("Not available in
    /// your country"), <see cref="UnavailableWhy.Premium"/> ("Premium only"), else <see cref="UnavailableWhy.Gone"/> (the
    /// catalog gave no reason it could state). <see cref="UnavailableWhy.None"/> for a row that plays or is only pending.</summary>
    public UnavailableWhy UnplayableReason()
        => !Unplayable() ? UnavailableWhy.None : WithheldReasonOf(FlagBits);

    /// <summary>The reason bits of a ruled-unavailable row's flags, as one value (the region gate first: it is the one the
    /// official client names). PURE.</summary>
    public static UnavailableWhy WithheldReasonOf(uint flags)
        => (flags & (uint)TrackFlags.RegionLocked) != 0 ? UnavailableWhy.Region
         : (flags & (uint)TrackFlags.PremiumOnly) != 0 ? UnavailableWhy.Premium
         : UnavailableWhy.Gone;

    /// <summary>Why a ruled row will not play (<see cref="UnplayableReason"/>).</summary>
    public enum UnavailableWhy : byte { None = 0, Gone, Region, Premium }

    /// <summary>A reason's SHORT form, the lead of a withheld row's credit line: "Not available in your country", "Premium
    /// only", "Unavailable". Loc keys, resolved by the caller.</summary>
    public static string WithheldShortKey(UnavailableWhy why) => why switch
    {
        UnavailableWhy.Region => Strings.Detail.TrackFacts.Region,
        UnavailableWhy.Premium => Strings.Detail.TrackFacts.Premium,
        _ => Strings.Detail.TrackFacts.UnavailableShort,
    };

    /// <summary>A reason's LONG form, the time lane's tooltip and the play attempt's toast: "This song isn’t available in your
    /// country", "This song needs Spotify Premium", "This song isn’t available to play". Loc keys.</summary>
    public static string WithheldLongKey(UnavailableWhy why) => why switch
    {
        UnavailableWhy.Region => Strings.Detail.TrackFacts.RegionReason,
        UnavailableWhy.Premium => Strings.Detail.TrackFacts.PremiumReason,
        _ => Strings.Detail.TrackFacts.UnavailableReason,
    };

    /// <summary>The flag bit that states a <see cref="Spotify.Audio.Withheld"/> verdict (0 for none). PURE.</summary>
    public static TrackFlags WithheldFlag(Spotify.Audio.Withheld why) => why switch
    {
        Spotify.Audio.Withheld.Region => TrackFlags.RegionLocked,
        Spotify.Audio.Withheld.Premium => TrackFlags.PremiumOnly,
        Spotify.Audio.Withheld.Gone => TrackFlags.Withdrawn,
        _ => TrackFlags.None,
    };

    /// <summary>A playlist's <c>spotify:local:</c> item (<c>Track.LocalUri.cs</c>): its face is its uri's, and Wavee has no file to play it from. A local
    /// item's id is always TEXT-form, so the form is tested first: a gid's <see cref="EntityId.Text"/> builds a new string, and the duration lane and the
    /// artist runs ask this per row (Entities.cs: never per row per frame).</summary>
    public bool IsLocalItem => IsValid && Uri.Id.Form == EntityForm.Text && LocalTrackUri.Is(Uri.Text);

    /// <summary>The artist a local item's uri names, or a local file's artist tag (<see cref="Playlist.LocalNamesOf"/>), or "" for any
    /// other row.</summary>
    public string LocalArtist => IsLocalItem ? LocalTrackUri.NamesOf(Uri.Text).Artist : IsLocal ? Playlist.LocalNamesOf(Uri.Text).Artist : "";

    /// <summary>A local row (a <c>wavee:local:file:</c> track, or a playlist's <c>spotify:local:</c> item, matched or not): its credit is a
    /// name, never an artist row.</summary>
    public bool IsLocalRow => IsLocal || IsLocalItem;

    /// <summary>THE credit a local row SHOWS: its tagged or uri-named artist, or "Unknown artist" when it names none; "" for any other row.
    /// For a file in the music folders the name comes from its face (<c>LocalLibrary.Restate</c>), which applies <see cref="LocalNames.Display"/>
    /// first: an untagged "Artist - Title" file shows "Title" by "Artist" (the split changes the title too, so it is made where the face is,
    /// title and artist together), and an accepted "Your files and Spotify" match shows Spotify's names. Only what is still unnamed after that
    /// falls back here.
    /// Display only: the stored artist stays empty, because a <c>spotify:local:</c> uri, its match (<c>LocalMatch</c>) and the Connect and
    /// telemetry bodies (<c>Spotify.Egress</c>) need the real, empty name; they read <see cref="LocalArtist"/> or the names map, never this.
    /// Not a link (there is no artist page behind it).</summary>
    public string LocalCredit => !IsLocalRow ? "" : LocalArtist is { Length: > 0 } named ? named : Loc.Get(Strings.Track.UnknownArtist);

    /// <summary>How many artists the row draws: its billed artists, or the one credit a local row shows (<see cref="LocalCredit"/>).</summary>
    public int DisplayArtistCount => ArtistSlots.Length is > 0 and var n ? n : IsLocalRow ? 1 : 0;

    /// <summary>The flat credit line a surface that draws one string shows (the queue, the video tab, the announce, menus): the commit-time
    /// <see cref="ArtistLineId"/>, else a local row's <see cref="LocalCredit"/>. Resolves a string: never per row per frame.</summary>
    public string CreditLine => Entities.Strings.Resolve(ArtistLineId) is { Length: > 0 } line ? line : LocalCredit;

    /// <summary>The first credited artist's name, else a local row's <see cref="LocalCredit"/>: the OS media card and the tray show one name.</summary>
    public string FirstCreditName => ArtistSlots is { Length: > 0 } slots ? new Artist(slots[0]).Name : LocalCredit;

    /// <summary>Does this row show the versions chevron (<see cref="TableRules.HasVersionsOf"/>)? Subscribes the versions
    /// relation's own <c>Changed</c>, so a bound read re-resolves when a drawer's fetch lands an alternate; the video
    /// flag and the counterpart are track columns the row's presentation stamp already follows.</summary>
    public bool HasVersions()
    {
        if (!IsValid) return false;
        var versions = Entities.Current.Edges.TrackVersions;
        _ = versions.Changed.Value;
        // "Your files and Spotify": a file whose match was accepted has its Spotify version to show, and that Spotify song its files.
        int linked = IsLocal ? (LocalLink.HasLink(Uri.Text) ? 1 : 0) : LocalLink.FilesFor(Uri.Text).Count;
        return TableRules.HasVersionsOf(Uri.Kind == EntityKind.Track, HasVideo, VideoCounterpart.IsValid,
                                        versions.Targets(Slot).Length + linked);
    }

    /// <summary>"Your files and Spotify": a Spotify song a file in the music folders is linked to (an accepted match), read backwards. Its row
    /// wears the file mark at rest (distinct from the "on this PC" ring, which is Spotify's own audio cached). Tracked: reads
    /// <see cref="LocalLink.Version"/>.</summary>
    public bool HasLinkedFile => IsValid && !IsLocal && LocalLink.FilesFor(Uri.Text).Count > 0;

    // ══ 5b. FOR DISPLAY — the relink redirection ═════════════════════════════════════════════════════════════════════

    /// <summary>The row whose FACTS a surface paints for this one. Spotify RELINKS a market-restricted id to a canonical
    /// track: the asked row may carry only <see cref="Canonical"/> (a persisted column, a partial answer) and no title,
    /// while the canonical row has everything. A row that knows its own title paints itself; one that does not and
    /// points at a valid canonical row paints THAT; one with neither paints itself (thin). Identity — the uri, the
    /// heart, the play target, the availability verdict — stays this row's: only what is READ is redirected. PURE.</summary>
    public Track ForDisplay => Knows(TrackFields.Title) || !Canonical.IsValid ? this : Canonical;

    // ══ 6. THE COMMAND BAR FIT ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary><see cref="Filter"/> is the Filter button being inline at all (a 32-DIP funnel), <see cref="FilterLabel"/>
    /// additionally its word (it always comes with <see cref="Filter"/>). Row size, Select and the column opt-ins are never on
    /// the bar: they live in "…" (tuned Classic D3, decisions D-6 / D-10).</summary>
    [Flags]
    public enum InlineCommand : byte { None = 0, Shuffle = 1, Sort = 2, Filter = 16, FilterLabel = 32 }

    /// <summary>Measured LABELED widths of the commands whose presence the resolver controls. <paramref name="Filter"/> is the
    /// LABELLED Filter button (its badge slot included); its icon-only form is the fixed
    /// <see cref="CommandBarLayout.FilterIconWidth"/>.</summary>
    public readonly record struct CommandWidths(float Play, float Tune, float Shuffle, float Sort,
                                                float Filter = CommandBarLayout.FilterLabelledNominal);

    public readonly record struct CommandBarFit(InlineCommand Inline, bool SearchExpanded, float SearchWidth)
    {
        public bool Has(InlineCommand command) => (Inline & command) != 0;
        public int Richness =>
            (SearchExpanded ? 64 : 0)
            + (Has(InlineCommand.Shuffle) ? 32 : 0)
            + (Has(InlineCommand.Sort) ? 16 : 0)
            + (Has(InlineCommand.Filter) ? 8 : 0)
            + (Has(InlineCommand.FilterLabel) ? 4 : 0);
    }

    /// <summary>The list bar (tuned Classic D3): a LEFT group [Play next │ ⌄] [Shuffle] [Tune] and a RIGHT group [Filter (n)]
    /// [Sort ⌄] [Find] [Insights] [⋯] with a flexible gap between them. The bar PROMOTES, it does not shrink: every inline command
    /// is icon + label, and one that does not fit is evicted into "…". Filter is the one command with a middle rung: Filter + Sort
    /// labelled, then Filter loses its word, then Sort moves into "…", then Filter moves into "…" ("Filter…", the badge returning
    /// to "…"); Shuffle is offered before the ladder, so it is the last to go. Play next, Tune, Find, Insights and "…" always
    /// stay. Never returns a layout wider than its input.</summary>
    public static class CommandBarLayout
    {
        /// <summary>The conservative first-frame LABELLED widths (Play next · Tune · Shuffle · Sort · Filter) the fit resolves against before the
        /// commands are measured; the vertical hero's skeleton resolves the same fit over them (tuned Classic X2).</summary>
        public static readonly CommandWidths Nominal = new(120f, 92f, 96f, 156f, FilterLabelledNominal);

        public const float MoreWidth = 32f;
        /// <summary>At rest the search affordance is ONE 32-DIP button; the field opens only when invoked. The Filter command is its own
        /// button before Sort; "Filter…" in "…" (badged while a filter is on) is where a narrow bar puts it.</summary>
        public const float SearchIconWidth = 32f;
        /// <summary>The context band's search host keeps its funnel beside the query button (query + filter, two adjacent buttons).</summary>
        public const float SearchWithFilterWidth = 66f;
        /// <summary>The Filter button without its word (the funnel; the count badge overlays its corner, so it never changes width).</summary>
        public const float FilterIconWidth = 32f;
        /// <summary>The Insights toggle (the facts sheet's glyph button), on the bar of a facts page only.</summary>
        public const float InsightsWidth = 32f;
        /// <summary>The labelled Filter button's reserved badge slot: the 18-DIP round badge sits at its left edge and a two-digit
        /// count ("12": 14 + 4 + 4 margin) grows rightward into the rest, so no count ever changes the button's width.</summary>
        public const float FilterBadgeSlot = 22f;
        /// <summary>The labelled Filter button's width before it is measured: funnel, "Filter" and the reserved badge slot.</summary>
        public const float FilterLabelledNominal = 100f;
        public const float SearchMinExplicit = 160f;
        public const float SearchPreferred = 240f;
        public const float SearchMax = 280f;
        public const float Gap = 2f;
        /// <summary>The air before Find: the bar's gap plus Find's own 6-DIP lead.</summary>
        public const float SearchGap = 8f;
        /// <summary>The least the flexible gap between the left and the right group may shrink to.</summary>
        public const float GroupGap = 8f;
        /// <summary>The page bar's inline chips (tuned Classic D8): the least width they keep before the view commands are evicted, and the
        /// air between their faded end and the right group (board C-Liked: <c>min-width: 120px; margin-right: 8px</c>).</summary>
        public const float InlineChipsMin = 120f, InlineChipsTrail = 8f;
        public const float PromotionHysteresis = 16f;

        /// <summary>Hysteresis applies in EVERY mode — it used to be skipped while search was open, exactly when evicted
        /// commands re-measure mid-animation and the promoted set oscillated. Narrowing stays immediate.</summary>
        public static CommandBarFit Resolve(float available, in CommandWidths widths, bool vertical, bool hasTune,
                                            bool hasInsights, bool explicitSearch, CommandBarFit? previous = null)
        {
            available = MathF.Max(0f, available);
            var candidate = ResolveCore(available, widths, vertical, hasTune, hasInsights, explicitSearch);
            if (previous is not { } old || candidate.Richness <= old.Richness)
                return candidate;
            return ResolveCore(MathF.Max(0f, available - PromotionHysteresis), widths, vertical, hasTune, hasInsights,
                               explicitSearch);
        }

        static CommandBarFit ResolveCore(float available, in CommandWidths widths, bool vertical, bool hasTune,
                                         bool hasInsights, bool explicitSearch)
        {
            bool expanded = explicitSearch;
            float reservedSearch = expanded ? SearchMinExplicit : SearchIconWidth;

            // The right group's fixed tail: Find, [Insights,] "…".
            float used = SearchGap + reservedSearch + (hasInsights ? Gap + InsightsWidth : 0f) + Gap + MoreWidth;
            // The left group's fixed head: Play next (the two-column arm), Tune; then the least gap between the groups.
            int left = 0;
            if (!vertical) { used += widths.Play; left++; }
            if (hasTune) { used += (left > 0 ? Gap : 0f) + widths.Tune; left++; }
            if (left > 0) used += GroupGap;

            InlineCommand inline = InlineCommand.None;
            if (!vertical && used + Gap + widths.Shuffle <= available)
            {
                used += Gap + widths.Shuffle;
                inline |= InlineCommand.Shuffle;
            }

            // Filter and Sort share one ladder, richest first: the first rung whose extra width fits wins.
            float labelled = Gap + widths.Filter, icon = Gap + FilterIconWidth, sortExtra = Gap + widths.Sort;
            if (used + labelled + sortExtra <= available)
            {
                used += labelled + sortExtra;
                inline |= InlineCommand.Filter | InlineCommand.FilterLabel | InlineCommand.Sort;
            }
            else if (used + icon + sortExtra <= available)
            {
                used += icon + sortExtra;
                inline |= InlineCommand.Filter | InlineCommand.Sort;
            }
            else if (used + icon <= available)
            {
                used += icon;
                inline |= InlineCommand.Filter;
            }

            float searchWidth = reservedSearch;
            if (expanded)
            {
                float spare = MathF.Max(0f, available - used);
                searchWidth = Math.Clamp(reservedSearch + spare, SearchMinExplicit, SearchMax);
            }
            return new CommandBarFit(inline, expanded, searchWidth);
        }
    }

    // ══ 6b. THE DATE GROUPS ══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>A date group's head as a row shows it: the group's name and its count, already worded. Value equality, so a slot's
    /// memo over it notifies only when the head it draws really changes.</summary>
    public sealed record DateGroupHead(string Label, string Count);

    /// <summary>The date groups of a collection sorted by when its songs were added (<see cref="Detail.Config.DateGroups"/>, Liked Songs,
    /// tuned Classic D16; board C-TrackList: "This week · 12 songs", "September · 41 songs"): the last seven days are one group, every
    /// older song falls in its calendar month (local time), and a month of another year carries the year. A row with no date
    /// (0) is its own trailing group, "Earlier". Groups are contiguous runs of the SORTED view, so they hold in either direction.</summary>
    public static class DateGroupRules
    {
        /// <summary>The key of the last seven days.</summary>
        public const int ThisWeek = int.MaxValue;

        /// <summary>The key of a row with no date.</summary>
        public const int Undated = int.MinValue;

        const long WeekSeconds = 7L * 24 * 60 * 60;

        /// <summary>The group a row added at <paramref name="addedUnix"/> belongs to, seen at <paramref name="nowUnix"/> (both unix seconds),
        /// with <paramref name="offset"/> the local time's offset from UTC.</summary>
        public static int KeyOf(long addedUnix, long nowUnix, TimeSpan offset)
        {
            if (addedUnix <= 0) return Undated;
            if (nowUnix - addedUnix < WeekSeconds) return ThisWeek;
            var local = DateTimeOffset.FromUnixTimeSeconds(addedUnix).ToOffset(offset);
            return local.Year * 12 + (local.Month - 1);
        }

        /// <summary>The group's name: "This week", the month ("September") or, in another year than <paramref name="nowYear"/>, the month and
        /// year ("September 2024") in <paramref name="culture"/>; <paramref name="thisWeek"/> and <paramref name="undated"/> are the
        /// caller's localized words.</summary>
        public static string LabelOf(int key, int nowYear, CultureInfo culture, string thisWeek, string undated)
        {
            if (key == ThisWeek) return thisWeek;
            if (key == Undated) return undated;
            var month = new DateTime(key / 12, key % 12 + 1, 1);
            return month.Year == nowYear ? month.ToString("MMMM", culture) : month.ToString("MMMM yyyy", culture);
        }

        /// <summary>Fills <paramref name="heads"/> with, at each display index that STARTS a group, the length of that group's run (else 0),
        /// from each display row's <paramref name="keys"/>.</summary>
        public static void RunsOf(ReadOnlySpan<int> keys, Span<int> heads)
        {
            int i = 0;
            while (i < keys.Length)
            {
                int j = i + 1;
                while (j < keys.Length && keys[j] == keys[i]) j++;
                heads[i] = j - i;
                for (int k = i + 1; k < j; k++) heads[k] = 0;
                i = j;
            }
        }
    }

    // ══ 7. THE FILTER MODEL ══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Which textual field the list query searches.</summary>
    public enum SearchScope : byte { Everything = 0, Title = 1, Artist = 2, Album = 3 }
    /// <summary>A three-way rule for a boolean trait: include everything, hide matches, or show only matches.</summary>
    public enum TraitMode : byte { All = 0, Hide = 1, Only = 2 }
    /// <summary><see cref="UnplayableOnly"/> is <see cref="PlayableOnly"/>'s inverse (the unavailable bar's "Show them": the rows the bar counts, alone):
    /// the two never stand together (<see cref="FilterState.WithPlayable"/>), as both on would empty the list.</summary>
    [Flags]
    public enum FilterFlags : byte { None = 0, LikedOnly = 1, PlayableOnly = 2, UnplayableOnly = 4 }
    public enum DurationRange : byte { Any = 0, UnderThreeMinutes = 1, ThreeToFiveMinutes = 2, OverFiveMinutes = 3 }
    public enum AddedRange : byte { Any = 0, LastSevenDays = 1, LastThirtyDays = 2, LastSixMonths = 3, LastYear = 4 }
    public enum OriginFilter : byte { Any = 0, Streamed = 1, Local = 2 }
    /// <summary>Tempo in a listener's vocabulary: 90 separates ballad from mid, 120 is four-on-the-floor, 140 is where
    /// drum-and-bass begins. A row with no tempo matches only <see cref="Any"/>, so an un-enriched list is never emptied.</summary>
    public enum TempoBand : byte { Any = 0, Under90 = 1, From90To119 = 2, From120To139 = 3, From140AndUp = 4 }

    /// <summary>The complete transient track-list filter; <c>default</c> filters nothing and searches everything.
    /// <paramref name="Camelot"/>: the wheel slot byte, 0 = any key (the stable DJ notation, not the spelled tonic).
    /// <paramref name="Tag"/>: the Liked content-filter chip — one at a time, a lens not a stack.
    /// <paramref name="AddedAfterMs"/>/<paramref name="AddedBeforeMs"/>: an arbitrary saved-date window in unix ms,
    /// half-open (After, Before], 0/0 off — what a sparkline bar means; MUTUALLY EXCLUSIVE with <paramref name="Added"/>,
    /// so use <see cref="WithAddedWindow"/>/<see cref="WithAddedRange"/>, never a bare <c>with</c>.
    /// <paramref name="ArtistSlot"/>: an EXACT credited artist (0 = none) — a lens means "these songs credit THIS artist",
    /// not a substring. <paramref name="ArtistName"/>: display only, carried WITH the slot so the lens header can name an
    /// artist the filter excluded; filters nothing and is not counted. <paramref name="ReleaseYearMin"/>/<paramref
    /// name="ReleaseYearMax"/>: inclusive, 0/0 off.</summary>
    public readonly record struct FilterState(
        SearchScope SearchScope = default,
        TraitMode ExplicitMode = TraitMode.All,
        TraitMode VideoMode = TraitMode.All,
        FilterFlags Flags = FilterFlags.None,
        DurationRange Duration = DurationRange.Any,
        AddedRange Added = AddedRange.Any,
        OriginFilter Origin = OriginFilter.Any,
        TempoBand Tempo = TempoBand.Any,
        byte Camelot = 0,
        string? Tag = null,
        long AddedAfterMs = 0L,
        long AddedBeforeMs = 0L,
        int ArtistSlot = 0,
        string? ArtistName = null,
        int ReleaseYearMin = 0,
        int ReleaseYearMax = 0)
    {
        public static readonly FilterState Default = new();

        public bool LikedOnly => (Flags & FilterFlags.LikedOnly) != 0;
        public bool PlayableOnly => (Flags & FilterFlags.PlayableOnly) != 0;
        public bool UnplayableOnly => (Flags & FilterFlags.UnplayableOnly) != 0;
        public bool IsDefault => Equals(Default);

        /// <summary>The number on the Filter affordance: each toggle and each non-default facet counts once; a window is ONE
        /// facet however many endpoints it names. The search scope is the QUERY's, so it counts only while a query
        /// is typed (<paramref name="searching"/>); an empty find leaves the scope uncounted, as nothing on the card is then narrowing.</summary>
        public int ActiveCountFor(bool searching)
        {
            int n = SearchScope == SearchScope.Everything || !searching ? 0 : 1;
            if (ExplicitMode != TraitMode.All) n++;
            if (VideoMode != TraitMode.All) n++;
            if (LikedOnly) n++;
            if (PlayableOnly) n++;
            if (UnplayableOnly) n++;
            if (Duration != DurationRange.Any) n++;
            if (Added != AddedRange.Any) n++;
            if (Origin != OriginFilter.Any) n++;
            if (Tempo != TempoBand.Any) n++;
            if (Camelot != 0) n++;
            if (!string.IsNullOrEmpty(Tag)) n++;
            if (AddedAfterMs != 0L || AddedBeforeMs != 0L) n++;
            if (ArtistSlot != 0) n++;
            if (ReleaseYearMin != 0 || ReleaseYearMax != 0) n++;
            return n;
        }

        /// <summary>Set the coarse preset, clearing any window: ANDing both would return fewer rows than either promised.</summary>
        public FilterState WithAddedRange(AddedRange range)
            => this with { Added = range, AddedAfterMs = 0L, AddedBeforeMs = 0L };

        /// <summary>Set (0/0 clears) the explicit window, clearing the preset.</summary>
        public FilterState WithAddedWindow(long afterMs, long beforeMs)
            => this with { AddedAfterMs = afterMs, AddedBeforeMs = beforeMs, Added = AddedRange.Any };

        /// <summary>Set (0 clears) the exact-artist lens; the name travels with the slot and is dropped with it.</summary>
        public FilterState WithArtist(int artistSlot, string? displayName = null)
            => artistSlot > 0
                ? this with { ArtistSlot = artistSlot, ArtistName = displayName }
                : this with { ArtistSlot = 0, ArtistName = null };

        /// <summary>Set the playable lens: <see cref="FilterFlags.PlayableOnly"/> (hide the rows that cannot play), <see cref="FilterFlags.UnplayableOnly"/> (show
        /// only them) or <see cref="FilterFlags.None"/> (both off). Setting one clears the other: together they would hide every row.</summary>
        public FilterState WithPlayable(FilterFlags lens)
            => this with { Flags = (Flags & ~(FilterFlags.PlayableOnly | FilterFlags.UnplayableOnly)) | (lens & (FilterFlags.PlayableOnly | FilterFlags.UnplayableOnly)) };

        /// <summary>Set (0/0 clears) the inclusive release-year window.</summary>
        public FilterState WithReleaseYear(int min, int max)
            => this with { ReleaseYearMin = min, ReleaseYearMax = max };
    }

    /// <summary>The resolved values the filter predicate reads off one row — a ref struct, so the credit and tag spans
    /// are the edge table's own CSR runs (never held across a drain). <see cref="AddedAt"/> is unix seconds (0 = no
    /// stamp); <see cref="TempoBpm"/> 0 = no kind-222 answer; <see cref="Camelot"/> 0 = no wheel slot; <see cref="Year"/>
    /// 0 = unknown.</summary>
    public readonly ref struct FilterRow
    {
        public FilterRow() { }

        public string Title { get; init; } = "";
        public string ArtistLine { get; init; } = "";
        public string AlbumTitle { get; init; } = "";
        public bool Explicit { get; init; }
        public bool HasVideo { get; init; }
        public bool Saved { get; init; }
        public bool NotYetOut { get; init; }
        /// <summary><see cref="Track.Unplayable()"/>: ruled unavailable with no release instant.</summary>
        public bool Unplayable { get; init; }
        public bool Local { get; init; }
        public int AddedAt { get; init; }
        public int Year { get; init; }
        public double TempoBpm { get; init; }
        public byte Camelot { get; init; }
        public int DurationMs { get; init; }
        public ReadOnlySpan<int> ArtistSlots { get; init; }
        public ReadOnlySpan<StringId> Tags { get; init; }

        /// <summary>One track's row. Strings are the INTERNED ones (<c>Entities.Strings.Resolve</c>) — never concatenated —
        /// and the credit line is the commit-time <c>ArtistLine</c>. Audio values read as unknown until
        /// <c>Knows(Audio)</c>, so a cold row is never swept into a tempo band.</summary>
        public static FilterRow Of(Track t, int addedAt, bool saved, long nowUnixSeconds)
        {
            if (!t.IsValid) return new FilterRow();
            var album = t.Album;
            bool audio = t.Knows(TrackFields.Audio);
            return new FilterRow
            {
                Title = Entities.Strings.Resolve(t.TitleId),
                ArtistLine = Entities.Strings.Resolve(t.ArtistLineId),
                AlbumTitle = album.IsValid ? Entities.Strings.Resolve(album.TitleId) : "",
                Explicit = t.IsExplicit,
                HasVideo = t.HasVideo,
                Saved = saved,
                NotYetOut = t.NotYetOut(nowUnixSeconds),
                Unplayable = t.Unplayable(),
                Local = t.IsLocal,
                AddedAt = addedAt,
                Year = t.Year,
                TempoBpm = audio ? t.Tempo / 10d : 0d,
                Camelot = audio ? t.Camelot : (byte)0,
                DurationMs = t.DurationMs,
                ArtistSlots = t.ArtistSlots,
                Tags = t.Tags,
            };
        }
    }

    /// <summary>The rows <see cref="FilterFlags.PlayableOnly"/> would hide, counted by why: the "Hide them" bar's numbers (boards C-Unavailable /
    /// C-Unavailable-Compact). <paramref name="NotAvailable"/>: ruled unavailable for this market (<see cref="Track.UnavailableWhy.Region"/>, "isn’t
    /// available in your country"); <paramref name="NotYetOut"/>: ruled unavailable until a release instant still ahead ("isn’t out yet");
    /// <paramref name="Premium"/>: only the paid catalogue carries it ("needs Premium"); <paramref name="Gone"/>: ruled unplayable with no reason the
    /// catalog named (withdrawn, an entity it no longer resolves: "is unavailable"). A row is counted once, under the first that holds.
    /// <paramref name="Members"/>: every row of the list, counted or not, so the bar offers "Show them" only while it would narrow the list.</summary>
    public readonly record struct UnavailableTally(int NotAvailable = 0, int NotYetOut = 0, int LocalFiles = 0, int Missing = 0, int Format = 0, int Offline = 0,
                                                   int Premium = 0, int Gone = 0, int Members = 0)
    {
        /// <summary>Every row the filter would hide.</summary>
        public int Total => NotAvailable + NotYetOut + LocalFiles + Missing + Format + Offline + Premium + Gone;

        /// <summary>This tally with one more indexed local file that cannot be played, by its cause (#240 S6: missing, a format Wavee cannot play
        /// yet, its drive away). Its reasons are local, never "isn’t available in your country".</summary>
        public UnavailableTally WithLocal(LocalFilesList.Cause cause) => cause switch
        {
            LocalFilesList.Cause.Missing => this with { Missing = Missing + 1 },
            LocalFilesList.Cause.Offline => this with { Offline = Offline + 1 },
            _ => this with { Format = Format + 1 },
        };

        /// <summary>This tally with one more row of the given verdict (a playable or unruled row adds nothing). A playlist's local file
        /// (<paramref name="local"/>) is its own reason ("are local files"), never "isn’t available in your country".</summary>
        public UnavailableTally With(bool notYetOut, bool unplayable, bool local = false, UnavailableWhy why = UnavailableWhy.Region)
            => local ? this with { LocalFiles = LocalFiles + 1 }
             : unplayable && why == UnavailableWhy.Premium ? this with { Premium = Premium + 1 }
             : unplayable && why == UnavailableWhy.Gone ? this with { Gone = Gone + 1 }
             : unplayable ? this with { NotAvailable = NotAvailable + 1 }
             : notYetOut ? this with { NotYetOut = NotYetOut + 1 }
             : this;
    }

    /// <summary>The filter predicate shared by the table and the tests.</summary>
    public static class FilterModel
    {
        const long SecondsPerDay = 86_400L;

        /// <summary>Does <see cref="FilterFlags.PlayableOnly"/> hide a row of this verdict? Only a CONFIRMED unavailable: <see cref="Matches"/> and
        /// the "Hide them" bar's count read this one rule, so the bar can never promise a row the filter keeps.</summary>
        public static bool HiddenByPlayable(bool notYetOut, bool unplayable) => notYetOut || unplayable;

        /// <summary>Does the list offer "Hide them" (boards C-Unavailable / C-Unavailable-Compact)? While it has rows the filter would hide and the
        /// filter is off: hiding them (or the card's own switch) takes the bar away, and turning the switch off brings it back.</summary>
        public static bool OffersHide(in UnavailableTally tally, in FilterState filter) => tally.Total > 0 && !filter.PlayableOnly;

        public static bool Matches(in FilterRow row, string query, in FilterState filter, long nowUnixSeconds)
        {
            if (!MatchesTrait(row.Explicit, filter.ExplicitMode)) return false;
            if (!MatchesTrait(row.HasVideo, filter.VideoMode)) return false;
            if (filter.LikedOnly && !row.Saved) return false;
            // Only a CONFIRMED unavailable is hidden: an unruled row is never not-yet-out nor unplayable, so a surface
            // that carries no verdict at all is never emptied — and a passed release instant keeps a stale verdict's row.
            // A ruled row with NO instant (`Track.Unplayable`) has nothing to wait for and is hidden outright.
            if (filter.PlayableOnly && HiddenByPlayable(row.NotYetOut, row.Unplayable)) return false;
            // The inverse (the bar's "Show them"): exactly the rows the bar counts, by the same rule.
            if (filter.UnplayableOnly && !HiddenByPlayable(row.NotYetOut, row.Unplayable)) return false;

            if (filter.Origin == OriginFilter.Streamed && row.Local) return false;
            if (filter.Origin == OriginFilter.Local && !row.Local) return false;

            if (filter.Tag is { Length: > 0 } tag && !HasTag(row.Tags, tag)) return false;
            if (filter.ArtistSlot != 0 && !HasArtist(row.ArtistSlots, filter.ArtistSlot)) return false;
            if (!MatchesAddedWindow(row.AddedAt, filter.AddedAfterMs, filter.AddedBeforeMs)) return false;
            if (!MatchesReleaseYear(row.Year, filter.ReleaseYearMin, filter.ReleaseYearMax)) return false;
            if (!MatchesTempo(row.TempoBpm, filter.Tempo)) return false;
            if (filter.Camelot != 0 && row.Camelot != filter.Camelot) return false;

            if (!MatchesDuration(row.DurationMs, filter.Duration)) return false;
            if (!MatchesAdded(row.AddedAt, filter.Added, nowUnixSeconds)) return false;
            return query.Length == 0 || MatchesQuery(in row, query, filter.SearchScope);
        }

        public static bool MatchesQuery(in FilterRow row, string query, SearchScope scope) => scope switch
        {
            SearchScope.Title => row.Title.Contains(query, StringComparison.OrdinalIgnoreCase),
            SearchScope.Artist => row.ArtistLine.Contains(query, StringComparison.OrdinalIgnoreCase),
            SearchScope.Album => row.AlbumTitle.Contains(query, StringComparison.OrdinalIgnoreCase),
            _ => row.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                 || row.ArtistLine.Contains(query, StringComparison.OrdinalIgnoreCase)
                 || row.AlbumTitle.Contains(query, StringComparison.OrdinalIgnoreCase),
        };

        /// <summary>THE tempo boundary table — the predicate, the Liked rail's tempo facts and the flyout's labels all read
        /// it, so a pill and the rows it lenses cannot disagree by a boundary. Half-open; non-positive or NaN has no band.</summary>
        public static TempoBand BandOf(double bpm)
            => double.IsNaN(bpm) || bpm <= 0d ? TempoBand.Any
             : bpm < 90d ? TempoBand.Under90
             : bpm < 120d ? TempoBand.From90To119
             : bpm < 140d ? TempoBand.From120To139
             : TempoBand.From140AndUp;

        static bool MatchesTrait(bool hasTrait, TraitMode mode) => mode switch
        {
            TraitMode.Hide => !hasTrait,
            TraitMode.Only => hasTrait,
            _ => true,
        };

        /// <summary>Case-insensitive on the DISPLAY name — the one string the chip bar shows and the store holds.</summary>
        static bool HasTag(ReadOnlySpan<StringId> tags, string tag)
        {
            for (int i = 0; i < tags.Length; i++)
                if (string.Equals(Entities.Strings.Resolve(tags[i]), tag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>EVERY credit counts, not just the lead — a feature credit is a real reason a track is in the library.
        /// The slot IS the identity, so two artists sharing a display name can never collapse into one lens.</summary>
        static bool HasArtist(ReadOnlySpan<int> artists, int slot)
        {
            for (int i = 0; i < artists.Length; i++) if (artists[i] == slot) return true;
            return false;
        }

        /// <summary>Half-open <c>(after, before]</c>, 0 on an endpoint = unbounded on that side. Half-open because the
        /// buckets are rolling windows laid end to end; a like on the seam belongs to exactly one bar. An UNSTAMPED row
        /// never matches a window that is on — the bar counted stamped likes only.</summary>
        static bool MatchesAddedWindow(int addedAt, long afterMs, long beforeMs)
        {
            if (afterMs == 0L && beforeMs == 0L) return true;
            if (addedAt <= 0) return false;
            long ms = addedAt * 1000L;
            if (afterMs != 0L && ms <= afterMs) return false;
            if (beforeMs != 0L && ms > beforeMs) return false;
            return true;
        }

        /// <summary>Inclusive; an undated row never matches a window that is on.</summary>
        static bool MatchesReleaseYear(int year, int min, int max)
        {
            if (min == 0 && max == 0) return true;
            if (year <= 0) return false;
            if (min != 0 && year < min) return false;
            if (max != 0 && year > max) return false;
            return true;
        }

        static bool MatchesTempo(double bpm, TempoBand band)
        {
            if (band == TempoBand.Any) return true;
            if (double.IsNaN(bpm) || bpm <= 0d) return false;   // unknown tempo cannot satisfy an explicit band
            return BandOf(bpm) == band;
        }

        static bool MatchesDuration(long durationMs, DurationRange range) => range switch
        {
            DurationRange.UnderThreeMinutes => durationMs < 180_000L,
            DurationRange.ThreeToFiveMinutes => durationMs is >= 180_000L and <= 300_000L,
            DurationRange.OverFiveMinutes => durationMs > 300_000L,
            _ => true,
        };

        static bool MatchesAdded(int addedAt, AddedRange range, long nowUnixSeconds)
        {
            if (range == AddedRange.Any) return true;
            if (addedAt <= 0) return false;
            int days = range switch
            {
                AddedRange.LastSevenDays => 7,
                AddedRange.LastThirtyDays => 30,
                AddedRange.LastSixMonths => 180,
                _ => 365,
            };
            return addedAt >= nowUnixSeconds - days * SecondsPerDay;
        }
    }

    // ══ 8. THE EXPANDED-ROW FACTS ════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What one expanded-row fact IS. Declaration order is PRESENTATION order (never persisted).</summary>
    public enum FactKind : byte
    {
        Plays, Bpm, Key, Added, Duration, Album, Released, AddedBy, Isrc, Descriptors,
        Explicit, Video, LocalFile, Unavailable,
        /// <summary>The audio's verdict WITH its reason: <see cref="Unavailable"/>'s twins, so the strip names the cause.</summary>
        RegionLocked, PremiumOnly,
    }

    /// <summary>How a fact renders. <see cref="Pending"/> is the ONE em dash — "asked, not answered yet" — for the two
    /// enrichment planes (kind 222 tempo/key, kind 185 plays).</summary>
    public enum FactForm : byte { Value, Link, Chips, Flag, Pending }

    /// <summary>Camelot's two rings; Unknown when there is no wheel slot (the bare tonic says nothing about mode).</summary>
    public enum KeyMode : byte { Unknown, Major, Minor }

    /// <summary>One fact: <paramref name="Value"/> is the display string (empty for a flag, whose label IS the fact);
    /// <paramref name="LinkUri"/> only on a Link; <paramref name="Chips"/> only on Chips; <paramref name="Person"/> only on
    /// AddedBy, and only when the page resolved the full profile (the strip then draws the column's avatar chip).</summary>
    public readonly record struct Fact(FactKind Kind, FactForm Form, string Value, EntityUri LinkUri = default,
                                       IReadOnlyList<string>? Chips = null, User Person = default);

    /// <summary>A hero fact's two halves: the FIGURE and the small gloss beneath it — null far more often than not, and
    /// never invented ("min" under a duration is noise).</summary>
    public readonly record struct FactSplit(string Value, string? Unit);

    /// <summary>What the fact list needs that the track does not carry. <paramref name="TempoPending"/> /
    /// <paramref name="PlaysPending"/> mean "this surface ASKED for the lane" (the same gating the lanes use), so the
    /// honest dash appears exactly where the table would reserve a lane. Culture and zone are nullable only so the app
    /// can omit them; tests always inject both. The mode words are injected so this stays free of the loc runtime.</summary>
    public readonly record struct FactsOptions(
        bool TempoPending = false,
        bool PlaysPending = false,
        bool HasVideo = false,
        string? AddedByName = null,
        User AddedByProfile = default,
        CultureInfo? Culture = null,
        TimeZoneInfo? Zone = null,
        string? MajorWord = null,
        string? MinorWord = null);

    /// <summary>The track's own facts as RESOLVED values (the drawer builds it once, on expand). Dates are unix seconds, 0 =
    /// none; <paramref name="TempoBpm"/> 0 = unknown; <paramref name="Tags"/> null = not fetched, empty = none (both render
    /// nothing); <paramref name="AddedByRaw"/> is the membership's raw adder id when no profile resolved.</summary>
    public readonly record struct FactsInput(
        bool HasIdentity = false,
        long PlayCount = 0,
        double TempoBpm = 0d,
        string? CamelotCode = null,
        string? MusicalKey = null,
        int AddedAt = 0,
        int DurationMs = 0,
        string? AlbumName = null,
        EntityUri AlbumUri = default,
        int AvailableAt = 0,
        string? AddedByRaw = null,
        string? Isrc = null,
        IReadOnlyList<string>? Tags = null,
        bool Explicit = false,
        bool Local = false,
        bool AvailabilityKnown = false,
        bool Unavailable = false,
        bool NotYetOut = false,
        UnavailableWhy Reason = UnavailableWhy.None)
    {
        /// <summary>One handle's facts. The key and camelot labels go through the exact <see cref="Format"/> tables and
        /// read as absent until <c>Knows(Audio)</c>; <c>AddedByRaw</c> is the caller's (<c>with</c>) — membership is an edge.</summary>
        public static FactsInput Of(Track t, int addedAt, long nowUnixSeconds)
        {
            if (!t.IsValid) return default;
            bool audio = t.Knows(TrackFields.Audio);
            bool ruled = t.Knows(TrackFields.Availability);
            var album = t.Album;
            string[]? tags = null;
            if (t.Knows(TrackFields.Tags))
            {
                var ids = t.Tags;
                tags = new string[ids.Length];
                for (int i = 0; i < ids.Length; i++) tags[i] = Entities.Strings.Resolve(ids[i]);
            }
            return new FactsInput(
                HasIdentity: true,
                PlayCount: t.PlayCount,
                TempoBpm: audio ? t.Tempo / 10d : 0d,
                CamelotCode: audio ? Format.CamelotLabel(t.Camelot) : null,
                MusicalKey: audio ? Format.KeyLabel(t.Key) : null,
                AddedAt: addedAt,
                DurationMs: t.DurationMs,
                AlbumName: album.IsValid ? Entities.Strings.Resolve(album.TitleId) : null,
                AlbumUri: album.IsValid ? album.Uri : default,
                AvailableAt: t.AvailableAt,
                Isrc: t.IsrcId.IsEmpty ? null : Entities.Strings.Resolve(t.IsrcId),
                Tags: tags,
                Explicit: t.IsExplicit,
                Local: t.IsLocal,
                AvailabilityKnown: ruled,
                // The TERMINAL verdict (`Unplayable`), not the raw bit: TRACK_V4 rules every row with its release instant
                // (the bit plus a date that heals once passed), so the bit alone stamped "Audio unavailable" on every
                // released song's strip. `NotYetOut` is the pending case, which states WHEN instead.
                // It is a verdict about THE AUDIO. It is not, and never was, a statement about the row's music video —
                // which is why the strip's label names its subject ("Audio unavailable"); see `Facts.For`'s flag run.
                Unavailable: ruled && t.Unplayable(),
                NotYetOut: t.NotYetOut(nowUnixSeconds),
                Reason: t.UnplayableReason());
        }
    }

    /// <summary>What an expanded row STATES, as one ordered list. The table's lanes are a function of WIDTH (tier and
    /// relief yield Plays, BPM·Key, Added by, Date added); the drawer states EVERY fact at every width, in one fixed order.
    /// Two honesty rules: an ABSENT fact does not render (an em dash beside a label is a claim), and the one exception is
    /// ENRICHMENT PENDING on a surface that asked.</summary>
    public static class Facts
    {
        public const string Dash = Format.Dash;

        /// <summary>The token joining the wheel slot to the spelled key; <see cref="HeroSplit"/> cuts on exactly this.</summary>
        public const string KeySeparator = " · ";

        /// <summary>The ordered list. Order is <see cref="FactKind"/>'s declaration order, unconditionally — presence
        /// decides whether a fact appears, never where. The facts relief drops FIRST lead (what a narrow table stopped
        /// saying), then provenance and measure, release identity, membership, the ISRC, the chips, and the flags last.</summary>
        public static IReadOnlyList<Fact> For(in FactsInput input, FactsOptions options = default)
        {
            var facts = new List<Fact>(12);
            if (!input.HasIdentity) return facts;

            var culture = options.Culture ?? CultureInfo.CurrentCulture;
            var zone = options.Zone ?? TimeZoneInfo.Local;
            // The ONE shared predicate (Track.NotYetOutOf): the greyed row, the play gate and this strip never disagree.
            bool notYetOut = input.NotYetOut;

            // A pending release reports 0 plays because nothing has happened to it yet; Released answers its question.
            if (!notYetOut)
            {
                if (input.PlayCount > 0)
                    facts.Add(new Fact(FactKind.Plays, FactForm.Value, input.PlayCount.ToString("N0", culture)));
                else if (options.PlaysPending)
                    facts.Add(new Fact(FactKind.Plays, FactForm.Pending, Dash));
            }

            if (input.TempoBpm > 0d)
                facts.Add(new Fact(FactKind.Bpm, FactForm.Value, Format.Bpm(input.TempoBpm)));
            else if (options.TempoPending)
                facts.Add(new Fact(FactKind.Bpm, FactForm.Pending, Dash));

            if (PrettyKey(input.CamelotCode, input.MusicalKey, options.MajorWord, options.MinorWord) is { Length: > 0 } key)
                facts.Add(new Fact(FactKind.Key, FactForm.Value, key));
            else if (options.TempoPending)
                facts.Add(new Fact(FactKind.Key, FactForm.Pending, Dash));

            // The EXACT instant, not the lane's "3 days ago" — the reader opened the row to find out precisely when.
            if (input.AddedAt > 0)
                facts.Add(new Fact(FactKind.Added, FactForm.Value, ExactStamp(input.AddedAt, culture, zone)));

            if (input.DurationMs > 0)
                facts.Add(new Fact(FactKind.Duration, FactForm.Value, Format.TrackTime(input.DurationMs)));

            if (input.AlbumName is { Length: > 0 } album)
                facts.Add(new Fact(FactKind.Album, FactForm.Link, album, LinkUri: input.AlbumUri));

            // Released is the TRACK's own earliest-live instant — the album ref carries no date.
            if (input.AvailableAt > 0)
                facts.Add(new Fact(FactKind.Released, FactForm.Value, ExactDate(input.AvailableAt, culture, zone)));

            if (options.AddedByName is { Length: > 0 } who)
                facts.Add(new Fact(FactKind.AddedBy, FactForm.Value, who, Person: options.AddedByProfile));
            else if (input.AddedByRaw is { Length: > 0 } raw)
                facts.Add(new Fact(FactKind.AddedBy, FactForm.Value, raw));

            if (input.Isrc is { Length: > 0 } isrc)
                facts.Add(new Fact(FactKind.Isrc, FactForm.Value, isrc));

            if (input.Tags is { Count: > 0 } tags)
                facts.Add(new Fact(FactKind.Descriptors, FactForm.Chips, "", Chips: tags));

            // Marks, not values: the label is the whole fact. The drawer middot-joins this whole run onto ONE line, so
            // every label here must name its OWN subject — two flags side by side must never read as one sentence.
            if (input.Explicit) facts.Add(new Fact(FactKind.Explicit, FactForm.Flag, ""));
            if (options.HasVideo) facts.Add(new Fact(FactKind.Video, FactForm.Flag, ""));
            if (input.Local) facts.Add(new Fact(FactKind.LocalFile, FactForm.Flag, ""));
            // Only a RULED row; a not-yet-out row already states WHEN, and "Unavailable" beside a date reads as a contradiction.
            //
            // THE TWO ARE INDEPENDENT AND MUST READ THAT WAY (2026-09-17). `Video` says a music video EXISTS for this
            // song; this one is the AUDIO's availability verdict — `Unplayable`, i.e. region-locked or withdrawn — and
            // it knows nothing about the video. Bare, the run printed "Music video · Unavailable", which every reader
            // took to mean the VIDEO was unavailable. There is no fourth fact line to move it to (`Track.Drawer.cs`
            // builds exactly three: heroes, prose, marks) and the prose line would sit it beside the Released date,
            // which is the contradiction the guard above exists to prevent — so the fix is the LABEL:
            // `detail.trackFacts.unavailable` reads "Audio unavailable", not "Unavailable".
            // `AlbumVideoSectionTests` pins the independence so a future refactor cannot fuse them back.
            // A NAMED reason states itself ("Not available in your country", "Premium only"); an unnamed one stays "Audio unavailable".
            if (!notYetOut && input.AvailabilityKnown && input.Unavailable)
                facts.Add(new Fact(input.Reason switch
                {
                    UnavailableWhy.Region => FactKind.RegionLocked,
                    UnavailableWhy.Premium => FactKind.PremiumOnly,
                    _ => FactKind.Unavailable,
                }, FactForm.Flag, ""));

            return facts;
        }

        /// <summary>Read AS A NUMBER: Plays · BPM · Key (what relief yields first) and Duration (the one measure every row
        /// carries). A switch over KINDS, not forms — a Pending Plays is still a hero slot holding a dash.</summary>
        public static bool IsHeroFact(FactKind kind) => kind switch
        {
            FactKind.Plays or FactKind.Bpm or FactKind.Key or FactKind.Duration => true,
            _ => false,
        };

        /// <summary>Only a Camelot-coded Key has two parts ("2B" over "F# major"); every other fact is one. Inverts
        /// <see cref="PrettyKey"/> across <see cref="KeySeparator"/>; a pending fact splits as ("—", null) with no branch.</summary>
        public static FactSplit HeroSplit(in Fact f)
        {
            if (f.Kind != FactKind.Key) return new FactSplit(f.Value, null);
            int cut = f.Value.IndexOf(KeySeparator, StringComparison.Ordinal);
            return cut < 0
                ? new FactSplit(f.Value, null)
                : new FactSplit(f.Value.Substring(0, cut), f.Value.Substring(cut + KeySeparator.Length));
        }

        /// <summary>The loc KEY for a fact's label, beside the ordering, so a new kind cannot ship label-less.</summary>
        public static string LabelKey(FactKind kind) => kind switch
        {
            FactKind.Plays => Strings.Detail.TrackFacts.Plays,
            FactKind.Bpm => Strings.Detail.TrackFacts.Bpm,
            FactKind.Key => Strings.Detail.TrackFacts.Key,
            FactKind.Added => Strings.Detail.TrackFacts.Added,
            FactKind.Duration => Strings.Detail.TrackFacts.Duration,
            FactKind.Album => Strings.Detail.TrackFacts.Album,
            FactKind.Released => Strings.Detail.TrackFacts.Released,
            FactKind.AddedBy => Strings.Detail.TrackFacts.AddedBy,
            FactKind.Isrc => Strings.Detail.TrackFacts.Isrc,
            FactKind.Descriptors => Strings.Detail.TrackFacts.Descriptors,
            FactKind.Explicit => Strings.Detail.TrackFacts.Explicit,
            FactKind.Video => Strings.Detail.TrackFacts.Video,
            FactKind.LocalFile => Strings.Detail.TrackFacts.LocalFile,
            FactKind.RegionLocked => Strings.Detail.TrackFacts.Region,
            FactKind.PremiumOnly => Strings.Detail.TrackFacts.Premium,
            _ => Strings.Detail.TrackFacts.Unavailable,
        };

        /// <summary>ONE key token for a narrow lane: the Camelot slot (matches swatch and filter), else the tonic. Never both.</summary>
        public static string? KeyLabel(string? camelotCode, string? musicalKey) =>
            camelotCode is { Length: > 0 } c ? c
            : musicalKey is { Length: > 0 } k ? k
            : null;

        /// <summary>Mode off the wheel's own suffix: B is the major ring, A the minor — the only mode signal there is.</summary>
        public static KeyMode ModeOf(string? camelotCode)
        {
            if (camelotCode is not { Length: > 1 } c) return KeyMode.Unknown;
            char suffix = char.ToUpperInvariant(c[c.Length - 1]);
            return suffix == 'B' ? KeyMode.Major : suffix == 'A' ? KeyMode.Minor : KeyMode.Unknown;
        }

        /// <summary>The prose key line — the JOIN of <see cref="KeySplit"/>: "8B · C major", "8B · C" (no mode words),
        /// "8B", "C", or null.</summary>
        public static string? PrettyKey(string? camelotCode, string? musicalKey, string? major = null, string? minor = null)
            => KeySplit(camelotCode, musicalKey, major, minor) is { } s
                ? s.Unit is null ? s.Value : s.Value + KeySeparator + s.Unit
                : null;

        /// <summary>The key's two halves, decided ONCE. Every partial state degrades instead of inventing the missing half:
        /// no wheel slot ⇒ the spelled tonic is the whole value (and has no honest mode).</summary>
        public static FactSplit? KeySplit(string? camelotCode, string? musicalKey, string? major = null, string? minor = null)
        {
            string? camelot = camelotCode is { Length: > 0 } c ? c : null;
            string? tonic = musicalKey is { Length: > 0 } k ? k : null;
            if (camelot is null && tonic is null) return null;

            string? mode = ModeOf(camelot) switch
            {
                KeyMode.Major => major is { Length: > 0 } ? major : null,
                KeyMode.Minor => minor is { Length: > 0 } ? minor : null,
                _ => null,
            };
            string? spelled = tonic is null ? null : mode is null ? tonic : tonic + " " + mode;
            return camelot is null ? new FactSplit(spelled!, null) : new FactSplit(camelot, spelled);
        }

        /// <summary>Full date + time of day in the reader's culture and zone ("f").</summary>
        public static string ExactStamp(long unixSeconds, CultureInfo culture, TimeZoneInfo zone) =>
            TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), zone).DateTime.ToString("f", culture);

        /// <summary>A release instant is a DAY ("D"); minute precision beside Added would be false precision.</summary>
        public static string ExactDate(long unixSeconds, CultureInfo culture, TimeZoneInfo zone) =>
            TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), zone).DateTime.ToString("D", culture);
    }

    // ══ 9. THE MEMBERSHIP DIFF ═══════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The window rules of a membership change the page narrates (leave, close up, arrive; Design.Membership holds the numbers): only
    /// the LIVE rows (the list's realized window) animate, a survivor glides only when its old and new place are both live rows, and nothing
    /// arrives until every leaver is gone. Pure: every number comes in as an argument.</summary>
    public static class MembershipWindow
    {
        /// <summary>The scroll anchor of a change: the <c>new - old</c> of the first visible survivor (from <paramref name="firstVisible"/> down)
        /// whose shift at least half of the live survivors (<c>[liveFirst, liveLast)</c>, old indices) share: an edit ABOVE the window moves
        /// them together and the rows on screen keep their place, a row that moved on its own (the top row, moved far up) is not the anchor,
        /// and a re-cut scatters them (0: the offset stays where it is).</summary>
        public static int AnchorShift(ReadOnlySpan<int> oldToNew, int liveFirst, int liveLast, int firstVisible)
        {
            int lo = Math.Max(0, liveFirst), hi = Math.Min(liveLast, oldToNew.Length);
            int survivors = 0;
            for (int i = lo; i < hi; i++) if (oldToNew[i] >= 0) survivors++;
            for (int i = Math.Max(lo, firstVisible); i < hi; i++)
            {
                if (oldToNew[i] < 0) continue;
                int shift = oldToNew[i] - i, sharing = 0;
                for (int j = lo; j < hi; j++) if (oldToNew[j] >= 0 && oldToNew[j] - j == shift) sharing++;
                if (sharing * 2 >= survivors) return shift;
            }
            return 0;
        }

        /// <summary>When the last of <paramref name="leavers"/> live rows is gone (ms after the commit): each leaves <paramref name="staggerMs"/>
        /// after the one above it, capped at <paramref name="staggerCap"/> steps, and takes <paramref name="exitMs"/>. 0 with no leaver.</summary>
        public static float ExitEnd(int leavers, float exitMs, float staggerMs, int staggerCap)
            => leavers <= 0 ? 0f : exitMs + Math.Min(leavers - 1, staggerCap) * staggerMs;

        /// <summary>The <paramref name="k"/>-th leaver's delay, top-down.</summary>
        public static float ExitDelay(int k, float staggerMs, int staggerCap) => Math.Min(Math.Max(k, 0), staggerCap) * staggerMs;

        /// <summary>A glider's delay: it starts <paramref name="leadBackMs"/> before the leavers are gone (its spring's slow start covers the
        /// overlap), at once when nothing leaves.</summary>
        public static float GlideDelay(float exitEnd, float leadBackMs) => exitEnd > 0f ? MathF.Max(0f, exitEnd - leadBackMs) : 0f;

        /// <summary>The <paramref name="j"/>-th arrival's delay, top-down: its place free (<paramref name="freeAt"/>: the row that left it gone, a
        /// glide past it gone by; 0 for a place nothing leaves), and never before its stagger.</summary>
        public static float ArriveDelay(int j, float freeAt, float staggerMs, int staggerCap)
            => MathF.Max(freeAt, Math.Min(Math.Max(j, 0), staggerCap) * staggerMs);
    }

    /// <summary>One row-level change: an add has no <see cref="OldIndex"/>, a remove no <see cref="NewIndex"/>, a move both.</summary>
    public readonly record struct RowChange(string Key, int? OldIndex, int? NewIndex);

    /// <summary>The keyed diff between two snapshots. <see cref="Moves"/> lists EVERY survivor whose index changed,
    /// including rows merely displaced. A re-cut is no special case: it is the same three steps as a small edit (most rows
    /// leave, a few glide, most arrive; <see cref="MembershipWindow"/>).</summary>
    public sealed record MembershipDelta(
        IReadOnlyList<RowChange> Adds,
        IReadOnlyList<RowChange> Removes,
        IReadOnlyList<RowChange> Moves)
    {
        public bool IsEmpty => Adds.Count == 0 && Removes.Count == 0 && Moves.Count == 0;
    }

    /// <summary>The O(n) keyed row diff and THE per-row identity every drawer, like-edge and expansion keys on. Identity =
    /// the membership <c>ItemId</c> (stable across reorders) else <c>uri#occurrence</c>, so a list holding a song twice
    /// still diffs row-accurately — whichever network path produced the new list.</summary>
    public static class MembershipDiff
    {
        /// <summary>The per-row keys for one snapshot. <paramref name="itemIds"/> is parallel to <paramref name="tracks"/>
        /// and may be empty (an album has no membership ids).</summary>
        public static string[] Keys(ReadOnlySpan<Track> tracks, ReadOnlySpan<StringId> itemIds)
        {
            var occ = new Dictionary<EntityId, int>();
            var keys = new string[tracks.Length];
            for (int i = 0; i < tracks.Length; i++)
                keys[i] = KeyOf(tracks[i], i < itemIds.Length ? itemIds[i] : default, occ);
            return keys;
        }

        public static MembershipDelta Diff(ReadOnlySpan<string> oldKeys, ReadOnlySpan<string> newKeys)
            => Diff(oldKeys, newKeys, new int[oldKeys.Length], new int[newKeys.Length]);

        /// <summary>The diff, and the two index maps the choreography classifies by, written into buffers the caller owns:
        /// <paramref name="oldToNew"/> (old index to new, -1 gone; at least <c>oldKeys.Length</c> long) and <paramref name="newToOld"/>
        /// (new index to old, -1 added; at least <c>newKeys.Length</c>).</summary>
        public static MembershipDelta Diff(ReadOnlySpan<string> oldKeys, ReadOnlySpan<string> newKeys, Span<int> oldToNew, Span<int> newToOld)
        {
            oldToNew = oldToNew[..oldKeys.Length];
            newToOld = newToOld[..newKeys.Length];
            oldToNew.Fill(-1);
            newToOld.Fill(-1);
            var oldIndex = new Dictionary<string, int>(oldKeys.Length, StringComparer.Ordinal);
            for (int i = 0; i < oldKeys.Length; i++) oldIndex[oldKeys[i]] = i;

            var adds = new List<RowChange>();
            var moves = new List<RowChange>();
            for (int i = 0; i < newKeys.Length; i++)
            {
                var key = newKeys[i];
                if (oldIndex.TryGetValue(key, out int was) && oldToNew[was] < 0)
                {
                    oldToNew[was] = i;
                    newToOld[i] = was;
                    if (was != i) moves.Add(new RowChange(key, was, i));
                }
                else adds.Add(new RowChange(key, null, i));
            }

            var removes = new List<RowChange>();
            for (int o = 0; o < oldKeys.Length; o++)
                if (oldToNew[o] < 0) removes.Add(new RowChange(oldKeys[o], o, null));   // in old order
            return new MembershipDelta(adds, removes, moves);
        }

        /// <summary>ONE row's identity for per-row UI STATE: the item id where the membership has one, else the uri
        /// qualified by DISPLAY POSITION — the fallback, never the primary, so a real playlist keeps its drawer attached
        /// across a re-sort and only a uid-less list (an album, where duplicates do not occur) closes it.</summary>
        public static string RowKey(Track t, StringId itemId, int displayIndex)
        {
            if (!itemId.IsEmpty && Entities.Strings.Resolve(itemId) is { Length: > 0 } uid) return uid;
            var id = t.Id;
            return id.IsEmpty ? "" : id.Text + "#@" + displayIndex.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Does <paramref name="key"/> (a <see cref="RowKey"/>) name THIS row? Compared IN PLACE — the callers are
        /// bound re-skin closures that run per row per scroll step — so a gid uri formats into a stack buffer.</summary>
        public static bool RowKeyMatches(string? key, Track t, StringId itemId, int displayIndex)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (!itemId.IsEmpty)
            {
                string uid = Entities.Strings.Resolve(itemId);
                if (uid.Length > 0) return string.Equals(key, uid, StringComparison.Ordinal);
            }
            var id = t.Id;
            if (id.IsEmpty) return false;
            Span<char> buf = stackalloc char[EntityId.MaxGidTextChars];
            ReadOnlySpan<char> uri = id.Form == EntityForm.Text
                ? Entities.Strings.Resolve(id.TextId).AsSpan()
                : buf[..id.Format(buf)];
            if (uri.Length == 0) return false;
            var span = key.AsSpan();
            if (!span.StartsWith(uri, StringComparison.Ordinal)) return false;
            var tail = span[uri.Length..];
            return tail.Length > 2 && tail[0] == '#' && tail[1] == '@'
                && int.TryParse(tail[2..], NumberStyles.None, CultureInfo.InvariantCulture, out int i)
                && i == displayIndex;
        }

        static string KeyOf(Track t, StringId itemId, Dictionary<EntityId, int> occ)
        {
            if (!itemId.IsEmpty && Entities.Strings.Resolve(itemId) is { Length: > 0 } uid) return uid;
            var id = t.Id;
            int n = occ.TryGetValue(id, out var c) ? c + 1 : 0;
            occ[id] = n;
            return id.Text + "#" + n.ToString(CultureInfo.InvariantCulture);
        }
    }

    // ══ 10. THE REORDER RULES ════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What an insertion's chip CLAIMS the drop will do; <see cref="AddContainer"/> is "some tracks, count unknown".</summary>
    public enum DropVerb : byte { None = 0, MoveRows = 1, AddTracks = 2, AddContainer = 3 }

    /// <summary>When a same-playlist move is legal and how it is addressed. The every-row-keyed half is
    /// <c>Drag.RowsAreKeyed</c> (Platform/Drag.cs).</summary>
    public static class ReorderRules
    {
        /// <summary>A same-list move addresses MEMBERSHIP rows through the DISPLAYED order, so it is unambiguous only while
        /// the display IS the membership order: natural sort, no query, no filter.</summary>
        public static bool AllowsSameListMove(bool naturalOrder, string query, in FilterState filters)
            => naturalOrder && query.Length == 0 && filters.IsDefault;

        /// <summary>A same-list drop MOVES rows; a foreign snapshot ADDS a known count; a cold container adds an unknown
        /// one, said without a fabricated number.</summary>
        public static DropVerb VerbFor(bool sameList, int sourceRowCount, int trackCount)
            => sameList
                ? (sourceRowCount > 0 ? DropVerb.MoveRows : DropVerb.None)
                : trackCount > 0 ? DropVerb.AddTracks : DropVerb.AddContainer;

        /// <summary>May Alt+↑/↓ run? The drag's ambiguity gate plus the write gate — an outcome-equivalent COMMAND, not a
        /// simulated keyboard drag.</summary>
        public static bool AllowsBlockMove(bool canEditItems, bool naturalOrder, string query, in FilterState filters)
            => canEditItems && AllowsSameListMove(naturalOrder, query, in filters);

        /// <summary>The PRE-move insertion index for shifting the selection by ±1, or −1. "Pre-move" is the backend's own
        /// convention (insert before the row CURRENTLY at this index), which is why DOWN targets <c>max + 2</c>;
        /// pre-correcting for the lifted rows moves the block twice. A GAPPED (or duplicated) selection is refused.</summary>
        public static int BlockMoveTarget(ReadOnlySpan<int> originalIndices, int itemCount, int delta)
        {
            if (originalIndices.Length == 0 || itemCount <= 0 || (delta != -1 && delta != 1)) return -1;
            int min = originalIndices[0], max = originalIndices[0];
            for (int i = 1; i < originalIndices.Length; i++)
            {
                if (originalIndices[i] < min) min = originalIndices[i];
                if (originalIndices[i] > max) max = originalIndices[i];
            }
            if (min < 0 || max >= itemCount) return -1;
            if (max - min + 1 != originalIndices.Length) return -1;   // gapped (or duplicated) selection
            if (delta < 0) return min > 0 ? min - 1 : -1;
            return max + 1 < itemCount ? max + 2 : -1;
        }

        /// <summary>The MEMBERSHIP index a DISPLAY slot names. Slot 0 is the head of the display and the end is the end of
        /// membership, so the two edges never read through the view map.</summary>
        public static int OriginalInsertionIndex(ReadOnlySpan<int> view, int trackCount, int displaySlot)
        {
            if (displaySlot <= 0) return view.Length > 0 ? view[0] : 0;
            if (displaySlot >= view.Length) return trackCount;
            return view[displaySlot];
        }

        /// <summary>Will the move's ANCHOR row carry an item id? The wire reorder is ONE keyed MOV with no positional
        /// fallback, so this is answered BEFORE the gesture commits. The two ends (add_first / add_last) need no anchor;
        /// otherwise the anchor is the predecessor at <paramref name="at"/> − 1, walking back over rows that are
        /// themselves moving (a gapped selection lands as one run) — nothing left above is add_first.
        /// <paramref name="itemIds"/> is membership in ORIGINAL order; <paramref name="moved"/> carries original indices.</summary>
        public static bool AnchorRowIsKeyedAt(ReadOnlySpan<StringId> itemIds, ReadOnlySpan<RowRef> moved, int at)
        {
            if (at <= 0 || at >= itemIds.Length) return true;   // add_first / add_last — no anchor row to name
            int j = at - 1;
            while (j >= 0 && IsMoved(moved, j)) j--;
            if (j < 0) return true;                             // everything above is moving → add_first
            return !itemIds[j].IsEmpty;

            static bool IsMoved(ReadOnlySpan<RowRef> rows, int original)
            {
                for (int i = 0; i < rows.Length; i++) if (rows[i].Index == original) return true;
                return false;
            }
        }

        /// <summary>Invert the display→original map for ONE row (the payload carries ORIGINAL indices, the engine's
        /// virtual-removal math counts DISPLAY positions). O(1) in natural order, a scan otherwise; −1 = not displayed.</summary>
        public static int DisplayRowOf(int originalIndex, ReadOnlySpan<int> view)
        {
            if ((uint)originalIndex < (uint)view.Length && view[originalIndex] == originalIndex) return originalIndex;
            for (int d = 0; d < view.Length; d++)
                if (view[d] == originalIndex) return d;
            return -1;
        }
    }

    // ══ 11. THE RIGHT-CLICK TARGET (Explorer rules) ══════════════════════════════════════════════════════════════════

    /// <summary>The ONE place right-click ↔ multi-selection semantics live, shared by every virtualized track list: a click
    /// INSIDE a ≥2 selection targets ALL selected tracks (display order) and keeps the selection; a click outside it
    /// re-anchors the selection to the clicked row FIRST and targets that row. The host thunk runs AFTER the selection
    /// settles, so a playlist host resolves rows for exactly the target set.</summary>
    public static class TargetResolver
    {
        /// <summary><paramref name="itemIndex"/> is in the SelectionModel's ITEM space; <paramref name="trackAt"/> maps an
        /// item to its track and returns <c>default</c> (an invalid handle) for a non-track row (hero, chrome, a
        /// recommendation), which gets no menu and is never counted.</summary>
        public static ActionTarget? Resolve(SelectionModel selection, Func<int, Track> trackAt, int itemIndex,
                                            Func<PlaylistHost>? host)
        {
            var clicked = trackAt(itemIndex);
            if (!clicked.IsValid) return null;

            bool partOfMulti = selection.IsSelected(itemIndex) && SelectedTrackCount(selection, trackAt) >= 2;
            if (!partOfMulti)
            {
                if (!(selection.IsSelected(itemIndex) && selection.SelectedCount == 1))
                {
                    selection.DeselectAll();
                    selection.Select(itemIndex);
                }
                return ActionTarget.ForTracks([clicked], host is null ? default : host());
            }

            var tracks = new List<Track>(selection.SelectedCount);
            for (int r = 0; r < selection.RangeCount; r++)
            {
                var (start, end) = selection.GetRange(r);
                for (int i = start; i <= end; i++)
                    if (trackAt(i) is { IsValid: true } t) tracks.Add(t);
            }
            return ActionTarget.ForTracks(tracks, host is null ? default : host());
        }

        static int SelectedTrackCount(SelectionModel selection, Func<int, Track> trackAt)
        {
            int n = 0;
            for (int r = 0; r < selection.RangeCount; r++)
            {
                var (start, end) = selection.GetRange(r);
                for (int i = start; i <= end && n < 2; i++)
                    if (trackAt(i).IsValid) n++;
                if (n >= 2) break;
            }
            return n;
        }
    }
}

// ══ Episodes as Track.Table rows (playlists only) — the pure row-shape / selection-verb rules ══════════════════════
//
// Role: CORE (pure, engine-free)
//
// `SelectionVerbs` (which `ActionId`s a selection's kind mix shows in the batch bar), unit-tested without touching
// Track.Table.cs's live host: no source-text test reads it — `SelectionVerbsTests.cs` exercises it by value.


/// <summary>What a display row's ROOT SWITCHES on inside <c>TableSlot</c>.</summary>
public enum RowTemplate : byte { Track = 0, Episode = 1 }

/// <summary>One <see cref="ItemsViewController.CorrectMeasuredExtent"/> write a drawer toggle must apply (item 9): a
/// display INDEX and the extent it should read now.</summary>
public readonly record struct DrawerExtentWrite(int Index, float Extent);

/// <summary>The drawer's list-extent correction (item 9, the confirmed "flyout paints over the rows below" bug): a
/// row's "…" flyout opening (or the drawer itself opening/closing) changes that row's REAL on-screen extent, but the
/// list's measured-layout cache only re-seeds on a resize/splice (<c>RepeatLayout.Extents</c> calls the extent
/// function only then) — a surviving row keeps the extent it was seeded with until something corrects it. The
/// sanctioned repair is <c>ItemsViewController.CorrectMeasuredExtent(index, extent)</c> (the same one
/// <c>Artist.Reader.cs</c>'s <c>Settle</c> and <c>Recents.Page.cs</c> use), and <see cref="For"/> is the pure decision
/// behind every call: given the row KEY that was open before and the one open now (<c>""</c> = none), a resolver from
/// a key to its CURRENT display index, the row height and the drawer's own height, which writes the caller must apply,
/// in order.
/// <para>A row switch closes the OLD row first (its own write), then opens the new one (a second write) — never one
/// combined write, since <see cref="ItemsViewController.CorrectMeasuredExtent"/> corrects ONE row at a time. Nothing is
/// written when the key did not change, when <paramref name="rowH"/> is not yet known (≤ 0), when a key's row is not in
/// the current view (a filtered-out row closing), or — for the OPEN leg only — when <paramref name="drawerH"/> is ≤ 0
/// (its real height is not measured yet; the caller re-asks once the drawer's own bounds land).</para></summary>
public static class DrawerExtentRule
{
    public static int For(string previousKey, string newKey, Func<string, int> displayOf, float rowH, float drawerH,
                          Span<DrawerExtentWrite> into)
    {
        if (rowH <= 0f || into.Length == 0) return 0;
        bool hadPrev = previousKey.Length > 0;
        bool hasNew = newKey.Length > 0;
        if (string.Equals(previousKey, newKey, StringComparison.Ordinal)) return 0;
        int n = 0;
        if (hadPrev)
        {
            int pi = displayOf(previousKey);
            if (pi >= 0 && n < into.Length) into[n++] = new DrawerExtentWrite(pi, rowH);
        }
        if (hasNew && drawerH > 0f && n < into.Length)
        {
            int ni = displayOf(newKey);
            if (ni >= 0) into[n++] = new DrawerExtentWrite(ni, rowH + drawerH);
        }
        return n;
    }
}

/// <summary>Which <see cref="ActionId"/>s a selection's KIND MIX shows in the batch bar (B2 plan §3.3): all-track keeps
/// today's set untouched (this class is never consulted for that case — <c>TableHost</c> keeps its existing all-track
/// path verbatim); all-episode gets the episode verbs; anything mixed gets the three verbs every kind agrees on.
/// <see cref="ActionId.MarkPlayed"/> in the episode set stands for the ABSOLUTE-STATE pair — the caller swaps it for
/// <see cref="ActionId.MarkUnplayed"/> at render time when the selection is entirely played (the same substitution
/// <c>Episode.Menu.cs</c>'s single-row menu already makes), so this pure table stays state-free.</summary>
public static class SelectionVerbs
{
    static readonly ActionId[] s_episode =
    [
        ActionId.Play, ActionId.PlayNext, ActionId.AddToQueue, ActionId.SaveEpisode, ActionId.MarkPlayed, ActionId.SelectAll,
    ];

    static readonly ActionId[] s_mixed = [ActionId.Play, ActionId.PlayNext, ActionId.AddToQueue, ActionId.SelectAll];

    static readonly ActionId[] s_track =
    [
        ActionId.Play, ActionId.PlayNext, ActionId.AddToQueue, ActionId.ToggleLike, ActionId.SelectAll,
    ];

    /// <summary>The verb set for a selection whose rows carry the given kinds (duplicates/order irrelevant — only
    /// PRESENCE of <see cref="EntityKind.Track"/> and/or <see cref="EntityKind.Episode"/> matters). An empty span (no
    /// rows selected) returns the track set — the caller never shows a bar at count 0 regardless.</summary>
    public static ActionId[] For(ReadOnlySpan<EntityKind> kinds)
    {
        bool anyTrack = false, anyEpisode = false;
        for (int i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] == EntityKind.Episode) anyEpisode = true;
            else if (kinds[i] == EntityKind.Track) anyTrack = true;
        }
        if (anyEpisode && anyTrack) return s_mixed;
        if (anyEpisode) return s_episode;
        return s_track;
    }
}
