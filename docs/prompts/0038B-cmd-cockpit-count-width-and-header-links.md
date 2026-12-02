---
title: "Cockpit: counts never truncated, white header links on narrow screens"
status: done
created: 2026-12-02
attempts: 1
---

## Context

Follow-up to `0038-cmd-cockpit-compact-index-and-project.md` (read its
rst). Two small visual fixes, both in
`tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/`.

## Task

1. **Counts never truncated** (`docs/specs/cockpit/index.md`, "Counts",
   updated with this cmd). Today `.projects-table .cell-count` has a
   fixed `width: 1.9rem` and inherits `overflow: hidden;
   text-overflow: ellipsis` from `.projects-table td`, so a Done count of
   `312` shows as `3…`. Make every count column as wide as the largest
   number in it, at any number of digits (1 000 000 too), and never
   ellipsize a count cell. The table keeps `table-layout: fixed`, so
   the simple route is: per count column, set the `<th>`'s width inline
   from the longest number in that column (in `ch` plus padding, with
   the current 1.9rem as the minimum), and give `.cell-count` cells
   `text-overflow: clip`. Any equally simple route is fine. Project and
   Latest keep taking the remaining width with their ellipsis.
2. **Header links white below 800 px** (`style.css`). When the header
   wraps, the nav links (Overview, Specs, Config, Scratchpad, Chat) land
   on the orange lava of the banner and disappear. Add
   `@media (max-width: 800px)`: `header.cockpit-header nav a` uses
   `var(--text)` with the same dark `text-shadow` the `h1` has; hover
   keeps `var(--lava-bright)`. The header is shared, so this holds on
   every page, which is intended. Pure styling, no spec change.

## Must not change

- No server or API change; no change to the project page's tables.
- The 600 px no-horizontal-scroll target of the index stays.

## Verify

- `WwwrootReferencesTests` and `StaticFilesCacheTests` stay green.
- Human, in the browser after the worker self-updated: a project with a
  three- or four-digit Done count shows it in full on the index; the
  index at 600 px still has no horizontal scroll; below 800 px the
  header nav links are white on every page, above 800 px unchanged.
