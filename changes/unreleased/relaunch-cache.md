---
kind: fixed
contract: none
---
**Reopening a playlist or album after a restart no longer downloads all of its tracks' details again.** Wavee now keeps
each track's artists and descriptor chips, and each album's artists, in its local cache. Before, every track in a
playlist re-asked Spotify for its full details on every launch, which was slow on a slow connection. Tracks the cache
already holds catch up the first time they are shown after this update. The cache also counts it as a use when a page
reads something from it, so things you open often are no longer the first to be cleared out.
