// ── Themes/WinUi/Structure/Views/Detail/WinUiPlaylistCover.cs — WinUI's playlist cover: its face, and the one you may change (`Playlist.CoverArt`, `Playlist.CoverEditor`) ───
//
// THE FACE is the list's picture, a 2 x 2 of its songs' covers, or the plate with the note.
//
// THE COVER YOU MAY CHANGE. A whole one (beside the words, in a wider window) is the button itself: a veil with a camera comes up under the pointer. Where the cover bleeds
// (`WinUiCoverBleed`: `Detail.CoverSeen`) it is the page's whole top, and a veil over that on every pass of the pointer, with the file picker behind every click on it, would be too
// much: there "Change cover" is a button in the corner, as "Cover style" is on Liked Songs. Both take a picture dropped anywhere on the cover, and show it while a file is dragged
// over the window. Picking, encoding, the swap and the write are the core's (`PlaylistCover`).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>WinUI's playlist cover.</summary>
internal static class WinUiPlaylistCover
{
    /// <summary>The registered template of <see cref="ViewKeys.PlaylistCoverArt"/>.</summary>
    public static Element ArtTemplate(PlaylistCoverArtProps p, in ViewContext ctx) => Face(p, ctx.Hooks.UseContext(Detail.CoverSeen));

    static Element Face(PlaylistCoverArtProps p, Detail.CoverWindow seen)
        => p.Mosaic is { } tiles ? Controls.Mosaic(tiles, p.Size, p.Size, Radii.Card)
            : seen.Cuts && p.Single is null ? WinUiDetailFrame.BlankCover(p.Size, seen)
            : p.HandOver ? Controls.ArtworkHandOver(p.Single, p.Size, p.Size, Radii.Card, p.DecodePx, WinUiDetailRules.ListCoverSaturation, p.Connect)
            : Controls.Artwork(p.Single, p.Size, p.Size, Radii.Card, decodePx: p.DecodePx, saturation: WinUiDetailRules.ListCoverSaturation, connect: p.Connect);

    /// <summary>The registered template of <see cref="ViewKeys.PlaylistCoverEditor"/>.</summary>
    public static Element EditorTemplate(PlaylistCoverEditorProps p, in ViewContext ctx)
    {
        var hooks = ctx.Hooks;
        var seen = hooks.UseContext(Detail.CoverSeen);
        var hovered = hooks.UseSignal(false);
        var focused = hooks.UseSignal(false);
        var dropOver = hooks.UseSignal(false);
        var drag = hooks.UseDragState();
        bool fileDrag = drag.Active && drag.Payload is FileDropData;
        var (busy, apply) = (p.Busy, p.Apply);
        bool saving = busy(), over = dropOver.Value;
        string word = Loc.Get(saving ? Strings.Detail.Edit.Saving : over || seen.Cuts && fileDrag ? Strings.Detail.Edit.DropCover : Strings.Detail.Edit.ChangeCover);
        Prop<float> shown = Prop.Of(() => busy() || hovered.Value || focused.Value || dropOver.Value || fileDrag ? 1f : 0f);

        var cover = new BoxEl
        {
            ZStack = true, Width = p.Art.Size, Height = p.Art.Size, Shrink = 0f,
            // The hover is the whole cover's: what it shows must be there before the pointer can reach it.
            OnHoverMove = _ => hovered.Value = true, OnPointerExit = () => hovered.Value = false,
            DropTarget = new DropTargetSpec([DropKinds.Files],
                OnEnter: _ => dropOver.Value = true,
                OnLeave: _ => dropOver.Value = false,
                OnDrop: session =>
                {
                    dropOver.Value = false;
                    if (session.Payload is FileDropData files && files.Count > 0) apply(files.Paths[0]);
                }) { CanAccept = p.TakesDrop },
        };
        return seen.Cuts
            ? cover with { Children = [Face(p.Art, seen), Corner(word, p.Pick, saving, shown, seen.Top, on => focused.Value = on)] }
            : cover with
            {
                ClipToBounds = true, Corners = CornerRadius4.All(Radii.Card), Role = AutomationRole.Button, Cursor = CursorId.Hand, OnClick = p.Pick,
                Children = [Face(p.Art, seen), Veil(word, saving, over, shown)],
            };
    }

    /// <summary>The button in the corner that is seen, <paramref name="top"/> under the cover's own.</summary>
    static BoxEl Corner(string word, Action pick, bool saving, Prop<float> shown, float top, Action<bool> focus)
    {
        const float air = WinUiDetailRules.CoverButtonAir;
        return new BoxEl
        {
            Direction = 1, AlignItems = FlexAlign.End, HitTestPassThrough = true, Padding = new Edges4(air, top + air, air, air),
            Children =
            [
                Button.Create(word, pick, glyph: Icons.Camera, isEnabled: !saving,
                    style: Button.DefaultStyle(ButtonAppearance.Standard, palette: Controls.OnMediaPalette) with { MinHeight = Controls.ButtonHeight }) with
                {
                    Shrink = 0f, OnFocusChanged = focus, Opacity = shown, Transition = MotionTok.ControlNormal,
                },
            ],
        };
    }

    static BoxEl Veil(string word, bool saving, bool over, Prop<float> shown) => new()
    {
        Direction = 1, Gap = WinUiDetailRules.VeilGap, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, HitTestVisible = false,
        Fill = over ? WinUiDetailRules.CoverVeilOver : WinUiDetailRules.CoverVeil, Opacity = shown, Transition = MotionTok.ControlNormal,
        Children =
        [
            saving ? ProgressRing.Indeterminate(WinUiDetailRules.VeilRing, foreground: WinUiDetailRules.OnCoverVeil)
                : Ui.Icon(Icons.Camera, WinUiDetailRules.VeilGlyph, WinUiDetailRules.OnCoverVeil),
            new TextEl(word)
            {
                Size = WinUiDetailRules.VeilWordSize, Weight = WinUiDetailRules.VeilWordWeight, Color = WinUiDetailRules.OnCoverVeil,
                Width = WinUiDetailRules.VeilWordMaxW, TextAlign = TextAlign.Center, MaxLines = 2, Wrap = TextWrap.WrapWholeWords, Trim = TextTrim.CharacterEllipsis,
            },
        ],
    };
}
