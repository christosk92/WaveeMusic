// ── Themes/Zune/Structure/ZuneStructure.Stage.cs — Zune's full screen, its lyrics view and its video ─────────────────────────────
//
//   the full screen      the parts of every theme (`CommonStage`) in Zune's look (`Rules\ZunePlayerRules.cs`)
//   Lyrics.View       the side pane's lyrics (Z-Lyrics): the accent "resync" pill, the accent dots, the video note; the lines are Z3's
//   Video.Docked      the docked card (Z-Mini): the hollow reservation, and the watch page's frame
//   Video.Pip         the in-window overlay: the docked strip's words, the floating mini player's chrome and resize zones
//   Video.PopOut      the detached window's content and its title band
//   Video.Fullscreen  the fullscreen bar (Z-Video): "video · full screen", the title, "exit full screen"
//   Video.JoinPoster  the "no picture yet" poster and its notice
//   Video.PlacementMenu  the placement flyout's presenter (the plate is Zune's menu style)
//
// Each registration wins over Classic's stand-in key by key (`ZuneStructure.Register` copies only the keys Zune does not register). The media pipeline, the
// lyrics clock and the queue lane stay core.

using FluentGpu.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;

namespace Wavee.Themes.Zune;

public sealed partial class ZuneStructure
{
    static partial void RegisterStage(ViewRegistryBuilder views)
    {
        CommonStage.Register(views, "zune.stage", ZunePlayerRules.Stage, CommonPlayerLyricsRules.Zune);
        views.Add(ViewKeys.LyricsView, ZuneLyrics.Template, "zune.lyrics.view");
        views.Add(ViewKeys.VideoDocked, ZuneStageVideoDocked.Template, "zune.video.docked");
        views.Add(ViewKeys.VideoPip, ZuneStageVideoPip.Template, "zune.video.pip");
        views.Add(ViewKeys.VideoPopOut, ZuneStageVideoPopOut.Template, "zune.video.pop-out");
        views.Add(ViewKeys.VideoFullscreen, ZuneStageVideoFullscreen.Template, "zune.video.fullscreen");
        views.Add(ViewKeys.VideoJoinPoster, ZuneStageVideoPoster.Template, "zune.video.join-poster");
        views.Add(ViewKeys.VideoPlacementMenu, ZuneStageVideoPlacementMenu.Template, "zune.video.placement-menu");
    }
}
