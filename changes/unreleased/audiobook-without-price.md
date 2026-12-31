---
kind: fixed
issues: []
contract: additive
contract-note: "`AudiobookView.Included` can be false with `Price`, `ListPrice` and `BuyLabel` all empty: a book that is neither in the plan nor for sale states nothing there"
---
**An audiobook without a price opens.** If Spotify gave no price for a book, Wavee closed when you opened it, on the
book's own page and beside your audiobooks in the library. It opens now, in every theme, and nothing stands where the
price would be: no empty amount, no buy button, and no "Included in Premium" for a book that is not in your plan.
