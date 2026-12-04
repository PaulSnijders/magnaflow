---
title: "Cockpit: arrow-key navigation on every page"
cmd: 0040-cmd-cockpit-keyboard-navigation.md
done: 2026-12-04
summary: Every cockpit page now has arrow-key navigation by rows (shared assets/keynav.js), a visible focus ring with row tint, arrow-safe selects and dialog focus return. Checked in headless Chromium on Linux, not Chrome/Edge on Windows — please do the keyboard-only pass on the live cockpit.
---

# Result

## What changed

- **`assets/keynav.js`** (new, side-effect ES module, ~140 lines): one `document`
  keydown listener, guarded by a `window.__mfKeynavInstalled` flag. Helpers
  `scope / controls / rowOf / rows / inView / focusEl`, one handler `onKeyDown`.
  Implements the model in `docs/specs/cockpit/index.md#keyboard` as the cmd
  described. Every page module imports it (`import "../keynav.js";`, after the
  `app.js` import).
- **Rows marked** (`data-nav-row`):
  - the header `<nav>` and the header `<h1 id="breadcrumb">` in all seven `.html`
    files (index has no `#breadcrumb`, only the nav)
  - `.summary-bar` (`ui.js`)
  - project page:
    - `.action-row` (Check now, New draft)
    - the Watcher and Git card header `span.row-inline`, and the third card header
      group at about line 356
    - `#commit-all-form`
    - `.run-service-header` (a whole service line: link + Log/Start/Stop/Restart/Promote).
      I marked the header line, not its inner `span.row-inline`, so the service URL
      link is in the same row as its buttons.
  - scratchpad: the card header `span.row-inline` (the file rows are `<li>`)
  - config: the `#config-disk-note` banner (Reload / Overwrite side by side)
  - chat: `#chat-form`
  - specs: `h2#breadcrumbs` (the crumb links)
  - Add project dialog:
    - `.segmented`
    - `.browse-path-row` (Path + Browse…)
    - `.browse-toolbar` (Up + roots)
    - `.dialog-footer` (Cancel / Add)
  - index: "+ Add project" span has `data-nav-row data-nav-late`.
- **`data-nav-skip`** on the `Markdown` component root (`ui.js`). This covers command
  page lane files, the specs view and the chat agent messages.
- **Index**: `onIndexKeyDown` and its `useEffect` registration removed.
- **`style.css`**:
  - The old index rules (`tr:focus-within` tint, `a.project-link:focus { outline:none }`,
    underline) are replaced by shared rules: one
    `:is(a, button, select, input, textarea, summary, [tabindex]):focus-visible` ring
    (2px `--lava-bright`, offset 2px), and the row tint `rgba(255,140,26,0.12)` for
    `tr:has(:focus-visible) > td`, `li:has(…)` and `[data-nav-row]:has(…)`.
  - `scroll-margin-top: calc(var(--summary-bar-h) + 0.5rem)` on the same controls.
  - No other `outline: none` existed.
- **`Dialog` (`ui.js`)**: remembers `document.activeElement` before `showModal()`. On
  `close` it calls the owner's `onClose`, then in the next animation frame refocuses
  the opener if focus is on `body`/null or inside the dialog and the opener is still
  connected.
- **Tests**: `StaticFilesCacheTests` gets `/assets/keynav.js`.
  `WwwrootReferencesTests` already resolves bare `import "…"` (its `BareImport`
  regex), so the new imports are covered without a change.
- **Spec**: one paragraph in `docs/specs/cockpit/index.md#keyboard` naming
  `assets/keynav.js` and the three markers. The Help text was already written ahead.

## Decisions taken while implementing

- **Scroll margin, not `scroll-padding-top` on `html`.** The cmd allowed either. Padding
  on `html` would add to the existing `scroll-margin-top` of `:is(h1..h6)[id], a[id]`
  and push #hash targets twice as far down. A margin on the controls avoids that.
- **"In view" for the entry rule** = the first control's rect lies between the bottom of
  `.summary-bar` (0 without one) and `innerHeight`. Rows inside `header` or
  `.summary-bar` never qualify. The cockpit header is not sticky; only the summary
  bar is.
- **A select always `preventDefault`s the four arrows**, also at a row or page edge
  where focus doesn't move. Otherwise Chrome would change the value there.
- **Focus outside the row model**, e.g. a markdown link reached by Tab, or the
  `<dialog>` element itself: arrows stay native. With nothing focused, Up/Down use the
  entry rule (inside the dialog when one is open).
