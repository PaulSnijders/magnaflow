---
title: "mf-run: keep_running services are left out of \"all\""
status: done
created: 2026-12-08
specs:
  - docs/specs/run/mf-run.md
  - docs/specs/cockpit/project.md
attempts: 1
---

## Context

A project (Thing) wants to simulate a release flow on one machine:
`staging` is the existing stable instance (promoted after every `done`),
and `prod` and `last-prod` are copies of a stable build in
`.magnaflow/envs/<name>/`, run as ordinary `run.services` and shifted by
the project's own release action (stop, move folders, copy
`.magnaflow/stable/current/`, start by name). MagnaFlow needs no
environment concept for that, except one thing: the worker calls
`mf-run stop` / `start` without a service name around every run, so
`prod` would go down during every command.

The fix is one generic service option, `keep_running: true`, that takes
a service out of "all". The specs are written ahead and are the work
order:
- `docs/specs/run/mf-run.md`: Usage (service, status, no-services
  bullets), Config (`keep_running`, the `#keep-running` paragraph),
  Integration.
- `docs/specs/cockpit/project.md#run`: Start all / Stop all skip it.
  The cockpit already shells out to `mf-run start|stop` without a name,
  so this needs no cockpit code.

## Task

### 1. Config (`tools/mf-run/src/MagnaFlow.MfRun/Config/RunConfig.cs`)

- Service DTO: `bool? KeepRunning` (YAML `keep_running`).
- `ServiceConfig` record gains `bool KeepRunning` (default false).
- A value that does not parse as a boolean is a config error (exit 2),
  with a message naming the service and the key, in the same style as
  the existing validation messages.

### 2. "All" (`Runtime/RunTargets.cs`, `Program.cs`)

- The target list for `start`, `stop`, `restart` **without** a name
  excludes `KeepRunning` services (as it already excludes stable).
  Order and reverse order of the rest are unchanged.
- By name, a `keep_running` service behaves exactly like any service.
- When services exist but all are `keep_running`, the nameless verbs act
  on nothing and exit 0. Print one line, e.g.
  `mf-run: no services to act on (all keep_running)`, not
  `no services configured` (that message stays for a config without
  services).
- `status` without a name lists every service (keep_running included),
  then stable. Its exit code counts only the services "all" covers;
  keep_running entries are informational, like stable's.

### 3. Status JSON (`Runtime/StatusJson.cs`)

- Add `keepRunning: true` to a keep_running service's entry; omit the
  field when false. Additive: existing consumers keep working.

### 4. Kit skill and installed copies

- `tools/mf-spec/spec-kit/skills/magnaflow/config.md`, section
  `run.services`: add `keep_running: false  # optional` to the example
  and one bullet: true means a worker run and Start all / Stop all never
  stop it; only for a process that does not run from the build output
  (it would lock `bin/`); typical use is a copied release that a
  project action manages.
- Run `docs/prompts/0002-update-spec-system.md` on this repo so
  `.claude/skills/magnaflow/` matches, and rebuild
  `tools/mf-spec/spec-kit.zip` as the root `CLAUDE.md` describes, in the
  same commit.

## Must not change

- The worker (`tools/worker-controller`): it keeps calling `mf-run stop`
  / `start` without a name. No code change there.
- The cockpit code: Start all / Stop all already call mf-run without a
  name; per-service buttons already call it by name.
- Stable instance behaviour, promote, PID files, PID-reuse guard, exit
  codes table.
- `no services configured` for a config without `run.services`.

## Verify

- xUnit, mf-run:
  - `RunConfigTests`: `keep_running: true` / `false` / absent parse;
    `keep_running: maybe` is a config error naming the service.
  - `ServiceManagerTests` (or a `RunTargets` test): with services `web`
    and `prod` (keep_running), nameless `start`/`stop`/`restart` act on
    `web` only; `stop prod` stops `prod`; all-keep_running config →
    nameless `stop` acts on nothing, exit 0.
  - Status: nameless `status` exit code ignores a stopped keep_running
    service; `status prod` exits 1 when `prod` is down.
  - `StatusJsonTests`: `keepRunning: true` present for keep_running,
    absent otherwise.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update**: in a project with a `keep_running`
  service started by name, queue a small command and check that the
  service is still running (cockpit Run card) during and after the run,
  and that Stop all leaves it up.

## Not in scope

- Environments, a `release` verb or a chain of instances in mf-run: the
  release flow lives in the project's own action script (decided in the
  architect session; decision 0018 stays as it is).
- Showing a keep_running marker in the cockpit's Run card: the JSON
  field is there if wanted later.
