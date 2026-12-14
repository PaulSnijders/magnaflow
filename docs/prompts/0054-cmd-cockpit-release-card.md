---
title: "Cockpit: a release card on the dashboard, driven by a release: section in the project's config"
status: done
created: 2026-12-14
specs:
  - docs/specs/concepts/release.md
  - docs/specs/cockpit/index.md
  - docs/specs/concepts/machine-config.md
  - docs/specs/cockpit/config.md
  - docs/specs/concepts/actions.md
attempts: 1
---

## Context

A project such as the-thing runs four environments of its own app:
test (the stable instance), the next version, production and the
previous version. It moves a build along that chain with three
`tree: none` script actions (`prepare`, `go-live`, `rollback`). The
scripts are the only guard: they refuse what cannot be done and log
lines such as `[12s] migrated`. Every environment answers
`GET <url>/health` with `{ environment, commit, schemaVersion }` (200, or
503 without its database).

Today the chain lives only in that app. This cmd makes it generic: an
optional `release:` section in `.magnaflow/config.yml` names the
environments and the steps; the cockpit draws a card per project on the
dashboard and offers an endpoint that the app will read later instead
of probing on its own.

The specs are edited ahead and are the order:
`concepts/release.md` (the section, validation, health, the endpoint)
and `cockpit/index.md#release` (the card). Small edits in
`concepts/machine-config.md` (the readers table),
`cockpit/config.md` (`release` is a known key) and
`concepts/actions.md` (a pointer).

## Task

### 1. Read the section (server)

- Parse `release:` from `.magnaflow/config.yml` in the cockpit, next to
  `ProjectConfigReader`. Per-item validation exactly as
  `concepts/release.md#the-section` says; an invalid item carries its
  error, it never fails the section. A malformed section is one
  `error`. Nothing changes for a project without the key.
- A step's `action` is valid only when `ActionsFileLite.Load` returns it
  without an error. Reuse that loader, do not parse `actions.yml` again.
- Neighbours: `from` and `to` adjacent in `environments` order, either
  direction, and different. A step on a pair whose environment is
  invalid is invalid.
- Fill the defaults the spec names: `link` = `url`, `confirm` =
  `<label>: <from label> → <to label>?`.

### 2. Health probe

- A seam, `IHealthProbe` (name as you see fit), with one HTTP
  implementation on a typed `HttpClient`, registered in `Program.cs`.
  No new package.
- Probe every valid environment of the project in parallel, 2 s each,
  on every request; no cache. Rules for reachable, `status`, `reason`
  (`timeout`, `refused`, `HTTP <code>`, `no JSON`) and the 4 KB body
  limit as in `concepts/release.md#health`. Pass the body through as a
  `JsonElement`; do not model its fields.

### 3. Endpoint

- `GET /api/projects/{name}/release`, in a new `ReleaseEndpoints.cs`
  under `Api/`, response shape exactly as
  `concepts/release.md#endpoint` (camelCase, the field names there are
  the contract an app will read).
- `pending`, `last` and `watcher`: the same code the actions endpoint
  and the run endpoint use (`ActionsFileLite.LoadLast`,
  `ActionsFileLite.RequestPath`, the `IWatchControl` check behind the
  run endpoint's 409). Move a helper if needed; do not copy logic.
- `lastLine`: from the action log (`TailReader` on
  `ActionsFileLite.LogPath`, the same 100 lines): the newest block is
  everything after the last `=== action ` header. Check first whether
  `mf-worker action` writes the header and the output while the run is
  going, or only at its end; the rule in the spec holds either way, but
  say which it is in the rst, because it decides whether *busy* ever
  shows progress.
- No write endpoint. The card starts a step with the existing
  `POST /api/projects/{name}/actions/{action}/run`.

### 4. The card (`index.html`)

In `assets/pages/index.js` (Preact + htm, as the page already is), as
`cockpit/index.md#release` says:

- One card per project, below the projects card, fetched per project
  after the table renders; a project whose answer is
  `configured: false` gets no card and no further fetches except on its
  `run`/`actions` events.
- Boxes, arrows, step buttons, the *busy* / last-run / `lastLine` text,
  the disabled rule (`busy` or no watcher) and nothing else.
- The confirm dialog: reuse the Add project dialog's markup and
  behaviour (Escape, focus return); two buttons, the step label and
  Cancel. A 409/404 from the run request shows its `error` in the card.
- Refetch on SSE `actions` and `run` from that project, and every 15 s
  while `document.visibilityState` is `visible`. `actions` must not
  refetch the projects list.
- Below 700 px the chain stacks vertically.
- Styling in `style.css` with the existing status colours and card
  styles; no new colours. Keyboard: the chain is one `data-nav-row`.

### 5. Config editor

`release` becomes a known top-level key (no warning on save), per
`cockpit/config.md`.

### 6. Kit and docs

- `tools/mf-spec/spec-kit/skills/magnaflow/config.md`: a section
  `release` after Hooks: what it is for, the example from
  `concepts/release.md`, the health contract in three lines, and that
  the scripts are the guard. Then run
  `docs/prompts/0002-update-spec-system.md` on this repo and rebuild
  `tools/mf-spec/spec-kit.zip` as the root `CLAUDE.md` says, in the
  same commit.
- `tools/mf-cockpit/README.md`: the card and the endpoint, one short
  paragraph.
- `concepts/release.md`'s `Code:` line: name the files you created.

## Must not change

- The card and the endpoint never decide whether a step may run: no
  check of commits, health or order. The only disabled state is `busy`
  or no watcher.
- The actions run endpoint, `actions.yml`, mf-watch and mf-worker are
  unchanged. mf-worker and mf-run keep ignoring `release:`.
- `GET /api/projects` stays git-free, mf-run-free and probe-free: the
  health probe runs only in the release endpoint.
- A project without `release:` renders the dashboard exactly as before.
- The cockpit knows nothing about boards: no per-environment
  differences.

## Verify

- xUnit: section parsing (valid chain; every per-item rule from the
  spec, each failing alone while the rest stays valid; malformed
  section; missing key = not configured; defaults for `link` and
  `confirm`); a step whose action is missing or invalid in
  `actions.yml`; neighbours in both directions and a non-neighbour;
  the probe rules with a fake handler (200 with JSON, 503 with JSON,
  404, non-JSON, a body over 4 KB, timeout, refused); `lastLine`
  (newest block only, `===` lines skipped, null while pending after a
  result line, empty log); `busy` true when one request file exists;
  the endpoint's 404 and `configured: false`.
- The solution builds with 0 warnings, all tests green.
- `node scripts/spec_lint.mjs` green.
- After the run, by the human (after `install.ps1` / self-update): add
  the `release:` section to the-thing's `.magnaflow/config.yml` (its
  labels in Dutch), open the dashboard, see four boxes with commits,
  start Prepare, see *busy* and the log line, then the result.

## Not in scope

- Board differences (+/−) per environment: they stay in the-thing.
- The-thing reading the new endpoint: a change in that repo, later.
- A release card on the project page: the dashboard was asked for.
