---
kind: fixed
issues: []
contract: additive
contract-note: "`AlbumAsideProps.Arrival` (new enum `AsideArrival`): an album's aside waits for the facts it opens on, then comes in as one piece; `DetailTierLayout.ReleaseInRail`: the release facts stay in the identity column while the aside is docked"
---
**Albums no longer slide around while they open.** What stands under the songs ("About this album", the artist, more
from them) waits until the page knows how long the album is, then fades in where it belongs. On singles and other short
releases it used to start most of a screen too low and slide up, or to be pushed down while it was still arriving. The
grey rows an album turns out not to need fade out in place. The title and the buttons no longer step down when the
release type or the artists arrive a moment later, and in a wide window the column beside the songs comes in as one
piece. In every theme.
