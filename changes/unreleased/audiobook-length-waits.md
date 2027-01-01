---
kind: fixed
issues: []
contract: none
contract-note: ""
---
**An audiobook no longer shows a wrong length while it loads.** For about half a second its page, and its column in
Library > Audiobooks, added up only the chapters that had arrived: "1 hr 46 min", "88%" and "13 min left" for a book of
5 hr 20 min that you were 29% into. These lines now stay empty until Spotify has given the length of every chapter, and
nothing around them jumps when they fill in. This goes for WinUI, Classic and Zune.
