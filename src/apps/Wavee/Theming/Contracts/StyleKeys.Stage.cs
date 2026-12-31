// ── Theming/Contracts/StyleKeys.Stage.cs — the full-screen player's look ───────────────────────────────────────────────────

using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class StyleKeys
{
    /// <summary>The look of the full-screen player, and the colours of both players (<see cref="StageStyle"/>): every theme registers one; the shared
    /// views draw with it.</summary>
    public static readonly StyleKey<StageStyle> Stage = new("Stage");
}
