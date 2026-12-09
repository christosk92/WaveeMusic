// ── Platform/Controls.cs ───────────────────────────────────────────────────────────────────────────────────────────
// Surfaces, SearchHighlight, Equalizer, SaveButton/PreSaveButton/FollowToggle, SelectionBar, RowSwipe,
// ExplicitBadge, MoreButton, the three dialog helpers, the vacancy grammar, Notify.Say. The envelope
// for the whole file family is ch 00's 4,500-6,000; chapters 02's and 01's shares sit INSIDE it — do not double
// count
//
// Role: UI
// Owner: L
// Wave: 4
// Budget: 2000 lines
// Spec: DERIVED split of ch 00 §9.4's 5,250 midpoint
//
// ── THE FILE FAMILY ──────────────────────────────────────────────────────────────────────────────────────────────────
//
// `Controls` is ONE static partial class across the `Controls.*.cs` files, the first four named on day one (A16):
//   · Controls.cs         — this file: the art surfaces, the row primitives, the states, the dialogs, the toasts.
//   · Controls.Cta.cs     — the media pill, its icon arm, the standard icon button, the text action, the CTA ramps.
//   · Controls.Art.cs     — the media surface's shared parts (cover stack, corner "…", the now-playing overlay, the
//                           `CardData` contract), chips, stat tiles, countdowns, face piles, rich text.
//   · Controls.Picker.cs  — the preview-card radio strip and the equalizer curve.
//   · Surface.*.cs        — THE media surface, `Controls.Surface(CardData, SurfaceShape)`: every media card, tile and row
//                           (a shelf card, a grid card, a list row, the search hit row, the up-next row) is this one
//                           surface in a different `SurfaceShape` — never a hand-rolled builder.
//
// ── THE SEAMS, AND WHY THEY ARE SEAMS ────────────────────────────────────────────────────────────────────────────────
//
// Three things this file's controls need are owned by other waves, and every one of them is a delegate installed ONCE by
// the composition root rather than an import:
//   · `Library`   — "is this uri saved" + "toggle it". The library IS an edge in 0.3 (owner O's `Entities/User.cs`), and
//                   a shared control must not reach into a page's model.
//   · `RouteForUri` — an entity uri → the app's route key. The route TABLE is the shell's (owner I).
//   · `PreSave`   — the album→prerelease resolve. One wire hop, owner M's `Album.Page.cs`.
// A null seam renders NOTHING rather than a dead affordance — the capability gate, verbatim from 0.2.9: an affordance
// is gated on the declared capability, never hardcoded.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Input;
using FluentGpu.Localization;
using FluentGpu.Signals;
using static FluentGpu.Dsl.Ui;

namespace Wavee;

public static partial class Controls
{
    /// <summary>Holds a control at its natural width in a flex row — the sanctioned door (control-fidelity §6) for the
    /// layout props a <see cref="ComponentEl"/> cannot carry directly (component-props-contract; a base-<see
    /// cref="Element"/> prop set on a component embed is silently dropped by the reconciler). Pass to any control here
    /// that exposes <c>PartRoot</c> (every control in this file does): <c>ToggleButton.Controlled(…, parts:
    /// Controls.RootNoShrink)</c>. Replaces the old <c>NoShrink(Element)</c> host-box wrapper (F20) — that wrapper
    /// existed only to carry <c>Shrink = 0</c> around an embed; the part modifier restyles the control's own root
    /// instead of adding a node.</summary>
    public static readonly TemplateParts RootNoShrink = new() { [ToggleButton.PartRoot] = b => b with { Shrink = 0f } };

    /// <summary>True when <paramref name="service"/> is no real overlay host: null, or the engine's context default (its
    /// internal no-op service, which app code cannot name). A surface with no host skips menus and flyouts.</summary>
    public static bool IsNullOverlay([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] IOverlayService? service)
        => service is null || ReferenceEquals(service, Overlay.Service.Default);

    // ══ 0. THE SEAMS ═════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The library-mutation seam. <c>IsSaved</c> is READ INSIDE RENDER, so it must subscribe (the 0.3 shape is
    /// a `LibraryEdge` probe, which is a column read on a table whose Version is a signal) — that is what re-skins a
    /// heart the instant the optimistic flip lands. Null ⇒ no Mutations source ⇒ every save/follow affordance renders
    /// NOTHING.</summary>
    public sealed record LibrarySeam(Func<string, bool> IsSaved, Action<string, string?> ToggleSaved);

    /// <inheritdoc cref="LibrarySeam"/>
    public static LibrarySeam? Library { get; set; }

    /// <summary>A link (a <c>spotify:</c> uri, an <c>open.spotify.com</c> link, a <c>wavee://open</c> verb) → the app's route
    /// key ("pl:…", "album:…", "artist:…", "liked", "module:…"), handed to the anchor's own <c>onNavRoute</c>. The shell's
    /// link door installs it (<c>Shell.RouteKeyOfLink</c>, App.cs).</summary>
    public static Func<string, string?>? RouteForUri { get; set; }

    /// <summary>A link with no route the anchor's <c>onNavRoute</c> can take → its click (a track plays, an external page
    /// opens in the browser), or null when the link door refuses it. The shell's link door installs it (App.cs). Null, or a
    /// refused link, leaves the anchor STYLED but inert, which is the honest degradation.</summary>
    public static Func<string, Action?>? LinkOpener { get; set; }

    /// <summary>The album → prerelease hop (extension kind 138). The collection write only accepts the
    /// <c>spotify:prerelease:</c> entity and a card usually only knows the album, so <see cref="PreSaveButton"/> costs
    /// one resolve. Returns the prerelease uri, or null when the release is already out / unresolvable.</summary>
    public static Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<string?>>? PreSave { get; set; }

    /// <summary>The ONE cover-url resolver for the whole UI. Image columns hold the full CDN url already (the decoder
    /// writes it), so this is a resolve plus two cheap shapes: a bare content-file id becomes a url, and a local file
    /// path or an already-formed url passes through untouched, which is what makes `--fake` and local imports work with
    /// no second path.</summary>
    public static string? ArtUrl(StringId image)
    {
        if (image.IsEmpty) return null;
        string id = Entities.Strings.Resolve(image);      // the interned instance itself — no allocation
        if (id.Length == 0) return null;
        if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || id.Contains(":\\", StringComparison.Ordinal)) return id;

