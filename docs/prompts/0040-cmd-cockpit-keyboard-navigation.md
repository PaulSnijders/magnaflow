---
title: "Cockpit: arrow-key navigation on every page"
status: done
created: 2026-12-04
attempts: 1
---

## Context

The user wants to drive the whole cockpit from the keyboard: arrows to
move to things, Enter or Space to act. Only the index has arrow keys
today (0038, `onIndexKeyDown` in `assets/pages/index.js`). Every
control is already a native link, button, select, input or `<summary>`
(no clickable divs), so Tab and Enter already work; what is missing is
the arrow model, a visible focus, and safety on selects.

The spec was edited ahead of this cmd and is the work order:

- `docs/specs/cockpit/index.md#keyboard` — rewritten: the model for
  every page, plus the index's own rows.
- `docs/specs/concepts/design.md#shared-conventions` — one bullet
  pointing at it.

The commit that added this cmd shows exactly what changed. All work is
in `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/`.

## Task

### 1. One shared module: `assets/keynav.js`

An ES module that installs one `keydown` listener on `document` when
imported (guard against installing twice). Every page module in
`assets/pages/` imports it for its side effect
(`import "../keynav.js";`). It exports nothing the pages need; export
the pure helpers only if that makes the file clearer.

Keep it small and explicit, one handler with a few helpers. Suggested
shape:

- **Scope**: the open `dialog[open]` if there is one, else `document`.
- **Controls**: `a[href], button, select, input, textarea, summary,
  [tabindex]:not([tabindex="-1"])` inside the scope that are enabled,
  not `type="hidden"`, and rendered (`getClientRects().length > 0` —
  this also drops content of a closed `<details>` and the hidden file
  input). Skip anything inside a `[data-nav-skip]` element.
- **Row of a control**: `control.closest("[data-nav-row], tr, li")`
  limited to the scope; without one, the control is its own row.
  Rows are ordered by their first control in document order. A row
  element marked `data-nav-late` is moved after the other rows of its
  `.card` (only "+ Add project" on the index uses it).
- **Up/Down** (no modifiers): from a focused control, focus the first
  control of the previous/next row. No wrap: at the ends do nothing
  and do not `preventDefault`, so the page scrolls. With nothing
  focused (`document.activeElement` is `body` or `null`): if the
  remembered control (see Escape) is still connected and in the
  viewport, continue from it; else Down → first row whose first
  control is in the viewport below the sticky header and summary bar,
  Up → the last such row; no row in view → do nothing (native scroll).
  The header nav and the summary bar never qualify as "in view" for
  this entry rule; they are reached by Up from the top row.
- **Left/Right** (no modifiers): previous/next control in the same row,
  no wrap.
- **Text fields** (`input` other than button-like types, `textarea`,
  contenteditable): ignore all four arrows and Space; leave them to
  the caret.
- **Select**: Up/Down/Left/Right are handled as above and always
  `preventDefault`, so Chrome/Edge never change the value (and never
  fire `change`) — this is what makes the branch select
  (`#branch-select`, `project.js`) and the project switcher
  (`.sb-switcher`, `ui.js`) safe. Alt+Down and Space are left native
  (they open the list).
- **Space on `a[href]`**: `preventDefault()` and `click()`. Leave
  Space and Enter on buttons and `<summary>` native; never call
  `click()` on those yourself (that double-fires).
- **Escape**: inside an open dialog leave it native (it closes the
  dialog). Elsewhere, when a control or text field has focus: remember
  it, then `blur()` it.
- **Focusing**: `el.focus({ preventScroll: true })` then
  `el.scrollIntoView({ block: "nearest" })`, with CSS
  `scroll-margin-top` (or `scroll-padding-top` on `html`) large enough
  that the sticky header/summary bar (`style.css`, `position: sticky`)
  never covers the focused row. `preventDefault` only for a key you
  handled.

### 2. Rows on each page (`data-nav-row`, `data-nav-skip`)

`tr` and `li` are rows without marking. Add `data-nav-row` where
controls sit side by side outside a `tr`/`li`. Known places — check
each page in the browser and mark any other line of side-by-side
controls by the same rule:

