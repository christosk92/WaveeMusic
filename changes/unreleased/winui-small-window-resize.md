---
kind: fixed
issues: []
contract: none
contract-note: ""
---
**Resizing a small window no longer flickers (WinUI).** When you made it taller, the closed queue showed over the play bar for
a moment. On an album or playlist that was scrolled down, Play, Shuffle and the other buttons vanished from the bar at the top
for a third of a second each time the page changed between its wide and its small form, also when the queue opened beside it.
At the top of the page the title and the buttons jumped down over the list before they glided into place. And in a mixed
playlist the transitions between the songs changed their size at once and lay over the next song. All of it now stays in place
or glides there.
