---
title: "Cockpit: compact keyboard-driven index, quieter project page"
cmd: 0038-cmd-cockpit-compact-index-and-project.md
done: 2026-12-02
summary: "The index is now a compact two-line table with one Status pill, icon count headers and arrow-key navigation; the project page hides PIDs and the stable sha, opens New draft on demand and switches branch on select. Please check both pages in the browser once the worker has self-updated, especially the arrow keys and focus surviving a live refetch."
---

# Result

All work is in `tools/mf-cockpit/` and `docs/specs/STATUS.md`; one line was added under
"Recent spec updates". The specs (`cockpit/index.md`, `cockpit/project.md`) were already ahead
and needed no edit. `dotnet test` passes: 465 tests, 9 of them new.

## Server
- `Prompts/ProjectIndicator.cs`: `ProjectIndicator.Of(CommandCounts, LatestCommand?)`. The first
  rule that holds wins: questions > running > ready > draft > `latest.Status`. It returns null
  for an empty lane.
- `ProjectSummaryDto` has a new last parameter, `string? Indicator`, filled in
  `ProjectsEndpoints.BuildSummary`. `/api/overview` and `/api/projects/{name}` use the same
  builder, so they carry the field too. Their existing fields are unchanged.
- Tests:
  - `ProjectIndicatorTests` has 8 cases, one per precedence step in the cmd.
  - `ApiIntegrationTests.Project_list_returns_the_status_indicator` reads the raw JSON
    `indicator` from `/api/projects`.

## Index (`assets/pages/index.js`, `style.css`)
- **Columns:** Project, Status, ✎ ▸ ↻ ? ✓ ✕, Watcher, Latest.
  - **Project:** the branch, or "(path missing)", is the muted second line.
  - **Latest:** the id on line 1, the title on line 2, no pill.
  - **Counts:** a zero is an empty cell. Each header has the capitalised word in `title` and the
    pill colour (`th.count-<status>`).
- **Run column removed:** `loadRunChip`, `state.runFor` and the `RunStatus` typedef import are
  gone. The `run` SSE handler on the index is also gone, since it only triggered a refetch for
  the Run column.
- **CSS:** scoped to `table.projects-table`. It uses `table-layout: fixed`, fixed widths for the
  Status, count and Watcher columns, and ellipsis on every cell and on the two-line blocks.
  - There is an existing `@media (max-width: 640px)` rule:
    `.table-wrap table { width: max-content }`. It would have brought back horizontal scroll, so
    `.table-wrap table.projects-table` overrides it with higher specificity.
- **Keyboard:** `onIndexKeyDown`, registered on `document` from `Page`'s `useEffect`.
  - The focus stops are `.projects-table a.project-link` followed by `#add-project-btn`.
  - The handler ignores keys with modifiers, keys from `input`/`select`/`textarea`/contenteditable,
    and keys while any `dialog[open]` exists.
  - It calls `preventDefault` only when focus actually moves.
  - `tr:focus-within` highlights the focused row. The link's own outline is removed, with an
    underline on `:focus-visible`.
- **Checked in headless Chromium at 600 px:** no horizontal scroll, ellipsis on a long project
  name and title, empty zero cells, readable icon headers.
  - I swapped the suggested `⟳` for `↻`, because `⟳` rendered as a garbled glyph in the fallback
    font.
  - I enlarged `▸`, which was tiny.
- **Not checked by me:** the arrow keys, and focus surviving a refetch. Rows are keyed by project
  name (`<tr key=${p.name}>`) and the link is a direct child, so Preact keeps the same DOM node
  and focus should hold. The human still needs to confirm that in a real browser.

## Project page (`assets/pages/project.js`, `style.css`)
- **Run rows:** `runState` text is the state words only, and the row no longer appends
  `svc.reason`.
  - An expanded Log starts with one `div.muted.run-log-info` line, joined with ` · `: `pid N`,
    the reason, and for stable `sha <full>` (plus ` dirty`) and `HEAD <short>`.
  - The line is not rendered when it would be empty.
- **Stable row:** the `<code>` sha is gone and the `at` date's `title` is the short sha. The
  `dirty` pill now shows only when there is a sha, as before. `behind` is unchanged.
- **Lane:** `laneVisible(newestFirst)` returns `max(10, index of the first done row)`.
- **New draft:**
  - `Page` holds `draftOpen` with `useState`, not persisted.
  - `CheckNow` renders the `#new-draft-toggle` button, with `aria-expanded`.
  - `DraftCard` mounts only while open, in its usual place. It focuses `#draft-title` on mount and
    calls `onCreated` after a successful create, which closes it.
- **Branch switch:**
  - The `selected` state and the Switch button are gone. The select is controlled with
    `value=${pending ?? branches.current}`.
  - `onChange` resets the DOM value to the current branch and calls `doSwitch(chosen)`.
    `doSwitch` does nothing for the current branch, during a switch in flight, or while a guard
    holds. Otherwise it sets `pending` so the select shows the target during the switch.
  - The select is disabled while `switching`, while `switchReason` holds, or when there are no
    branches. Its `title` is the reason, `switching to X…`, or a default explanation.
  - **After a failure:** a non-zero git exit already reloaded git and branches. A thrown request
    error now also reloads `loadGit` and `loadBranches`. `pending` is cleared in `finally`, so the
    select falls back to `branches.current`, the branch git actually reports.
- **Checked by screenshot:** New draft button present, the card hidden, 10 lane rows plus
  "+ 30 older", the select disabled on a dirty tree.

## Uncertain / for the human
- The live checks in the cmd's Verify list: arrow keys, focus across a refetch, an actual branch
  switch and a failed one, the Log info line with a real running service, and the stable row.
- I didn't add the new `indicator` field to any page other than the index. The project page's
  summary bar is out of scope.

## Self-answered questions
- **A Latest item with an unrecognised status:** when nothing is open, the indicator passes
  Latest's status through, including `unknown`. The spec says "the Latest item's own status", and
  `StatusPill` already styles `unknown`.
- **What "index of the newest done row" means:** the 0-based position in the newest-first list,
  which equals the number of rows above it. With 10 or more rows above it, the `done` row itself
  sits behind "+ N older". That matches the spec's "every command above the newest `done` one".
  A malformed row never counts as done.
- **Select title during a switch:** the spec only names the guard reason, so I used
  `switching to <branch>…`.
- **The `run` SSE refetch on the index:** I removed it, because nothing on the index depends on
  run state any more. The server-side SSE is unchanged.
- **The `⟳` icon:** replaced by `↻`, which renders reliably. The cmd listed the icons as
  suggestions.
