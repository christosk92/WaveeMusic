// ── Themes/Common/CommonStagePhoto.cs — the artist's photo behind the full-screen player ──────────────────────────────
//
// The photo runs edge to edge under everything and moves slowly while the music plays (one pan and zoom, HeroRules.SpanMs; still under reduced motion
// or with the setting off). It is laid out at the shape the photos have, so what the window cuts off is a place: beside a panel the photo slides until
// its middle stands in the picture's column, on the clock everything else of the stage glides on.
//
// THE LAYERS. The shown photo, the one before it under it while the new one fades in, and in a song's last seconds the next photo, decoded unseen. A
// layer belongs to its artist: another rendition of the same photo dissolves inside it. Until the photo is known the song's cover stands in, blurred.
//
// It is drawn with nothing over it here: the shades that make words readable on it are the front's (`CommonStageFront`).

using FluentGpu.Animation;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

using Ink = Wavee.Theming.Roles.StageInk;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

/// <summary>The photo's layers, or with <see cref="Props.Photo"/> off the blurred cover alone (what a Canvas stands over until it plays).</summary>
internal sealed class CommonStagePhoto : Component
{
    public sealed record Props(StageHeroProps Hero, bool Photo);

    /// <summary>One photo: whose it is, where it comes from, and whether it is the blurred stand-in.</summary>
    readonly record struct Shot(string Key, string Url, bool Blurred, int Seed);

    static readonly LayoutTransition s_slide = new(TransitionChannels.Position, TransitionDynamics.Tween(S.GlideMs, S.Glide));

    readonly Signal<int> _dropped = new(0);
    readonly Action _drop;
    Shot _shown, _before;
    int _changes;

    public CommonStagePhoto() => _drop = () =>
    {
        if (_before.Key is null) return;
        _before = default;
        _dropped.Value = _dropped.Peek() + 1;
    };

    public override Element Render()
    {
        var p = UseProps<Props>();
        var st = p.Hero.Stage;
        _ = _dropped.Value;
        var l = st.Layout.Value;
        var track = st.RowValue();
        int artist = p.Photo ? st.HeroArtist.Value : 0;
        bool known = p.Photo && st.HeroFact.Value == Stage.HeroState.Header && artist > 0;
        string url = (known ? Controls.ArtUrl(new Artist(artist).HeaderId) : track.IsValid ? Controls.ArtUrl(track.ImageId) : null) ?? "";
        var shot = new Shot(known ? "photo:" + artist : "photo:cover", url, !known, artist);
        if (shot.Key == _shown.Key) _shown = shot;
        else if (url.Length > 0) { (_before, _shown) = (_shown, shot); _changes++; }
        UseTimeout(_drop, Stage.HeroRules.FadeMs + S.GlideMs, DepKey.From(_changes));

        // the photo's own shape around the stage: what is cut off is a place, and beside a panel the middle of the photo stands in the picture's column
        float w = MathF.Max(l.W, l.H * S.PhotoRatio), h = MathF.Max(l.H, l.W / S.PhotoRatio);
        float x = l.Panelled && !l.Upright ? l.W - w : 0.5f * (l.W - w), y = S.PhotoFocusY * (l.H - h);
        int decode = Stage.HeroRules.DecodePx(w, h, 1.5f);
        bool still = !p.Photo || Design.Reduced || !st.HeroMotion.Value;
        var layers = new List<Element>(3);
        if (_before.Key is not null && _before.Url.Length > 0) layers.Add(Layer(_before, w, h, decode, still, fades: false));
        if (_shown.Url is { Length: > 0 }) layers.Add(Layer(_shown, w, h, decode, still, fades: _before.Key is not null));
        string next = known ? st.NextHeroUrl.Value : "";
        if (next.Length > 0 && next != url && p.Hero.PrefetchDue())
            layers.Add(new BoxEl { Key = "next:" + next, Width = w, Height = h, ZStack = true, Opacity = 0f, HitTestVisible = false, Children = [Picture(next, decode, blurred: false)] });

        return Stage.Layer with
        {
            ClipToBounds = true, HitTestVisible = false, HitTestPassThrough = false,
            Children =
            [
                new BoxEl
                {
                    Key = "photo:place", Width = w, Height = h, AlignSelf = FlexAlign.Start, JustifySelf = FlexAlign.Start, Margin = new Edges4(x, y, 0f, 0f),
                    ZStack = true, Layout = s_slide, Children = layers.ToArray(),
                },
            ],
        };
    }

