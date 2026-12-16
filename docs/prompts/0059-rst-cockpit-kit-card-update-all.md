---
title: "Cockpit: a spec kit card on the index page that runs kit-update in every project"
cmd: 0059-cmd-cockpit-kit-card-update-all.md
done: 2026-12-16
summary: The cockpit index now has a Spec kit card that shows each project's kit version against the latest and requests kit-update in all of them with Update all. Not yet checked in a browser, so look at the card once the self-update has rolled out.
---

# Result

Implemented as the spec `docs/specs/cockpit/index.md#kit` describes. The
cockpit solution builds, all 822 cockpit tests pass (the new ones and the
existing actions run tests, which were not changed), and
`node scripts/spec_lint.mjs` is green.

## What changed

- **`Actions/ActionRequest.cs`** (new): `TryRequestAsync(root, action,
  IWatchControl)` holds the request write that used to be inline in the run
  endpoint: the known-name check, the watcher check, the pending check, the
  `.request` file and the wake file. It returns an `ActionRequestOutcome`
  (`Requested`, `UnknownAction`, `NoWatcher`, `AlreadyQueued`, `IoError`).
  `ActionRequest.Known` replaces the private `Known` in `ActionsEndpoints`,
  which now delegates to it for the log endpoint.
- **`Api/ActionsEndpoints.cs`**: `POST .../actions/{action}/run` maps the
  outcome back to its old answers: 404, 409 "no watcher runs for this
  project; start it first", 409 "a run of '<name>' is already queued",
  200 `{success:false, error}` on an I/O error, and 200 `{success:true}`.
- **`Config/KitVersion.cs`** (new): `Latest(specKitDir)` reads the first
  line of `KIT.md`; `Installed(root)` reads the first 10 lines of
  `docs/specs/README.md`; `IsBehind(installed, latest)` compares the parts
  as numbers.
- **`Api/KitEndpoints.cs`** (new, mapped after `MapReleaseApi()`):
  `GET /api/kit` and `POST /api/kit/update`. The DTOs (`KitDto`,
  `KitProjectDto`, `KitLastDto`, `KitUpdateDto`, `KitSkippedDto`) are in
  `Models/Dtos.cs`. `KitLastDto.RunAt` is serialised as `run_at`, the
  spec's name. Every other cockpit field is camelCase.
- **`wwwroot/assets/pages/index.js`**: `KitCard` sits between the projects
  card and the release cards. `loadKit()` has one fetch in flight at a time
  and runs once more if an event arrived meanwhile, the same pattern as
  `loadRelease`. It runs on every `load()` (so on `lane`, `projects` and
  `watch`) and on `actions` from any project. The confirm dialog reuses
  `Dialog` and the release card's markup.
- **`types.js`**: `KitStatus`, `KitProject`, `KitUpdateResult`.
  **`style.css`**: a small `.kit-*` block for the row grid, the behind
  colour (`--status-ready`) and the answer.
- **Tests**: `KitVersionTests.cs` and `KitApiIntegrationTests.cs`. The
  integration tests use a per-project fake watch control, because the
  shared `FakeWatchControl` gives one answer for every project and a test
  needs a mix of running and stopped watchers.
- **Spec**: `index.md#kit` now records the decisions below and has a
  `Code:` line. It had no `Code:` line before, so I added one.

## Not done / uncertain

- **No browser check.** This session blocks writes outside the repo, so
  I couldn't set up the scratch projects and config for a throwaway
  cockpit. The cmd's Verify asks for the card at 1280 and 800 px, the
  confirm dialog by keyboard, and a request landing as a file. That is
  for the review (`cc-review`). The request landing as a file is covered
  by the integration tests. `node --check` passes on the page module.
  Things to look at in the browser:
  - the header layout (title plus the muted "latest X" on the left,
    Update all on the right)
  - the grid columns at 800 px and below
  - that Up and Down move through the header row and then the project rows
- I made empty directories under `/tmp/kit-scratch/` before I hit the
  write block, and couldn't remove them (`rm` outside the repo needs
  approval). They are harmless.
- On Linux a request lands only for a project whose systemd watcher unit
  is active, because the POST uses `IWatchControl` like the Run button.
  A lock file alone is not enough. The review's "fake running watcher"
  therefore needs a real `mf-watch@` unit, or a test-only seam.

## Self-answered questions

- **What does `watcher` mean in the GET?** The spec requires file I/O
  only, but on Linux `IWatchControl.IsRunningAsync` shells out to
  `systemctl`. So the GET uses the `.magnaflow/mf-watch.lock` presence,
  the same rule as the table's Watcher column, and the POST uses the Run
  button's check. The side effect is that a stale lock file can show a
  project as requestable in the dialog, and the answer then skips it with
  `no watcher runs`. The spec now says this.
- **How long does the POST answer stay?** The spec says "until the next
  refetch". But the request files raise SSE `actions` at once, so the
  answer would disappear right away. Refetches in the first 15 s keep it;
  the first refetch after that clears it (`KIT_ANSWER_MS`). This is in
  the spec.
- **What does the dialog list?** It is computed on the client from the
  last GET, with the action, the lock file and not pending. The server
  checks everything again.
- **An invalid `kit-update` in `actions.yml`** counts as "no kit-update
  action", the same as `Known()` for the Run button (an invalid action
  answers 404 there).
- **`last` with only a refusal or skip** (no `run_at`) is null, so the row
  shows nothing in that slot.
- **How far down is the stamp searched?** The first 10 lines of
  `docs/specs/README.md`. The cmd says "first lines".
- **Version comparison:** a missing part counts as 0 (`1.8` equals
  `1.8.0`). A part that is not a number (`1.8-beta`, `1.x`) is never
  behind.
- **Result styling:** plain `dd-MM HH:mm: result`, as on the project
  page's Actions card, which the spec names, rather than the release
  card's coloured result.
- **Keyboard:** Update all is the card's header row and comes before the
  project rows, in reading order. It has no `data-nav-late`, unlike
  "+ Add project", because the spec calls it the header row.
- **A project whose path is missing:** left out of the GET; `path
  missing` in the POST's skipped list, as the cmd says.
- **Is the card shown with no project?** Only when at least one project
  has a stamp or the action. The rows come from the GET, so a card
  without rows is not shown.
