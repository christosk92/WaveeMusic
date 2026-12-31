// ── Themes/Common/CommonStageParts.cs — what the full-screen player's parts are made of ───────────────────────────────
//
// `StageLook` (the place, the colours and the theme's look, read together), a part put at its place, the two ways a part comes and goes, and the one
// button every row of buttons is made of.
//
// PLACING. A `Flow.Show` and a component are flex columns that carry neither a margin nor a place, so whatever is mounted by one is a full-bleed
// `Stage.Layer`, and the placed box stands one level down.

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

/// <summary>What a part is drawn from: the open stage, where everything stands, the song's colours and the theme's look.</summary>
internal readonly record struct StageLook(Stage.StageCtx St, Stage.Layout L, PlayerColours C, StageStyle Style)
{
    /// <summary>Read in a part's render: it re-renders when the place or the colours change.</summary>
    public static StageLook Of(Stage.StageCtx st) => new(st, st.Layout.Value, st.Colours.Value, StageStyle.Active);

    public float U => L.U;
}

/// <summary>How a button of the stage stands.</summary>
internal readonly record struct StageButton
{
    public StageButton() { }

    /// <summary>Its picture's size.</summary>
    public StageSize Glyph { get; init; } = S.Glyph;
    /// <summary>The picture's font, where it is not the icon font.</summary>
    public string? Font { get; init; }
    /// <summary>At rest in the soft ink (the buttons in the rows of words).</summary>
    public bool Soft { get; init; }
    /// <summary>What it switches is on: the accent.</summary>
    public bool On { get; init; }
    public bool Enabled { get; init; } = true;
    public string? Key { get; init; }
    public Action<NodeHandle>? Realized { get; init; }
}

internal static class CommonStageParts
{
    /// <summary>A part that only comes and goes where it stands.</summary>
    public static readonly EnterExit Faded = new(Opacity: 0f, Active: true);

    /// <summary>A box standing at <paramref name="place"/> of the stage.</summary>
    public static BoxEl At(in Stage.Box place) => new()
    {
        Width = place.W, Height = place.H, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, Margin = new Edges4(place.X, place.Y, 0f, 0f),
        HitTestPassThrough = true,
    };

    /// <summary>A part of the front that comes in on its beat, and goes first as the stage leaves over a video.</summary>
    public static Element OnBeat(Stage.StageCtx st, int beat, string key, Element part) => Flow.Show(() => st.In(beat), Layer(key, part));

    /// <summary>A part that is there while <paramref name="when"/> holds, fading in and out where it stands.</summary>
    public static Element While(Func<bool> when, string key, Element part) => Flow.Show(when, Layer(key, part));

    static BoxEl Layer(string key, Element part) => Stage.Layer with { Key = key, Enter = Faded, Exit = Faded, Transition = S.Swap, Children = [part] };

    /// <summary>The same for a layer that is only looked at.</summary>
    public static BoxEl Still(string key, params Element[] parts) => Stage.Layer with
    {
        Key = key, HitTestVisible = false, HitTestPassThrough = false, Enter = Faded, Exit = Faded, Transition = S.Swap, Children = parts,
    };

    /// <summary>A music video that has the screen is left alone once the controls are gone: the title, the shades and the progress line go with them, and
    /// only a hair of progress stays on the window's edge. Every other picture keeps its title and its line.</summary>
    public static bool Bare(Stage.StageCtx st) => !st.Chrome.Value && st.PictureNow.Value == Stage.PictureKind.Video && st.Pane.Value == Stage.PaneKind.None;

    /// <summary><paramref name="part"/> goes when the controls go (<see cref="Fades"/>).</summary>
    public static Element WithControls(Stage.StageCtx st, BoxEl part) => Fades(() => st.Chrome.Value, part);

    /// <summary><paramref name="part"/> is there while <paramref name="shown"/> holds: it fades where it stands, keeps its place, and takes neither the
    /// pointer nor Tab while it is away.</summary>
    public static Element Fades(Func<bool> shown, BoxEl part) => Embed.Comp(new Fading.Props(shown, part), static () => new Fading());

    sealed class Fading : Component
    {
        public sealed record Props(Func<bool> Shown, BoxEl Part);

        readonly Action<NodeHandle> _realized;
        NodeHandle _node;
        Func<bool> _now = static () => true;
        bool? _shown;   // the state the part stands in, or is fading to: a re-render states it again, the fade's track moves it

