---
title: "A killed worker no longer leaves its command stuck: state.yml, mf-worker recover, and mf-watch asks for it"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/evidence-layout.md
  - docs/specs/worker/recover.md
  - docs/specs/concepts/worker-run.md
  - docs/specs/concepts/command-lifecycle.md
  - docs/specs/watch/mf-watch.md
  - docs/decisions/0028-interrupted-runs-recover-themselves.md
attempts: 1
---

## Context

A worker that is killed (a watcher stop or restart, an install,
`worker_timeout_minutes`, a reboot) leaves its command `running`
forever. On 2026-12-09 that cost a customer project two hours: command
0332 was killed 32 seconds into planning, mf-watch logged `stale
running` once, and nothing else happened. Meanwhile the project's
scheduled actions were refused ("a command is running") and the
self-update was blocked.

Decision 0028 changes the posture: the tools set such a run back
themselves when it is provably safe. This cmd builds the worker and
watcher half. The cockpit half (showing the state, the Reset to ready
button) is 0053 and needs nothing from you except that the file format
and the subcommand are exactly as specified.

The specs are edited ahead and are the order. Read them in full before
planning: `concepts/evidence-layout.md#state-yml`, `worker/recover.md`,
`concepts/worker-run.md` (The run step 1, Interrupted runs),
`concepts/command-lifecycle.md` (the transitions table, the bullets
under it, Commits) and `watch/mf-watch.md` (One poll step 3,
Notifications).

## Task

### 1. Worker: `.magnaflow/<id>/state.yml`

As in `evidence-layout.md#state-yml`:

- Written when the preconditions have passed, before the claim, so
  `running` in git implies the file exists on this machine. Create
  `.magnaflow/<id>/` for it if needed.
- `pid` and `started` are the worker's own process (PID, OS start
  time, UTC round-trip format: the two facts `mf-watch.lock` holds).
- Rewritten on every phase change: `plan`, then per attempt `agent`,
  `build`, `tests`, then `finishing` from the work commit to the end.
  `attempt` is 0 during plan. Write the whole file beside it and
  rename, so a reader never sees half a file.
- Deleted whenever the worker itself moves the command out of
  `running`: questions pause, terminal outcome, the `mf-run stop`
  refusal that reverts to `ready`, and the failed claim that restores
  the cmd file. It is **not** deleted on the exit-4 paths that leave
  the command `running`: there it is the proof `recover` needs.
- It is evidence, machine-local: never staged by the work commit. In a
  project that still tracks `.magnaflow/`, make sure a leftover or
  in-flight `state.yml` cannot make the tree dirty for the next run or
  end up in an outcome commit; say in the rst how you handled it.
- A failure to write or delete it must never fail a run: log one line
  and go on.

`run`, `next` and `run-all` all go through `TaskRunner.RunAsync`, so
this is one place.

### 2. Worker: `mf-worker recover <cmd-id> [--project <path>]`

A new subcommand (`Commands/RecoverCommand.cs`, so the spec path
`worker/recover.md` matches the surface glob). Behaviour, order, exit
codes and output lines exactly as `docs/specs/worker/recover.md`:

- Refusals in order: not `running`; no `state.yml`; its worker is
  live; the tree is dirty. Each is exit 3 and one stdout line
  `refused: <reason>` with the wording in the spec. Nothing is written
  on a refusal, `state.yml` included.
- "Live" is the PID-reuse guard: a process with that PID exists and
  its start time is within ±2 s of `started`. mf-run's `PidFile` and
  mf-watch's `InstanceLock` have this logic; duplicate what you need,
  no shared library. Put the process lookup behind a small seam so
  tests do not depend on real PIDs.
- Then `attempts + 1`. Below `max_attempts` (the command's, else the
  config default): status `ready`, commit only the cmd file as
  `mf-worker: <id> -> ready (interrupted, attempt n/m used)`, push the
  invoking branch as after an outcome commit (a failed push is a
  warning). At `max_attempts`: `aborted` through the run's existing
  terminal step: fallback rst (summary and reason say it was
  interrupted n times and not started again), `mf-run start` when
  configured, commit `mf-worker: <id> -> aborted (interrupted, n
  attempt(s))`, push, after-run hook with status `aborted`. Reuse the
  code the run uses; do not write a second terminal path.
- Delete `state.yml` after the status change is committed.
- Watch the interplay with the re-run rule: a later run that starts
  from `ready` with `attempts >= max_attempts` resets attempts to 0.
  `recover` never leaves a command `ready` in that state (it aborts
  instead), so the bound holds. Cover it with a test.
