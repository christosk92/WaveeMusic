# The `--inspect` lint: rules, findings, baselines and saved snapshots

`lint` is the design-QA verb of the agent server (`docs/guide/agent-inspect.md` covers the server, its protocol and every
other verb). It reads the mounted scene, judges **what a person can see**, and returns findings an agent can act on: each
with a rule id, an outcome, a level, a fingerprint, its members collapsed into one group, and a one-line fix.

Code: `src/apps/Wavee/Screens/Diagnostics.Inspect.Lint*.cs` (the pure rules: `.Lint.cs` the gate rules, `.Lint.Layout.cs`,
`.Lint.Content.cs` and `.Lint.Ink.cs` the todo rules; `.Lint.Scene.cs` the capture and the reply, `.Lint.Store.cs` saved
snapshots and baselines), `Diagnostics.Inspect.Picture.cs` (the picture rules) and `Diagnostics.Inspect.Visible.cs` (visible
rects). Theme intents:
`src/apps/Wavee/Theming/Composition/ThemeLintGuide.cs`; the Zune and WinUI guides in their themes' `Structure/Rules`.

## Running it

Put the commands in a file (a JSON line needs no shell quoting) and run `tools/inspect.py` on a copy of your build:

```text
mount w=400 h=860 theme=zune route=home
frames 90
{"cmd":"lint","args":{"min":"warn"}}
```

`python -I tools/inspect.py --exe <your run copy>/Wavee.exe --findings -f home.txt` prints a head line and one line per
finding (`[warn ] align.baseline (review, todo): ...`: a finding that is not a fail of a gate rule says what it is). The head
line names the route and gives the gate's own counts, then counts exactly the lines it prints: `lint zune Compact 400x860
[home]: gate 0 error, 0 warn, 0 info; 5 lines below: 5 warn todo; 443 nodes`. Add `--gate error` for an exit code: 1 when the
reply's `fails` (every fail of the rules that ran, listed or not: `min`, `outcomes` and `limit` choose only what is listed)
holds a gate rule's fail at or above the severity (reviews, suppressed findings and report lines never count; `--gate-todo`
counts the todo rules' fails too), or a crossing or trace in the same run moved a part at once or rebuilt one
(agent-inspect.md); 2 on any `ok:false` and when no lint ran at all. It warns (`gate WARNING`) when a lint was narrowed
(`rules`, `root`, `outcomes`, `limit`: the reply's `narrowed`) or counted fails it did not list. The raw reply (without
`--findings`) carries everything below. Lint reads the scene as it is: settle first (after a `scroll`, `frames 60`);
`animating.scrolling` above 0 in the head says a scroller was still moving in the frame it read. With `contrast` or a picture
rule on (the default) it presents one frame and reads it back.

**What "lint min=error clean" means.** `summary.error` is 0, and `fails.gate.error` with it. `summary` counts the **fail**
findings (and the report lines) of the **gate** rules at or above `min`, listed or not: `outcomes=` and `limit=` choose what is
listed, never what is counted; `fails` counts every fail whatever `min` says. A report-only (`todo`) rule or a finding under review never breaks it. Read the rest anyway: `outcomes.review`
names what the lint could not decide, and the `todo` rules report the spacing and alignment class.

## Args

| Arg | Default | Meaning |
|---|---|---|
| `rules` | all | Comma list or JSON array of strings. Takes ids (`text.trim`), today's names (`trim`; `clip` = text.clip + overlap.sibling + overlap.text, `type` = type.floor + type.scale), families (`align`, `align.*`) and `all`. Any case. An unknown word, a non-string entry or an empty list fails and lists the names. |
| `scope` | `screen` | `screen`: what is on screen (below). `content`: what scrolling reaches (below a scroller nothing cuts along its axis; the window still cuts across it, so a panel parked past the edge stays out). `all`: everything captured (the lint before scopes). |
| `root`, `nth` | tree + overlays | Lint only the subtree of the node keyed exactly so (`nth` picks among copies). The subtree starts from the cut its live ancestors put on it, so it is judged as the page shows it. Not with `replay`. |
| `min` | `info` | `info`, `warn` (`warning`), `error`: findings below it are neither listed nor counted in `summary` (`fails` still counts them). |
| `outcomes` | `fail,review,report` | Which outcomes are LISTED: any of `fail`, `review`, `suppressed`, `report`, or `all`. Every outcome is counted either way. An empty list fails. |
| `limit` | 100 | Findings listed per reported rule name (`clip` holds two ids; the cap applies once); a name cut is in `truncated`. A whole number, clamped to 1..10000 as it always was (`limit=0` lists one); `1.5` or `abc` fails. |
| `baseline` | none | A JSON-lines file of accepted findings (below). A path string; a missing file or an entry without `fp` or `reason` fails the command. |
| `save` | none | Write the snapshot the rules saw to this file (JSON; directories created). The reply says where: `saved`. A path string (`save=true` fails). |
| `replay` | none | Lint a saved snapshot instead of the mount. A path string. Nothing is read from the page; `root`/`nth` fail with it. |
| `typeFloor` | 11 | `type.floor`: text under this size (DIP) is an error. A number above 0. |
| `targetFloor`, `targetFloorCompact` | 32, 40 | `target.size`: the floors above Compact and at Compact. Numbers above 0. |
| `gapMin` | 2 | `space.stack`: stacked text blocks closer than this TOUCH (a report); an overlap is a warning. 0 or more. |
| `allowTrim` | none | Key prefixes whose text may ellipsise: a per-call `TrimOk` intent (a near-miss and a hard clip are still reported). An empty list means none. |
| `allowDuplicate` | none | Labels (or glyph icon names, `Shuffle`) `duplicate.action` and `text.duplicate` let repeat. An empty list means none. |
| `ignoreUnder` | `shell.titlebar,shell.playerbar` | Key prefixes `duplicate.action` and `text.duplicate` skip. Passing it replaces the default; `ignoreUnder=[]` (or `ignoreUnder=`) clears it. |
| `moving` | `review` | `review`: a node in an animating subtree is a review ("lint again once it settles"). `judge`: this frame is the verdict, nothing counts as mid-flight: looping text (the stage's captions, lyrics) that never settles gets a contrast verdict (Zune visualizer 1440: the captions' `contrast.text (review)` becomes a pass). |
| `frame` | none | With `replay`: a PNG `render` of the same frame, decoded (WIC) as the pixels contrast and the picture rules read; its scale is its width over the snapshot's. Judges an older exe's capture with today's rules. |

A number that is not a finite number in range, an empty `rules` or `outcomes`, and a path that is not a non-empty string fail
the command and name the arg; nothing falls back silently. Every arg above is declared in the server's verb table
(`Diagnostics.Inspect.Protocol.cs`, the marked lint-arg list, plus `root`, `nth`, `save` and `replay` on `lint` itself), so
`help verb=lint` and `help schema=json` list them and any other name (or a miscased one: `Scope=content`) is refused before
the lint runs (`lint rule=clip`: "unknown arg 'rule' for lint (did you mean 'rules'?)"). The table also hands every list arg
to the lint as a JSON array of strings (`[2024,Play]` keeps 2024 as text) and checks `rules` and `outcomes` words against
their choices. `crossing` takes the same options for the lint it runs after its settle, except `root`, `nth`, `save` and
`replay`: the table does not declare them there, so they are refused as unknown args.

## The reply

Head (every old key stays): `theme`, `tier`, `size{w,h}`, `route` (the page the lint SAW, read from its keep-alive slot key:
mid-navigation that is still the old page), `navigating` (only when the shell already names another route: the page it is
going to), `trimSource` (`dwrite`, or `headless-model` under `--text headless`), `devices`, `replay` (the file, on a replay),
`saved` (on `save`), `guide` (`{id, edges, matched, policies}`; `false` when the theme registers no guide, as Classic:
`matched` counts the edges an in-scope node matched), `scope`, `modal` (`{scrim, covered}`, only when a dialog's scrim covers
the page), `occluded` (only when above 0: nodes an opaque fill painted after them hides, a menu's plate or a pinned header),
`animating` (`{nodes, subtree, scrolling}`: nodes with live animation tracks, the nodes in those subtrees, and scrollers still
moving in the frame read), `textRules` (only under the headless text model: the text rules only review), then:

| Key | Meaning |
|---|---|
| `summary{error,warn,info,nodes,edges,inScope}` | Fail findings and report lines of the gate rules at or above `min`, by severity, listed or not; `nodes` captured, `inScope` judged. |
| `outcomes{fail,review,suppressed,report}` | Every finding at or above `min`, listed or not. |
| `levels{gate,todo}` | Fail findings at or above `min`, per level (report lines are not verdicts and are not counted here). |
| `fails{gate,todo}{error,warn,info}` | Every fail finding of the rules that ran, by level and severity, whatever `min`, `outcomes` and `limit` list: what `inspect.py --gate` counts. |
| `narrowed[]` | What narrowed the lint: `rules=...` and `root=...` (what it judged), `outcomes=...` and `limit=N (cut: ...)` (what it listed). Empty when nothing did; `--gate` warns on each. |
| `suppressed{intent,baseline}` | What suppressed them: a guide intent (or an implicit one, a designed ellipsis), or the baseline. |
| `baseline{file,entries,considered,matched,duplicates?}` | With `baseline=`: entries read; `considered`: entries whose rule ran (only those can match); `matched`; `duplicates`: entries whose `fp` an earlier entry already holds. `matched` under `considered` means an accepted finding no longer occurs (fixed, or off screen at this size). |
| `rules{<name>{checked,error,warn,info,review,suppressed,report?,level,ids}}` | Per rule, by the name a finding reports: `checked` is how many things it looked at (0 = nothing to judge, not "clean"); the severity counts are fail findings and report lines. |
| `truncated[]` | Rule names cut at `limit`, once each. |
| `findings[]` | Per rule name: errors first, then warnings; fails before reviews before suppressions. |

### A finding

```json
{"rule":"align.inset","id":"align.inset","severity":"warn","outcome":"fail","level":"todo",
 "message":"zune-history:* (3 sections) leads at x=24; its region's column line is x=16 (the guide's page.title; 21 leads on it: shim:*, zune-home-pin:pl:*, zune-home-quick:history, zune-home-daylist): +8",
 "keys":["zune-history:spotify:album:41b0hsQwhVkMc3NQcvB0NF/0/0/1/0/0/0/0/0","..."],
 "measured":{"x":24,"d":8},"expected":{"x":16,"support":21},
 "fp":"align.inset|zune|home|zune-history:*|lead:+8","group":{"count":3,"pattern":"zune-history:*"},
 "rects":[[24,374.58,44,44],"..."],
 "fix":"move the section's extra lead into its plate (padding on the hover plate only) so its ink sits on the column; leave the column alone"}
