---
kind: added
issues: []
contract: breaking
contract-note: "Downloads page, indicator and mark props and view keys added; offline strip, vacancy, status-line and PlaylistRecsProps.NotSaved props added; NotificationsProps.PendingEdits removed (the Sync group replaces it)"
---
**Wavee works offline.** Your library, playlists, albums, artists and Home open from what is saved on this PC, with
a line that says when a page was last updated. Search finds matches on this PC. Songs that can't play offline are
dimmed with the reason, and Next skips them. Likes, saves, follows and playlist edits made offline wait in a queue
and are sent when you are back online. Nothing is sent twice, even if a reply was lost on the way. The notification
centre's Sync group shows what is waiting and lets you retry or discard anything that failed.

**Downloads.** A new Downloads page and an indicator in the title bar show every download in progress, paused or
waiting for Wi-Fi or space, with pause, resume and cancel. AI lyrics download through the same engine, so they pause,
resume and survive a restart the same way.
