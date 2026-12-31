---
kind: changed
issues: []
contract: breaking
contract-note: "One mini player for every theme: MiniPlayerProps and MiniPlayerStyle are rewritten (MiniShape, MiniDrawer, MiniPlace, MiniLyricsView are new; the old faces, rail, deck and flyout members are gone). MiniLyricsState and MiniLyricsFrame moved to HomeBoardProps"
---
**The mini player has four shapes, and its buttons no longer hide.** Strip, Wide, Square and Tall are behind the dots,
and dragging the window's edge changes the shape too. Lyrics and up next open in a drawer under the player, or over the
picture in Square and Tall, without a second window. The arrows at the top right and Esc go back to Wavee; a click on
the cover does nothing any more. A right-click opens the options, the wheel still turns the volume and Ctrl+Alt+M still
opens it. The same design in every theme, with Zune's own type and colours.
