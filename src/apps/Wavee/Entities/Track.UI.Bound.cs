// ── Entities/Track.UI.Bound.cs ─────────────────────────────────────────────────────────────────────────────────────
// the table's BOUND row: the pure decisions its cells make (`RowCellRules`), the slot's inputs (`BoundRow`, `RowPresentation`)
// and the data helpers a row template reads. The row's PICTURE moved to the structure (T8a): the bound grid of lanes, built
// ONCE per slot with every per-item value a bound Prop over the slot's presentation memo (fluentgpu rule 13), frequent flips
// as `Visible` binds and the rare, heavy branches (spinner, equalizer, marquee, the withheld # cell) as `Flow.Show`, is
// `Themes\Classic\Structure\Lists\ClassicTrackTable.cs` (Modern and Classic templates, registered under
// `StyleKeys.TrackTable`). A recycle rebinds; it never rebuilds an element. `Grid` stays the one-shot row for the eager rows and
// the drawers (T8c).
//
// Role: UI
// Owner: M
// Wave: 4.5
// Budget: 700 lines
// Spec: ch 01 §9

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Scene;
using FluentGpu.Signals;

namespace Wavee;

public readonly partial struct Track
{
    // ══ 1. THE PURE DECISIONS (Wavee.Tests/TrackRowCellRulesTests.cs) ═══════════════════════════════════════════════

    /// <summary>What the bound cells decide per item, engine-free: the # cell's rest state and its hover reveal, the
    /// chart mark, the duration lane's arm, the metadata line's presence and the span-index → link target maps.</summary>
    public static class RowCellRules
    {
        public enum Rest : byte { Empty, Spinner, Volume, Equalizer, Star, Number }
        public enum ChartMark : byte { None, Up, Down, New }
        public enum DurationKind : byte { Clock, Unavailable, ReleaseDate, Dash }

        /// <summary>A span click that resolves to the container (album / show) link.</summary>
        public const int Container = -1;
        /// <summary>A span click that resolves to nothing (a separator, a plain-text name, a lane with no album).</summary>
        public const int None = -2;

        /// <summary>The # cell at rest (ch 01 §0.2): buffering ring first; Classic states now-playing with the Volume mark
        /// and nothing else; Modern shows the equalizer, the album's top-track star, else the number.</summary>
        public static Rest RestOf(in RowState st, bool classic)
        {
            if (st.IsBuffering) return Rest.Spinner;
            if (classic) return st.IsNow ? Rest.Volume : Rest.Empty;
            if (st.IsNow) return Rest.Equalizer;
            if (st.IsTop) return Rest.Star;
            return Rest.Number;
        }

        /// <summary>Does row hover reveal the transport? Never on a withheld row (not out / ruled unavailable, ch 01 W6),
        /// except that a buffering ring still shows.</summary>
        public static bool Reveal(in RowState st, bool withheld) => st.IsBuffering || !withheld;

        /// <summary>The chart byte as <c>Spotify.Decode.ChartStatus</c> writes it: 2 Up · 3 Down · 4 New; Equal and Unknown
        /// draw nothing (ch 01 W5).</summary>
        public static ChartMark ChartMarkOf(byte status) => status switch
        {
            2 => ChartMark.Up,
            3 => ChartMark.Down,
            4 => ChartMark.New,
            _ => ChartMark.None,
        };

        /// <summary>The duration lane's arm. Unplayable is tested FIRST: with no release instant the not-yet-out predicate
        /// also holds, and it would print a dash where the verdict has a word.</summary>
        public static DurationKind DurationKindOf(bool unplayable, bool notYetOut, int availableAt, long nowUnixSeconds)
            => unplayable ? DurationKind.Unavailable
                : notYetOut ? (availableAt > nowUnixSeconds ? DurationKind.ReleaseDate : DurationKind.Dash)
                : DurationKind.Clock;

        /// <summary>The Modern metadata subline is present when it has anything to say.</summary>
        public static bool ShowMeta(bool classic, bool artistInTitle, bool showAlbumInMeta, bool badge)
            => !classic && (artistInTitle || showAlbumInMeta || badge);

        /// <summary>Span count of a link run: [artist0 ", " artist1 …] [" · " container].</summary>
        public static int LinkSpanCount(int artistCount, bool container)
        {
            int artistSpans = artistCount == 0 ? 0 : artistCount * 2 - 1;
            return artistSpans + (container ? (artistSpans > 0 ? 2 : 1) : 0);
        }

        /// <summary>A click on span <paramref name="spanIndex"/> of a link run: artist i sits at span 2i; the container is
        /// the LAST span (only when <paramref name="album"/>). Separators resolve to <see cref="None"/>.</summary>
        public static int LinkTarget(int spanIndex, int artistCount, bool album)
        {
            int artistSpans = artistCount == 0 ? 0 : artistCount * 2 - 1;
            if (spanIndex < artistSpans) return (spanIndex & 1) == 0 ? spanIndex / 2 : None;
            if (!album) return None;
            // FillLinkSpans: [artists…] then " · " (only when artists precede) then the container.
            int containerIndex = artistCount == 0 ? 0 : artistSpans + 1;
            return spanIndex == containerIndex ? Container : None;
        }

        /// <summary>A click on a Classic folded title run — title 600 · [" " film] · "  ·  " · linked artists: the artist
        /// index, or <see cref="None"/> for the head, the glyph and every separator.</summary>
        public static int ClassicArtistOf(int spanIndex, bool showVideo, int artistCount)
        {
            int first = 1 + (showVideo ? 2 : 0) + 1;
            int rel = spanIndex - first;
            return artistCount > 0 && rel >= 0 && (rel & 1) == 0 ? rel / 2 : None;
        }
    }

    // ══ 2. THE SLOT'S INPUTS ═════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>What one row paints, as one equality-gated value: a recycle recomputes it once and re-renders the row
    /// only when its visual state really changed (a title landing is the row's Version; a like, the Liked edge). Built by
    /// <c>TableHost.Present</c>; read by the structure's row template through <see cref="BoundRow"/>.</summary>
    internal readonly record struct RowPresentation(
        Track Track, int Display, RowState State, uint TrackVersion, uint AlbumVersion, ulong ArtistStamp,
        int AddedAt, User AddedBy, byte Chart, bool Marquee, bool ShowTrackArtist,
        bool ShowAlbumColumn, bool Open, int VideoMs = 0, int RowPlays = -1, StringId Note = default)
    {
        /// <summary>What the Plays lane states: in a list that states its own counts (<see cref="TableSource.HasRowPlays"/>, <see cref="RowPlays"/>
        /// 0 or more) the list's count for this row, else the track's global count. Never a mix of the two in one list.</summary>
        public long Plays => RowPlays >= 0 ? RowPlays : Track.PlayCount;
    }

    /// <summary>One slot's bound inputs, created once at mount: the presentation memo every cell reads, the like-edge
    /// memo, the row hover signal, the slot's focus fact, the playback flag the equalizer animates on, the page accent and
    /// the three handlers (each resolves the current item itself). The structure's row template binds its cells to these
    /// and never builds one.</summary>
    internal sealed class BoundRow(IReadSignal<RowPresentation> presentation, IReadSignal<bool> likePop,
                                   IReadSignal<bool> hovered, IReadSignal<bool>? focused, IReadSignal<bool> playing,
                                   Func<ColorF> accent, Action play, Action like, Action toggleExpand)
    {
        public readonly IReadSignal<RowPresentation> Presentation = presentation;
        public readonly IReadSignal<bool> LikePop = likePop;
        public readonly IReadSignal<bool> Hovered = hovered;
        /// <summary>Is the deck playing (the equalizer's pulse)? The core's signal, so a template never names `Playback`.</summary>
        public readonly IReadSignal<bool> Playing = playing;
        public readonly Func<ColorF> Accent = accent;
        public readonly Action Play = play, Like = like, ToggleExpand = toggleExpand;

        /// <summary>The current presentation — a subscribing read, for bind thunks only.</summary>
        public RowPresentation P => Presentation.Value;

        /// <summary>Does the slot hold the list's focus (the ItemsView slot's <c>RowScope.IsFocused</c>)? A subscribing read,
        /// for bind thunks only: the row's hover reveals (the outline heart, the "…") also show on the focused row, so a
        /// keyboard user sees them (tuned Classic L2). False for a slot no ItemsView built.</summary>
        public bool Focused => _focused?.Value ?? false;

        readonly IReadSignal<bool>? _focused = focused;
    }

    // ══ 2b. LAZY ROW AFFORDANCES (page-mount RCA, the row node diet) ═══════════════════════════════════════════════════

    /// <summary>A row affordance that draws nothing until the row is hovered or focused (the "…", the play transport over the
    /// #, the hover cluster that overlays the duration) mounts on that first edge instead of with the row, and then stays:
    /// a revealed affordance fades in seeded from the row's live hover progress (the engine seeds a reveal that mounts
    /// inside a hovered scope), so the picture is the eager one. A keyboard user reaches it the same way: the focused row
    /// mounts it, and Tab then lands in it. <paramref name="also"/> mounts it for another reason too (a saved row's resting
    /// heart, a row with versions). Before it mounts it is one component anchor — about twenty nodes fewer per row for the
    /// cluster, every one of them a box, a text, bindings and a hover track the row paid for on every mount.
    /// <para><paramref name="build"/> runs once, at the first mount. Its element must not size its lane: a lane's width is the
    /// grid's (or the ZStack's), so the cell keeps its box while the affordance is absent.</para></summary>
    internal static Element Affordance(BoundRow r, Func<Element> build, Func<bool>? also = null)
        => FluentGpu.Hooks.Embed.Comp(new AffordanceProps(r, build, also), static () => new LazyAffordance());

    internal sealed record AffordanceProps(BoundRow Row, Func<Element> Build, Func<bool>? Also);

    sealed class LazyAffordance : FluentGpu.Hooks.Component
    {
        // A different element TYPE from what it stands in for (a component's single-child slot ignores keys): the built
        // affordance then MOUNTS instead of updating this node in place, and a mount is what seeds a reveal from the row's
        // live hover (an in-place update left the transport at rest under the pointer and the cluster deaf to the exit).
        static readonly Element s_absent = FluentGpu.Hooks.Flow.Show(static () => false, new BoxEl());
        bool _latched;
        Element? _built;

        public override Element Render()
        {
            var p = UseProps<AffordanceProps>();
            if (!_latched)
            {
                // Subscribing reads, until the first edge: afterwards the render tracks nothing, so the row's hover never
                // re-renders it again.
                bool on = p.Row.Hovered.Value || p.Row.Focused || (p.Also?.Invoke() ?? false);
                if (!on) return s_absent;
                _latched = true;
            }
            return _built ??= p.Build();
        }
    }

    internal static long NowUnix => Store.ToUnix(Entities.Now);

    /// <summary>Is the deck playing? The core's signal, for the equalizer a row template draws (a template never names `Playback`).</summary>
    internal static IReadSignal<bool> DeckPlaying => Playback.IsPlaying;

    /// <summary>The row's note as its Notes line prints it: the list's text, "" when it wrote none for this row.</summary>
    internal static string NoteText(in RowPresentation p) => p.Note.IsEmpty ? "" : Entities.Strings.Resolve(p.Note) ?? "";

    /// <summary>Where lane <paramref name="lane"/> starts inside a row grid that pads <paramref name="padLeft"/>: the fixed lanes before it and their
    /// gaps. -1 when a lane before it is a share of the width or sized by its content (its start is then known only to the layout).</summary>
    internal static float LaneStart(TrackSize[] tracks, int lane, float padLeft, float colGap)
    {
        float x = padLeft;
        for (int k = 0; k < lane && k < tracks.Length; k++)
        {
            if (tracks[k].Kind != TrackKind.Pixel) return -1f;
            x += tracks[k].Value + colGap;
        }
        return x;
    }

    /// <summary>The row's note band: a layer over the row's grid that draws <paramref name="note"/> from the title lane's start
    /// (<paramref name="left"/>) to the row's end (<paramref name="right"/> in), so a long note runs under the factual lanes instead of being cut
    /// at the title lane. It mirrors the title column: <paramref name="above"/> are the heights and visibility of the column's lines over the
    /// note's room (a <see cref="RowMetrics.NoteLine"/> spacer the column keeps), with the column's <paramref name="gap"/>, centred as the
    /// column is, so the note lands in that room. Never hit-tested: the row under it keeps every click.</summary>
    internal static BoxEl NoteBand(Element note, float left, float right, float gap, params (float Height, Prop<bool> Visible)[] above)
    {
        var kids = new Element[above.Length + 1];
        for (int i = 0; i < above.Length; i++) kids[i] = new BoxEl { Height = above[i].Height, Shrink = 0f, Visible = above[i].Visible };
        kids[^1] = new BoxEl
        {
            Height = RowMetrics.NoteLine, Shrink = 0f, Direction = 0, AlignItems = FlexAlign.Start, MinWidth = 0f, ClipToBounds = true,
            Children = [note],
        };
        return new BoxEl
        {
            Direction = 1, Justify = FlexJustify.Center, Gap = gap, MinWidth = 0f, HitTestVisible = false,
            Padding = new Edges4(left, 0f, right, 0f),
            Children = kids,
        };
    }

    /// <summary>The ONE not-yet-out / unavailable predicate: the dim, the play gate and the duration lane never disagree.</summary>
    internal static bool Withheld(in RowPresentation p, long now) => p.Track.NotYetOut(now) || p.Track.Unplayable();

    /// <summary>The reason word a row that steps back offline states in its time lane (offline plan 10.5), in place of the old "Not on PC": the
    /// one playability rule's short word (<see cref="PlayabilityRules.ReasonKey"/>: "Needs a connection" while no provider offers downloads, then
    /// "Not downloaded", "Go online to renew", "Download needs repair", "No longer available"). The tooltip keeps
    /// <see cref="Strings.Track.NotOnThisPcReason"/>.</summary>
    internal static string OfflineReason(Track t)
        => t.IsValid && PlayabilityRules.ReasonKey(Playback.Playability.Of(new EntityRef(EntityKind.Track, t.Slot))) is { Length: > 0 } key
            ? Loc.Get(key) : "";

    /// <summary>The bound row's <see cref="OfflineReason(Track)"/>.</summary>
    internal static string OfflineReason(in RowPresentation p) => OfflineReason(p.Track);

    /// <summary>Does this row step back because the app is local-only (no network, a portal, or Offline mode: offline plan 4.5, 8.1; with the
    /// service down media hosts may still answer, so rows do not dim) and the one playability rule says it cannot play now? A theme that draws
    /// it dims the row to <see cref="RowNotYetOutOpacity"/> and states <see cref="OfflineReason(Track)"/> in the time lane. The local-only read
    /// is tracked (<see cref="Playback.Playability.LocalOnlyTracked"/>), so the theme BINDS it (the row's opacity and its time lane's text): a
    /// state change re-renders no row. <paramref name="onThisPc"/> no longer decides (the cache plays offline only when the provider says so,
    /// which the verdict already reads); it stays for the callers. <c>--inspect state kind=net value=offline</c> (or the old name
    /// <c>kind=offline-rows</c>) stages it. Indicator only (owner NQ4): no playback path reads it.</summary>
    internal static bool OfflineGone(Track t, bool onThisPc)
        => t.IsValid && Playback.Playability.LocalOnlyTracked
           && Playback.Playability.Of(new EntityRef(EntityKind.Track, t.Slot)) is not (Playable.Yes or Playable.Withheld);

    /// <summary>The bound row's <see cref="OfflineGone(Track, bool)"/>.</summary>
    internal static bool OfflineGone(in RowPresentation p) => OfflineGone(p.Track, p.State.OnThisPc);

    /// <summary>The ONE dim predicate for a bare track (the skin's check lane, which has no presentation): withheld, or unreachable offline.</summary>
    internal static bool DimmedTrack(Track t, long now)
        => t.IsValid && (t.NotYetOut(now) || t.Unplayable() || OfflineGone(t, OnThisPcOf(t)));

    /// <summary>The ONE dim predicate: a withheld row, or one the offline session cannot reach.</summary>
    internal static bool Dimmed(in RowPresentation p, long now) => Withheld(in p, now) || OfflineGone(in p);

    /// <summary>The duration lane's text, both row builders (the bound table and the eager grid): the clock, or for a
    /// withheld row its SHORT reason — "Unavailable" for a ruled-unavailable row, the release date for a pending one.</summary>
    internal static string DurationLabel(Track t, long now)
        // A playlist's local file is withheld for a reason of its own, not a verdict: its length is known (its uri's), so the lane states it.
        => t.IsLocalItem ? Format.DurationCell(t.ForDisplay.DurationMs)
         // An indexed local file that cannot be played keeps its LENGTH here and says why on its second line ("Can't play: a WAV file",
         // LocalFilesList.Note): a reason word never fits the lane (it clipped to "Unavailab"). The tooltip still carries the long reason.
         : t.IsLocal && t.Unplayable() ? (t.ForDisplay.DurationMs > 0 ? Format.DurationCell(t.ForDisplay.DurationMs) : Format.Dash)
         : RowCellRules.DurationKindOf(t.Unplayable(), t.NotYetOut(now), t.AvailableAt, now) switch
        {
            RowCellRules.DurationKind.Unavailable => Loc.Get(Strings.Detail.TrackFacts.UnavailableShort),
            RowCellRules.DurationKind.ReleaseDate => Format.ReleaseDateLabel(t.AvailableAt, now),
            RowCellRules.DurationKind.Dash => Format.Dash,
            _ => Format.DurationCell(t.ForDisplay.DurationMs),
        };

    /// <summary>The bound row's duration lane: the clock, or the row's MUSIC VIDEO length on a video-first list (<see cref="RowPresentation.VideoMs"/>,
    /// <see cref="PlaylistVideo"/>), what the list plays, as the official client shows it. A withheld row keeps its LENGTH here (a dash when it has
    /// none) and says why at the head of its credit line (<see cref="WithheldNote"/>, every theme's bound table through
    /// <see cref="FillCreditSpans"/>), as an unplayable local file does: a reason word never fits every lane ("Unavailab" at WinUI's Compact,
    /// "Unavaila..." in Classic's lane at every width). The lane's tooltip keeps the long reason.</summary>
    internal static string DurationLabel(in RowPresentation p, long now)
    {
        if (!Withheld(in p, now)) return p.VideoMs > 0 ? Format.DurationCell(p.VideoMs) : DurationLabel(p.Track, now);
        int ms = p.Track.ForDisplay.DurationMs;
        return ms > 0 ? Format.DurationCell(ms) : Format.Dash;
    }

    /// <summary>A withheld row's SHORT reason, which leads its credit line: an unplayable local file's (<see cref="LocalFilesList.Note"/>: "Can't play:
    /// a WAV file", "Missing"), a ruled-unavailable track's named reason ("Not available in your country", "Premium only", else "Unavailable"),
    /// the release date for a pending one; "" for a playable row.</summary>
    internal static string WithheldNote(Track t, long now)
    {
        if (!t.IsValid) return "";
        if (t.IsLocal) return LocalFilesList.Note(t);
        if (t.IsLocalItem) return "";
        return RowCellRules.DurationKindOf(t.Unplayable(), t.NotYetOut(now), t.AvailableAt, now) switch
        {
            RowCellRules.DurationKind.Unavailable => Loc.Get(WithheldShortKey(t.UnplayableReason())),
            RowCellRules.DurationKind.ReleaseDate => Format.ReleaseDateLabel(t.AvailableAt, now),
            _ => "",
        };
    }

    /// <summary>A withheld row's LONG reason, the tooltip over its duration lane (tuned Classic L4) and the toast a play attempt
    /// raises: "This song isn’t available in your country" / "This song needs Spotify Premium" when the catalog named the
    /// cause, "This song isn't available to play" when it did not, or "Releases {date}". Null for a playable row.</summary>
    internal static string? WithheldReason(Track t, long now)
        // A playlist's local file the music folders do not have (#240 D5); a matched one plays and states nothing here.
        => t.IsLocalItem ? (t.Unplayable() ? Loc.Get(Strings.Detail.TrackFacts.LocalReason) : null)
         // "Not found at D:\Music\…\Song.flac since 12 Nov", "D:\Music is offline", "Wavee can’t play this file’s format yet" (#240 S6).
         : t.IsLocal && LocalFilesList.LongReason(t) is { } local ? local
         : RowCellRules.DurationKindOf(t.Unplayable(), t.NotYetOut(now), t.AvailableAt, now) switch
        {
            RowCellRules.DurationKind.Unavailable => Loc.Get(WithheldLongKey(t.UnplayableReason())),
            RowCellRules.DurationKind.ReleaseDate => Strings.Detail.ReleasesOn(Format.ReleaseDateLabel(t.AvailableAt, now)),
            _ => null,
        };

    internal static bool ArtistInTitle(in RowPresentation p, bool setArtist) => p.ShowTrackArtist && !setArtist;

    internal static bool ShowAlbumInMeta(in RowPresentation p, bool classic, bool setAlbum)
        => !classic && p.ShowAlbumColumn && !setAlbum;

    internal static bool Badge(in RowPresentation p) => p.ShowAlbumColumn && p.Track.ForDisplay.IsExplicit;

    // The Tempo figure is the one row format `Track.Format` did not already cache. (The Added-by id cache went with
    // the id fallback itself, below.)
    internal static readonly FormatCache<ushort> s_tempoLabels = FormatCache.Create<ushort>();
    internal static readonly Func<ushort, string> s_tempoFormat = Format.TempoLabel;

    /// <summary>The Added-by name when identity is known, and "" until it is - never the raw membership id, which
    /// reads as a real name when it is only a guess. The twin of `Track.UI.AddedByCell` and of the deleted
    /// `Playlist.NameOf` fallback.</summary>
    internal static string AddedByLabel(User by)
    {
        if (by.Slot <= 0) return "";
        return by.Knows(UserFields.Identity) ? Entities.Strings.Resolve(by.NameId) : "";
    }

    /// <summary>The Added-by name of a bound row, for a bind thunk: it subscribes to the user landing ITSELF. The adder's
    /// data used to ride the row presentation (a <c>UserVersion</c> field), so a user's name or avatar landing changed the
    /// whole presentation and re-ran every cell binding of every row (page-mount RCA #6: 816 binding and 192 effect runs
    /// on the frame after a playlist mount, for the one lane that prints the adder).</summary>
    internal static string AddedByLabel(BoundRow r)
    {
        var by = r.P.AddedBy;
        if (by.IsValid) _ = Entities.Current.Users.Changed.Value;
        return AddedByLabel(by);
    }

    /// <summary>The adder's avatar URL of a bound row, subscribing to the user landing like <see cref="AddedByLabel(BoundRow)"/>.</summary>
    internal static string AddedByImageUrl(BoundRow r)
    {
        var by = r.P.AddedBy;
        if (by.IsValid) _ = Entities.Current.Users.Changed.Value;
        return Controls.ArtUrl(by.ImageId) ?? "";
    }
}