- The header `<nav>` in all seven `.html` files.
- The summary bar root (`.summary-bar`, `ui.js`).
- Card header button groups (`span.row-inline` in a card header), e.g.
  the Run card's Start all/Stop all, the Git card's select/↻/Pull, the
  Watcher card's toggle, the action row (Check now, New draft).
- Forms that are one line of field + button (`#commit-all-form`,
  `#chat-form`) and the dialog's tab buttons (`.segmented`).
- "+ Add project" on the index: `data-nav-late` on its row, so it stays
  last after the projects as the spec says.

Add `data-nav-skip` to the `Markdown` component's root (`ui.js`), so
links in rendered markdown are not rows. Log blocks' Pretty JSON lines
(`details.json-line > summary`) stay rows.

### 3. Index: replace the old handler

Remove `onIndexKeyDown` and its `useEffect` registration from
`assets/pages/index.js`; the shared module covers it. The project row
already holds two controls (project link, Latest id link), so Left/Right
moves between them. Keep the existing row highlight CSS but generalise
it (next step).

### 4. Visible focus (`assets/style.css`)

- One `:focus-visible` ring for every control kind (links, buttons,
  selects, summaries, text fields), in the accent colour of the theme,
  not removed anywhere by `outline: none` without a replacement. The
  index's current `a.project-link:focus { outline: none }` becomes the
  shared rule.
- Row highlight `:has(:focus-visible)` for `tr`, `li` and
  `[data-nav-row]` (same tint the index uses today,
  `rgba(255, 140, 26, 0.12)`). The mouse shows neither (that is what
  `:focus-visible` gives; check a click on a button does not leave a
  ring in Chrome).

### 5. Dialog focus return (`Dialog` in `assets/ui.js`)

On open, remember `document.activeElement`; on close, if focus is on
`body` (or inside the closed dialog), focus the remembered element when
it is still connected. Escape stays the native `cancel`.

## Must not change

- No API, server, SSE or C# change. No change to Ctrl+Enter / Ctrl+S
  handlers, to Tab order, or to what any button does.
- No npm, no build step, no CDN, no new dependency. `keynav.js` is a
  plain ES module next to `ui.js`.
- The branch select still switches on `change` (0038); it is only the
  arrows that must no longer produce a `change`.

## Failure modes to check by hand

The cockpit has no JS test runner, so these are the run's own browser
checks (Chrome or Edge on Windows, via a local `dotnet run` of the
cockpit against this repo) and are listed in the rst:

- Arrow over `#branch-select` and the project switcher: no switch, no
  navigation. Space opens the list.
- Down through the project page reaches every card's controls and stops
  at the end without wrapping; focus is never hidden under the sticky
  bar.
- A live refetch (touch a lane file) keeps focus on the same control.
- Command page with a long report: with nothing focused and no row in
  view, Down scrolls; links inside the markdown are skipped by arrows
  but reachable by Tab.
- In the chat textarea, the scratchpad note and the config editor,
  arrows move the caret; Escape leaves, then Down continues from there.
- Add project dialog: arrows stay inside it, Left/Right switch between
  the Existing/New tab buttons, folders in Browse are rows; Escape
  closes it and focus is back on "+ Add project".
- Space on a link opens it once; Space on a button presses it once.

## Verify

- `dotnet build` and `dotnet test tools/mf-cockpit/MfCockpit.slnx`
  green; `WwwrootReferencesTests` and `StaticFilesCacheTests` cover the
  new `assets/keynav.js` reference (extend them if they list assets
  explicitly).
- The checks above, reported in the rst with what was and was not
  checked.
- After the run, the human checks the live cockpit once the worker has
  self-updated: index, project page (lane Make ready, Run, Git, Actions
  log toggles), command page, specs, scratchpad, config and chat — by
  keyboard only.

## Not in scope

- Single-key shortcuts (`g p`, `?` help overlay): not asked; the arrow
  model comes first.
- Home/End/PageUp jumps and keeping the column on Up/Down: KISS, first
  control of the row is enough for now.
- Mobile/touch: the keyboard model is desktop-only and changes nothing
  for touch.
