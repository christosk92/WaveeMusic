// ── Themes/WinUi/Structure/WinUiStructure.Stage.cs — WinUI's full screen and its video ─────────────────────────────────────
//
// The full-screen player is the one Classic wears too (`CommonStage`), in WinUI's corners and progress line (`Rules\WinUiPlayerRules.cs`). Of the video
// surfaces only the in-window overlay is WinUI's own (`Views\Video\WinUiVideoPip.cs`); the others come from the stand-in.

using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.WinUi;

public sealed partial class WinUiStructure
{
    static partial void RegisterStage(ViewRegistryBuilder views)
    {
        CommonStage.Register(views, "winui.stage", WinUiPlayerRules.Stage, CommonPlayerLyricsRules.Fluent);
        views.Add(ViewKeys.VideoPip, WinUiVideoPip.Template, "winui.video.pip");
    }
}