```

| Field | Meaning |
|---|---|
| `rule` | Today's name for the nine gate rules (`trim`, `clip`, ...), the id for a new rule. Kept so old readers keep working. |
| `id` | The rule id, `family.name`. |
| `severity` | `error`, `warn`, `info`. |
| `outcome` | `fail`: the rule's verdict. `review`: it cannot decide; look at the render (`reason` says why). `suppressed`: an intent or a baseline entry matched (`reason`, `suppressedBy`: `intent` or `baseline`); listed only with `outcomes=all` (or `suppressed`). `report`: an info line that states what is there (the type styles in use, the gaps of a stack, the designed ellipses), not a verdict. |
| `level` | `gate` (today's nine rules) or `todo` (report-only until the rule earns `gate` on the replay set). |
| `message` | One line with the numbers. When findings of one rule share a fingerprint they are ONE finding: the first one's message ends "(and N more like it)" and `group.count` counts them all. |
| `keys` | Up to six member refs: a key, else the dump path of a keyless node (`<nearest key>/0/2`). |
| `rects` | The members' VISIBLE rects `[x, y, w, h]` (window DIP), in the order of `keys`: where to look, and what to box on a render. A member with nothing on screen (`scope=content`, `all`) gives its whole rect. |
| `measured`, `expected` | Named numbers where they mean something. |
| `fp` | The fingerprint `id|theme|route|pattern|cause`: no sizes and no positions. The route part is `shell` when every member sits outside every page slot (title bar, band, play bar, nav pane, an overlay: the same flaw on every route), and `*` for `target.size` (a small target is its family's on every page that shows it: the list header's sort column, the heart column). The pattern is the members' own nearest keyed node's (`zune-chart:*` for the chart caption), never a family counted over what is in scope, so one flaw keeps ONE fingerprint at `scope=screen`, `scope=content`, under `root=`, at every scroll position and in a replay, and one baseline line covers it at every window size where its cause is the same. A cause that names a size class (`narrow`/`low` of a target, the type size of `type.floor`) can differ between sizes. Two fingerprints are broad on purpose: `type.floor` is `type|size:N` (every run of that size on the route: the fix is one type role), and `contrast.text` is ink and plate (every run of that ink on that ground: the fix is one colour role). A verdict can still change with the frame (a run on art reads busy at one scroll position and measurable at another): that is another cause, not an unstable fingerprint. |
| `group` | `count`: how many members the finding collapses (rows, runs, cells); `pattern`: the family (`zune-history:*`, `c.title`, an ink colour). |
| `fix` | One line. It never says to shrink Zune display type, to add, remove or retime motion, or to remove or disable a feature. On Classic it is always "report; do not fix unless asked (Classic)". |
| `reason`, `suppressedBy` | Why it is under review or suppressed. |

### Key families

Many rules group by a node's **family**, read from its key (`InspectLint.FamilyOfKey`): the key up to a `#`, `|` or control
character, split at `:`. The first segment heads the family; it stops before the first segment that is an id or a name (a
digit, a capital, a space, longer than 24 characters) or `spotify` (an entity id follows), and, in a key of three or more
segments, before its last segment (the slot). So `zune-history:spotify:track:x` is `zune-history`, `zs:link:privacy` is
`zs:link`, `settings:section:Links` is `settings:section`, and an entity key `spotify:page:x` is `spotify:page`; `zs:title`
and `zs:body` (parts of one page) stay two families. A family seen 3 times or more among the nodes SCROLLING REACHES (not the
scope's: the scope and the scroll position never change which families repeat) is a REPEATED family; its `pattern` is the
family plus `:*` when keys carry more (`zune-history:*`). A node under an instance has a CELL PATH (child ordinals from the
instance); a cell 3 or more instances carry is a REPEATED CELL (a caption per card), one only some instances carry is that
instance's own (one zone's eyebrow). `duplicate.action` reads a verb's HOME by the key's first segment only (`trail:moreby`
and `trail:similar` are one home).

## Scope and the visible rect