        // The concat arm is called per cover per render (a shelf of 13 cards × every parent render), and the string
        // table is REF-COUNTED (a reclaimed id can come back for other content), so the cache is direct-mapped on the id
        // AND validated against the interned instance: a hit means the slot still holds the very string this url was
        // built from, so the same url instance comes back; a reclaimed or colliding slot simply rebuilds. Bounded by
        // construction (a fixed array), engine-free, and safe from any thread — an entry is immutable and the slot
        // write is a single reference store.
        int slot = image.Value & (ArtUrlCacheSize - 1);
        var hit = s_artUrls[slot];
        if (hit is not null && ReferenceEquals(hit.Source, id)) return hit.Url;
        // A provider TOKEN resolves to the one file it paints as a single cover (CoverToken.FileIdOf): a spotify:image:
        // token is that id, a cover-less playlist's spotify:mosaic: (the profile view's public playlists) is its LEAD
        // tile — the 2×2 is MosaicTiles'. A bare file id is itself; any other spotify: token has no url.
        ReadOnlySpan<char> file = CoverToken.FileIdOf(id);
        if (file.IsEmpty) return null;
        string url = string.Concat(CdnPrefix.AsSpan(), file);
        s_artUrls[slot] = new ArtUrlEntry(id, url);
        return url;
    }

    const string CdnPrefix = "https://i.scdn.co/image/";

    /// <inheritdoc cref="ArtUrl"/>
    const int ArtUrlCacheSize = 4096;
    static readonly ArtUrlEntry?[] s_artUrls = new ArtUrlEntry?[ArtUrlCacheSize];

    sealed class ArtUrlEntry(string source, string url)
    {
        public readonly string Source = source;
        public readonly string Url = url;
    }

    // ══ 1. THE ART SURFACES ══════════════════════════════════════════════════════════════════════════════════════════
    //
    // The COLOUR half of this (the two grading halves, the tinted placeholder, the bound watch) is `Design.cs`'s §7.
    // These are the ELEMENT recipes over it.

    /// <summary>The cover tile under an art slot's image: a flat, palette-graded placeholder
    /// (<see cref="Design.WatchedPlaceholder"/>) that the image cross-fades in over once decoded, so an art slot reads as
    /// "art coming", never as a hole. It never moves (the owner, 2026-11-15: no pulse anywhere).
    ///
    /// <para>The tile is OPAQUE by construction (the fill forces A = 1): a small thumb often sits over an UNPAINTED chrome
    /// band, which is live Mica, so a see-through placeholder lets the desktop read through and the cover becomes a washed
    /// smear while it loads. The fill is a paint-only bind on the per-key watch signal, so a grading that lands later
    /// repaints exactly this tile and re-renders nothing.</para>
    ///
    /// <para>At or above <see cref="Design.CoverTileKeyedEdge"/> the tile is keyed <c>"shim"</c> and opts out of the
    /// derived skeleton (<c>Skeletonized(false)</c>): inside a pending region it would otherwise map to the deriver's
    /// default BAR, a stray stripe across the cover, while the paired image's own derived placeholder already IS the cover
    /// square, so every loading cover reads the same. One constant key: a recycled row that rebinds to another cover
    /// updates the tile in place, and a tier crossing that resizes it never remounts it (a key is never built from a
    /// size).</para></summary>
    public static Element CoverTile(string? url, float width, float height, float corners)
    {
        var tile = new BoxEl
        {
            Width = width, Height = height, Corners = CornerRadius4.All(corners),
            Fill = Design.WatchedPlaceholder(url),
        };
        if (url is not { Length: > 0 } || MathF.Min(width, height) < Design.CoverTileKeyedEdge) return tile;
        return (tile with { Key = "shim" }).Skeletonized(false);
    }

    /// <summary>The house mark for a cover slot with NO picture (no url at all: a local file with no embedded cover and no folder image, a
    /// track the catalogue gave none): the music note the drag chip's art-less row and the local collection's calm tile already draw, centred
    /// at <see cref="NoArtGlyphShare"/> of the slot's short edge in the tertiary ink. It lies OVER the slot's own placeholder (the
    /// <see cref="CoverTile"/>, a hero's wash), so the slot keeps its size and a cover that lands later fades in over both: nothing moves.
    /// Opted out of the derived skeleton (a pending region's slot is already the cover square). Null below <see cref="NoArtMinEdge"/>.</summary>
    public static BoxEl? NoArtMark(float width, float height)
    {
        float edge = MathF.Min(width, height);
        if (!(edge >= NoArtMinEdge)) return null;
        return new BoxEl
        {
            Key = "noart", Width = width, Height = height, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
            Children = [Ui.Icon(Icons.MusicNote, MathF.Round(edge * NoArtGlyphShare), Tok.TextTertiary)],
        }.Skeletonized(false);
    }

    /// <summary>An art slot whose url is BOUND (a recycled list row: the row's cover follows its data without a re-render): the tile graded by
    /// the url's palette, the image over it, and the no-art mark (<see cref="NoArtMark(float, float)"/>) shown while the url is empty. Every theme's
    /// track-row thumb is this one recipe at its own corners. The url thunk runs in three binds (fill, source, mark): keep it cheap.</summary>
    public static Element BoundArtwork(Func<string?> url, float edge, CornerRadius4 corners, int decodePx)
    {
        var tile = new BoxEl
        {
            Width = edge, Height = edge, Corners = corners,
            Fill = Prop.Of(() =>
            {
                string? u = url();
                if (u is { Length: > 0 }) _ = Wavee.Palette.Watch(u).Value;
                return Design.PlaceholderFor(u);
            }),
        };
        var image = new ImageEl
        {
            Source = Prop.Of(() => url() ?? ""), Fit = ImageFit.Cover, AspectRatio = 1f, DecodePx = decodePx,
            Corners = corners, Placeholder = ColorF.Transparent,
        };
        BoxEl? mark = NoArtMark(edge, edge);
        return new BoxEl
        {
            ZStack = true, Width = edge, Height = edge, ClipToBounds = true, Corners = corners,
            Children = mark is null ? [tile, image] : [tile, image, mark with { Visible = Prop.Of(() => url() is not { Length: > 0 }) }],
        };
    }

    /// <summary>The no-art note's size as a share of the slot's short edge (a third, as the drag chip's 16 on its 40 row reads).</summary>
    public const float NoArtGlyphShare = 0.36f;

    /// <summary>The smallest slot that draws the note (a 12-DIP glyph); smaller slots keep the bare tile.</summary>
    public const float NoArtMinEdge = 32f;

    /// <summary>An ARTWORK slot: a neutral <see cref="CoverTile"/> under the async image, which cross-fades in over
    /// it once decoded. The tile shares ONE decode handle with the image (matched W×H, any aspect).
    ///
    /// <para>DECODE BRANCHES, and all three matter: with <paramref name="decodePx"/> 0 and <paramref name="scale"/> 1
    /// the image decodes at its laid-out DIP size and keeps the slot's aspect; with <paramref name="decodePx"/> &gt; 0
    /// it decodes at that literal as a SQUARE and cover-fits — which is the hand-off path, because a card and a detail
    /// cover that pass the SAME literal resolve to ONE cached texture and neither re-decodes; with a real ambient
    /// <paramref name="scale"/> the budget is routed through <see cref="Design.ImageDecodeScale"/>'s bucket and ceiling.
    /// An unscaled explicit <paramref name="decodePx"/> keeps its EXACT literal, never silently rounded to the 8-px
    /// grid.</para>
    ///
    /// <para><paramref name="keepWhileHidden"/> keeps this image's texture resident while the window is minimized or in the tray:
    /// after five minutes hidden every other cover's texture is released (and restored, inside a held first frame, when the window
    /// returns), but the one or two a hidden window still shows or restores instantly - the player bar's now-playing artwork - are
    /// pinned through <c>ImageEl.KeepWhileHidden</c> and never released.</para>
    ///
    /// <para><paramref name="morphKey"/> tags the image as a shared-element participant. A morph-tagged slot mounts NO
    /// cover-tile sibling (culling only the tagged image must not leave a separate tile painting the old slot behind the
    /// flying overlay) and therefore carries a FROZEN placeholder — the one art path in the app with no live tint. It is
    /// dormant today; if 0.3 ever re-arms the fly, this branch owes itself a watched placeholder.</para>
    ///
    /// <para><paramref name="connect"/> tags the image for the connected NAVIGATION flight (<see cref="Design.MorphKeys.ForUri"/>: a card's
    /// cover flying into its page's hero). Unlike <paramref name="morphKey"/> it keeps the cover tile and the transparent placeholder: the
    /// engine hides the whole slot (the image and the same-sized boxes round it) while the flyer is up, never the image alone.</para></summary>
    public static Element Artwork(string? url, float width, float height, float corners, string? morphKey = null,
                                  int decodePx = 0, float saturation = 1f, float scale = 1f, string? blurHash = null,
                                  bool keepWhileHidden = false, MediaScrim.Crop crop = default, string? connect = null)
    {
        crop = crop.OrCentred;   // a cover crop's focal point (the artist hero's faces, lane B10); centred by default
        if (url is { Length: 0 }) url = null;

        bool scaleRequested = scale > 0f && MathF.Abs(scale - 1f) > 0.01f;
        bool useScaledDecode = decodePx > 0 || scaleRequested;
        int scaledDecodePx = scaleRequested
            ? Design.ImageDecodeScale.For(decodePx > 0 ? decodePx : MathF.Max(width, height), scale)
            : decodePx;

        // The decodePx branch has always cover-fit a SQUARE decode into a possibly non-square slot; the scale-only
        // branch preserves the slot's REAL aspect instead, since nothing asked for a square crop there.
        float aspect = decodePx > 0 ? 1f : width / MathF.Max(1f, height);

        // Unscaled (no explicit decodePx, no ambient scale): dw/dh come from the pure ArtworkDecode helper below —
        // bucketed to the same device-pixel grid a scaled decode would land on (Design.ImageDecodeScale.Bucket,
        // A2/G-259), clamped to the same Ceiling Design.ImageDecodeScale.For applies (Bucket itself has no ceiling
        // clamp; Design.cs is owned by another wave here, so the clamp lives at this call site instead), with dh
        // derived from (dw, aspect) EXACTLY the way the engine's Reconciler.ImageDecodeTarget will once dw is handed
        // to Ui.Image as a DECODE hint rather than a layout extent (see below). Both dw/dh feed the real image's own
        // DecodePx (just past this block).
        int dw, dh;
        if (useScaledDecode) { dw = scaledDecodePx; dh = scaledDecodePx; }
        else { (dw, dh, _) = ArtworkDecode(width, height, 0); }

        // Un-tagged art keeps a TRANSPARENT placeholder because the cover tile below already fills the slot (and
        // carries the tint). A morph participant owns its own placeholder — resolved directly, since it has no sibling
        // to inherit from.
        ColorF placeholder = morphKey is null ? ColorF.Transparent : Design.PlaceholderFor(url);

        // Always the FLUID/responsive overload (Width/Height left NaN, dw carried as the DecodePx hint): the ImageEl
        // itself never claims a layout extent, so the wrapping ZStack BoxEl below — Width = width, Height = height,
        // ClipToBounds — is the ONLY thing that lays the slot out, at the real (un-bucketed) size. Before this fix the
        // unscaled branch called the explicit-W/H overload with the BUCKETED dw/dh as the LAYOUT extent, so a slot
        // whose edge wasn't already a multiple of 8 (e.g. a 28-DIP tile bucketing to 32) laid out past its box and the
        // clip silently cropped the difference — up to 7 DIP, ~12.5% of a 28-DIP tile.
        Element img = url is null
            ? new BoxEl()
            : Ui.Image(url, ImageFit.Cover, aspect, dw, corners, placeholder, blurHash)
                with
                {
                    MorphId = connect ?? morphKey, Saturation = saturation, KeepWhileHidden = keepWhileHidden,
                    FocusX = crop.FocusX, FocusY = crop.FocusY, FocusFrameX = crop.FrameX, FocusFrameY = crop.FrameY,
                };

        // NO url at all is a slot with no picture, not one whose picture is coming: the tile (the morph branch included, since there is no
        // image to fly) and the house no-art note over it. The player bar's thumbnail used to draw NOTHING here for a local file with no cover.
        if (url is null)
            return new BoxEl
            {
                ZStack = true, Width = width, Height = height, ClipToBounds = true,
                Corners = CornerRadius4.All(corners),
                Children = NoArtMark(width, height) is { } mark ? [CoverTile(null, width, height, corners), mark] : [CoverTile(null, width, height, corners)],
            };

        return new BoxEl
        {
            ZStack = true, Width = width, Height = height, ClipToBounds = true,
            Corners = CornerRadius4.All(corners),
            Children = morphKey is null ? [CoverTile(url, width, height, corners), img] : [img],
        };
    }

    /// <summary>The pure decode-size decision behind <see cref="Artwork"/>'s unscaled branch (no explicit
    /// <c>decodePx</c>, no ambient <c>scale</c>): bucket the slot's width edge up to the 8-DIP grid
    /// (<see cref="Design.ImageDecodeScale.Bucket"/>) and clamp it to the same device-pixel
    /// <see cref="Design.ImageDecodeScale.Ceiling"/> that <see cref="Design.ImageDecodeScale.For"/> applies
    /// (<c>Bucket</c> alone has no ceiling clamp — Design.cs is owned by another wave, so the clamp lives here at the
    /// call site), then derive the paired decode height EXACTLY the way the engine's <c>Reconciler.ImageDecodeTarget</c>
    /// will once <c>DecodeW</c> is fed through the fluid <c>Ui.Image(ImageFit, aspect, decodePx, …)</c> overload as a
    /// DECODE hint (layout extent left fluid): <c>h = round(w / aspect)</c>. <paramref name="decodePx"/> &gt; 0 keeps
    /// its caller's EXACT literal (square decode, aspect 1) rather than bucketing it — the same square hand-off the
    /// scaled branch already relies on.
    /// <para>Public, not internal: this assembly has no <c>InternalsVisibleTo</c> (Spotify.Connect.cs, Palette.Host.cs),
    /// so <c>Wavee.Tests</c> can only reach a pure decision like this one through a public surface.</para></summary>
    public static (int DecodeW, int DecodeH, float Aspect) ArtworkDecode(float width, float height, int decodePx)
    {
        float aspect = decodePx > 0 ? 1f : width / MathF.Max(1f, height);
        int dw = decodePx > 0
            ? decodePx
            : Math.Clamp(Design.ImageDecodeScale.Bucket((int)width), Design.ImageDecodeScale.BucketPx, Design.ImageDecodeScale.Ceiling);
        // MIRRORS the engine's own `Reconciler.ImageDecodeTarget` for a fluid box, INCLUDING its degenerate arm: it
        // derives the height from the aspect only when `AspectRatio > 0 && w > 0`, and otherwise falls back to the
        // hint itself. A zero-width slot (a first layout pass, or one of the dynamic-size callers before its parent
        // has measured) makes `aspect` 0 here, and `dw / 0f` is +Infinity — whose float→int conversion is undefined
        // and lands on int.MinValue. Falling back to `dw` keeps this helper and the engine on the SAME (source, W, H)
        // decode key in that frame, which is the whole reason the helper exists.
        int dh = aspect > 0f ? (int)MathF.Round(dw / aspect) : dw;
        return (dw, dh, aspect);
    }

    /// <summary>An <see cref="Artwork"/> whose cover can CHANGE in place and hands over instead of blanking: a detail page's head (a regenerated
    /// Mix lands a new cover under the same page). The cover shown stays put while the new one decodes over it on a transparent placeholder,
    /// then the new one crossfades in on top; only once it is whole does the shown one give way under it. The owner's recording (2026-11-15):
    /// the cover blanked to grey for a frame, then the new one popped in. A first cover (nothing shown yet) arrives as <see cref="Artwork"/>'s
    /// does, over its cover tile. For a slot that never changes art (cards, rows) <see cref="Artwork"/> is the one to use: this keeps a
    /// component and, for the length of a hand-over, a second decoded cover.</summary>
    /// <remarks><paramref name="connect"/>: the shown cover's flight key (<see cref="Artwork"/>'s); the arriving layer is never tagged.</remarks>
    public static Element ArtworkHandOver(string? url, float width, float height, float corners, int decodePx = 0, float saturation = 1f, string? connect = null)
        => Embed.Comp(new HandOverProps(url ?? "", width, height, corners, decodePx, saturation, connect), static () => new CoverHandOver()) with { Key = "art:handover" };

    sealed record HandOverProps(string Url, float Width, float Height, float Corners, int DecodePx, float Saturation, string? Connect);

    /// <summary><see cref="ArtworkHandOver"/>'s two layers: the shown cover under, the arriving one over it while it decodes and fades in. Phase 1:
    /// the arriving cover decodes and reveals (<see cref="HandOverFadeMs"/>); phase 2: the shown layer takes the arriving cover UNDER the
    /// identical top layer, so whatever its own swap does is covered; phase 0: the top layer leaves. No phase ever shows a frame without a whole
    /// cover.</summary>
    sealed class CoverHandOver : Component
    {
        string _shown = "", _top = "";
        bool _mounted, _ready;
        byte _phase;
        readonly Signal<int> _tick = new(0);
        readonly Action _advance;

        public CoverHandOver() => _advance = Advance;

        public override Element Render()
        {
            var p = UseProps<HandOverProps>();
            _ = _tick.Value;
            if (!_mounted) { _mounted = true; _shown = p.Url; }
            else if (p.Url.Length == 0 || _shown.Length == 0 || Design.Reduced)
            {
                // Nothing to hand over from (or to), or reduced motion: the cover swaps as Artwork does.
                _shown = p.Url; _top = ""; _phase = 0;
            }
            else if (!string.Equals(p.Url, _shown, StringComparison.Ordinal) && !string.Equals(p.Url, _top, StringComparison.Ordinal))
            {
                _top = p.Url; _phase = 1;
            }
            else if (string.Equals(p.Url, _shown, StringComparison.Ordinal) && _phase == 1)
            {
                _top = ""; _phase = 0;   // it came back before the hand-over finished
            }

            int dw, dh;
            float aspect;
            if (p.DecodePx > 0) { dw = dh = p.DecodePx; aspect = 1f; }
            else (dw, dh, aspect) = ArtworkDecode(p.Width, p.Height, 0);
            // The arriving cover's load state (the image hook takes no hook cell, so the conditional call is safe; it shares the top image's handle).
            bool ready = _phase == 1 && UseImage(_top, dw, dh).State is FluentGpu.Scene.ImageState.Ready or FluentGpu.Scene.ImageState.Failed;
            _ready = ready;
            float wait = _phase == 1 ? HandOverFadeMs + HandOverSlackMs : HandOverSlackMs;
            UseTimeout(_advance, wait, DepKey.From(_top.GetHashCode(), _phase, ready ? 1 : 0, 0));

            Element bottom = Artwork(_shown.Length > 0 ? _shown : null, p.Width, p.Height, p.Corners, decodePx: p.DecodePx, saturation: p.Saturation,
                                     connect: string.Equals(_shown, p.Url, StringComparison.Ordinal) ? p.Connect : null);
            // The arriving layer fades in as a whole (a cover already decoded elsewhere, the home card's, lands at once and still crossfades), and
            // its image reveals on its own decode inside it.
            Element top = _phase == 0
                ? new BoxEl { Key = "top:none" }
                : new BoxEl
                {
                    Key = "top:" + _top, ZStack = true, Width = p.Width, Height = p.Height, Animate = s_arrive, HitTestVisible = false,
                    Children = [Ui.Image(_top, ImageFit.Cover, aspect, dw, p.Corners, ColorF.Transparent, transition: ImageTransition.Fade(HandOverFadeMs))
                        with { Saturation = p.Saturation }],
                };
            return new BoxEl
            {
                ZStack = true, Width = p.Width, Height = p.Height, ClipToBounds = true, Corners = CornerRadius4.All(p.Corners),
                Children = [bottom, top],
            };
        }

        static readonly LayoutTransition s_arrive = new(TransitionChannels.Opacity, TransitionDynamics.Tween(HandOverFadeMs, Easing.EaseInOut),
            Enter: new EnterExit(Opacity: 0f, Active: true));

        /// <summary>The timer's step: a whole arriving cover moves under (phase 2), then the top layer leaves (phase 0). A fire with nothing due
        /// (the mount's own, or one re-armed by a newer cover) does nothing.</summary>
        void Advance()
        {
            if (_phase == 1 && _ready) { _shown = _top; _phase = 2; _tick.Value = _tick.Peek() + 1; }
            else if (_phase == 2) { _top = ""; _phase = 0; _tick.Value = _tick.Peek() + 1; }
        }
    }

    /// <summary>The arriving cover's crossfade (WinUI ControlNormal), and the slack each hand-over step waits past it.</summary>
    const float HandOverFadeMs = Design.Motion.Standard, HandOverSlackMs = 60f;

    /// <summary>A head TEXT that can change in place (a regenerated Mix's description) hands over instead of snapping: <paramref name="body"/>
    /// is the text for <paramref name="content"/> (its identity: the html, the plain string). On a change the old words fade out where they stand
    /// (<see cref="MotionTokenId.ControlFast"/>), then the new ones fade in, delayed by as much (<see cref="Design.Motion.Standard"/>, decelerate):
    /// in sequence, never two strings over each other (the full-screen player's track swap has the same rule). The stable box eases its height
    /// through real layout (none under reduced motion; the fades stay), so a text that gains or loses a line moves what is under it instead
    /// of stepping it. The first content is born at rest, and a text that appears where there was none keeps its own entrance (no hand-over).</summary>
    public static Element TextHandOver(string content, Element body)
        => Embed.Comp(new TextHandOverProps(content, body), static () => new TextHandOverView());

    sealed record TextHandOverProps(string Content, Element Body);

    sealed class TextHandOverView : Component
    {
        string? _seen;

        public override Element Render()
        {
            var p = UseProps<TextHandOverProps>();
            // Born at rest (the head's own entrance carries the first text); a text replacing another hands over.
            bool swapped = _seen is { Length: > 0 } seen && p.Content.Length > 0 && !string.Equals(seen, p.Content, StringComparison.Ordinal);
            _seen = p.Content;
            var part = new BoxEl
            {
                Key = "headtext:" + p.Content.GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture),
                Direction = 1, MinWidth = 0f,
                Layout = HeadTextSwap(swapped),
                Children = [p.Body],
            };
            return new BoxEl
            {
                Direction = 1, MinWidth = 0f, ClipToBounds = true,
                Layout = Design.Reduced ? null : s_headTextResize,
                Children = [part],
            };
        }
    }

    /// <summary>The head text's swap family: the leaving words' fade, declared so the inspector reads the remount as design.</summary>
    static readonly EnterExit s_headTextFade = SwapFamilies.Declare("Detail.HeadText", new EnterExit(Opacity: 0f, Active: true));

    /// <summary>The head text's swap: the old words out over the fast control token, the new ones in after them.</summary>
    static LayoutTransition HeadTextSwap(bool entering) => new(
        TransitionChannels.Opacity,
        TransitionDynamics.Tween(Design.Motion.Standard, Easing.FluentDecelerate),
        SizeMode.Auto,
        Enter: entering ? new EnterExit(Opacity: 0f, Active: true) with { DelayMs = MotionTok.ControlFast.DurationMs } : default,
        Exit: s_headTextFade,
        ExitDynamics: MotionTok.ControlFast.ToDynamics());

    /// <summary>The head text's height across a hand-over (a line gained or lost): eased through real layout, the content under it riding it.</summary>
    static readonly LayoutTransition s_headTextResize = new(TransitionChannels.Size, TransitionDynamics.Tween(280f, Easing.SmoothOut),
        Size: SizeMode.Reflow, Anchor: SizeAnchor.Leading, Axes: SizeAxes.Height);

    /// <summary>A square cover that FILLS the width its layout hands it (aspect-ratio 1) — for responsive grid cells
    /// whose exact width is not known at template time. Pass <c>Radii.Full</c> for a layout-derived circular tile.
    /// <para>It NEVER mosaics: a fill cell has no known width, so a cover-less container collapses to its FIRST tile and
    /// shows one square. That is a deliberate difference from <see cref="Mosaic"/>, not a gap.</para></summary>
    public static Element ArtworkFill(string? url, float corners, int decodePx = 256, string? blurHash = null,
                                      float aspect = 1f)
        => Ui.Image(url ?? "", ImageFit.Cover, aspect, decodePx, corners, placeholder: (ColorF?)null, blurHash)
            with { Placeholder = Design.WatchedPlaceholder(url) };

    /// <summary>A RESPONSIVE cover: an <see cref="Ui.AspectRatio"/> box (takes the width its layout offers, derives the
    /// height from <paramref name="aspect"/> — CSS <c>aspect-ratio</c>) around ONE fluid <see cref="ImageEl"/> that
    /// grows to fill it. The grid/shelf-cell shape (F5/F1): the cell's exact size is not known at template time, so
    /// neither this nor its caller ever measures a width — the engine's own fit (<c>GridEl.MinColWidth</c>, flex
    /// <c>Grow</c>) decides the cell and this just fills whatever it is handed.
    /// <para>Placeholder is the same watched per-url tint every other art slot in the app uses
    /// (<see cref="Design.WatchedPlaceholder"/>) — no <see cref="CoverTile"/> sibling: the image paints the watched tint
    /// as its own placeholder, one node per cell where <see cref="Artwork"/>'s fixed-size slots stack two.</para>
    /// <para><paramref name="focusY"/> is the cover crop's vertical focal point (0 top … 1 bottom; 0.5 centres, the
    /// engine default): a daylist header whose subject sits high in the frame keeps its subject in a wide slot.</para></summary>
    public static Element Cover(string? url, float aspect, float corner, float decodePx, float focusY = 0.5f)
    {
        if (url is { Length: 0 }) url = null;
        Element img = Ui.Image(url ?? "", ImageFit.Cover, aspect, decodePx, corner, placeholder: (ColorF?)null)
            with { Placeholder = Design.WatchedPlaceholder(url), FocusY = focusY };
        return Ui.AspectRatio(aspect, img);
    }

    /// <summary>A cover that FILLS its box (object-fit: cover), no aspect box — the box's own size decides the crop.
    /// <para>The <see cref="Cover"/> twin for a slot whose SHAPE is the layout's, not the picture's: the daylist card's
    /// art fills the whole card, which is as wide as Home gives it and as tall as its copy, so any ratio this imposed
    /// would fight the card. The image carries NO extent and NO aspect, so it measures nothing and a ZStack parent hands it
    /// the whole box; the wrapper takes <c>Grow 1</c> on a column parent's main axis and <c>AlignSelf Stretch</c> on
    /// its cross axis, with both minimums at 0 so a shrinking row can take it all the way down. Place it in a box that
    /// is itself sized or stretched on both axes; in a content-sized parent it collapses to nothing, by design.</para>
    /// <para>The decode is the square <paramref name="decodePx"/> hint (the box size is not known at request time),
    /// cover-fit into whatever the box becomes. Same watched per-url placeholder and <paramref name="focusY"/>
    /// focal point as <see cref="Cover"/>.</para></summary>
    public static Element CoverFill(string? url, float corner, float decodePx, float focusY = 0.5f)
    {
        if (url is { Length: 0 }) url = null;
        Element img = Ui.Image(url ?? "", ImageFit.Cover, float.NaN, decodePx, corner, placeholder: (ColorF?)null)
            with { Placeholder = Design.WatchedPlaceholder(url), FocusY = focusY };
        return new BoxEl
        {
            ZStack = true, Grow = 1f, AlignSelf = FlexAlign.Stretch, MinWidth = 0f, MinHeight = 0f,
            Children = [img],
        };
    }

    /// <summary>A square PLATE with one centred glyph — the icon stand-in wherever a cover slot has no artwork (a
    /// chart tile's category glyph beside real covers, the listening-history tile's headphones). Sized to the slot it
    /// stands in for (48 beside a 48 <see cref="Artwork"/>), the same <see cref="Radii.Control"/> corner, and
    /// <c>Shrink = 0</c> so a tight row never squashes it.</summary>
    public static Element IconPlate(string glyph, float size, ColorF fill, ColorF ink, float glyphSize = 20f) => new BoxEl
    {
        Width = size, Height = size, Shrink = 0f,
        AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
        Corners = CornerRadius4.All(Radii.Control), Fill = fill,
        Children = [Icon(glyph, glyphSize, ink)],
    };

    /// <summary>The stock <see cref="SettingsCard"/> restyled as a compact TILE: a 48 header-icon slot (an
    /// <see cref="Artwork"/> or an <see cref="IconPlate"/> in <c>HeaderIconElement</c>) 12 DIP from the text, a tighter
    /// (10, 8, 12, 8) padding and the card's own 68 floor. A PROPERTY, like <see cref="SettingsCard.DefaultStyle"/> it
    /// derives from: every colour is a live token read, so a theme flip re-resolves it.
    /// <para>The tile NEVER drops its icon: the stock card's narrow states (wrap under 476, no icon under 286 — WinUI's
    /// settings-page rules) are switched off, because a tile has no content slot to wrap and its art IS the tile. A
    /// 220-DIP grid column is under 286 at almost every 3- and 4-column width, which read as text-only Browse tiles
    /// (the Settings About page opts out the same way).</para></summary>
    public static SettingsCard.Style TileCardStyle => SettingsCard.DefaultStyle with
    {
        HeaderIconSize = 48f,
        HeaderIconMarginRight = 12f,
        Padding = new Edges4(10f, 8f, 12f, 8f),
        MinHeight = SettingsCard.MinHeight,
        WrapThreshold = 0f,
        WrapNoIconThreshold = 0f,
    };

    /// <summary>The tile's parts: header and description each ONE line, ellipsised — a tile row is a fixed-height
    /// grid cell, and the stock card's wrapping text would grow the cell to its longest neighbour — plus the hand on the
    /// card root. A tile is always invokable (it is built with <c>IsClickEnabled</c>), so it wears the cursor the shared
    /// rule gives a clickable, free surface (<see cref="SurfaceRules.Cursor"/>); the stock <c>SettingsCard</c> sets none.
    /// A non-clickable tile would need its own parts (the arrow). Content-independent (reads no signal), so one static
    /// instance serves every tile; the two text parts are <see cref="TextEl"/>s, hence <see cref="TemplateParts.Set{T}"/>
    /// rather than the box indexer.</summary>
    public static readonly TemplateParts TileCardParts = BuildTileCardParts();

    static TemplateParts BuildTileCardParts()
    {
        var parts = new TemplateParts();
        parts.Set<TextEl>(SettingsCard.PartHeader, OneLine);
        parts.Set<TextEl>(SettingsCard.PartDescription, OneLine);
        var hand = SurfaceRules.Cursor(SurfaceRules.Ownership(inSlot: false, hasClick: true));
        parts[SettingsCard.PartRoot] = root => root with { Cursor = hand };
        return parts;

        static TextEl OneLine(TextEl t)
            => t with { Wrap = TextWrap.NoWrap, MaxLines = 1, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f };
    }

    /// <summary>A 2×2 mosaic of FOUR covers at an EXPLICIT size — how a cover-less playlist renders. Each quadrant is
    /// url-keyed, so when the membership changes the changed tile re-decodes and the rest stay.
    /// <para>Fewer than four distinct tiles is the CALLER's branch: show the first as a single cover. A three-tile
    /// mosaic is a broken mosaic.</para></summary>
    public static Element Mosaic(ReadOnlySpan<string> tiles, float width, float height, float corners)
    {
        int cell = (int)(width / 2);
        Element Cell(string u) => new BoxEl
        {
            Grow = 1f, ClipToBounds = true,
            Children = [Ui.Image(u, ImageFit.Cover, 1f, cell, 0f, placeholder: (ColorF?)null)
                            with { Placeholder = Design.WatchedPlaceholder(u) }],
        };
        return new BoxEl
        {
            Width = width, Height = height, ClipToBounds = true, Corners = CornerRadius4.All(corners), Direction = 1,
            Children =
            [
                new BoxEl { Direction = 0, Grow = 1f, Children = [Cell(tiles[0]), Cell(tiles[1])] },
                new BoxEl { Direction = 0, Grow = 1f, Children = [Cell(tiles[2]), Cell(tiles[3])] },
            ],
        };
    }

    // ── the section ornaments ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The section rule's geometry — ONE definition, so a counted page header and the shared shelf header
    /// cannot drift.
    /// <para><see cref="AccentRuleGap"/> is the rule's TOP margin and stacks on top of the header column's own 2-DIP
    /// gap, so it is half of a two-part distance. At 6 that distance was 8 DIP below a 28-DIP line box — far enough that
    /// the mark floated free of the text and read as a separate object, and inside a paged shelf's header row it grew
    /// the row ~10 DIP past the 32-DIP chevrons beside it. At 2 the total is 4: a typographic rule attached to its
    /// title.</para></summary>
    public const float AccentRuleWidth = 20f, AccentRuleHeight = 2f, AccentRuleGap = 2f;

    /// <summary>THE section ornament: a 20 × 2 accent RULE under a section header's text.
    ///
    /// <para>It replaced a 3 × 22 capsule with a 1.5 radius parked to the LEFT of the header — which was, pixel for
    /// pixel, the SELECTION-indicator geometry doing a decorative job. Reusing selection geometry for decoration is the
    /// one thing the accent budget's first hard rule forbids: with it, every artist-page section read as "you are here",
    /// eight times down one page. A horizontal rule UNDER the text cannot be confused for a selection marker, and it is
    /// the older and quieter editorial idiom besides.</para>
    ///
    /// <para><c>AlignSelf.Start</c> is EXPLICIT: in the header's COLUMN the cross axis is horizontal, and a stretched
    /// rule would run the full section width instead of being a 20-DIP mark.</para></summary>
    public static BoxEl AccentRule(ColorF accent) => new()
    {
        Width = AccentRuleWidth, Height = AccentRuleHeight, Shrink = 0f, AlignSelf = FlexAlign.Start,
        Fill = accent, HitTestVisible = false,
        Margin = new Edges4(0f, AccentRuleGap, 0f, 0f),
    };

    /// <summary>A section header: an optional eyebrow, the title, and the <see cref="AccentRule"/> under them. The rule
    /// and the eyebrow take <paramref name="accent"/> — e.g. a lifted cover-extracted colour, so a shelf's rule matches
    /// its content.</summary>
    public static BoxEl AccentHeader(string title, ColorF accent, string? eyebrow = null)
    {
        var head = R.Type.RailHeader(title) with { MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis };
        Element[] lines = eyebrow is { Length: > 0 }
            ? [R.Type.Eyebrow(eyebrow) with { Color = accent, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
               head, AccentRule(accent)]
            : [head, AccentRule(accent)];
        return new BoxEl { Direction = 1, Gap = 2f, MinWidth = 0f, Children = lines };
    }

    /// <summary>A MODULE header — a title, an optional subdued subtitle on the same BASELINE, and an optional trailing
    /// tools slot. No accent bar: the accent-bar variant reads as a REGION marker, which is right for a handful of
    /// distinct page sections and wrong for a dozen stacked modules, where it turns the page into a column of coloured
    /// rules.
    ///
    /// <para>The title carries <c>Grow = 1f</c> and NO <c>Basis</c>. That is not a style choice — a <c>Basis = 0f</c>
    /// here collapsed every header inside a paged shelf to a single ellipsised LETTER: a shelf inserts a custom header
    /// raw into a row whose only growable child is a trailing spacer, and in a definite-width row <c>Basis = 0</c>
    /// suppresses intrinsic width entirely. With Basis left at NaN the intrinsic width is the real text width, and Grow
    /// still lets it fill and ellipsise when the row is genuinely tight.</para></summary>
    public static BoxEl SectionHeader(string title, string? subtitle = null, Element? tools = null)
        => new()
        {
            Direction = 0, Gap = Spacing.M, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Children =
            [
                // Title + subtitle as ONE paragraph so the small run shares the heading's baseline. Shrink, never
                // Grow: a SPACER — not the heading — pushes the tools to the trailing edge, which is what keeps the
                // subtitle sitting right next to the title.
                subtitle is { Length: > 0 } s
                    ? R.Type.ModuleHeader(title, s)
                    : R.Type.ModuleHeader(title) with
                        { Shrink = 1f, MinWidth = 0f, MaxLines = 1, Trim = TextTrim.CharacterEllipsis },
                new BoxEl { Grow = 1f, MinWidth = 0f },
                tools ?? new BoxEl(),
            ],
        };

    /// <summary>Semantic copy protection over full-bleed artist photography. Both axes use exactly FOUR stops — the
    /// recorder's limit, so this is a hard ceiling and not a preference — and both release to alpha 0 at the hero seam.
    ///
    /// <para>The HORIZONTAL arm is the near-opaque left plate (theme-invariant 0.96 / 0.92 / 0.35): the copy column sits
    /// on a real surface and the photography lives in the right half. A softened pass made the plate a whisper in light
    /// themes so the always-on bottom photo fade read as "the" fade; it was restored by explicit ruling. The VERTICAL
    /// arm keeps the softened peaks: it underlays copy stacked at a photo's bottom seam, where a 0.96 band flattened the
    /// image into a painted plate.</para>
    /// <para><paramref name="hold"/> moves the horizontal plate's hold stop (0.30 by default) right, and the 0.35 shoulder keeps its
    /// distance after it: the Classic daylist holds the plate under its whole copy column; the Classic artist hero solves it per photograph
    /// (<see cref="SolveHeroVeilHold"/>). NaN (or a hold left of the default) keeps the default stops. On the VERTICAL arm a finite <paramref name="hold"/> is where the copy
    /// starts (a fraction of the height): the veil reaches its peak there and holds it to the foot.</para>
    /// <para><paramref name="ramp"/> (vertical and held only; NaN = the whole height) confines that ramp to the top <paramref name="ramp"/> DIP of a veil that
    /// covers more than the photograph's band (the Classic daylist's Compact stack, whose art is the whole card's backdrop): <paramref name="hold"/> is then a
    /// fraction of the ramp, the veil climbs from its peak to the copy plate (<see cref="HeroVeilPlate"/>) by the ramp's foot and holds the plate to the
    /// veil's foot, so the copy under the band sits on a real surface with no seam where the band used to end.</para></summary>
    public static GradientSpec ArtistHeroVeil(ColorF accent, bool vertical, float hold = float.NaN, float ramp = float.NaN)
    {
        ColorF layer = Tok.FillLayerDefault;
        var wash = R.Wash;
        float pull = wash.HeroVeilPull;
        ColorF veil = ColorF.Lerp(layer, accent, pull);
        VeilFloor floor = VeilFloor.Of(veil, accent, layer, pull);
        if (vertical && !float.IsNaN(hold))
        {
            // A held vertical veil (the copy over the photograph's lower part): it eases in above the copy and holds its peak from the copy's top
            // to the foot, so the copy's first line (a Verified tick, an eyebrow) never sits on the veil's thin upper ramp.
            float at = Math.Clamp(hold, HeroVeilShoulder, 1f);
            if (ramp > 0f)
                return GradientDown(
                    new GradientStop(0f, veil with { A = 0f }),
                    new GradientStop(at * HeroVeilRampShare, veil with { A = floor.Lift(0.35f) }),
                    new GradientStop(at, veil with { A = floor.Lift(wash.HeroVeilPeak) }),
                    new GradientStop(1f, veil with { A = floor.Lift(HeroVeilPlate) })) with { AxisLengthPx = ramp };
            return GradientDown(
                new GradientStop(0f, veil with { A = 0f }),
                new GradientStop(at * HeroVeilRampShare, veil with { A = floor.Lift(0.35f) }),
                new GradientStop(at, veil with { A = floor.Lift(wash.HeroVeilPeak) }),
                new GradientStop(1f, veil with { A = floor.Lift(wash.HeroVeilPeak) }));
        }
        if (vertical)
        {
            float top = floor.Lift(wash.HeroVeilPeak);
            return GradientDown(
                new GradientStop(0f, veil with { A = 0f }),
                new GradientStop(0.45f, veil with { A = floor.Lift(0.35f) }),
                new GradientStop(0.82f, veil with { A = top }),
                new GradientStop(1f, veil with { A = 0f }));
        }
        float h = HeroVeilHoldOf(hold);
        return GradientRight(
            new GradientStop(0f, veil with { A = floor.Lift(HeroVeilEdge) }),
            new GradientStop(h, veil with { A = floor.Lift(HeroVeilPlate) }),
            new GradientStop(h + HeroVeilShoulder, veil with { A = floor.Lift(HeroVeilShoulderAlpha) }),
            new GradientStop(1f, veil with { A = 0f }));
    }

    /// <summary>The floor a user's colour set (#184) puts under <see cref="ArtistHeroVeil"/>'s stops. The veil's alphas were tuned on the board for the
    /// theme's OWN inks; a set's softer ink (Catppuccin Latte's text is 7 : 1 on its page, Classic's own near-black far more) needs a stronger veil
    /// to read as well. Each stop takes <see cref="ColorScience.PlateAlphaFor"/> for the set's primary and for its secondary ink against the theme's
    /// own inks over the theme's own veil: never below the board's alpha, and with no set on screen the identity (the board's alphas, untouched).</summary>
    readonly struct VeilFloor
    {
        readonly bool _active, _light;
        readonly ColorF _veil, _ownVeil, _ink, _ink2, _ownInk, _ownInk2;

        VeilFloor(ColorF veil, ColorF ownVeil, bool light, ColorF ink, ColorF ink2, ColorF ownInk, ColorF ownInk2)
        {
            _active = true;
            _veil = veil; _ownVeil = ownVeil; _light = light; _ink = ink; _ink2 = ink2; _ownInk = ownInk; _ownInk2 = ownInk2;
        }

        public static VeilFloor Of(ColorF veil, ColorF accent, ColorF layer, float pull)
        {
            if (Wavee.Theming.ThemeHost.OwnTokensUnderColours(Tok.Theme) is not { } own) return default;
            // The theme's own veil: its own layer, pulled toward the same accent (the neutral rung is the layer itself).
            ColorF ownLayer = own.FillLayerDefault;
            ColorF ownVeil = ColorF.Lerp(ownLayer, accent == layer ? ownLayer : accent, pull);
            return new VeilFloor(veil, ownVeil, Tok.Theme == ThemeKind.Light, Tok.TextPrimary, Tok.TextSecondary, own.TextPrimary, own.TextSecondary);
        }

        /// <summary>The board's <paramref name="authored"/> alpha, raised as far as the set's inks need (see the type).</summary>
        public float Lift(float authored)
        {
            if (!_active) return authored;
            return MathF.Max(ColorScience.PlateAlphaFor(_ink, _ownInk, _veil, _ownVeil, _light, authored),
                ColorScience.PlateAlphaFor(_ink2, _ownInk2, _veil, _ownVeil, _light, authored));
        }
    }

    /// <summary>The horizontal veil's alpha at <paramref name="x"/> (a fraction of its width) for <paramref name="hold"/>, clamped as
    /// <see cref="ArtistHeroVeil"/> clamps it: the gradient's own ramp, linear between its stops.</summary>
    public static float HeroVeilAlphaAt(float x, float hold)
    {
        float h = HeroVeilHoldOf(hold), s = h + HeroVeilShoulder;
        if (x <= h) return HeroVeilEdge + (HeroVeilPlate - HeroVeilEdge) * Math.Clamp(x / h, 0f, 1f);
        if (x <= s) return HeroVeilPlate + (HeroVeilShoulderAlpha - HeroVeilPlate) * ((x - h) / HeroVeilShoulder);
        return HeroVeilShoulderAlpha * (1f - Math.Clamp((x - s) / (1f - s), 0f, 1f));
    }

    /// <summary>The horizontal veil's hold for a copy column over a measured photograph (<see cref="MediaScrim"/>'s map): the THINNEST veil
    /// under which the copy's <paramref name="ink"/> reads at body contrast (with the solve's headroom) over the photograph's worst ground in
    /// every strip of the column (<paramref name="left"/>..<paramref name="right"/>, <paramref name="top"/>..<paramref name="bottom"/>, box DIP),
    /// each strip judged at its right edge, where the veil is lightest. It runs from 0.2's stops (the 0.35 shoulder on the column's right
    /// edge, so the hold sits no right of its 0.30 default: the photograph shows behind the copy) to the 0.92 plate held to the column's right
    /// edge (the most this veil gives). The worst ground is the photograph's brightest tenth under light ink and its darkest tenth under dark
    /// ink; the veil is composited over it in sRGB-encoded grey, as the compositor blends.</summary>
    public static float SolveHeroVeilHold(MediaScrim.LumaMap map, float boxW, float boxH, MediaScrim.Crop crop,
                                          float left, float top, float right, float bottom, ColorF ink, ColorF veil)
    {
        float w = MathF.Max(1f, boxW);
        float thick = Math.Clamp(right / w, 0f, 1f), thin = thick - HeroVeilShoulder;
        float veilGrey = MediaScrim.GreyOf(veil);
        float percentile = MediaScrim.GreyOf(ink) > veilGrey ? MediaScrim.Percentile : 1f - MediaScrim.Percentile;
        crop = crop.OrCentred;
        Span<float> grey = stackalloc float[HeroVeilStrips];
        Span<float> at = stackalloc float[HeroVeilStrips];
        float step = MathF.Max(1f, right - left) / HeroVeilStrips;
        for (int i = 0; i < HeroVeilStrips; i++)
        {
            float x0 = left + i * step, x1 = x0 + step;
            grey[i] = MediaScrim.GreyAt(map, MediaScrim.CoverUv(map.Aspect, w, boxH, x0, top, x1, bottom, crop.FocusX, crop.FocusY, crop.FrameX, crop.FrameY), percentile);
            at[i] = x1 / w;
        }
        float need = MediaScrim.NeedBody * MediaScrim.Headroom;
        if (Reads(thin, grey, at, ink, veilGrey, need)) return thin;
        if (!Reads(thick, grey, at, ink, veilGrey, need)) return thick;
        float lo = thin, hi = thick;
        for (int i = 0; i < HeroVeilSolveSteps; i++)
        {
            float mid = (lo + hi) / 2f;
            if (Reads(mid, grey, at, ink, veilGrey, need)) hi = mid; else lo = mid;
        }
        return hi;

        static bool Reads(float hold, ReadOnlySpan<float> grey, ReadOnlySpan<float> at, ColorF ink, float veilGrey, float need)
        {
            for (int i = 0; i < grey.Length; i++)
            {
                float a = HeroVeilAlphaAt(at[i], hold);
                if (MediaScrim.Contrast(ink, a * veilGrey + (1f - a) * grey[i]) < need) return false;
            }
            return true;
        }
    }

    static float HeroVeilHoldOf(float hold) => float.IsNaN(hold) ? HeroVeilHold : Math.Clamp(hold, HeroVeilHold, 1f - HeroVeilShoulder - HeroVeilTail);

    /// <summary>The horizontal veil's default hold stop, the distance from the hold to the 0.35 shoulder, and the least room the
    /// shoulder keeps before the veil's clear edge.</summary>
    const float HeroVeilHold = 0.30f, HeroVeilShoulder = 0.32f, HeroVeilTail = 0.04f;

    /// <summary>The horizontal veil's alpha at its left edge and at its shoulder.</summary>
    const float HeroVeilEdge = 0.96f, HeroVeilShoulderAlpha = 0.35f;

    /// <summary>The strips a solved veil judges its copy column in, and the bisection steps of its solve.</summary>
    const int HeroVeilStrips = 8, HeroVeilSolveSteps = 12;

    /// <summary>The copy plate's alpha: the horizontal veil's hold, and a ramped vertical veil's foot.</summary>
    const float HeroVeilPlate = 0.92f;

    /// <summary>Where a held vertical veil's 0.35 rung sits, as a share of the way to its hold.</summary>
    const float HeroVeilRampShare = 0.55f;

    // ══ 2. SEARCH HIGHLIGHT ══════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The library-search accent pill: [before] [matched run on the selection background] [after]. Shared by
    /// the library rows and the chart grid titles — ONE look.
    ///
    /// <para>TWO ARMS, and the wrapping one is what a grid title uses. <paramref name="maxLines"/> &gt; 1 lets the RUN
    /// ROW wrap — flex wrap, breaking BETWEEN runs, because a paragraph cannot carry the pill: a span paragraph shapes
    /// runs into one flow but has no per-span background fill, so a real paragraph would have to trade the pill for
    /// accent-coloured text.</para>
    ///
    /// <para>A trailing <c>Grow = 1</c> SPACER exists only to push a single-line row's runs left. A wrapping row must
    /// NOT carry one, or flex hands it the rest of line one and every following run breaks early. The wrap arm also
    /// drops <c>ClipToBounds</c>/<c>Basis 0</c> (they would clip the second line away and collapse the basis before wrap
    /// can be measured) and bounds itself with <c>MaxHeight</c> instead — a run ROW has no <c>MaxLines</c> of its own the
    /// way a single text node does.</para>
    ///
    /// <para>NO MATCH (or an out-of-range span) is its own arm: ONE plain ellipsised text node at the caller's
    /// size/weight/colour. No box, no pill, no 6-DIP gap where one used to be.</para></summary>
    public static Element SearchHighlight(string text, int matchStart, int matchLen, float size, ushort weight,
                                          ColorF baseColor, int maxLines = 1)
    {
        int lines = maxLines < 1 ? 1 : maxLines;
        bool wrap = lines > 1;
        if (matchLen <= 0 || matchStart < 0 || matchStart + matchLen > text.Length)
            return new TextEl(text)
            {
                Size = size, Weight = weight, Color = baseColor, MinWidth = 0f,
                Wrap = wrap ? TextWrap.Wrap : TextWrap.NoWrap, MaxLines = lines,
                Trim = TextTrim.CharacterEllipsis,
            };

        // A wrapping row lets the UNMATCHED runs break internally too, so a long tail is not forced to ellipsise just
        // because it could not fit beside the pill. Grow stays OFF when wrapping: a grown run would eat the whole first
        // line and push the pill down on its own.
        Element Seg(string s, bool grow) => new TextEl(s)
        {
            Size = size, Weight = weight, Color = baseColor,
            Grow = wrap ? 0f : (grow ? 1f : 0f), MinWidth = 0f,
            Wrap = wrap ? TextWrap.Wrap : TextWrap.NoWrap, MaxLines = lines, Trim = TextTrim.CharacterEllipsis,
        };

        var kids = new List<Element>(3);
        if (matchStart > 0) kids.Add(Seg(text[..matchStart], false));
        kids.Add(new BoxEl
        {
            Shrink = 0f, Corners = CornerRadius4.All(Radii.Control), Fill = Tok.AccentSelectedTextBackground,
            Padding = new Edges4(3f, 1f, 3f, 1f),
            Children =
            [
                // The inner run is ALWAYS one line: a match never wraps inside its own pill.
                new TextEl(text.Substring(matchStart, matchLen))
                {
                    Size = size, Weight = weight, Color = Tok.TextOnAccentSelectedText,
                    MaxLines = 1, Wrap = TextWrap.NoWrap,
                },
            ],
        });
        int after = matchStart + matchLen;
        if (after < text.Length) kids.Add(Seg(text[after..], true));
        else if (!wrap) kids.Add(new BoxEl { Grow = 1f });
        return new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, MinWidth = 0f,
            Wrap = wrap, Grow = wrap ? 0f : 1f, Basis = wrap ? float.NaN : 0f, ClipToBounds = !wrap,
            MaxHeight = wrap ? lines * LineBoxFor(size) : float.NaN,
            Children = kids.ToArray(),
        };
    }

    /// <summary>The line box a run of <paramref name="size"/> occupies — the engine's own type ladder (14 → 20, 12 →
    /// 16), so the wrap cap matches what the shaper will lay. Anything off the ladder falls back to the WinUI-standard
    /// 1.43 ratio.</summary>
    public static float LineBoxFor(float size) => size switch
    {
        14f => 20f,
        12f => 16f,
        _ => MathF.Ceiling(size * 1.43f),
    };

    // ══ 3. THE NOW-PLAYING EQUALIZER ═════════════════════════════════════════════════════════════════════════════════

    /// <summary>The now-playing equalizer's motion DECISION, split out so it is testable without a window or a GPU:
    /// whether the tick should run at all, and — when it must not because motion is reduced — whether the bars settle
    /// into the "still playing" shape rather than the flat "not playing" rest height.
    ///
    /// <para>Two independent stop conditions compose in <see cref="ShouldTick"/>: the track is paused or hover-paused
    /// (the bars settle FLAT, the pre-existing "not playing" look), or motion is reduced (they settle to a fixed
    /// NON-UNIFORM shape instead, so a reduced-motion user can still tell "is this the one playing" from a mid-list
    /// glance without anything ever looping).</para>
    ///
    /// <para>Minimized / power-suspended is not an input: the engine's interval hook already folds the activation signal
    /// and auto-pauses every interval — this one included — while the window is minimized or power suspended. A window
    /// that is merely COVERED or cloaked (<c>InputHooks.WindowOccluded</c>) is not parked, so that half IS an input
    /// (<paramref name="windowHidden"/>): nobody can see the bars, and each tick is a full-window present.</para>
    ///
    /// <para>A live video, the GPU tier and focus are deliberately NOT inputs (motion policy, 2026-10-03): a visible meter
    /// keeps its rate whatever is playing beside it and whoever has focus; the engine's measured GPU governor and the OS
    /// power cap are the only ceilings.</para></summary>
    public static bool ShouldTick(bool playing, bool hoverPaused, bool reducedMotion, bool windowHidden = false)
        => playing && !hoverPaused && !reducedMotion && !windowHidden;

    /// <inheritdoc cref="ShouldTick"/>
    public static bool ShouldShowStillShape(bool playing, bool reducedMotion) => playing && reducedMotion;

    /// <summary>Bar <paramref name="bar"/>'s loop as the keyframe track its node runs on the render thread (a copy).</summary>
    public static Keyframe[] EqualizerTrack(int bar) => (Keyframe[])EqBar.LoopKeys[bar].Clone();

    /// <summary>Bar <paramref name="bar"/>'s pattern at loop progress <paramref name="u"/> (0..1) — the function its track
    /// evaluates, and the one reduced motion's still shape samples.</summary>
    public static float EqualizerSample(int bar, float u) => EqBar.Sample(EqBar.Patterns[bar], u);

    /// <summary>Three bottom-anchored bars, looping and phase-staggered while PLAYING, settled at a low static height
    /// when paused. Shared by the track rows' number cell and the cards' now-playing overlay.
    ///
    /// <para><paramref name="paused"/> is the row's HOVER signal wherever the bars sit under a hover-opacity reveal:
    /// they are invisible there but would still present a full window 30×/s. Pass the same signal that drives the fade;
    /// do NOT flip <paramref name="playing"/> or a Key on hover.</para></summary>
    public static Element Equalizer(IReadSignal<bool> playing, Func<ColorF> color, float height = 13f,
                                    IReadSignal<bool>? paused = null)
        => Embed.Comp(new EqHostProps(playing, color, height, paused), static () => new EqHost());

    /// <inheritdoc cref="Equalizer(IReadSignal{bool},Func{ColorF},float,IReadSignal{bool})"/>
    public static Element Equalizer(IReadSignal<bool> playing, ColorF color, float height = 13f,
                                    IReadSignal<bool>? paused = null)
        => Equalizer(playing, () => color, height, paused);

    /// <summary>The plain-bool arm for a non-virtualized row. Delegates through a constant signal — SAME host, same
    /// behaviour, no second implementation to keep in sync.</summary>
    public static Element Equalizer(bool playing, ColorF color, float height = 13f, IReadSignal<bool>? paused = null)
        => Equalizer(new ConstBool(playing), () => color, height, paused);

    /// <summary>A non-reactive read signal wrapping a fixed value — the adapter that lets the eager rows drive the SAME
    /// host the bound rows drive off a real per-row signal.</summary>
    readonly struct ConstBool(bool value) : IReadSignal<bool>
    {
        public bool Value => value;
        public bool Peek() => value;
    }

    /// <summary>The <c>playing</c> input of a meter that a card shows only while it relates to what is playing (a bound
    /// <c>Visible = RelatesNow(uri)</c>): playing AND relating, so the meter moves only while it can be seen. Fed the bare
    /// transport signal, every card's hidden meter looped whenever anything played (audit B3bc: the Recents tiles in
    /// <c>loops</c> on Home). Reading <see cref="IReadSignal{T}.Value"/> subscribes the meter to both edges, so a track
    /// change re-renders only the meters whose relation flipped.</summary>
    public static IReadSignal<bool> PlayingWhenRelates(IReadSignal<bool> playing, string uri) => new RelatesPlaying(playing, uri);

    sealed class RelatesPlaying(IReadSignal<bool> playing, string uri) : IReadSignal<bool>
    {
        public bool Value => playing.Value && RelatesNow(uri);
        public bool Peek() => Reactive.Untrack(() => Value);
    }

    sealed record EqHostProps(IReadSignal<bool> Playing, Func<ColorF> Color, float Height, IReadSignal<bool>? Paused);

    /// <summary>What one bar's ScaleY track does: settle at <see cref="EqBarProps.Rest"/> (not playing, or reduced motion's
    /// still shape), loop its pattern, or freeze where it stands (hover-paused under a reveal, or the window covered).</summary>
    enum EqMode : byte { Rest, Loop, Freeze }

    sealed record EqBarProps(int Index, EqMode Mode, float Rest, Func<ColorF> Color, float Height);

    /// <summary>The meter: three bars whose motion runs ON THE RENDER THREAD.
    ///
    /// <para>Each bar's height is one looping <c>ScaleY</c> keyframe track on its own node (the engine's compositor rows,
    /// the marquee's pattern), so a playing meter wakes NO UI frame: the render thread samples the loop at the display
    /// rate, against the present-time clock, and poses whole device pixels of the bar
    /// (<c>snapToDevicePixels</c>, the snap the UI-side ticker used to do itself), so a frame on which no bar crosses a
    /// pixel records and presents nothing. The three tracks are seeded in the same layout pass, so they share one phase.
    /// It replaced a per-frame UI ticker that published a scene for every step (measured: the meter alone held the UI
    /// loop at the display rate).</para>
    ///
    /// <para>The host is PERSISTENT across play↔pause: it reads a SIGNAL and re-seeds the bars' tracks, rather than being
    /// remounted by a Key (the old key flip tore the whole number-cell subtree down on every transition).</para></summary>
    sealed class EqHost : Component
    {
        /// <summary>What the last render drew: what the meter answers while the full-screen stage covers its page (see <see cref="Render"/>).</summary>
        Element? _held;

        public override Element Render()
        {
            var p = UsePropsOrDefault<EqHostProps>();
            if (p is null) return new BoxEl();
            // UNDER THE STAGE: a meter on the main window's page (every one outside the stage's own tree) is covered by the full-screen stage.
            // While it is, the meter answers what it drew last and reads nothing but the cover (Shell.PageShown, the bar's and the rail's
            // gate), so a track change or a play/pause behind the stage re-renders and re-seeds no meter; the close re-renders it on its
            // first frame, current at once (the hooks this skips keep their state: they are keyed by call site).
            bool onStage = UseContext(Stage.StageContext) is not null;
            if (_held is { } held && !onStage && !Shell.PageShown.Value) return held;
            bool animate = p.Playing.Value;           // subscribe — a bound row's play↔pause flip re-renders THIS host in place
            bool paused = p.Paused?.Value ?? false;   // subscribe — pause without a remount
            bool reduced = Design.Reduced;            // a VALUE, never a hook branch
            bool hidden = UseContext(InputHooks.Current).WindowOccluded?.Value ?? false;   // subscribe — covered/cloaked: no motion (F240)

            // A settled, NON-UNIFORM shape states "this is playing" under reduced motion without ever looping — flat 0.4
            // bars would read identically to the not-playing rest, and looping is exactly the continuous motion reduced
            // motion asks the app not to run. Hover-paused or covered, a looping meter FREEZES where it stands: nobody
            // sees it move (a reveal fades it out / the window is covered), and it resumes the loop when that ends.
            bool still = ShouldShowStillShape(animate, reduced);
            bool moving = animate && !still;
            EqMode mode = !moving ? EqMode.Rest : ShouldTick(animate, paused, reduced, hidden) ? EqMode.Loop : EqMode.Freeze;
            Element Bar(int i) => Embed.Comp(new EqBarProps(i, mode, still ? EqBar.Sample(EqBar.Patterns[i], 0.3f) : EqBar.RestScale,
                p.Color, p.Height), static () => new EqBar());

            // A REPAINT BOUNDARY while the meter moves: its own small slice, so a bar step re-rasters a surface the size of
            // the meter, never the 1024x512 tile of the row / list / card it sits in (measured: every step re-rastered the
            // sidebar's and the track list's tiles, ~2 tiles per frame at the display rate). The same pixels: the slice is
            // composited in the paint order the inline bars had. Off when the bars stand still (not playing, reduced
            // motion), so a static meter spends nothing of the engine's effect-slice budget.
            return _held = new BoxEl
            {
                Direction = 0, AlignItems = FlexAlign.End, Justify = FlexJustify.Center, Gap = 2f, Height = p.Height,
                RepaintBoundary = moving,
                Children = [Bar(0), Bar(1), Bar(2)],
            };
        }
    }

    /// <summary>A self-paced clock's PER-FRAME tick: a <c>FrameClock.Tick</c> subscriber that runs <paramref name="tick"/>
    /// once per produced frame, untracked, and never re-renders. Its subscription IS the request for frames, so the owner
    /// mounts it ONLY while its clock runs — an unmounted ticker is no wake reason and the loop can idle (the lyrics
    /// <c>Stepper</c>'s pattern, shared). The eager mount run only subscribes and every tick comes from a later frame's
    /// flush — never inside the owner's render, which is the G-259 lost wakeup (see <c>Lyrics.Ticker</c>).
    /// <para>Replaced the fixed-rate <c>UseInterval</c> clocks (the deck, the stage visualizer, the stage caption): a timer
    /// samples continuous motion at its own rate whatever the panel does; this runs at the display rate, and the host's
    /// one power ceiling (<c>AppHost.PowerCapFps</c>) still reaches it. Subclass it per clock so the <c>[wake]</c> census
    /// names the owner (<c>pollersSeen=</c> prints the component type).</para>
    /// <para><paramref name="paceable"/>: subscribe <c>FrameClock.PaceableTick</c> instead — the twin the adaptive GPU
    /// governor may pace on a weak or hot GPU. For decorative per-frame motion (the stage visualizer and its faces' sims),
    /// never for a clock the user reads (a karaoke wipe, a seek).</para></summary>
    public class FrameTicker(Action tick, bool paceable = false) : Component
    {
        bool _subscribed;

        public override Element Render()
        {
            var active = UseIsActive();
            var frame = UseContextSignal(paceable ? FrameClock.PaceableTick : FrameClock.Tick);
            UseSignalEffect(() =>
            {
                // Parked (a hidden KeepAlive pane, a minimized or suspended window): read ONLY the activation, so there is
                // no frame subscription and no wake — the pause UseInterval used to give these clocks for free. The park
                // drops the subscription, so the first run after a reactivation only re-subscribes: ticking there would
                // run inline with the stale frame time from before the park.
                if (!active.Value) { _subscribed = false; return; }
                _ = frame.Value;                                            // the subscription is the request for frames
                if (!_subscribed) { _subscribed = true; return; }           // the first subscribing run: subscribe, never tick
                Reactive.Untrack(tick);
            });
            return new BoxEl { HitTestVisible = false, Width = 0f, Height = 0f };
        }
    }

    /// <summary>One bar: a bottom-anchored rounded rect whose height is its node's <c>ScaleY</c> track (see
    /// <see cref="EqHost"/>). The track is re-seeded only on a mode (or rest-shape) edge or a keep-alive reactivation,
    /// never per frame.</summary>
    sealed class EqBar : Component
    {
        const float LoopMs = 850f;
        internal const float RestScale = 0.4f;

        internal static readonly float[][] Patterns =
        [
            [0.35f, 0.95f, 0.45f, 1.00f, 0.35f],
            [0.85f, 0.40f, 1.00f, 0.55f, 0.85f],
            [0.50f, 1.00f, 0.35f, 0.80f, 0.50f],
        ];

        // Each pattern as an evenly spaced linear track (keys at 0, ¼, ½, ¾, 1): the same function Sample evaluates.
        internal static readonly Keyframe[][] LoopKeys = [Track(Patterns[0]), Track(Patterns[1]), Track(Patterns[2])];

        static Keyframe[] Track(float[] values)
        {
            var keys = new Keyframe[values.Length];
            for (int i = 0; i < values.Length; i++) keys[i] = new Keyframe(i / (float)(values.Length - 1), values[i], Easing.Linear);
            return keys;
        }

        /// <summary>A pattern sampled at loop progress <paramref name="u"/> (0..1): linear between its five evenly spaced keys.</summary>
        internal static float Sample(float[] keys, float u)
        {
            float t = u * 4f;
            int i = (int)MathF.Floor(t);
            if (i >= 4) return keys[4];
            float f = t - i;
            return keys[i] + (keys[i + 1] - keys[i]) * f;
        }

        public override Element Render()
        {
            var p = UsePropsOrDefault<EqBarProps>();
            if (p is null) return new BoxEl();
            int index = p.Index;
            EqMode mode = p.Mode;
            float rest = p.Rest;
            bool moving = mode != EqMode.Rest;
            // The loop is seeded ONCE per entry into motion (the three bars in the same layout pass, so they share a phase);
            // Rest settles the exact authored scale (a 1 ms constant track: it lands on its value and frees itself).
            void Seed()
            {
                if (Context.Anim is not { } anim || Context.HostNode.IsNull) return;
                NodeHandle node = Context.HostNode;
                if (moving) anim.Keyframes(node, AnimChannel.ScaleY, LoopKeys[index], LoopMs, loop: true, snapToDevicePixels: true);
                else anim.Keyframes(node, AnimChannel.ScaleY, [new(0f, rest, Easing.Linear), new(1f, rest, Easing.Linear)], 1f);
            }
            UseLayoutEffect(Seed, DepKey.From(moving ? 1f : 0f, rest));
            // A keep-alive reactivation re-seeds: the render thread's loop track may have been dropped while the page was
            // parked (the engine's structural snap now spares loop rows, so this is the belt). A park defers the render, so
            // no DepKey can see it: the activation edge itself is the trigger. A frozen meter is only re-held: re-seeding it
            // would restart the loop at frame 0 and step the bar back from the pose it was frozen at.
            UseActivation(onActivated: () =>
            {
                if (mode != EqMode.Freeze) Seed();
                if (moving && Context.Anim is { } anim && !Context.HostNode.IsNull)
                    anim.SetHeld(Context.HostNode, AnimChannel.ScaleY, mode == EqMode.Freeze);
            });
            // Freeze HOLDS the running loop in place (AnimEngine.SetHeld): the render thread keeps the pixel it last posed —
            // the one on screen — and a release resumes at the phase the loop's clock has reached, as the per-frame ticker
            // did (its phase was the wall clock since play). No re-seed, so neither edge can step a bar back or restart it.
            UseLayoutEffect(() =>
            {
                if (moving && Context.Anim is { } anim && !Context.HostNode.IsNull)
                    anim.SetHeld(Context.HostNode, AnimChannel.ScaleY, mode == EqMode.Freeze);
            }, DepKey.From((float)mode));
            return new BoxEl
            {
                Width = 2.5f, Height = p.Height, Corners = CornerRadius4.All(1.25f), Fill = p.Color(),
                AlignSelf = FlexAlign.End, TransformOriginY = 1f,
                // The authored rest pose, so the mount frame already stands at it before the track is seeded.
                Transform = Affine2D.Scale(1f, rest),
            };
        }
    }

    // ══ 4. THE LIBRARY AFFORDANCES ═══════════════════════════════════════════════════════════════════════════════════
    //
    // All three read the live saved-set through the ONE seam, so they re-skin the instant the optimistic flip lands and
    // survive a restart. They render NOTHING when no seam is connected — the affordance is GATED on the declared
    // capability, never hardcoded.
    //
    // PROPS FREEZE AT MOUNT: every one of these takes its uri as a constructor field, so EVERY call site must key the
    // embed on that uri (`Key = "save:" + uri`). A recycled row that did not would keep toggling the FIRST row's track.

    /// <summary>A like / save HEART — filled (accent) when the uri is saved, outline otherwise. Tracks (like) and albums
    /// (save).
    /// <para><see cref="Accent"/> is a THUNK, not a value: a detail hero derives its accent from art that lands AFTER
    /// the page mounts, and reading it inside Render subscribes — so the heart re-tints when the palette arrives instead
    /// of staying frozen at the mount-time default. Null falls back to the page's ambient accent, then to the semantic
    /// token.</para></summary>
    public sealed class SaveButton : Component
    {
        public required string Uri { get; init; }
        /// <summary>Display-only: names the item in the notification-centre activity entry.</summary>
        public string? Name { get; init; }
        public float Glyph { get; init; } = 16f;
        /// <summary>Workstream B: the new grammar's box is 32 (<see cref="Controls.ButtonHeight"/>), not the old
        /// 40-circle FAB — <see cref="Radii.ControlAll"/> below is the matching r4 plate, not a circle.</summary>
        public float Box { get; init; } = ButtonHeight;
        /// <inheritdoc cref="SaveButton"/>
        public Func<ColorF>? Accent { get; init; }
        /// <summary>The unsaved heart's ink (null: the secondary text ink); a thunk like <see cref="Accent"/> (a heart over a canvas takes the
        /// media scope's).</summary>
        public Func<ColorF>? Rest { get; init; }

        public override Element Render()
        {
            var lib = Library;
            var ctx = UseContext(Design.AccentCtx.Slot);
            if (lib is null) return new BoxEl();                 // no mutation source → no affordance
            bool saved = lib.IsSaved(Uri);                       // subscribe → re-skin on any saved-set change
            ColorF ink = Accent?.Invoke() ?? (ctx is { } a ? a.Value.Ink : Tok.AccentTextPrimary);
            ColorF rest = Rest?.Invoke() ?? Tok.TextSecondary;
            return new BoxEl
            {
                Width = Box, Height = Box, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                Corners = Radii.ControlAll,
                HoverScale = R.Motion.ScaleEmphatic.Hover, PressScale = R.Motion.ScaleEmphatic.Press,
                Role = AutomationRole.Button,
                OnClick = () => lib.ToggleSaved(Uri, Name),
                Children = [Icon(saved ? Icons.HeartFill : Icons.Heart, Glyph, saved ? ink : rest)],
            }.Interactive(Interaction.Subtle);
        }
    }

    /// <summary>Pre-save / Pre-saved — the heart for something that is not out yet. Takes EITHER uri kind and resolves
    /// the prerelease entity itself, because that is the only entity the collection write accepts and a card usually
    /// only knows the album. Renders nothing until it resolves, nothing when no mutation source is connected, and
    /// nothing when the release has already dropped.
    ///
    /// <para>Workstream B: the resolve stays here (the one thing this wrapper owns — the album→prerelease hop), but the
    /// AFFORDANCE itself is <see cref="FollowToggle"/> with <see cref="FollowVerb.PreSave"/> — the release-masthead no
    /// longer wears its own bespoke two-state pill, it wears the same toggle every Follow surface does.</para></summary>
    public sealed class PreSaveButton : Component
    {
        /// <summary>Either scheme: the album uri a card holds, or the prerelease uri the write needs.</summary>
        public required string Uri { get; init; }
        public string? Name { get; init; }
        /// <inheritdoc cref="SaveButton.Accent"/>
        public Func<ColorF>? Accent { get; init; }

        public override Element Render()
        {
            // Hooks first and UNCONDITIONALLY — every early return below is after the last hook call.
            bool direct = Uri.StartsWith("spotify:prerelease:", StringComparison.Ordinal);
            var resolved = UseResource(
                ct => direct || PreSave is null
                    ? System.Threading.Tasks.Task.FromResult<string?>(null)
                    : PreSave(Uri, ct),
                (string?)null, Uri).Loadable.Value.Value;

            string? target = direct ? Uri : resolved;
            if (Library is null) return new BoxEl();                          // capability gate
            if (target is not { Length: > 0 }) return new BoxEl();            // resolving, unresolvable, or already out

            // Keyed on the RESOLVED target: FollowToggle's uri freezes at mount, and the resolve above can still be
            // in flight on the first render (target null → this whole branch skipped, so no premature mount happens
            // on the direct-prerelease-uri path either — that arm never resolves, it just renders immediately).
            string t = target;
            return Embed.Comp(() => new FollowToggle { Uri = t, Name = Name, Verb = FollowVerb.PreSave, Accent = Accent })
                with { Key = "presave-toggle:" + t };
        }
    }

    /// <summary>Which pair of words a <see cref="FollowToggle"/> speaks — the "save" verb differs between an ordinary
    /// entity (artist, playlist) and a release that has not dropped yet.</summary>
    public enum FollowVerb : byte { Follow, PreSave }

    /// <summary>THE Follow / Pre-save toggle (Workstream B) — a stock <c>ToggleButton</c> tinted by the PAGE accent,
    /// replacing the old Follow pill and the old <see cref="PreSaveButton"/> pill. 32/r4, a glyph that swaps on the
    /// checked edge (<see cref="Glyph"/>: the person for Follow, the heart for Pre-save) and pops on a USER click only (never on a
    /// data-driven load — <see cref="ToggleButton.Controlled"/>'s own <c>userFlip</c> bookkeeping), a checked-label
    /// swap ("Follow" → "Following"/"Pre-save" → "Pre-saved") and a root reflow to match. See the plan's state table
    /// (`docs/plans/wavee/home-redesign-implementation.md` Workstream B) for the tint ramp; <see cref="ButtonRules.FollowStyle"/>
    /// is where that table lives as code.</summary>
    public sealed class FollowToggle : Component
    {
        public required string Uri { get; init; }
        public string? Name { get; init; }
        public FollowVerb Verb { get; init; } = FollowVerb.Follow;
        /// <summary>An explicit accent override (the release-masthead's pre-save flow already resolved one before this
        /// mounts). Null reads the PAGE accent off <see cref="Design.AccentCtx"/>, falling back to the semantic token
        /// — the plan's "A = page accent, else Tok.AccentDefault".</summary>
        public Func<ColorF>? Accent { get; init; }
        /// <summary>The toggle's control size: the stock 32 (<see cref="ControlSize.Medium"/>), or the 40-tall Compact target (<see cref="ControlSize.Large"/>, TC6).</summary>
        public ControlSize Size { get; init; } = ControlSize.Medium;
        /// <summary>A surface's last word on the style (the stage's arm ink over the art); null keeps the stock ramp.</summary>
        public Func<ToggleButton.Style, ToggleButton.Style>? Restyle { get; init; }

        public override Element Render()
        {
            // Hooks first and unconditionally, same discipline as SaveButton/PreSaveButton above.
            var ctx = UseContext(Design.AccentCtx.Slot);
            var lib = Library;
            if (lib is null) return new BoxEl();                 // capability gate

            bool on = lib.IsSaved(Uri);                          // subscribe → re-skin on any saved-set change
            ColorF a = Accent?.Invoke() ?? (ctx is { } page ? page.Value.Fill : Tok.AccentDefault);
            bool light = R.IsLight;

            return ToggleButton.Controlled(Label(Verb, false), on, _ => lib.ToggleSaved(Uri, Name),
                glyph: Glyph(Verb, false), checkedGlyph: Glyph(Verb, true), checkedLabel: Label(Verb, true),
                style: Restyled(Sized(ButtonRules.FollowStyle(a, light), Size)), parts: RootNoShrink);
        }

        ToggleButton.Style Restyled(ToggleButton.Style style) => Restyle is { } restyle ? restyle(style) : style;

        /// <summary>The style at a control size: the size's height and padding over the stock ramp (Medium is the ramp as it is).</summary>
        static ToggleButton.Style Sized(ToggleButton.Style style, ControlSize size)
        {
            if (size == ControlSize.Medium) return style;
            var m = ControlMetrics.For(size);
            return style with { MinHeight = m.MinHeight, Padding = m.Padding };
        }

        static string Label(FollowVerb verb, bool on) => Loc.Get(verb switch
        {
            FollowVerb.PreSave => on ? Strings.Detail.PreSaved : Strings.Detail.PreSave,
            _ => on ? Strings.Artist.Following : Strings.Artist.Follow,
        });

        /// <summary>The toggle's glyph. Following someone is not liking something (tuned Classic D21, owner Q38): Follow wears
        /// a person, "add" at rest and the plain person once followed, so it never reads as the Like heart beside it.
        /// Pre-save is a save, so it keeps the heart.</summary>
        public static string Glyph(FollowVerb verb, bool on) => verb switch
        {
            FollowVerb.PreSave => on ? Icons.HeartFill : Icons.Heart,
            _ => on ? Icons.Contact : SegoeGlyphs.AddFriend,
        };

        /// <summary>The skeleton SHAPE the deriver walks: the real toggle at rest (unchecked, the semantic accent),
        /// off the live theme, so it shimmers as itself rather than a stretched default bar.</summary>
        public static Element SkeletonShape(FollowVerb verb = FollowVerb.Follow) => ToggleButton.Controlled(
            Label(verb, false), false, static _ => { }, glyph: Glyph(verb, false),
            style: ButtonRules.FollowStyle(Tok.AccentDefault, R.IsLight), parts: RootNoShrink);
    }

    /// <summary>The same follow toggle as a plateless TEXT ACTION, for the sticky context band — which has no plates in
    /// it at all, so the capsule above cannot go there. Same seam, same handler, same words; ON is accent INK instead of
    /// an accent border.</summary>
    public sealed class FollowTextAction : Component
    {
        public required string Uri { get; init; }
        public string? Name { get; init; }
        /// <summary>The band's own action height, supplied by owner M's context-band layout (A1 keeps that arithmetic
        /// out of this file).</summary>
        public float Height { get; init; } = 32f;
        /// <inheritdoc cref="Height"/>
        public float PadX { get; init; } = 10f;

        public override Element Render()
        {
            var lib = Library;
            if (lib is null) return new BoxEl();
            bool following = lib.IsSaved(Uri);
            return TextAction(Loc.Get(following ? Strings.Artist.Following : Strings.Artist.Follow),
                              () => lib.ToggleSaved(Uri, Name), toggledOn: following,
                              height: Height, padX: PadX);
        }
    }

    // ══ 5. THE SMALL ROW PRIMITIVES ══════════════════════════════════════════════════════════════════════════════════

    /// <summary>The "E"'s share of its badge, and the text floor it never drops under (the lint's type floor).</summary>
    public const float ExplicitLetterShare = 0.68f, ExplicitLetterFloor = 11f;

    /// <summary>The EXPLICIT badge: a 16 × 16 rounded square carrying an "E". Not a glyph and not a letter in the title
    /// — a mark, so it survives every locale and never joins the text run's shaping. The letter is the badge's
    /// <see cref="ExplicitLetterShare"/>, never under <see cref="ExplicitLetterFloor"/>: a smaller badge asked for grows
    /// to keep that share (14 → 16), so the "E" stays centred in it.</summary>
    public static BoxEl ExplicitBadge(float size = 16f, ColorF? ink = null)
    {
        float letter = MathF.Max(size * ExplicitLetterShare, ExplicitLetterFloor);
        float box = MathF.Max(size, MathF.Round(letter / ExplicitLetterShare));
        return new BoxEl
        {
            Width = box, Height = box, Shrink = 0f,
            AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Corners = CornerRadius4.All(2f), Fill = ink ?? Tok.TextTertiary,
            Children = [new TextEl("E") { Size = letter, Weight = 700, Color = Tok.TextInverse }],
        };
    }

    /// <summary>The overflow "…" — the STANDARD 32 × 32 icon button, and the one affordance that must not be
    /// invisible.
    /// <para><see cref="MoreRestOpacity"/> is 0.45 and it is the reported middle: 0 is undiscoverable (the defect this
    /// answers) and 1 is a real scanning cost on a 1,500-row list.</para>
    /// <para><c>BlocksDragArm</c>: forget it here and the "…" stops working the moment the row becomes a drag
    /// source.</para></summary>
    public const float MoreRestOpacity = 0.45f;

    /// <inheritdoc cref="MoreRestOpacity"/>
    public static BoxEl MoreButton(Action? onClick, bool requestsContext = true, float restOpacity = MoreRestOpacity)
        => IconAction(Icons.More, onClick, requestsContext) with
        {
            Opacity = restOpacity, HoverOpacity = 1f, BlocksDragArm = true,
        };

    /// <summary>A small element with a HANDLER in it (a row's ✕, a trailing toggle) that a <see cref="CardData"/> slot or other re-pushed
    /// props carry, built by a STATIC <paramref name="build"/> from <paramref name="data"/> inside a component keyed by that data. Built
    /// inline, its closure (and any children array) made every push unequal, so the surface it sat in re-rendered on every parent
    /// render: the queue rows' ✕ re-rendered all 52-130 queue surfaces per track-table publication (2026-10-21). Here an equal
    /// <paramref name="data"/> is an equal element. <paramref name="build"/> must be a <c>static</c> lambda (one cached delegate): a
    /// capturing one is a new delegate per call and every push is unequal again (the safe direction: it re-renders, as before). The
    /// component re-renders on a theme change like any other, so the tokens it reads stay live.</summary>
    public static Element FromData<T>(T data, Func<T, Element> build) where T : IEquatable<T>
        => Embed.Comp(new FromDataProps<T>(data, build), static () => new FromDataHost<T>());

    sealed record FromDataProps<T>(T Data, Func<T, Element> Build) where T : IEquatable<T>;

    sealed class FromDataHost<T> : Component where T : IEquatable<T>
    {
        public override Element Render()
        {
            var p = UseProps<FromDataProps<T>>();
            return p.Build(p.Data);
        }
    }

    // ══ 6. THE SWIPE BELT (touch only) ═══════════════════════════════════════════════════════════════════════════════

    /// <summary>Is a touch swipe belt worth putting in the tree at all?
    ///
    /// <para>The belt is TOUCH-ONLY, so until a finger actually arrives every row's swipe control is inert weight — and
    /// it is not cheap weight: its props record carries the freshly-built row element, so the equality gate can never
    /// coalesce and the control re-renders 1:1 with every virtualized recycle (29-84 per scroll flush, measured) for
    /// something that cannot activate. TWO conditions gate it, cheapest first: the machine must HAVE a digitizer, and
    /// this session must have actually SEEN a touch contact. The second is what matters on a touch-capable laptop driven
    /// by mouse and trackpad, where the digitizer probe alone says "yes" forever and nothing ever pans.</para>
    ///
    /// <para>Reading it SUBSCRIBES the calling row render, so the first finger-down anywhere in the app re-renders the
    /// lists once and every row grows its wrapper from then on. Skipping the wrapper is look-identical — an untouchable
    /// touch-only swipe reveals nothing.</para>
    ///
    /// <para>The digitizer probe itself is `Platform.cs`'s (owner S, the Win32 seam) and fails SAFE: a probe error
    /// assumes touch is present, because dropping the belt is worse than carrying it.</para></summary>
    public static bool SwipeArmed => TouchCapable() && InputDispatcher.TouchObserved.Value;

    /// <summary>The digitizer probe, installed by `Platform.Host.cs`. Absent ⇒ assume touch IS present, which keeps the
    /// belt in the tree rather than silently deleting a gesture.</summary>
    public static Func<bool> TouchCapable { get; set; } = static () => true;

    // ══ 7. THE SELECTION BAR ═════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The command lane's fit tier from its MEASURED width: 0 = labels, 1 = glyphs, 2 = essentials only.
    /// <para>Measured, never inferred from the window: the bar lives inside a detail table whose own width is the rail's
    /// and the page's, so a window-width breakpoint would collapse the labels on a wide window with an open rail and
    /// keep them on a narrow one with none.</para></summary>
    public static int SelectionFitFor(float width) => width >= 760f ? 0 : width >= 390f ? 1 : 2;

    /// <summary>The contextual selection bar's CHROME and its fit-tier plumbing. The commands themselves are the
    /// caller's (owner M composes them from owner I's action table), because a shared control must not know what a track
    /// verb is.
    ///
    /// <para>It SELF-MEASURES the command lane and reads the count in the SAME render that builds the labels — never
    /// through a frozen responsive closure, which is what once left "1 selected" beside "Play 4 next".</para>
    ///
    /// <para><paramref name="standalone"/> is the overlay projection for a surface that has no persistent command bar of
    /// its own: the same content inside a floating acrylic card docked to the bottom of the list.</para></summary>
    public static Element SelectionBar(int count, Func<int, Element> commands, bool standalone = false,
                                       float? bottomPadding = null, int minCount = 1)
        => Embed.Comp(new SelectionBarProps(count, commands, standalone, bottomPadding ?? Spacing.XL, minCount),
                      static () => new SelectionBarHost());

    sealed record SelectionBarProps(int Count, Func<int, Element> Commands, bool Standalone, float BottomPadding,
                                    int MinCount);

    sealed class SelectionBarHost : Component
    {
        readonly Signal<float> _laneW = new(0f);

        public override Element Render()
        {
            var p = UsePropsOrDefault<SelectionBarProps>();
            if (p is null || p.Count < p.MinCount) return new BoxEl();

            float lane = _laneW.Value;
            // 720 is the "before the first measure" stand-in: the LABEL tier, because a bar that starts at essentials
            // and grows to labels on its second frame reads as a glitch, while one that starts at labels and tightens
            // reads as a fit.
            float effective = lane > 0.5f ? lane : 720f;

            var fit = OverlayFit.Layout.Selection;
            Element content = new BoxEl
            {
                Direction = 1, Grow = 1f, MinWidth = 0f, MinHeight = fit.MinHeight,
                OnBoundsChanged = r =>
                {
                    if (r.W > 0f && MathF.Abs(r.W - _laneW.Peek()) > 0.5f) _laneW.Value = r.W;
                },
                Children = [p.Commands(SelectionFitFor(effective))],
            };
            if (!p.Standalone) return content;

            return new BoxEl
            {
                Direction = 1, Grow = 1f, HitTestPassThrough = true,
                AlignItems = FlexAlign.Center, Justify = FlexJustify.End,
                Padding = new Edges4(fit.SideInset ?? Spacing.L, 0f, fit.SideInset ?? Spacing.L, p.BottomPadding),
                Children =
                [
                    new BoxEl
                    {
                        Direction = 1, MinWidth = 0f,
                        Padding = fit.Padding,
                        Corners = CornerRadius4.All(Radii.Card),
                        Acrylic = Tok.AcrylicFlyout,
                        BorderWidth = 1f, BorderColor = Tok.StrokeFlyoutDefault,
                        Shadow = Elevation.Flyout,
                        Children = [content],
                    },
                ],
            };
        }
    }

    // ══ 8. THE VACANCY GRAMMAR ═══════════════════════════════════════════════════════════════════════════════════════
    //
    // FOUR VOICES × TWO SCALES = eight shapes, from ONE builder — and never eight builders, which is the shape that
    // drifted the first time (three types with three glyph sizes, three gaps and three heading rungs across six
    // surfaces).
    //
    // THE GRAMMAR, three parts in this order and nothing else:
    //   1. A display-face HEADLINE. Big type IS the empty state: it turns a hole in the page into a deliberate, composed
    //      thing. Page scale is the 28/36 page hero; RAIL scale is the 20/28 subtitle rung, because 28/36 wraps to three
    //      ragged lines at 240 DIP, which is not big type, it is a paragraph.
    //   2. ONE optional CAPTION line — what to do about it, in one sentence, at the metadata rung.
    //   3. AT MOST ONE QUIET action — the stock STANDARD button, never the accent one. This is the accent budget made
    //      structural: an empty page's "Browse" is a recovery route, not the app's most important verb, and accenting it
    //      meant an empty library shouted louder than a full one.
    //
    // NO GLYPH. A decorative pictogram above a heading adds no information the heading does not already carry, and it
    // was the part every rogue copy diverged on first.

    /// <summary>Which sentence a vacancy is speaking.</summary>
    public enum VacancyVoice
    {
        /// <summary>"There is nothing here yet." The steady state of a real, loaded, empty surface.</summary>
        Empty,
        /// <summary>"Something went wrong." An empty state WITH a reason; the technical detail goes to the log.</summary>
        Error,
        /// <summary>"You're offline." Degrade to cached content rather than blanking the surface.</summary>
        Offline,
        /// <summary>"Nothing matched." A filter or a query narrowed a non-empty surface to nothing — which is NOT the
        /// same sentence as <see cref="Empty"/>, because the remedy is to change the query, not to add content.</summary>
        NoMatch,
    }

    /// <summary>PAGE scale, or the RAIL scale for anything under ~340 DIP.</summary>
    public enum VacancyScale { Page, Compact }

    /// <summary>THE vacancy — every "there is nothing to show" surface in the app, at one of eight shapes. The app has
    /// no second way to say it.
    /// <para>The copy is VERBATIM and lives in the loc table; a caller overrides <paramref name="title"/> /
    /// <paramref name="subtitle"/> only where the surface genuinely knows something the grammar does not.</para>
    /// <para>THE OFFLINE VOICE (tuned Classic X1): an Error vacancy is a failure while ONLINE. While the session is offline
    /// (<see cref="Shell.FrameRules.VoiceNow"/>) the same mount speaks the Offline voice instead, live: a page-scale vacancy becomes the
    /// theme's offline vacancy (<c>Overlay.OfflineVacancy</c>: "&lt;page&gt; needs a connection", Retry, Go to Your Library), a
    /// rail-scale one the compact Offline shape with the same reconnecting Retry. A page that has its content saved never gets here:
    /// it keeps its rows under the offline strip.</para></summary>
    public static Element Vacancy(VacancyVoice voice, VacancyScale scale = VacancyScale.Page,
                                  string? title = null, string? subtitle = null,
                                  string? actionLabel = null, Action? onAction = null)
    {
        Element picture = VacancyPicture(voice, scale, title, subtitle, actionLabel, onAction);
        if (voice != VacancyVoice.Error) return picture;
        Element offline = scale == VacancyScale.Page
            ? FluentGpu.Theming.Slots.View(Theming.Contracts.ViewKeys.OverlayOfflineVacancy, Shell.OfflineVacancyFor(onAction))
            : VacancyPicture(VacancyVoice.Offline, scale, null, null, null, null);   // the shell's strip owns Retry while it is up (offline plan 10.7)
        return Flow.Show(static () => Shell.FrameRules.VoiceNow(VacancyVoice.Error) == VacancyVoice.Offline, offline, picture);
    }

    /// <summary>The theme's picture of a vacancy (<see cref="Theming.Contracts.ViewKeys.StateVacancy"/>).</summary>
    static Element VacancyPicture(VacancyVoice voice, VacancyScale scale, string? title, string? subtitle, string? actionLabel, Action? onAction)
        => FluentGpu.Theming.Slots.View(Theming.Contracts.ViewKeys.StateVacancy,
            new Theming.Contracts.VacancyProps { Voice = voice, Scale = scale, Title = title, Subtitle = subtitle, ActionLabel = actionLabel, OnAction = onAction });

    /// <summary>The core's own picture of a vacancy: the page-hero headline (the rail's subtitle rung), the caption and the one standard action. Classic's picture is this one;
    /// another theme draws its own and may still call this for what it does not restyle.</summary>
    public static Element VacancyDefault(Theming.Contracts.VacancyProps p)
        => VacancyDefault(p.Voice, p.Scale, p.Title, p.Subtitle, p.ActionLabel, p.OnAction);

    static Element VacancyDefault(VacancyVoice voice, VacancyScale scale, string? title, string? subtitle, string? actionLabel, Action? onAction)
    {
        (string t, string s) = voice switch
        {
            VacancyVoice.Error => (Loc.Get(Strings.Common.ErrorTitle), Loc.Get(Strings.Common.ErrorSubtitle)),
            // The banner's sentence opens with "You're offline." (it stands alone); under the title that says so, the body is the rest of it.
            VacancyVoice.Offline => (Loc.Get(Strings.Common.OfflineTitle), Loc.Get(Strings.Common.OfflineSubtitle)),
            VacancyVoice.NoMatch => (Loc.Get(Strings.Common.EmptyTitle), Loc.Get(Strings.Common.EmptySubtitle)),
            _ => (Loc.Get(Strings.Common.EmptyTitle), Loc.Get(Strings.Common.EmptySubtitle)),
        };
        // Error and Offline both offer Retry by default; Empty and NoMatch offer nothing, because there is nothing to
        // retry and a second "Browse" would be the accent budget's Action role spent on a recovery route.
        if (actionLabel is null && onAction is not null
            && voice is VacancyVoice.Error or VacancyVoice.Offline)
            actionLabel = Loc.Get(Strings.Common.Retry);

        // The structure's fit for the band (TC9): at Compact the page-scale headline is the 20/28 rung and the padding and the action's height follow the board.
        var fit = OverlayFit.Layout.Vacancy;
        TextEl headline = scale == VacancyScale.Page && !fit.QuietTitle
            ? R.Type.PageHero(title ?? t)
            : Ui.Subtitle(title ?? t);

        var kids = new List<Element>(4) { headline with { Wrap = TextWrap.Wrap } };
        string? caption = subtitle ?? s;
        if (caption is { Length: > 0 }) kids.Add(R.Type.TrackMeta(caption) with { Wrap = TextWrap.Wrap });
        if (actionLabel is { Length: > 0 } && onAction is not null)
        {
            kids.Add(new BoxEl { Height = Spacing.L });
            var action = Button.Standard(actionLabel, onAction);   // Standard, NEVER Accent — see the grammar note above
            kids.Add(fit.ActionHeight > 0f ? action with { MinHeight = fit.ActionHeight, Height = fit.ActionHeight } : action);
        }
        // Wrap, but no text alignment: a text node has no alignment knob, so centring is the CONTAINER's job and each
        // run is its own centred box.
        return new BoxEl
        {
            Direction = 1, Grow = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Gap = Spacing.XS, Padding = Edges4.All(fit.Padding ?? Spacing.XXL), Children = kids.ToArray(),
        };
    }

    // ══ 9. THE THREE DIALOG HELPERS ══════════════════════════════════════════════════════════════════════════════════
    //
    // THE WIDTH LADDER (ch 29 W22). 320 is the engine dialog's own minimum and the default whenever fewer than three
    // buttons are shown — a rename, a credits sheet, a picker, every destructive confirm. 480 is the implicit
    // three-button width and the item pickers'. 548 is the engine's maximum. A fourth width is a regression.

    /// <inheritdoc cref="Confirm"/>
    public const float DialogWidthCompact = 320f, DialogWidthWide = 480f, DialogWidthMax = 548f;

    /// <summary>THE destructive confirm — every "are you sure" in the app goes through this ONE helper.
    ///
    /// <para>BUTTON ORDER is primary, secondary, close, so the DESTRUCTIVE verb sits LEFT and Cancel sits RIGHT; the
    /// accent ring and the initial focus go to <b>Cancel</b>, so Enter cancels. A confirm whose default button is the
    /// destructive one is a confirm that does nothing.</para>
    ///
    /// <para>NO-OVERLAY FALLBACK: with nowhere to render, the action RUNS. A confirm that silently swallows the action
    /// in a headless path is worse than one that skips its own question — and note the deliberate asymmetry with the
    /// action platform, where a descriptor REFUSES in the same situation, because there the caller is a binding that can
    /// be re-armed.</para></summary>
    public static void Confirm(IOverlayService? overlay, string title, string body, string verb, Action onConfirm,
                               float width = DialogWidthCompact)
    {
        if (overlay is null) { onConfirm(); return; }
        ContentDialog.Show(overlay, d =>
        {
            d.Title = title;
            d.Message = body;
            d.PrimaryText = verb;
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            d.DefaultButton = ContentDialog.DefaultBtn.Close;
            OverlayFit.Dialog(d, width);
            d.PrimaryClick = onConfirm;
        });
    }

    /// <summary>A single-field PROMPT (rename a playlist, name a folder). Returns nothing: the caller's
    /// <paramref name="onCommit"/> is the result, because a dialog that awaits is a dialog the caller has to keep a task
    /// alive for.</summary>
    public static void Prompt(IOverlayService? overlay, string title, string commitLabel, string initial,
                              Action<string> onCommit, float width = DialogWidthCompact)
    {
        if (overlay is null) return;
        var text = new Signal<string>(initial);
        ContentDialog.Show(overlay, d =>
        {
            d.Title = title;
            d.PrimaryText = commitLabel;
            d.CloseText = Loc.Get(Strings.Auth.Cancel);
            OverlayFit.Dialog(d, width);
            d.Content = TextBox.Create(text, v => text.Value = v);
            d.PrimaryClick = () => onCommit(text.Peek());
        });
    }

    /// <summary>A SHEET — a dialog whose body is the content and whose only button closes it (credits, a details card).
    /// The primary slot is left empty on purpose: the engine hides it, so the sheet has exactly one way out.</summary>
    public static void Sheet(IOverlayService? overlay, string title, Element body,
                             float width = DialogWidthCompact)
    {
        if (overlay is null) return;
        ContentDialog.Show(overlay, d =>
        {
            d.Title = title;
            d.PrimaryText = "";
            d.CloseText = Loc.Get(Strings.Common.Close);
            d.DefaultButton = ContentDialog.DefaultBtn.Close;
            OverlayFit.Dialog(d, width);
            d.Content = body;
        });
    }
}

