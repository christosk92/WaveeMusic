---
kind: fixed
issues: []
contract: additive
contract-note: "`AudiobookView.NamesMissing` is false until no chapter's title is still to come"
---
**An audiobook no longer says it has no chapter titles while they load.** For a moment its page said "the publisher sent no
chapter titles" beside the number of chapters, and took it back when the titles arrived. It now says so only when no title is
still on its way, so a book that really has none still tells you. And when only some of a book's chapters have a title, the
chapter you're in is no longer named twice ("Chapter 3 of 350 · Chapter 3"). This goes for every theme.
