---
kind: fixed
issues: []
contract: none
contract-note: ""
---
**An open playlist no longer asks Spotify for the same song over and over.** When Spotify refused to give the details of
one of its songs, Wavee asked again several times a second for as long as the playlist stayed open, which cost CPU,
battery and data. It now asks once and stays still. It asks again when you open the playlist again, when you're back
online and when it has renewed its sign-in, and Retry still tries right away. Albums, episodes, upcoming releases and
the Canvas of the song that's playing did the same, and so did Home's feed, even while another page was open. Home now
also says so when Spotify refuses its feed or a filter such as Following, instead of loading forever, and opening Home
again tries once more. Retry on your library's Playlists page asks Spotify again instead of doing nothing.
