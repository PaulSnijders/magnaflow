---
title: "Cockpit: compact keyboard-driven index, quieter project page"
status: done
created: 2026-12-02
attempts: 1
---

## Context

The index table is too wide for a narrow window and is mostly zeros;
the user wants to drive it from the keyboard. The project page shows
details that are rarely needed (PIDs, pid-file reasons, the stable
sha) and the New draft card is always open. The specs were edited
ahead of this cmd and are the work order:

- `docs/specs/cockpit/index.md` — `## Projects table` (rewritten) and
  the new `## Keyboard`.
- `docs/specs/cockpit/project.md` — `## Action row` (New draft), `## Run`
  (log info line, stable row), `## Lane` (visible rows),
  `## New draft command` (hidden by default), `## Git` (switch on
  select).

The commit that added this cmd shows exactly what changed in them. All
work is in `tools/mf-cockpit/`.

## Task

### Index (`assets/pages/index.js`, `style.css`, server)

1. **Status indicator, server side.** Add `Indicator` (string) to
   `ProjectSummaryDto` (`Models/Dtos.cs`), computed in
   `ProjectsEndpoints` by a small pure static function (e.g.
   `ProjectIndicator.Of(counts, latest)`): first that holds wins —
   questions > running > ready > draft > the Latest item's own status
   (`done` / `aborted` / `malformed`); `null` for an empty lane. Add the
   field to `assets/types.js`. Keep `Latest` and `Running` as they are.
2. **Columns** become: Project, Status, Draft, Ready, Running,
   Questions, Done, Aborted, Watcher, Latest.
   - Branch column gone: the branch (with ` *` when dirty, `?` on
     failure, `…` while loading) is the muted second line under the
     project name, same style as Latest's title line.
   - Run column gone, and with it `loadRunChip` and `state.runFor`: the
     index no longer calls `/run`.
   - Status: a `StatusPill` of `indicator`, `-` when null.
   - Count headers become icons in the status pill colour with the word
     in `title` (suggested: draft `✎`, ready `▸`, running `⟳`,
     questions `?`, done `✓`, aborted `✕`; plain Unicode, no icon
     library). A zero count renders an empty cell.
   - Latest: id link on line 1, title muted on line 2; no pill, drop
     the 32-char JS truncation in favour of CSS ellipsis.
3. **Narrow layout.** Every row two lines; Project and Latest cells
   truncate with `text-overflow: ellipsis` and carry the full text in
   `title`. Target: no horizontal scroll at a 600 px viewport. Count
   columns are narrow and centred. Scope new CSS to the index table
   (a class on it) so the project page tables do not change.
4. **Keyboard** exactly as `index.md#keyboard`: Up/Down move real focus
   over the rows' project links, then the "+ Add project" button; no
   wrap; first Down → first row, first Up → Add project; Enter is the
   native activation. Ignore the keys when the event target is an
   input/select/textarea or the Add project dialog is open, and
   `preventDefault` only when you handle the key (so the page still
   scrolls otherwise). Highlight the focused row (`tr:focus-within`).
   Because focus is on a DOM link keyed by project name, it survives a
   refetch — check that it does.
5. Sound cues stay on `latest` (unchanged; see `index.md#sound-cues`).

### Project page (`assets/pages/project.js`)

6. **Run rows**: `runState` text loses `(pid N)`; the row no longer
   appends `svc.reason`. The **Log** button's expanded view starts with
   one muted info line: `pid N` when there is one, the reason when
   there is one, and for stable `sha <full sha>` (+ `dirty`) and
   `HEAD <short>`. Nothing on the info line is fetched separately; it
   comes from the run status already in hand.
7. **Stable row**: remove the `<code>` sha; put the short sha in the
   `title` of the `at` date. Keep the `dirty` and `behind` pills and
   the behind tooltip.
8. **Lane visible rows**: newest-first, show
   `max(10, index of the newest done row)` rows — i.e. everything above
   the newest `done` command, at least 10. With no `done` at all, the
   default 10. "+ N older" for the rest, as now.
9. **New draft**: a `New draft` button next to Check now in the action
   row toggles the `DraftCard` (hidden by default, not persisted). On a
   successful create it closes; opening it focuses the title field.
   The card keeps its place in the card order.
10. **Branch switch on change**: the select's `onChange` runs the
    switch for the chosen branch (if it differs from current); remove
    the Switch button. While `switchReason` holds or a switch is in
    flight, the select is `disabled` with the reason in `title`. After
    a failed switch the select must show the branch git is actually on
    (re-render from the reloaded git info, not the stale selection).
    Keyboard arrows on a closed select fire `change` in some browsers:
    the in-flight disable prevents a second switch while one runs;
    that is accepted.

## Must not change

- Every API endpoint except the one added field on `/api/projects`;
  no SSE change; no change to attention rules or sound cue logic.
- The project page's other cards, the lane columns, the command page.
- No npm, no build step, no CDN, no new dependency.

## Verify

- xUnit: `ProjectIndicatorTests` covering each precedence step
  (questions beats running, running beats ready, ready beats draft,
  draft beats done, all-done → done, latest aborted with no open items
  → aborted, malformed latest → malformed, empty lane → null), plus an
  `ApiIntegrationTests` assertion that `/api/projects` returns
  `indicator`.
- `WwwrootReferencesTests` and `StaticFilesCacheTests` stay green.
- After the run, the human checks in the browser (once the worker has
  self-updated): the index at ~600 px wide (no horizontal scroll,
  ellipsis, empty zeros, icon headers with tooltips); arrow keys +
  Enter to a project and to Add project; focus kept across a live
  refetch. On a project page: run row without PID, info line under
  Log, stable sha only as date tooltip, New draft toggle, choosing a
  branch switches at once (and is disabled on a dirty tree).

## Not in scope

- The project page's summary bar or a general (non-index) overview —
  the user wants the index first.
- Moving "+ Add project" below the table: it stays in the card header
  and is last in the arrow order.
