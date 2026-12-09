// ── Themes/Common/CommonStripAction.cs — the offline strip's action slot, shared by the three strips (offline plan 10.2) ───────────────────────
//
// The strip stays mounted while the connectivity state moves between its four kinds, and its action's words move with it ("Retry", "Open sign-in
// page", "Go online", "Trying…"). The plan's rule: the action's slot is as wide as the widest label of the set, so a state change swaps words and
// nothing else moves. Measured, not priced: the slot is a ZStack holding one inert, invisible copy of the theme's own action per label (they set
// the width in any language) under the live action, whose label, opacity and hit test are binds. While a Retry is in flight the live action reads
// "Trying…", stands at the disabled opacity and takes no click, in the same width.

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>The offline strip's fixed-width action slot.</summary>
internal static class CommonStripAction
{
    /// <summary>The slot: one inert copy per label from <paramref name="make"/> (invisible, unfocusable, no role, no click) and the live
    /// action <paramref name="live"/> over them, filling the widest. <paramref name="live"/> binds its own label to
    /// <see cref="OfflineStripProps.ActionLabel"/>; this binds its opacity and hit test to <see cref="OfflineStripProps.Busy"/>.</summary>
    public static BoxEl Slot(OfflineStripProps props, Func<string, BoxEl> make, BoxEl live)
    {
        var labels = props.ActionLabels;
        var kids = new Element[labels.Count + 1];
        for (int i = 0; i < labels.Count; i++)
            kids[i] = make(labels[i]) with
            {
                Opacity = 0f, HitTestVisible = false, Focusable = false, Role = AutomationRole.None, OnClick = null, Cursor = default,
            };
        var busy = props.Busy;
        kids[^1] = live with
        {
            Opacity = Prop.Of(() => busy() ? ItemContainer.DisabledOpacity : 1f),
            HitTestVisible = Prop.Of(() => !busy()),
        };
        return new BoxEl { Key = "offline-strip:action", ZStack = true, Shrink = 0f, Children = kids };
    }
}