// ── 10. Notify.Say — the ONE toast door ───────────────────────────────────────────────────────────────────────────────
//
// A partial of owner I's `Platform/Notify.cs`, landed HERE because ch 29 §9.10 files it under `Platform/Controls.cs`'s
// share. Owner I owns every notification DECISION; this owns the one call shape the 107 toast sites take.

public static partial class Notify
{
    /// <summary>THE toast door. Every "say something happened" in the app goes through it, which is what makes the
    /// inventory a compile-time surface instead of a grep.
    ///
    /// <para><b>The announce rule lives here and nowhere else</b> (ch 29 §6.5), because 107 call sites cannot each be
    /// trusted to get it right:</para>
    /// <list type="bullet">
    /// <item>Error or Warning ⇒ announce <b>assertive</b>. Something went wrong and the user must be told now.</item>
    /// <item>Any severity WITH an action ⇒ announce POLITE. The action is time-boxed (the card dismisses itself), so a
    /// screen-reader user has to learn it exists before the window closes.</item>
    /// <item>Success with NO action ⇒ do <b>not</b> announce. Whatever produced it already announced at its own
    /// chokepoint (a library edit, a rootlist drop, a folder create), and announcing twice is worse than once.</item>
    /// <item>Informational ⇒ do not announce.</item>
    /// </list>
    ///
    /// <para>The MESSAGE is a resolved localized string, never an interpolation built at the call site for a toast that
    /// may be deduped away: the engine keys de-duplication on <paramref name="dedupeKey"/> ?? the message, so several
    /// lanes raising one card for one event pass a shared key rather than hoping their sentences match.</para>
    /// <para>D29: <paramref name="title"/> and <paramref name="customContent"/> pass straight through to
    /// <see cref="ToastOptions"/> — this is what let the update-lifecycle card (owner-I's progress bar, ch 19 §0 #11)
    /// move off a bare <see cref="Toast.Show"/> call and back through the ONE announce-rule door. Custom content still
    /// gets the severity/action/dedupe treatment; it only replaces the standard title/message body.</para></summary>
    public static ToastHandle Say(string message, InfoBarSeverity severity = InfoBarSeverity.Informational,
                                  string? actionLabel = null, Action? onAction = null,
                                  string? dedupeKey = null, float durationMs = 5000f,
                                  string? title = null, Func<Element>? customContent = null)
    {
        bool hasAction = actionLabel is { Length: > 0 } && onAction is not null;
        bool assertive = severity is InfoBarSeverity.Error or InfoBarSeverity.Warning;
        if (Announcer.IsAvailable && (assertive || hasAction)) Announcer.Say(message, assertive);

        return Toast.Show(message, new ToastOptions
        {
            Severity = severity,
            Title = title,
            ActionLabel = hasAction ? actionLabel : null,
            OnAction = hasAction ? onAction : null,
            DedupeKey = dedupeKey,
            DurationMs = durationMs,
            CustomContent = customContent,
        });
    }
}
