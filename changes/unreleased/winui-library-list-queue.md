---
kind: fixed
issues: []
contract: additive
contract-note: "`LibraryNavMetrics.LeadW` and `LibraryNavMetrics.WidthMotion`, both optional: how wide the lead before the library's list is, and how the list goes to the width the page has room for; `LibraryPageProps.LeftWMotion` is there for a width the user has set, too"
---
**Closing the queue no longer makes WinUI's library list jump.** In Albums, Artists, Podcasts and Audiobooks, in a window
a little too narrow for the queue beside them (about 1200 to 1360 pixels), the list on the left sprang to its full width
or lost up to 60 pixels and got them back, all in the first moment of the queue's slide. It now glides to its width,
when the queue opens too. So does a list in Classic whose edge you dragged.
