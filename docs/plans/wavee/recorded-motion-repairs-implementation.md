# Wavee motion repairs

Treat the three November 30 recordings as the acceptance cases. Compare presented bounds at an 8.33 ms inspector step and inspect the same transitions in screenshots. The recorded baseline and its frame strips are in the local motion audit.

## Classic title bar

```text
[Pane] [Back, Forward, tabs, +] [caption drag area] [Search] [Profile] [captions]
       |     flexible lane with a scroll viewport       |
```

Price the search field against the width needed for one readable tab. Give the tab lane the remaining space and scroll its excess. Keep Search and Profile anchored to the trailing controls. Report the occupied tab island to the native caption hit test so the unused lane remains draggable. Keep the plus visible and draw the underline inside the selected text tab so they travel together. Test tab add, close, title changes, focus, many tabs, resize, and alternate themes.

```csharp
float searchTabWidth = MathF.Max(b.TabMinW, b.TabViewportMinW);
float searchLane = width - fixedBudget - searchTabWidth;
```

## Measured shelves

Use the same presented card width for both card content and virtual cell pitch. Preserve that geometry on the first frame of a dock resize and retarget it on reversal. Keep the renderer, pager, keyboard focus, and scroll extent on the same fit. When the number of columns changes, retain the page that contains the previous page's first card. Reproduce the three-video Classic album with Lyrics open, close, and rapid reversal. Check a narrow paged case and a WinUI comparison.

```csharp
layout.HoldColumns(perPageColumns, cardW);
FillRowGeometry fit = _measured && _layout is { HeldColumns: > 0 } measured ? measured.Geometry : default;
```

## WinUI artist pages

Keep the page anchored during navigation and let its contents carry the entrance. Restore scroll for Back and Forward. Establish a new scroll visit on direct navigation. Give the artist name a stable baseline through dock resizing, coordinate overview columns with the dock, and avoid swapping a placeholder into separate live copy and photo flashes. Verify a warm linked artist, cold artist, artist-to-artist visit, Back, long section jumps, and Queue docking.

```csharp
n.Current = r.Kind == RouteKind.Artist ? r with { ArtistVisit = ++n.ArtistVisits } : r;
```

## Home

Resolve section titles from the formatted feed model. Keep the cards already shown on Home if a section endpoint fails or produces an inconsistent empty first page. Preserve the visible content anchor across layout changes caused by sidebars. Keep full-page grids from double-painting during See all and Back. Verify cold, empty, degraded, and populated sections and compact-to-wide reflow.

## Performance and verification

The track table shares one equality-gated pending-row calculation across its visible templates. This targets repeated row invalidations after metadata refresh. The recorded High School Musical capture spike coincided with snapshot capacity growth. The SHAUN log identifies layout effects as the expensive stage.

Run the C# parser and `git diff --check` across both worktrees. Runtime acceptance calls for a later Debug build and the recording reproductions in the inspector, with full and reduced motion. Check the 1100 DIP Classic tab cycle and the 1070 DIP same-tab title change, the seeded three-video shelf at 1536 DIP, the WinUI artist dock at 1480 DIP, and Home with both rails and the live fixture.
