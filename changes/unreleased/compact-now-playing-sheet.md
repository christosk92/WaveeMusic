---
kind: fixed
issues: []
contract: additive
contract-note: "Deck.BleedFitsPane (a context, unset by default): under it a panel's edge-to-edge canvas and the layers that end it never run past the pane's foot"
---
**A small window's Now playing sheet shows the song and its play controls without scrolling (WinUI).** The sheet
stopped partway up the window and the cover took the room, so the controls were below the edge. It now covers the
window up to the tabs and sizes the cover, or the canvas, to the space that is left. It also follows your pointer when
you drag its grabber down, and closes when you let go far enough down or flick it; a tap still closes it.