    static Element Layer(Shot shot, float w, float h, int decode, bool still, bool fades)
        => Embed.Comp(new Pan.Props(shot.Url, w, h, decode, shot.Blurred, still, fades, Stage.HeroRules.Pan(shot.Seed)), static () => new Pan()) with { Key = shot.Key };

    static Element Picture(string url, int decode, bool blurred) => Ui.Image(url, ImageFit.Cover, float.NaN, decode, 0f, Ink.ArtStandIn(url)) with
    {
        AlignSelf = FlexAlign.Stretch, JustifySelf = FlexAlign.Stretch, BakedBlur = blurred ? new BakedBlurSpec(S.BehindBlur, S.BehindScale) : null,
    };

    /// <summary>One layer: its root is the posed box carrying the pan and the zoom, its only child the picture. Standing still is a pose of its own (the
    /// engine never snaps a looping track). A layer that arrives over another fades in, also under reduced motion: a fade moves nothing.</summary>
    sealed class Pan : Component
    {
        public new sealed record Props(string Url, float W, float H, int Decode, bool Blurred, bool Still, bool Fades, Visualizer.Covers.Spot.KenBurns Path);

        static readonly Keyframe[] s_one = [new Keyframe(0f, 1f), new Keyframe(1f, 1f)], s_zero = [new Keyframe(0f, 0f), new Keyframe(1f, 0f)];

        public override Element Render()
        {
            var p = UseProps<Props>();
            bool still = p.Still;
            var path = p.Path;
            static Keyframe[] ThereAndBack(float rest, float far)
                => [new Keyframe(0f, rest), new Keyframe(0.5f, far, Easing.EaseInOut), new Keyframe(1f, rest, Easing.EaseInOut)];
            Keyframe[] zoom = still ? s_one : ThereAndBack(path.ScaleFrom, path.ScaleTo);
            Keyframe[] across = still ? s_zero : ThereAndBack(0f, path.Dx * p.W), down = still ? s_zero : ThereAndBack(0f, path.Dy * p.H);
            var key = DepKey.From(still ? 1 : 0, (int)p.W, (int)p.H, HashCode.Combine(path.ScaleTo, path.Dx, path.Dy));
            var pace = Cadence.At(Stage.HeroRules.MotionHz);
            UseKeyframes(AnimChannel.ScaleX, zoom, Stage.HeroRules.SpanMs, !still, key, pace);
            UseKeyframes(AnimChannel.ScaleY, zoom, Stage.HeroRules.SpanMs, !still, key, pace);
            UseKeyframes(AnimChannel.TranslateX, across, Stage.HeroRules.SpanMs, !still, key, pace);
            UseKeyframes(AnimChannel.TranslateY, down, Stage.HeroRules.SpanMs, !still, key, pace);
            Context.UseAmbientPause(AmbientMotion.Pose, key, loops: !still);   // the music is paused: the photo stands still
            return new BoxEl
            {
                Width = p.W, Height = p.H, ZStack = true, HitTestVisible = false, CompositePose = true,
                Enter = p.Fades ? CommonStageParts.Faded : null,
                Transition = p.Fades ? MotionTokenDef.Eased(Stage.HeroRules.FadeMs, Easing.Linear, ReducedMotionPolicy.KeepFade) : null,
                Children = [Picture(p.Url, p.Decode, p.Blurred)],
            };
        }
    }
}
