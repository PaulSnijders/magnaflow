---
title: "Cockpit: the Actions card stands beside the Run card on the project page"
cmd: 0056-cmd-cockpit-actions-beside-run.md
done: 2026-12-14
summary: On the project page the Actions card now stands to the right of the Run card in windows 1200px and wider, and directly under it in narrower ones. Nothing to do once the worker self-update has rolled out, except the by-hand check in the browser.
---

# What was done

- `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/pages/project.js`, `Page`:
  `RunCard` and `ActionsCard` now render inside `<div class="run-actions">`, directly after
  `CheckNow`. `ActionsCard` is gone from the end of `<main>`. The comment above `Page` now
  describes the new card order. Nothing inside either card changed.
- `.../wwwroot/assets/style.css`: a new `.run-actions` rule placed just before `.card h2`.
  - Below 1200px it is a single-column grid (`minmax(0, 1fr)`).
  - From `@media (min-width: 1200px)` it has two columns
    (`minmax(0, 1fr) minmax(0, 1fr)`), with `column-gap: 1.25rem` (the same as the gap between
    cards) and `align-items: start`.
  - In the wide layout, `.run-actions > :only-child` spans `1 / -1`.
- No spec edit: `docs/specs/cockpit/project.md` had already been edited ahead and matches the
  code.

# Decisions taken while implementing

- **No doubled margin.** Each card keeps its own `margin-bottom: 1.25rem`, and the grid has no
  row gap and no margin of its own.
  - Stacked: the spacing is the same as before.
  - Side by side: each grid cell includes its card's bottom margin, so the Lane starts one
    card gap below the taller card.
  - Neither card shown (both return `null`, for example before loading): the wrapper is an
  empty grid that takes no space. No `:empty` rule is needed.
- **`:only-child` only in the wide media query.** Below 1200px there is a single column anyway.
- **Log tail overflow.** `minmax(0, …)` columns allow the existing
  `.table-wrap { overflow-x: auto }` (actions) and `pre { overflow-x: auto }` (run log) to
  scroll inside their column.
- **Keyboard.** `keynav.js` is untouched. The DOM order is Run then Actions, which is the
  reading order the spec asks for.

# Verification

- `node scripts/spec_lint.mjs`: 0 problems.
- `dotnet build MfCockpit.slnx`: 0 errors.
- `dotnet test`: 739 passed, 0 failed.
- **Not done:** the by-hand browser check from the cmd's Verify section. It waits for the live
  worker's self-update. Still to check there:
  - At a wide window, Actions stands to the right of Run, and the Lane starts below the taller
    of the two.
  - Under 1200px, Actions sits under Run.
  - A project without `actions.yml` shows Run at full width.
  - The arrow keys go from the last Run row to the first Actions row.
  - An expanded action log tail scrolls horizontally inside its column.

  The last point is the one I am least sure of. The log tail `pre` sits in a table cell, so the
  table grows and `.table-wrap` scrolls the whole table, not only the `pre`. It still stays
  within the column.

## Self-answered questions

- How do you stop the cards' vertical margin from doubling up inside the wrapper? The cards
  keep their margin-bottom, and the wrapper gets no row gap and no margin (see above).
- What happens when neither card renders? The empty grid has zero height, so no special case
  is needed.
- Should the `:only-child` full-width rule apply at all widths? Only in the ≥1200px media
  query, because below that the grid already has one column.
- Does `keynav.js` need a change for the new layout? No. It reads rows in DOM order, which is
  Run then Actions, the order the spec asks for.
