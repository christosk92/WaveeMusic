---
kind: added
issues: []
contract: none
---
**Agents and local apps can read album art as an image.** The new `wavee_artwork` MCP tool and `artwork.read` Host API
operation return an item's cover as image bytes, up to 300 pixels, so a page that cannot load Spotify's image links can
still show it.