- **The remembered control** is cleared after one Up/Down, whether or not it was used.
- **Shift+Escape** is treated like Escape; all arrows with a modifier are left to the
  browser.
- `keydown` events another handler already `defaultPrevented` are ignored.

## Checks run

Headless Chromium 1255 (playwright-core in `/tmp`, nothing added to the repo) against
a local `dotnet run --config` of the cockpit on port 5299 with this repo registered.
**Not** Chrome/Edge on Windows as the cmd asked; that machine isn't available to the
worker.

- `dotnet build`: 0 warnings. `dotnet test tools/mf-cockpit/MfCockpit.slnx`: 467/467
  passed. `node scripts/spec_lint.mjs`: 0 problems.
- **Index**:
  - Down → magnaflow link; Right → Latest id link; Right again stays; Left back.
  - Down → "+ Add project" (the late row, even though it sits above the table in the
    DOM); Down again stays (no wrap).
  - Up from the top row → header nav (sound toggle).
- **Add project dialog**:
  - Enter on "+ Add project" opens it; arrows stay inside it.
  - Down reached the Existing/New tab buttons, then the Name field (where arrows then
    belong to the caret).
  - Escape closed it, and focus was back on "+ Add project".
  - **Not checked**: Left/Right between the Existing/New buttons, and Browse folder
    rows. The script reached a text field first.
- **Project page**:
  - Down from nothing walked check-now → lane links → "+ N older" → Git row → commit
    message (Escape, Down continued) → watcher toggle → watch log "load all" → Actions
    row, then stopped (no wrap).
  - No focused control was ever above the summary bar's bottom edge.
  - Up from Check now → `.sb-switcher`. Down/Right/Left/Up over the switcher moved
    focus and left its value (`magnaflow`) and the URL unchanged.
  - **Not checked**: `#branch-select`. It is disabled in this repo (one branch), so it
    could not be focused. The select code path is the same as the switcher's.
  - **Not checked**: the Run card, since this repo defines no run services here.
- **Live refetch** (touched a lane file): focus stayed on the same button.
- **Mouse click** on New draft: focused, `:focus-visible` false, so no ring.
- **Space**:
  - Space on New draft toggled it once (`aria-expanded` false → true).
  - Space on the Specs header link navigated once.
  - **Not checked**: Space opening the select list (headless has no visible popup).
- **Command page** (0038, long report): with nothing focused mid-report, Down scrolled
  the page natively (scrollY +40, focus stayed on body).
- **Specs page** `README.md`: arrows went over the crumbs only. The 2 markdown links
  were skipped by arrows and reached by Tab.
- **Text fields**:
  - The scratchpad note, config editor and chat textarea keep their arrows.
  - Escape blurs.
  - Down then continued to the next row (Upload; Save).
  - In chat the textarea's form is the last row, so Down after Escape does nothing
    (correct: no row below).

## Uncertain / for the human pass

- The whole Windows Chrome/Edge pass (listed in the cmd's Verify) is still open,
  especially:
  - the branch select with several branches
  - Space/Alt+Down opening the select list
  - the Run card
  - the dialog's tab buttons and Browse rows
- A text field is a stop for Down: walking a page, you land in e.g. the commit message
  and need Escape, then Down to go on. That is what the spec says ("every arrow
  belongs to the caret"). If it feels slow in practice, that's a spec change, not a bug.
- Clicking into a text field with the mouse shows the ring and row tint. Chrome treats
  text fields as `:focus-visible` on click; I left that as the browser's behaviour.

## Self-answered questions

- *`scroll-margin-top` or `scroll-padding-top`?* → scroll-margin on the controls, so it
  doesn't add to the heading anchor offset.
- *What counts as "below the sticky header"?* → below `.summary-bar` only. The header
  scrolls away, so it isn't sticky.
- *Arrows on a select at an edge?* → still `preventDefault` (the cmd says "always").
- *Arrows when focus is on something that isn't a row control* (markdown link via Tab,
  the dialog element)? → left native.
- *Which other side-by-side lines get `data-nav-row`?* By the cmd's rule:
  - the header breadcrumb `<h1>`
  - the specs crumbs `<h2>`
  - the whole run-service header line (instead of only its button span)
  - the config disk-note Reload/Overwrite banner
  - the dialog's Path+Browse, Browse toolbar and footer
- *How does Dialog know it closed?* → the native `close` event, through the existing
  `onClose` prop, then one animation frame before refocusing. Preact's state update
  runs first.
