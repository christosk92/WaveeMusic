# Changelog

All notable changes to **Wavee** are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Releases are cut from the `wavee-v*` tag prefix — see `docs/guide/releasing-wavee.md`. (The FluentGpu engine/gallery
versions separately under `v*` and is not tracked in this file.)

## [0.4.5] - 2027-01-01

### Added

- **Your podcast and audiobook lists say what's new and how far you are (WinUI, Zune).** In Library > Podcasts a dot
  marks a podcast with an episode that came out since you last listened to it. It's there without opening the podcast
  first; Zune's dot used to wait for that. In Library > Audiobooks, WinUI shows next to the author how much of a book
  you've heard, or "Finished". Podcasts you haven't listened to in the last six months get no dot.

### Changed

- **Artist pages settle in instead of jumping (WinUI).** The card keeps its place and its size. The name, the buttons
  and the songs come in first, then the photo fades in while it eases into its frame, already at its final width and
  shading; it used to land across the whole card, narrow a moment later and darken after that. The page you came from
  fades out instead of vanishing, and Back shows the artist as you left it. In every theme an artist also opens a little
  sooner: the page no longer waits for songs that stand on later pages of the Popular chart.
- **The tabs on an artist page move smoothly (WinUI).** One underline slides from tab to tab, and the page glides all
  the way to the section you pick, so on the way back to Overview the header unfolds instead of jumping. Overview lights
  up as soon as you click it.
- **The full-screen player keeps everything in one place.** The picture, the title and the buttons stay where they are,
  and lyrics, up next and the artist open in a panel on the right, each with one button or key (L, Q, A). All pictures
  (G) is one list: the cover, vinyl, CD, cassette, the reel, Canvas, a photo of the artist and the nineteen visualizers.
  The colours come from the cover, and the controls fade after three seconds of music; a switch behind the dots keeps
  them. Classic and WinUI share one design now, and Zune has the same plan in its own type and colours. The row of
  covers made way for Up next, with "Clear" beside what you queued yourself. "Go to album" and "Go to artist" leave the
  full screen for the page now, where it used to open unseen behind it.
- **Library > Audiobooks starts at the chapter you're in (WinUI).** The column beside your books has the heading of
  Library > Podcasts (cover, name, author, Continue with the time left, "Open book") over the book's chapters, and the
  ones you've played fold into one line. A book you don't have yet shows its price and a button to buy it. The
  description and the timeline are on the book's own page, one click away; speed and sleep timer are in the heading's
  "..." menu too.
- **Library > Podcasts shows which podcast you're in, and what's next (WinUI).** The episodes now stand under the
  podcast's cover, name and publisher, as an album's songs do, with how many you have to go. Resume plays the next one
  and shows how much of it is left, and "Open show" takes you to the podcast's own page; a click on the heading does
  too. Every episode has a play button you can see without pointing at it: a ring shows how far you are, a check that
  you've played it. A podcast meant to be heard in order starts with part 1. As you scroll, the heading folds into a bar
  that keeps the name, the play button and "Open show" in reach. A podcast you've caught up with says so, with the day
  its next episode is likely. In a narrow window the path above a list lines up with the rest of the page.
- **Your Episodes shows where you are in each episode (WinUI).** The ones you've started come first, under "Continue
  listening"; the rest follow under "This week" and "Earlier". A row has the episode's cover, its podcast (click the
  name to open it), its date, and a play button with the same ring or check as in Library > Podcasts. Show only the
  unplayed ones or the ones in progress, and put the newest or the oldest first. An episode's description is on its own
  page.
- **The mini player has four shapes, and its buttons no longer hide.** Strip, Wide, Square and Tall are behind the dots,
  and dragging the window's edge changes the shape too. Lyrics and up next open in a drawer under the player, or over
  the picture in Square and Tall, without a second window. The arrows at the top right and Esc go back to Wavee; a click
  on the cover does nothing any more. A right-click opens the options, the wheel still turns the volume and Ctrl+Alt+M
  still opens it. The same design in every theme, with Zune's own type and colours.
- **The player bar ends in two buttons: mini player and full screen.** They are the last two in every theme, in that
  order, instead of one button with an arrow menu. In a narrow window both are in the "…" menu, as before.
- **The top of a page folds into its pinned bar as you scroll (WinUI and Classic).** On an album, playlist, Liked Songs,
  artist, profile, podcast, episode or audiobook page the cover shrinks into the bar, the title and the line under it
  become the bar's text, and the page's own buttons slide to its end, instead of the whole top sliding away under a
  second bar that fades in. In Classic, Play and Follow turn into the bar's words on the way, and the bar's Play now
  says Pause while the page's list plays. It follows the wheel, a finger and the scroll bar, stops where you stop, and
  runs back the way it came. A click on the small cover takes you to the top of the page. WinUI's artist page keeps this
  bar above its tabs, and Classic's podcast pages have it in a narrow window too. With animations turned off, the bar
  fades in as before.
- **In a small window the cover fills the whole top of an album or a playlist (WinUI).** It runs from edge to edge,
  melts into its own colour under the title and then into the page; Liked Songs has it too. What stood above the title
  ("Album · 2010") is now in the line under it, and a cover with a printed border is drawn a little larger, so the
  border does not show. As you scroll, a small cover fades into the pinned bar. On your own playlists "Change cover" is
  a button in the corner of the picture, like "Cover style" on Liked Songs. Tune is calmer in windows of every size: a
  plain button with an accent icon, softly filled only while the list is tuned or the choices are open.

### Fixed

