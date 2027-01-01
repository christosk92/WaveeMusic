---
kind: fixed
issues: []
contract: additive
contract-note: "`AudiobookView.LineKnown` can be true while a chapter has no length (`AudiobookChapterVm.LengthMs` 0): leave that chapter out of the line"
---
**One chapter without a length no longer empties "The whole book".** When Spotify gave no length for a chapter, the line that
shows all chapters on an audiobook's page stayed empty for good, in every theme. It now shows the others, just as the book's
length and percentage count them.
