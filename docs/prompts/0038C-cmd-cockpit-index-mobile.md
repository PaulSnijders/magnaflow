---
title: "Cockpit: index on a phone shows Project, Status and Latest only"
status: done
created: 2026-12-03
attempts: 1
---

## Context

Follow-up to `0038` and `0038B` (read both rsts). On a phone-sized
window the index's fixed columns (Status 6rem, six counts of at least
1.9rem, Watcher 4.9rem, all with `table-layout: fixed`) take the whole
width, so Project and Latest shrink to nothing: no name, no link,
nothing to tap. The spec (`docs/specs/cockpit/index.md`, "Projects
table", updated with this cmd) now says: below 700 px only Project,
Status and Latest; fits a 360 px phone; Project and Latest never
collapse.

All work is in `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/`
(`style.css`, and `pages/index.js` only if a class is needed).

## Task

1. Add `@media (max-width: 699px)` for `table.projects-table`: hide the
   six count columns and Watcher (`th` and `td`, e.g. by a class such
   as `.col-wide` on those cells, `display: none`). Hidden cells in a
   fixed-layout table must not keep their width: check that the
   remaining columns really take the full width (if `display: none`
   on cells leaves gaps, use `<colgroup>`/`<col>` with the same class).
2. In that query, Status stays narrow (about 5.5rem); Project and
   Latest share the rest. Give Project a fixed share (e.g. 40% of the
   table) so neither can be squeezed out; both keep their two lines and
   ellipsis.
3. From 700 px up nothing changes: all columns as after `0038B`. The
   0038B inline count widths stay.
4. Keyboard navigation and focus are unaffected (the project link is in
   the Project column, which is always visible); the empty-state row's
   `colspan` may stay at the full count.

## Must not change

- No server or API change; the project page and other pages untouched.
- The header behaviour from `0038B`.

## Verify

- `WwwrootReferencesTests` and `StaticFilesCacheTests` stay green.
- Check in a headless browser if available, else leave to the human:
  at 360 px and at 600 px only Project, Status, Latest, no horizontal
  scroll, project name and Latest id readable and tappable; at 700 px
  and wider the full table as before.
