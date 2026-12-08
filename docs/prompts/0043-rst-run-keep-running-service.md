---
title: "mf-run: keep_running services are left out of \"all\""
cmd: 0043-cmd-run-keep-running-service.md
done: 2026-12-08
summary: "mf-run now honours keep_running: true on a service: nameless start/stop/restart (worker runs, cockpit Start all / Stop all) skip it, status lists it with keepRunning in the JSON. After the self-update, check that a keep_running service stays up through a worker run."
---

# 0043 — mf-run `keep_running` (result)

## What changed

- `RunConfig.cs`: the service DTO reads `keep_running` as text and validates it
  itself (`true`/`false`, any case; absent or empty = false). Anything else is
  `run.services[<name>].keep_running must be true or false (got '<value>')`, so
  exit 2. `ServiceConfig` gained `bool KeepRunning = false` as its last, optional
  parameter, so the existing constructors (including `StableConfig.ToService`)
  stay unchanged.
- `RunTargets.Select` has a new `includeKeepRunning` parameter (default false). Without
  a name it filters the keep_running services out and keeps the config order. Stop and
  restart still reverse the order inside `ServiceManager`. Selection by name did not
  change. The new `RunTargets.StatusExitCode(statuses, named)` ignores entries
  with `KeepRunning == true` when no name is given.
- `ServiceStatusEntry` gained `bool? KeepRunning` (null unless true). `StatusAsync`
  sets it, and `StatusJson` (already `WhenWritingNull`) writes `keepRunning: true` only
  for those entries. `StatusJson.cs` itself did not change.
- `Program.cs`: the nameless `status` selects with `includeKeepRunning: true`. Its exit code
  comes from `StatusExitCode`, and stable is still appended and judged separately, as
  before. The nameless start/stop/restart print `mf-run: no services to act on (all
  keep_running)` and exit 0 when services exist but none is in "all". The
  `no services configured` path for zero services runs earlier and did not change. The usage text
  mentions keep_running and `keepRunning?`.
- Kit: `skills/magnaflow/config.md` § `run.services` has the example line and the bullet.
  The installed `.claude/skills/magnaflow/` is synced (the other installed copies already
  matched, checked with diff), and `tools/mf-spec/spec-kit.zip` is rebuilt with the CLAUDE.md
  recipe. That recipe's `git add tools/mf-spec/spec-kit` left the kit file staged.
- Specs: `run/mf-run.md` and `cockpit/project.md` were written ahead and match the code,
  so they were not edited. `docs/specs/STATUS.md` has a "Recent spec updates" line.
  `spec_lint` reports 0 problems.

## Verification

- `dotnet test` in `tools/mf-run`: 97 passed. New tests are in `RunTargetsTests.cs`
  (nameless selection, status selection, selection by name, nameless
  start/stop/restart leave `prod` alone, `stop prod`, all keep_running → empty and stop
  succeeds, status exit code with and without a name), plus additions to `RunConfigTests`
  (true/false/absent, `maybe`) and `StatusJsonTests` (`keepRunning` present only when true).
- I also ran the built CLI by hand against a scratch project in /tmp (`/usr/bin/sleep` as a
  keep_running service).
  - The nameless `stop` printed the "all keep_running" line, exit 0, and left the
    by-name-started process running.
  - `status --json` showed `"keepRunning":true`, exit 0 while it was down.
  - `status prod` gave exit 1 while it was down.
  - `stop prod` stopped it.
  - `keep_running: maybe` gave exit 2 with the message above.
- Not done (human): the cmd's after-self-update check of a real worker run and Stop all
  in the cockpit.

## Self-answered questions

- **DTO type.** The cmd said `bool? KeepRunning`, but YamlDotNet rejects `maybe` for a
  `bool?` while reading the file, and the error would come out as a generic
  `invalid YAML in …` that doesn't name the service. The cmd also requires the
  message to name the service and the key, so the DTO field is `string?` and is parsed by hand.
- **Accepted spellings.** Only `true`/`false` (case-insensitive, via `bool.TryParse`). YAML
  1.1 `yes`/`no`/`on`/`off` are rejected. The spec only says "must be a boolean".
- **Where the status exit-code rule lives.** It's `RunTargets.StatusExitCode`, driven by the
  new `KeepRunning` field on the status entry. That keeps it unit-testable without running
  `Program`, and the same field feeds the JSON.
- **All keep_running plus a configured `run.stable`.** The nameless start/stop/restart still print
  the "all keep_running" line and exit 0. Stable is never part of "all" anyway.
- **Human-readable `status` lines.** No keep_running marker in the text output. The cmd
  only asked for the JSON field, and the cockpit's marker is explicitly out of scope.
