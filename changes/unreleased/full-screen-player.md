---
kind: changed
issues: []
contract: breaking
contract-note: "One set of full-screen views for every theme: a theme states StagePolicy.Plan, StageStyle and its LyricsPlayerRows. Gone: the view keys Queue.StageShelf and Stage.ArtistName, Backdrop, Face, FaceScrim, Hero, Identity, NowPlayingCard, Options, PictureChrome, Spectrum, TopBar and Transport; StagePolicy's aspect classes and tier metrics; StageCaptionVeil; the on-media members of LyricsInkRoles; ILyricsHost.OnStage (now OnPlayer) and Accent. New: Stage.Foreground, the style keys Player.Stage and Player.Lyrics, PlayerColours, PlayerSeekRequest, VideoPipProps.StagedCorner"
---
**The full-screen player keeps everything in one place.** The picture, the title and the buttons stay where they are,
and lyrics, up next and the artist open in a panel on the right, each with one button or key (L, Q, A). All pictures (G)
is one list: the cover, vinyl, CD, cassette, the reel, Canvas, a photo of the artist and the nineteen visualizers. The
colours come from the cover, and the controls fade after three seconds of music; a switch behind the dots keeps them.
Classic and WinUI share one design now, and Zune has the same plan in its own type and colours. The row of covers made
way for Up next, with "Clear" beside what you queued yourself. "Go to album" and "Go to artist" leave the full screen
for the page now, where it used to open unseen behind it.
