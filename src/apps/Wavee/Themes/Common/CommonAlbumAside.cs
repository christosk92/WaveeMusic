// ── Themes/Common/CommonAlbumAside.cs — how an album's aside comes in, in every theme ─────────────────────────────────────────
//
// The aside (`Album.Aside`) opens on what the album's own facts bring: the release facts (WinUI, Classic) and the artist. They land after the page has opened, in one
// answer, and pushed down whatever stood in the column by then (the artist card, 227 DIP in one frame). So the column waits for them and comes in as one piece, as the
// sections under the songs do. The core says when (`AlbumAsideProps.Arrival`); this draws it.

using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>The root of an `Album.Aside` template.</summary>
internal static class CommonAlbumAside
{
    /// <summary><paramref name="body"/> as the column's one child, under <paramref name="key"/>: nothing while the column waits, mounted whole when it arrives, so the
    /// entrance (<see cref="Design.RevealRamp.Below"/>) carries all of it.</summary>
    public static Element Column(AsideArrival arrival, BoxEl body, string key = "aside:body") => new BoxEl
    {
        Direction = 1, MinWidth = 0f, AlignSelf = FlexAlign.Stretch,
        Children = arrival == AsideArrival.Waiting ? [] : [body with { Key = key, Layout = arrival == AsideArrival.Arriving ? Design.RevealRamp.Below : null }],
    };
}
