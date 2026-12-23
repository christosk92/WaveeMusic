---
kind: fixed
issues: [397]
by: 0dm
contract: none
contract-note: ""
---
**Shuffling a large playlist now draws from the whole list.** Playlists with more than 500 tracks uniformly sample across every track instead of slicing the first 500, start on a random track when clicking Shuffle, page in the remaining tracks as the queue drains, and reshuffle appended context pages into the upcoming window.