        public Fading() => _realized = h => _node = h;

        public override Element Render()
        {
            var p = UseProps<Props>();
            var st = UseContext(Stage.StageContext);
            var hooks = UseContext(InputHooks.Current);
            _now = p.Shown;
            _shown ??= Reactive.Untrack(p.Shown);   // drawn as it is the first time
            UseEffect(() =>
            {
                bool on = _now();
                if (on == _shown || Context.Anim is not { } anim || _node.IsNull) return;
                _shown = on;
                anim.SeedValue(_node, AnimChannel.Opacity, on ? 1f : 0f, S.Fade);
                // a button nobody sees must not take the next Space
                if (!on && Holds(hooks.GetFocus?.Invoke() ?? default)) st?.FocusRoot();
            });
            var shown = p.Shown;
            return p.Part with { Opacity = _shown.Value ? 1f : 0f, OnRealized = _realized, HitTestVisible = Prop.Of(shown), TabSkip = Prop.Of(() => !shown()) };
        }

        /// <summary>The part, or something in it, has the focus.</summary>
        bool Holds(NodeHandle focus)
        {
            if (Context.Scene is not { } scene) return false;
            for (var n = focus; !n.IsNull; n = scene.Parent(n))
                if (n == _node) return true;
            return false;
        }
    }

    /// <summary>Buttons side by side; the pointer over them keeps the controls on screen.</summary>
    public static BoxEl Held(Stage.StageCtx st, float gap, params Element[] buttons) => new()
    {
        Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, Gap = gap,
        OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
        Children = buttons,
    };

    /// <summary>The picture of a button.</summary>
    public static TextEl GlyphOf(string glyph, float size, ColorF ink, string? font = null) => new(glyph)
    {
        Size = size, LineHeight = size, FontFamily = font ?? Tok.Definition.Fonts.Icon, Color = ink,
    };

    /// <summary>The button without its tip: a square that is only its picture until the pointer comes.</summary>
    public static BoxEl Plain(in StageLook k, string glyph, Action? onClick, in StageButton b)
    {
        var c = k.C;
        bool enabled = b.Enabled;
        ColorF rest = !enabled ? c.Ink with { A = S.DisabledAlpha } : b.On ? c.Accent : b.Soft ? c.Soft : c.Ink;
        return new BoxEl
        {
            Key = b.Key, Width = k.L.B, Height = k.L.B, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Corners = CornerRadius4.All(k.Style.ButtonCorner(k.L.B)),
            Fill = ColorF.Transparent, HoverFill = enabled ? c.Wash : ColorF.Transparent, PressedFill = enabled ? c.Press : ColorF.Transparent, BrushTransitionMs = S.AnswerMs,
            Role = AutomationRole.Button, Focusable = enabled, IsEnabled = enabled, AllowFocusOnInteraction = false, Cursor = enabled ? CursorId.Hand : null,
            OnClick = enabled ? onClick : null, OnRealized = b.Realized,
            Children = [GlyphOf(glyph, b.Glyph.At(k.U), rest, b.Font) with { HoverColor = enabled && b.Soft && !b.On ? c.Ink : rest }],
        };
    }

    /// <summary>A button of the stage.</summary>
    public static Element Button(in StageLook k, string glyph, string tip, Action? onClick, in StageButton b) => Tipped(Plain(in k, glyph, onClick, in b), tip);

    /// <summary>A line that scrolls while it is longer than its place. It stands exactly where the same line stands still: its box is the line's own height, and
    /// what hangs out of a tight line is not cut.</summary>
    public static BoxEl Scrolling(TextEl line, string text, float size, float height, float fade)
    {
        float over = MathF.Round(S.LineOver * size);
        return new BoxEl
        {
            Height = height, Shrink = 0f, MinWidth = 0f, Direction = 1,
            Children = [Marquee.Content(line, text, new Marquee.Style { Speed = S.MarqueeEms * size, FadeBand = fade }) with { Margin = new Edges4(0f, -over, 0f, -over) }],
        };
    }

    /// <summary>A part with its tip. The tip has a key of its own after the part's, so a row that gains or loses a button keeps the others.</summary>
    public static Element Tipped(Element part, string tip) => ToolTip.Wrap(part, tip) with { Key = part.Key is { } key ? key + ":tip" : null };
}
