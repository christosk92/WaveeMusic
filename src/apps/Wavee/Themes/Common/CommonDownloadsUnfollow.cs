// ── Themes/Common/CommonDownloadsUnfollow.cs — the show page's unfollow ask (offline plan 14.4: unfollowing a show) ─────────────────────────────────
//
// Unfollowing a show turns its new-episode policy off. When the policy holds episodes for it, the Follow button asks first, in a small flyout under
// the button: "Unfollow this show?", how many of its new episodes are on this PC, [Remove {n}] [Keep them]. Remove retires them; Keep hands them over
// as by-hand downloads; a light dismiss unfollows nothing. With nothing held (the policy off, no provider bound: the normal state today) the button
// toggles at once, as it always did. Each theme keeps its own Follow button: it wraps it in `Anchor` and calls `Press` from its click.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Rules = Wavee.Themes.Common.CommonDownloadsRules;

namespace Wavee.Themes.Common;

/// <summary>One show page's unfollow ask: the Follow button's anchor and its open flyout. Build ONE per page component.</summary>
internal sealed class CommonDownloadsUnfollow
{
    /// <summary>The ask card's key (the inspector's and the lint's handle).</summary>
    public const string UnfollowKey = "podcast:unfollow";

    NodeHandle _anchor = NodeHandle.Null;
    OverlayHandle? _open;
    readonly Action<NodeHandle> _realized;

    public CommonDownloadsUnfollow() => _realized = h => _anchor = h;

    /// <summary>The Follow button inside the box the flyout stands under (the button keeps its own key and size).</summary>
    public Element Anchor(Element button) => new BoxEl { Direction = 0, Shrink = 0f, AlignItems = FlexAlign.Center, OnRealized = _realized, Children = [button] };

    /// <summary>The Follow button's click: follow, or unfollow at once when nothing is held; else the ask.</summary>
    public void Press(IOverlayService? overlay, PodcastShowPageProps p)
    {
        int held = p.UnfollowAsks?.Invoke() ?? 0;
        if (held <= 0 || overlay is null || p.Unfollow is not { } unfollow || _anchor.IsNull)
        {
            p.ToggleFollow();
            return;
        }
        if (_open is { IsOpen: true } open) { open.Close(); return; }
        OverlayHandle? opened = null;
        var props = new AskProps(held, unfollow, () => opened?.Close());
        opened = overlay.Open(() => _anchor, () => Embed.Comp(props, static () => new Ask()), FlyoutPlacement.BottomEdgeAlignedLeft,
            new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Popup) { ConstrainToRootBounds = true });
        _open = opened;
        opened.ClosedAction = () => { if (ReferenceEquals(_open, opened)) _open = null; };
    }

    internal sealed record AskProps(int Held, Action<bool> Unfollow, Action Close);

    /// <summary>The ask's card (the popup's own chrome: each theme's flyout plate, Zune's flat square).</summary>
    sealed class Ask : CommonTierComponent
    {
        public override Element Render()
        {
            var p = UseProps<AskProps>();
            float target = CommonTiers.Target(ReadTier().Window);
            Action<bool> unfollow = p.Unfollow;
            Action close = p.Close;
            return new BoxEl
            {
                Key = UnfollowKey, Direction = 1, Gap = Spacing.M, Width = Rules.ConfirmWidth, Padding = Edges4.All(Rules.FlyoutPad),
                Children =
                [
                    R.Type.DenseTitle(Loc.Get(Strings.Podcast.Pages.UnfollowTitle)) with { Case = R.Case.For(LabelKind.Heading), MaxLines = 1 },
                    R.Type.DenseMeta(Strings.Podcast.Pages.UnfollowText(p.Held)) with
                    {
                        Color = Tok.TextSecondary, Wrap = TextWrap.WrapWholeWords, Case = R.Case.For(LabelKind.Label),
                    },
                    new BoxEl
                    {
                        Direction = 0, Gap = Spacing.S, MinWidth = 0f,
                        Children =
                        [
                            CommonTouch.Button(Strings.Podcast.Pages.UnfollowRemove(p.Held), () => { close(); unfollow(true); }, target, accent: true)
                                with { Grow = 1f, Basis = 0f, MinWidth = 0f, Key = UnfollowKey + ":remove" },
                            CommonTouch.Button(Loc.Get(Strings.Podcast.Pages.UnfollowKeep), () => { close(); unfollow(false); }, target)
                                with { Grow = 1f, Basis = 0f, MinWidth = 0f, Key = UnfollowKey + ":keep" },
                        ],
                    },
                ],
            };
        }
    }
}