- `--help` and strict argument parsing as for the other subcommands;
  the tool's own usage text lists `recover`.

### 3. mf-watch: ask for it

`watch/mf-watch.md#one-poll` step 3 replaces `NotifyNewStaleRunning`:

- For each `running` command found by the scan, when the pull
  succeeded (or `git_sync` is off): log `[<id>] found 'running' with
  no run in flight — recovering`, spawn `<worker.command> recover
  --project <root> <id> <worker.args...>` through the existing process
  seam, bounded by `worker_timeout_minutes`, output logged prefixed
  `[<id>]`.
- Exit 0: counts as activity; notify `<id>: interrupted, queued
  again` with the worker's last stdout line as the message; scan the
  lane again so step 4 dispatches it in the same poll.
- Exit 1: notify `<id>: aborted` as after a run.
- Exit 3: notify `<id>: stale running` with the `refused:` reason as
  the message. The command stays `running`.
- Anything else, or a timeout: `<id>: error`.
- Once per interruption: remember the id and do not try it again until
  this process has dispatched that id once more (clear the memory on
  dispatch). A refusal must not repeat on every poll.
- When the pull failed: no `recover`, and the id is not remembered, so
  the first synced poll tries it.
- mf-watch still reads only statuses, exit codes and the worker's
  stdout lines. It does not read `state.yml`.

### 4. Specs, records and the kit

- The specs above are already written. Correct them in the same commit
  only where the implementation had to differ, and list each such
  point in the rst.
- Add `RecoverCommand.cs` and whatever new files own this to the
  `Code:` lines of `evidence-layout.md`, `worker-run.md` and
  `command-lifecycle.md`. `worker/recover.md` is new and hand-written:
  no `DRAFT:` marker.
- `tools/worker-controller/README.md` and `tools/mf-watch/README.md`:
  the subcommand, the file, the new and changed notifications.
- Kit skill `tools/mf-spec/spec-kit/skills/magnaflow/`: it answers
  "why does the worker or watcher behave as it does". Add a short
  note on interrupted runs (what happens by itself, when a human is
  needed, `mf-worker recover` by hand), then the installed copy and
  `spec-kit.zip` as the root `CLAUDE.md` describes.

## Must not change

- `mf-worker run` on a `running` command is still refused (exit 3).
  `recover` is the only way a tool moves a command out of `running`
  from outside its run.
- `running` without a `state.yml` is never touched by any tool: that
  is a by-hand `/cmd-go`, another machine, or a worker from before
  this change.
- A dirty tree is never cleaned, stashed or committed by `recover`.
- mf-watch writes no status and no file in the lane.
- Exit codes and output of the existing subcommands.
- No install, no restart of the installed tools from this run.

## Verify

- xUnit, worker:
  - `state.yml` exists before the claim commit, follows the phases
    (plan → agent → build → tests → finishing), is gone after `done`,
    `aborted`, `questions`, the stop refusal and a failed claim, and
    is still there after an exit-4 path that leaves `running`.
  - `recover`: each refusal (status, no file, live worker, dirty tree)
    is exit 3 with nothing changed; success sets `ready`, increments
    attempts, commits only the cmd file with the message above and
    deletes `state.yml`; at `max_attempts` it ends `aborted` with a
    fallback rst and runs the after-run hook; a PID that exists with a
    different start time counts as not live.
  - A real-git test for the commit and the clean-tree check, as the
    existing `GitClientTests` do.
- xUnit, mf-watch (the existing `FakeProcessRunner` seam): a `running`
  command spawns `recover` once; exit 0 leads to a dispatch of that
  command in the same poll; exit 3 notifies `stale running` once and
  is not retried on the next poll; after a dispatch of that id it is
  tried again; a failed pull spawns nothing.
- Both solutions build with 0 warnings; all tests green on the worker
  machine (Linux). The process-liveness code has a Windows and a
  Linux behaviour: say in the rst which of the two the tests actually
  exercised.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update has rolled this out**: in a scratch
  project, queue a command, `kill -9` the `mf-worker` process during
  planning, and see in `mf-watch.log` at the next poll: `recovering`,
  the worker's `set back to ready (attempt 1/3 used)`, and a fresh
  dispatch.

## Not in scope

- Continuing the interrupted work (resuming the agent session in the
  tree as it was left). 0028 names why.
- A forced reset for a `running` command without `state.yml`. That
  stays a hand edit of the status, because nothing can prove it safe.
- Anything in the cockpit: 0053.
- A way to cancel a running command. Stopping the watcher kills the
  worker, and starting it again now runs the command again; cancelling
  is a hand edit of the status while the watcher is stopped.