- **Album and artist names load again for cached playlist tracks.** Reopening a cached playlist after relaunch now
  restores each track's referenced album title and artist credits from the local cache instead of showing `—`
  placeholders and blank artist names until the album is opened, and re-fetches any missing or evicted album or artist
  row cleanly. A community contribution from @0dm, thank you. (#409)
- **Albums no longer slide around while they open.** What stands under the songs ("About this album", the artist, more
  from them) waits until the page knows how long the album is, then fades in where it belongs. On singles and other
  short releases it used to start most of a screen too low and slide up, or to be pushed down while it was still
  arriving. The grey rows an album turns out not to need fade out in place. The title and the buttons no longer step
  down when the release type or the artists arrive a moment later, and in a wide window the column beside the songs
  comes in as one piece. In every theme.
- **One chapter without a length no longer empties "The whole book".** When Spotify gave no length for a chapter, the
  line that shows all chapters on an audiobook's page stayed empty for good, in every theme. It now shows the others,
  just as the book's length and percentage count them.
- **In Classic and Zune, the buttons on an audiobook's page no longer jump while the book loads.** When the price, the
  free sample or your place in the book arrived a moment after the page did, the buttons hopped aside, down or to the
  next line, just as you reached for them. They now glide to their new place, on the book's own page and beside your
  audiobooks in the library, and the sample button fades in once there is room for it. In Zune they also glide when you
  start or pause the book.
- **A book you're in the middle of says Continue from the first moment.** An audiobook's chapters arrive before their
  lengths, and until those came its page said "Start listening", then changed to "Continue" under your pointer. The page
  now names the chapter you're in right away, in every theme.
- **An audiobook's page no longer jumps when the book's details arrive.** The page opens first; the narrator, the free
  sample and most of the facts about the book follow a moment later. In WinUI they pushed the book's rating down in a
  single frame, the words beside the play button aside, and in a narrow window the play button and everything under it;
  in Classic they pushed down the rating and the similar books. What stands around them now glides to make room.
- **An audiobook no longer shows a wrong length while it loads.** For about half a second its page, and its column in
  Library > Audiobooks, added up only the chapters that had arrived: "1 hr 46 min", "88%" and "13 min left" for a book
  of 5 hr 20 min that you were 29% into. These lines now stay empty until Spotify has given the length of every chapter,
  and nothing around them jumps when they fill in. This goes for WinUI, Classic and Zune.
- **The loading line at the top of an audiobook's page stops when nothing is left to load.** When Spotify had no length
  for one chapter, refused it or failed to send it, the line kept moving for as long as the page was open.
- **"The whole book" shows where you are in an audiobook with hundreds of chapters.** The bar on the book's page and in
  the library was empty or nearly invisible for such a book, and in WinUI and Classic its round marker stood in the
  wrong place. When the chapters no longer fit side by side, the bar is now one unbroken line, filled to your place.
  Point at it to read a chapter's name, and select it to play that chapter.
- **An audiobook's own page has room for its chapters in a narrow window (Classic).** In a window a little wider than a
  phone-sized one, and in a larger one with the queue open, the cover left the chapters so little space that their names
  shrank to a few letters and the times ran over the edge. The cover now moves above the chapters when there isn't room
  for both, and goes back beside them when there is, as it does for a book you open in the library. The parts glide when
  that happens, and if you're further down the chapters you keep your place.
- **An audiobook no longer says it has no chapter titles while they load.** For a moment its page said "the publisher
  sent no chapter titles" beside the number of chapters, and took it back when the titles arrived. It now says so only
  when no title is still on its way, so a book that really has none still tells you. And when only some of a book's
  chapters have a title, the chapter you're in is no longer named twice ("Chapter 3 of 350 · Chapter 3"). This goes for
  every theme.
- **An audiobook without a price opens.** If Spotify gave no price for a book, Wavee closed when you opened it, on the
  book's own page and beside your audiobooks in the library. It opens now, in every theme, and nothing stands where the
  price would be: no empty amount, no buy button, and no "Included in Premium" for a book that is not in your plan.
- **An audiobook is called an audiobook in the library.** Its menu said "Podcast", the empty column beside your
  audiobooks asked you to select a show, and in a narrow window the path above a book began with "Podcast". Each now
  says what it is, in every theme, and the path above a podcast begins with "Podcasts", the page it leads back to.
- **Songs keep their length after a restart.** A card on Home could write over what Wavee had already saved about a
  song, so the next launch showed "—" for its time, dropped its explicit tag and never looked either up again. An
  album's type and song count and a playlist's song count could be lost the same way. Wavee now keeps the complete
  answer. The first launch of this version also finds the entries an earlier version damaged, and loads each one again
  when a page needs it.
- **"About this book" stays on screen while an audiobook opens in Classic's library.** The heading was missing for about
  a fifth of a second while the last chapters faded in above it. Also in Classic, the top of an artist's page no longer
  flashes when you go from there to an album or to Home, and "Filter" and "Date added" are there from the start when you
  go to Liked Songs.
- **Opening the queue no longer makes Classic's library list jump.** In Albums, Artists, Podcasts and Audiobooks the
  list on the left lost up to 100 pixels in one frame when a panel opened beside the page, and got them back the same
  way when it closed. It now glides with the panel, and the album or podcast next to it moves along. So do the album and
  artist lists in Local files. A width you set yourself stays as you set it.
- **The filter buttons in Classic's notifications panel are back.** All, Updates, Spotify, New and Activity were there,
  but their row took no width, so the strip under the title looked empty.
- **"Jump to" on a podcast lands on the year you pick in Classic.** It stopped a little too early, with the last episode
  of the year after it at the top.
- **The "Sample" button under "About this book" no longer jumps to a new width (Classic).** For an audiobook you have
  started, it became half as wide again in a single frame once Spotify had sent how long the sample is. It now glides
  there.
- **Your profile picture no longer touches the search box in Classic.** There is a gap between the two at every window
  width. The search box and the buttons beside it keep their size.
- **No crash when the DJ starts on another device.** Wavee could close between the DJ starting on your phone or another
  computer and its first song. It could also close after "Play on this PC" while a DJ played elsewhere, when Spotify did
  not confirm the move in time. The player bar now keeps the song it showed, paused, until the DJ's first song arrives.
  In every theme.
- **A podcast episode that doesn't load lets you try again.** When Spotify refused its details, the episode's page said
  that something went wrong but had no Retry button. It has one now, and an episode that failed because the connection
  was gone loads by itself once you're back online. The page also kept asking Spotify without end for whatever it had
  refused, even after you had gone to another page; it now asks once.
- **The full-screen player knows what a podcast is.** It shows the episode, its show and its cover, and the plus keeps
  the episode, where it used to say "Nothing playing" and its play button was grey. A radio song shows its own name and
  cover. The play button also no longer turns grey for a moment on every skip.
- **The album beside your library list changes size smoothly when the queue opens.** Opening or closing the queue
  swapped the cover and the title for smaller or larger ones in a single frame, and every song under them blinked out
  and faded back in. The cover, the title and the buttons now glide to their new size together with the queue, and the
  songs stay in view (Classic and WinUI, also for albums and artists in Local files; in Zune the songs no longer blink
  either).
- **Opening the queue no longer makes the artist in your library jump.** In Library > Artists, the artist beside the
  list changed its layout in one step in the middle of the queue's slide: the albums and their songs dropped 64 pixels,
  the column of small covers vanished and Follow was drawn anew. Every part now glides to its new place along with the
  queue, both ways, and the page opens in the right layout from the start. In Classic and WinUI.
- **An audiobook you open in Library > Audiobooks has room in a narrow window (Classic).** Beside the list of books its
  chapters were squeezed into what the cover left over, until their names were gone and the times ran over the edge. The
  cover now moves above the chapters when there isn't room for both, as it does in a phone-sized window, and goes back
  beside them when there is. The parts glide when that happens, also when the queue opens or closes, and if you're
  further down the chapters you keep your place.
- **An audiobook's chapters no longer jump up while they load (WinUI).** In Library > Audiobooks the chapters you've
  played fold into one line. The first time you opened a book on this PC they stood there one by one, then vanished
  behind that line, and all the chapters below jumped up. The line is now there from the start, even while Spotify is
  slow or doesn't answer. When Wavee learns only later how far you are in the book, the chapters close up behind the
  line before your eyes.
- **In WinUI, the top of a picked audiobook or podcast stays put when the library opens.** In Library > Audiobooks and
  Library > Podcasts the cover, the title and the buttons were there at once, but when the chapters or episodes arrived
  they vanished and slid up into place a second time. They now stay where they are.
- **The list you're looking at stays put when your connection comes back (WinUI).** When some detail of one of its first
  songs had never been saved, its artists for example, the whole list turned back into grey placeholders for about half
  a second and then drew itself again. Playlists, Liked Songs and albums did this. The songs now stay where they are,
  and the missing artists appear in place.
- **A list that starts with one of your own files opens at once (WinUI).** With a local file among the first twelve
  songs of Liked Songs or a playlist, the whole list stayed on its placeholders while Wavee was connecting, and for a
  few seconds after that, although everything was already saved on your PC. Wavee was waiting for Spotify's answer about
  a file that only you have; it no longer asks.
- **Lyric lines come into focus evenly.** When a line's turn came, or you scrolled the lyrics, its blur stopped part of
  the way and then went all at once. It now eases away to the end. Scrolling the lyrics is lighter on the graphics card
  too: lines out of sight are no longer blurred for it.
- **The line under a playlist's title stays put when your connection comes back.** When the name of the playlist's owner
  or the length of one of its songs had never been saved, the whole line ("60 songs · 3 hr 29 min") went away for up to
  a second and then came back; Classic and Zune showed a loading bar in its place. The line now stays where it is, and
  what was missing is added to it.
- **The mini player's window keeps up with its drawer.** Its lower edge was empty for a moment while lyrics or up next
  opened. The taskbar and Alt+Tab name the song, a double-click on the picture no longer fills the screen, and a song
  you drag far down in up next lands where you let it go.
- **Wavee's window is no longer empty when it comes back by itself.** When a link, the tray icon or a second start of
  Wavee brought it back while the mini player was open, it showed only its background.
- **An open playlist no longer keeps your PC busy while you're offline.** When some detail of one of its songs had never
  been saved, its artists for example, Wavee kept asking Spotify for it and redrew the window all the time, which cost
  CPU and battery. It now asks once, stays still, and fills the detail in when the connection is back. Albums and
  podcast episodes did the same. Retry still tries right away.
- **The title of your own playlist no longer has an empty line around it.** At some window widths, in Classic and WinUI,
  the title took one line more than its words need, so it stood away from the lines above and below it.
- **Resizing the panel on the right no longer flickers.** Dragging the edge of Queue or Lyrics too narrow made the panel
  open and close on every movement, and the page trailed behind it. It now closes once, smoothly, and the song list
  stays in view while you drag.
- **A podcast or audiobook that loaded only in part finishes loading when you open it again.** When Spotify's servers
  failed for a few seconds, the episodes they had not sent stayed without a title, and an audiobook's length and the
  time left in it were wrong, however often you came back to the page. Each time you open it, Wavee now asks Spotify
  once more for what is missing, in every theme.
- **A podcast or audiobook that loaded only in part finishes loading when your connection comes back.** When Spotify's
  servers or your connection failed while its page was open, the page stayed incomplete until you opened it again. It
  now asks for what is missing as soon as you're back online, in every theme, and so do the episodes and chapters beside
  your library's lists. A podcast's trailer shows its length again too: after such a failure that line stayed empty even
  when you came back.
- **A podcast's page no longer jumps while its episodes load.** The page opens with the show and its list; the episodes'
  names, dates and your progress arrive a moment later. The buttons then dropped or hopped aside just as you reached for
  them, and the rows moved, by up to a few rows where the months came in between them. What can keep its place now keeps
  it, and the rest glides: the button that turns into Resume, the words beside it, the months and the rows that make
  room for them. That includes a show you opened before, and a page that failed and fills in later. In every theme.
- **A podcast's own page has room for its episodes in a narrow window (Classic).** In a window a little wider than a
  phone-sized one, and in a larger one with the queue open, the cover left the episodes so little space that their names
  shrank to a few letters and ran into the dates and the buttons. The cover now moves above the episodes when there
  isn't room for both, and goes back beside them when there is. An episode's page does the same for its chapters and for
  what comes next in the show. The parts glide when that happens, and if you're further down the list you keep your
  place.
- **A podcast or audiobook that doesn't load says so, and lets you try again.** When Spotify refused its details, its
  page and its column in your library stayed on grey placeholders for good, with the loading bar running. They now show
  the error with a Retry button, and so does a podcast whose episodes didn't come. An audiobook like that also kept
  asking Spotify without end; it now asks once.
- **An open playlist no longer asks Spotify for the same song over and over.** When Spotify refused to give the details
  of one of its songs, Wavee asked again several times a second for as long as the playlist stayed open, which cost CPU,
  battery and data. It now asks once and stays still. It asks again when you open the playlist again, when you're back
  online and when it has renewed its sign-in, and Retry still tries right away. Albums, upcoming releases and the Canvas
  of the song that's playing did the same, and so did Home's feed, even while another page was open. Home now also says
  so when Spotify refuses its feed or a filter such as Following, instead of loading forever, and opening Home again
  tries once more. Retry on your library's Playlists page asks Spotify again instead of doing nothing.
- **The Notes row in Settings > Appearance has its own icon in Classic.** It showed a gear, because the speech bubble it
  asks for was missing from the icon list.
- **Pages that fade in get sharp evenly.** Several pages, such as a profile, a concert or the library's albums, come in
  slightly blurred. That blur stayed until the page was almost there and then went all at once; it now eases away with
  the fade. With "Lyrics blur" set below 80 %, the lines beside the sung one are a little sharper than before.
- **The mini player and the video window keep their size on a second screen.** When that screen has another scale than
  the main one, both opened too small, and the mini player shrank a little more each time. One that has already shrunk
  stays small until you drag its edge or pick a shape behind the dots.
- **Songs you can't play are greyed out as soon as a list opens (WinUI).** When a list opened before its songs had
  loaded, the ones that can't be played appeared at full brightness and stayed that way until something redrew them:
  songs that aren't available, your own files that aren't on this PC and, offline, every song that isn't saved on it.
  They now fade in greyed, as they already did in Classic and Zune.
- **Closing the queue no longer makes WinUI's library list jump.** In Albums, Artists, Podcasts and Audiobooks, in a
  window a little too narrow for the queue beside them (about 1200 to 1360 pixels), the list on the left sprang to its
  full width or lost up to 60 pixels and got them back, all in the first moment of the queue's slide. It now glides to
  its width, when the queue opens too. So does a list in Classic whose edge you dragged.
- **"All episodes" no longer stands on top of the words beside it on a podcast episode in a narrow WinUI window.** The
  words end in dots where the link begins.
- **A profile page no longer draws its numbers and its Follow button over the playlists in a narrow WinUI window.** The
  head is now as tall as what it holds when the picture stands above the name.
- **Resizing a small window no longer flickers (WinUI).** When you made it taller, the closed queue showed over the play
  bar for a moment. On an album or playlist that was scrolled down, Play, Shuffle and the other buttons vanished from
  the bar at the top for a third of a second each time the page changed between its wide and its small form, also when
  the queue opened beside it. At the top of the page the title and the buttons jumped down over the list before they
  glided into place. And in a mixed playlist the transitions between the songs changed their size at once and lay over
  the next song. All of it now stays in place or glides there.
- **The window buttons stay on screen in WinUI with tabs turned off.** In a window about 1010 to 1220 wide, the search
  box kept its full width and pushed maximize and close past the edge. The search box now gives way.
- **The WinUI title bar shows Wavee's logo.** With tabs turned off, a plain square in the accent colour stood beside the
  app's name.
- **In Zune, an audiobook no longer shows made-up words while it loads.** Its page, and its column in Library >
  Audiobooks, said "placeholder title" in huge type until the book arrived, and then the tabs jumped up. They now show
  the book's own name as soon as Wavee knows it, with grey bars for the rest, and the tabs stay where they are.
- **Podcasts, episodes and audiobooks open without a jump in Zune.** While one loaded, an empty strip stood under home,
  browse, library, recents and playlists, and the whole page moved up when the name arrived. The strip is gone, and a
  page that couldn't load no longer keeps it either. An episode's name and tabs now fade in where they belong; in a
  narrow window a long name pushed the tabs down.

## [0.4.4] - 2026-12-30

### Added

- **The small window's mini player can seek (WinUI).** Point at its progress line and it grows; press or drag along it
  to move through the song, with the time shown above the line. The rest of the bar still opens Now playing.

### Changed

- **Library's Artists tab lists the artists you follow, and only them.** It used to add every artist on an album you
  saved or a song you liked, so the list filled up with names you never followed. Each artist still shows how many of
  their albums and songs are in your library, and searching your library looks through your followed artists.
- **The account menu is a short card in WinUI.** Your name opens your profile, App mode is one System · Light · Dark
  switch, Private session has its own toggle, and Notifications and Friends no longer repeat buttons the title bar
  already shows (Friends stays in the menu in a narrow window, where the title bar has no room for it). The menu no
  longer scrolls in a small window. Your plan reads the way each theme writes it: a plain caption in WinUI, Classic's
  premium green, and Zune's accent label, with no star.

### Fixed

- **WinUI: the title bar is back when you leave full screen.** After half a second or more in full screen it could stay
  missing, with an empty strip at the top and no way to move, minimise or close the window. In every theme, F11 works
  again the moment you leave full screen: for about half a second it did nothing. (#400)
- **Pressing F11 twice quickly leaves the window as it was.** With the zoom on Auto, everything could stay as large as
  in full screen until you resized the window. It now steps back as the window shrinks, not half a second later, and
  Classic keeps the buttons in its title bar (notifications, friends, pin, full screen). (#400)
- **Shuffling a large playlist now draws from the whole list.** A playlist of more than 500 songs only ever shuffled its
  first 500. Every song in it can now come up, and pressing Shuffle starts on a random one. A community contribution from
  @0dm, thank you. (#397)
- **Lyrics spell apostrophes.** A line that arrived as `&apos;` shows the apostrophe, including lyrics already saved on
  this PC. The same song used to flip between the entity and an apostrophe, because one provider leaves `&apos;` through
  and another spells it, and whichever lyric arrives first is the one on screen. A community contribution from @0dm,
  thank you. (#389)
- **WinUI: the side panel docks beside the page in a small window instead of floating over it.** Lyrics, the queue, Now
  playing and Friends open as a docked pane at every width from 641 up, so they no longer cover the page you are looking
  at. In a narrow window the pane gives up width to keep the page usable, and the navigation pane folds to its rail
  while the side panel needs the room (the menu button still opens it). An album, playlist or Liked Songs shown beside
  the pane lays out like it does in a narrow window, with the cover above the title and the compact track list, instead
  of a squeezed wide layout with cut-off titles, and its cover glides to its new place as the pane opens or closes.
- **A small window's Now playing sheet shows the song and its play controls without scrolling (WinUI).** The sheet
  stopped partway up the window and the cover took the room, so the controls were below the edge. It now covers the
  window up to the tabs and sizes the cover, or the canvas, to the space that is left. It also follows your pointer when
  you drag its grabber down, and closes when you let go far enough down or flick it; a tap still closes it.
- **In a small window, the page you open is no longer hidden behind Now playing.** Following a link in the sheet (an
  artist, an album), going Back or Forward, or picking another tab changed the page under the sheet and left it covered.
  The sheet now closes, so the page shows. In a wider window the open pane stays, as before.
- **An album's or playlist's buttons stay on one row in a short, narrow window (WinUI).** Beside the cover there was no
  room for them, so the last ones dropped to a second line. The cover now sits above the title and the buttons there, as
  it does in a taller window.
- **The filters above Liked Songs and playlists line up with the songs (WinUI).** They started further in than the
  header and the list, and touched the header once it stuck to the top while you scrolled. In a small window they are
  the normal size again, with the same area to tap.
- **The line being sung stays in place while you resize.** In the lyrics pane, a small window's sheet, full screen and
  the mini player, every line that wrapped pushed the sung line further down. It jumped back at the next line, or stayed
  off while the song was paused. It now keeps its place all the way through, and so do podcast transcripts.
- **Lyrics open on the line you are at.** Opened for the first time on a paused song, they could show the dimmed start
  of the song until you pressed play. In a long text, such as a podcast transcript, opening it or seeking far ahead put
  the current line too low in the pane until the next one started.
- **Reopening a playlist or album after a restart no longer downloads all of its tracks' details again.** Wavee now
  keeps each track's artists and descriptor chips, and each album's artists, in its local cache. Before, every track in
  a playlist re-asked Spotify for its full details on every launch, which was slow on a slow connection. Tracks the
  cache already holds catch up the first time they are shown after this update. The cache also counts it as a use when a
  page reads something from it, so things you open often are no longer the first to be cleared out.
- **Library keeps showing the album or artist you just removed.** The next one in the list opened in its place as soon
  as Spotify confirmed, so pressing the same button again to undo removed that one too. The page now stays where it is
  until you pick another, and the same button brings back what you removed.
- **The drop panel no longer covers the open queue.** Dragging files over Wavee with the queue, Now playing or friends
  pane open centred the panel as if the pane were part of the page, so its last choices lay over the pane. It now fits
  inside the page beside it.
- **The drop panel's choices stay readable in a narrow window (WinUI and Classic).** Four choices in one row left no
  room for their words, which were cut off ("Add i..."). Where the page is narrower than about 570 pixels they now stand
  two in a row.
- **Menus, flyouts and panels are frosted over a playing video too.** A popup that opens over a video, like the
  Notifications panel from the bell over the Now playing Canvas, no longer turns nearly see-through where it crosses the
  video, with the sharp picture showing under its text: it is frosted across its whole width. In every theme.
- **The notification panel shows its filters (WinUI).** All, Updates, Spotify, New and Activity left an empty gap under
  the panel's header.
- **Korean: the texts for your own video files say "attach" again.** The word was misspelled in 16 texts, in the song
  menu, the messages and Settings.

## [0.4.3] - 2026-12-05

### Fixed

- **WinUI's artist photo, "Featured on" and discography grids look right on big screens.** The artist hero no longer
  zooms into a thin slice of the photo: it fills the card, and on a very wide window the sharp photo keeps the card's
  right end and fades into a blurred copy of itself, so the subject stays whole. An album's "Featured on" and "Similar
  albums" no longer show two huge covers beside the docked side column, and the discography grid grows its covers with
  the window instead of packing in more small ones with cut-off titles.

## [0.4.2] - 2026-12-02

### Added

- **Playlists that say something about each song now show it.** A list like Your Top Songs states, under every row, why
  the song is there ("This held a spot in your rotation for 2 weeks.") and how many times you played it, in a Plays lane
  that sorts. Notes can be turned off from the list's menu. A list that offers its own views shows them as chips above
  its songs (Your Top Songs: Performances, Discoveries, New music, Timeline, Deep cuts); a chip shows that view and
  tapping it again or All goes back to the whole list. In every theme.

### Fixed

- **Manage playlists from the Library's Playlists view in Zune.** Right-click a playlist or folder in the list, or use
  More beside Open playlist, to rename, delete, pin, share or queue it. Deleting a playlist from the Library, the
  sidebar or a card keeps you where you are; only deleting it from its own page returns you to Home.
- **Local files are in Zune's Library.** Zune has no sidebar, so the Library's row now ends with Local files, the way to
  the music on this PC.
- **In-app updates verify the installed version before announcing a restart.** Wavee retries a stale installer response
  and shows how to recover if Windows keeps the previous version. The popup, notifications and Settings show download
  percentages only while Windows reports progress. (#367)

## [0.4.1] - 2026-12-01

### Added

- **Tune in to live radio around the world.** Open Live Radio in Browse to search for stations, add your own stream URL,
  or find saved stations and recent tune-ins. Wavee keeps cached directory results available during an outage and
  reconnects when a station's stream drops.

### Fixed

- **In-app updates verify the installed version before announcing a restart.** Wavee retries a stale installer response
  and shows how to recover if Windows keeps the previous version. The popup, notifications and Settings show download
  percentages only while Windows reports progress. (#367)
- **Artist pages open at the top and Back restores your place.** WinUI fades the page in at its destination, keeps the
  artist name steady as panels move, and uses shorter glides between distant artist sections.
- **The seek bar stays steady during a Mix in Classic.** “Mixing into…” appears below the seek bar while the transition
  plays, and the remaining time stays visible beside the rail.
- **Classic keeps search and the profile button steady when tabs change.** The new-tab button stays visible, and the
  active underline follows its tab.
- **Wavee recovers from graphics device loss during a resize.** The app redraws its window and menus after rebuilding
  the graphics resources.
- **Home keeps the section you were looking at.** Classic anchors the feed to its tiles while the sidebar changes width,
  and its shelves place their cards together as columns change. Section titles use readable text, and See all keeps
  available Home cards when the full section is unavailable. The section and feed grids take turns on screen during
  navigation in Classic and WinUI.
- **Deleted playlists stay out of your Library.** Wavee retries a deletion if the Library changed during the request and
  hides playlists marked deleted while their removal syncs.
- **Wavee opens again if saving a large local music library made it close repeatedly.** Wavee now saves tracks with ISRC
  tags correctly. After updating, it recovers your local index automatically and cleans up the temporary files left by
  the crashes.
- **Music video cards resize together when a side panel opens or closes.** The shelf keeps card widths and spacing in
  sync and preserves your place when the number of cards per page changes.
- **Mixed playlists give titles more room in narrow lists.** Open Track details from the row menu. Transition chips sit
  beneath the titles when covers are hidden.
- **Live radio shows the song and its cover when Wavee can identify it.** The player clears the previous cover as the
  song changes and links verified recordings to their Spotify album and artists while the broadcast keeps playing.
- **Audiobooks fit in Zune's Library detail pane.** Titles and subtitles wrap, and the cover and playback controls stack
  in a narrow pane.
- **Creating and dropping songs into playlists is easier in Zune.** The Playlists pivot has a new playlist button and
  reveals the selected playlist. Library playlist rows and their previews accept song drops, and the insertion cue
  follows the song column. Creating a playlist from a song opens it and adds the song once the playlist is filed in your
  Library.

## [0.4.0] - 2026-11-29

### Added

- **Choose a colour set for light mode and another for dark.** Settings › Appearance › Colours offers a colour set for
  each mode, and App mode switches between them, following Windows when it is on System: Catppuccin Latte, Frappé,
  Macchiato and Mocha, Nord Snow Storm and Polar Night, Gruvbox Light and Dark, Dracula, and Wavee's own Paper and Ink
  (a true-black OLED set with a saturated blue). The accent can come from your colours (Catppuccin's fourteen accents,
  Nord's Frost and Aurora, and so on) or stay your theme's. Every set works in Classic, WinUI and Zune; text colours are
  adjusted where needed so they stay readable, and a mode with a colour set draws on a solid window instead of Mica.
  While a set is on, album art no longer tints the window or leads a page's accent, so the colours stay exact; Artwork
  colours brings that back (the full-screen player and the lyrics keep the cover's colours either way). Pick **Custom**
  to make your own set from six colours (background, surface, text, muted text, accent and an optional second surface)
  with a live preview, starting from any built-in set, or choose **My colour** for an accent of your own. (#184)
- **Drop anything onto Wavee and choose what happens.** Dragging songs, a folder, a playlist file (.m3u, .m3u8, .pls) or
  Spotify links over the window opens a drop panel with the actions that fit: Play now, Play next or Add to queue for
  songs; Play, Add as a music folder or Add to queue for a folder; Play as a queue for a playlist file; Open or Play for
  a link. Every song in a drop now counts, not only the first, and big folders are added in the background with a
  progress toast and Undo. Dropping on the queue inserts at the line, the player bar plays now, a track link dropped on
  one of your playlists is added to it, and a file Wavee can't play says why ("Wavee can't play .wma files yet"). WinUI
  and Classic show the panel as cards; Zune as a band of large text verbs. (#240, drop anywhere.)
- **Drop songs from your PC onto one of your playlists.** Dragging music files (or a folder of them) from File Explorer
  onto a playlist in the sidebar now adds them to it, each as its own local-file row, the same way "Add to playlist" on
  a local song does, and says "Added to <playlist name>". A file Wavee has not seen yet joins Local files first. WinUI
  and Classic (Zune has no sidebar playlists). (#240)
- **Find music on this PC.** With no music folder yet, Local files, On this PC and Settings › Storage › Music folders
  now show your Music and Downloads folders with how many songs each holds ("1,204 songs (238 in OneDrive)", "37 songs ·
  12 videos"), counted from the folder listing without opening a file. Music is ticked, Downloads is not; a folder with
  no songs is greyed. "Add selected" adds the ticked folders; nothing is added until you press it. "Choose another
  folder…" picks any other. WinUI and Classic show it as a card, Zune in its own words. (#240)
- **Manage your folders on On this PC.** The Folders tab's folders are now real cards: they light up on hover and press,
  show a play button and a "⋯", take keyboard focus and open with Enter, and can be listed as rows with the same grid |
  list switch as Albums and Artists. Right-click a folder (or use its "⋯", or the "⋯" beside Play folder on an open
  folder) to play, shuffle, play next or add it to the queue, open it, show it in File Explorer, rescan it, hide it from
  Local Files, remove a music folder from your library, make a new folder inside it, rename it, delete it, or see its
  folder info (where it is, songs, size, formats, when it was last scanned). Right-click the empty area or the
  breadcrumb to add a music folder, make a new folder, rescan or switch the view. Nothing touches your files without
  asking: renaming and new folders check the name first and say in plain words what went wrong (a name Windows refuses,
  a folder by that name, a folder in use), a rename keeps every song as it was (its links to Spotify included), Delete
  only ever moves a folder to the Recycle Bin after a confirmation that names it and its songs (and refuses on drives
  that have no Recycle Bin), and hiding, removing, renaming and new folders can be undone from their notification. Empty
  folders now show too. In all three themes. (#240) (#240)
- **Rename your files, keep several versions of one song, and choose which one plays.** "Rename…" in a file's menu (on
  its row, or on its row under Track details' Versions and formats) lets you call "Savin' Me" "Savin' Me (hardstyle
  remix)". The new name shows only in Wavee on this PC: the file keeps its own tags, and Undo puts the old name back.
  Link a second file to a Spotify song and it becomes another version of that song. "Play by default" on the song's
  menu, or under its versions, picks which one plays everywhere that song shows up on this PC, playlists you follow
  included. The song's Versions list marks that one "Plays by default", and its file mark says which file plays. Pick
  "Spotify's version" to switch it back. In Settings > Playback, "Prefer my files when I have them" (off by default)
  plays your file for every linked song where you haven't picked. Your devices and Spotify are told what really played:
  a file plays as your file, not as the Spotify song. A file you add to a Spotify playlist goes in as its own local-file
  row, so a playlist can hold "Savin' Me" and your remix side by side. (#240) (#240)
- **On this PC's Albums and Artists lists show the picked item beside the list, like Library.** In the list view, on a
  window wide enough for Library to split, the list stands in a column on the left and clicking a row shows its detail
  on the right without leaving the page: an album's cover, name, artist and songs with Play, Shuffle and "Open album",
  and its artist's other albums underneath; an artist's songs and albums. The arrow keys move through the list, the pick
  is remembered, and clicking the artist under an album shows that artist. On a narrow window, and in the grid view,
  clicking an album still opens it as before. (WinUI and Classic; Zune keeps its cover wall.) (#240) (#240)
- **On this PC fills in the rest: Hi-Res labels, Edit home, Review that can remove and re-pair, Pause, and drops that
  land where you aim.** Albums and songs now say how good they are: "Hi-Res 24/96" for lossless audio above CD quality,
  "FLAC", "MP3 320". Wavee reads each file's sample rate, bit depth and channels (checked against ffprobe on real
  files), and the Lossless shelf counts the hi-res songs. "Recently added" now means when Wavee first found a file, not
  the file's own date, so music restored from a backup shows up as new. The collection's numbers are bold and the hero
  says when the last scan ran ("Up to date · scanned 2 min ago"). "Edit home" shows, hides and reorders the Home shelves
  and remembers it. The missing songs' Review dialog gains Remove, and Locate now pairs the one file you pick with the
  song, so it keeps its place in your playlists and queue. The library activity flyout has Pause and Resume, and
  scanning pauses on battery saver unless you turn that off; a folder Wavee cannot read says "Can't read this folder"
  with Fix permissions (and a subfolder can be left out); Settings gains "Pause scanning on battery saver" and "Read
  tags of cloud-only files". Drop songs on the Local Files row or the On this PC page to play them and keep them in
  Local Files, or drop a folder there to add it as a music folder; dragging local files over a Spotify playlist now
  shows the whole reason they can't go there yet. The library's index is rebuilt once on the first start after the
  update. (#240.) (#240)
- **Your own video files play as videos.** A music video you drop on Wavee or add to Local files (MP4, M4V, and MKV or
  WebM where Windows has the codec) now plays with its picture, not as sound only: Now playing's cover turns into the
  video at the video's own shape (16:9 for a music video), with the title and artist still under it, and full screen,
  the mini player and Switch to audio work as they do for music videos on Spotify. The picture and sound stay together
  through seeks. Songs after a video play as before, and a video never crossfades. Every place that shows the song's
  cover (the rows, the player bar, Up next, the Windows media card) shows a still from the video, taken once and kept on
  disk. A video's own title and artist tags are used when it has them. In all three themes. (#240, local videos.)
- **Music folders: Local files plays the music on this PC.** Add folders in Settings › Storage › Music on this PC (or
  from the empty Local files page) and every song in them appears in Local files with its title, artist, album and
  length, offline too. Wavee keeps the list current on its own: new, retagged, moved and renamed files show up within a
  second while it is open, a moved file keeps its place in the list and the queue, and a file that disappeared stays
  listed as "Missing" until it comes back or 60 days pass (30, 60 or 90 days, your choice). The first scan reads the
  music folder at thousands of songs a second and shows its progress on the page; later scans skip every folder that did
  not change. A small status under Local files in the sidebar says when Wavee is scanning, what changed and what needs
  attention, and opens a panel with the details. Songs added while the app is open wear "New" for the session, and a
  change that lands while you are scrolled down shows a pill instead of moving the list. OneDrive files that are not on
  this PC are listed without downloading them. In Classic, WinUI and Zune. (#240)
- **Music folders on a NAS or a network share.** A folder picked on a mapped drive is kept by its network path, so it
  keeps working when the letter changes, and Settings shows it the way you know it ("Z:\Music (\\nas\share\Music)").
  Each network folder says what its share is doing: checked and online, waking up while its disks spin up, slow, needs
  you to sign in (one click opens the Windows sign-in; Wavee never sees the password) or offline with its songs kept and
  a Retry. Songs on a share are read ahead of playback, so a slow or sleeping NAS buffers instead of stalling the song,
  and a song on a share that is offline is refused at once instead of freezing playback. In Classic, WinUI and Zune.
  (#240)
- **A playlist's local files play in Wavee.** A playlist made in the Spotify app can list songs from your computer;
  Wavee showed them greyed. Now each one is looked up in your music folders (by its title, artist and length, as the
  Spotify app names it) and, when the file is there, the row lights up and plays from it in place: from the playlist, in
  shuffle, in the queue, offline too, and when another device asks Wavee to play that row. A row whose file is not in
  your music folders stays greyed and says so ("A local file: not found in your music folders"), and the "can't be
  played" bar counts only those. A row lights up or greys while the playlist is open as soon as a scan finds or loses
  its file. Your other devices see the song the way the Spotify app reports one (the playlist's own name for it, its
  real length), and the play is kept in your listening history. Local files saved to Liked Songs show up there too. In
  Classic, WinUI and Zune. (#240) (#240)
- **Your files and Spotify: covers and correct names for the music on your PC, shown in Wavee only.** On this PC offers
  it once ("Wavee can add covers and correct names from Spotify to 42 albums"); turning matching on looks your albums up
  on Spotify in the background, album first, using only titles, artists and ISRCs from your tags, never paths or files.
  The library chip counts ("Matching · 12 of 48") and one toast says what was found. Review matches lists every album
  and song with its confidence (Exact, Strong, Likely, Check) and why, in plain words ("Same ISRC on 11 of 11 songs",
  "10 of 10 track lengths line up"): Accept, see the field-by-field Details and choose whose info wins, pick another
  candidate, search Spotify yourself, or mark it Not on Spotify, which sticks. Nothing changes until you accept, and
  Exact matches are accepted for you only if you tick that at the opt-in. An accepted album shows Spotify's names and
  covers in Wavee while your files stay untouched, its songs' Versions and formats offer the Spotify version beside your
  file, and Undo or Remove link puts your own info back at once. A song's row menu has "Spotify match…", and Settings ›
  Storage › Music on this PC holds the switch. Untagged files named "Artist - Title" now show that title and artist.
  WinUI and Classic draw the review as settings cards with an InfoBar; Zune in its own voice, lowercase with text verbs.
  (#240, Your files and Spotify, phase 1.)
- **"Add a music folder" from a playlist's greyed local files.** When a playlist lists local files that are not in your
  music folders, the "can't be played" bar now says so ("…a local file that isn't in your music folders") and offers
  "Add a music folder" beside "Hide it", which opens Settings › Storage › Music on this PC. The bar's buttons now slide
  instead of jumping when its count changes ("Hide them" to "Hide it"). In Classic, WinUI and Zune. (#240) (#240)
- **Versions in Track details can be acted on and renamed in place.** Right-click a version card under "Versions and
  formats", press Shift+F10 or the menu key on it, or use its "⋯" on hover, to open the version's own menu: - Play, Play
  next, Play after. - "Play by default", checked on the version the song plays. - For a file of yours: Rename…, Show in
  folder, Find on Spotify and Remove link. - For Spotify's version: Go to album, Share and Save. - For a video of yours:
  Watch and Play as audio. The title of a file of yours is editable where it is. A pencil shows on hover, and a click or
  F2 turns it into a field in the same place. Enter or a click elsewhere renames it, Esc cancels, and the toast offers
  Undo. Spotify's versions keep their titles. On a narrow window the menu opens as the bottom sheet, as a row's does. A
  video of yours shows a frame from the video on its card, 16:9 like a music video, instead of the album cover. "Use as
  thumbnail" in its menu switches between the album cover and the frame. "Choose frame…" lets you scrub the video and
  pick the frame. That frame is also what the album page's video card, the queue and the player show for the video. Song
  rows keep the album cover. (#240) (#240)
- **WAV and AIFF files play.** Local files in WAV (including RF64 and BW64 for files over 4 GB) and AIFF/AIFC now play,
  from 8-bit to 32-bit and 32/64-bit float, with an exact length, sample-exact seeking and gapless joins and crossfades
  like FLAC. Surround files (5.1, 7.1) are mixed down to stereo. Their quality reads like "WAV 24/96" and they count as
  lossless. Files Wavee had already listed as "Can't play: a WAV file" are read again once, so they turn playable
  without a rescan. WAV files that hold ADPCM, µ-law, A-law or MP3 audio still say why they can't play. (#240)
- **Spotify Connect sees the Mix.** While Wavee plays a mixed playlist, the state it publishes carries the mix the way
  the official app does (the mix lens on the context, the playlist's mix settings, and the playing transition's timing
  and curves), so the phone and the other Spotify apps show the playlist as mixed. (#48)
- **Turn off Mix for everyone.** On a playlist of your own, or one you collaborate on, "Turn off Mix for everyone" in
  the Mix menu now turns Mix off on Spotify, so every listener and every device plays the playlist unmixed. Your
  transitions are kept: the note that confirms it offers "Turn on again", and turning Mix back on brings every edited
  transition back. All three themes. **Edited transitions are saved to Spotify.** On a playlist you can edit, Save in a
  transition's editor saves it to your Spotify account, so the official app and your other devices play the same
  transition; "No mix" saves Spotify's "No transition", and Reset to auto puts the pair back on Auto there too. The
  editor says "Saving to Spotify…" while it saves. When you're offline, or Spotify doesn't take the change, the
  transition still plays your way on this PC, the editor says it isn't saved yet and offers Retry, and the pair's chip
  in the list says "Not saved". On a playlist you can't edit, edits stay on this PC as before ("Saved on this PC only").
  The song menu's "Don't mix into the next song" saves the same way. All three themes. **"Listen without Mix" follows
  your account.** Choosing it in the Mix menu now tells Spotify, so your other devices play that playlist unmixed for
  you too, and choosing it again undoes it everywhere. Playlists you set to listen without Mix on this PC before are
  sent to your account once, the first time Wavee connects. When Spotify can't take the choice right away, it applies
  here at once and reaches your account the next time Wavee connects. **Mixed playlists open with their transitions at
  once.** Wavee keeps a mixed playlist's transitions with the playlist on this PC, so after a restart its seams, edited
  transitions and Mix menu are there before Spotify answers; when the playlist page opens, Wavee asks Spotify whether
  any transition changed elsewhere and reads the playlist again only then. (#48)
- **The queue shows the mix.** While a mixed playlist plays, the queue says how the next song comes in ("Mixing · Rise ·
  2.9 s") between the playing song and the next one, and the Crossfade switch says "Mix is on for this playlist" where
  its length usually sits. A mixed playlist's cover carries a small "Mixed" badge. (#48)
- **See and switch Mix.** A playlist Spotify has mixed shows a lit Mix button in its list bar and "Mixed · 2 of 9
  transitions edited" on its meta line. The button turns Mix on for a playlist of your own, or lets you listen without
  it. While a transition plays, the player bar's time reads "Mixing into <next song>". A song's menu in a mixed playlist
  offers "Don't mix into the next song", which makes that one pair a normal track change. All three themes.
  **Transitions in the list, as Spotify shows them.** With Mix on, a mixed playlist reads as one timeline: a thin line
  runs from each song's cover to the next, and between every two songs sits a small chip saying what that transition
  does: "Auto", the preset's name ("Fade", "Rise"…), "Custom" for one with its own curves or styles, or "No transition",
  where the line breaks. An edited transition's line takes the accent, and one Spotify doesn't have yet says so on its
  chip ("This PC", "Not saved"). A BPM · Key column takes the place of Date added. Turning Mix on draws it all in: the
  songs make room, the line and the chips appear one after another down the list, the "Mixed" badge grows out of the
  cover's corner and the meta line hands its words over; turning it off takes them away the same way. Click a chip, or
  tab to it and press Enter, to edit that transition. The Mix menu also offers "Listen without Mix" and "Mix when
  shuffling". All three themes, each in its own look. (#48)
- **Spotify's Mix plays in Wavee.** A playlist Spotify has mixed now plays with its transitions: a pair edited in
  Spotify plays at its saved timing with its own preset (Fade, Blend, Rise, Melt, Slam, Wave, Dissolve, Surge, Afterglow
  and the ones Spotify keeps for itself) and the volume, bass and filter curves Spotify draws for it, at the
  transition's length in bars and with the styles you picked in Spotify. Every other pair gets Spotify's own Auto
  transition, placed where Spotify places it for pairs it does not beatmatch: the same start and length to the
  millisecond. The bass hands over and the filter sweeps as the preset describes, and the song on screen changes when
  the outgoing one is over. Every ingredient Spotify can put in a transition sounds: the bass, mid and treble EQ (a cut
  band is really gone), the filter sweeps, the noise sweep, the echo, delay and reverb (which ring out after the
  outgoing song has faded) and the beat loops. A beatmatched pair plays the incoming song at Spotify's saved speed, then
  eases it back to normal speed in small steps after the transition, and the speed is shown to your other devices as it
  changes. Shuffled pairs get Auto too. A local file, a song you queued, an episode or a video still gets your normal
  Crossfade or gapless join. Auto now beatmatches exactly the pairs Spotify beatmatches: a 2 to 16 bar overlap on the
  downbeats, the incoming song at the speed that lines its beats up with the outgoing one, and the preset Spotify would
  pick. It also picks the same window Spotify picks, to the millisecond: Wavee now reads where both songs have vocals,
  all of Spotify's cue points and the songs' genres, as Spotify does. The curves are Spotify's, the sound is Wavee's own
  mixer, so a transition sounds close to, not identical with, the official app. **Edit a transition the way Spotify
  does.** Click a transition's chip in the list and "Edit transition" opens in the right panel, in each theme's own
  look: both songs with their tempo and key, then every preset by Spotify's name (Auto, Fade, Rise, Blend, Wave, Melt,
  Slam, Dissolve, Surge, Afterglow, No transition, and under More the thirteen Spotify uses for Auto), both songs'
  waveforms around the join with their beats and the volume curves, where you drag the outgoing song to move the mix-out
  point, the incoming song to move where it comes in, the end of the overlap to lengthen it, and a curve's handle to
  bend it, every point snapping to the beat; the curve, the waveforms and the numbers follow your pointer as you drag.
  The length steps by beats, or by bars when the pair is beatmatched. Volume, EQ, Filter, Effects and Looping each pick
  their style, and Beatmatching turns on or off. Hear it, between the two waveforms, plays the transition as you have
  it, unsaved edits included, round and round until you stop it, then puts back what was playing. Undo, Redo and Reset
  to Auto are there, and closing the editor drops an unsaved edit; the expand button opens the same editor across the
  whole page, with an overview of both songs and larger waveforms, and brings it back to the panel with your edits. Save
  writes the transition to Spotify on a playlist you can edit. On a mixed playlist you can't edit, Save asks first, as
  Spotify does: Duplicate Mix makes your own copy with this transition in it and opens it, or Save on this PC keeps it
  here only. A curve you drew in Wavee or in Spotify now plays as drawn. A pair set to No transition, in Spotify or with
  Wavee's "Don't mix into the next song", goes straight into the next song without your Crossfade. **Mix previews and
  Mix over Connect.** When Wavee is the device playing and you edit a transition in Spotify's app on another device,
  each preview now plays on Wavee (the end of the outgoing song, the transition, then the incoming song), and closing
  the editor puts back what was playing, where it was. Wavee offers these previews to Spotify again. Hear it in Wavee's
  own editor puts the song, its position and its play or pause state back afterwards too, and while another device
  plays, the preview is sent to that device instead. A phone or computer controlling Wavee now sees every upcoming
  transition of a mixed playlist, sees the incoming song as playing from the moment it starts (with its speed when
  beatmatched), and sees the song's end at the transition. A mixed playlist started from another device starts on the
  song you picked and plays mixed. Controlling another device that plays a mixed playlist, the queue and the player bar
  show its next transition. **Smart reorder, Duplicate Mix and Premium.** On a mixed playlist you own or collaborate on,
  the Mix menu's Smart reorder asks Spotify for its order for smooth transitions and shows it in place under the list
  bar: every song with its tempo and key and the place it comes from. Reorder moves the songs in one edit, so every
  device sees the new order, and Undo puts the old order back. On a mixed playlist you can't edit, the Mix menu says so
  and offers Duplicate Mix: Spotify copies the playlist with its transitions, the copy lands at the top of your library
  with Mix on, and it opens. Mixed playlists say "Mixed" in your library and in the sidebar's two-line rows. An account
  without Premium sees what Mix needs instead of a Mix action it can't use. (#48)
- **Ctrl+Left and Ctrl+Right skip songs.** Ctrl+Right plays the next song and Ctrl+Left the previous one, anywhere
  except while typing in a text field (there they still jump by word), in every theme. Settings > Help > Keyboard
  shortcuts lists them. A community contribution from @0dm, thank you. (#273)
- **The DJ has its own page.** Opening the DJ from the sidebar, Your Library or Home no longer shows an empty playlist
  with "Couldn't load these songs": it opens the DJ as a station. The DJ's orb breathes and follows the music, and
  swells while it talks; the colours of the set's covers wash softly behind it. What the DJ says appears word by word as
  it speaks, with the artists it names as links, and stays as a quieter line while the song plays. Below it, This set
  shows the song playing (lit while it plays) and the rest of the set, which set comes after it, and the sets you heard
  earlier today. "Let DJ pick" switches the set with one light sweep across the page. "Start your DJ" always starts a
  fresh set, also when the DJ was what Wavee played when it last closed, and the songs up next show their titles and
  artists (a soft placeholder while they load). Before the DJ starts the page holds only what it shows: no empty
  sections and no scrolling. The page also says when the DJ is getting ready, when it isn't on your account yet, when a
  start didn't work (with "Try again"), and when you're offline. Nothing moves while the page is hidden or Windows
  animations are off. (WinUI and Zune in their own look; Classic in its colours.)
- **Spotify's DJ plays on Wavee.** Start DJ from its card on Home, its page or the sidebar, or pick Wavee as the speaker
  for DJ on your phone or desktop (that used to be accepted and then ignored): Wavee asks Spotify for the DJ's session
  and plays its songs in the DJ's order, fetching more as it goes. While DJ plays, shuffle and repeat are off and their
  buttons say "Not available with DJ"; your own shuffle and repeat come back when you play something else. Moving DJ
  from your phone to Wavee, or restarting Wavee while DJ was playing, keeps the song you were on and carries on with the
  DJ's next songs; the DJ does not welcome you a second time. (All three themes.) **The DJ talks, over the music.** Its
  voice comes as in Spotify's own app: a welcome when it starts, an intro before each run of songs, a short sign-off
  after it, and a word after "Let DJ pick". An intro talks over the start of the song it introduces, which comes in
  quietly under the voice and swells up as it finishes (timed to the song's own intro point when Spotify marks one); a
  sign-off talks over the last seconds of a run with the song turned down beneath it. Between the DJ's own songs, each
  fades out on its end point while the next fades in on its start point, instead of stopping and starting. While the
  DJ's voice is playing the player shows "Your DJ" and "Talking · up next:" the song it leads into, with its picture, no
  times and no heart, and seeking waits until the voice is done; repeat-one and moving playback to another device wait
  only until the song has started under the voice. Next goes straight to the music (once the song is playing under the
  voice, past it too), and Previous plays the song the voice belongs to from the start. The voice never shows in the
  queue or in what you played, and a line that cannot be fetched is skipped. **You can read what the DJ says.** Its
  words show where the lyrics would, until the voice ends: on the full-screen player's lyrics and over its visualizer,
  in the side panel's lyrics and the Now playing card, and as the mini player's second line; "No lyrics available" no
  longer shows during a DJ line. **"Let DJ pick", and the queue by segment.** The player bar, the full-screen player and
  the mini player show which segment is on ("DJ · Vibes") and a "Let DJ pick" button that skips to the DJ's next
  segment, keeping the songs you queued. The queue lists the upcoming songs under each segment's name and marks where
  "Let DJ pick" lands; the song the DJ is leading into shows under its segment as the DJ's next song, not as one you
  queued, also while the DJ is still talking over it. The queue's shuffle and repeat switches are greyed while DJ plays,
  and the Classic queue no longer offers to like a DJ line. **DJ across your devices.** While Wavee plays DJ, your other
  devices see what the official desktop app shows them: that DJ is playing, the segment, shuffle and repeat off, the DJ
  talking, and the same fades. Starting DJ in Wavee while another device plays starts DJ there. When DJ plays on another
  device, Wavee shows "Up next" from the DJ instead of "Loading…", the DJ's words, the segment ("DJ · Throwbacks"), and
  "Let DJ pick" only when that device can take it (its tooltip says when the DJ is not ready yet); the times and the
  heart stay hidden while it talks, and moving playback waits until the DJ is done, saying why. "Let DJ pick" on your
  phone works on Wavee. Spotify hears about DJ plays as its own app reports them: each DJ line, the DJ's picks with its
  recommendation ids, and how long the voice and the music, or two DJ songs, played together.
- **Drop songs on Wavee and choose "Add to library".** When you drag songs or videos from Explorer onto Wavee, the drop
  panel now offers a fourth choice beside Play now, Play next and Add to queue: Add to library keeps the files in Local
  files without playing or queueing them, and says "Added 1 song to Local files". In Zune the four verbs keep one width
  when a narrow window wraps the last one onto its own row. All themes.
- **See which songs can't be played.** The bar over a list that holds songs you can't play ("1 song here can't be
  played: it isn't available in your country") has a "Show it" / "Show them" button beside "Hide it": the list narrows
  to just those songs, each with its reason, and the same button, now "Show all songs", puts every song back (closing
  the bar does too). In every theme, on Liked Songs, playlists and albums.
- **Your playlists as a pivot in Zune, and a playlist jump on Ctrl+P.** In the Zune theme, "playlists" is a fifth word
  in the band beside home, browse, library and recents. On a playlist, row 2 lists your playlists: pinned first, then
  the ones you played last (or your own order), and the arrow keys flick between them with the pivot slide. Drop a song
  on a name to add it to that playlist; "edit" folds down a tray to pin playlists, change the order or switch the pivot
  off, and Settings › Appearance › Zune options › Band has the same switch. Ctrl+P opens the command palette straight on
  your playlists in every theme: in Zune as a full-window list in large type with the A–Z letter grid, type to filter,
  Up and Down (Home and End for the ends) to walk the list as it scrolls along, Enter to open, Shift+Enter to play,
  Ctrl+Enter to queue. It covers the page completely, one highlight follows the pointer and the arrow keys (the keys
  keep it while the pointer rests; moving the pointer takes it back), and a click on its empty space leaves it open:
  Esc, Ctrl+P again or opening a playlist closes it. Hover the "playlists" word to see its key.

### Changed

- **The library status under "Local files" reads as part of the sidebar.** "1 needs attention", "Scanning · 1,930 of
  6,016" and "Updated · +133" are now a quiet second line under "Local files" in the sidebar's own caption type, instead
  of a bordered pill that looked bolted on. Clicking it still opens the activity flyout, and nothing in the sidebar
  moves when it appears or goes. (WinUI and Classic; Zune keeps its line in the header.) (#240) (#240)
- **Opening a folder or an album on On this PC moves like opening a page.** A folder (Folders) or an album (Albums, and
  Home's shelves) now opens with a header that shows its cover, name and counts, and the cover flies from the tile you
  clicked into that header (WinUI) while the rest fades in. Back, the breadcrumb or Esc reverses it: the cover flies
  back into its tile and the list you came from is where you left it. An album opened from Albums or Home goes back to
  Albums or Home, not to the Folders tab. The title bar's Back button now steps out of an open folder before it leaves
  the page. Classic and Zune open and close the same way with a quick fade. (#240) (#240)
- **Every song on your PC can be found on Spotify from its own menu.** A song's menu in On this PC now always offers
  **Find on Spotify…** (it was "Spotify match…", and only there once matching was switched on in Settings). With
  matching off it first explains, right there, what is searched, what never leaves your PC and that your files stay
  untouched, with **Turn on and find** or Cancel; then it looks that song up at once and opens its candidates, each with
  why it was proposed, a search box and Not on Spotify. A song's Track details has a Spotify section: what it is linked
  to and why, with Remove link, or "Not linked to Spotify" with Find on Spotify…. The offer on On this PC counts songs
  that have no album too ("…to 1 song", "…to 3 albums and 2 songs"), so a library of loose songs sees it. In Classic,
  WinUI and Zune. (#240) (#240)
- **Renaming a playlist works the same way in WinUI and Classic, and the text no longer moves.** Hover the name or
  description to see a plate and a pencil, then click it (or press Enter or F2) to edit. The text stays where it was,
  fully selected and wrapped on the same words. Save and Cancel appear under it. An empty name keeps Save off and says
  why, and "Saving…" and "Saved" show at the end of the line without pushing the page down. A version card's title in
  Track details renames the same way, in every theme.
- **"On this PC" now looks like the rest of your library.** The page opens with the same plain title as Library, the
  collection's counts under it ("2 songs · 1 artist · 4 minutes", never "0 albums"), your music folders and the scan
  status, and Play all, Shuffle and Add music beside the title. Albums and Artists have Library's toolbar: a "Recently
  added ⌄" sort menu, a Filter box and the grid/list switch with its view and size menu, and they show the same cards
  and rows as Library and Home. Music without cover art shows the usual placeholder instead of a big coloured letter.
  The status under the title and the one in the sidebar now always agree, and the header no longer jumps when a folder
  or the scan line appears. (WinUI and Classic; Zune keeps its own look.) (#240) (#240)
- **A linked song shows on both sides, and a length that is off is never matched for you.** Once your file is linked to
  a Spotify song, that song's own Versions and formats (on its album, in a playlist) lists your file, "Your file · MP3
  320" with its length: play it, queue it, show it in its folder or remove the link from its menu. Spotify keeps playing
  the Spotify version unless you pick your file. The Spotify song's row carries a small file mark. A candidate whose
  length differs from your file by more than a few seconds is now always "to check", with the reason in plain words
  ("Lengths differ: 4:12 vs 3:39"), even when other details agree; it is never accepted automatically, also with "Accept
  exact matches automatically" on. In Classic, WinUI and Zune. (#240) (#240)
- **Your own video for a song is now one of its versions.** Dropping an .mp4 on a track, or Video › Link a video file…
  in its menu, adds the file to your library and links it to the track. It is no longer a separate "attachment". The
  track shows its video mark and offers its video in the player and Now playing, as before. Its Versions and formats
  list shows the file as "Your video · 1280×720". "Play by default" can pick the video, and the song then plays as that
  video wherever you play it. Videos you attached in an earlier version move over by themselves on first start, missing
  files included. Settings › Playback › Linked videos lists them, with Replace, Locate, Show in Explorer and Unlink.
  Unlinking keeps the file in your library. Track details no longer shows a placeholder that never fills for a song
  whose only video is yours. (#240) (#240)
- **A dropped or opened local file shows its own title, artist, album and length.** Wavee now reads the tags of MP3
  (ID3v2.2 to 2.4, ID3v1 and APE), FLAC, Ogg Vorbis, M4A and AAC files, so a file dropped on the window or opened with
  Play ▸ File… appears in Local files under its real name with its artist, album and duration, instead of its file name
  and no length; a file without tags keeps its file name as before. .m4a and .aac files can now be dropped and picked
  too. A local file Wavee names to your other devices is spelled the way the Spotify app spells it (a title with `~` or
  `*` in it no longer differs). In Classic, WinUI and Zune. (#240, the first part of local files.)
- **Your other devices see what Wavee plays from Local files.** While Wavee plays its Local files list, the Spotify app
  on your phone or another computer now shows it the way it shows its own: "Local Files" as the source, the song and the
  ones before and after it named by their artist, album and title (never a folder or a path), the file's real length,
  and no offer to move playback to a device that cannot have the file. A play of a local song is kept in your listening
  history, and a local song's playback is reported the way the Spotify app reports one. When another device asks Wavee
  to play *its* Local Files, Wavee now leaves what it is playing alone instead of claiming to play Local Files while it
  plays something else. (#240) (#240)
- **Local files crossfade and join like Spotify songs.** Between two local files, and between a local file and a Spotify
  song in either direction, Wavee now uses your crossfade, or a gapless join when the crossfade is off, instead of
  stopping, pausing briefly and starting the next song. A local MP3 without a length header (no Xing/LAME block) or a
  raw AAC file still plays to its real end before the next song starts, so a guessed length never cuts off the end of a
  song. A playing local file now also shows its length from the start.
- **Local Files is now "On this PC", a page for your own collection.** The sidebar's Local Files opens a page built from
  your music folders: a hero with a mosaic of your album covers, the collection's numbers (songs, albums, artists,
  hours, how much is lossless), a chip per music folder with its state and the library's activity, and Play all, Shuffle
  and Add music. Pivots switch between Home (Recently added grouped by today, this week and earlier this month; your
  lossless albums; Shuffle by decade from your year tags), an Albums cover wall sortable by recently added, artist,
  title or year, Artists, Songs (the familiar track list), a Folders browser that follows how the files are laid out on
  disk, and Insights (formats and bitrates, tag health, what can't be played, per folder counts; computed on this PC
  only). The page remembers the last pivot. Albums without art show a tile in their own colour with their initial.
  Classic and WinUI share one layout; Zune shows "collection" in its large type, with the pivots and verbs in its band.
  (#240.)
- **Switching tabs on On this PC animates in place.** Moving between Home, Albums, Artists, Songs, Folders and Insights
  now slides the new tab's content in from the side of its tab while the old one fades out, the header shrinks from
  Home's large header to the compact one (or grows back) smoothly, and the tab bar glides with it instead of the whole
  page being rebuilt. There is no blank frame between tabs. Home's header now stays at the top while its shelves scroll.
  (WinUI and Classic; Zune keeps its own pivot.) (#240) (#240)
- **Learn Mix is a dialog.** It opens over whatever is on screen, from the Edit transition's "?", Settings › Help &
  about and the Mix tip, and the editor is still there when it closes. It starts on the finished mix as one living
  waveform, meets the two songs (their tempo and key, with the Camelot wheel and the same rules the editor uses), turns
  the mix on its side so it splits into its parts in 3D, peels the layers off down to a hard cut, then builds it back
  one layer at a time: drag each layer's handle onto its target and hear it with and without that layer. Then try the
  overlap's length and the editor's presets on the same mix. One button always moves on (skip a layer and it is set for
  you), and the progress bar jumps to any chapter. A Tempo and key sheet explains BPM and keys with pictures; it also
  opens from the ⓘ beside the songs in the Edit transition (WinUI and Zune). The lesson's two demo songs now play
  without the digital edge their sawtooth and square sounds had. All three themes, each in its own voice. (#48)
- **Classic's Edit transition panel is easier to read and to use.** Both songs now sit in one card, each with the point
  it mixes at and its tempo and key; a far-apart tempo or a key clash shows as a caution line under them. The presets
  are a grid of tiles, each drawing how its two songs fade, with one line under them saying what plays. Each ingredient
  is a row you open to change it, Beatmatching is a switch that says why it is unavailable when it is, and "Custom"
  shows (with a way back to the preset's own styles) after you change one. Undo, Redo, Reset to auto and Save stay in
  view at the bottom; Save says "Saved" once the transition is saved. Classic only. (#48)
- **Choose a palette by its colours.** Settings and setup show swatches for each light and dark palette in Classic,
  WinUI and Zune. Open Custom to preview your colours across Wavee. Apply saves them, and Cancel restores the previous
  palette.
- **No tooltips on the Top artists names.** In a playlist's Insights (Most liked in Liked Songs), hovering an artist's
  name no longer opens a tooltip that repeats the name and count already on the row. The artist pictures above keep
  theirs. In every theme. A community contribution from @0dm, thank you. (#274)
- **The playlist and album header leaves no empty space under the cover in the WinUI theme.** The cover grows to the
  height of the words beside it (a long daylist title, its description, the countdown and the actions), up to a limit,
  so the cover's foot meets the action row's. The action row stays on one line: as the window narrows, Share moves into
  "…", then Shuffle, Saved and Tune show their icons alone, then Tune moves into "…" as its first item. A title that
  would need a third line uses the next size down. Every change eases. Classic and Zune are unchanged.
- **Library › Podcasts shows a picked show as a plain list of its episodes.** Beside the shows there is now just the
  show's episodes, newest first, one compact row each: the title, the date and length (or the time left, or Played), a
  thin bar while one is under way, and the play button and "…" on hover. A click opens the episode. The show's own page,
  with its header, filters and month groups, is unchanged: right-click a show in the list and choose Open. In Zune, a
  click on the first show while Your Episodes is open now opens that show. All three themes.
- **A smaller download: What's new animations and settings clips now come from Wavee's media host.** Every update
  carried the full What's new animations, the clips behind the explanation badges in Settings, and the offline demo's
  sample data that no listener uses. The app now ships only a still of each animation and clip (the What's new poster,
  each clip's first frame), shows it at once and offline, and fetches the animation or clip from `media.cproducts.dev`
  the first time you open it, then keeps it on your PC; it plays over its still without a jump. The installed app is
  about 14 MB smaller, about 7 MB less to download per update. All themes.
- **Wavee now sends one anonymous count a day, and asks you to accept it first.** So we know how many people use Wavee
  across the Microsoft Store, GitHub and zip downloads, it sends once a day the Wavee version, where you got it, x64 or
  arm64, and whether it is the first count this week, month or ever: no id, no account data, nothing about your PC. The
  setup screen (and, once, the first launch after this update) shows exactly what is sent, with a dated "What changed",
  and Wavee continues only when you accept; declining quits. Settings › Privacy & diagnostics › Anonymous usage count
  shows the last count sent and when. In every theme.

### Fixed

- **Zune's "check again" on a late daylist reads over its cover.** In a narrow window, where the daylist's words sit on
  its cover, the link now takes the same full-strength ink as the line beside it, so it keeps 4.5 : 1 whatever the cover
  is.
- **"Local files" in the sidebar and "On this PC" no longer disagree about a scan.** Opening the page just as a scan
  finished could show "Scanning · 2 of 2" under "Local files" while the page's head already said "Up to date · scanned
  just now". Both now read the same moment of the scan, so they always say the same thing and leave "Scanning" on the
  same frame: after the start-up scan, a rescan, a dropped file or a file arriving in a music folder. (All three
  themes.) (#240) (#240)
- **Folder tiles on On this PC look finished.** A folder with no pictures now shows a single folder mark instead of a
  big folder glyph with a second small folder badge on it, and a music folder is titled by its own name ("Music")
  instead of its whole path, which is now its tooltip; the song count and length stay underneath. Folders with a cover
  or with album covers inside keep their picture or 2 x 2 mosaic with the small folder badge. (#240) (#240)
- **On this PC's Home is useful with songs that have no album.** A library of loose songs (files without an album tag)
  saw only "Every shelf on Home is hidden", though no shelf was hidden: the shelves held albums only. Now Recently added
  shows those songs as cards, grouped by when they arrived ("1 song this month"), Lossless includes lossless songs, and
  Shuffle by decade counts songs that carry a year; a shelf with nothing to show is simply left out. "Every shelf on
  Home is hidden" shows only when you hid them all in Edit home. Music folders with no song Wavee can play show "No
  songs here yet" with Add music, instead of an empty page. In Classic, WinUI and Zune. (#240) (#240)
- **A song you linked to Spotify, and a file you dropped in, are full members of your library.** A linked song now sits
  on its Spotify album in Albums, with Spotify's cover. Its artist card in Artists shows the artist's Spotify picture
  instead of the music-note placeholder. Before, an untagged file linked to "Savin' Me" showed "No albums yet". A file
  you drop into Local Files from anywhere on your PC, music video included, now stays in your library after a restart.
  It shows on Home and in the song count, and has the same menu as a music-folder file, including "Find on Spotify…".
  "Remove from Local Files" takes it out again, with Undo. Every local row with a file behind it offers "Find on
  Spotify…". Video files in your music folders are now listed and counted too. (#240) (#240)
- **On this PC lists your songs again after Wavee starts.** With a music folder already set up, the Songs tab could say
  "Nothing here yet" while the header counted the songs: the files were listed a moment before sign-in finished, and
  signing in replaced the app's catalog, taking the list with it. Wavee now lists the files again in the signed-in
  catalog (nothing is rescanned and nothing is announced as new), so the Songs tab, playing a local file and the Local
  Files playlist work from the first start. (#240) (#240)
- **Local songs no longer show a stray "on this PC" mark.** The small round arrow before "Unknown artist" means a
  Spotify song's audio is saved on this PC; it appeared on some local files and not others, and moved between them from
  one start to the next. Local files (and a playlist's local songs) never show it now: they are on this PC by
  definition. (#240) (#240)
- **Files on this PC play here while your phone is playing.** With Spotify playing on another device (an iPhone, a
  speaker), dropping a song or video on Wavee, double-clicking a row on "On this PC" or pressing Play all sent the play
  to that device, which cannot open a file on this computer, so nothing played. A file on this PC now always plays on
  this PC: playback moves here and the other device stops, as in Spotify's own app. Play all on "On this PC" also works
  again: it played nothing once the list had loaded. (All three themes.) (#240) (#240)
- **Local files you can't play can be dealt with.** A song in Local files that Wavee can't play now says why on its own
  line ("Can't play: a WAV file", "Missing", "Offline") instead of a clipped "Unavailab" in the time column, which keeps
  the song's length. Right-clicking a local song no longer offers what only a Spotify song can do (Save, Share, song
  radio, Video); it adds Show in folder and a way to take the song out: "Hide from Local Files" for a song in a music
  folder (the file stays on your PC and is left out of future scans) or "Remove from Local Files" for a dropped file,
  each with Undo. Local files no longer show a heart. "See which" under "Needs attention" now opens the Review dialog,
  which lists the files Wavee can't play next to the missing ones, each with Show in folder and Hide, so the attention
  count can always be cleared. (#240) (#240)
- **On this PC's tabs (Home · Albums · Artists · Songs · Folders · Insights) have room under their labels.** The
  selected tab's indicator now sits under its label with the same spacing as Windows' own selector bar, instead of
  pressed against the text. (WinUI and Classic.) (#240) (#240)
- **A network share dropped on Wavee is named in its message.** Dropping a share such as \\\\nas\\music on "Add as a
  music folder" said " is now a music folder", with the name missing; it now says "music is now a music folder", and the
  "already a music folder" and similar messages name it too. (All three themes.) (#240) (#240)
- **On this PC's Songs list fits a narrow window.** In a narrow window the Songs list now uses the same compact rows as
  a playlist (no column header, the "..." beside each song) instead of the wide layout's small "#", "Title" and "Time"
  headers, which were too small to tap. (#240) (#240)
- **"Unavailable" is never cut off.** A song you can't play (unavailable in your country, or not released yet) now says
  so at the start of its second line, "Unavailable · artist", and the time column keeps the song's length, as local
  files already did. In a narrow window the time column used to show "Unavailab", and Classic showed "Unavaila..." at
  every width. Pointing at the length still explains why.
- **Local files with no tags no longer look broken.** A song with no artist tag now says "Unknown artist" everywhere an
  artist line shows: the player bar, Now playing, the queue, the mini player, track lists in every theme, the Windows
  media controls and the tray. A song with no cover shows Wavee's music-note placeholder instead of a blank square (the
  player bar showed no thumbnail at all), and a local file's own cover (its embedded picture, or a cover image in its
  folder) now shows in the lists, the player bar, Now playing and the media controls as soon as Wavee has read it,
  fading in over the placeholder without moving anything. (#240) (#240)
- **Zune: opening On this PC or Recents no longer makes the page jump.** The header's second row (the page's tabs and
  actions) briefly disappeared on the frame the page arrived and came back a frame later, so everything under it jumped
  up and down by a row. The header now keeps the row's place while the page brings its tabs. (#240) (#240)
- **Friend activity shows your friends.** The friend activity panel always said "Sign in to see what your friends are
  playing", even while signed in. It now lists what the people you follow are playing, the ones listening right now
  first and then the most recent, each with when they started, and the list follows along as they change songs. An
  account that follows nobody sees the empty panel, and a failed load keeps the rows it had or offers Retry. In every
  theme. A community contribution from @0dm, thank you. (#277)
- **The title bar's buttons no longer go missing until you resize.** In Classic, bell, friend activity, pin and full
  screen sometimes stayed hidden after Wavee started (or a tab closed) in a window that had room for them, and came back
  only once the window was resized. They now appear as soon as they fit; resizing still keeps them from flickering at
  the edge. A community contribution from @0dm, thank you. (#339)
- **A transition edited in Spotify keeps all its settings.** Wavee reads Spotify's saved transitions field by field and
  writes them back the same way, so a pair saved as beatmatched over 2 bars, with an EQ choice or a drawn curve, keeps
  every setting when it is edited in Wavee. A pair saved in Spotify as "No transition" now shows "No mix" and plays as a
  plain, gapless track change, even with Crossfade on, as in Spotify; Wavee used to read it as a 1 ms fade at the start
  of the song. **Mix's bass swap and filter sweeps sound like Spotify's.** The EQ and filter curves now use the official
  client's own value map: the bass drops all the way out (−48 dB, was −26 dB) and can lift up to +6 dB, the low-pass
  opens from 120 Hz to 16 kHz and the high-pass sweeps from 20 Hz to 9 kHz, and the bass swap moves in finer steps. **A
  Mix transition stopped halfway no longer clicks.** A seek inside a transition, or a change to what plays next, used to
  cut the incoming song off in one frame; now it fades out and the outgoing song comes back up over 30 ms. **Wavee no
  longer claims transition previews it cannot play.** Over Spotify Connect, Wavee stopped saying it can play a Mix
  editor's transition previews; the previews another Spotify app sent it while Wavee was playing were dropped. (#48)
- **AAC songs (.m4a) start and seek exactly.** The silent encoder delay at the start of a local M4A file is no longer
  played (about 23 ms before the music), so gapless playback into an M4A joins without a gap, and a seek lands on the
  moment you picked instead of up to 70 ms earlier.
- **Settings › About shows Wavee's own icon.** The About card in WinUI and Classic drew a generic music note in a
  coloured tile; it now shows the Wavee "W", the same icon as the taskbar and the Store.
- **Spotify Connect shows the real audio quality, both ways.** While Wavee plays lossless, your phone's Spotify app now
  shows it as Lossless instead of High: Wavee tells Connect what it actually plays (Lossless, Lossless 24-bit, Very
  high, High or Normal), and says so again when the quality changes mid-session, for example when a lossless key is
  refused and Wavee falls back to Very high. While another device plays, the device flyout says what that device plays
  ("Lossless · set by the phone") and where (its headphones or speaker, as it names them), and the player bar shows the
  Lossless badge when it plays lossless. In all three themes.
- **A crossfade lasts exactly as long as you set it.** The fade now starts at a precise moment and ends on the outgoing
  song's last sample, so a 5 s crossfade overlaps the two songs by 5 s. Before, it started up to a fifth of a second
  late: the songs overlapped by 4.7 to 5 s and the outgoing song stopped just before its fade-out finished.
- **The drop panel stays up while you drag files over Wavee.** Dragging songs from File Explorer over Local files (On
  this PC) no longer hides the panel as soon as the pointer reaches the song list: Play now, Play next, Add to queue and
  Add to library stay reachable wherever the pointer is, and a drop anywhere else on the page does what the chip says
  (Play now; a folder becomes a music folder, as before). The panel also stays up over the sidebar, the player bar, the
  queue and a Spotify song you link a video to: each still takes the drop and says so on the chip ("Link as this track's
  video" is new), the panel just no longer blinks out and back as you cross them. A playlist's cover in Classic and Zune
  takes only image files now, so a song dragged across it no longer hides the panel either. All themes.
- **Home no longer jumps when it finishes loading.** While Home loaded, the daylist and every Spotify section stood as a
  thin line, then grew to full size as they arrived and pushed your shortcuts and the rest of the page down. Each one
  now waits as a placeholder in its own shape and size (the daylist card, the shelves), so the page fills in where it
  stands. The daylist's clock line also keeps one height whether it counts down or says the next daylist is running late
  (with "Check again"), so the card no longer grows a little when it runs late (WinUI, Classic).
- **Ctrl+Left / Ctrl+Right skip tracks while a list row has keyboard focus.** After tabbing into a playlist or any song
  list, the arrow keys a list can't use (Left and Right on a list that scrolls up and down) now reach the app, so
  Ctrl+Left and Ctrl+Right skip to the previous and next song there too. Up and Down still move through the rows, and
  grids keep all four arrows.
- **On this PC's Albums and Artists tabs slide in instead of growing out of a corner.** Switching to Albums or Artists
  grew the whole list out of a dot in the middle of the page, so a cover or an artist's circle seemed to fly in from the
  side and swell into place over the cards that were leaving. The list now comes in from its tab's side and fades in, as
  every other tab does. With "Animation effects" off, the video poster's notices and Zune's second band row now appear
  without a zoom too.
- **Dropping a video on a song in Local files no longer says "That file couldn't be found."** A song row on Local files
  (On this PC) is a file of its own, so it no longer offers to link the dropped .mp4 as its video: the drop goes to the
  page instead, which adds the video to your library and plays it, as a drop anywhere else does. Linking a video to a
  Spotify song is unchanged, and when a link is refused the message now says why (not an .mp4, the file is gone, or
  Wavee couldn't add it to your library) instead of always saying the file couldn't be found. The row menu's Video ▸
  verbs are no longer offered on a local file either. All themes.
- **MP3s no longer skip and crackle every minute or so.** A bug in the MP3 decoder dropped a moment of audio and played
  a short burst of noise right after it, about every 50 seconds in a typical song. Gapless MP3 playback is now exact for
  songs encoded with FFmpeg too, and seeking in an MP3 lands on the moment you picked instead of up to a twentieth of a
  second off.
- **Settings says when your chosen output is missing.** When the output you picked is unplugged or stops responding,
  Wavee plays on the Windows default. Settings › Sound › Output device now names your saved output with "· Not
  responding" and says the Windows default plays until it is back, instead of showing "Match Windows". The timecode
  output picks its own output again when an output comes, goes or stops responding, so it compares against the device
  the music actually plays on, and its list keeps a saved output that is unplugged instead of showing "Choose an
  output".
- **The last song in your queue plays to the very end.** When a queue ran out, the final one or two milliseconds of its
  last song could be cut off. They now play.
- **Recents counts each play on the day it happened, has an Audiobooks filter, and the pinned day heading follows the
  filter.** A listening session that ran past midnight used to put all of its plays on the day it ended, so the
  calendar's days, busiest day and top items could be off by dozens of plays; every song now counts on its own day.
  Audiobooks you played or saved get their own filter in Recents (Zune and Classic), shown only when you have some.
  Switching filter no longer leaves the previous list's first day heading, with its item count, pinned over the new
  list.
- **Songs that aren't available in your country are greyed out, and say so.** A song Spotify won't play where you are
  (no audio for your country and no replacement version) used to look playable and then fail with "This track isn't
  available". It's now greyed out the way the Spotify app shows it, and the reason leads its second line: "Not available
  in your country", "Premium only", the release date for a song that isn't out yet, or "Unavailable". The track details
  say it too. The bar above the list counts these songs by reason, and "Hide them" hides them. Playing one shows a
  notice with the reason, and the queue skips it. A song Spotify replaces with another version that plays in your
  country still plays normally. In all three themes.
- **Clicking inside a highlight in What's new no longer closes it, and dims no longer light up under the pointer.** A
  click on a highlight's picture, its text or the space around them used to close the viewer as if you had clicked
  outside it; now only a click outside the highlight, its close button or Esc closes it. The same goes for the menu
  sheet in a narrow window: a click on the sheet's empty space keeps it open. The dim behind the sheet and the narrow
  window's sidebar no longer turns a lighter grey when the pointer moves over it, and the sheet itself no longer
  brightens. (All three themes.)
- **Zune's Library remembers where you were, opens the DJ as the DJ, and picks a playlist without a flash.** Leaving the
  Library and coming back, with Back or with the "library" word, brings back the kind you were on (playlists, albums,
  …), the playlist you picked and how far both columns were scrolled, even after visiting several other pages or
  restarting. Picking the DJ in the playlists list opens the DJ's own page instead of an empty playlist that said it
  couldn't load its songs. Picking a playlist you have not opened yet starts reading its songs as soon as you press, so
  they are usually there when the pane shows it, and while a list does load the two columns keep their height instead of
  jumping when its songs land.
- **Recents' calendar overview is a real calendar again, and history no longer stops at the first page.** In Zune the
  overview shows a seven-column month grid with square days shaded by how much you played, today marked and the weekday
  letters lined up; the legend and "jump to today" appear once, and the overview panel adds the month's days with music
  and its most played item. Recents now reads every page of your history instead of only the first, and a month before
  the oldest play Spotify keeps says "Play history starts …" instead of "Nothing played", in every theme.

## [0.3.13] - 2026-11-20

### Added

- **Wavee asks, rarely, for a rating or a star.** A Microsoft Store install is asked for a Store rating and a GitHub
  install for a star on GitHub, in a small card above the player bar at a quiet track change: if you already used Wavee,
  once on this update, then at 25 and 100 hours of listening, never more than three times, and never while you type,
  watch video, use full screen or the visualizer, or while Wavee is in the tray. Not now, Don't ask again, or ignoring
  it are all fine, and Settings → About has an on/off switch. The same rating or star link sits in Settings → About, the
  account menu and the after-update summary, in Classic, WinUI and Zune.

## [0.3.12] - 2026-11-20

### Added

- **Lossless in the player bar, in every theme.** While a lossless stream plays, the artist line ends with "· Lossless"
  in Classic, WinUI and Zune (Zune's in its lowercase); hover it for the exact format, such as FLAC 24/96. Settings >
  Sound > Quality has a "Show the Lossless badge" switch to hide it, and when the badge first appears a small tip above
  the player bar asks whether to hide it or keep it. The badge is a community contribution from @0dm, thank you. (#227)
- **Close the bar about songs that can't be played.** Its new ✕ hides it on that list until Wavee restarts; other lists
  still show theirs. A community contribution from @0dm, thank you. (#231)

### Changed

- **The volume slider follows mute.** It glides to 0 on mute and back to your volume on unmute, and a volume step from
  the keys or another device glides too. 0% and 100% sit on the ends of the slider, and a muted slider no longer shows a
  sliver of volume. A community contribution from @0dm, thank you. (#256)
- **A Home shelf's page dots fade in and out in Classic.** When resizing the window changes how many pages a shelf has,
  the dot that comes or goes fades instead of popping.
- **Settings links to Wavee's new website.** The Website link in Settings > Help & about > Links now opens
  www.cproducts.dev/wavee; the source code on GitHub is one row below it, "Source on GitHub".

### Fixed

- **Smooth song changes.** Starting another song or pressing Next no longer lets the old song crackle out for a moment
  or clips the first fraction of a second off the new one, most noticeable on Bluetooth headphones: the old song fades
  out and the new one starts from its very first note, without Wavee closing and reopening your speakers in between.
- **Liked Songs plays on your other device.** While a phone or another computer is playing, clicking a song in Liked
  Songs now starts it there, from that song, instead of stopping the other device. If Wavee cannot start Liked Songs
  there, it leaves that device playing and tells you.
- **Controlling another device tells you when it says no.** While a phone or another computer is playing, a pause, skip,
  seek, shuffle, repeat, queue, volume or video change that the device refuses now shows a notice instead of doing
  nothing. A device that keeps its volume to itself, like an iPhone, shows the volume slider and the mute button as
  locked, and dragging the slider for any other device sends a few changes a second instead of dozens.
- **A playlist started on your other device plays in the order you see in Wavee.** While a phone or another computer is
  playing, starting a playlist from Wavee sends its songs in the order and with the filter you have on the page, and
  starts the very row you clicked, also when a song is in the list twice. An album starts at the song you clicked, and
  an artist's Popular songs play as that artist's Popular list, the way Spotify's own app starts them.
- **Previous, shuffle and repeat on your other device work the way Spotify's own app sends them.** While a phone or
  another computer is playing, Previous lets that device decide whether to restart the song or go back, as its own
  button does, and each shuffle or repeat change reaches it as one command instead of two. Pause, resume and seek are
  sent in the same form as Spotify's app too.
- **Liked Songs on your phone is Liked Songs in Wavee.** When your phone or another computer plays your Liked Songs,
  Wavee names it Liked Songs, opening it goes to Wavee's own Liked Songs page, and that page's play button pauses and
  resumes it. Your other devices also see Wavee's own Liked Songs playback as Liked Songs. While another device plays a
  playlist you started from Wavee, sorting or filtering that playlist in Wavee changes the order there without
  restarting the song, and "Play next" keeps that device's own upcoming and autoplay songs as they were.
- **Up next survives a change made on another device.** When the Spotify app on another device re-sorted or refreshed
  the list Wavee was playing, Wavee dropped every song after the current one. It now keeps them.
- **Space plays and pauses again, and the player bar's keys work.** Space toggles playback anywhere outside a text
  field, also when nothing has keyboard focus (at start-up, after a click on the page). With the player bar focused
  (Tab, or a click on its empty space) Space plays and pauses, Left and Right seek and Up and Down change the volume. In
  every theme. (#232)
- **The volume slider showed 0% at launch, and the mouse wheel over it closed Wavee.** It starts at your volume, and the
  wheel steps it. A community contribution from @0dm, thank you. (#256)
- **Mute is remembered.** A muted Wavee starts muted, and unmuting brings back your volume, also when you muted before
  the first song. A community contribution from @0dm, thank you. (#256)
- **Every slider reaches its ends.** The lowest and highest values sit on the ends of the rail, the thumb moves from the
  first step, and a slider at its lowest value shows no sliver of fill, in Settings, the speed panel, the full-screen
  options and the mini player, in every theme, as the volume rails already did.
- **Because you like shows its songs again.** The open card's song tiles stayed five empty grey boxes once Home had
  refreshed in the background (it does every few hours) and brought new picks: their preview songs were only ever asked
  for once per session. Home now asks for the new picks' songs as they arrive, a pick whose card changed shows its own
  songs instead of the previous card's, and a pick that has none shows its cover instead of empty tiles. All themes; the
  Release Spotlight's songs too.
- **Your shortcuts keep their shape when the window changes.** After the side panel opened or the window was resized,
  the shortcuts grid on Home kept the width it had before: tiles in one row came out different sizes, the last tile ran
  past the edge, and turning the page showed a cut-off piece of the page before it and a tile with no picture or name.
  In every theme, each page is now exactly as wide as the grid and the tiles follow a new width at once. In WinUI and
  Zune, the arrow that appears on hover to go to the next page now sits on the right edge, not the left.
- **The Canvas in the side panel's Now playing follows the panel.** While you drag the panel wider or narrower in WinUI,
  the fade over the Canvas video now resizes with it instead of hanging as a pale box over the picture, and in the
  light theme the thin grey line between the faded Canvas and "Next up" is gone. Zune's panel gets the same fixes.
- **Date added shows whenever the song list has room for it.** A playlist or Liked Songs no longer hides its Date added
  column in a mid-size window or beside a docked queue while the title column has plenty of space (WinUI, and Classic
  and Zune in a small window). In WinUI, where the Album column does not fit, the album moves next to the artist under
  the song title instead of disappearing.
- **Local files in playlists show up.** A playlist's local files show their title, artist and length (greyed out: Wavee
  can't play them yet) instead of empty rows, and their tags, video and Canvas answers are kept instead of being asked
  for again on every visit. A community contribution from @0dm, thank you. (#231)
- **Resizable side panel.** Drag the divider beside a playlist's Insights or an album's About panel to make it wider or
  narrower; the width is remembered. A community contribution from @0dm, thank you. (#229)
- **Find in a scrolled playlist.** The list's search opens wherever the list is scrolled, not only at the top. A
  community contribution from @0dm, thank you. (#230)
- **The scrollbar beside an open side panel takes the pointer again.** With the queue, lyrics, friends or now playing
  panel open, the page's scrollbar thumb and track next to the panel can be grabbed and dragged to the end of a long
  playlist; the panel's resize grip now sits over the gap and the panel's edge instead of over the scrollbar (Classic
  and WinUI). (#255)
- **Playlist scrollbar beside Insights.** With Insights open in a wide window, the song list's scrollbar sits on the
  divider instead of in a gap before it. A community contribution from @0dm, thank you. (#229)
- **Player bar title.** In Classic the title is a link only over its text: the empty space beside a short title no
  longer lights it up or opens the album. A community contribution from @0dm, thank you. (#225)
- **Heart beside the title.** In a wide window the heart in Classic's player bar sits right after the title instead of
  at the far end of its area. A community contribution from @0dm, thank you. (#226)

## [0.3.11] - 2026-11-19

### Added

- **A Home you arrange in place (every theme).** Home is a board of tiles: drag one to a new place, give it another
  size or turn it over to its back. Pin anything to it from the title bar's Pin button ("Pin to Home", beside "Pin to
  sidebar"), and a card that is already on Home shows a pin mark. In WinUI a tile moves whenever you drag it; Classic
  and Zune arrange while customizing, right on Home, with Undo, Redo and Reset in the edit bar. A tile also lifts and
  moves with the keyboard, and its new place is read out.
- **New sections on Home.** Your shortcuts is one grid with pages (touch and pen swipe turn them). Release Spotlight
  shows a followed artist's new release. The Spine Shelf replaces "Because you like": one open card and the rest as
  narrow spines, whose songs play their Canvas on hover, muted until you turn the sound on. Home also gains mood plates,
  a book shelf, artist circles and a daylist card. Grids never leave an empty slot, a shelf remembers the page you left
  it on, and resizing the window glides instead of jumping.
- **New podcast, episode and audiobook pages (every theme).** A show's page has one button that names what plays next
  (Resume, Play newest, Play part 3), episodes that show at rest whether they are new, unplayed, in progress or played,
  filters with counts, search, sort and "New since your last visit". An episode's page has a chapter map drawn to scale
  that seeks on click and a transcript that follows playback. An audiobook's page shows its authors and narrator, genres
  and rating, one Continue button with your progress through the whole book, a sleep timer, its contents, and your
  Premium listening hours with links to Spotify's site to check or top them up.

- **Album covers fly into their page (WinUI).** Clicking an album card on Home, an artist's discography, search or
  "More by" lifts its cover out of the card and flies it into the album page's header while the page fades in quietly
  underneath; Back flies it home into the same card. Press Back mid-flight and the cover turns around where it is; go
  somewhere else and it steps aside. With Windows animations off, or from a card that is mostly out of view, nothing
  flies.
- **Connected animations and the preview sound are in Settings.** Settings > Appearance > Motion has a "Connected
  animations" switch wherever pictures fly into their pages (WinUI today): off, nothing flies and pages swap as before.
  Settings > Playback > Previews on Home turns the sound of the song previews on Home's shelves on or off, the same
  setting as the shelf's sound button ("Also in: Home"); search finds both ("preview sound", "connected animations").

- **Fast navigation (Classic and WinUI).** A new switch in Settings > Appearance swaps pages without the cross-fade: the
  new page replaces the old one at once and settles in from 40 %. It is off by default, which keeps the calm hand-over
  between two pages.

- **Save and Follow in every ⋯ menu.** An album's or playlist's ⋯ menu offers Save, an artist's or show's offers Follow,
  wherever the menu opens, and both write exactly what the page's own heart does. Your own playlists, Liked Songs and
  Your Episodes are never offered a Save or a Follow.

- **See the picture where you are seeking (every theme).** Moving the pointer along the seek bar of a music video or a
  video podcast shows the frame at that moment above the bar, with the time and, on an episode, the chapter; it follows
  the pointer while you drag too. It shows on the player bar, in full screen and on the video's own controls when they
  are wide enough; a small docked video keeps the plain time, and so does a video from your own files or a live stream.

- **Precise seeking on a video.** While dragging the seek bar of a video, pull the pointer away from the bar to slow the
  drag: half speed a little way off, a quarter further out. On a music video the tip names it first: "Pull up for
  precise seeking".

- **Lyrics on the seek bar (every theme).** On a song with timed lyrics, moving the pointer along the seek bar shows the
  line sung at that moment, on a small card that points at your mouse. Settings > Appearance > Lyrics > "Show lyrics
  when seeking" turns it off.

- **Find a setting from the command palette.** Typing in the palette (Ctrl+K) also lists up to three settings that
  match, with where each one lives. They are found by the words people use, not only their names ("dark mode",
  "gapless", "too quiet", "start with windows"), and despite a typo ("crosfade"); Enter opens Settings where the
  setting is. The palette's Theme and Crossfade toggles are gone: both settings come up this way, so a setting is
  changed in one place.

- **A new Settings page in Zune.** Settings opens on "your setup": the theme, sound, notifications, storage, lyrics and
  account at a glance, each one a step into its setting, with what you changed lately under it. The list beside it has
  the home and nine sections (appearance, sound, playback, lyrics & now playing, notifications, startup & system,
  storage, account & privacy, help & about). A "find a setting" field above the list finds settings by the words
  people use and despite a typo, the letters you typed lit in the accent; a result opens the setting where it lives,
  and the setting's name lights up and fades back. Settings whose effect is easier seen than read carry a "see it"
  word that opens a short clip under the row, and settings that also live elsewhere say where. On a narrow window the
  page is a list of the sections with a line on each, and a section opens as its own page. The big "settings" title
  keeps its size at every width.
- **A new Settings page in WinUI, laid out like Windows 11 Settings.** It opens on a home that shows your setup at a
  glance (theme, audio quality, notifications, storage, lyrics, account: each card opens its setting), suggestions and
  the settings you changed most recently. Nine categories sit in the strip under the title (Appearance, Sound,
  Playback, Lyrics, Notifications, System, Storage, Account, Help) in place of the old seven tabs. "Find a setting"
  beside the title lists the closest matches as you type, typos included; pick one to jump straight to it, or press
  Enter for a page of results where every setting can be changed in place. A link to a setting opens its category,
  unfolds its group, scrolls it into view and highlights it briefly. Settings whose effect is easier to see than to
  describe carry an info badge after their name that opens a short explanation.
- **A new Settings page (Classic).** Settings opens on a home that shows your setup at a glance (theme, audio quality,
  notifications, storage, lyrics, account; each tile opens its setting), any suggestions and the last five settings you
  changed, wherever you changed them. Nine categories replace the old tabs: Appearance, Sound, Playback, Lyrics &
  Now playing, Notifications, Startup & system, Storage, Account & privacy and Help & about, with the cards, glyphs and
  motion Classic always had. "Find a setting" beside the title lists the best matches as you type and shows them as
  the real, working settings; Enter or a click opens a setting where it lives, its section opening and the setting
  gliding into view with a short highlight. Settings that also live elsewhere say where ("Also in: Queue"), settings
  whose effect is easier to see than to describe carry an info button that says what changes, and the settings that had
  no row before (output device, podcast speed, the Liked Songs cover, the list columns, the mini player's options,
  private session) are here too.
- **Settings show what they change.** More than twenty settings whose effect is easier seen than read now open a short
  clip of the real app, before and after, in every theme and in light and dark: the lyrics blur, word-by-word AI lyrics,
  the player styles and their finish, the full-screen layout and its spectrum, the mini player's face and colour, the
  countdown before the next video, and crossfade, normalization and loudness as drawings (a tip never makes a sound),
  plus each theme's own: WinUI's navigation pane, row density, artwork in rows, the Liked Songs cover and fast
  navigation; Classic's sidebar, track list style, marquee text and fast navigation; Zune's background. Each loop sits
  in a quiet frame in the theme's colours, with two small dots that tell before from after.

- **Crossfade in the queue (every theme).** The queue, and the full screen's Up next, now have Crossfade right beside
  Autoplay, as the same kind of switch, with its length ("5 s") next to it; the length opens Settings at the crossfade
  duration. A flip here shows in Settings at once, and Settings' home lists it under Recently changed as "from the
  queue".

- **Background blur in every full-screen options popover.** Classic's and Zune's full-screen options now have the
  Background blur slider WinUI's already had (on the Layout tab), the same setting as Settings > Lyrics > Lyrics blur.

- **A ⋯ in the lyrics pane (every theme; Zune's "options").** It opens a small card with the Lyrics blur slider and,
  on a PC that can time lyrics with on-device AI, a status line ("Word-by-word: on") with a link to its settings.

- **App mode with System, and Private session, in the profile menu.** The profile menu's light/dark toggle is now
  App mode with System, Light and Dark, so picking from the menu no longer drops System. Private session (nothing you
  play is added to your listening history) has its switch there too.

- **Right-click the title bar for the window's look (WinUI).** Right-clicking the empty part of the title bar offers
  Backdrop (Mica, Mica Alt, Acrylic, None) and Tabs in the title bar, the same settings as Settings > Appearance.

- **More ways from a setting to where it lives, and back.** The devices list's quality line opens the Audio quality
  setting, and a new last row, "Sound settings", shows the equalizer and normalization at a glance and opens Sound. The
  notifications panel has a settings button (a gear; Zune's "settings") that opens Notifications. In Settings, "Also
  in" now opens the lyrics pane, the devices list, the profile menu, the mini player, a track list, the player bar (the
  remaining-time label takes keyboard focus) and WinUI's title bar menu; a place that cannot open in the window as it is
  (no devices list on a narrow Zune window) is named without a link. Changes made in the mini player's options and the
  Liked Songs cover picker now show under Recently changed too.

- **Gentle tips, at the moment a setting would help (every theme).** When the way you use Wavee shows a setting could
  help, a short tip appears where it applies, in your theme's own look: word-by-word lyrics under the lyrics after a
  while of reading along, Lossless in the devices list, Crossfade at the queue's switch when you keep skipping the end of
  songs, normalization by the volume when you keep adjusting it at the start of tracks, Windows banners in the
  notifications panel, keeping Wavee playing in the taskbar corner (or starting it with Windows) at the top of Home, the
  keyboard shortcuts by the play button, and in WinUI where to change the window's backdrop and how to make pages switch
  at once. A tip that can switch its setting on does it in place and then says so, with a "Change" link to the details;
  the others open the setting in Settings. Tips never take focus, make no sound and never move what you are looking at:
  WinUI shows an InfoBar or a TeachingTip, Classic a slim strip, Zune a single lowercase line. They never appear at
  launch, while a dialog or menu is open or as a song starts.
- **Tips stay rare.** At most one tip on screen and one new tip per session, each shown at most two or three times on
  different days; "Not now" (or ×) hides it for 30 days and a third dismissal retires it, and using the setting
  anywhere retires its tip for good. Every tip's ⋯ (Zune's "more") offers "Don't show tips", the same switch as
  Settings > Notifications > Tips about features, which turns them all off until you turn it back on. When a metered
  connection is what lowers the audio quality, the devices list says so every time ("Lowered on a metered connection").

- **Open in new tab.** The menu of an album, playlist, artist or show offers "Open in new tab" under "Open", and
  anything with a page of its own (a card, a row, a sidebar item) can be dropped on the title bar to open it in a new
  tab (Classic and WinUI).

### Changed

- **Solid player controls in Classic.** Previous and next are filled like the play button and evenly spaced, and
  clicking the player bar no longer outlines the whole bar (Classic and Zune). A community contribution from @0dm,
  thank you. (#228)

- **Where Wavee plays: a new device picker (every theme).** The Devices button opens a "Playing on" card (the device
  in use, how it is connected, what plays, its volume) above two lists: This PC, with Match Windows first, and Other
  devices (Spotify Connect), which comes first while one of them plays, with a button that brings playback back to
  this PC. Outputs are named by the device ("AirPods Max", "Built-in speakers", "USB-C Audio") instead of
  Windows' endpoint names, wear the right icon, say how they are connected (Bluetooth, USB, HDMI, This PC), and a
  Bluetooth headset no longer shows twice for its hands-free mode. Choosing an output now moves the sound there at
  once, without losing your place, and Wavee starts on it next time; Match Windows follows the Windows default. When
  the chosen output is missing or unplugged, Wavee plays on the Windows default instead of going silent, marks the
  output "Not responding" and moves back when it returns. The quality is a chip that opens its setting, and "Sound
  settings" shows the equalizer and normalization at rest. With no other device nearby the list says so in one line.
  Classic uses the same picker as WinUI; Zune draws it in large lowercase words.

- **The theme picker shows each theme as it looks.** Every card in Settings > Appearance > Theme, and in the first-run
  setup's theme step, now shows a real picture of that theme's Home, in light or dark to match the app, instead of the
  same plain blocks for every theme. Zune's theme tiles are now all one width, two to a line in a narrow window.

- **The sidebar's menu offers only what the theme has.** Right-clicking the sidebar offers Layout and Density only in a
  theme that has them (Classic); WinUI's sidebar no longer offers a Classic choice that lasted until the next start.

- **The remaining time on the player bar is reachable by keyboard.** Tab reaches the time label that switches between the
  remaining and the total time, and Enter or Space flips it.

- **Playlists open at once.** A playlist you have opened before shows its saved copy the moment you click, Mixes
  included, and checks for changes behind it; only the daylist waits for its fresh answer. No more placeholder rows for
  a split second.

- **A changed playlist changes row by row.** When the fresh copy differs, each change plays on its own: a removed song
  leaves where it stands and the rows below close up, a new song arrives in its place, a moved song travels to its new
  spot, and a new cover or description hands over in place instead of the whole list repainting.

- **Calmer loading everywhere.** Placeholders are flat and still, with no pulse and no breathing cover tile. When a page
  takes longer than a second, one thin bar at its top says it is still loading.

- **Page switches are cleaner.** The incoming page is complete on its first frame instead of its parts fading in one by
  one, and two pages never wash into each other. Going from one album to another (or one playlist, artist or show to
  the next) is a short 100 ms fade instead of the full page transition.

- **The WinUI library switches like Windows 11.** Choosing Playlists, Albums, Artists or Podcasts keeps "Library" and
  the tabs where they are and slides only the content below them, left or right. Sort, filter, count and rows line up
  on one column under the header and end on its right edge; Liked Songs still opens as its own page.

- **The WinUI artist page lands whole.** Popular arrives at its final rows instead of growing into place, the right
  column comes in with the page, and the blur-rise of the header stays. The section tabs now scroll smoothly to their
  section; a far section arrives from a short lead-in instead of jumping.

- **Pick-one menus mark their choice as Windows 11 does (Classic and WinUI).** Sort orders, qualities and every other
  menu where you pick one option show the chosen one with the combo box's accent pill; WinUI's menu rows also take the
  combo box's spacing.

- **WinUI lyrics pane follows the blur setting,** and the active line and the words being sung stand clearly apart
  from the rest.

- **Settings keeps one of each.** The privacy policy link lives under Account & privacy only (Help & about no longer
  repeats it), the log viewer's path reads Settings › Help & about › Logs, and in every theme's "Find a setting" box
  the first Escape clears what you typed (closing its list) and a second leaves the box.

- **The daylist's options show its clock and its refresh notice (every theme).** Customize Daylist (WinUI), Daylist
  options (Classic) and the back of the daylist strip (Zune) now hold the daylist's two real settings under "For every
  daylist": Clock (Countdown and update time, Update time only, Countdown only) and "Tell me when it refreshes" (Off, In
  Wavee, Windows). They are the same settings as Settings > Appearance > Home and library and Settings > Notifications, so a pick in
  one place shows in the other. In Classic the daylist's ⋯ menu now offers Options too.

- **Zune's app bar offers options for a tile.** Press and hold (or right-click) a Home tile that has options and the app
  bar comes up with "options" and "done"; "options" turns the tile over to its settings. The daylist strip turns over
  too, and its own menu ends in "options".

- **The daylist's settings and its tile point at each other.** In Settings, the daylist clock and "Your daylist
  refreshed" say "Also in: Home > Daylist tile", a link that opens Home with the daylist's options open; a pick made in
  those options shows in Settings' Recently changed as made on Home. The first time the daylist refreshes while Home is
  on screen, the options item in the daylist's ⋯ menu carries a one-time dot (Zune says "options" in the accent).

- **Tune opens in the page, not in a dialog.** On a Mix, Tune opens a strip under the list bar with the Mix's directions
  ("More discovery tracks", "Make it more soft pop", ...) as chips. A direction applies at once and the list rebuilds in
  place; the strip stays open with the direction you chose lit and "Reset tuning" beside it. The Tune button carries a
  sparkle and a blue-to-pink edge in every theme, and lights up while the Mix is tuned.

- **Audiobooks has a book icon** in the sidebar and the command palette, in place of the microphone.

- **New installs start in the WinUI theme.** A first run opens in WinUI, and the setup dialog's theme step shows it
  selected. An install that already ran keeps its theme.

- **One page per show and per audiobook.** A show or a book picked in the library opens the same page it has
  everywhere else, fitted to the library's column, instead of an older second design of it.

- **Zune shows "busy" as a train of dots.** Where progress cannot say how far it is (a search still answering, a
  track still loading, a download finding its size), five small dots rush in, drift through the middle and rush out,
  in place of the sliding block.

- **Concerts follows each theme.** The page's title stands on the page instead of in a card, the filters are one row of
  the theme's own controls (place and dates are drop-down buttons beside the toggles, no longer capsules) with the
  event count at its end, and the shelves are titled like Home's. The filter row stays under the title bar as you
  scroll (Classic, WinUI). A concert's page and an artist's tour dates open with their picture beside the name, as an
  album does, with "Play the lineup", "Interested" and share under it; their sections are titled like Home's, and the
  trail ends on the concert or the artist ("Browse > Concerts > The Wavee Collective") instead of a second
  "Concerts". In Zune, "view event" is a ring like the event page's, the place is the hub's own control and the
  months are lowercase.

- **Setup asks for light or dark, the language and the audio quality.** The theme step now has the app mode and the
  app language under the theme cards, and the playback step has the audio quality: the same rows as in Settings.

- **A larger first-run setup.** The setup dialog is much bigger (1040 x 680 on a normal window). "Is this you?" shows
  the account as a head and says what Wavee does with it, and signing in shows its four steps as a list, each with
  what it does.

- **"See all" opens in place.** A section's "See all" page grows out of the section instead of replacing Home
  with a new page: it opens on the cards the section already showed, holds a place for the ones still loading, and
  Back shrinks it away again.

- **The WinUI title bar is layered like Windows 11's tabbed apps.** The tab row sits a shade deeper than the toolbar,
  still tinted by the wallpaper, and the selected tab is the toolbar itself rising into it: the same surface, with no
  seam along its foot and a hairline round its top. With the backdrop set to None the tab is the window's own colour.

- **Pinned bars show the window behind them (WinUI, Zune).** The bar that stays at the top of an album or playlist
  page in WinUI no longer paints a lighter band across the page.

### Removed

- **Home's separate customize page and the Quickplay strip.** Home is arranged on Home itself, and its pinned tiles take
  Quickplay's place.

- **The daylist's "Live updates" switch and "Pause live updates" menu item.** Neither ever did anything for the daylist.
  Its clock is the only part that moves every second, and Clock > Update time only stills it.

### Fixed

- **Your Episodes (WinUI) showed a stray "7", a dead band and a header out of line.** It stands on the library's column
  now, its header sits over the episodes, and its count counts episodes; Podcasts' counts say which mode they count.
- **A menu over the Canvas showed the panel's buttons through it.** A menu over a playing video or Canvas is frosted
  through and through.
- **Liked Songs drew an empty tile** in the WinUI sticky bar and in search results; it shows its own cover.
- **Your own Liked Songs, Your Episodes and playlists offered Follow** in search results.
- **Saving an upcoming album** from a heart or a ⋯ menu pre-saves it, and every heart on that album shows it saved.
- **A hidden Wavee window kept waking up.** While another window covered it, Wavee woke for every event on the
  desktop; it now stays asleep until it shows again.
- **Video podcasts that are not copy-protected play their video.** Such an episode played as audio only, as if it had no
  video; it now plays its picture the way a music video does.
- **A Lyrics blur change showed one change late while paused.** Turning the blur off left the lyrics pane's lines
  blurred until the next change, which then showed the old value; it now lands at once, playing or paused.

- **An audiobook opened from Home started out as a podcast's page.** It showed a show's layout until the book's details
  arrived, then turned into the book's page; it opens as the book from its first frame.

- **Podcast and audiobook covers did not fly into their page (WinUI).** The show, audiobook and episode pages now take
  the cover a card lifts, as album pages do. A show or book still loading shows the card's cover at once while the rest
  of its page loads, and the cover stays where it is when the page fills in.

- **Expanders open and close in one motion.** On a podcast's page, "About the show" no longer leaves the episode list
  jumping ahead as it opens or rising over its text as it closes: the list follows the panel's edge both ways. Every
  expander (Settings too) now slides its panel out from under its header and back, as Windows' own does, so no half
  line of text is left cut under the header.

- **"See all" on "From artists you follow" opened an empty page titled "Home".** It opens the whole list of releases.

- **Dragging a card on Home moved its whole section (WinUI), and pressing one tilted the whole section (Zune).** A
  card inside a section is pressed and dragged as itself; the section moves from its own heading.

- **Picking a theme during setup closed the setup dialog.** The dialog vanished, the app stayed dimmed and only a
  restart brought it back. The dialog now stays on its theme step in the new theme, with its illustration.

## [0.3.10] - 2026-11-18

### Fixed

- **Wavee could close by itself a few seconds after starting on x64 PCs.** 0.3.8 and 0.3.9 were built with a preview of
  .NET 11 whose compiler left a pointer where the garbage collector could not find it while covers were decoding; a
  collection at that moment ended the app, most often on the first page after launch or when the window came back after
  a long time hidden. Wavee is now built with the released .NET 11 SDK, which does not have the defect.

## [0.3.9] - 2026-11-14

### Added

- **Mini player.** A small window that stays on top while you work, in any shape you drag it to: a strip, a card, a square
  or a tall column, its content following the size; it stays exactly where and how big you leave it. Pick what fills it:
  the cover, lyrics (a karaoke ticker in the strip), the Canvas, the visualizer or a player style (vinyl, CD, cassette,
  reel). It looks like your theme: WinUI's acrylic card, Zune's big type and pink, Classic's album-coloured wash with its
  rippling seek line. Hovering keeps the picture and the title in view and brings the controls in at the foot. Its ⋯ button (or a
  right-click on the window) opens one panel in your theme's look that stays open while you choose (shape, face,
  keep on top, "Colour from album art"): each pick shows at once in the player beside it. Its device
  button opens the player bar's own device picker. Scroll over it to change the volume. Open it from the new button in the player bar (or its ⋯ menu when the bar is narrow), with
  Ctrl+Alt+M, or from the taskbar's right-click menu; the full window hides while it is open and comes back from the art,
  the back button or any way you bring Wavee back, and the music never stops. Opening it and going back are one calm motion:
  the full window fades and settles toward the player bar's art while the mini player grows out of that side, and the reverse
  on the way back. The mini player keeps every frame while you drag it or pick a shape, and its lyrics run at your display's full
  rate. Resizing it from any edge or corner, the picture moves with the window's edge in the same frame: the sides you
  are not dragging hold still instead of wobbling. (#197)

- **Full screen opens on the music video, in every theme.** With a video on, the app's full screen opens on the picture,
  edge to edge, instead of on the cover and lyrics: Video is its first tab, Lyrics, Visualizer, Up next and Artist stay one
  click away. The top bar, the title and the controls fade after 3 seconds without the pointer (the cursor too) and come
  back on any move or key; they also go when the mouse leaves the window. Space, the arrows and the volume keys work as
  before; F11, "Video in fullscreen" and the title bar's full-screen button all open this one full screen. "Switch to
  audio" in the top bar turns the video off. Each theme draws it its own way: Classic with dark pills on the picture,
  WinUI with one floating command bar in the style of the Windows 11 Media Player, Zune with its flat plate, pivots and
  big thin type.

- **Theatre mode in the video full screen.** "Theatre mode" slides a panel in beside the music video: the picture moves
  to the left at its own shape with the title, "Playing from", the artist (photo, monthly listeners, Follow), the song's
  facts and the start of the artist's story under it, and Up next or the lyrics beside it; nothing ever covers the
  picture. "Fill the screen" takes it back, and full screen remembers the choice. Esc in the full picture steps to
  Theatre; Esc in Theatre leaves full screen. The controls come and go with the mouse in Theatre too. Opening and leaving
  full screen glides the picture between the docked card (or the mini player) and the screen.

- **An Overview tab for songs.** When the playing song has no music video, the first tab reads Overview and shows the
  same full screen with the song's own colour in the picture's place: a soft field from the cover's palette, the cover
  and the synced lyrics, in the full picture and in Theatre, with the same controls and the same Esc. When a song with a
  video comes up, the tab turns into Video in place and the picture comes back by itself.

- **Up next shows which songs have a music video.** In the full screen's Up next tab, the Theatre list and the shelf of
  cards over the picture, a song with a music video carries a small film icon. While videos are on, those songs show
  the video's still instead of the cover, so you can see what will play as video next; the rows stay the same height.

- **"Up next in 5" when a music video ends in full screen.** The video's last frame stays, dimmed, and a card counts down
  five seconds to the next track: its thumbnail, title, artist and where it plays from, with Play now and Cancel; the rest
  of the queue waits below it. Cancel leaves the video stopped at its end, and Play starts the next track whenever you
  like; Next, Space and the media keys play it at once. Only in the video full screen and only after a video: songs, a
  video docked or in the mini player, skips and the end of the queue carry on at once as before. Turn it off in Settings,
  Playback, Video ("Count down before the next video").

- **Hide the queue in full screen.** The Up next column beside the lyrics has a small tab on its left edge: it slides the
  column off the right edge of the screen and back, the lyrics stay where they are, and full screen remembers whether you
  left it open.

- **AI word timing for Japanese lyrics.** Japanese joins English, Spanish, Dutch and Korean in the AI lyrics languages
  (add it under Settings, AI lyrics, Languages): a lyric written mostly in kana and kanji is timed character by character (a long vowel mark or
  a small kana goes with the sound before it), and Chinese lyrics, which have no kana, are never sent to it. English
  words inside a Japanese line are placed between their timed neighbours; a line that is mostly English keeps its line
  highlight. Every song timed before is timed once more, since the language decision changed.
- **What's New can show a feature in motion.** A highlight can carry a short looping clip of the real app instead of a
  still; this release's video full screen highlight plays one, at 60 fps, only while it is on screen.
- **Wavee opens where you left it.** The window comes back on the same screen, at the same place and size, maximised
  if you left it maximised. If that screen is gone or its resolution changed, Wavee opens on the nearest one instead.

### Changed

- **Moving a music video between the right panel and the mini player is one smooth motion (every theme).** The picture
  glides from the panel to the mini player's corner, and back, instead of jumping there; the panel slides away (or in)
  with its contents as they were, and the page widens or narrows once, its titles taking their new line breaks on the
  first frame instead of rewrapping step by step as the panel moves. The page's foot makes room for the mini player as
  the picture arrives, instead of cutting off at once, and the "Recently played" tiles change their columns in one step
  (a narrowing page showed twice its rows for a frame).
- **Home keeps still while the right panel opens or closes (every theme).** When the panel's slide (a music video moving
  to the mini player and back, or a window resize) takes Home to another layout, WinUI's daylist card changes shape as one
  motion (the cover, the copy and the clock column ease to their new places, the title cross-fades between its sizes)
  instead of jumping, and its "Following" button fades out of one place before it appears in the other instead of
  showing twice. Zune's "new" releases cross-fade between their row and the place beside the history tiles instead of
  sliding across them (they never leave the page empty mid-slide), Zune's daylist cross-fades between its strip and its
  full-cover form while its height eases, its new title coming in just after the old one has gone (it went blank for a
  moment mid-slide; the two titles never show over each other), and Classic's daylist buttons glide to their new place. With the right panel open on Now playing, Queue,
  Lyrics or Friends, the docked video card fades out (or in) while the panel's contents ease up (or down) into its place,
  and the cover takes over from the card with a cross-fade, instead of the panel jumping by the card's height. The play bar
  and the panel no longer redraw when only the page's layout changes.
- **The controls over a video go the moment the pointer leaves the window, as on YouTube.** In full screen (Cinema and
  Theatre), over the docked, floating and pop-out video and in the mini player, moving the pointer out of the window (off
  any edge, onto another screen or the taskbar, under a window that comes up over Wavee) or switching away with Alt+Tab
  or the Windows key starts their usual short fade at once, with no wait. Moving onto one of Wavee's own menus is not
  leaving, a seek or volume drag keeps them until you let go, and while paused they stay, as on YouTube.
- **The Canvas dissolves into the now-playing panel itself (Classic).** The picture fades out on a smooth curve and the
  panel below it is exactly the panel the Cover style shows, in your window's own colour, instead of a flat dark ground.
  The drifting waves at its foot and the coloured glow under the small cover are gone.
- **The docked and floating video's controls look like the full screen's (Classic).** A seek bar along the bottom of the
  picture with one row under it: play, previous, next and mute, the time, and the volume and "..." buttons. As the picture
  gets narrower the time shows only how far you are, then the volume and then previous and next move into "..." as a row
  of buttons at its top; play and "..." always stay.
- **The Classic player bar has one button for the player views.** Now playing is the button; the mini player and full
  screen sit behind its chevron, set apart from the queue and devices by a thin rule. At the widest bar the "..." menu
  has nothing left to hold and is gone.
- **Icons that say what they do.** The queue is lines with a note, now playing a window with a play mark in its side
  pane, the mini player a window folding into its corner. The video menu shows a docked pane, picture in picture, a
  pop-out window and a crossed-out camera, and its full-screen row reads "Video in fullscreen"; the app's own full
  screen keeps the regular arrows, and the video's is a framed screen.
- **The video full screen's controls sit on the picture, as on YouTube.** A thin seek bar runs along the bottom of the
  picture with one row of controls under it: play, previous, next, mute (with the volume) and the time on the left; like,
  shuffle, repeat, the device picker, "...", the video's settings (aspect ratio, quality, playback speed, where the video
  plays), the full picture or Theatre, and leave full screen on the right. Narrow windows fold shuffle, repeat and the
  device picker into "..." first.
- **Theatre takes the song's colours.** Around the picture the page takes the playing song's colours instead of plain
  black, and the Up next list beside it is an open list on that page rather than a framed card.
- **Up next cards over the full picture lose their frames.** A music video's card is its picture, an audio-only track's
  card is its square cover, with the length on the art.
- **Full screen has a button in the Classic title bar.** It sits right beside minimise, after the bell, friends and pin; the player bar's menus keep the row for narrow windows.
- **Music videos start faster and at the quality you picked.** With a fixed video quality, a video opens at that quality
  instead of starting lower and switching up a moment later: in testing the first frame came after 0.7 s instead of 2.2 s.
- **Menus open faster.** The first menu of a session appears in about 33 ms instead of 72 ms and later ones in about
  21 ms instead of 30 ms.
- **AI word timing on Japanese songs lands closer, and on more songs.** A Japanese line can no longer slide seconds into
  the instrumental break after it or the long intro before it: the aligner knows about how long a line's characters
  take to sing, and one short character timed at zero length no longer costs a line its word timing. In every language,
  a song whose provider line times sit a steady second or two off the music is no longer turned down for it, and a line
  whose words start far later than the line itself keeps its line highlight instead of wiping in the wrong place.
  Measured on 34 Japanese songs against human timing: 9 in 10 characters within 0.59 s instead of 0.74 s, lines more
  than a second off halved, 23 of 27 songs timed instead of 20. Japanese songs timed before are timed once more.
- **AI word timing holds each word as long as it is sung.** A word used to end where its sound began, so short words
  (a fifth of all Korean words) lit for a blink and the highlight then stood still; a word now lasts until the voice goes
  quiet or the next word starts, and a line's last word ends by the time the next line starts, so its last syllable is
  never cut off by the hand-off. A result full of words that short is no longer shown. Every song timed before is timed
  once more the next time it plays.
- **Going full screen with a video is one calm motion.** The picture starts gliding from the panel at once, the page stays
  under the full screen's background as it fades in, and the title, the controls and the top bar follow one after the
  other once the picture has nearly arrived. Switching between the full picture and Theatre moves one title with the
  picture instead of fading out one and fading in another, and leaving fades the controls first, then the picture flies
  back while the page shows through. In every theme.

### Fixed

- **Home moves as one while the music video docks or floats (every theme).** When the right panel slides in or out,
  Recently played no longer jumps from one grid to another: its tiles glide to their new places and the ones that come or
  go fade (Classic). The cover shelves keep their size and let the panel's edge cover or reveal the next covers, instead
  of ballooning and throwing a cover off the page. Classic's "All · Music · Podcasts · Audiobooks" cross-fade between
  their two sizes instead of jumping, and Zune's daylist strip no longer re-flows its buttons and words for a frame
  before it cross-fades.
- **Docking the music video from the mini player no longer shows a black box in the panel (every theme).** While the
  picture glides back into the right panel, the place it lands on shows the panel itself instead of a black plate, and
  the picture is the only thing that arrives there. The same goes for the way out to the mini player.
- **Skipping to the next music video no longer flashes black.** The previous video's last frame stays on screen until
  the next video's first frame is up, and the next picture arrives sooner.
- **Lyrics found for songs whose title is in another script.** A Korean, Japanese or Chinese song listed on Spotify
  under its English title ("I loved you too much to just laugh it off") found no lyrics, though QQ Music, NetEase and
  KuGou had them under the Korean title: a title in another alphabet now counts as unknown rather than as a mismatch, so
  the same artist at the same length (within 1.4 s) is accepted; the sources' own translated titles and "원제 (English)"
  titles are read too. Plain-text lyrics from lrclib were also being thrown away as fake timing; they now show (and the
  on-device AI can time them). Songs that found nothing before are searched again instead of answering from the
  remembered "no lyrics".
- **The mini player's lyrics fade out at the edges, and the AI note is one short line.** On a song timed by the
  on-device AI, the lines above the note were cut off flat and the note itself was faded and took two lines; the lines
  now dissolve at the top and just above the note, and the note reads "AI word timing" on one line (the side pane and
  full screen keep the whole sentence).
- **Music videos showed at the wrong size for a moment.** Going full screen, changing quality or resizing the window made
  the picture too small or too large for a few frames, and a Canvas could show a black column: Windows now stretches the
  picture to its box on every frame, whatever size the video arrives in.
- **A music video stayed frozen on one frame.** After a seek, or when a video came back into full screen, the picture
  could stand still while the song played on, until you pressed pause and play. It now keeps playing.
- **The app froze for a moment during music videos.** Wavee's own drawing waited behind the video's work on the graphics
  chip for 30 ms to half a second at a time, most often at a video switch; it now goes first. Switching tracks also no
  longer spends a frame looking up the next song's lyrics.
- **Entering and leaving full screen showed the old picture for a moment** (small with a border on the way in, cropped
  on the way out): the window now changes size together with the first picture drawn at the new size. Leaving full
  screen also lays the page out once instead of twice.
- **Switching between music videos of different shapes no longer squeezes the old picture.** The last frame of the video you
  leave now stays exactly where and as large as it was until the next video's first frame is actually on screen, and the
  docked video's card keeps the old picture's shape until then, easing to the new one with the new picture. A video
  opened from nothing still reserves its shape at once, and its cover stays up until the picture is there.
- **Menus over a playing video were see-through.** A menu over a video is frosted, and closing one no longer shows the
  video through it for a moment. Long menus, track menus included, scroll inside a short window instead of running off
  its edge; Left closes a submenu that opened on hover.
- **The Home daylist card and the grids under it stepped when the right panel opened or closed.** The card follows the
  panel in one motion, its title picks its size once, and shelves and grids change their number of columns once, at the
  start of the slide. Releasing the panel's divider no longer makes the panel's content jump.
- **Settings descriptions ran out of their rows (Classic and WinUI)** and overlapped the row below; rows now grow to hold
  them, and Classic's descriptions next to a switch get more room at narrow widths. In Zune's narrow settings the
  sentence under each heading was hidden above the list; it shows again. A notice no longer pushes Zune's settings
  rows past the edge.
- **What's New tiles opened their description only on hover;** keyboard focus opens it too.
- **The video full screen's controls blinked at the bottom edge of the picture in Theatre;** moving just below the picture
  no longer counts as leaving it, and clicking the Theatre toggle no longer hides them.
- **The video full screen (Classic): Theatre's about block was missing on big screens and "Read more" sat out of line;**
  Theatre now always leaves room for the title and the about block under the picture, and "Read more" lines up with the
  text above it. Theatre's Up next builds only the rows on screen, so a long queue opens and moves as fast as a short one.
  Skipping from a video to a song no longer hitches, and the saved heart in the full screen's controls no longer jumps
  when the window crosses 1920 pixels.
- **The app kept working under the full screen.** With the full screen up, the window under it no longer ticks its seek
  bar and times or re-draws the player bar, "Next up", the docked video's details, its equalizers or its lyrics on every
  track change, and the full screen's hidden controls stop ticking too; closing the full screen shows everything current
  at once.
- **Switching the video full screen between the full picture and Theatre stuttered.** The picture's move no longer repaints
  the screen under it on every frame, and the Theatre panel and the transport no longer re-blur what is behind them while
  the picture moves beside them (they look the same). While the video fills the screen, the visualizer's clock stops
  instead of running every frame for nothing on screen.
- **The full screen's controls stayed up although the mouse was idle**, also with the mouse on another monitor. A video
  that is still loading no longer keeps them up (a pause, the end and an error still do); resting the mouse on the empty
  part of the top bar or the transport card lets them fade like resting on the picture (only the buttons, tabs and seek bar
  hold them); moving the mouse over the picture or over the lyrics brings them back; and the mouse leaving the window lets
  them go. Each show and hide is now written to the log with what caused it and what held it.
- **The full screen's controls lingered after a menu closed outside the window.** Closing a menu (or ending a seek) with
  the mouse already outside the window now lets them go after the short leave delay, not the whole idle time.
- **The seek bar came back from hidden catching up.** When the full screen closes, the player bar's seek bar shows where
  the song is at once instead of sliding there.
- **Skipping in the video full screen with Up next open hitched.** Every track change rebuilt every row of the list; now
  only the rows that changed update.
- **Esc and F11 left full screen open.** Pressing Esc (or F11) in full screen did nothing, with or without a video: the
  keys went to a part of the screen that did not handle them. They work again; Space and the arrows keep playing, seeking
  and setting the volume.
- **"Synced lyrics aren't available while a video is playing" was cut off** beside the video in Theatre: it wraps now.
- **A Canvas that stayed a still picture.** When the looping video failed to open (its cached loop file had been
  cleaned up, for one), the still stayed over the playing music for the whole track and nothing was logged. The loop is
  rebuilt, a failed open is logged and tried once more, and the loop cache now keeps the canvases you played last.
- **Acrylic over the Canvas in full screen.** The player bar, the Up next column and the view switcher at the top were flat
  dark slabs while a Canvas played behind them. They are frosted glass again: the video shows through them blurred and
  tinted, as the album art does.
- **Full screen follows your player style.** The Canvas plays behind the lyrics only when the player style is Canvas
  (Settings > Appearance > Now playing, or the style chip in Now playing); every other style keeps the blurred album art
  there. Before, full screen played the Canvas whatever the style, so there was no way to turn it off there alone.
- **Lyrics beside the queue in full screen read in phrases.** On a 1920-wide screen the lyrics next to the Up next column
  fell to one word per line; the gap to the column now gives way first, so lines wrap at a readable width.
- **Skipping songs in full screen is smooth.** The cover cross-fades to the next song; the title, the artists and the chips
  fade out first and the next song's fade in after them, drifting in from the side you skipped to; the lyrics fade out
  and the next ones fade in; the Canvas fades through its still into the next picture instead of cutting; and a burst of
  presses settles on the last song without stutter.
- **A scrolling song title kept the wrong edge fade.** The first letters of a title scrolling in the player bar could
  show cut off at full brightness instead of fading in.
- **AI word timing: lines that flashed past.** A line followed by one the model could not time was squeezed to zero
  length.
- **AI word timing only in a language it knows.** A Japanese, Greek, Russian or French song no longer gets English word
  timing made up for it: the language comes from the lyric's script, then the provider's tag, then a clear majority of
  its words, and a song that matches no installed model keeps its line-by-line sync. A line the model could not hear
  stays the provider's line instead of getting invented times, a line keeps the provider's start, and a result with too
  few well-timed lines is thrown away instead of shown or saved. Songs timed before this update are timed again the next
  time they play.
- **A failed language download in AI lyrics.** When adding a language fails, Settings now says which language and why in
  plain words (not on the download server yet, offline, the connection dropped, a file failed its check, not enough free
  space), with Details for the raw reason and Try again for that language; the languages already installed keep timing
  songs. A first setup that stops on a language's file names that language. Every theme lists the languages in one order.
- **The word highlight ran ahead of the words.** The lit edge of a word-synced line follows each word's place in the line
  as it is drawn, so it no longer runs into the next word after short words (Korean especially), in the full screen's
  caption or in Verse; it waits at a pause instead of lighting the next word early.
- **A line lit before its time after a break.** During an instrumental break the next line no longer turns white seconds
  before it is sung when it has no word timing of its own.
- **The lyrics under the full screen's cover were hard to read on light covers;** the soft dark ground behind them now
  adjusts to the cover and stays inside the caption, never over the cover.
- **Verse in Zune hid its current line under the now-playing card;** it stands beside or above the card now.
- **Previous did nothing on the first song after the queue ran out.** With the first song of the list selected and
  nothing playing (the queue ended with repeat off, or playback stopped), Previous now plays that song from its start.
- **Previous, Next and seeking stayed disabled after taking over from another device.** The limits a phone's playback set
  (a one-song list, say) now end once Wavee plays itself, instead of lasting the whole session.
- **The full screen's transport stepped when the window crossed 1920 wide (Classic).** Its controls now glide to their
  new places, the saved heart among them.
- **Zune's switches that can't be changed showed only a grey dot.** A disabled switch (AI lyrics on a PC without an NPU,
  for one) now draws its track under the dimmed knob, on and off.
- **A music video turned a whole monitor black.** On a screen that cannot carry protected video (a monitor behind some
  USB-C docks, for one), the video now shows its cover with "This screen can't show protected video" and why, and the
  song plays on. Move Wavee to a screen that can and the picture comes back by itself; Wavee remembers the screen
  that failed.
- **Wavee could close as a music video started.** Windows' media pipeline sometimes asked the audio output a question
  before the output was ready. Wavee now waits for it, and opens the video once more if it still isn't ready.
- **The whole screen hitched at every switch between music videos.** Skipping from one music video to the next rebuilt
  Windows' protected video pipeline each time, which froze the desktop for about a tenth of a second on some PCs. The
  next video now plays in the same pipeline.
- **A music video that failed on every attempt was opened again and again.** Wavee now gives up after its retries.

## [0.3.8] - 2026-11-08

### Added

- **Album credits in Zune.** An album page names who wrote, produced and played on the record, gathered from its
  songs' credits, and "all credits" opens the full list grouped by role. The song credits sheet, which showed only its
  title in Zune and WinUI, lists everyone again.
- **Storage & cache shows the AI models.** The models that time lyrics word by word on this PC (around a gigabyte
  per language once compiled for the NPU) now count in the "On this PC" total, with their own colour in the bar
  and a row that says how many languages are installed, opens their folder and removes them after asking. Removing
  them stops a lyrics job in progress safely, and the Lyrics settings can download them again. When none are
  downloaded the row shows 0 B and says where to get them.
- **Storage & cache counts the rest of Wavee's data.** A new "Other app data" row covers the lyrics cache, crash
  reports, What's new, podcast transcripts and modules, so the total matches what Wavee keeps on this PC.
- **Spotify Canvas.** When the playing song has a Canvas (the short looping visual artists add to their tracks), it
  plays in full screen behind the lyrics and the queue, and in the Canvas player style, where it fills the Now playing
  panel edge to edge with the song's title over it (in Classic it ends in a slow wave in the album art's colours, over
  the plain panel). In light mode the text over the Canvas stays light on a soft shade and the video fades into the
  light panel below it, and the panel's rounded corner cuts the video. It grows with the panel's width. It is silent, loops without a seam, and pauses while you cannot see it.
  Wavee asks for it only for the song that is playing and the next two in the queue, keeps the videos on disk, and
  shows them offline for up to 30 days. A song without a Canvas looks the same as before.
- **Resize the docked music video.** Drag the handle under the video in the side panel to make it taller or
  shorter; double-click puts it back, the arrow keys work too, and Wavee remembers the height.
- **Show Canvas** setting under Settings > Playback > Video, on by default. Turned off, no Canvas is fetched or shown
  anywhere.
- **Music videos with Spotify Connect.** Wavee now tells your other devices which songs have a music video, as the
  official app does, so Spotify on your phone or computer shows its video switch while Wavee plays. Switching between
  the video and the song from another device switches Wavee too, and a music video started from another device opens
  as a video in Wavee.
- **Switch another device's video.** While a phone, computer or speaker plays, Wavee's video button switches that
  device between the video and the song. Instead of a "Loading…" that never ended, the video panel says which device is
  playing, with a Play here button, and "Up next" shows the songs in that device's queue.
- **Playlists that play their videos.** Spotify's "Video" choice on a playlist now plays the music videos. Playlists
  without it, such as Today's Top Videos, have a Video option in their "…" menu, and Wavee remembers it for each
  playlist. A playlist set to video shows how long each video is.
- **Pin by dragging in Zune.** Drag a playlist, album or artist onto "pinned" to pin it, and right-click a pin to open
  it, unpin it or move it. While you drag a playlist, the preview shows the playlist itself.
- **Scroll over the volume slider to change the volume.** Each notch of the mouse wheel moves it 5%, the same as the
  arrow keys, on the player bar, the volume popups and the full screen player. (!220)

### Changed

- **WinUI theme: pages move like Windows apps do.** Changing pages in the WinUI theme now uses the navigation
  transitions of WinUI itself instead of fading the whole page as one block. A page opened from the navigation pane
  rises into place, a card or row opens its album, artist or playlist with a short zoom, and Back plays the reverse.
  The library's pages and the artist page's Overview, Albums, Singles & EPs, Appears on and About tabs slide in from the
  side of the tab you picked. The parts of the new page arrive one after another, the header first, then the sections,
  rows and cards that are on screen, and the whole page is in place within about half a second. A page that is still
  loading enters with its placeholders, and its content fades in where they stood. With Windows animation effects
  turned off, pages just fade. Zune and Classic move exactly as before.
- **WinUI podcast pages look like WinUI.** In the WinUI theme the show page's header reads as one line ("publisher ·
  rating · episodes · weekly · since"), the played counts sit under it, and Follow shows its check. At Compact the
  Resume button fills the row beside a square Following button. The show's About, topics and (on large windows) its
  details stand beside the episodes, or under them on small windows. The episode page has WinUI buttons for Mark as
  played and Save, a WinUI tab bar, and About and Chapters beside the Transcript. The podcasts library opens on a
  "Library" heading with tabs for each kind, and the selected show's panel uses WinUI's buttons. The Continue and
  "New since you were here" sections stay at the top of the episodes.
- **More Popular songs beside a tall side column (WinUI).** On a WinUI artist page with two columns, Popular shows as
  many songs as fit next to the latest release, discography and artist pick (up to ten), so the space under it is no
  longer empty. Pages of the song list follow that size. Artists whose columns already line up keep five.
- **The artist's About card in WinUI.** The card no longer looks clickable without doing anything: it shows the
  monthly listeners and world rank, and "Read more" opens the full biography with the artist's photos in place.
- **Artist photos keep the face in view.** The About card's photo is cropped around the faces it finds, and a tall
  portrait without a detected face keeps its top, instead of showing the middle of the picture.
- **Release cards open the album; the arrow shows its songs.** On an artist's Singles & EPs and other release grids,
  clicking a card opens the album like any other card. The arrow after "1 track" is now a proper button with hover and
  focus states: it opens the songs inline under the row, and closes them again. The panel opens and closes smoothly
  instead of drawing rows over each other for a moment.
- **Fewer hitches while scrolling and changing pages.** Wavee now reuses graphics memory instead of handing it back to
  the graphics driver in the middle of a frame, so the slowest frames while moving between pages take about half as
  long to reach the graphics card. A page that slides in is drawn from one picture instead of being redrawn on every
  frame. To do this Wavee keeps up to about 30 MB more graphics memory while it runs.
- **Crash reports explain sudden closes.** When the .NET runtime closes Wavee itself, the crash report now keeps the
  runtime's own reason and how long Wavee had been unresponsive, under your existing diagnostics settings.
- **Crash reports say what led up to the crash.** A report now lists the app's last events (the kind of page, a track
  starting or skipping, the window being minimized or restored, a graphics reset or GPU switch, memory clean-ups), which
  native component the crashing thread was in, the graphics driver version and any overlay loaded into Wavee. Nothing
  personal is in the list, and sending a report stays your choice.
- **A crash in native code is reported as itself.** Wavee's crash hook no longer turns some native crashes into a
  "fail fast" with no details; they now arrive with their real error and a memory snapshot.
- **No crash loop on playback.** If starting a song crashes Wavee twice within a few launches, Wavee shows those songs
  as unavailable for that version instead of crashing on every start. An update, or a week without the crash, brings
  them back. (#217)
- **The video mark in every song list.** A song with a music video shows the video mark in every list. The playlist,
  album and Liked Songs tables of the WinUI theme were missing it.
- **"Watch the official video" plays it.** The card on an album page now plays the music video.
- **Spotify links open in Wavee.** A link to Spotify in Wavee's notifications, Windows notifications, playlist
  descriptions, artist biographies and these release notes opens the page in Wavee instead of the browser, and a link
  to a song plays it.
- **The first video opens sooner.** Wavee gets video playback ready as soon as a song that has a music video plays, so
  the first video opens up to about a second sooner. Listening to songs without a video does none of this work.
- **Exact seeks in a video are about 30 % faster.**
- **A smoother queue.** The queue draws only the songs you can see, so pressing Play does about half the work and
  starting a playlist no longer hitches. Dragging a song in the queue slides the others into place.
- **Menus stay open while you use them.** Clicking inside a flyout no longer closes it. Submenus open after a short
  pause and stay open while you move the pointer toward them, also several levels deep, and the arrow keys move
  through them.
- **The WinUI artist page stays put when the navigation pane opens or closes.** Its right-hand column used to fly
  across the page; it now reflows in place, and other pages resize the same way while you drag the window's edge.
- **One player style for Now playing, for everyone.** The Cover/Player switch, the style gear and its Finish, Size,
  Speed, Sleeve and Background options are gone. Now playing has a single style: Cover (the default), Canvas,
  Visualizer, Vinyl, CD, Cassette, Reel-to-reel, Pocket, Hi-fi, Skin or Metro. The chip beside the heading opens a
  picker right in the art: step through the styles with the arrows, the dots or a swipe, see each one live, then
  Done or Cancel. Only Vinyl and Pocket have finishes, and the record spins at 45 for singles and EPs, 33⅓ otherwise.
  Your old choice carries over, and the same setting is in Settings for every theme, no longer only in Developer mode.
- **Menus and drop-down lists mark your choice in each theme's style.** In Zune the chosen item has an accent dot and
  accent-coloured words, in Classic an accent dot on a lightly highlighted row, and in WinUI the check and the pill of
  Windows 11's own controls.
- **WinUI drop-down lists react to a press.** The selected item's pill squishes when you press it, as in Windows 11.
- **Save from the "…" menu in Zune.** An album's or playlist's "…" menu now has "save to your library" (or "remove
  from your library"), the same as the save button in the band. Your own playlists don't show it.
- **The video menu says what is set.** Its rows show the current aspect, quality and speed, check marks show what is
  playing, and right-clicking the video opens the same menu.

### Fixed

- **The CD player style spins calmly.** The disc turned at a real CD's 200 to 500 rpm, about 44 degrees from one frame to
  the next, so its printed cover strobed and blurred instead of turning. It now turns at a steady, readable speed that still
  slows a little as the disc plays, spins up and coasts down like a motor, stops when you pause and holds still with
  Animation effects off. The disc now sits half out of its jewel case with the cover printed on it. The rainbow sheen shows
  only at its rim and centre, around a clear ring and the player's clamp.
- **The Vinyl player style plays like a turntable.** The tonearm swung the wrong way, so the stylus never reached the
  record. Now it drops onto the first groove when you press play, moves inward as the song plays, lifts when you pause,
  crosses to where you seek and goes back to its rest. When you skip, it lifts from where it is instead of first jumping
  out to the edge of the record. When the queue ends, the arm rides the run-out groove and returns,
  because the deck no longer mistakes the stopped player's position for a jump back to the start. The record has a paper
  label, smooth gaps between songs and a sheen that stays with the light as it turns. It sits on a graphite turntable
  with a machined platter, a straight arm with a counterweight and headshell, an arm rest and a power lamp that is lit
  while the motor runs.
- **The artist photo shows again behind its name.** In the Classic theme the light or dark veil under an artist's name,
  bio and buttons covered most of the photo since 0.3.6, so the picture was barely visible, worst in light mode. The
  veil is back to 0.2's: strong at the left edge and fading out behind the copy, so the photo shows across the hero.
  It now reads each photo and stays stronger only as far as that photo needs for the text to stay readable (a bright
  photo in dark mode, a dark one in light mode).
- **Pages no longer guess whether they are stuck.** Artist, album, playlist and search pages know whether their data
  is loading, there, missing or failed, show exactly that, and recover by themselves when the connection comes back,
  instead of waiting on a 10-second timer.
- **The daylist's picture fills its whole card on a narrow Home.** In the Classic theme at the narrowest size, the
  daylist card's picture stopped at a hard line two thirds of the way down, with the title, tags, buttons and countdown
  on a flat plate under it. The picture is now the whole card's background and fades smoothly behind the text.
- **Repeat All repeats the playlist, and only the playlist.** With Repeat All on, Wavee no longer plays
  suggested songs from outside the playlist or album, with or without shuffle: after the last song it starts again
  from the first, and songs you queued or that Autoplay picked do not come round again. (#215)
- **Next moves on under Repeat One.** Repeat One still replays a song when it ends, but pressing Next now plays the
  next song and switches to Repeat All, as Spotify does. (#215)
- **Autoplay only continues when your music ends.** With the Autoplay setting off (Settings > Playback), playback
  stops at the end of the playlist, even if suggestions were already in the queue; with it on, suggestions only play
  after the last song and never while Repeat is on. The queue only shows the suggestions when they will play. (#215)
- **Shuffle covers the whole playlist.** Turning shuffle on mixes in the songs before the current one too, and never
  mixes suggestions in among the playlist's own songs. Turning it off puts the playlist back in order and carries on
  from the song that is playing. (#215)
- **Previous on the first song** restarts it, and with Repeat All on goes to the last song; it used to do nothing.
  Repeat All on a long playlist started part-way now also comes back to its first song. (#215)
- **Repeat on another device.** Changing repeat while another device plays now sets that device to exactly the mode
  you chose; going from Repeat One to off or to Repeat All used to leave it repeating the song.
- **WinUI library sort and view menus look like Windows.** In the WinUI theme the library's sort is a button saying the
  order in force ("Recently added") whose menu lists the orders in sentence case under "Sort by", with Ascending and
  Descending below; the view menu lists the four views and the grid sizes the same way. The lowercase word rails,
  "more" and the bold "alphabetical" button from the Zune look are gone from WinUI; Classic and Zune are unchanged.
- **WinUI podcasts and shows follow the WinUI design.** A show's episodes are filtered with a WinUI pivot ("All · 14",
  "Unplayed · 10"), sorted with a "Newest" menu, and the headings, the Continue card and the episode rows use WinUI's
  type and the accent color instead of the show cover's color. Following a show reads "Following" next to Resume.
- **The player bar stays still when you skip.** Skipping a song no longer moves the play controls, the seek bar, the
  heart or the buttons on the right. In the WinUI theme the play controls sit in the middle of the bar, the song title
  has a fixed space, and the video button stays in its place, greyed out for a song without a video. The controls,
  the lyrics button and the times also stay as they are while the next song loads, instead of greying out or
  showing 0:00 for a moment.
- **No crash after a long time minimized.** Restoring Wavee after it sat minimized for hours on a big playlist, artist
  or Liked Songs page could crash it on the first frame.
- **No crash when a song starts as the play log saves.** The play log and the visit history now take their snapshot on
  the UI thread, so a song starting at the moment the save fired can no longer crash Wavee.
- **Zune titles are never cut at the left.** A large playlist or album title that hangs into the margin draws its
  first letter whole, and its focus ring and edit underline sit where they belong.
- **Pages settle without jumping.** A show's header grows smoothly as its details load instead of dropping the episode
  list in one step, and the Zune band keeps its place until the next page has landed.
- **Artist pages no longer load forever.** An artist page could stay on its grey placeholders for good, most often
  when you opened the artist of the song that was playing: its top tracks arrived last and the page never noticed.
  It now shows as soon as everything has arrived, and an artist whose details stopped coming shows "Something went
  wrong" with Retry instead of loading forever.
- **No page waits forever.** An artist, album, playlist, show or episode page now knows the moment its details stop
  coming (an answer without them, a failed request, no connection) and shows "Something went wrong" with Retry right
  away, instead of loading for good or for a fixed wait. While Wavee cannot reach Spotify a page says it is offline, and
  it fills in by itself once the connection is back. The log names the page and what it was waiting for
  (`page.failed`).
- **Status bars stack when they do not fit.** A title and message that would not fit on one line now sit one above the
  other instead of squeezing side by side and wrapping, at any width.
- **No empty band under an artist's concerts, merch or gallery.** On the artist page, "Upcoming concerts" left about
  170 px of empty space under its date cards, and the gallery about 70, because their rows were sized for album
  covers. Each row is now as tall as its own cards, in every theme. Merch cards all share one height, so a two-line
  name no longer runs past the row.
- **The time keeps running in video mode.** The time and the total no longer stand still and then jump while a video
  plays.
- **Turning video off resumes the song where the video was.**
- **Dragging the seek bar no longer freezes the video.**
- **No "protected content" error on the first video.** A rare failure stopped the first music video after starting
  Wavee.
- **No wait when turning video on.** Turning video on could stall for up to 10 seconds.
- **Video plays at Wavee's volume from the start.**
- **Full screen opens on the monitor the video window is on.**
- **Video stays on when you skip.** Going to the next song keeps the video on when that song has one.
- **Spotify's mixes can be saved again.** Mixes Spotify makes for you, such as "Comforting Mix", were treated as your
  own playlists, so there was no way to save them. In every theme.
- **One selected item in the sidebar.** In the Classic and WinUI themes the sidebar could show two items selected at
  once.
- **The "Playing on …" line fits in Classic.** A long device name now ends in "…" instead of being cut off.
- **No restart on Snapdragon X PCs.** Blurring in the background could crash the graphics driver and restart Windows
  on Snapdragon X devices.
- **Playback speed works for video podcasts.** Changing the speed of a video podcast used to leave it playing at normal
  speed. For a music video the speed is greyed out and says "Podcasts only".
- **A video's quality no longer carries over.** A quality you picked for one video no longer holds the next video at
  the wrong quality.
- **Auto quality switches promptly.** Turning a quality choice back to Auto used to keep the lower quality for over a
  minute; the best quality for your connection now returns within seconds.
- **Always on top stays off when you turn it off.** A video window that went back into Wavee while on top came out on
  top again even after you turned Always on top off.

### Security

- **Built on .NET 11.** Wavee carries its own .NET runtime, and this release moves it to .NET 11 (release candidate 3),
  which also fixes an out-of-bounds write in the Brotli decoder (CVE-2026-111497).

## [0.3.7] - 2026-10-26

### Changed

- **WinUI and Zune are there for everyone.** They were only offered with Developer mode on, so most installs, the
  Microsoft Store one included, never showed them. Settings > Appearance > Theme now lists all three.
- **WinUI uses the new What's new page,** the same one as Wavee Classic.
- **What's new shows more at a glance.** The biggest highlight shows its description without hovering on every window
  but the narrowest, and the changes filter says how many changes each section has: All (52), Added (5), and so on.
- **The artist header shows more of the photograph.** The panel behind the name and buttons now fades out toward the
  top of the header, where there is no text, instead of covering it in a flat colour; the text stays as readable as
  before.

### Fixed

- What's new: hovering a highlight no longer makes its title jump; the frosted band grows and shrinks smoothly with
  its description.
- What's new: with Energy saver on, or Windows transparency effects off, a highlight's text sits on a solid band
  instead of directly on the picture.
- What's new no longer jumps when the window gets shorter or taller than 720 pixels.
- An artist page no longer flashes its bare photograph for a frame when the colours from its photo load.
- Synced lyrics no longer show the whole column at its next position for one frame before scrolling there, which made
  some line changes look like a jump.
- The player bar no longer slides down out of the window and back when you select an album in your library or the page
  under it resizes.

## [0.3.6] - 2026-10-26

### Added

- **A Zune theme that brings back the Zune HD look.** Settings > Appearance > Theme > Zune gives Wavee big lowercase
  type, pivots across the top, colour washes from the playing cover and a side panel that is one surface with the page.
  It covers every page, dialog and menu, in dark and light.
- **A WinUI theme that looks like Windows 11.** Settings > Appearance > Theme > WinUI gives Wavee tabs in the title bar,
  a navigation pane, card lists and WinUI-style controls. Settings are grouped into seven tabs, the BPM and Key column
  is optional and off by default, long artist names shrink to fit before they are cut, and the docked side panel moves
  with the page and resizes live while you drag its edge.
- **Every page now has a design for every window size, from a phone-sized narrow window to 4K.** Narrow windows get
  one-column pages with buttons large enough to tap, medium windows leave out what does not fit, and very large windows
  use the extra room for more columns, bigger covers and wider side columns. The first frame is already laid out for the
  window's size, and the entries under Changed list what each area does.
- **Three Classic options for how much colour the artwork brings.** Settings > Appearance > Wavee Classic options >
  Surfaces has "Tinted surfaces" as three preview cards: Off, Subtle (the look until now, and the default) and a new
  Rich that tints the title bar, sidebar, page ground and Home's washes more strongly. "Accent from artwork" (on by
  default) lets Play, Follow, hearts and links take their colour from the cover, and "Now playing colours" (on by
  default) does the same for full screen, its lyrics and the queue's now-playing chip. Turn either off to use your
  Windows accent or neutral colours.
- **The sidebar can show its playlists as plain text rows.** A new "Show covers" switch in Settings > Appearance > Wavee
  Classic options > Sidebar (on by default, Classic layout only) turns playlist, album and pin rows into compact text
  rows when you switch it off. Folders keep their icon, child rows stay indented, and the icon rail keeps its covers.

### Changed

- **Wavee needs less graphics memory.** The window's background and chrome are drawn directly instead of being kept as
  cached pixels (about 20 MB less while you browse), small thumbnails take less GPU room, and the peak over a long
  session is about 12 % lower. On Snapdragon PCs the cover cache now keeps to its size instead of growing to twice it,
  up to 45 MB less after browsing many pages. Covers no longer stay in memory after they reach the screen.
- **Moving between pages is lighter.** Opening an album, artist or playlist with the queue open no longer redraws the
  queue, and a short pause after every page change, spent reading the app's own memory use, is gone.
- **Auto zoom picks a smaller zoom on 1440p and 4K monitors, and applies at once.** On a large monitor Auto no longer
  zooms so far that a wide window gets narrower pages, so there is more room and the text is a little smaller; 1080p
  monitors are unchanged. The new zoom applies in the same frame when you maximize, restore, snap, release a window edge
  or change monitor. A zoom you pick by hand (the Zoom row, Ctrl+Plus/Minus, Ctrl+wheel) stops before the page gets too
  narrow.
- **The window adapts to its size in four steps.** In a narrow window the sidebar is a drawer behind the ☰ button, the
  page runs to the window's edge, and the title bar folds its tabs into one count button with Back and search beside it.
  Medium windows get the slim icon rail, large windows the full resizable sidebar, and very large windows a wider title
  bar search and wider tabs. A window resting on a step no longer flickers between the two layouts, and pages share one
  margin that grows with the window.
- **Home, Browse and Search use the room they have.** Narrow windows stack the daylist, show Recently played two tiles
  across, turn shelves into strips you swipe and run Search edge to edge with a scrolling tab strip; Home's facet row
  ends in a Friend activity button. Very large windows show ten covers across a shelf, the daylist as a hero beside
  Recently played, more genre columns in Browse, and in Search the top result beside Best matches with an Artists row of
  round cards. A short window caps the daylist so the page shows content.
- **Album, playlist, Liked Songs, show and episode pages fit every window size.** In a narrow window song rows are
  compact with the heart and "…" always visible, the song's length sits under its title, buttons are large enough to
  tap, Filter opens as a bottom sheet, and playlists and Liked Songs drop the "#" column and show Recommended songs
  below the list. Medium windows turn Sort into an icon and drop the Album and Plays columns. An empty playlist shows
  "Nothing here yet" and a field that searches for songs to add at every size, and Local files follows the same layouts.
- **Very large windows use their room on album, playlist and Liked Songs pages.** An album gets a right-hand column with
  About this release, the artist (a large photo, monthly listeners, the bio), Fans also like and More by, and the songs
  keep their margin instead of running to the window's edge. A playlist shows its recommended songs and Insights in a
  side column, and Liked Songs opens with Insights showing; close it and it stays closed for that visit. Changing
  between the hero and side-rail layouts now cross-fades once the window has settled instead of snapping.
- **Artist, profile and concert pages fit every window size.** In a narrow window the artist's photo fills the top with
  the name and listener counts on it, buttons sit in a row below, Top tracks is one column, shelves are strips you
  swipe, and profiles and concerts get a centred, tappable layout; short windows cap the header height. Very large
  windows show a row of section links under the photo, a More button after Radio, Top tracks in more columns, an "Artist
  pick" heading with the artist's next concert under it, and a concert's lineup beside related dates. The photo viewer's
  buttons are tap-sized and its thumbnails scroll instead of running off the window.
- **The artist header reads better, and Follow no longer looks like Like.** The name, bio and stats now end a little
  past the middle of the header instead of running over the bright half of the photo, and the dark side of the photo
  reaches exactly as far as the text. Follow on artists, profiles and search results shows a person (with a plus before
  you follow) instead of a heart, and Top tracks appears together with the rest of the page instead of fading in after
  it.
- **The library and Recents fit every window size.** In a narrow window the library is one column with kind chips over
  the title, a Sort button that opens a menu, list and grid buttons and a breadcrumb back from an opened album, show or
  artist; the change between columns and one column fades instead of jumping. Medium windows show Sort as one button,
  two covers a row and a tidier Recents with an aligned time column. Very large windows tint the list, show four covers
  a row, put "Also by … in your library" beside an album's songs, and start the library list and sidebar wider until you
  drag them yourself; sort words that do not fit go into a "more" menu. Recents shows its Overview calendar beside the
  list, and clicking a day scrolls the list to it.
- **The library page is one surface, and its controls match the rest of the app.** The list and the album or artist
  detail beside it sit on one content card split by a thin divider instead of three differently tinted panels. The
  artist header's buttons are one row (Play all, Follow, then Shuffle and Open artist page as quiet icons that fold into
  a ⋯ menu when the row is too narrow), the sidebar library's sort reads "Recents ⌄", and Browse's Top and For you links
  use the same chips as every other filter.
- **Settings and the utility pages fit every window size.** In a narrow window the tabs are one strip that scrolls
  sideways, each setting sits under its name with its control full width, controls are large enough to tap and the theme
  picker is two columns. Very large windows put each tab's sections in two columns and the theme cards in one row, and
  sections slide between one and two columns without losing your scroll position, open sections or focus. History, the
  Home customizer, the log viewer, the diagnostics and module pages and the not-found page become one column in a narrow
  window and stop at a comfortable width in a very large one.
- **Full screen and lyrics fit every window size.** In a phone-shaped window full screen is one column: cover and title,
  lyrics, Up next or the artist, and a playback card across the bottom, with every button tap-sized and a visualizer
  chip instead of the gallery opening on its own. Medium windows get a smaller playback card and smaller lyrics. Very
  large windows add an Up next column and visualizer bars beside the lyrics, let the visualizer gallery run to the
  bottom with the controls beside it, and put like and more buttons next to the video title. In a window only 330 tall
  the cover, title and controls stay apart.
- **The player bar, side panels and queue fit every window size.** In a narrow window the player bar is a mini bar with
  a thin progress line, the song as one button that opens Now playing as a sheet, the heart and play; lyrics, the queue,
  friends and Now playing open as bottom sheets that a tap outside closes. Medium windows keep previous, next, the
  times, volume, lyrics and the queue in the bar, with side panels floating over the page, while large windows dock one
  panel beside it. Very large windows spread the bar into three zones and open the queue in its own panel beside lyrics
  or Now playing, and the Queue button now stays in the bar from narrow widths up.
- **The now-playing sheet and the queue are easier to use in a narrow window.** The sheet has a header with a close
  chevron, "Playing from" with the album or playlist name (tap it to open the page) and a "⋯" button for the track menu,
  and a Devices button between Lyrics and Queue opens the device picker. The queue's hearts, remove buttons, toggles and
  Clear are tap-sized, and the video mini player shows full screen and close all the time instead of only on hover.
- **Menus, toasts and the empty, error and offline pages fit a narrow window.** A right-click or "…" menu opens as a
  bottom sheet with the song's art and name, a row of Play, Play next, Play after and Save, then large rows, with
  sub-menus opening in place. Toasts are as wide as the window and sit just above the mini player, the offline bar and
  its Retry button are full width, the offline and empty pages stack their buttons, and the notification panel and
  account menu never leave a narrow window.
- **Dialogs and the stock controls fit a narrow window.** Dialogs (Set up local playback, rename, confirm, log out, play
  a link, the playlist picker, credits) fill the window, keep their buttons in view and scroll their body when they are
  taller than the window; the report-a-problem dialog and the crash prompt fold the report preview behind a row, and in
  a very large window they open as a two-pane card with the live report beside the form. Dialog buttons share the row,
  dropdowns, number boxes and menu rows are taller, and none of it stretches in a very large window.
- **Setup fits every window size.** In a narrow window setup is a full-screen sheet with a stacked footer, medium windows
  show the two sign-in cards side by side, and very large windows get a larger setup plate.
- **What's new is easier to read, and its pictures follow light and dark mode.** The release's highlights lead the page
  the way the Microsoft Store does, one large tile and smaller ones beside or under it, and open in full with a click.
  Every change is one line you can open for the details, grouped by Added, Changed, Fixed and so on, with a bar to show
  one group. The release list is a plain list, and in a narrow window a picker under the title. Highlight pictures have a
  light version in light mode, and the highlight viewer's page dots and text are readable in light mode. The after-update
  plate fits narrow windows and its footer buttons are no longer cut off in a short window.
- **Offline and loading states no longer move the page.** While you are offline, saved pages show a slim "You're offline
  · showing saved content." bar with Retry above the page, and a page with nothing saved says "You're offline" with
  Retry and a "Go to Your Library" link instead of "Something went wrong". A failed Home view shows its error bar over
  the top of the content instead of pushing the sections down, and loading placeholders now match what replaces them in
  the library, on album and playlist pages, in Liked Songs and in the artist header. Podcast episode lengths follow the
  app's language.
- **Album, playlist and Liked Songs pages say when they hold songs you can't play.** A bar over the list reads, for
  example, "2 songs here can't be played: one isn't available in your country, one isn't out yet." Its **Hide them**
  button turns on the filter's "Hide songs I can't play", and the bar slides open and closed instead of moving the list.
- **Liked Songs is a list with a title, not a cover and a rail.** The page is the title, the song count and one bar with
  Play (and its ⌄ for more ways to play), Shuffle, genre chips and on the right Filter, Date added, Find, Insights and
  ⋯. Rows run the full width, the heart shows only on the song you point at, and a list sorted by Date added is grouped
  into "This week" and one group per month. The cover and its style picker stay on the narrow-window header.
- **Track rows are quieter at rest.** A song shows a heart only when you like it, and the outline heart and the "…"
  button appear when you point at the row or move to it with the keyboard. The versions chevron appears only on songs
  that have another version, a song with a music video gets a small film icon after its title, and a song you can't play
  says why in its time column ("Unavailable" or its release date) with the full reason on hover.
- **Album, playlist and Liked Songs pages lead with one Play button and a simpler song list bar.** Play has a small ⌄
  beside it (Add to queue, Play next, Start radio), followed by Shuffle, the heart, Share and ⋯; your own playlists no
  longer show a heart. The bar above the songs holds Play next and Shuffle on the left and Filter, the sort, Find,
  Insights and ⋯ on the right, and Insights now opens as a sheet over the list on every playlist and on Liked Songs. A
  colour taken from the artwork always keeps enough contrast for the Play label, hearts and accent text, and "Add to
  playlist" in a playlist's list menu reads "Copy to playlist".
- **The title bar search and page heads are tidier.** Clicking into the search box widens it without covering a tab or
  your profile picture, and its suggestions line up exactly with the box. Ctrl+, opens Settings. Browse categories, Home
  sections and the Concerts pages show one large title with a small "Home › Browse" trail above it instead of dimmed
  parent titles, and Settings drops the empty gap above its first section and cross-fades between tabs like a page.
- **Settings > Appearance is regrouped around themes.** It starts with a Theme picker, then one expandable "Wavee
  Classic options" card holding the sidebar, track list, track page and surface settings that used to be spread over
  several sections, followed by App mode, Zoom and Marquee text; the daylist clock moved to its own Home section.
  Sidebar layout and density, Color washes, Track list style, row density, "Always hide track artwork" and the track
  page layout are now Classic options with your current choices carried over, and "Reset options" puts them back
  together. The command palette lists a theme's options ("Layout: Classic", "Layout: Library"), and the setup wizard's
  second page is now the Theme page.
- **A pinned row's pin is a button.** A pinned sidebar row shows a real "Unpin" button that unpins in one click, and
  "Pin to sidebar" / "Unpin from sidebar" is a top-level item of a playlist's or folder's right-click menu instead of
  sitting inside "Organize".
- **Player style is hidden until it changes Now playing.** The gear above the Now playing art, the art's "Player style…"
  menu, the Settings > Appearance > Now playing section and the command palette's two player-style commands are only
  offered in developer mode, where the styles actually show; elsewhere Now playing shows the cover, as it already did.
- **Dutch and Korean cover the new layouts.** The text added for the themes, the theme picker and its options, the
  "can't be played" bar and the narrow-window sheets now has Dutch (nl) and Korean (ko-KR) text instead of falling back
  to English. These are unreviewed drafts, so both languages stay out of the language picker until their tables are
  reviewed.

### Removed

- **The developer-only "Page motion" setting.** Settings > Appearance no longer offers it. Pages always animate with the
  standard fade-through that everyone already had, and a value stored by an older build is ignored.
- **The lyrics blur "Auto" choice.** The intensity slider in Settings > Appearance > Lyrics is the one setting, and 0
  turns the blur off. If you had Auto, your lyrics keep the full blur until you move the slider.
- **The light/dark button in the title bar.** Switch with Settings > Appearance > App mode or the theme row in the
  profile menu.

### Fixed

- **Repeated songs in another device's queue are separate rows again.** When you watch the queue of a phone or another
  computer that repeats its album or playlist, clicking the second copy of a song used to play the first. Clicking a
  copy now plays that copy, and the queue no longer redraws every row each time the other device updates it.
- **The audio cache keeps caching once it is full.** A cache just under its size limit used to refuse every new piece of
  a song, so new music stopped being cached. It now evicts the songs you played longest ago to make room.
- **Resizing the window past a size step no longer jumps or rebuilds the page.** Home's shelves, Browse and Search
  grids, the Recents tabs, the Settings tab strip, the What's new picker, the log list and the artist page's shelves,
  chart and albums used to be rebuilt and lost their scroll position, page or focus; they now glide into their new size.
  Browse's Charts and Search's Best matches cross-fade instead of shoving the sections below, the library no longer
  flashes its one-column view as the window narrows, and Top tracks and full-screen lyrics resize in place.
- **Pages you return to and the first frame appear at their final layout.** A page opened again after leaving the page
  cache no longer shows a default-width layout for one frame and then snaps. Wavee shows its window only once the first
  frame is drawn, the setup screen is already up on a first start, and with Zoom on Auto the first frame opens at the
  right zoom instead of resizing half a second later.
- **"Choose device" opens the Devices list in a narrow window.** The button on a message (and the tray's Devices entry)
  now brings up the Now playing sheet and its device list, and the sheet's Lyrics, Devices and Queue buttons sit at the
  designed distance under the playback controls.
- **The narrow-window drawer, the Now Playing sheet and the other bottom sheets behave like overlays.** The mouse wheel
  and touchpad now scroll the drawer or sheet instead of the page behind it, and the drawer shows the full navigation
  again. The Now Playing sheet fits the window and has its own seek bar and playback buttons, and you can drag any sheet
  down by its handle to close it. Opening one moves keyboard focus into it, Tab stays inside, and Escape closes it.
- **Store screenshots are no longer dimmed.** They used to come out with a grey cast and black chrome; they now show the
  window's own background colour.
- **The window can no longer be dragged down to a title-bar strip.** It now stops at 330 tall, which keeps the title
  bar, a usable page and the player bar on screen. (#197)
- **The album and playlist side column shows again, in the cover's colour.** In Classic the left column of an album or
  playlist page (cover, title, artist, song count and Play) was blank, and the collapsed column lost its expand arrow.
  The page also takes its cover's colour when that colour arrives after the page opened, and turning Surfaces off with a
  page open no longer leaves its colour behind.
- **Page changes move as one.** The Browse and Concerts title now leaves with its page and fades in with the next one,
  the window colour from a page's artwork changes when the new page arrives, and an album opened from another album no
  longer shows the previous album's colour behind its placeholders. The tinted ground behind an album or playlist now
  fades when you switch between light and dark, and Home's loading bar fades in its fixed place instead of popping.
- **The sidebar says what it cannot show.** A cut-short sidebar name shows in full as a tooltip. A pinned item that
  cannot load while you are offline keeps its last name and cover, dimmed, with a "Not available offline" mark. When
  Your Library cannot be refreshed, a banner says "Couldn't refresh your library. Showing what was loaded." with Retry
  instead of loading forever, and the grid shows placeholder tiles while it loads.
- **Lyrics say when they need a connection.** Offline, a song whose lyrics are not saved shows "Lyrics need a
  connection" with Retry instead of "No lyrics available", and the lyrics appear by themselves when you are back online.
  Saved lyrics still show offline.
- **Full-screen visualizers share one light/dark setting.** Every visualizer face now picks its light or dark look from
  the same place as the rest of full screen, and the darkening behind the cover or lyrics suits each face (deeper behind
  Bloom and Ring, lighter behind the others).

### Known limitations

- **WinUI theme: the artist page can jump while a side panel closes.** The page restacks as the panel goes away, and the
  content can shift for a moment.
- **WinUI theme: the side panel's tab strip is cut off at its narrowest width.**
- **WinUI theme: the player bar cuts long song credits without "…".** It also does not follow the scrolling-text
  (Marquee) setting yet.

## [0.3.5] - 2026-10-13

### Changed

- **More useful crash reports.** Exit reports retain the failing app's process, session and GPU context, and their
  log excerpt follows that process. The crash dashboard explains when a local dump was omitted from an upload;
  recovery and shutdown checkpoints help diagnose remaining crashes. Existing consent settings still apply. (#209)
- **Smooth expand and collapse.** Sidebar sections and folders, the song details under a track row, Recents, the
  discography, the Blend card, log rows, episode replies and an album's "Show all" now open and close with one smooth
  motion that is the same in both directions. Everything below moves along with it instead of jumping at the start or
  end, a second click reverses it mid-way, and several sidebar sections can open or close at once instead of the
  earlier one snapping shut.
- **A new sidebar.** The sidebar now looks and behaves like a Windows navigation pane: rows, headers and the selection
  bar match Windows 11, the pane opens and closes on Windows 11's pane curve, and it switches on its own between the
  full pane, a 48-px icon rail and a pane that slides over the page as the window narrows. Pick one of two layouts in
  Settings › Appearance or from the sidebar's right-click menu: Classic (Home, Pinned, Collections, Playlists, and optional
  Recently played and New releases sections) or Library (one list with filters, like Spotify's Your Library). In
  Library, the "Your Library" button opens your Albums, Artists, Podcasts or Audiobooks page, and the chips and the
  toolbar under it filter, sort and search the list. "Edit sidebar…" lets you show, hide and reorder sections and pins
  in place, with Undo. Pins now belong to the signed-in account, so switching accounts shows that account's pins. Your
  current sidebar carries over.
- **About 900 MB less memory when on-device lyrics sync is not working.** The NPU models it loads for a song are
  released 90 seconds after the song is timed instead of after 10 idle minutes, which while you listen meant never,
  and they are now also released while Wavee is minimized. The next song loads them again in about a second and a
  half, while its audio downloads.
- **Filter is a button of its own on song lists.** Album, playlist and Liked Songs pages show a labelled Filter
  button with a count of the filters that are on. It opens one card with a dropdown per filter, switches for liked and
  playable songs, an "X of N songs" heading and Reset, and the card follows filters you change elsewhere. On a narrow
  window the button first drops its label, then moves into ⋯ as "Filter…".
- **Every filter chip looks the same.** Chips on Liked Songs, Concerts, the sidebar's Library and notifications are
  now the standard Windows toggle chip; a lit sidebar chip says "Clear filter" when you point at it.
- **A tidier sidebar.** Covers, glyphs and section titles start on one line, a cover no longer touches the selection
  bar, the "+" sits beside its section's chevron, and a count or pin mark ends at the row's edge instead of leaving a
  gap; pointing at the row swaps it for the row's ⋯ button.
- **Less space between a page's side column and its songs.** The gap beside a resizable album or playlist column is
  half as wide, the same as everywhere else; the column still resizes from that edge.

### Removed

- **The Custom sidebar layout and its full-page customizer.** Its sections are mapped onto the closest Classic or
  Library setup the first time this version starts (a toast says which ones could not be kept); everything it offered
  is now in the sidebar's Edit mode.
- **The Settings bar at the bottom of the sidebar.** Settings is in the profile menu and the command palette, and the
  sidebar's options are on its right-click menu.

### Fixed

- **Resizing after graphics recovery can no longer strand the rendering thread.** Closing after a removed graphics
  device also skips its invalid fence drain while healthy devices still finish their queued work. These correct
  reproduced engine defects; the reported AMD, NVIDIA and unknown-module access violations remain under investigation. (#209)
- **Album covers, avatars and headers load sharp.** Images that Spotify describes only by their maximum width used to
  load the smallest (64 px) version.
- **The now-playing equalizer keeps moving after you navigate back to a page,** and a paused one no longer restarts
  when the window comes back.
- **Collapsing or expanding a sidebar section slides its rows** instead of wiping or snapping them, pinning and
  unpinning animates too, and rows no longer go missing after collapsing Pinned.
- **Home respects "Colour washes".** With washes off, Home no longer tints the title bar from cover art.
- **Long Browse and Concerts titles stay on one line** instead of drawing over the page.
- **The in-list search stays open** on narrow album, playlist and Liked Songs pages instead of closing the moment it
  opens.
- **The Local playback setup footer wraps** instead of cutting off "Try again".
- **Album pages no longer jump while they load,** and "Featured on" rows no longer keep a stuck accent outline.
- **Artist, profile and episode pages line their tab words up with the page title.**
- **Liked Songs shows the selected genre once,** not as both a lit chip and a second pill.
- **Pointing at a sidebar section header no longer lights up its ⋯ button.**
- **Artist names on narrow album and playlist pages stay readable** instead of collapsing to "…".
- **Search suggestions keep their height while you type** instead of shrinking to a bar on every keystroke.

- **A pinned Your Episodes opens Your Episodes.** It used to open a playlist page with recommended songs, "2
  collaborators" and no episodes; now it opens the Your Episodes tab of the Podcasts page, and its sidebar row counts
  episodes instead of songs. On the Podcasts page, the "Followed shows | Your Episodes" switch now has its own row, so
  "Your Episodes" no longer slides off the edge of a narrow column. (#200)

## [0.3.4] - 2026-10-06

### Added

- **New full-screen visualizer layouts.** The sliders button in the full-screen view now opens a "Full screen" panel with two
  tabs: Visualizer (pick any visualizer from a grid, filter by group, or open the gallery) and Layout. Next to the classic
  layout (now "Visualizer first") are three new layouts: large album art beside the lyrics, a centered cover inside a ring of light, and an
  artist-image view that fills the screen with the artist's own header photo (slowly panning and zooming, with the lyrics
  over it if you like). Each shows a bar, ring or line spectrum, or none, and the image dimming and the slow pan are
  yours to set; artists without a header photo use the large-art layout. Press [ and ] to step through the layouts.

- **Choose what the daylist clock shows.** Settings › Appearance › Lists › Daylist clock offers "Countdown and update
  time" (as before), "Update time only" or "Countdown only", on the daylist's playlist page and its Home card. Update
  time only shows just "Next update at {time}", with no ticking digits moving at the edge of your view, and still
  switches to "Updating your daylist…" the moment the daylist rolls over. (#185)

### Changed

- **Lyrics, track changes and scrolling use far less of the GPU.** Wavee now redraws only the pixels that changed
  instead of whole 1024 x 512 tiles, keeps the lyrics' blurred lines instead of re-blurring them every frame, and
  skips frames that would look identical. Measured on a Snapdragon X Elite: the lyrics rail uses about 70% less GPU
  time, a track change about 85% less, and scrolling a playlist about 40% less.
- **Playing music in the background barely touches the GPU.** The now-playing meter, the player bar's scrolling
  title and the full-screen karaoke line now animate on the render thread instead of waking the whole app for every
  frame. With music playing on Home, the GPU is about 75% less busy, with the same motion on screen.
- **Opening pages and playlists creates about half as much garbage.** Navigating between pages allocates 46-62%
  less memory per frame and runs half as many garbage collections; opening a playlist allocates about 53% less.
- **Wavee gives memory back.** The metadata cache now has a size budget, and while Wavee is minimized and silent it
  compacts its memory and returns it to Windows. It never does so during playback.
- **Memory is freed while Wavee is minimized or in the tray.** After two seconds hidden, Wavee releases its drawing
  surfaces and the cover pictures that are not on screen. The moment the window comes back it is redrawn in full, so
  nothing is blank or stale; released covers load again when you scroll to them. A window that is only covered by
  another one waits 30 seconds, so switching back with Alt+Tab stays instant. After five minutes minimized or in
  the tray, the covers still on screen are released too, apart from the one on the player bar; when you bring Wavee
  back its first frame waits a moment (normally under 0.2 seconds) for them to load, so the window never
  shows an empty cover. A window that was only covered never gets this far.
- **A minimized Wavee wakes up far less often.** Its touchpad-scrolling support used to wake the app four times a
  second while the window was minimized or in the tray; it now sleeps until something it has to do needs it.


- **Play, pause and launch no longer stall the window while the taskbar jump list updates.** Every launch and every
  play/pause rebuilt the taskbar's right-click menu on the window's own thread, which froze Wavee for 10 to 90 ms
  each time. The menu is now written in the background, and a quick run of play/pause presses writes it once, for the
  state you end on. (#115)


- **The AI lyrics models load only when a song needs them.** Wavee loaded them at every start, even when nothing
  would be timed, which kept about 900 MB of model files and NPU buffers in its memory for the first ten minutes.
  They now load when a song first needs word-by-word timing, while the song's audio is being fetched, so the
  lyrics are not later; they still unload after ten idle minutes.

### Fixed

- **The tray icon shows on scaled displays.** At some display scales (125% / 150%) Windows asked for an icon size that failed to load and the tray icon could be missing; Wavee now falls back to the nearest size.
- **Skipping through a playlist asks Spotify less.** Changing track used to send several separate metadata requests within milliseconds; they are now combined into one, which keeps rapid skipping well under the request-storm warning.
- **Liked Songs sync more often stays incremental.** A delta that named a song you never held (or one you already had) threw off the count by one and forced a full re-download of your Liked Songs; only real changes are counted now.
- **Playing a local file no longer sends its file path to Spotify.** While a local file played, Wavee told
  Spotify Connect about it by an id that contained the file's full path, including your Windows user name (Spotify
  rejected it). Your other devices are now told only the track's title, artist, album and length, the way Spotify's
  own app does it, and nothing that is not a Spotify item (local files, local playlists, module streams, covers on
  your disk) is sent to Spotify anymore.
- **Karaoke lyrics no longer stall for up to a second.** Lyrics could freeze between lines, and sometimes for a
  whole stretch, when a timer fired a few milliseconds early; the wipe now always moves on time.
- **Images are sharp on scaled displays.** Images with a fixed size were decoded at their unscaled size and stretched
  at 125-200% display scaling; they now decode at the screen's real resolution, also after moving the window to
  another monitor.
- **No more stale pixels after redraws.** Text that runs past its box, and offscreen effects that were re-rendered
  in the same frame, could leave old pixels on screen until something else repainted them.
- **No more hitch when Wavee saves a diagnostics snapshot.** Building the automatic evidence bundle froze the window
  for one frame (about 36 ms); it is now written in the background.

- **Notification sound and quiet hours can no longer be switched while Windows notifications are off.** Their cards
  greyed out, but the switch inside each one stayed live and looked enabled. Both rows now stay visible and go inert
  together until Windows notifications are turned back on. (#183)

- **The daylist countdown respects reduced motion.** With Windows' animation effects turned off, the daylist's flip
  digits still slid and faded every second. They now change in place. (#185)

- **Word-by-word AI lyrics no longer hold on to about 100 MB.** Timing the first song of a session kept a copy of
  every intermediate step of the aligner in memory (about 98 MB, two of them over 30 MB each) until the AI models
  unloaded. The steps now hand their results straight to each other, and only the final timing is kept; the
  timings are identical.

- **Changing a playlist's cover works, and no longer freezes Wavee.** Clicking "Change cover" opened the Windows file
  picker on the same thread that draws Wavee, so the window stopped drawing for as long as the picker was open, and
  when the picker was slow to appear the window was left greyed out, answering every click with the error sound and
  no picker anywhere. The picker now opens on its own thread, still in front of and modal to Wavee, while Wavee keeps
  drawing and playing; if it never appears, Wavee hands the window back after a few seconds. A chosen or dropped
  JPEG, PNG, BMP, GIF or WebP is cropped to a square, turned upright and made small enough for Spotify, shown
  straight away, and put back with a message if Spotify refuses it. The new cover is now actually saved: Wavee used to
  upload and register the image but never set it on the playlist. "Change cover" and a new "Remove cover" are also in
  the playlist's More menu. (#155)
- **Every file and folder dialog keeps Wavee drawing.** Choosing a cache location in Settings > Storage, exporting
  logs, saving a problem report, saving an artist gallery image, playing a local file, attaching or locating a local
  video, and choosing a Spotify.dll during setup all opened their Windows dialog on the thread that draws Wavee, the
  same freeze as "Change cover": Wavee stopped drawing while the dialog was open, and could be left greyed out with no
  dialog in sight. They now open on their own thread, still modal to Wavee, with the same hand-back after a few
  seconds if a dialog never appears; only one can be open at a time.

- **The taskbar jump list offers the right verb again.** Right-clicking Wavee in the taskbar offered "Pause" while the
  music was paused and "Resume" while it played, because the menu was built from the state just before the change.
  It now says "Pause" while playing and "Resume" while paused. (#115)

- **Wavee's crash-reporting helper can no longer keep running after Wavee closes if it fails to start.** The helper
  that watches Wavee for crashes could get stuck while starting (seen when Wavee was launched under a diagnostics
  tool) and then stay running for hours after Wavee quit. Windows now ends a helper that never came up when Wavee
  exits, and Wavee restarts one that does not report in within ten seconds.

- **Local music videos (.mp4) play their sound.** A dropped or imported .mp4 (or any other MP4-family file in Local
  files, such as .m4a or .mov) was handed to the MP3 decoder, which could not read it, so it failed with "This track
  isn't available" however many times Retry was pressed. Wavee now decides what a local file is from its contents,
  not its name: the AAC sound of an MP4 plays and seeks like any other local track, and the attached video is still
  one click on the video button away. A file in a format Wavee cannot play (an Opus or WAV file, encrypted or Apple Lossless audio in an
  MP4) now stops at once with "Wavee can't play this file's format" instead of being opened with a guessed decoder,
  and the bar no longer offers a Retry that can only fail again.

## [0.3.3] - 2026-10-05

### Fixed

- **What's new shows the pictures of earlier releases again.** Opening an older release on the What's new page, or
  the welcome after an update, showed its highlight cards with empty grey bands: only the installed version's
  pictures were ever on disk. Wavee now downloads a release's pictures with its notes and keeps them offline.

## [0.3.2] - 2026-10-05

### Fixed

- **The title bar's search box no longer shrinks to a "Search" stub.** After a visit to the search page, the box in
  the title bar could stay collapsed to a sliver with its placeholder spilling out of it, on every page, until Wavee
  restarted. It now always fills its slot.
- **The full-screen visualizer no longer leaves an empty column.** With the visualizer gallery open, the picture made
  room for the gallery, but the gallery hid whenever the controls faded out, leaving the visualizer cut off beside an
  empty third of the screen. An open gallery now stays until you close it.
- **Settings' expandable cards keep their full width after a zoom change.** After zooming in or out, the headers of
  Settings' expandable cards could stay squeezed into a narrow sliver, with their icon gone and the switch spilling
  below the card. They now always span the card.
- **Switching songs no longer plays a bit of the old one, or clicks.** On next, previous or a click on another song,
  the old song kept playing while the new one opened and was then cut off mid-sound. It now fades out at once.
- **Word-by-word AI lyrics no longer leave Wavee holding hundreds of megabytes.** Every song the NPU timed left large
  buffers behind that were never handed back, so memory stayed several hundred MB higher for the rest of the session.
  Timing a song now reuses its buffers, and the memory is returned when the AI models unload after 10 idle minutes.

### Known limitations

- **The title bar's search box can still come back as a stub after full screen.** If a zoom change while full screen
  is open leaves the title bar showing only the search icon, the search box is a narrow stub when you leave full
  screen.

## [0.3.1] - 2026-10-05

### Added

- **Nineteen visualizers in full screen.** The visualizer gallery now has five groups. Lyrics has Verse, where the
  song's words land as they are sung, held notes grow and a returning chorus lights up. Fluent has Bloom, Bars, Ring,
  Orbit, Aurora and Timeline. Classics, after Winamp and Windows Media Player, has Classic, Warp, Tunnel, Ambience,
  Kaleido, Scope and Drift. Zune has Type, Mosaic and Spotlight, and iTunes has Magneto and Flow. Every face takes its
  colours from the cover, works in light and dark mode, and keeps moving from the song's own waveform when Spotify
  Connect plays elsewhere. Press `[` and `]` to step through the faces and `G` to open the gallery; the gallery
  animates only the previews you can see, and a preview you rest the pointer on comes to life.
- **Change with the music.** Every eight bars, on the downbeat, the visualizer rotates the cover's colours with a short
  cross-fade, and a returning chorus does the same. A new song cross-fades to its own colours. Turn it off in the
  gallery or in Settings > Appearance > "Change with the music".
- **A new Artist pane in full screen.** The artist's photo fills the band, with monthly listeners and world rank, Follow
  and Go to artist. Below it: the full biography, a photo strip, this song's credits grouped by person, the five most
  popular songs, where people listen and related artists.
- **Word-by-word lyrics with on-device AI.** On a Copilot+ PC with a Snapdragon NPU, Settings › Appearance ›
  Lyrics can download the AI models once (about 700 MB, English; Spanish optional). Wavee then times every word
  of a song's line-synced lyrics on the NPU while the song plays, so the lyrics wipe word by word. The song and
  its lyrics never leave the PC, and a ✦ in the lyrics header shows when the word timing is AI-generated. (#175)

### Changed

- **Motion runs at your display's refresh rate.** The buffering spinner, loading shimmers, the now-playing equalizer,
  the decks, the full-screen visualizer and the full-screen lyrics caption were held to 30 frames a second (24 on
  battery), which looked choppy on a 120 or 144 Hz screen. They now run at the panel rate, and Wavee no longer slows
  its animations down when its window loses focus. With Windows Energy Saver on, all motion is capped at 30 frames a
  second; scrolling and dragging never are.
- **Context menus open faster.** A menu that fits inside the window is drawn in the window instead of in a separate
  popup window, so a track's right-click menu reaches the screen in less than half the time.
- **Full-screen Now Playing uses a big screen.** On an ultrawide or a large monitor the cover grows to fill its
  column, the lyrics grow with the stage, and Up next rows get larger art and type. The Up next list stops at a
  readable width, opens with the next song set apart, splits into sections with their counts, numbers each row and
  marks explicit tracks.
- **The fullscreen visualizer redraws only what moves.** The drifting background and the visualizer bars no longer
  redraw the whole screen on every frame, the frosted panels stop re-blurring when nothing under them changed, and the
  background is drawn at a quarter of the screen resolution (it is a soft gradient, so it looks the same). Before, every
  frame of the visualizer redrew all of a 3440 x 1440 screen, which took about half of the GPU at 120 Hz on a
  Snapdragon X laptop.
- **The fullscreen stage no longer draws the app hidden behind it.** While the stage is open, the pages under it are
  left out of every frame, and the stage's background (the blurred cover, the drifting colours and the dark tint) is
  drawn as one layer instead of three. In the offline demo on a Snapdragon X laptop at 120 Hz, the stage takes 1.69 ms
  of GPU time per frame instead of 2.35 ms (Task Manager: about 22-25% GPU instead of 32%).
- **Opening pages leaves less memory behind.** Spotify's answers (the Home feed, artist and album pages, track
  metadata, playlists, Connect updates) are now read into reused buffers and decoded in place instead of being copied
  into fresh memory several times over. A large answer used to leave two to five times its own size of garbage in the
  part of memory that is the slowest to clean up and the easiest to fragment: about 2.7 MB for the Home feed and up to
  10 MB for a large metadata batch. The play history is also written to disk without building the whole file in
  memory first.
- **Pages with nothing moving stop drawing.** An animation that is hidden, covered or too small to change a pixel no
  longer keeps the app drawing frames. Measured on a Snapdragon X laptop at 120 Hz, an idle Home went from
  3,570 presented frames in 30 seconds to 15, and the app's CPU time from about 2.3 seconds to about 0.3 seconds in 20.
- **The window redraws only what changed.** When one part of the window changes, such as a progress bar, a hover or a
  lyric, Wavee now redraws and presents only that part instead of the whole window, and it skips whatever an opaque
  layer covers.
- **Lyrics take a fraction of the work.** The karaoke wipe across each line now runs beside the GPU work instead of on
  the app's main thread, and the lyrics column no longer wakes the app for a scrollbar it never shows. With the same
  wipe, the open lyrics view now runs the app's main thread about 28 times a second instead of 106 (offline demo,
  Snapdragon X, 120 Hz).
- **Scrollbars wait without drawing.** After a scroll, the two seconds a scrollbar waits before it fades no longer
  redraw the window every frame; the app sleeps until the fade starts.
- **Every graphics chip gets the same picture.** On integrated and lower-end GPUs, Wavee turned off the shimmer on
  loading cover art and used a weaker lyrics blur by default. Both now look the same on every GPU; only memory limits
  still scale with the hardware.

### Fixed

- **Light mode in full screen.** The player bar, the now-playing card and the visualizer gallery stayed dark with
  dark text in light mode, and a few controls kept white outlines. They now follow the theme.
- **The pop-out video window no longer slows down the main window, and video never slows the main window.** The pop-out
  used the main window's frame slot, so opening a flyout or resizing could freeze the app for up to 0.6 s while a video
  played in the pop-out. Each window now presents on its own, the pop-out's frame is presented before the main window
  waits for its own, and opening and closing the pop-out no longer shows an empty window. Nothing is throttled for it:
  the main window keeps its full frame rate whether or not a video plays, docked or popped out. (#171)
- **No more ghost edges around DRM video.** The picture and the hole the UI leaves for it now move in the same frame, the
  video is scaled smoothly instead of with blocky pixels, and the last frame of the previous video no longer shows
  through after a switch. (#172)
- **Switching videos and moving the video between docked, fullscreen and the pop-out is faster.** Turning video on keeps
  the music playing until the first video frame, an outdated load is cancelled, and leaving fullscreen no longer drops
  the video to its lowest quality. (#173)
- **Steadier video playback.** Lyrics, the player-bar text and the equalizer no longer redraw the window when they are
  hidden or the window is covered, the player-bar title glides at the display rate as before and keeps scrolling beside
  a video, and the diagnostics log now records dropped frames and how long each switch takes. (#174)
- **A clock that does not wait no longer burns a CPU core.** On some setups the compositor clock that paces frames
  returned at once instead of waiting, and Wavee spun on it: a second window with the full-screen stage open held about
  one core with nothing animating. Wavee now notices such a clock and paces itself on a timer instead (10-second
  measurement: 11.7 s of CPU down to 0.8 s, still 120 frames a second).
- **Mouse-wheel scrolling keeps working right after you leave a page.** Turning the wheel while going back or switching
  pages sent the next notches to the page you had left, until the wheel paused for a moment. They now scroll the page
  under the pointer.

## [0.3.0] - 2026-10-02

Crest is Wavee rebuilt from the ground up. Every page, the playback engine, Spotify Connect and the local library were
rewritten on one data model, so pages open faster, cards and rows behave the same everywhere, and scrolling runs on a
new model shared by wheel, touchpad and scrollbar. On top of 0.2's features it adds a new Home, pages for podcast
episodes and for people, playback speed, a notification-area icon and opt-in crash reports you can read before
they're sent.

### Added

- **A new Home.** A pivot across the top switches between All, Music, Podcasts and Audiobooks, with a Following toggle
  beside it; the daylist gets its own card, and the page below is laid out in zones. Home has its own customizer, where
  sections can be shown, hidden and reordered, and the change shows on Home at once.
- **Podcast episodes have their own page.** An episode opens with its chapters on a timeline, its transcript, the
  discussion and its ratings. Where you stopped is kept with your Spotify account, so an episode resumes from the same
  place on every device.
- **Playback speed.** While an episode plays, the player bar has a speed control.
- **An Audiobooks page in your library.** Saved audiobooks get their own library page beside Podcasts, with its own
  filters.
- **A notification-area icon.** Wavee can sit in the corner of the taskbar: closing or minimizing the window can hide it
  there and keep the music playing, it can start hidden when it starts with Windows, and the icon's menu opens or hides
  Wavee, picks a device, saves the current song to Liked Songs and quits. Settings decides whether the icon shows
  always, only while Wavee is hidden, or never. (#152)
- **Profile pages.** A `spotify:user:` link, a playlist's owner, a user in search, a friend in the activity rail and
  the account menu's new Profile row now open the person's profile: a round avatar hero with their followers,
  following and public playlists, Follow, their public playlists and recently played artists, who they follow and who
  follows them, and — on your own profile — your top artists this month. Following and Followers open full list pages
  with filter chips, a find box and a letter strip. The page loads the same profile view the official client does and
  re-reads it on every visit without flashing back to its skeleton. (#161)
- **A real full-screen Now Playing.** The lyrics stage is now a true full-screen view: the window goes borderless on
  its monitor, the title bar and the player bar step aside, and one transport card sits over the music. A selector
  switches between Lyrics, Visualizer, Up next and Artist while the cover morphs between its hero and thumbnail
  places; the accent follows the album art on every control; the controls hide after three seconds of idleness and
  a hairline keeps the progress visible. Eight visualizers — Field, Halo, Horizon, Matrix, Aurora, Spectrum, Pulse,
  Tape — move on a real spectrum analysis of what is playing, aligned to what you actually hear (with a sync offset
  for Bluetooth), and fall back to Spotify's waveform and beat data when the audio is not local. A gallery shows all
  eight live, with sensitivity, lyrics-overlay and calmer-motion switches; the window adapts to ultrawide, portrait
  and small sizes. The rail's analyser decks now read the same real spectrum. (#166)
- **The sidebar resizes freely and folds into an icon rail.** Drag its edge anywhere between 180 and 460 DIP; it no
  longer collapses on its own when the window gets narrower. Dragging past the minimum snaps it into an icon rail in
  one of three sizes — Compact (48), Default (56) or Large (80) — which you can also pick from the right-click menu's
  "Collapsed rail size" or in Settings › Appearance › Sidebar. A double-click on the splitter collapses or expands it,
  and with the splitter focused the arrow keys step its width.
- **In a narrow window the sidebar opens as a drawer.** When the window is too narrow for the sidebar and the page side
  by side (under 660 DIP), the sidebar shows your icon rail and the full pane opens as a drawer over the page.
- **Opt-in crash reporting.** Off by default: the setup wizard asks once, and Settings › Privacy & diagnostics offers
  Off, Ask each time or Automatic. After a crash or a hang the next launch says what happened and lets you read the
  full, redacted report — and attach a memory snapshot if you like — before you send it. Settings › Privacy &
  diagnostics › Crash reports lists every saved report; each row's menu offers View, Copy, Send and Delete. When Wavee
  crashes twice in a row before its window appears, it opens a small recovery window instead that can start it again,
  send the report or reset Wavee. "Delete my data…" erases every report this PC ever sent. A report says "sent" only
  once the upload has succeeded; one made while you're offline waits on your PC and goes out when you're back online or
  at the next launch; a report you deleted is never sent; and a large report with a memory snapshot gets time in
  proportion to its size. A build you compiled yourself can't send reports automatically, so it offers Off and Ask each
  time and says why. Reports go to Wavee's own crash service at crash.cproducts.dev; `PRIVACY.md` lists exactly what
  one contains. (#165)
- **Crash reports resolve to method names.** Store, stable and beta builds all carry the crash service's address and
  key, and every release uploads its symbol map, the Microsoft Store packages included, so a report arrives with
  Wavee's own method names instead of bare offsets. A release can no longer ship without them. (#165)
- **Native crashes name the faulting module and Wavee's stack.** A crash inside a driver or a Windows library now
  reports which program file it happened in and where, plus the Wavee code that called into it, so these crashes
  group by cause instead of all landing in one bucket. Their memory snapshots keep the exception record, so a
  debugger opens straight on the faulting instruction. (#165)
- **Send a test crash report (Developer mode).** Settings › Privacy & diagnostics › Developer can now build a real
  crash report without crashing — a caught test exception thrown through Wavee's own code, the redacted log tail and a
  memory snapshot of the running app — and send it to the crash service the normal way, then say whether it arrived,
  with its report id. Wavee keeps running, and the next launch doesn't mistake the test for a crash. (#165)
- **A Privacy & diagnostics tab.** Settings gets one tab for what Wavee records and what leaves your PC, in place of
  the Logs tab and the rows that were scattered through General. It starts with what leaves this PC (Spotify, lyrics
  providers, GitHub, and the crash service only when you opt in) and the three-way crash-report choice, Off, Ask each
  time or Automatic, with the memory-snapshot switch beneath it; "Delete my data…" and the privacy policy sit beside
  your install id. Saved crash reports are one list, each with its own "…" menu. Under Logs it shows the session's
  events, warnings and errors as they change, and the two detail levels; Playback runtime, Spotify Connect and Realtime
  capture are together under Tools; and the developer switches share one group at the bottom.
- **The log viewer is a page of its own.** It opens from the tab or from `wavee://open?route=logs`, and Back or Esc
  returns to where you were. The session picker and Open folder sit in the header, and one toolbar holds the filter,
  the level segments with their counts ("Warnings · 368"), the category list, Copy, Export and a "…" menu for Newest
  first, Group repeats, Wrap long lines, Verbose, Clear view and Report this session…. The Time header sorts the list,
  and the footer says how many events are shown and loads more.
- **Scrubbing is audible.** Dragging the seek bar now plays what is under the thumb: short, soft snippets that follow
  the speed of your drag and fall silent 150 ms after you stop moving, with one seek landing when you let go. A music
  video shows the frame under the thumb as you drag. While a song is paused, or playing on another device, the drag
  stays visual and a single seek is sent when you let go. Audible scrubbing covers Ogg Vorbis and FLAC; other formats
  scrub silently. (#167)
- **Keyboard seeking has a speed ladder.** With the player bar or the full-screen view focused, Left and Right step 5
  seconds; keep a key held and the steps grow to 15 seconds after half a second and 30 seconds after a second and a
  half, at most one step every 150 ms, and Shift makes a fine 1-second step. The bar and its time label show where you
  are heading, and one seek lands 250 ms after the last press; a live podcast stays inside its window. (#167)
- **Normalization has modes.** Settings › Playback now offers Quiet, Normal and Loud (−23, −14 and −11 LUFS) and an
  Album option that keeps the loudness differences between an album's tracks. They apply to Spotify streams, lossless
  and local files (their ReplayGain tags), and a change is heard on the song that is playing within a moment instead of
  from the next one. A first run also starts at a volume of about −6 dB instead of −9 dB. (#167)
- **A "Playback health" card on the Diagnostics page.** It says whether this session's audio has been clean, how many
  dropouts there were and how long the longest one lasted, the likely cause (the decoder fell behind, the output device
  was late, a garbage-collection pause or a slow download), whether the audio threads got Windows's audio priority
  registration, how full the decode buffer is, and how long the last seek took and how it was served. Every dropout is
  also one `audio.glitch` line in the log, and each session ends with an `audio.session.summary` line. (#167)

### Changed

- **The full-screen view's lyrics stay sharp.** Lines other than the one being sung are no longer blurred there (the
  sung line keeps its glow), which was the view's biggest per-frame cost. The Winamp deck's oscilloscope option is
  gone: there was no waveform to draw, so the trace was synthesised. (#166)
- **Scrolling runs on a new model.** Every list and page scrolls through one motion plan per viewport, shared by the
  wheel, the touchpad, touch, the scrollbar and the keyboard, and posed at each frame the screen shows. In practice:
  the wheel glides from notch to notch instead of stepping and pulsing, and works over a track list's column header
  too; a touchpad swipe moves the distance your fingers did, without overshooting or a hiccup where the coast takes
  over; a fling ends cleanly instead of crawling for a second, and doesn't stall or drop rows when a page grows under
  it; leaving a page mid-fling no longer leaves the app in "scrolling" mode; and a page you return to lands on its
  position at once instead of creeping into it. Sticky headers, parallax and edge fades follow the same plan, and
  scroll positions are remembered per tab.
- **Spotify Connect follows the device that's playing.** While your phone plays, the Queue panel mirrors its queue and
  what it's playing from, and a click on one of its rows skips there. A song you start in Wavee starts that song on the
  phone instead of just resuming it, from a row or a page's Play button alike. Picking "This computer" in the device
  picker takes playback over, mute is one state that every mute button reads, and the connection recovers on its own
  after sleep or a network change.
- **The queue survives a restart.** The whole queue comes back — the songs you queued by hand and the autoplay
  suggestions — with their titles and "Playing from", instead of only the current song.
- **Wavee decodes the audio itself.** Ogg Vorbis and FLAC now play through Wavee's own decoders, and a seek lands
  exactly where you asked. Lossless is offered when it's available.
- **Decryption keys are kept between launches.** A song you have played before starts without fetching its key again;
  the keys are stored encrypted on your PC, tied to your account.
- **Browse sections load whole.** A section page loads all of its items at once instead of paging them in, the Charts
  card shows Spotify's real chart playlists, and a section that can't load offers Retry instead of an empty page.
- **A finished daylist says it is updating instead of counting to zero or keeping the old edition.** When a daylist
  window ends, Home and the daylist page show "Updating your daylist…" with a spinning ring and the next daypart on its
  way, and the hero card, the playlist page and its tracks move to the new edition as soon as Spotify has it — no
  relaunch needed. The first check goes out 5 seconds after the window ends, with a few more over the next minutes
  (and on wake from sleep or when you return to the window) while Spotify still serves the old one; if the new edition
  is still late after that, Home says so and offers Check again. A newer edition always replaces the saved one, the
  countdown stays in step with the clock after sleep, opening the daylist page no longer erases the hero's masthead,
  and the hero card shows the daylist's whole cover art. (#162)
- **Developer mode and the FPS overlay apply at once.** Turning either on now shows the lyrics inspector, the
  test-notification rows and the overlay straight away instead of after a restart, and the items under Developer grey
  out while developer mode is off.
- **The capture and file log levels left the viewer.** The two level lists that sat in the viewer's filter row are
  Settings › Privacy & diagnostics › Logs › Detail level, "In the viewer" and "In the log file"; the viewer keeps
  Verbose in its "…" menu.
- **Log files are kept for 7 days, up to 250 MB, instead of the newest 7 files.** At about 60 MB a day the old rule held
  little more than a day, so past sessions were usually gone. A new file still starts each day or at 10 MB, the file
  Wavee is writing to is never removed, and a size roll is named `wavee-yyyyMMdd-HHmmss.log` in local time.
- **Memory samples and the engine's pacing lines are no longer logged as warnings.** A memory sample warns only when
  the working set reaches a new peak, and the render-pace, wake and display lines are information, so the Warnings
  count in the viewer shows what needs a look and the log files stay small.
- **Cleaner sample-rate conversion and a transparent limiter.** A 44.1 kHz song on a 48 kHz output is now resampled with
  a 64-tap windowed-sinc filter instead of straight-line interpolation, so bright material no longer carries aliasing.
  The limiter that catches EQ boosts and loud masters looks 2 ms ahead of the music so it can ease peaks down in time,
  and it now sits before the volume control, so the tone no longer changes with the volume slider. (#167)

### Fixed

- **Audio no longer halts or stutters while the computer is busy.** The threads that decode ahead and keep time now run
  with Windows's audio scheduling priority and are exempt from power throttling, so a game, a build or a minimized
  window no longer starves them. The decode buffer is 2 seconds deep (it was half a second), with the last second kept
  behind the playhead, and when it does run dry the output fills the gap with a short silence and resumes behind a
  larger cushion instead of stopping and restarting the audio device over and over, which sounded like a buzzing
  stutter. A lost output device is noticed at once instead of leaving pause and seek hanging. (#167)
- **Seeking is instant inside what is already loaded, and the seek bar never jumps back.** A seek within the last second
  or the next two seconds of decoded audio is a 5 ms crossfade. A seek into data that is already downloaded opens a
  second decoder and swaps over while the old audio keeps playing until the new spot is ready; a far seek lets the old
  audio run for up to 80 ms, then goes quiet until the new position arrives. Several seeks in a row land only the last
  target, and a second seek can no longer end a Vorbis track early. The bar and the time label stay where you dropped
  them, in the player bar and the full-screen view alike and while another device plays over Spotify Connect (the bar
  jumps at once and one seek is sent), instead of stepping back to the old position until the next report. (#167)
- **Browse section pages failed to load, showed their title twice, and a decade lost its parent crumb.** Featured
  Charts, Food, drinks & music and every other section drill went straight to "Failed". The page now loads its
  section, shows its title once in the masthead, and a category tile on a category page drills with that page as its
  parent, so Decades › 00s keeps its breadcrumb. Home's "See all" carries the section's title and the Home crumb too.
  (#156)
- **Section and Browse grid cards had no hover, play button, menu or now-playing pill.** The section drill grid
  (Browse › a category › a section, Home "See all", Featured Charts) and the Browse category grid drew their own cards.
  Both now use the app's one shared card — hover plate, hand cursor, play button, "…" and right-click menu,
  now-playing pill, drag, and a tooltip on a title only while it is cut off — and their loading skeletons are the
  card's own shape. A click on a cut-off title inside a grid now opens it. (#157)
- **Cards and rows behaved differently depending on the page: some had no hover, no click, no menu or no play button.**
  Every media card, row and tile is now one shared surface, so the hover plate, hand cursor, focus ring, play button,
  "…" and right-click menu, now-playing pill, drag and a tooltip on a cut-off title are the same everywhere. A card
  lights up while its album, playlist, artist or show plays, and its play button then pauses instead of starting it
  again. The rail's "Next up" rows can be clicked (they skip to that song, exactly as the queue panel does); playlist
  recommendation rows get a row click, play button and menu; Home and Recents episode rows get the episode menu; album
  and artist music videos get a real play button, menu and drag; the album page's "More by" rows get their menu;
  Search and library search results, queue rows, concert and module cards follow the same rules; and the sidebar's
  pinned cards, grid tiles and collapsed-rail tiles gain hover, focus, the now-playing pill, drag and (on the rail) a
  right-click menu. Text-first tiles (podcast doors, show cards, Browse and chart tiles, the artist pick, a clickable
  detail cover) keep their own look but take the same hand cursor, keyboard focus and title tooltip. The play button
  now appears when you hover a card, not only when the pointer lands on the button itself, and a card's hover
  controls are only built when they're needed, which takes noticeable time off opening an artist page. (#160)
- **Library › Artists crushed the artist name and the album titles to one letter in a narrow reader.** The artist band
  and every album head were single rows in which only the text could shrink, so at a ~390 DIP reader the name read
  "Tro…" and titles "P…". Below 772 DIP the band stacks its controls under the name (which may take two lines), below
  640 DIP the album head puts the title on its own line above the length and the circles, the album pane's "Open album"
  link no longer clips, and a cut-off name or title shows its full text in a tooltip. (#158)
- **Shelf cards took two Tab stops, and arrow keys after a click started from the old card.** A card inside a shelf now
  leaves focus and the click to the shelf's slot: one Tab stop per card, arrows move from the card you clicked, and the
  card still lights up its play button and "…" while its slot has keyboard focus. (#159)
- **Podcast pages: filtering, right-click, overlapping cards and the toolbar.** A filter or a search now shows just
  the matching episodes with a count that matches the rows (sorting keeps the resume card and Up next); a search that
  matched only the resume episode no longer shows "1 of 326" over an empty list. Up next, the resume card, the
  new-visitor cards and More like this have a right-click menu; Up next shows covers when the episodes aren't
  numbered instead of a blank column, and no longer repeats what New since your last visit shows. Cards no longer
  overlap the next section when a filter changes the list's width. The toolbar measures itself: the search box folds
  to an icon before any filter chip is cut off. More like this loads once per visit instead of on every keystroke.
  (#164)
- **Covers no longer turn blurry or stay blank.** A sharper cover already on screen is never replaced by a softer copy
  (the soft podcast covers), and artwork past the first few of an artist's top tracks no longer stays blank.
- **Your own playlists showed an empty tile in the side rail until their page had been opened once.** A playlist with
  no cover of its own shows a 2×2 mosaic of its first four album covers; the sidebar now fetches those covers itself,
  in one batched request, and keeps them on disk, so the mosaic paints as soon as the playlist list loads after a
  relaunch. Editorial playlists with a real cover are unaffected.
- **A cold playlist open showed empty rows between the shimmer and the tracks, and the detail rail snapped in.** The
  track list now stays in its skeleton until the first page of rows knows its title, album, duration and art, so a
  cold open no longer flashes blank rows, and a row further down keeps its placeholder until its own data lands. The
  two-column detail rail has a skeleton shaped like the loaded rail (cover, owner, title, meta, Play, blurb) that
  cross-fades once when the header answers — album, playlist, show and Liked Songs share it.
- **Artist and album pages flashed the app accent before their own colour.** Play, links, the pivot underline, hearts
  and the queue's Shuffle/Repeat/Autoplay chips painted blue for a few frames and then flipped to the cover's colour.
  Cover colours are now kept on disk (warm on relaunch), the album carries Spotify's extracted cover colour like the
  artist header already did, and every accent surface holds the previous page's colour until its own is known,
  cross-fading when it lands.
- **The artist hero popped in at full brightness under a blue veil.** The photograph now fades up, and the veil and wash
  take the artist's own header colour on the first frame — neutral when there is none — instead of the app accent.
- **The album page's right column jumped when its sections landed.** The column reserves its space once from what the
  album already knows (a single reserves no rows block), the remaining difference eases instead of snapping, the About
  card no longer stretches to fill a short page and then shrinks as "More by" fills in, and the watch-video card and
  "Fans also like" arrive together with the tracklist rather than a beat later.
- **Album track lists dropped their shimmer for two rows and then filled in.** The list stays in shimmer until its
  first page is in (twelve rows, or all of a shorter list).
- **The album's About and Featured-on sections appeared one after the other.** The band waits for both, or 400 ms,
  before its one swap, and asks for them at the tracklist's priority.
- **An artist's Top tracks could shimmer forever after a network hiccup.** A partly refused answer no longer seals the
  missing fields for the whole session: they are asked again when the session comes back online, the band shows Retry
  when nothing answered, and Retry re-asks everything the band needs.
- **Search painted its facet tabs a beat before the results.** The tab row now holds its skeleton until the query's
  first results have answered and enters with the same rise-and-fade, so both arrive on the same frame.
- **The tab's label changed before its page did.** The label follows the page and switches after the outgoing
  page's exit.
- **A tooltip outlived the page it described.** A tooltip opened from a row that navigated away under a still pointer
  stayed open; every navigation now closes the open tooltip.
- **Discography cards painted their hover plate and selection outline 20 DIP past the meta line.** The card grew into
  the grid's row gap; it is pinned to its own height.
- **An expanded discography drawer showed a grey stub pill under its rows.** The floating selection bar now appears
  only while something is selected.
- **A single's "Watch the official video" card read "0 songs".** An unknown track count is no longer shown as zero.
- **Artist biographies showed `&#34;` and `&#8217;` as text.** One HTML-entity decoder now handles numeric, hex and
  the named set for the bio lead, the About card and rich text alike.
- **The verified check on the album's About-the-artist card sat at the far right.** The name shrinks to its text
  with the check directly after it.
- **Emoji rendered as grey silhouettes.** Colour emoji now draw in colour.
- **The search box showed a grey completion while it was not focused.** The inline suggestion now shows only while the
  box has focus and clears when you leave it.
- **The title bar could stay on "Connecting…" after you were signed in.** It now turns into your avatar as soon as the
  account is ready, without needing a resize.
- **The Queue panel clipped its Shuffle/Repeat/Autoplay row and squeezed its rows in a narrow panel.** The chip row
  wraps instead of clipping, and queue rows keep the title and artist readable.
- **The player bar's transport jumped and the seek bar breathed when a track started.** Every slot on the right of the
  bar is now reserved up front and only its contents fade with playback state.
- **Leaving the now-playing title mid-scroll left it cut off.** The scrolling title glides back to its start when you
  move away, and the bar's title scrolls on its own at a slower pace.
- **Playing another track from the same album or playlist re-asked autoplay and appended fifty rows each time.** The
  autoplay suggestions already in the queue are kept when you play from the context that's already playing.
- **Autoplay suggestions appeared only after a skip, and never for a restored session.** Suggestions — like a context's
  next page — are now asked for when about three quarters of the current run has played (or a few rows remain), an
  ask made offline is retried once you're back online instead of giving up, and they follow on from Spotify's previous
  answer instead of repeating it.
- **The next track was not warmed for a restored session.** The next two songs are prepared ahead of time after a
  restart too, and again once the session is online.
- **Spotify Connect lost Wavee as the active device every couple of minutes.** The connection to Spotify timed out
  just before Spotify's own keep-alive arrived, so the session dropped and re-registered the device — hundreds of times
  a day — and every other client saw Wavee leave. It now outlasts two keep-alives.
- **A relinked liked track showed as blank and could not play.** Spotify serves some old track ids under a newer id;
  the old id now picks up the newer one's title, art, artists and duration, and playback picks a version that's
  allowed in your market.
- **A liked track Spotify no longer resolves rendered as an empty, playable row.** Such tracks are now marked
  unavailable: dimmed, "Unavailable" in the duration column, no play button, and hidden by the playable-only filter.
- **A failed load left the player stuck until another song was played.** Clicking the dead row now retries it, and
  Previous / Next stay available after an error so you can skip past it.
- **Playback stopped at a dead row.** Next / Previous and the natural advance now skip unplayable rows, a song that
  fails to load during an automatic advance skips to the next playable one (at most three in a row), and the queue
  labels such rows "Unavailable" instead of showing loading bars.
- **Music videos stuttered a few seconds in, and again every time the pop-out was reopened.** The video picked a low
  quality from a pessimistic guess, then rebuilt itself twice as it measured the real speed. It now measures fast
  connections correctly, never changes quality on a guess, and remembers the last measured speed across launches to
  pick the starting quality.
- **A track with a music video didn't always show the video badge.** Playlist tracks Spotify lists under an older id
  never showed it, a cached track could lose it for good, and the Classic track list never drew it. All three show it
  now.
- **The player bar kept an empty hole where the video button would be.** The video button's space now exists only
  while the current track has a video; volume, lyrics and the rest take its width otherwise, and the bar eases between
  the two widths.
- **Scrolling stuttered while covers were downloading.** With covers and colours streaming in, track rows, cards,
  tooltips, section headers, the sidebar, the playlist page and the lyrics rows re-rendered on every scroll frame.
  Updates are now paced while a scroll is live, and each of these redraws only when a value it actually shows changes.
- **Track rows rebuilt themselves on every recycle.** A row reused during a fling rebuilt its whole contents, up to
  40 MB of garbage in one fling on a long playlist; each row is now built once and only its values change.
- **Cover uploads hitched the frame.** A downloaded cover was copied again before it reached the GPU, through a freshly
  created upload buffer each time. It now goes straight to the GPU, upload buffers are reused and budgeted per frame,
  covers for rows just off screen are fetched at a lower priority, and the cover cache on disk trims as designed.
- **Cover downloads churned shared memory.** Download buffers are sized from the response and reused from a dedicated
  pool.
- **Storage › Delete old logs deleted the file Wavee was writing to.** It matched today's `wavee-<date>.log` along with
  the old ones, so the folder emptied until the next roll, past sessions were gone and a crash report's log tail came
  up empty. It now keeps the file Wavee is writing to, as its confirmation always said.
- **A crash report's log tail could be yesterday's file and miss the lines that led up to the crash.** The tail is now
  the day's file at the moment of the crash, read after the log queue is flushed, so it ends with those lines.
- **The log viewer's session picker looked empty without saying why.** It now says when it is reading, when there are
  no past sessions on disk, and when the log folder couldn't be read, and every walk of the folder logs one
  `log.sessions.listed` line.
- **Export session on the live log exported only the visible rows, without timestamps.** It now writes the whole
  session with timestamps whatever the filter, and a past session's footer says how much of it is shown ("last 4,096
  of 17,936 events").
- **A deep link that arrived with a trailing NUL carried it into route ids and log lines.** The NUL is trimmed before
  the link is parsed.
- **Diagnostics flagged handled playlist and collection updates as ignored.** The flight recorder marked every
  `hm://playlist/…` and `hm://collection/…` push as an ignored frame although the library applied it — hundreds of
  false ambers a day in the anomaly list. A frame is now marked ignored only when nothing took it, with whether that
  was on purpose. (#163)

### Known limitations

- **The API console is gone from Developer mode.**
- **Library edits made while offline are not replayed later.** 0.2 kept a queue of failed library changes and sent
  them at the next sign-in; 0.3 doesn't.
- **The output-device list only remembers your pick.** Audio follows the Windows default output device.

### Developer

- **`Entities.Invalidate` / `InvalidateEdge` — the planner's fifth mark, `Stale`.** A known group can now be declared
  out of date without blanking it: the row keeps rendering, the planner re-asks through the ordinary demand path, the
  next answer at any authority lands, and the mark clears itself. The daylist rollover is its first user. (#162)
- **Scroll diagnostics.** Every wheel/drag burst writes a `scroll.burst` line (the engine's own per-burst verdict,
  written while the scroll probe is at Summary or Trace), and Diagnostics gains a Scroll card: probe level, feel
  profile and a CSV export to `logs/scroll-<timestamp>.csv`, both settings persisted.
- **`frame.slack`.** When the loop did not run for more than 12 ms while a scroll was live, a `frame.slack` line now
  says whether the gap was a GC pause, the wake model sleeping or pre-emption, so a hole mid-drag names itself instead
  of showing up as an unattributed long frame.
- **`scroll.frames` names the sidebar's re-plans.** Every wheel/drag burst's `scroll.frames` line also says which
  planner input made the sidebar re-plan during the burst (`sidebarReplans= railBumps= causes=`).
- **`nav.frames` reported idle refreshes as missed vblanks.** The counter counts every refresh between two presents, so
  a page the user was reading logged "missed=301"; the navigation rollup keeps only the figures that count frames that
  ran long, and the scroll rollup keeps the cadence counter where the loop is continuously live.
- **`dotnet build Wavee.slnx -c Release` shipped the Debug engine in the app's output.** MSBuild unsets the
  configuration for project references that live outside the solution, so the engine built as Debug and its
  assemblies were copied into `bin\Release`; that engine runs a full-scene parity audit every frame (two thirds of all
  CPU, about 500 MB/s of allocation) and made every JIT run look pathologically slow. References now keep the parent
  configuration, and the startup log names the engine flavor (`engine=release|diag`).
- **Connect put-state warning.** Every accepted put-state whose echo does not name Wavee as the active device now logs
  a warning, so a lost Connect state can be traced.
- **Dutch and Korean crash and consent text are drafts.** The crash prompt, the recovery window, the saved-reports list, the
  privacy settings and the setup wizard's crash-reporting card have Dutch (nl) and Korean (ko-KR) drafts; both
  languages stay disabled in the language picker until their tables are reviewed. (#165)
- **`--stress-audio` load test.** `Wavee.exe --stress-audio --file <track> --burners 2 --memory-mib 2048 --minimize
  --seconds 60` plays through the real audio device while spin threads at every priority class, memory churn, a
  minimized window and (with `--battery-saver`) execution-speed throttling lean on the machine, then prints the glitch
  ledger and exits 0 only when there were no dropouts (`--allow-one` tolerates one), so "does it halt under heavy use"
  has a number instead of an opinion. (#167)

## [0.2.10] - 2026-09-12

Idle GPU and memory on the Snapdragon. Wavee sat at 50-68 % GPU and 520 MB-1 GB of working set with nothing on
screen moving, and the investigation behind this section is in `docs/plans/wavee/gpu-memory-investigation-2026-09-11.md`.
Almost all of it is engine work; the app side is the memory governor, the response buffers and the instruments.

### Fixed

- **Cached album pages could remain empty after startup.** An incomplete page opened before the live backend was
  ready now retries its normal catalog load when authentication finishes, preserving the cached header. (#118)
- **Playback did work for hidden meters and neutral effects.** Level analysis now follows visible meter demand,
  unity DSP passes skip their sample loops, and audio management sleeps until work arrives. Constant non-unity
  gain uses SIMD without changing ramps or PCM values. Snapshot text measurements no longer reserve a large
  payload for every non-text scene slot. (#118)
- **Artwork could flash during playback.** Image reveals now use shared wall time instead of the animation
  clock's clamped/resynced delta, so sparse UI publications cannot rewind a completed fade. (#118)
- **Paused immersive lyrics kept repainting the background.** The decorative drift timer now stops while paused
  and resumes from its held phase. (#118)
- **Pause could leave lyrics animating after audio stopped.** A late host position report can no longer overwrite
  pause intent while the asynchronous audio pause is still queued. Seek-bar position updates also avoid rebuilding
  its component tree. (#118)
- **Lyrics and scrolling triggered unnecessary full redraws.** Verified unchanged publications now preserve
  submission continuity, and off-window damage no longer counts toward the full-redraw cutoff. (#118)
- **An exit animation could disable its own cleanup backstop.** With animations owned by the render thread,
  an orphan could not request the UI frame needed to reclaim it. Ready or expired orphans now wake cleanup,
  and an otherwise idle window waits no longer than the existing two-second backstop. (#118)
- **Lyrics playback repainted static parts of the page.** The Liked Songs heart clip no longer rejects partial
  repaint when its mask and rendering layers are separate. Consumed damage now expires independently from new
  descendant updates, and an older snapshot cannot hold the damage history open after navigation. (#118)
- **The render loop never went idle.** Leaving a page while its scrollbar was still inside the two-second idle-hide
  after a scroll froze that row forever: it was skipped before the liveness check so it was never dropped, it was
  counted as needing a frame anyway, and the ticker's own parked-set was never cleared when the page was evicted —
  so a recycled node index inherited it and froze a *new* page's scrollbar too. The loop held at panel rate with
  nothing animating, for the rest of the session. Parking now lands the bar at rest and retires its row. A bar that
  was visible when you navigate away is gone when you come back, rather than resuming mid-fade. (#118)
- **Open lyrics held the UI thread at panel rate through every instrumental gap.** The per-frame stepper mounted on
  "is playing", so it ran for the whole of a track whether or not anything on the surface was moving: an instrumental
  intro with the panel open measured 4146 frames in 30 s, 4085 of them recorded and thrown away, to render 61. It now
  mounts only while a lane is actually in flight — a line being sung, a glow cross-fade, the σ ramp, a handoff
  cascade, the interlude dots, an owed follow landing or the detached/resync countdown — and an idle surface re-arms
  from a one-shot timer at the next syllable instead of polling for it. Nothing is lost across the gap: the wipe, the
  glow and the dots are read from the media clock rather than accumulated, so the first frame back lands exactly where
  it would have. An intro, a break between verses, an outro, a track with no timed lyrics at all, and a paused surface
  now cost the loop nothing. (#118)
- **Every awake frame repainted the whole window.** An animated node marked every ancestor up to the root as moved,
  and the renderer damages a moved node's subtree bounds — which at the root is the window. One scrolling title
  therefore repainted every pixel, at panel rate, against the renderer's own promise that "a spinner repaints a tiny
  region". A pose now damages only the node that actually moved: measured coverage for a small animated leaf goes
  from 100 % to 0.53 %. A row whose value did not change damages nothing at all, so a 60 Hz animation on a 120 Hz
  panel stops paying for the frames in between — and those frames now skip the scene recording as well as the
  present. (#118)
- **Two things moving in different corners forced a full repaint.** The partial-repaint path was capped at a single
  rectangle whenever anything on screen was mid-fade, so a scrolling title near the top and a playhead at the bottom
  were merged into one rectangle covering most of the window, which then failed the coverage test and repainted
  everything. They stay separate now. (#118)
- **A fading edge disabled partial repaint entirely.** Every list in Wavee has a soft fade at its edges, and that
  alone made a frame ineligible no matter how little of it had changed — so in practice almost every frame repainted
  the whole window. (#118)
- **A blur on screen did the same thing, for the whole of playback.** The lyrics surface softens the lines around the
  one you are on, and any blur at all disqualified the frame from partial repaint — so with lyrics open, every frame
  repainted every pixel at the panel's rate while a single wiping line was all that had actually changed. That was
  the difference between 69 % of the GPU and a strip. A blurred surface now repaints the strip: the renderer draws a
  blurred group's source slightly wider than the damaged region so the blur has real pixels to read at the edges,
  redraws only the damaged part, and grows a moved thing's damage by the reach of any blur above it so nothing stale
  is left ringing it. Verified pixel-for-pixel against a full redraw on the Snapdragon's GPU. (#118)
- **The weak-GPU memory budgets never applied.** The adapter was classified *after* the image pipeline had already
  been sized, and an unclassified adapter counts as a discrete one, so every UMA machine — the Snapdragon included —
  silently ran with desktop-GPU budgets: 32 MB of pixel pool instead of 16, 64 MB of image cache instead of 24,
  16 MB of blur cache instead of 8. (#118)
- **Album art was budgeted at the wrong size.** The cache counted decoded pixels while the GPU commits a rounded-up
  square texture, so a 150-pixel cover was counted as 90 KB and actually held 262 KB. The cache believed it was
  inside its cap while holding roughly three and a half times it. Covers are also now released when you navigate
  away from a page, instead of only when some unrelated image finished loading. (#118)
- **A video kept its decoder alive for the whole session.** Playing one video left a second graphics device, a Media
  Foundation engine and its decode surfaces resident until the app closed — none of it visible to any memory
  counter, because the app only ever receives a handle to it. It is now released after the video has been idle for
  half a minute, while skipping between tracks still costs nothing. (#118)
- **The memory governor could never fire.** It read whole-machine memory pressure, which on a 16-32 GB laptop stays
  near zero while Wavee holds a gigabyte, and nothing was registered at the level it sheds at when pressure is
  normal — so the thirty-second check freed nothing, ever, on either count. (#118)
- **A playlist could sit on placeholder rows forever.** Opening one from a link whose address carried an encoded
  trailing space sent that space all the way to Spotify, which rejected the request — and because the track list had
  no way to say "this failed", it went on shimmering as though the songs were still on their way. Nine minutes of it
  in one session, over a playlist that had opened perfectly a few minutes earlier. Link addresses are now trimmed
  after they are decoded rather than before, and a fetch that dies says so, with a Retry, instead of pretending to
  load. A list that already has songs never blanks itself into an error if a later refresh fails.
- **A pending tooltip kept the UI thread awake.** The tooltip's show delay, its five-second dwell and the menu and
  command-bar cascade timers were an invisible animation polled from a per-frame re-render, so hovering anything while
  scrolling pinned the loop at panel rate: one twelve-second scroll counted several hundred needless tooltip renders
  and 463 frames held awake by that poller alone. They are now one-shot host timers that fire once and never
  re-render; the delays are unchanged. (#118)
- **A fading edge leased a 56 MB scratch for a few strips.** The edge-fade snapshot stacked its four edge strips
  vertically at the widest strip's width, so a full-window fade asked for a 1792×8192 surface to hold under a
  tenth of that area. The strips now pack side by side and the same fade leases 28 MB. (#118)
- **A scrollbar's hover dwell kept the loop awake.** The conscious scrollbar counted its 400 and 500 ms expand and
  contract dwells by re-rendering a stepper every frame, so every hover and every scroll bought a run of frames in
  which nothing moved. The dwell is now a one-shot host timer; only the 167 ms width tween and a held page-repeat
  still step per frame. (#118)

### Changed

- **Large responses are no longer copied twice.** Each catalog response was buffered and then copied again, and
  compressed bodies were copied a third time purely to satisfy a constructor — every one of them on the large-object
  heap, which nothing in the app ever compacts. (#118)
- **The diagnostics can now see GPU memory the engine does not own.** `mem.sample` reports the adapter's own
  per-process figure beside the tracked total, so the difference — Media Foundation's surfaces, the driver's arenas,
  shader compilation — is a named number instead of an unexplained gap. Image memory is also broken down per texture
  size rather than collapsed into one row, and frame repaint coverage is reported as a percentage, since every
  successful partial frame used to round to "0.0". (#118)
- **The frame log now names what is keeping the loop awake.** When something subscribes to the frame clock the loop
  runs at panel rate for as long as it stays subscribed, and the log could only say *that* one had — never which one,
  which turned a one-line answer into an afternoon of guessing. The thirty-second line now ends with the count and
  the components themselves (`pollers=1:LyricsFrameStepper`), and a gate holds both halves: that the names are right,
  and that the count falls back to zero when they unmount.

## [0.2.9] - 2026-09-11

The engine underneath is FluentGpu's "Operation ultra-fast" work, and much of the app side is what that engine
exposed — retained pages, per-frame component churn, art slots that never repainted. On top of it: the Now Playing
player styles, one authority for who owns Spotify Connect playback, lyrics that sweep and a blur you can turn down,
a pop-out video window you can move again, and a pass over every flicker, jump and colour flash a frame-by-frame
look at the app found. It also lands the always-on frame instrumentation, without which none of it could be
measured.

### Added

- **Appearance › Lyrics blur.** A strength slider (0–100 %) for the lyrics depth-of-field and glow blur; 0 removes
  every lyrics blur layer. Auto picks 40 % on a weak GPU tier (the Snapdragon's Adreno) and 100 % elsewhere. The
  depth-of-field ramp now writes in the renderer's own 0.5 σ buckets, and the active line's glow never nests inside a
  blurred layer, so a line hand-off no longer re-blurs the voice row every frame. Moving the slider applies at once,
  playing or paused, instead of at the next line. (#141)
- **The track expander shows who added the track.** "Added by" carries the same avatar + name chip as the Added-by
  column instead of a bare name. (#135)
- **Sidebar pins sync with Spotify.** The Pinned section mirrors the account's own pins (Spotify's `ylpin` set):
  playlists, albums, artists, shows, Liked Songs and playlist folders,
  read on sign-in and on every push, and written back when you pin or unpin in Wavee. Liked Songs uses the spelling
  Spotify actually sends (`spotify:collection`), a folder syncs by its rootlist id and renders disabled with a reason
  until its rootlist entry arrives, and pins Wavee cannot show (Your Episodes, Local Files, audiobooks) are left
  untouched on the server. A pinned item no longer appears a second time in Playlists, Your Library, the Library V3
  list or the rail — in every design, and a Liked Songs pin that arrives from Spotify is a proper route pin:
  titled, clickable and the same height as its neighbours. In the collapsed rail a pinned folder is a folder tile
  that opens the folder, not a playlist cover that does nothing. (#102)
- **Player styles for Now Playing.** The Now Playing rail's cover gets a header with a Cover | Player switch and a Player style flyout: twelve
  players in three rows — Record, Cassette, Reel-to-reel, CD/MiniDisc; Turntable, iPod Classic, Winamp, Hi-fi VU; Zune, WMP visualizer, Canvas
  drift, Picture disc — each with its own options (vinyl finish, size and speed, cassette shell and label, iPod body, Winamp skin, …). The
  record's tonearm cues, lifts on pause, seeks, rides the run-out into a locked groove and returns to its rest the way a turntable does. The
  choice is remembered per user and is also reachable from the artwork's right-click menu, Settings › Appearance › Now playing and the command
  palette. (#142)

### Changed

- **Sidebar shortcut rows are 40 DIP, and the Shortcuts band has no header.** Glyph rows (Your Library, DevTools,
  any Curated shortcut section) used the subtitle pitch of 44 while never showing a subtitle, so they read taller
  than the pinned rows beside them; they now take the ladder's Cozy-without-subtitle height in the pane and the
  rail. Home sits directly under the title bar; the quick layout menu moved to the Pinned header. (#134)
- **The app measures its own frames.** `frame.slow` writes one line per frame over the panel's refresh interval
  — rate-limited but counted — with the phase split, GC deltas and, when the render census fired, which
  components rendered and which allocated. `nav.frames` rolls the four seconds after a route change up into fps,
  counts over budget / 33 ms / 100 ms, missed vblanks, time to first frame and the worst frame; `scroll.frames`
  does the same for a wheel or drag burst; `mem.sample` records the working set at each window close and at
  process end. The census is on unconditionally: a slow frame that cannot be attributed is a slow frame that does
  not get fixed. `ops/tools` gains the readers — perf-tour, perf-tour-analysis, nav-measure, nav-live-check,
  scroll-measure, perf-profile and perf-ws-attribution.
- Startup lines read as a timeline: `WaveeLog` anchors `SinceStartMs` to the real process start, and a Core or
  Window activation step that exceeds the 8.3 ms frame budget logs at Warning instead of passing unremarked.
- **The shell keeps three pages alive instead of eight.** A parked page holds its whole element tree and signal
  graph, so eight of them was most of a session's navigation history resident at once — over one perf tour that
  took scene nodes from 494 to 15668 and live components from 93 to 1479, with the working set never coming back
  down. Three is the live page plus a two-deep back stack. Parked pages already release their image pins, so a
  deeper back-navigation costs one rebuild, never a re-download.
- The player's elapsed-time label no longer re-renders its component on every playback tick. Reading the playhead
  in `Render` subscribed the whole component — box, hover and pressed fills, click handler and caption — to a
  signal that moves at tick rate, to produce a string that changes once a second, and two of these are mounted at
  all times. The label is now a bound channel: a tick writes one text value and nothing re-renders.
- Every shelf passes its collection rather than a count, following the engine's retained-shelf rework (21 call
  sites across 9 files). A shelf now does its own capping, so a card callback can no longer be handed an index
  past the end. Mechanical port: no shelf changes its reserved height, page size or measurement mode.
- Ambient motion is paced per source (`DefaultLoopHz`), not by a host-inferred cap.
- Scrolling and pointer motion feel closer to the finger: the present queue no longer holds a finished frame
  back a whole refresh, and the render loop picks the frame to show after the present slot opens rather than
  before. Roughly one to one and a half refreshes less latency at the same frame rate.

### Fixed

- **The render loop never went idle, and the GPU sat at ~70 % with the Lyrics panel open.** A pointer resting over a
  scrollable view held a scrollbar row forever, parked scroll bodies stayed "active", and layout re-posted an
  identical scroll frame every frame — each alone enough to keep every frame awake, and an awake frame re-submits the
  scene whenever a pixel moves. The engine now separates "needs a frame" from "has a row", ignores parked bodies for
  wake, posts a scroll frame only when it changed, names the term in its `[wake]` line, and reports the real
  `blurHeld` count. (#136)
- **Lyrics: Musixmatch's anti-scraping decoy could win.** 206 uniform four-second nonsense lines running to 13:56 on
  a 3:30 track were chosen because an ISRC match was verified by construction, tier beat score, and a better provider
  could never replace the first winner. A document longer than the track or with uniform line timing is rejected as a
  decoy, a verified candidate must align with the reference text, the background pass replaces an unverified winner,
  and Musixmatch's own status code (captcha / quota) is honoured with a token refresh. (#137)
- **The karaoke wipe stepped, even with lyrics blur at 0.** Lyrics extrapolated media time from the 15.6 ms system
  tick and applied every position sample as a jump, so at 120 Hz the wipe advanced 0 or 15.6 ms a frame and froze
  after a backward correction; and the engine's render-thread capture skipped a node written every frame until the
  next full capture, about five times a second. Lyrics now extrapolate from timestamped position samples to the
  frame's own present time and correct drift by a bounded rate change, never a step; the capture records every write.
  The record player's clock reads the same frame time. `lyrics.clock` logs zero-advance frames and the largest step
  every 30 s. (#143)
- Lyrics no longer open with the provider's title/credit header when it carries a bracketed annotation or a
  trailing "title - artist" line (Kugou's Chinese credit block). (#144)
- **The pop-out video window could not be moved.** It lost its title bar when it became chromeless and nothing took
  the title bar's place. Dragging the picture now moves the window through Windows' own move loop (Aero Snap, shake
  and the snap bar included); a click, double-click or right-click keeps its meaning and a press on a control never
  moves the window. (#145)
- **Video controls hid and showed like a flickering overlay.** Only real user activity shows them now — a slow mouse
  creep counts, a resting hand's jitter does not; buffering, a quality switch or a new track never pop them up;
  hovering them, an open menu, seeking or a pause keeps them; leaving the window hides them within half a second.
  They fade in 150 ms and out 400 ms from wherever they are (the fade used to start at its end value, so it cut), the
  seek bar keeps its colour and thumb while it fades, and in the pop-out the cursor hides with them. Main-window
  fullscreen controls respond to the mouse again — an invisible click shield sat on top of them. (#146)
- **Navigation no longer flashes the window's colour.** The chrome tint (sidebar, title bar, player bar) dropped to a
  darker neutral for a few frames at almost every navigation and sometimes jumped back to the previous page's colour:
  a page cleared the tint when it left, the next page's colour was not graded yet, "no colour" was painted as
  transparent black, and a page still fading out could republish over its successor. Pages now hand the tint over —
  the incoming page claims it and keeps the current colour until its own is ready, only the current owner may
  refresh it, pages with no colour of their own ease to a real neutral, and a clicked card's already-graded colour
  seeds the destination. (#147)
- **Page transitions no longer superimpose two pages.** The outgoing page faded on an accelerate curve and was still
  ~70 % opaque when the incoming one started, so every navigation showed a frame of mixed, unreadable text; it now
  fades out fast first, and the incoming page slides 8 DIP instead of 30. (#148)
- **Late data no longer moves what you are reading.** The player bar changes track in one step — no old artwork, no
  old position against the new duration, no Play glyph flicker, and a reserved slot for the video button; its title
  no longer ping-pong scrolls while idle. An album page no longer shows the "Minified album view" notice or a wrong
  total duration while its rows load, and "About this release" appears once, complete. Artist pages keep one
  play-count format and never re-create the Top tracks rows when the column width settles. A daylist's countdown
  ticks. A playlist or mix opened after it changed waits briefly for the fresh copy instead of painting yesterday's
  and swapping it, and its rows only animate for real edits. Sidebar clicks hand the page a preview like Home cards
  do. Search and Browse skeletons have the shape of the page they stand in for. (#149)
- What's new: the highlight cards are the same translucent cards as the rest of the page instead of a darker opaque
  grey, the viewer's page dots are centred under the picture, and stepping between highlights no longer makes the
  viewer grow and snap back — it keeps the tallest highlight's size and cross-fades the text in place.
- **Less motion that was not asked for.** Wide track rows no longer shrink when pressed, cards under a resting
  pointer no longer grow right after navigating back, the sidebar equaliser honours reduced motion, and a lyric line's
  hand-off dims and brightens at the same pace. (#150)
- **Connect: who owns playback is decided in one place.** Six incidents had one cause — two ownership authorities
  (the controller's own flag and active-device transitions, the projection's raw active id with a 5 s wall-clock
  grace) and several writers that told Spotify `is_active=true` without asking who owns playback. While a phone
  played, Wavee restarted its last track every ten seconds at the phone's position and stopped it again as "stray";
  picking "This computer" resumed Wavee's stale session at the phone's playhead while the bar still said "Playing on
  iPhone", and the play button then went to the phone (403); a launch announced Wavee active over a playing phone;
  the transport showed Play while audio played; a takeover that arrives as an empty frame and then the phone's was
  read as a stray. Ownership is now one state — this device, another device, or nobody — folded from the server's own
  timestamps, with the server's answer to our claim as the verdict; routing, the audio host, now playing and the wire
  all read it. Picking this computer while another device plays asks Spotify to transfer playback here, a claim that
  loses is stopped at once, and a click queued behind a takeover is dropped instead of pulling playback back.
  Settings › Playback links a Connect diagnostics page, and `connect.owner`, `connect.cluster`, `connect.echo` and
  `playback.load` lines log every decision. (#138)
- **The player bar repeated a line: "LP / LP", "Damiano David / Damiano David", or the title where the artist
  belongs.** When "Playing on <device>" appeared above the title — or went away — the title and artist lines had no
  identity of their own and the engine matched them by position, so one slot reused the other line (frozen at mount).
  Both lines are keyed now, and the engine matches unkeyed siblings by their order among unkeyed siblings, so a keyed
  line inserted or removed in front no longer shifts them. The track metadata was never wrong. (#107, #139)
- **Video: the previous video's duration was adopted for the new track on a host switch**, so the seek bar jumped.
  Duration events are accepted only for the host's current source. (#140)
- **Storage & cache cards overlapped on narrow windows.** The per-location cards kept their intrinsic width and,
  once a description wrapped, painted under the next card: their accent-bar wrapper was a row, so the card never
  stretched and its wrapped height never reached the layout. It is a column now. (#132)
- **Collaborators showed raw user ids.** The face pile captured the playlist model at mount and never read the
  re-mapped model that carries the hydrated profiles, while the Added-by column beside it did. It now reads the
  page's live model, like the owner row. (#133)
- **Command-line probes were blind in Release builds.** `--spotify-collection`, `--spotify-login` and the other
  `--spotify-*` / `--backend-selftest` / `--qr-dump` / `--connect-live` arms logged only to the daily file, exited
  before the log queue drained, and — worst — a probe whose stored login Spotify rejected wiped the app's own signed-in
  credential. They now echo to the terminal, flush before exiting, print `added_at` per collection item, and never
  clear the credential; `.claude/skills/wavee/probes.md` says how to run them. (#131)
- **Syllable-synced (karaoke) lyrics played a whole track with no wipe and no held-note glow, then worked on the
  next play.** A lyric row freezes its line at mount, and the upgrade gate compared the per-line text alone — so
  when the aggregator answered with Spotify's line-synced transcription first and published the word-synced
  document a second later with byte-identical text (`text=1.00 lcs=69/69` in one capture), the rows were kept
  holding a line that had no syllables at all. The next play worked only because the disk cache then held the
  word-synced document. Keeping the rows now requires every field a row actually freezes to match: the text, the
  word timing, and both secondary layers. (#125)
- The profile chip and flyout header rendered the avatar's URL as text inside the circle instead of showing the
  picture — the photo was passed where the control expects initials, which outrank everything but a group icon.
  An account with no photo still falls through to its generated initials. (#111)
- A rename or a new profile picture made anywhere else — the web player, the phone, the account page — now
  reaches a running client instead of waiting for the next sign-in. Spotify pushes these over the dealer and
  nothing subscribed, so every one was logged unhandled. The apply is coalesced, because the service pushes per
  keystroke: the first push lands immediately and the rest collapse into one trailing apply, so the chip never
  spells out a half-typed name. It also updates playlist owners, collaborator piles and the added-by column. A
  push carrying no image updates the name and leaves the picture standing — several pushes during a rename have
  no image yet, and assigning them wholesale would blank the avatar for the length of the rename. (#126)
- Art slots that paint their neutral tile directly — sidebar rows and pins, every artwork grid cell, the mosaic
  cells — stayed flat grey no matter how correctly the cover plane graded them. The placeholder colour was
  evaluated once at mount and frozen; a landed grading now repaints exactly that tile, never a component
  re-render and never a global fan-out. (#127)
- Play and pause no longer tear down and rebuild the entire equalizer subtree. The element keyed itself on the
  animating flag, so a transition that should only start or stop an animation changed the key and made the
  reconciler rebuild everything under it. (#128)
- **Plugging headphones in or out while "Default" is the output device no longer silences playback until the next
  track.** When the new endpoint was not ready yet — or the old one was invalidated by the jack switch — the engine
  adopted a dead sink and then asked itself to rebuild every 80 ms, which kept postponing its own 250 ms debounce
  forever. A sink failure now starts a rebuild without postponing it, a device that is not ready is retried at
  250 ms / 1 s / 3 s while the previous one keeps playing, a failed device open is logged with the step and HRESULT,
  and a device-format change that cannot be reopened in place keeps the track audible or offers Retry instead of
  going quiet. (#112)
- **Resuming a track at its saved position no longer hangs on an endless buffering bar.** The launch restore (and a
  video-to-audio swap mid-track) seeks to the saved position on the same serialized queue that attaches the encrypted
  body a moment later; the new engine's seek waits for decoded audio at the target, the fast-start session held only
  the clear head, so the seek blocked the queue waiting for the very attach queued behind it. A seek that arrives
  before the body is attached is now parked and applied the instant the body lands, and the player shows the
  restored position instead of 0:00 while it waits.
- The editable playlist title no longer runs the engine's shrink-to-fit search against a width it is never drawn
  at. The hover pill's title declared no width of its own, so layout measured it at the row's leftover and again at
  its arranged width — two cache keys, up to two eight-probe searches per invalidation — and fitted it to a measure
  28 DIP narrower than the type plan solved for, so an owned playlist could snap one size smaller than the same title
  read-only. It now declares the exact width it gets: one key, one search, both arms agree. (#92)
- Decode-ahead runs on a dedicated above-normal-priority thread again. The engine's per-voice producer had moved to
  a normal-priority task, so on a busy machine (a compiler, an indexer) the decoder lost its scheduling edge and
  playback stalled to rebuffer; the `xrun` log line's `ageMs` field, which always printed 0, now reports the real age.
- A detail page's track list could re-render every mounted row for no reason: the row shape is a record struct
  holding an array, and a record struct compares an array by reference, so an otherwise identical shape compared
  unequal whenever the backing array instance changed. It is compared by value now. The array is usually
  reference-stable today, so this closes a latent bug rather than winning back a measurable cost — it matters
  when the cache misses, which is exactly when the list is already busy.

## [0.2.8] - 2026-09-04

### Fixed

- Album pages no longer sit on blank rows with a nonsense running time ("31 songs · 6 min") until something else
  happens to repair them. `getAlbum`'s named tracklist was being discarded by an adoption gate that compared row
  COUNTS only, so a resident list of gid-only AlbumV4 rows tied the named list that arrived and won — the album
  then sealed at its rung and every later open short-circuited before the repair or the thin-row tripwire could
  run. Equal length is now decided on quality: the resident list only wins a tie when it is no thinner than what
  landed. (#90)
- The detail hero no longer leaves a band of dead space under the action row. The identity column is pinned to the
  cover's edge and the slack is spread across its own gaps instead of pooling in one hole, so the actions and the
  blurb under them land on the cover's baseline while the cover's top stays on the title's. (#78)
- The hero title is sized from the space AND the title itself instead of a six-step ladder keyed on width alone: a
  short name grows to fill the height the cover sets, a long one takes a second line rather than ellipsizing, and
  the authored line height no longer fights the face's natural line box (which the engine was silently using
  anyway, discarding every paired value above 20). (#79)
- The narrow detail hero puts the cover beside the copy from 424 DIP instead of 540, so a ~470-DIP page stops
  wasting ~157 DIP to the right of a 280-DIP cover and stops pushing the first track ~280 DIP down the page. (#80)
- The artist hero is 452 DIP at Compact and 476 at Narrow, down from 644 and 628 — the name caps at two lines, the
  stats go back on one row, and the copy sits at the bottom of its band instead of floating centred in it, so Top
  tracks is no longer entirely below the fold. (#81)
- Clicking a Mixview neighbour re-centres the graph and moves the surrounding pane with it. The ring was rebuilt
  from data captured at mount — `Responsive.Of` freezes its build closure — so the click wrote a signal nothing
  read. (#83)
- The top bar's search box holds still when the tab title changes width. The merged row centres between its two
  clusters rather than in the window, so a 90-DIP tab swing moved the box by up to 45; the tab lane now reserves a
  quantised width, the pin button keeps its slot when it declines, and the profile name is capped. (#88)
- The What's New viewer dims the whole window again and shows its caption. The overlay root shrink-wrapped to the
  plate, so the veil covered only the plate's own box, and the caption's scroll viewport measured zero tall and
  was clipped away entirely. (#89)
- Navigation no longer fills in behind itself. Two deliberate engine render budgets — a cold list growing 4 rows a
  frame, and a returning page replaying its parked render debt 24 components a frame — were the reason a page kept
  assembling after it arrived. Both are off; a page realizes in the flush that opens it.
- The Library V3 destination rail shows which destination you are on (its accent underline had no width and never
  drew), starts on the same left edge as the rows beneath it, and its words are reachable at a narrow pane through
  hover chevrons with fades that only appear on a side that actually has more to show.
- Playlist save counts read as counts. "18713647 saves" is now compact, through the same formatter the Plays column
  uses, and the meta line wraps to a second line instead of ellipsising the duration away.
- The What's New viewer's page dots sit under the middle of the image instead of at its leading edge.
- The player bar's indeterminate seek sweep spans the bar. It was a hard 2400-DIP literal, so on a 3440-DIP
  ultrawide it stopped 1040 DIP short. (#94)
- Settings' Zoom row no longer shows a stale percentage. The chords, the Ctrl+wheel hook and the palette all change
  the live zoom without touching the settings store, and nothing subscribed to the engine's own change event — so
  zooming with the page open left the picker reading whatever it read at mount, with the app visibly at 200 % over a
  control still saying 100 %. (#93)
- Overlay veils no longer tint under the cursor and flash on press. A full-bleed dismiss surface carries an
  `OnClick`, so the recorder interpolated it toward an unset hover brush — the engine's own scrim pins both, and
  Wavee's did not. (#91)

### Changed

- **Wavee sizes itself to the display.** The zoom is no longer a monitor-blind number seeded at 100 %: on a large
  screen it derives its own default from the window's DIP extent, so a 3440-DIP ultrawide opens at 150 % instead of
  spending twice the design width on the same fixed constants. It takes the smaller of the two axis ratios, so it can
  never buy size by giving up structure, and it snaps to the 100/125/150/175/200 % plateaus where Windows' 4-epx rule
  lands on whole pixels. A manual pick or a Ctrl+± still wins and pins the mode to Manual, and an install that already
  had a zoom set keeps it. (#94)
- Album art decodes at the size it is painted. The decode budgets were raw DIP literals, so at 150 % zoom every cover
  was decoded at two-thirds of the resolution it was drawn at. (#94)
- Library V3 can reach Liked Songs, Albums, Artists, Podcasts and Local files. They were absent from the design
  entirely. They arrive as a row of words under Home — not five stacked rows and not icon-only tiles, both of
  which were tried and rejected: labels stay visible at every pane width, the active word carries the count and a
  2-DIP accent underline, and the rail scrolls with the last word peeking past a fade. The collapsed 56-DIP rail
  carries them too. Pinned rows now show a pin marker, the "+" accepts drops, and a refusal to reorder under a
  sorted lens offers to switch to Custom order. (#85)
- The sidebar resizes down to 180 DIP instead of stopping at 240: grid strips shed a column rather than shrink
  their cells, section titles ellipsize instead of pushing, and the splitter still resists and dims from 240 down
  before it snaps to the rail. (#84)
- "Your top artists" fills the width it is given — the avatar ramp is solved from the measured width instead of
  three hard-coded sizes — and the surface is tightened throughout. Artists are reachable from it at last, by
  context menu or double-click, from both the podium and the Mixview graph. (#82)
- The Concerts and Browse cards on Home have artwork: a procedurally drawn, endlessly drifting panel per card
  rather than an empty grey rectangle, on looping animation tracks at co-prime durations under the 30 Hz ambient
  cap, and reduced motion swaps the keyframes rather than branching. (#86)
- **The detail page's left rail can be one size for every page.** Settings › Appearance › Track page layout, on
  Automatic, gains "Keep left-rail same size": resize the rail once and every album, playlist, Liked Songs and
  podcast page uses it. With it off, each surface keeps its own remembered width as before, and a "Clear all
  remembered sizes" action forgets them.
- The artist pick loses its "Artist pick" heading and keeps its column beside Top tracks — the card already says
  what it is. (#87)

## [0.2.7] - 2026-09-03

### Changed

- **The Library V3 sidebar is rebuilt around one left edge.** Home is fixed chrome above "Your Library" instead of
  a "Shortcuts" section inside the filtered list, so filters and search never hide it and the rail keeps its tile.
  The search field is inline when the pane has room — transparent, borderless, beside the full "Recents" pill — and
  collapses to a magnifier on a narrow pane that morphs open in place, clears on one Escape, closes on a second or
  on an empty blur, and is never remembered across launches. Filter pills sit on a bordered control surface, keep
  their width when selected, use contrast-picked ink on the accent, and picking a kind slides in a round ✕ that
  clears everything; a qualifier fuses into the shared segmented pill with an opaque segment and an ✕. Every row of
  every design now shares one art column: glyph rows get a real art-wide column, the tree's reserved chevron cell is
  gone (the folder chevron moved to the trailing edge), a pinned folder sits flush with its siblings, the
  multi-select lane no longer pushes rootlist rows right, and the header glyph, magnifier and first chip line up with
  the rows' art. (#71)
- **The artist page's album drawer is compact, instant and unmistakable.** 32-DIP rows under a 40-DIP header (was 44
  under 56), two track columns on wide windows so a whole album fits without scrolling, a "Show all" row past 12 / 24
  tracks, a caret pointing at the cover you clicked and that cover in the drawer's header, and the clicked row always
  scrolled to the same spot under the tabs with one 200 ms open — no more skeleton flash for an album you already
  opened, no more previous album's tracks under the new cover, no more drawer hopping between rows while the page
  scrolls after it, no more section-wide reflow on every click. (#77)

### Fixed

- The Library V3 search box no longer cross-fades between two controls, swallows Escape, stays open forever or
  reopens after a relaunch: it is one control that morphs in place, Escape clears then closes, an empty blur closes,
  the ✕ clears, and typing is debounced so a keystroke no longer rebuilds the whole library projection. (#69)
- Library V3 filter pills: the fused "Playlists │ By you" segment is legible again (an opaque segment instead of a
  translucent card on the accent), selected ink follows the live accent's contrast, the label no longer shifts when a
  pill is selected, resting pills have a visible border, the trailing glyph is an ✕ because tapping clears, and a
  leading ✕ clears every filter at once. (#70)
- The sidebar's "Recents" sort follows what you played, not what you clicked: opening a playlist no longer moves it
  to the top, playing one (here or on another device) does, and never-played items keep their added-date order
  below. (#72)
- Sidebar rows share one left edge in every design: glyph rows, pinned covers, playlist covers, folders and the V3
  chrome all start on the same art column, and a rootlist with a folder no longer indents the whole list. (#73)
- **Switching the output device (or its sample rate) mid-track no longer breaks the next track.** The gapless hand-off
  used to be scheduled from the old device's clock, so the next song started up to minutes late while the bar counted
  past the end, the time readout flicked between two values, and the pre-decoded next song played slow and flat at the
  old rate. The join now follows the live session clock, a pre-decoded song is re-prepared for the new rate, and the
  readout is clamped on every path. (#65)
- Row size now scales the cover art with the row: Cozy rows get 40-DIP art and Comfortable rows 48-DIP, instead of a
  32-DIP square floating in a 64-DIP row; the Settings › Appearance density preview follows. Dragging the Row size
  slider no longer bounces between levels (the toolbar button relabelled itself mid-drag and dragged its flyout
  sideways under the pointer), and the thumb tip says Compact / Default / Cozy / Comfortable instead of 0–3. (#66)
- The setup sign-in page no longer cuts off its last line: the page body now really scrolls (and shows its rail) when
  it overflows, the QR code respects its 80-DIP box instead of growing to 111, and the scan card's text fits one
  line. (#67)
- "Report a problem…" could open with Question selected; the requested kind now travels with the request and is part
  of the form's identity, and every open is logged. (#68)
- Selecting an artist (or album/podcast) in Your Library no longer throws the list back to the top and then scrolls
  it back: the navigator keeps its scroll position across every refresh, and a refresh that changes nothing no longer
  rebuilds the list at all. (#74)
- "Recents" in Your Library › Artists / Albums / Podcasts — and in an artist's discography column — now means
  recently *played*: what you listened to most recently comes first (including plays from other devices, via your
  listening history), everything you have not played keeps its old order below. "Recently added" now really is
  newest-added first (it listed the oldest first), and the direction chevron works for every sort. (#75)
- **The album page's "About this release" tiles no longer re-arrange themselves as details arrive.** The block is a
  fixed two-column grid from its first paint — Songs · Length over a full-width release date — the date refines in
  place from year to full date, the label joins the notes below instead of becoming a fourth tile, nothing slides or
  overlaps, and a long date or label can no longer run past its tile (it wraps or ellipsizes inside it). The same
  stat tile now serves the module page, the pre-release countdown and the track facts strip. (#76)

## [0.2.6] - 2026-09-02

### Added

- **Report a problem from inside Wavee.** Settings › About has "Report a problem…" and "Suggest a feature…", the
  About tab lists recent crash reports with a Report button, and after a crash the next launch offers to file
  it. Wavee opens the matching GitHub form with the version, install source, architecture and Windows build filled
  in, and copies a redacted report (personal paths, account details, secrets and addresses removed; track names
  kept) to the clipboard and to a `wavee-report-<date>.txt` file beside the logs for you to paste. The "closed
  unexpectedly" prompt is offered once per run that left no report or dump behind — a process stopped from the IDE
  or Task Manager on every run no longer re-asks after every "Not now" — and "Don't ask again after a crash" now
  silences that evidence-free prompt entirely (a real crash report or dump still surfaces as a quiet toast).
- **A real Logs tab.** Settings › Logs is a full-height log viewer: a command bar (refresh, copy, export, open the
  log folder, clear; newest-first, group repeats, and a Verbose switch that captures Debug/Trace for the running
  session), a search box with level and category filters, rows that expand on a single click to show their fields
  and exception, and a session picker that actually lists your previous runs. (#55)

### Changed

- **Setup is three screens** — welcome & terms, sign in, local playback — instead of seven. The appearance,
  sidebar, sound and notification tour pages are gone; those choices live in Settings with the same defaults the
  wizard used to pick, and "Run setup again" is gone with them. Signing in continues straight to the local playback
  step without an "Is this you?" stop. (#53)
- **Settings is regrouped** into General · Appearance · Playback · Notifications · Storage · Logs · About, and every
  row now carries its own icon instead of repeating its section's. "Disable marquee text" / "Disable color washes"
  are now the on-switches "Marquee text" / "Color washes". (#54)
- **The title bar's "…" menu is gone.** Pin to sidebar, Settings, notifications and Friends are direct buttons in
  the top-right cluster (the notification badge moved from your avatar to a bell), all on the same geometry as the
  theme toggle. (#58)
- **Setup heroes are real animations.** The welcome, sign-in and local-playback pages play the Lottie scenes Rise
  Media Player's setup uses, recoloured to your accent and played the same way (first half once, then hold). (#53)
- **Setup looks like a WinUI dialog.** A 762×490 plate, the Lottie beside a title and plain text with settings
  cards, a progress bar and an Accept/Continue footer — no more hero cards, chips or captions. (#53)
- **Setup opens straight away.** The "Welcome to Wavee · Start setup" splash before the dialog is gone; a first run
  shows the terms page immediately. The sign-in primary is the standard accent button (the Spotify-green one was too
  harsh in dark mode), the local-playback step says "Checking…" on its button while the long status lives on the
  page, and the sign-in page fits the dialog: a smaller QR, one-line card text, and "Wavee needs Spotify Premium ·
  Sign up" on one row. Any setup page that still overflows shows the scrollbar rail. (#53)

### Removed

- The palette picker (Settings and the profile menu), the Mica / Mica Alt choice, "Limit page color to the hero"
  and "Track page layout": Wavee always uses the neutral palette, Mica, the automatic page layout and full-page
  tone. (#54)
- The `WAVEE_LOG_LEVEL` / `WAVEE_LOG_FILE_LEVEL` / `WAVEE_LOG_RING` environment overrides — use Settings › Logs. (#55)

### Fixed

- Setup showed the raw Spotify account id instead of your display name on the account card and the final page. (#51)
- The "Local playback needs a one-time setup" toast and banner no longer pop up on top of the setup wizard, whose
  own local-playback step is that prompt. (#52)
- Report a problem: scrolling the form no longer paints a dark band over the fields under the title. (#56)
- **Dialog text that vanished after scrolling.** In "Report a problem" (and any dialog with a long body), scrolling
  the body down could blank the last checkbox's label and the "Report on GitHub" / "Not now" labels while their
  buttons stayed: the renderer's per-frame text budget filled up on the report preview and silently dropped every
  glyph after it. The budget now grows to what the frame needs and the frame repaints whole. (#56)
- **Text from the previous screen showing through the setup dialog.** Page text underneath an opaque dialog could
  be painted over it after a partial repaint; the renderer now keeps paint order whenever a fill covers earlier
  text. (#53)
- Search: clicking an artist link on the top-result card (or in any result row's subtitle) navigated *and* played the
  song; a link click is now only the link. The top-result card also gained the right-click menu, a "…" button and
  drag-to-playlist that every other result already had. (#57)
- The pop-out video window now fits the video to the window and keeps the transport bar visible at any size,
  instead of pushing it below the fold until the window was stretched. (#59)
- Audio quality now applies to every track, not only ones Wavee had never seen before: the chosen bitrate was
  cached per track for the whole session. The bitrate Wavee picked is now in the log at Info level. (#60)
- Equalizer changes (on/off, preset, dragging a band) apply immediately to the playing track instead of on the next
  track, and the equalizer now also applies to local files, radio and module playback. (#60)
- The title bar said "Sign in" while you were already signed in (the shell mounts before the silent resume
  finishes), and pressing it signed you in as the demo account on top of the real resume. The chip now follows the
  shell's real auth state — Connecting… / Reconnect / Sign in — and Sign in runs the real resume. (#61)
- A track restored paused at launch showed the buffering bar sweeping forever, and its elapsed/remaining readout
  could show a position past the track's own length (e.g. "35:32 / −0:00" on a 2:54 song) — the position clock now
  clamps to `[0, duration]` on every read, paused or playing, instead of only while playing. (#62)
- The profile menu showed your Spotify account id instead of your name when the profile arrived before go-live. (#63)
- Crash reports are written again. The report writer could not read the live log (a sharing violation, swallowed
  silently), so the report was lost and the next launch only knew about the Windows dump; the second handler no longer
  overwrites the first, a failed write is logged, and a crash whose report failed still prompts on the next launch. The
  crash prompt itself now says "Reading the last crash report…" while it reads, stacks its title over its message,
  and shows a taller preview; the redactor no longer rewrites "Wavee" or a GitHub handle inside URLs when they merely
  contain a device or display name. (#64)
- Home could show only the notification feed, a failed Charts card and Concerts/Browse — no shelves, no "nothing
  here yet" either — for a moment right after launch, and the same empty read could also flash a stray "Nothing
  here yet" card over a perfectly normal account. Home now waits for a real feed (or a confirmed-empty one, once
  the live session has actually had its say) before it paints anything — and could stay waiting forever on some
  launches, because the wait only re-checked on a feed-cache bump and the session going live published none of its
  own; Home now also re-reads the instant sign-in actually completes, and force-releases whatever feed it has after
  8 s no matter what, so the skeleton can never hang indefinitely. (#53)
- **Home opened in three jolts**: the cached "Jump back in" grid and library sections appeared while Wavee was still
  connecting, a lone "No charts right now" row painted under them, the new-releases timeline popped in once the session
  went live, and a second later the live feed replaced everything — chips and the hero appeared, the grid dropped
  350 px and every row remounted. Home now keeps its loading shimmer until the session has had its say (live, or
  confirmed offline) and the Charts deck and notification feeds have landed too (capped at 1.5 s), then reveals the
  settled page once; later refreshes swap in place and never re-run the reveal or re-skeletonize a row. Offline, the
  cached shelves still reveal once from cache; the Charts deck no longer shows a failed card offline. (#53)

## [0.2.5] - 2026-09-01

### Fixed

- **Audio could glitch or stutter under disk or CPU load.** Writing a streamed chunk to the local cache used to
  hash it, check free disk space and fsync — all synchronously on the audio decode thread, for every 64 KB chunk.
  That work now runs on a background thread, and a CDN cache miss during playback no longer blocks the decode
  thread on a network fetch either.
- **Read-ahead buffering is now adaptive** instead of a fixed 256 KB window — it grows toward several minutes of
  audio on a fast connection (fewer chances to run dry) and shrinks on a metered one (less data used), based on
  measured throughput and the track's bitrate.
- Audio underruns are now logged individually, with timing and cause, instead of only as a running count.
- **Sign-in no longer blocks the app on every launch.** Wavee now shows your library immediately from the last
  session and reconnects to Spotify quietly behind it; if your credentials were revoked, it still falls back to
  the sign-in screen.
- **Microsoft Store builds** — "Check for updates" was a silent no-op; it now opens the Store listing. The
  after-update "What's new" plate also now appears correctly on Store installs, not only sideloaded ones.

## [0.2.4] - 2026-09-01

### Added

- **Wavee is on the Microsoft Store** — the What's-new page and the after-update dialog now announce the Store
  listing to sideloaded installs, with a button that opens it. Store-installed copies (which already get updates
  through the Store) don't see the announcement.

### Fixed

- **Music videos: smooth switching, no more freezes.** Turning video on, or skipping tracks while video was
  playing, could freeze the whole app for seconds — and every track change tore the video player down and rebuilt
  it from scratch. Video now switches in place: the previous frame holds until the next video's first frame
  arrives, the next track's video is looked up ahead of time during playback, and play/pause/seek stay responsive
  through the whole switch. Also fixed along the way: the docked video card letterboxed wider-than-16:9 videos
  (it now fits the video's real shape), the video controls could lay out wider than their card and stick that way,
  and two loading spinners could stack on top of each other while a video started.
- The What's-new highlight cards could cut their text off mid-line — cards in a row were sized against a wider
  text wrap than they actually got. Rows of equal-width cards now measure at their real share of the width, so the
  cards fit their text.

## [0.2.3] - 2026-08-31

### Fixed

- Fixed rare text rendering glitches (a letter occasionally drawing incorrectly) that could persist on some screens.
- A background page could still scroll while a dialog was open on top of it.

## [0.2.2] - 2026-08-31

### Added

- **Settings > About** — the graphics adapter in use is now shown, with a picker to select a different GPU (applies
  live). Useful on hybrid-GPU laptops/desktops.
- **App zoom** — Ctrl+Plus/Minus/0 (top row and numpad), Ctrl+mouse-wheel, and three new command-palette entries
  (Zoom in/out/reset) scale the whole app UI.

### Fixed

- **Crash navigating to an artist page.** A placeholder layout shape built while an artist's real data is still
  loading could overflow an internal index and crash the app.
- **Stability and smoothness on integrated/weak GPUs** (e.g. hybrid laptops) — the app could intermittently freeze
  (visuals stuck, audio still playing) during heavy navigation or long sessions on some integrated GPUs. Frame
  pacing, texture upload, and memory-budget handling were hardened so a GPU hiccup now recovers automatically in
  under a second instead of freezing the window; large album art / cover images that could get stuck as blank
  placeholders on affected hardware now load correctly.
- **Correct GPU selection** — on machines with more than one GPU (e.g. a laptop with both an integrated and a
  dedicated graphics card), Wavee now reliably picks the faster one instead of sometimes landing on the weaker
  integrated GPU.
- Playlist/album pages now show a clear, in-place notice when Spotify reports content as deleted, revoked, or still
  loading (minified), instead of silently failing to update.

## [0.2.1] - 2026-08-30

### Fixed

- **Tabs** — clicking a tab in the tab strip now shows that tab's page. Activating a tab is a restore, not a new
  navigation: it no longer pushes onto Back history or rewrites the destination's breadcrumb origin, and closing a
  background tab no longer navigates.
- **Breadcrumbs** — a section opened from Home (Weekly Song Charts, Concerts, ...) now reads
  `Home › Browse › ...` instead of claiming you came from Browse.
- **Browse, Concerts, artist schedules** — page content no longer scrolls up through the breadcrumb band; the
  Concerts filter card docks below the crumb instead of over it.
- **Search box** — typing a letter no longer flashes "No results found" before the suggestions arrive. Suggestions
  survive a re-mount of the search field, a superseded request can no longer leave the box stuck loading, and a
  transport failure now says "Couldn't load suggestions" with a retry instead of pretending there were no results.
- **Queue** — every upcoming row (Next in queue, Next up, Autoplay) can be drag-reordered within its own section; a
  queue row dragged around the queue can no longer land as "Added to <playlist>".
- **Recents** — expanding a row reveals every track played from that context (the full list, numbered 1..n, with the
  time it was played) with a smooth reveal instead of a stalled sliver that snaps open.
- **Liked Songs** — the left rail is resizable and remembers its width (podcast shows too).
- **Home cards** — the hover play button on the Recents rail was wired to nothing; it now plays. A card's play button
  no longer pauses/resumes an unrelated context just because the playing track shares an artist, and it stays under
  the pointer while you press it.
- **Liked Songs sync** — the local collection could silently lose its newest likes after a truncated snapshot and
  then never recover. Snapshots are now verified before anything is swept or the sync token advances, the app
  reconciles the collection against the server at start, on reconnect and periodically, fresh likes are shielded from
  a sweep, and the header, sidebar and stats all report the same membership count. Existing installs repair
  themselves on first launch.
- **Settings › Playback** — the "On metered connections" card shows whether Windows currently reports a metered
  network, updating the moment the network cost changes.
- **Crash on the Liked Songs page** — opening Liked Songs before its tag data had hydrated (every track untagged)
  crashed the app in the blend card; the empty "Other" tail is now a real empty list.
- **Crash reports** now carry the build commit, module base and frame offsets, and every release keeps its symbol
  map, so a NativeAOT crash can be resolved to a method.
- **Playlist owner names/avatars** — a user-profile payload that is not plain JSON is decoded instead of being
  memoised as "no profile" for the session.
- **Icons** — the icon font ships inside the app, so glyphs no longer depend on the Windows version (the "Tune"
  and "What's new" icons rendered as boxes on Windows 10).
- **Opening a playlist** — a cold open no longer flashes "You no longer have access to this playlist", "0 songs" or
  "Nothing here yet" while the header and tracks are still loading; it shows the skeleton until they land.
- **Home facets** — the Music / Podcasts / Audiobooks chips now swap the whole feed: a facet is its own document
  (server sections in server order, its own scroll position), the feed carries the facet it was read for so a stale
  poll can never land under a newer chip, and shelves re-describe on every feed change (a facet swap, the periodic
  refresh, a daylist rollover) instead of keeping the first feed they mounted with. The Home pill's trailing mark is
  an X that clears the sub-facet, not a chevron that promised a menu.
- **Hero layout** — the cover art no longer renders detached at the bottom-left of the page, and the facts bento (this
  week's likes, tempo, top artists) moved from the hero column to the page footer so the first track is above the
  fold; the two-column layout keeps it in the rail.
- **Concert filter pills** — the pill's trailing glyph reflects what a tap does (reopen the chooser vs clear).
- **Lyrics** — credit and metadata rows that some providers ship inside the lyric body (lyricist / composer /
  arranger headers, boilerplate, stray tags) no longer reach the screen or the ranking. The cleaner first honours what
  the provider marks structurally, then trims leading/trailing lines that align to nothing in the reference document
  (language-agnostic), and only then falls back to a "key: value" grammar — never a bare word list.

## [0.2.0] - 2026-08-30

### Added

- **Developer mode** — an explicit Settings toggle that gates the diagnostic surfaces. Off by default, so a normal
  install no longer exposes developer-only tooling.
- Updates: **What's new** — a page that shows the release highlights, the full changelog, and the current GitHub
  state of every issue a release references. The first launch after an update opens a short summary of what changed;
  a checkbox turns that off for good.
- Updates: **Release channel and update timing** — Settings › About names the channel this build follows. Updates
  apply on the next launch; optionally Wavee installs a waiting update as it closes (“Install a waiting update when
  I quit Wavee”, off by default) so the new version is simply there next time. Metered connections are left alone
  unless you opt in.
- **In-app update check** — Settings › About checks for a newer published release and reports what it finds, alongside
  the installed version.
- **Privacy policy and third-party notices** — reachable from Settings › About. `THIRD-PARTY-NOTICES.txt` is generated
  at packaging time and ships both inside the package and as a release asset.
- **Start on login** — an opt-in setting to launch Wavee when Windows starts.
- **`wavee://` protocol and toast activation declared in the MSIX manifest** — deep links and notification clicks now
  activate the packaged app through its registered identity/AUMID instead of the unpackaged HKCU fallback.
- **Crash notice on next launch** — if the previous run died, the next launch says so and points at the crash report
  and log, rather than failing silently.

### Changed

- Updates: **Updates download in the background and apply on the next launch.** “Update now” downloads, stages and
  restarts with real progress; the app no longer hands you to App Installer and hopes.
- **Dealer archive is off by default.** The raw dealer-message archive is a debugging aid; it now writes nothing unless
  it is turned on.
- **Lossless removed from the audio-quality picker** until it actually ships. Offering an option that silently did not
  apply was worse than not offering it.
- **API console, lyrics inspector, and test notifications moved behind developer mode.** They remain fully available —
  just not on the default Settings surface.
- **Image cache moved under `%LOCALAPPDATA%\Wavee\cache`**, joining the rest of the app's per-user state in one place
  that a factory reset can clear.

### Fixed

- Updates: **no more blank "App Installer" window at every launch.** The feed's on-launch check now runs silently in
  the background; a new version is staged while you keep using Wavee and applied the next time it starts.
- App icon: **no more white corners on the taskbar.** The icon's rounded corners are now genuinely transparent
  instead of white pixels left over from the artwork's export.
- Updates: **The "What's new" plate no longer opens on top of the setup wizard.** After a sign-in or a setup rerun it
  waits until setup is done, then appears in the same session.
- Setup: **The Terms step's full agreement opens in place and stays in its column.** The summary card grows into the
  scrollable agreement with a proper Close button (and Escape), instead of a separate panel that could paint over the
  page's own heading at some window widths.
- Updates: **A background update check that cannot reach the feed no longer interrupts you.** It is still shown in
  Settings › About (with Retry); only a check you started yourself, or a failed install, raises a toast.
- Updates: **Installing an update on quit no longer trips Windows' hang detector.** Wavee kept answering Windows while
  the update installed, instead of going quiet and being closed as an unresponsive app on the way out.
- Updates: **“Check for updates” could never find a release.** The check pointed at the repository's global latest
  release — the FluentGpu gallery's — so a published Wavee build was invisible to it. It now reads Wavee's own feed.
- **Fabricated listening history on fresh installs.** A brand-new profile showed recently-played entries that had never
  been played; a fresh install now starts empty.
- **The first-run wizard could be dismissed with `Esc`,** dropping the user into an unconfigured app.
- **"Cancel" while signing in quit the app** instead of returning to the previous step.
- **Setup › Local playback showed a stray chip row** with nothing behind it.
- **Hard-coded Premium pre-launch gate.** The account-tier check no longer depends on a compiled-in assumption about
  the signed-in account.

### Removed

- **Environment-variable switches.** `WAVEE_SETUP_START_PAGE`, `WAVEE_FPS`, and `WAVEE_DEALER_ARCHIVE` are gone, as are
  the `--free` flag and `WAVEE_FORCE_FREE`. Behaviour is configured in Settings (or reported by the diagnostics pages),
  never by an env var a shipped build would have to honour.
- Updates: **The `ms-appinstaller:` hand-off.** Windows disables that protocol by default on consumer installs, so the
  button opened nothing and then reported success. Wavee downloads and stages the update itself.

### Known limitations

- No dedicated **episode** or **profile** pages.
- **`nl` and `ko-KR`** localizations are partial and therefore hidden from the language picker.
- No **system tray** integration.
- No **podcast playback-speed** control.
- **FLAC seek** is not implemented.
- The **UI Automation tree** is incomplete — screen-reader coverage is partial.

[0.2.0]: https://github.com/christosk92/WaveeMusic/releases/tag/wavee-v0.2.0
