// ── Themes/Common/CommonStageEndCard.cs — "Up next in 5" ─────────────────────────────────────────────────
//
// A music video has ended: its last frame stays, darkened, and over it stands what comes next, with a line that runs out while the seconds count down. Play now
// goes at once, Cancel stays. The countdown is the stage's (`StageCtx.EndSeconds`): the number is a bound text and the line one motion from where the
// countdown stood when the card came, so nothing here is drawn again while it runs.

using System.Globalization;
using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming.Contracts;

using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageEndCard
{
    public static Element Template(StageEndCardProps props, in ViewContext ctx) => Embed.Comp(props, static () => new Card());

    sealed class Card : Component
    {
        int _left = -1;   // what was left of the countdown when the card came (ms)

        public override Element Render()
        {
            var p = UseProps<StageEndCardProps>();
            var st = UseContext(Stage.StageContext)!;
            var k = StageLook.Of(st);
            var (l, c, style) = (k.L, k.C, k.Style);
            if (_left < 0) _left = Math.Max(1, st.EndRemainingMs());

            // over the whole picture, or beside a panel in the picture's own box; the card in the middle of what the words leave free
            bool boxed = l.Shape == Stage.PictureShape.Wide;
            float top = l.Top + l.B;
            var room = boxed ? l.Picture : new Stage.Box(l.Left, top, l.Right - l.Left, MathF.Max(0f, l.Title.Y - top));
            float pad = MathF.Round(S.EndPad * k.U), gap = MathF.Round(S.EndBetween * k.U);
            float inner = MathF.Max(0f, room.W - 2f * pad), wide = MathF.Round(MathF.Min(S.EndPicture.At(k.U), S.EndShare * inner)), high = MathF.Round(wide / S.EndRatio);
            ColorF dark = c.Ground with { A = S.EndVeil };
            var ground = P.Still("endcard:veil", boxed
                ? P.At(l.Picture) with { Corners = CornerRadius4.All(style.PictureCorner), Fill = dark }
                : Stage.Layer with { HitTestPassThrough = false, Fill = dark });
            if (Next(p) is not { } row) return ground;
            return Stage.Layer with
            {
                Children =
                [
                    ground,
                    P.At(room) with
                    {
                        Direction = 1, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
                        Children = [Show(st, in k, p, row, wide, high, MathF.Min(S.EndWords * k.U, inner - wide - gap), gap)],
                    },
                ],
            };
        }

        /// <summary>The first song that can play: the queue steps over the others too.</summary>
        static QueueRowProps? Next(StageEndCardProps p)
        {
            foreach (var row in p.Queue.Rows) if (!p.Lane.TextOf(row.Ref).Unavailable) return row;
            return null;
        }

        Element Show(Stage.StageCtx st, in StageLook k, StageEndCardProps p, QueueRowProps row, float wide, float high, float words, float gap)
        {
            var (c, style, u) = (k.C, k.Style, k.U);
            var text = p.Lane.TextOf(row.Ref);
            var video = p.Lane.VideoOf(row.Ref);
            var lines = new List<Element>(4)
            {
                style.Heading.Set(text.Title, u, c.Ink) with { Wrap = TextWrap.Wrap, MaxLines = S.TitleLines, Trim = TextTrim.CharacterEllipsis, MinWidth = 0f },
                style.Text.One(text.Artists, u, c.Soft),
            };
            if (p.From.Length > 0) lines.Add(style.RowMeta.One(Strings.Stage.EndCard.From(p.From), u, c.Soft));
            lines.Add(new BoxEl
            {
                Direction = 0, Wrap = true, Gap = MathF.Round(S.SignGap * u), Margin = new Edges4(0f, MathF.Round(S.EndButtonsTop * u), 0f, 0f),
                Children = [Press(in k, "stage:end:play", Loc.Get(Strings.Stage.EndCard.PlayNow), st.EndPlayNow, first: true), Press(in k, "stage:end:cancel", Loc.Get(Strings.Stage.EndCard.Cancel), st.EndCancel, first: false)],
            });
            float corner = S.TileCorner * style.PictureCorner;
            return new BoxEl
            {
                Key = "stage:endcard", Direction = 1, Shrink = 0f, Gap = MathF.Round(S.HeadingGap * u), HitTestPassThrough = true,
                OnPointerMoveWithin = _ => st.OverControls(true), OnPointerExit = () => st.OverControls(false),
                Children =
                [
                    Countdown(st, in k),
                    new BoxEl
                    {
                        Direction = 0, Gap = gap, AlignItems = FlexAlign.Center, HitTestPassThrough = true,
                        Children =
                        [
                            new BoxEl
                            {
                                Width = wide, Height = high, Shrink = 0f, ZStack = true, ClipToBounds = true, Corners = CornerRadius4.All(corner), Fill = c.Lit, HitTestVisible = false,
                                Children =
                                [
                                    video is { HasVideo: true, Still: { } still }
                                        ? Controls.Artwork(still, wide, high, 0f)
                                        : new BoxEl { AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Children = [Controls.Artwork(text.Art, high, high, 0f)] },
                                    new BoxEl
                                    {
                                        Key = "stage:end:progress", Width = wide, Height = S.EndLine, AlignSelf = FlexAlign.End, JustifySelf = FlexAlign.Start, ClipToBounds = true, Fill = c.Line,
                                        Children = [Embed.Comp(new Run(wide, _left, _left / (float)st.EndTotalMs, c.Accent), static () => new RunningOut())],
                                    },
                                ],
                            },
                            new BoxEl { Direction = 1, MaxWidth = MathF.Max(0f, words), Shrink = 0f, Gap = MathF.Round(S.TextGap * u), Children = lines.ToArray() },
                        ],
                    },
                ],
            };
        }

        /// <summary>"Up next in 5": the sentence as the language puts it, around a number that counts.</summary>
        static Element Countdown(Stage.StageCtx st, in StageLook k)
        {
            const string slot = "{seconds}";
            string sentence = Loc.Get(Strings.Stage.EndCard.UpNextInKey);
            int cut = sentence.IndexOf(slot, StringComparison.Ordinal);
            var seconds = st.EndSeconds;
            var (c, style, u) = (k.C, k.Style, k.U);
            TextEl Words(string words) => style.Text.Set(words, u, c.Soft) with { Wrap = TextWrap.NoWrap };
            return new BoxEl
            {
                Key = "stage:end:caption", Direction = 0, HitTestVisible = false,
                Children = cut < 0 ? [Words(sentence)] :
                [
                    Words(sentence[..cut]),
                    Words("") with { Text = Prop.Of(() => seconds.Value.ToString(CultureInfo.CurrentCulture)), Weight = 600, Color = c.Ink, FontFeatures = FontFeatures.TabularFigures },
                    Words(sentence[(cut + slot.Length)..]),
                ],
            };
        }

        static Element Press(in StageLook k, string key, string label, Action press, bool first)
        {
            var c = k.C;
            float size = S.ActionText.At(k.U), height = S.ActionH.At(k.U);
            ColorF rest = first ? c.Accent : c.Wash, ink = first ? c.OnAccent : c.Ink;
            return new BoxEl
            {
                Key = key, Height = height, Shrink = 0f, AlignItems = FlexAlign.Center, Justify = FlexJustify.Center, Padding = new Edges4(MathF.Round(S.ActionPad * size), 0f, MathF.Round(S.ActionPad * size), 0f),
                Corners = CornerRadius4.All(k.Style.ButtonCorner(height)), Fill = rest, HoverFill = first ? ColorF.Lerp(rest, c.Ink, S.EndHover) : c.Press, PressedFill = first ? ColorF.Lerp(rest, c.Ground, S.EndHover) : c.Press,
                BrushTransitionMs = S.AnswerMs, Role = AutomationRole.Button, Focusable = true, AllowFocusOnInteraction = false, Cursor = CursorId.Hand, OnClick = press,
                Children = [k.Style.Text.One(label, k.U, ink) with { Size = size, Weight = 600 }],
            };
        }
    }

    /// <summary>The line under the picture: its width, how long it still runs (ms), its share then, its colour.</summary>
    sealed record Run(float W, int LeftMs, float Share, ColorF Accent);

    sealed class RunningOut : Component
    {
        public override Element Render()
        {
            var r = UseProps<Run>();
            UseTransition(AnimChannel.TranslateX, -r.Share * r.W, 0f, r.LeftMs, Easing.Linear, DepKey.Empty);
            return new BoxEl { Key = "stage:end:fill", Width = r.W, Height = S.EndLine, Fill = r.Accent, HitTestVisible = false };
        }
    }
}
