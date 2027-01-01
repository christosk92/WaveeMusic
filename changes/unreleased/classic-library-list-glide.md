---
kind: fixed
issues: []
contract: additive
contract-note: "`LibraryTierPolicy.NavWidthMotion` and `LibraryPageProps.LeftWMotion`, both optional: how the library's list goes from one tier's resting width to the next while the user has not set a width"
---
**Opening the queue no longer makes Classic's library list jump.** In Albums, Artists, Podcasts and Audiobooks the list
on the left lost up to 100 pixels in one frame when a panel opened beside the page, and got them back the same way when
it closed. It now glides with the panel, and the album or podcast next to it moves along. So do the album and artist
lists in Local files. A width you set yourself stays as you set it.
