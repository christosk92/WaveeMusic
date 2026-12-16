---
kind: fixed
issues: []
contract: additive
contract-note: "SeekRailProps.Scrubs (a hairline that seeks) and ISeekRailHost.PointerOn (the pointer hovers or scrubs the rail); Deck.BleedFitsPane opts a panel into a canvas that never runs past its foot"
---
**A small window's Now playing sheet fills the window, fits its controls, drags and seeks (WinUI).** The sheet now
covers the whole window up to the tab strip (over the toolbar row) instead of stopping partway up, and it follows the
window when you resize it instead of keeping its old height. The cover (or the canvas) is sized so the song, its
artists and the play controls all show without scrolling, with the lyrics card under the controls; the canvas video
ends at the controls, so the fade and the song's title sit on screen over it; the sheet follows the grabber when you drag it down and closes past
the threshold (a tap still closes it); and the mini player's progress line seeks: hover its edge and it grows into a
rail, press or drag along it to move through the song. Following a link from the sheet (an artist, an album) or going Back or
Forward closes it, so the page you went to shows instead of staying hidden under it. The filter chips under a playlist's or Liked Songs' pinned header
line up with the header and the songs, sit centred between them instead of against the header, and keep their normal
size in a small window. An album's or playlist's header in a short, narrow window stacks the cover over
the title and the buttons, as a taller window does, instead of squeezing the title to a word and cutting off Play. The notification panel's filter
chips (All, Updates, Spotify, New, Activity) show again instead of leaving an empty gap under its header.