Every rule judges only nodes in the scope. A node's **visible rect** is its presented rect cut by the window, by every
ancestor that clips its children or scrolls, and by every authored clip (a sticky or collapse cut, a reveal box); its
**on-screen fraction** is the share of its rect that remains. `scope=screen` keeps a node when that share is at least 50 %,
or when its visible part fills at least half of the viewport it sits in AND that viewport (its nearest ancestor that cuts) is
on screen itself (its **cover**: a page column or a section taller than two screens is on screen and is judged, so the edge,
overlap and spacing rules keep seeing it; a card cut to a sliver at the fold is no viewport, so what fills it is a sliver too
and stays out). Hidden, parked, exiting and fully transparent subtrees never reach the snapshot; a box with no area that clips
(a collapsed reveal) is captured, so it hides what is under it. A **modal scrim** (an interactive fill over 95 % of the window,
a dialog's light-dismiss backdrop) covers everything painted before it: those nodes are out of scope at `screen` and `content`
and the head says `modal`. An **opaque fill painted later** (alpha 98 % or more, not text, not an image, not an ancestor: a
menu's plate, a dialog's card, a header pinned over rows, the front layer of stacked art) that covers half or more of a node's
visible rect takes it off the screen (scrolling or dismissing reveals it, so `content` still reaches it; the head counts them
in `occluded`); under half, its runs may read the overlay as their ground, and `contrast.text` reviews them. API
(`Diagnostics.InspectVisible`):

- `Compute(nodes, windowW, windowH, visible, onScreen, inContent[, reach, cover])`: pure, over a depth-first snapshot node
  list; a root (`Parent` -1) that is `Seeded` starts from its `SeedScreen`/`SeedContent` cut and `SeedShown` (a flag, not a
  sentinel rect: a cut opened along a horizontal scroller's axis is as wide as `RectF.Infinite`).
- `CutChildren(rect, clips, scrollAxis, clipRect, ref screen, ref content)`: the one step both halves run per node.
- `AncestorCut(SceneStore, NodeHandle, in RectF window, out screen, out content[, out bool shown])`: the cut a live node's
  ancestors put on it and whether the viewport it sits in is on screen (what `root=` seeds its root with).
- `TryGetVisibleRect(SceneStore, NodeHandle, in RectF window, out RectF visible, out float fraction)`: any live node, UI thread:
  the engine's `SceneStore.VisibleWindowRect` (transforms, presented clip sizes, authored clips) cut by the window and by any
  scroller that does not clip; the fraction is of the painted rect. A VISIBILITY test only: a node under a scrim, a menu or a
  pinned header still reports what its clips leave of it.
- `Shown(SceneStore, NodeHandle)`: no node from it up is hidden, parked, exiting or transparent (what `TryGetVisibleRect`
  asks before it measures). `OnScreen(fraction)`: the one threshold (`MinFraction`, slack included) the scopes and a pointer
  verb both read.
- For a click there is no second copy: the pointer verbs' actionability (`InspectKit.Assess` in Diagnostics.Inspect.Kit.cs:
  `click`, `hover`, `scroll key=`, `find`'s `onScreen`) reads `TryGetVisibleRect`, so what `click` refuses as off screen and
  what `scope=screen` leaves out are judged alike; it adds the hit test at the centre of the visible rect (the node, inside
  it, or an ancestor its click belongs to), the disabled check and the passive-target rules (see agent-inspect.md).
- `Fraction(rect, visible)`, `InScope(scope, onScreen, inContent, cover)`, `TryParseScope`, `Name(scope)`, `MinFraction` (0.5;
  a fraction 0.001 under it still counts, so a row exactly half visible survives a saved snapshot's round trip).

## The rules

Severities below are the rule's own; `level` decides whether a fail counts in `summary`.

### Gate rules (by id; today's nine carry the alias `rule` says, the picture rules their id)

**`edge.left` (gutter), `edge.right` (right-edge).** For each `LintEdge` of the active guide, the leftmost (rightmost)
matching node whose measured EDGE is in scope (on screen and not cut: a page column taller than the screen still shows its
left edge) is measured, matching its keys, prefixes, `UnderKey` and `GlyphsOnly`; off by more than max(tolerance, 0.5) is an
error (an advisory edge: warn). A parked, covered, mid-animation or scrolled-away copy is never picked; an edge nothing matches is not
checked (`guide.matched` counts the ones that were). When the FIRST match on the window (the leftmost; the rightmost for
`edge.right`) is hidden by an overlay (a modal scrim, or an opaque fill painted after it over half or more of what shows of it),
the edge is not checked either: the next match is another node, not the edge (the search suggestions over the band's first
pivots at Compact made the old rule measure the next visible pivot, +313.6 in the gallery's `Z-Overlays-Compact.1`/`.2`). Cause: right-of / left-of. FP classes: an edge whose key a view keyed on
something else. Suppression: `Allow` policy, baseline.

**`text.clip` (clip).** Word text whose ink runs past a clipping ancestor: vertical error; horizontal an **error at the leading
(left) edge**, where the cut eats the start of the words (a display title's first stem: the Zune panorama hung in the list that
clipped it, owner 2026-10-25), unless the theme declares the text a designed bleed there (a guide `LintIntent.Bleed`), and a
warning at the trailing edge. Both axes judge the **glyphs' own ink** (horizontally its x extent: a cut through a hung title's
empty side bearing is no cut, its first stem's is). Vertically the
ink is the **glyphs' own ink**: the union of the laid glyphs' black boxes from their design metrics (the engine's
`AppHost.TryQueryTextInk`, read at capture and saved as `inkTop`/`inkBottom`), so a cut through the line box's leading above
the caps or its descent under a baseline with no descenders is no cut (Zune what's new and the albums heading were errors on
the line box; the Huge stage title's cut "g" still fails). Without glyph ink (a snapshot saved before, the headless model) the
ink is the box, a no-wrap run's natural height and (1.2 x size - line height) / 2 above and below under a tighter explicit
line height (the **ink guess**): a cut only the guess makes is a `review` (cause `:ink-guess`), and so is one no deeper than
0.25 em past it, inside the line box's leading or descent (cause `:line-box`). A cut at the TOP of text under a key the theme's guide lists in `DesignedTopBleeds` (Zune: the detail
panorama `zune.detail.panorama` and the settings title `zs:title`, display type set on its exact line flush with the edge above
it, ascenders inside) is intended: `suppressed` by intent, cause `top:designed-bleed`, counted in `suppressed.intent`; a cut at
the bottom (descenders) still fails. A box that **feathers its cut side** (an edge fade on that edge: a title bleeding out
under a fade, the mini player's two lines, which run out under one) dissolves the text there by design: no finding, on
either axis. A **scroller judges its own axis by its edges**: no finding where scrolling still reveals the cut text
(the fold of a vertical list) or the edge fades (an edge fade, a scroller's auto fade); a cut at a hard horizontal scroll edge
is a warn and a vertical scroll edge scrolling cannot open (the top at offset 0) an error (cause `scroll-edge:<side>`); a
guide `Bleed` makes it intended. Under the headless text model: review.

**`overlap.sibling` (clip).** In-scope siblings with text or a target overlapping by more than 1 x 1 in a parent that is no
ZStack and no scroller: warn. FP classes: an overlay drawn without a ZStack. (A bar collapsed to no height under a clip no
longer counts: the capture keeps the collapsed clip, so the bar is off screen.)

**`overlap.text` (clip).** Two different in-scope word runs drawn into each other ANYWHERE in the tree, not only siblings: a
settings card's description wrapped to a line its row did not reserve, its text column ran out of the row, and the next card's
title "Reset this layout" was drawn against its last line ("rows."), two cousins several levels apart whose cards' own boxes
never overlapped. Two tiers, one id:

- **ink** (error): their **glyph ink** (`inkTop`..`inkRight`; without it the box, and a vertical overlap within a quarter em of
  the line box's leading is allowed) overlaps past 0.5 on both axes: "text 'B' is drawn over text 'A'". Cause: the two runs'
  patterns.
- **crowd** (warn, cause `crowd:` + the two runs' patterns, so its fingerprint differs from the ink tier's): their BOXES overlap
  by more than 2 DIP on both axes AND at least one of them runs out of an ancestor below their common ancestor (it left the
  box that reserves its room), while the ink only touches: "text 'Reset this layout' crowds text 'Artwork beside...': their
  boxes overlap by 80 x 6.95 in ...; 'Artwork beside...' runs out of ...". A designed tight stack (a display title on a block
  line height over its artist line, both inside the parent that holds them) runs out of nothing and stays silent. The ink tier
  wins when both hold.

Each rect is cut by what the run's ancestors clip (text scrolled or clipped away does not count; ink spilling past its own box
does). **Scroll spaces:** two runs under the same nearest scrolling ancestor (the same scroll content, or both outside every
scroller) are compared in the lint scope's space, so `scope=content` still finds a collision below the fold of one page (the
reproducer's cards sit at y 2,640 of the settings page); runs in DIFFERENT scroll spaces (a list row against the player bar or
a pinned sidebar footer, two scrollers) are compared only by what is on SCREEN for both, whatever the scope: a row's
below-the-fold position is not where it is drawn against fixed chrome. The message names both texts (the later-painted one
is "drawn over" or "crowds" the earlier), their nearest common ancestor and the boxes each runs out of; the fingerprint's
pattern is the common ancestor's. All the exclusions below apply to both tiers. Not a finding: two runs in different
children of a **ZStack** (their nearest common ancestor is one: a designed overlay); a run mid-animation (it or an ancestor) or
under a sticky header; runs in different roots (overlay layers); a run under a tenth of opacity; a pair an opaque plate painted
between them separates (the later run sits on a card drawn over the earlier); and siblings whose boxes overlap
(`overlap.sibling` reports those). Candidates are swept in y order. Under the headless text model: review. FP classes: a
designed text-over-text layering built without a ZStack (a watermark word behind content); a multi-line run's ink box is the
union of its lines, so a text set beside the short last line of a paragraph can read as an overlap.

**`text.trim` (trim).** Text the engine reports trimmed, by class (first match wins; the class is the fingerprint's cause). Two
readings feed it: `trimmed` (the uncut run against its box) and, on DirectWrite, `drawn` (what the draw's own layout did: its line
count, whether it cut content, whether it drew an ellipsis, and the uncut run's line count and whole-word overhang at the same
width). A run the draw CUT is looked at even when it is not `trimmed`. One unwrapped
line whose words fit its width is no trim, whatever the engine reports for its height (a display title on its exact line: Zune's 130 line in
a 122 box draws no ellipsis; its ink is `text.clip`'s; audit B8). A wrapped run the draw did NOT cut shows every word, so with
`drawn` known it is judged by its DRAWN block (`drawn.lines` x the line height, `natural.h / naturalLines`) against its box, never
by its uncut block: a drawn block that fits the box is **no finding at all**, whatever `trimmed` says (the Zune artist
`zune-artist-about:text` and the Classic/WinUI stage artist bio end in "\n\n": the uncut block counts the two empty lines the
line cap drops, the four or six drawn lines fit the box; before `drawn` they read as a lone `single` ellipsis, now they are
silent). A trimmed (ellipsis or clip) run whose drawn block outgrows its box by less than one line spills only line box and is
no finding either. Without `drawn` (the headless model, a snapshot saved before it) the classes are judged as before it
existed: no `fits`, and an ellipsis run is never called `overflow`:

| Class | When | Severity, outcome |
|---|---|---|
| `fits` | a WRAPPING run the draw cut (`drawn.cut`) although its uncut words fit its box within 0.5 and its MaxLines, and lay no word past its width: "text '…' is ellipsised although its words fit its box" (the shipped "Daily Song Char…"). Its trim must agree with its wrap test, so this is an engine regression | error; a verdict, never a designed ellipsis |
| `fits:nowrap` | the same on a NO-WRAP run: its words fit its box within 0.5 but the draw ellipsised them ("Wavee Sessions Vol. 1" at 136.17 in 136), "(a no-wrap run trims at its exact width: under a half DIP short)". A no-wrap run trims strictly by design today; whether it takes the wrap slack is an open engine decision | warn; a verdict (fail), never a designed ellipsis |
| `never` | a guide `NeverTrim` covers it | error |
| `overflow` | `Trim=None` and the words spill their box; or a wrapped ellipsis (or clip) run the draw did NOT cut whose DRAWN block outgrows its box by a line or more: every line is drawn and spills ("draws N lines taller than its box and is spilling: every line is drawn, its trim never cut it") | error |
| `near-miss` | a no-wrap run short by at most max(2 DIP, 1.5 % of its natural width) | warn (checked before any intent) |
| `hard-clip` | `Trim=Clip` (whatever the family or a guide says: the boards draw an ellipsis) | warn |
| `designed` | an ELLIPSIS under a guide `TrimOk`, an `allowTrim` prefix, or MaxLines >= 1 in a REPEATED CELL (the same cell in 3 instances of a key family: a caption per card; not any text under a page section that repeats) | warn, suppressed (counted in `suppressed.intent` at `min=warn`); one report line counts them all ("N designed ellipses: zune-surface-shelf x8, ...") |
| `single` | a lone ellipsis outside any repeated cell | warn, review |
| `model` | the mount measures with the headless text model and the trim is not a designed ellipsis | warn, review (the head's `textRules` says so) |

**`type.floor` (type).** One error per size under `typeFloor`, members collapsed; the message names their families, the
fingerprint is the size alone (pattern `type`). Glyphs are not type; symbols count.
**`type.scale` (type).** One report line per (size, line height, weight) in use. Never a verdict.

**`target.size` (target).** Interactive, enabled, in-scope targets with a press handler (a role alone takes no press and is
no target) that reach under the floor: under 40 x 40 at window tier Compact is an error at level `gate` (the owner's rule),
under 32 x 32 above it a warn at level `todo` (report-only, decision D5 of the 10-23 audit) (`targetFloorCompact`,
`targetFloor`). A target reaches as far as the larger of two rects. Its **effective area** is the
largest interactive ancestor that runs the SAME click and contains the node; a target filling its interactive parent is the
parent's. Its **hit rect** is what the engine's hit test takes: the box grown by its hit slop (`BoxEl.HitSlop` plus the host's
touch floor, 40 at a Compact window: `TouchTargetPolicy`), cut by every clipping ancestor (a scroller only across its axis
while the target is not wholly in its view), by the boxes of the other press targets beside it in the same scrolled plane
(their real hits win; a row and the pinned bar it is scrolled half under never cut each other), by press targets that paint nothing (an auto-hidden bar: the snapshot's `hitBlockers`) and by a scroll
bar's lane, in its slop or over the box itself (the hit rect stops where a lane starts, read at capture along the target's
middle line from the box's middle out: the node's `lane`, negative over the box, `null` on a side with none); the
message names what cut it ("24 x 24 (hit 36 x 40 with its slop; cut by beside ...)"). A target its clipping ancestors hide
whole is not on screen. Exempt: Slider, ScrollBar, ProgressBar, Pager (a pips pager's dots are one track), Hyperlink, and drag
bars: thin across, at least 4 x the floor long, AND handling a drag, a pointer press or a gesture itself or through the
ancestor its click belongs to (a splitter, a seek line; a 16 x 130 text button that only clicks is no bar and is judged).
Targets are grouped by the key pattern of what they sit in (their parent's nearest key): the band's Play and Shuffle, a
pager's chevrons and a crumb trail are one finding each, listing their sizes. Cause: narrow / low / narrow+low.

**`duplicate.action` (duplicate).** The same verb on the same subject offered in two homes on screen (the album band's
Shuffle and its song list's Shuffle). A verb is a Button, ToggleButton, MenuItem or role-less target that is not a content
card (art, or a title and a subtitle, under it) and is not a link; it is matched by role and label, a glyph by its icon name
(`glyph:Shuffle`). The subject is the first `spotify:` entity in its keys, else the row or card it sits in (an instance of a
repeated family that is a click target or carries art: each track row's More acts on its own track), else the page's own
entity. A home is the first segment of its family's key, so "See all" per shelf, pins' play buttons and one album in two
shelves are no findings. A guide `RepeatOk` makes it intended; `allowDuplicate`, `ignoreUnder` as above.

**`space.stack` (rhythm).** Stacked text blocks in one in-scope column: an overlap (gap under -0.5) is a warn; blocks
closer than `gapMin` TOUCH and are a report line (a line box carries its leading, so a title and subtitle 0 apart read
fine); the gaps themselves are a report line. Grouped by the column's key pattern: every row's stack of one family is one line.

**`contrast.text` (contrast).** Each in-scope run's declared ink (times its opacity) against the colour most of the
VISIBLE part of its box was rendered in (a run cut by a scroller, a sticky header or a bar is read where it shows), GROUPED by
(ink, the plate under it that paints a ground, else the page): one finding per pair with its runs as members (an album page's
39 crumb and meta runs are one finding; art that tints the ground a little differently under every run stays one finding, and
the message lists the grounds read, the worst first). The fingerprint is the ink and that plate, never the sampled colour.
Needs 4.5 : 1, or 3 : 1 for glyphs, 24 DIP and up and bold 18.66 and up. Small type and glyphs are read without their own
anti-aliased ink. A run whose box is held by a colour its ink itself can paint (the ink's blend over some ground, under 1.5 : 1 from the
declared ink: a filled heart, a solid glyph; a translucent ink renders as its blend, WinUI's light `#000000e4` heart as `#1a1a1a`) is read
again without that colour (audit B8: WinUI's 400 bar heart read 1.19 : 1 against its own ink). A **busy ground** (no colour holds 45 % of a box) is judged against its solid plate's declared fill only when
the frame agrees (the colour that covers most of the box is that fill, within 10 of 255 a channel: anti-aliasing spread it
thin). Otherwise (art, a scrim, a gradient, a wash) it is judged against the **rendered pixels around its glyphs at their
worst** (`Pixels.TryWorstContrast`, read with the frame and saved with the snapshot as the run's `worst`): the glyphs are found
in the frame (pixels past a quarter of the way from the box's median grey to the ink, plus 1.5 DIP either side), the gaps
between and around them are the ground, and the ratio is read at the 10th percentile of the per-pixel ratios (the p90 worst
ground, WCAG G18). A glyph that fills its box (an icon, a filled heart) is judged on the 3 DIP ring around it, less what is
ink-coloured there; a run whose words cannot be told from their ground (dark ink on a dark photograph, light on a bright one)
is judged over every pixel, which says it does not read. A failure over an image (an image node under most of the box) is an
`error`, over a gradient or a wash a `warn`, both `fail`, grouped and fingerprinted by (ink, what it sits on: cause
`media:gradient over a plate zune-search-hint`): "6 runs (...) in #ffffff87 over a
gradient artist-veil-tone:* over an image read 3.57 : 1 on their p90 ground #43506d". To judge text over a real photograph,
mount with `images=real` (the fake decoder paints every image as a gradient; the palette's luminance maps, which solve the on-media
scrims, measure that gradient too, so a scrim agrees with the frame either way: `Palette.FakePixels`). A busy run with no worst read (a snapshot saved
before it was) is a `review` grouped by that ground ("13 runs (3 inks) sit on a busy ground (a gradient
zune.material.wash:*)"). A run the frame gave no ground for, a run in a subtree still animating (a page fading in or out:
`mid-animation`), and a run an opaque overlay partly covers (`covered`) are reviews too, before any pixel judgement: never
silence, never a verdict from a frame that is not the page's. No frame (`gpu=none`, headless, inside `crossing`): `checked`
0. Skipped as incidental text: a run whose own and ancestors' opacity multiply below 0.5 (faded on purpose: the stage's
distance-faded lyric lines), and a fainter glow copy of the same words at the same box (a karaoke line's bloom: the strongest
copy is judged). FP class: under `root=`, a plate outside the subtree is not seen, so a run on it reads as "on the page"; a hover highlight
that is not a node of its own reads as the page.

**The picture rules** (gate, error; they read the rendered frame, so `gpu=none`, `crossing` and a replay check nothing).
`picture.blank`: every pixel of the frame is one colour (within 2 of 255 a channel): nothing painted (`video=fullscreen`
headless). `picture.unpainted`: a vertical scroller that shows, with more to show, ends at least 40 DIP above the bottom of
the box that holds its width, and the band between (less what paints over it after the page, with a 24 DIP shadow ring: a
mini player, a pane) is one colour (98 % within 8 of 255): the page stops painting where its frame goes on (WinUI
`video=floating` cut the page at the mini player's top). Text a node says is there but the frame does not show is not judged:
an edge fade, a sticky header's plate or a translucent cover hides text on purpose in ways the snapshot cannot tell from a
fault. `overlay.open`: an overlay layer the `state` verb opened (its reply's `leftOpen`) is still open (Zune Compact's
`state kind=loading` leaves the omni flyout up): close it (`key esc`) before judging the state.
A band as tall as the page band the active theme RESERVES for the floating video card (`Video.FloatingSurfaceReserve`, written from
the theme's `PanelPolicy.Pip`; the snapshot's `reserved`) is the layout's design, not a page that stopped painting: `picture.unpainted`
lists it as `info` suppressed (cause `reserved`). Classic's 0.2.9 design ends the page above the parked card on purpose (kept by owner
decision); a theme whose card floats over the page (`PipBounds.OverlaysContent`: WinUI since C0, Zune) reserves nothing, so the same
band there stays an error. The scene cannot tell a wrong declaration from a right one: pre-C0 WinUI inherited Classic's reservation.
The full-screen player's row of buttons is the same kind of design WHILE ITS CONTROLS ARE HIDDEN: in every theme they fade where they
stand after three seconds of playing, the progress line stays, and only the ground shows under it (a panel that grew into that place
would move the active line on every idle cycle). A band at the window's foot at least as tall as what is under the line and at most
as tall as from the line's top, while the controls are hidden (`Stage.Picture.IdleControlsBandPeek`, the snapshot's `stageIdleCard`
and `stageIdleBand`, 0 while they show), is listed as `info` suppressed (cause `stage-idle`). With the controls shown
(`chrome=shown`, or before they fade) the row must paint the band: an empty one is an error, as is any band of another height or
place.

**`text.ruled`** (warn; promoted 10-24). A rule or line primitive (a fill at most 2.5 DIP thick and 16 long, not a slider's,
progress bar's or scroll bar's track, nor a thin drag bar) crosses a text's glyph box: horizontal, inside the run's ink from a
quarter down to 1 DIP under the descenders, across 12 DIP or more; vertical, through half its height. The line and the words share
a plane: the same scroll region, page and overlay (the play bar's top edge over content scrolled under it is not). Built from Zune's
owned playlist: the title editor's underline at rest through the 120 title's descenders (`zune.playlist.read/1` on pl0, every size).

**`type.voice`** (warn; promoted 10-24). The app's own copy (a run whose words, case-folded, are a string of the base culture's loc
file, `assets/loc/en-US.json`, outside a row about another entity and outside a data column) in another theme's voice, as the screen
shows it (`TextStyle.Case` applied). Zune: Title Case copy (two or more capitalised words of three letters or more), or a
capitalised head of 20 DIP or more (a semibold one is not: Zune lights its selected pivot so). Classic: a light (300 or less)
all-lowercase head of 18 DIP or more (Zune's voice leaking in). WinUI is not judged. Built from Classic's show reader ("continue",
"new since you were here") and Zune's stand-ins (History, "Featured on"), it also finds Zune's crumbs ("Your Library", board:
lowercase).

**`pack.hole`** (error). A pack grid (the pinned Home's board) with a group that does not tile: an empty cell, two tiles
overlapping, a band short of the right edge, a tile below its size class, reading order unlike entry order, a tile outside its
group. The snapshot carries every grid the board host registers (`packs`: entries, metrics, width, each entry's key and realized
rect, the grid's origin); the rule re-packs the entries (the pack depends on entries, metrics and width only) and runs
`PackLayout.Verify`, so it covers the whole board, not just what is on screen; one finding per fault with the keys of the tiles in
that band. On a settled frame (nothing moving) it also holds every realized wrapper to its packed rect (more than 0.5 DIP off is a
fault). Saved snapshots carry `packs`; an older snapshot has none and the rule checks nothing there.

### Report-only rules (level `todo`)

**`pack.tools`** (warn). A tile's edit tools (`home:tile:<id>:tools`) whose rect crosses text or an enabled control of its own
tile's content: edit tools sit in the tile's reserved corner or tool strip, never on content.


Each ships with an algorithm note in its code and a guide policy to declare intent.

**The audit's blind spots (lane A3, 10-24; `Diagnostics.Inspect.Lint.Audit.cs`, the pixel ones in `Diagnostics.Inspect.Picture.cs`).**
All warn, all todo; each was built from a case of the 10-23 audit and caught it; the sweep counts are under Validation A3.

- **`stage.overlap`**: the full-screen player's layers (the outermost `stage:*` key) collide: two plates (an opaque fill or an
  image, 48 DIP or more, under 60 % of the window) of different layers overlap by 12 or more and neither holds the other, or a
  text line of one layer straddles another layer's plate edge by 8 or more. Moving nodes are judged (the stage loops). The stage has
  two outermost layers of its own, `stage:back` (the ground, a full picture, the video's place) and `stage:front` (everything over
  them), so the rule sees a part of the front over a part of the back (a line of the title half on a video beside a panel), never
  two parts of the front over each other: look for those in the render.
- **`text.copies`**: two lines of one key family (its first segment: `cap` of `cap:a:1:0`) drawn over each other, 40 % of the
  smaller box or more, both at opacity 0.2 or more (colour alpha included: a width sizer drawn in no colour is not a line); the
  same words on the same box are a designed layer (a karaoke fill, a glow), the same words at another size are one line in two
  roles. Reads the exit orphans too (`Snapshot.ExitingText`: the crossfade's outgoing line is detached while it fades; not saved).
  Zune visualizer mid-crossfade: "morning on word under moon" (exiting) under "you a tonight radio song turn". Sample frames to
  catch one (`frames 2`, `lint rules=text.copies moving=judge` repeated).
- **`overlay.translucent`** (pixels): an overlay layer's plate (its largest box with an opaque fill or an Acrylic material, 80 x
  60 or more, under 90 % of the window) is not one colour where nothing of its own draws (6 DIP in from its edge, its words, art and
  separators skipped; 90 % of the pixels within 8 of one colour). Zune's search suggestions and notifications (Acrylic) at 400 and
  1440; the device picker (opaque) passes.
- **`overlay.narrow`**: an overlay whose word runs are mostly cut: three or more, and half or more, ellipsised to under 40 % of
  their words. Zune search at 400: 17 of 18 rows show 2 of 84 DIP ("L...").
- **`edge.gutter`**: page text (in a page slot, not in a rail) leading 3 DIP or more left of the guide's gutter (its `page.title`
  or `band.first-pivot` lead) on a column the guide's edges do not list; a guide `Hang` within its value or a `Bleed` excuses it,
  and a run starting off the window is a bleed. Zune episode at 400 (`episode-section:*` at x0 under a 16 gutter); WinUI's
  stand-in library, show and episode pages (x292-308 against 316). At Zune Huge4K the guide's lead is the centred 2400 column
  (720), which D3 replaces with the window gutter: read those hits against the board.
- **`edge.huge`**: the right edges the guide declares at Standard, checked at Huge and Huge4K, where it declares none
  (`Snapshot.MirrorEdges`: the guide asked at Standard with the real width, each edge moved by how far this tier's left lead sits
  from Standard's). A staged replay (the band's actions 60 short at 2560) reads `right edge at 2420, expected 2480 (-60)`.
- **`state.rest`** (owner rule "state is visible at rest"): an album, artist or show page whose subject shows no saved or
  following toggle on screen at rest (a toggle that acts on the page's entity, outside the play bar and title bar, reading
  follow/following/save/saved/... or drawing a heart, a person or a star). Playlists are not judged (an owned one has no such
  state). Zune 800x600 album and artist (the short layout drops the band's verb row).
- **`playing.status`**: while the player holds a track (`Snapshot.Playing`: playing or paused), a run reading "Nothing playing"
  (Zune's device picker). The rule also judges a `stage:*:source` line with no words; no view draws one.
- **`control.required`**: with the transport held shown (`chrome=shown`, `Snapshot.ChromeHeld`), a full-window video
  (`video-area`, `media-stage`) or stage without a play/pause target and a seek control (a slider or a drag bar 100 wide) on
  screen. Zune fullscreen video at 1440 (the top row only); Classic's black fullscreen frame too. A control drawn disabled counts as
  present (the stage's play/pause is disabled while a track loads): the rule catches a control that is absent, out of scope or
  covered, never one whose verb is down for now.
- **`edge.window`**: content (words or a target) that starts inside the window and is laid out 2 DIP or more past its right
  edge, outside any rail and not cut inside the window by a clipping ancestor (a clip at the window's own edge is the window). The
  topmost such node speaks. WinUI 800 artists: `verbs:row` to x840, the reader's rows' more buttons to x808.
- **`space.huge`**: at Huge and Huge4K, a band of the page from top to bottom with no ink in it, 320 DIP and 15 % of the page or
  wider (the page's own full-width plates and art are its ground). Zune 4K centres a 2400 column (720 empty each side); Zune and
  WinUI settings use under half the width.
- **`picture.text`** (pixels; A1's dropped text branch with a cover model): a words run the scene shows (in scope, opacity and
  colour alpha 0.6 or more, at rest, not under an opaque plate) whose ink box paints one colour (99.9 % within 8): text that
  never reaches the frame. Not judged within 64 DIP of a scroller's faded edge, under a sticky node, or where the ink barely differs
  from its ground (contrast's). A replay of Zune album 1440 with a frame where an unseen layer covers the track list's left half:
  8 findings; the true frame: none.

**Promotion.** A rule starts at `todo` and earns `gate` only on evidence: every finding it gives on the replay set (the six
reference mounts below, at `scope=screen` and `scope=content`, and the Zune gallery, `tools/themes/gallery.py --theme zune`) is
labelled true, false or intended against the render and the board, no false finding is left without a known fix to the rule,
and the set covers more than one distinct flaw on more than one theme. Promoting is a one-word change of its `Level` in the
catalog (`Diagnostics.Inspect.Lint.cs`); it then counts in `summary` and in `--gate`. `space.dead` is a report rule and is
never promoted.

**`align.inset`** (warn; port of design-qa `proto/leads.py`). The owner's "history at 24 vs pins at 16" class.
1. Members: ink (text, image, gradient, visible fill or border) that scrolling reaches (the WHOLE scroll content), not a
   glyph, not in an animating subtree (a page sliding in is not where it lands), not in a horizontal scroller, not a PLATE (an
   ink node other ink sits on), not a ground as wide as its scroll region (a full-bleed fill or image), not placed by centring
   or end alignment on the horizontal axis (the node or an ancestor up to its section, read per parent: in a ZStack its
   JustifySelf, in a column its AlignSelf or the column's AlignItems, in a row the row's Justify or its JustifySelf; AlignSelf is
   vertical in a row and a ZStack; or its text alignment), and not an end-aligned column (cells of one family and cell path whose right or
   centre edges agree while their lefts do not).
2. Groups: (scroll region x backdrop).
3. Leads: members that nothing of their group STARTS to the left of on an overlapping line. "Nothing" counts every ink node of
   the group, the ones step 1 left out included: a label beside a play disc (a plate) or an icon leads nothing, and neither does
   the back layer of stacked or offset art (its front layer starts left of it).
4. The column line: on the page's own ground, the guide's `Column` edge (Zune and WinUI: the page title's x) when at least 3
   leads sit on it; else the x the most leads share (at least 3), unless an x LEFT of it holds at least half that support (then
   the leftmost such x: headers under which more rows are inset keep the line). Read over the whole content, it does not move
   while the page scrolls, and three outdented leads (a hang without a policy) cannot move a column of twenty.
5. A lead IN SCOPE 4 < |d| <= 16 DIP off the line is a finding when its section (nearest keyed node) has no lead on the line;
   one finding per (pattern, d rounded to 1 DIP), listing one member per section. The message names where the line came from.
Suppression: guide `Hang` or `Indent` with a value within 2 DIP of d. FP classes: an optical hang without a policy (it now
reports itself, -d, rather than moving the line), a deliberately indented sub-list, and, without a guide column, a page whose
inset rows outnumber the leads on the real column more than two to one in a group whose sections do not nest them. Near misses
(0.5-4 DIP) are a later rule (`align.near-miss`).

THE COLUMN PASS (cause `column:+d`) judges what the region pass cannot: content that ink sits LEFT of on its line (an aside
beside a song list, the inside of a card, a right pane), and leads more than 16 DIP off their region's line. A misalignment is a
lead that differs from its column's lead without a visible container that would justify it:
1. Columns: every vertical stack with two or more children, not a ZStack, not in a rail, not moving, not a scroller, and not a
   frame column that holds a page slot (the title bar, band and page stacked are the guide's edges, not one page's content).
2. A child's lead: the leftmost OUTERMOST ink in its subtree (a drawn visual such as a progress ring's arc counts as ink),
   skipping lines (a flat rule 4 DIP or thinner, or an upright bar that MARKS a click target: inside it, or beside it on its line,
   the nav's selection bar; an upright bar beside words that take no click is a heading's accent mark and leads: Classic's
   "Genres" head), anything placed by centring or end alignment, a GROUND (a fill
   at least 90 % as wide as the child, behind its content or under it: a selected row's fill; what sits on it leads) and a plate
   outdented on purpose (a negative left margin: the library's "Your Episodes" row hangs its fill 8 left so its words sit on the
   column). A narrower plate (a pill, a chip) and an outlined one (a field's border) lead themselves. The column's lead (the REFERENCE) is its leftmost child lead; a lead's declared `Hang` or `Indent` is taken off
   its x first (the Zune panorama's -8 and the artist name's -8 never become a column's lead).
3. A child lead in scope that the region pass did not judge (it is no region lead within 16 of its line) and that sits
   4 < d <= 32 DIP right of the reference is a finding, unless a VISIBLE CONTAINER justifies it (the plate it sits on starts at or
   right of the reference: a filled card whose art is flush and whose words are padded; or its child holds a FRAME on the
   reference's x, any fill or border of 2 % alpha or more, a drawn visual or a line: a settings info bar's faint plate, a combo
   box's underline) or it sits on a HANGING column (ink in
   another child starts within 4 of its x while other ink starts left of that ink on its line: a checkbox's help under its label,
   the rows of an indexed list that carry no letter, a title beside its number). Where the theme's guide declares `ItemPlate` on
   the lead's key (WinUI: the search hit rows and the search SelectorBar), a lead padded inside an ITEM's plate is intended
   (suppressed by intent): the nearest click target holding it (not the reference) starts on the reference's x and is one item of
   an items control (its parent, through wrappers of its own box, holds two or more children with a click target). Zune declares
   none: its hover-plate rule puts content on the column and outdents the plate, so its padded rows stay findings. WinUI card
   grids are not declared either (W-Search and W-Artist draw the cards' art flush with the heading).
4. One finding per (reference, d rounded to 1 DIP), named by the nearest keyed node holding the reference and the leads.
The window: the Zune boards put every section, card and row on the page column and inset only on plates; the smallest offset
between two real columns they draw is 56 (a track number to its title; album art to its words is 68), so 32 (twice the 16 card
inset) keeps a second column out. The Zune album aside's about card is the class: its eyebrow, name and bio at x=1152 under its
art at x=1132, on no fill (+20; the board, Z-Album, draws the aside on one x).

**`text.duplicate`** (warn; the P1 verifier's "About the artist" twice). The same visible words twice in one column within a
glance: a heading repeated as the eyebrow of the card under it.
1. Runs: in-scope word runs (not glyphs, not mid-animation, at least half opaque) of 4 or more characters with a letter, compared
   folded (case and runs of white space ignored: Zune lowercases a heading the view wrote capitalised); not a control's label (a
   button's or a link's own words: a verb seen twice is `duplicate.action`'s, a "See all" per shelf one link per shelf), not
   under `ignoreUnder` (the title bar's crumbs and the play bar repeat the page's words by design), not in `allowDuplicate`.
2. Pairs: two runs of one folded text in one scroll region and one PAGE (the nearest keep-alive page slot: the band's title and
   the panorama are chrome and page, both drawn on Z-Album) whose boxes share x and stand at most 240 DIP apart vertically. Not a
   glow copy (the same box); not REPEATED CONTENT: two instances of one repeated key family, two runs at the same NON-EMPTY child
   path below their lowest common ancestor (unkeyed rows, release-note sections that each carry a "closed" tag, two rails showing
   one album card; two runs that are direct children of one stack are no repeated structure: a heading and a same-words line under
   it), or two runs that both sit in click targets (cards and rows: a show named like its publisher; their words are content).
3. One finding per (region, page, text); pattern the later copy's, cause `repeats:<the first copy's pattern>`.
Fix: say it once; keep the heading and drop the repeat inside the section (or give the repeat its own words). Suppression: a guide
`Allow` for `text.duplicate`.

**`target.ink`** (warn; the album list header's `c.num`). A click target a person cannot see: an in-scope, enabled, pressable
target (the `target.size` set, its exemptions included) whose subtree draws nothing at rest (no text, image, gradient, visible
fill or border, no drawn visual; a hover fill is not ink at rest). Not a finding: the click shows elsewhere (an ancestor running
the same click draws), content another node draws covers a quarter of it or more AND fits the target's group (its first
ancestor larger than itself: the Liked page's tempo chart under its hit bands; a page backdrop that spreads past the group, the
artist page's material bleed or a playlist's wash, excuses nothing), a drag bar, or a target over half the window or more (a light-dismiss catcher). Grouped as `target.size` groups (the
parent's pattern), cause `no-ink`. Fix: give the target ink at rest (its label or glyph) or hand its click to a control a person
can see; never remove the feature. The Zune list header's number column (28 x 36, sorts by track number) is the class.

**`space.dead`** (info; a report rule, never promoted). A slot that keeps its room while nothing fills it: "Nothing playing" at
x=72 beside the play bar's empty 44 x 44 art slot, no plate (Zune Home 400; 48 x 48 at 1440, and Classic and WinUI alike). An
in-scope box, not moving, not a target, with a declared width and height of at least 24 DIP that draws nothing, LEADING a row (no
ZStack): nothing before it in the row draws and a sibling after it does. Not reported: a gap between two groups (the title bar's
drag room before the caption buttons) and a cell of a repeated family another instance fills (a column reserved across rows: the
expand chevron some recents rows carry). A slot reserved ON PURPOSE (the no-jump rule: room kept for art that arrives) is
declared in the theme's guide as an `Allow` for `space.dead` on its key prefix, naming the board: the finding is then
suppressed by intent. Fix: give the empty slot its plate at rest (a placeholder fill or glyph), or declare the reservation;
never drop a reservation that keeps the row from jumping.

**`align.baseline`** (warn, outcome review; port of `proto/columns.py` row offsets). For each repeated key family: (a) a keyed
CELL inside a row of another repeated family: its first text's offset from the row's top, one cell per row, grouped by (cell
family, row family); (b) a ROW family's own texts by cell path. Only in-scope texts are measured. A group of 3 or more whose
offsets spread over 0.5 DIP drifts. When several groups hold the SAME texts (a card's title measured against its strip, its
shelf and its zone), only the innermost row's is judged. It is excused when the bottoms or centres agree (a bottom-anchored or
centred caption whose line count varies), when the "rows" differ in height by more than max(2 DIP, 10 %) (sections of a page,
not rows of a list), when keyed cells differ in width by as much (a shelf of wide cards beside square ones: another card
form), or when every drift follows its box's height (a block above the text grew: an optional header). The rows themselves are
never measured against the list (the prototype's false positive). An unkeyed cell is named by its type style
(`text 20/600 in zone:home:*`), never by a dump index path. Offsets are line-box tops, not baselines: the outcome is review.
Suppression: `Allow` policy with rule `align.baseline`.

**`space.scale`** (info). Every DECLARED gap (with 2 or more children), padding side and margin side that is not 0, on an
in-scope node with ink under it, must be on the scale: 2, a multiple of 4 up to 64, or a value of the active definition's
`Spacing.*` (XXS..XXXL, Gutter, PageWide, PageNarrow, Card, Inner, StackS/M/L), the style's `R.Space` (SectionGap,
SectionGapWide, GridGap), `R.Shape` radii, or a step the theme's guide declares from its boards (`BoardScale`: Zune's
`board.6`, `board.10`, `board.14`, `board.18`, `board.22`). A control-internal value (3, 5, 6, 7, 9, 10, 11, 14, 15) under a control with a
role is the control's. Grouped by (value, the node's nearest keyed pattern); the message names the nearest spacing token. Declared values, not
measured gaps (45-53 % of measured insets are off the grid by centring and line boxes). Suppression: `OffScaleOk`. FP classes:
values a board draws outside the tokens that its guide does not declare, hairline nudges (1 DIP), positions a record derives
(a timeline's slot offsets past 64).

**`text.placeholder`** (error for a missing loc key or argument, warn for a leaked value). On-screen word runs:
- a missing key as `Loc.Get` renders it: `[a.b]` with a loc key's shape inside (two or more dot-separated segments, each a
  lowercase letter then letters, digits, `_` or `-`: `[home.quickPins]`; never `[Pt.2]` or `[Intro.Outro]`);
- a missing argument as `Loc.Format` renders it: `{name}`, a camelCase identifier (never `{Remix}`);
- a leaked value: `NaN`, `null`, `undefined` or `-Infinity` as the whole text; any of them and `Infinity` where a formatted
  value sits: next to a digit, `:`, `%`, `/`, `×` or a placeholder (`NaN:NaN`, `NaN%`, `Infinity / 3`), or before a unit word
  (`NaN plays`, `NaN songs`, `NaN min`, `NaN followers`, ...); and `NaN`, `null` or `undefined` beside a meta line's separator
  (`Album • null`). "Infinity" alone, or beside a separator, is a title.
In catalogue content (text inside a row or card of a repeated family that is a click target or carries art) a bracketed loc key
counts only as the WHOLE text, and a missing argument or a leaked value only where a formatted value sits: a track row's
`NaN:NaN` duration and `NaN plays` count, a title "null" or "{intro}" does not. Grouped by (kind, the node's nearest keyed
pattern). FP class: a catalogue title that is nothing but a bracketed lowercase dotted word. Suppression: `Allow`.

**`key.hygiene`** (warn, level todo: never in `summary`). In-scope keys that break selectors, one finding
per (class, key family): a control character (the route host key `2\x1fhome\x1f`), a trailing `:` (`zune-home-scroll:`), a run
id (`#` + 3 or more digits), a tier, form or column-count word in the key's static words (`compact`..`huge4k`, `form`, `3col`,
`cols4`, `2up`: the owner rule; the words before the first name or entity, so `zune-cluster:1:Huge Form 2up` carries a name,
not a tier word), and the same key on two or more nodes that only `nth` tells apart. Not a duplicate: a copy nested in another
copy, a repeated family's rows keyed alike, and copies that each sit under a keyed ancestor of their own (`root=<that key>`
finds them). Suppression: `Allow`.

## Guides and intents

A theme describes what only it knows as data, through `IThemeLintGuide` (registered with `ThemeInspection.RegisterLintGuide`):

- `Edges(LintContext)`: `LintEdge`s for `edge.left` / `edge.right`. An edge with `Column: true` is the page column's ink line
  `align.inset` anchors on.
- `DesignedTopBleeds` (default: none): keys whose display type sits on its exact line flush with a clipping edge above it, by
  design; `text.clip` suppresses a cut at the top of text under them (above).
- `Policies(LintContext)` (default: none): `LintPolicy(Intent, Prefix, Reason, Value, Rule)`, intents for every node whose key
  or an ancestor's starts with `Prefix`: `TrimOk`, `NeverTrim`, `Hang` (Value DIP, negative = left), `Indent`, `Bleed`,
  `OffScaleOk`, `RepeatOk`, `Allow` (any finding of `Rule` whose members ALL lie under the prefix: a reserved slot is
  `Allow` for `space.dead` on the slot's key), `ItemPlate` (an items control whose items pad their content inside a plate
  that starts on the column: the `align.inset` column pass suppresses such a lead by intent). The reason must let a reviewer check it: name the board. A board draws one page:
  `LintContext.Route` (`home`, `album`) scopes a page's policies.
- `BoardScale` (default: none): `LintScaleStep(Name, Value, Reason)`, the steps the theme's boards space with beyond the shared
  tokens; the capture adds them to the snapshot's scale, so `space.scale` takes them as on the scale (a replay reads them back).

Precedence: guide intent, then baseline, then the rule's default. A matched intent makes a finding `suppressed` and counts
it in `suppressed.intent`; it never hides it from `outcomes=all`.

| Theme | Edges | Policies |
|---|---|---|
| Zune | `ZuneLintGuide`: titlebar.lead, band.first-pivot, page.column, page.title (`Column`); Small and Standard also band.last-action, page.column right, playbar.last-glyph | On Home only: `TrimOk` on `zune-home-pin:`, `zune-history:`, `zune-surface-shelf`, `zune-shelf-card:`, `zune-tile:`, `zune-cluster-row:`, `zune-chart:` (Home captions ellipsise on one line, Z-Home and Z-Home-Compact). Everywhere: `Hang` on `zune.detail.panorama` by the record's `PanoramaNudgeX` (Z-Album), on `zune-artist-name` by `ZuneArtistRules.NameNudge` (Z-Artist) and on `zs:title` by `ZuneSettingsRules.PanoramaBleed` (Z-Settings). `DesignedTopBleeds`: `zune.detail.panorama`, `zs:title`. `BoardScale`: 6, 10, 14, 18, 22 (the boards' 2-DIP steps to 24) |
| WinUI | `WinUiLintGuide`: page.title on the content inset (`Column`) | `Allow` for `align.inset` on `home:facet:words` (Home's facet words are a stock SelectorBar whose items pad their words 12 in, as W-Home draws them); `ItemPlate` on `hit:` (search hit rows, a ListView: W-Search draws the songs' art 8 right of "Songs") and `facets` (the search SelectorBar: W-Search draws "All" 12 right of "Results for") |
| Classic | no guide: `guide:false`, no edges, no intents; findings are reported, not fixed | |

The shell adds its own intents under every theme (a guide's follow them; `CorePolicies` in `Diagnostics.Inspect.Lint.Scene.cs`): `Allow`
for `type.floor` on `deck:winamp@` (the Winamp deck face is a scale model of the 275 x 116 Winamp window: its title bars, LCD title and status
letters are the skin's 6-8 DIP pixel type, never reading copy; the same title reads at full size beside it. B11, audit B8), and `Allow` for
`contrast.text` on `deco:` (a key that marks an illustration: a glyph standing in for art, such as an event's calendar where it has no photograph
or the concerts browse-all pictogram; never information). Key a decorative mark `deco:<what>` rather than baselining it. `Allow` for `type.floor`
and `TrimOk` on `deco:deck:` (a deck drawn as a tile of the players' list of pictures, `deco:deck:<picture>` in `CommonPlayerPictures.cs`: the
cassette's label and the reel's counter shrink with it, and the tile's name under it is the reading text). `TrimOk` on
`tab#` (the title-bar tabs cap their width and ellipsise the page title: Shell-Top and C-TitleBar draw nowrap + ellipsis).
`contrast.text` also skips a run passing under its nearest scroller's edge fade (inside the recorded feather, on an edge with content past it):
it is on its way out of view and is read once scrolled in (snapshot field `fadeBand`).

## Baselines (accepted findings)

`baseline=<file>`: JSON lines, one accepted finding each; `#` lines and blank lines are comments.

```json
{"fp":"align.inset|zune|home|zune-history:*|lead:+8","rule":"align.inset","reason":"history rows sit 8 in: the Zune home lane owns the fix","by":"agent","date":"2026-10-20"}
```

A finding whose `fp` matches is `suppressed` (`suppressedBy: baseline`, `reason` = the entry's reason, by and date), counted in
`suppressed.baseline` and listed with `outcomes=all`. `fp` and a non-empty `reason` are mandatory (the command fails
otherwise). An entry's rule is its `fp`'s first part: `baseline.considered` counts the entries whose rule ran, `matched` those
that met a finding, `duplicates` the entries whose `fp` an earlier one already holds. `matched` below `considered` means an
accepted finding no longer occurs (fixed, or off screen at this size). Never baseline an `error` without the owner, and never
use a baseline to hide a feature someone switched off.

## Saved snapshots and replay

`lint save=<file>` writes the snapshot the rules saw: window, theme, route, text source, the guide's edges, policies and top bleeds, the
theme's spacing scale, and every captured node with its rect, flags, scroll range, fades and motion, authored clip, the cut a
`root=` subtree started from (`seed`, `seedContent`, `seedShown`), declared layout, paint (with `visual`: a drawn visual kind beyond
a box, a text run or an image, such as `Path`, `ListRow`, an SDF `Arc`, a `BorderBrush` or an `Acrylic` material; a snapshot saved
before it was captured reads none), click identity and whether it drags,
and text run (with the ground the rendered frame put under it, and over a busy ground its worst ratio, so `contrast.text`
replays without pixels). Numbers are written at round-trip float precision. Derived fields (`on`, `covered`, `occluded`,
`family`, `cell`) are written for a reader and recomputed on replay. A Zune Home 400 snapshot is about 0.33 MB, a Classic or
WinUI Home at 1440 about 0.5-0.6 MB.

Since 10-24 it also keeps the player's phase and title (`playing`, `playingTitle`), whether the chrome is held (`chromeHeld`), the
floating card's reservation (`reserved`), the mirrored Huge edges (`mirrorEdges`) and per text run whether it is the app's copy and
its case transform (`copy`, `case`); the exiting runs `text.copies` reads are not saved.

`lint replay=<file>` runs the same pure rules on it: any scope, rules, baseline or `outcomes`; `frame=<png>` gives it the pixels of a
render of that frame. A replay of a live lint's
snapshot gives the same findings, fingerprints and counts (checked on the Zune album at 1440: 53 of 53). The reader is strict:
a file that is not a lint snapshot, is newer than the reader, has no window size, has no nodes (a missing, empty or non-array
`nodes`), a node without `p` or `r`, a rect that is not four finite numbers with w and h at or above 0, a parent that does not
come before its child, a field of the wrong type (`"size":"big"`), an unknown policy intent, a policy without a prefix and a
reason, or an edge without rule, id and expected fails with the node index and the field. Uses: validating a rule on pinned
pages while the branch moves (the six
reference mounts), showing a rule on a doctored copy (one node moved, one text replaced, a policy added) after a lane fixed
the real flaw, and auditing a page without mounting it. A replay needs **no mount**: the server routes `lint replay=` before
its mount check, so a fresh server can lint a saved page at once (`status` still reads `mounts:0`).

## Fix-hint rules (every `fix` line keeps them)

- Never shrink Zune display type to clear a trim, clip or cramped finding, even where a board draws it smaller: wrap, grow
  the box, bleed with a fade, or move the secondary content. Auto-fit (`TextEl.MinSize`) is the same shrink.
- Never add, remove or retime motion to clear a finding without the owner's OK.
- Never remove, hide or disable a feature, or drop content, to clear a finding or match a board.
- Classic findings are reported, not fixed, unless the owner asked for Classic work.
- Fix causes, not nodes: numbers come from the surface's tier record or the theme's roles, never a literal tuned to one size;
  never move a floor or widen an allowance to make a real finding go away.

## Validation (2026-10-20, the six reference mounts)

Zune Home 400 x 860 and 1440 x 960, Zune album al2 and artist ar2 at 1440 x 960, Classic and WinUI Home at 1440 x 960, each in
a fresh server, `lint min=warn` (warn+ = warn or error findings with outcome fail):

| Mount | Before: warn+ | Lane i3: gate / every level | Integrated: gate warn+ (summary) | Integrated: every level | review | suppressed.intent |
|---|---|---|---|---|---|---|
| Zune Home 400 | 19 | 0 / 5 | 0 | 5 (align.inset zune-history +8; key.hygiene x4) | 0 | 2 |
| Zune Home 1440 | 33 | 4 / 8 | 6 | 10 (key.hygiene x4) | 0 | 4 |
| Zune album 1440 | 66 | 10 / 12 | 9 | 11 (key.hygiene x2) | 1 | 1 |
| Zune artist 1440 | 33 | 7 / 9 | 8 | 10 (align.inset album art +8; key.hygiene) | 0 | 0 |
| Classic Home 1440 | 77 | 6 / 9 | 5 | 8 (key.hygiene x3) | 1 | 2 |
| WinUI Home 1440 | 85 | 4 / 7 | 3 | 6 (key.hygiene x3) | 0 | 1 |

"Integrated" is feat/inspect-p1 with feat/themes-p6 951f4af2 (`C:/WAVEE/scratch/inspect-p1/integration/final/six`); the
paragraph after the list says what changed between the two.

`key.hygiene` reports at warn (level todo), so the "every level" column counts its true keys: the route host key's control
character, `zune-home-scroll:`, `home:scroll:` and `facet:` with a trailing colon, and the form words in
`zune-home-daylist-form:*` and `tracks:standard:*`. No finding names a wholly off-screen node at `scope=screen` (0 of 330 across
both screen lints of every mount; before lane i3, 112 of 313 did), and across three scroll sweeps no member under 15 % visible
is judged (5 slivers before the viewport test). One flaw keeps one fingerprint: 0 screen-vs-content splits over three sweeps
(19 before). The real flaws the old lint missed or drowned are reported: the 0.71 DIP near-miss on the Zune Home chart caption
(below the fold at 400 x 860: `scope=content`, `root=zune-chart:top50 scope=content`, or scroll to it; one fingerprint
`text.trim|zune|home|zune-chart:*|near-miss` everywhere), the Zune Home 400 history inset (+8) and, below the fold, the release
and cluster rows (+8), the Zune artist album art inset (+8), the album title-baseline drift (`align.baseline`), the WinUI Home
wide zone's header sitting 4 lower in its zone (`scope=content`), the album's band-vs-list Shuffle and More, and one contrast
finding per token pair. Labels per finding (true / false / intended): `C:/WAVEE/scratch/inspect-p1/i3/r3/labels.txt`.

After the integration (feat/inspect-p1 with feat/themes-p6 951f4af2: busy grounds judged on the rendered pixels, the
designed top bleeds, the target hit rect), the album's panorama cut is a suppressed designed bleed. The busy-ground reviews
are gone where the frame could be read: those runs are judged on their pixels now (Zune Home 400: 5 reviews before, none after, every run passing). The new fails
are contrast over pictures: the Zune Home search hint's "ctrl f" over its pill (2.61 : 1) and "Pinned" over the wash (3.16),
the Zune artist crumb over the material bleed (an error, 3.67). Still 0 of 286 screen findings name a wholly off-screen
node, and the replay of each of the six snapshots gives the same findings, fingerprints and counts.

## Validation P2 (2026-10-21, lane LINT: text.duplicate, target.ink, space.dead, the align.inset column pass, the covered first edge, the board scale)

The six reference mounts above, each in a fresh server on feat/inspect-lint-p2, `lint min=info outcomes=all` live, `scope=content`,
and `replay=` of the live save: the replay gave the same findings, fingerprints and counts on all six. New findings at
`scope=screen` (all `todo`, so `summary` is unchanged on every mount):

| Mount | New findings (label) | Gone (label) |
|---|---|---|
| Zune Home 400 | `space.dead` art slot beside "Nothing playing" (true) | 6 `space.scale` on 10/14/22 (board steps) |
| Zune Home 1440 | `space.dead` art slot (true) | 9 `space.scale` on 10/14/22 |
| Zune album 1440 | `text.duplicate` "About the artist" heading and eyebrow; `align.inset` column +20, 3 leads of the about card under its art; `target.ink` `c.num`; `space.dead` art slot (all true) | 13 `space.scale` on 6/10/14/18/22 |
| Zune artist 1440 | `space.dead` art slot (true) | 6 `space.scale` on 6/10/14 |
| Classic Home 1440 | `align.inset` column +7 "Check again" (a link padded on no rest fill; true); `space.dead` art slot (true) | none |
| WinUI Home 1440 | the same two (true); the facet words +12 now measured and `suppressed` by the guide's `Allow` (intended, W-Home) | none |

At `scope=content` (below the fold) also: `text.duplicate` "Charts / Updated daily" as the Charts head and its first row (Zune Home
400 and 1440, Classic; true: the head repeats its first row's words), `align.inset` column +12 on the artist tour banner, +8 on
the artist's Merch shelf and +8 on Classic's Made-for-you cards (true). No old finding was lost: the only fingerprints gone are the
`space.scale` board steps (the guide declares them now).

Zune gallery (195 entries, `tools/themes/gallery.py`'s map, one fresh server each, live lint with `save=` then `replay=`): live and
replay agree on 185 of 195 entries on the dev build; 4 differ only in a `contrast.text` ratio on Z-Setup (4.47 against 4.45, the
same on the base build: P1's), 2 time out on the never-settling stage (Z-NowPlaying-Huge, -Huge4K), and 4 saved snapshots the strict
reader refused (Playlist-Page, Z-Frame-Panel, Z-Playlist-Owned-Followed.1/.2: a spring's negative width, an opacity of 1.0006; the
same on the base build). The capture now clamps both, and the 20 entries re-run live on the final build (Z-ReleaseNotes*, Z-Lyrics*,
Playlist-Page, Z-Frame-Panel*, Z-Playlist-Owned-Followed*) replay identically. Labels over the replay of the 193 readable snapshots
on the final build:

| Rule | Findings | True | False | Classes |
|---|---|---|---|---|
| `text.duplicate` | 11 | 11 | 0 | "About the artist" (7 album entries), the show page's "continue" heading and hero eyebrow (4) |
| `target.ink` | 24 | 24 | 0 | the list header's `c.num` (every song list) |
| `space.dead` | 140 | 140 | 0 | the play bar's empty art slot wherever nothing plays |
| `align.inset` column | 26 | 25 | 1 | the about card (+20), episode titles 8 right of their descriptions, the transcript (+22), links and text buttons padded on no rest fill (settings, feedback, the crash report), playlist and cluster rows 8 in; false: an unselected segment of a segmented control (Z-Settings-Sections-Huge, +12) |
| `edge.left` | 0 | | | the old false positive (`Z-Overlays-Compact.1`/`.2`, +313.6) is gone: the covered first pivot leaves the edge unchecked |

None is promoted: `text.duplicate` and `target.ink` are 35 of 35 true but each rests on one or two flaws seen on one theme's
gallery; the column pass has a known false class. Labels, crops and transcripts: `C:/WAVEE/scratch/inspect-p2/lint`
(`labels-gallery.txt`, `labels-six-screen.txt`, `labels-six-content.txt`, `final2/`, `gal-dev/`, `crops/`).

**After review** (same day). The review ran the rules outside that set and found four holes; each is fixed and re-run:
- the column pass reported WinUI Search's SelectorBar "All" (+12) and its hit rows' art (+8), both drawn so by W-Search: WinUI's
  guide now declares `ItemPlate` on `hit:` and `facets` and they are `suppressed` (intended). Its card grids are not declared:
  W-Search and W-Artist draw the cards flush, so their +8 stays a true finding;
- the column pass skipped Classic's heading accent bar (3 x 14) as a line and measured "Genres" at +7: an upright bar that marks
  no click target now leads (the nav's selection bar beside its item still does not);
- `text.duplicate` took two copies that are direct children of one stack for repeated structure (both child paths empty): a
  doctored album snapshot with the bio set to "30M Monthly listeners" now reports the pair;
- `target.ink` let any image, gradient or visual covering a quarter of a target excuse it, a page backdrop included: the content
  must now fit the target's group. A doctored artist snapshot with the band's shuffle stripped of ink now reports it, and five
  playlist entries newly report `c.num`, which the playlist wash had hidden (true).

The replay of all 240 readable snapshots (the gallery, the six, the review's probes and doctored saves) on the fixed build against
the previous one changes exactly those findings; no true finding is lost. Fifteen mounts (the six, WinUI Search, album, artist and
Liked, Classic Search scrolled, album and artist, Zune Liked and Search at 1440), each in a fresh server, replay identically. Labels
of the gallery at `scope=content` (replays): `text.duplicate` 58 true (adds each storage section head repeated by its own row
label, "Metadata cache" and "factory reset", and the compact album's "About the artist" head and eyebrow), `target.ink` 29 true,
`space.dead` 141 true, column pass 63 true and 2 false (the segmented control again; adds the "Privacy policy" link on Z-Setup
and the report dialog's "Report preview" fold button, both padded on no rest fill). On the probes: WinUI card grids +8 and
"Show all 2 albums" +7 (true against W-Search and W-Artist), Classic's album avatar stack +6 and its video card +8 under the
track rows (true). Files: `fix/` (`diff4.txt`, `labels-gallery-content.txt`, `labels-probes.txt`, `live4/`, `crops/`).

## Validation A1 (2026-10-24, lane A1: glyph ink, the gate, picture rules, fingerprints)

The six reference mounts again, from a reduced sweep on fix/audit-a1-gate (`goto`, `frames 30`, `lint min=warn`, one server per
theme x size x kind; the artist is ar3, the sweep's): counts from `fails` (every fail, whatever is listed).

| Mount | gate warn+ | every level warn+ | review | suppressed.intent |
|---|---|---|---|---|
| Zune Home 400 | 0 | 5 | 0 | 2 |
| Zune Home 1440 | 3 | 10 | 0 | 4 |
| Zune album al2 1440 | 3 | 14 | 1 | 0 |
| Zune artist ar3 1440 | 4 | 9 | 0 | 0 |
| Classic Home 1440 | 1 | 9 | 1 | 2 |
| WinUI Home 1440 | 0 | 7 | 0 | 2 |

The gate warns fell with D5 (the above-Compact target floor is `todo`): over the sweep's 198 lints (3 themes x {400x860,
1440x960} dark, 1440x960 light, every route) the gate warn fails went from 890 to 242, and `target.size`'s 665 findings from 331
fingerprints to 83 (chrome as `shell`, a target family as `*`). The errors left are the same as before, bar three line-box clips
glyph ink clears (Zune What's new at every size, Zune Albums "Alex Rivers" at 1440 and 4K, Classic and WinUI Recents "Jul"), and
the picture rules report nothing on it. They fire where they should: `video=fullscreen` (blank), WinUI `video=floating` (the
unpainted band under the mini player, dark and light), `state kind=loading` at Zune 400 (the omni flyout left open).

## Validation A3 (2026-10-24, lane A3: the blind-spot rules)

The audit's sweep routes (22) x 3 themes x {400x860, 1440x960} dark, plus the same at 2560x1440 and 3840x2160 (264 lints; `goto`,
`frames 30`, `lint min=info limit=50 save=`, `render` per page; scratch/a3/sweep). Every hit's render was looked at.

| Rule | Source case caught | Hits 400+1440 | Hits 2560+3840 | False | Level |
|---|---|---|---|---|---|
| `text.ruled` | Zune pl0 editor underline | 1 | 2 | 0 (13 before the one-plane rule) | gate |
| `type.voice` | Classic show "continue"; Zune History | 11 | 20 | 0 | gate |
| `edge.gutter` | Zune episode 400 | 11 | 71 | 0 (Zune Huge4K hits are against the 720 column D3 replaces) | todo |
| `overlay.translucent` | Zune suggestions, notifications | 1 | 0 | 0 | todo (WinUI's Acrylic flyouts unsampled) |
| `space.huge` | Zune 4K column, Zune settings | - | 52 | 17 (Classic's capped columns: its shipped design) | todo |
| `stage.overlap`, `text.copies`, `overlay.narrow`, `edge.huge`, `state.rest`, `playing.status`, `control.required`, `edge.window`, `picture.text` | each its own (above) | 0 | 0 | 0 | todo (no sweep hit to judge) |

The gate rules' counts did not move over the 132 lints at 400 and 1440 against the audit's sweep, bar what A1 and C0 changed
(`duplicate.action` 34 = 34: Zune's band Shuffle still pairs with the song list's; the nav pane's "+" no longer pairs with a show's
Follow "+": a verb outside the content card acts on the window).

## Known limits

- A snapshot saved before glyph ink was captured (and the headless model) falls back to the 1.2 em ink guess: reviews only.
- `align.baseline` compares line-box tops (review only) until the engine reports first baselines.
- `space.scale` knows the token scale and the steps a guide declares (`BoardScale`: Zune's 6, 10, 14, 18, 22); WinUI and Classic
  declare none, so a board value of theirs reports as info.
- The `align.inset` column pass cannot see a segmented control's unselected segment as a control: its words are padded inside
  a pill only the selection draws, and the pass reports them (+12 on Z-Settings-Sections-Huge).
- The column pass measures a column against its own leftmost lead: when every child of a column sits off the page column, nothing
  says so. Zune Liked's chip row ("all" at 53 against the page's 48, +5) is in a horizontal scroller the region pass skips, and
  its column (the chip bar, the unavailable bar, the list header) leads with the chip itself, since the header's `c.num` draws
  nothing and its next lead, the title, sits at 152.
- `ItemPlate` is declared per key prefix; a WinUI items control whose board pads its items but that no prefix names still reports.
- `text.duplicate` cannot tell a label from content by its words: two copies both in click targets are content and not judged, so a
  label repeated inside one card (an eyebrow and a title in the same link) goes unreported.
- Contrast reads one rendered frame: over art the ground is the frame's pixels at their p90 worst, so the fake decoder's
  gradients stand in for photographs unless the mount says `images=real`; under `root=` the plates outside the subtree are
  not seen.
- Occlusion knows opaque FILLS painted later (a menu's plate, a dialog's card); an image or a translucent overlay painted over
  a node does not take it off the screen.
- `crossing` lints the settled scene without reading a frame: its `contrast.text` and picture rules check nothing (`checked`
  0); its head names the devices it ran on.
- `picture.unpainted` judges bands under scrollers only; text that never reached the screen is `picture.text`'s (todo), and a
  region the page leaves unpainted elsewhere is for the eyes. A designed reservation is known only from the active theme's
  declared `PanelPolicy.Pip`: a theme that declares the wrong one (pre-C0 WinUI) passes.
