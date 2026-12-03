---
title: "Cockpit: index on a phone shows Project, Status and Latest only"
cmd: 0038C-cmd-cockpit-index-mobile.md
done: 2026-12-03
summary: Below 700 px the index shows only Project, Status and Latest, so it fits a 360 px phone; from 700 px up the table is unchanged. Nothing to do beyond a quick look on a real phone.
---

# Result

## What changed

- `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/style.css`: one
  `@media (max-width: 699px)` block after the `.projects-table` rules:
  - `.cell-count` and `.cell-watcher` (both `th` and `td`) get `display: none`
  - `.cell-status` is 5.5rem wide
  - `.cell-project` is 40% wide; Latest has no width, so it takes the rest
- `pages/index.js` is unchanged. The cells already had the classes the
  query needs.
- No spec edit. `docs/specs/cockpit/index.md` "Projects table" already
  describes this behaviour (it was updated with the cmd), and its technical
  notes say nothing about breakpoints or column widths.

## Verification

- `dotnet test` in `tools/mf-cockpit`: 465 passed. This includes
  `WwwrootReferencesTests` and `StaticFilesCacheTests`.
- Headless Chromium: I checked a static copy of the table markup (copied
  from `index.js`, including the inline count widths) against the real
  `style.css`, not the running cockpit.
  - 360 px: I loaded the page in a 360 px iframe, because a headless window
    can't be narrower than 500 px. Project 131 px, Status 83 px, Latest
    114 px; the table is 328 px and `scrollWidth` equals the viewport.
  - 600 px and 699 px: only the same three columns. Their widths add up to
    the full table width, so `display: none` leaves no gaps and no
    `<colgroup>` is needed.
  - 700 px and 1000 px: all ten columns as before. The 0038B inline count
    widths still apply.
  - In the 360 px screenshot the project name and the Latest id are readable
    and end in `…` when too long. Tapping on a real touch device was not
    tested.

## Self-answered questions

- **New `.col-wide` class or existing classes?** Existing ones.
  `.cell-count` and `.cell-watcher` already mark exactly the hidden cells,
  so `index.js` stays as it is.
- **Exact sizes?** Status 5.5rem and Project 40%, the values the cmd
  suggests. Latest gets whatever is left.
- **Empty-state `colspan`?** It stays at 10, as the cmd allows.
- **Spec update needed?** No. The spec already describes the behaviour.

## Uncertain / skipped

- Not checked on a real phone or in the running cockpit with live data. The
  check used a static copy of the markup.
- At 360 px Latest is about 114 px wide, so a long id such as
  `0038C-cockpit-index-mobile` shows only its first part followed by `…`.
  This is readable and tappable, and the full id is in the `title`. If more
  of the id should show, lowering Project from 40% would help.
