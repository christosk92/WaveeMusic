---
kind: fixed
issues: []
contract: additive
contract-note: "`IArtistReaderHost.FormWidth()`: the width the library's artist reader takes its form for, for a fold a view decides itself"
---
**Opening the queue no longer makes the artist in your library jump.** In Library > Artists, the artist beside the list
changed its layout in one step in the middle of the queue's slide: the albums and their songs dropped 64 pixels, the
column of small covers vanished and Follow was drawn anew. Every part now glides to its new place along with the queue,
both ways, and the page opens in the right layout from the start. In Classic and WinUI.
