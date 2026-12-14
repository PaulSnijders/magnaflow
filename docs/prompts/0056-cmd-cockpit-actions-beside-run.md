---
title: "Cockpit: the Actions card stands beside the Run card on the project page"
status: done
created: 2026-12-14
specs:
  - docs/specs/cockpit/project.md
attempts: 1
---

## Context

On the project page the Actions card is the last card, below Lane, Git
and Watcher. For a project like the-thing, whose actions (prepare,
go-live, rollback, gates) move the services in the Run card, that means
scrolling past the whole page to press them. The page is up to 1600px
wide and the Run card uses only a fraction of that width.

The spec is edited ahead: `docs/specs/cockpit/project.md`, the
paragraph below the intro (layout of Run and Actions) and the first
lines of `## Actions`.

## Task

1. `wwwroot/assets/pages/project.js`, `Page`: render `RunCard` and
   `ActionsCard` together in one wrapper element (e.g.
   `<div class="run-actions">`) directly after `CheckNow`, in that
   order; remove `ActionsCard` from the end. Update the comment above
   `Page` that describes the card order.
2. `wwwroot/assets/style.css`: the wrapper is a two-column grid
   (`grid-template-columns: minmax(0, 1fr) minmax(0, 1fr)`,
   `align-items: start`, gap as between cards) from a viewport of
   1200px; below that a single column, Actions under Run. When only one
   of the two cards renders (no `run:`/`run.stable`, or no
   `actions.yml`, or not loaded yet), that card spans the full width
   (e.g. `:only-child { grid-column: 1 / -1; }`). The cards' own
   vertical margin must not double up inside the wrapper.
3. Nothing inside either card changes: rows, buttons, log tails,
   errors, ids.

## Must not change

- The API, the SSE handling and the refetch of either card.
- Every other card and its order (Lane, New draft, Git, Watcher).
- The keyboard model: `keynav.js` reads rows in DOM order, and DOM
  order Run → Actions is the intended reading order. Do not add
  left/right column navigation.

## Verify

- `node scripts/spec_lint.mjs` green; cockpit solution builds and its
  tests are green.
- By hand, after the worker self-update rolled out on the live machine
  (no install from the run): on `project.html?p=the-thing` at a wide
  window the Actions card stands to the right of Run and the Lane
  starts directly below the taller of the two; at a window under
  1200px Actions sits under Run; a project without `actions.yml` shows
  Run at full width; the arrow keys go from the last Run row to the
  first Actions row; an expanded action log tail scrolls horizontally
  inside its column instead of widening the page.

## Not in scope

- A compact button row in the Run card header: rejected, it would put
  the same Run button in two places.
- Shortening or truncating action descriptions: in a half-width column
  they wrap, which is fine.
