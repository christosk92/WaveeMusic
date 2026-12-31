---
kind: fixed
issues: []
contract: additive
contract-note: "PodcastEpisodePageProps gains Retry, optional: asks again for an episode that did not come"
---
**A podcast episode that doesn't load lets you try again.** When Spotify refused its details, the episode's page said that
something went wrong but had no Retry button. It has one now, and an episode that failed because the connection was gone
loads by itself once you're back online. The page also kept asking Spotify without end for whatever it had refused, even
after you had gone to another page; it now asks once.
