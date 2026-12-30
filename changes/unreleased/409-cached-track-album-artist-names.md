---
kind: fixed
issues: [409]
by: 0dm
contract: none
contract-note: ""
---
**Album and artist names load again for cached playlist tracks.** Reopening a cached playlist after relaunch now restores each track's referenced album title and artist credits from the local cache instead of showing `—` placeholders and blank artist names until the album is opened, and re-fetches any missing or evicted album or artist row cleanly.
