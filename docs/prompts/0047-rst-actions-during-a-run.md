---
title: "Actions that do not touch the tree may run during a worker run"
cmd: 0047-cmd-actions-during-a-run.md
done: 2026-12-09
summary: "An action with tree: none now runs beside a build (mf-watch starts it while a worker run is in flight; the guards do not refuse it). After the self-update, do the manual check from the cmd: a tree: none script on every_minutes: 1 should keep logging during a build."
---

# 0047 — result

Implemented as planned; no pln file was written. All four solutions build
without warnings and their tests pass (worker 370, mf-watch 189, mf-run
105, cockpit 565); `node scripts/spec_lint.mjs` reports 0 problems. The
human check under Verify (a `tree: none` script during a real build) is
not done: it needs the self-updated worker and watcher.

## What changed

**Worker** (`Actions/ActionsFile.cs`, `Actions/ActionRunner.cs`)

- `tree` is parsed into `ActionDefinition.TreeNone`. Any value other
  than `none` is invalid (`tree '<x>' must be none (or left out)`); a
  prompt action with `tree: none` and no `profile` is invalid
  (`tree none on a prompt action needs a profile with access: read`).
- Step 2: a `tree: none` prompt whose profile is `access: write` gives
  exit 2 with the same sentence plus `; profile '<name>' has access:
  write`. This is at run time because `ActionsFile` does not read
  `config.yml`, the same place the unknown-profile check already lives.
- Step 3: both guards are skipped for `tree: none`. The worker still
  reads whether the tree was clean (`cleanBefore`).
- Step 6: for `tree: none` the dirty check runs only when `cleanBefore`
  and a fresh lane scan finds no `running` command. Exit codes are
  unchanged.

**mf-watch** (`Actions/WatchActions.cs`, `Watch/WatchLoop.cs`)

- `WatchAction.TreeNone`, with the same two validation rules as the
  worker (it cannot check `access`, it never reads `config.yml`).
- `RunOneAsync` starts the worker spawn and waits in slices
  (`besideSlice`, default 1 s, a new optional constructor argument so
  tests use 5 ms). Each slice calls `StartBesideAction`: a pending
  request for a `tree: none` action first (looked for every slice), else
  a due one (looked for at the start of the wait and then every
  `interval_min`; when one was started the schedule is looked at again
  as soon as it finishes, so two due actions follow each other at once).
- The one action in flight lives in `_besideAction`. `RunBesideAsync`
  is its whole life: spawn through the existing outcome code
  (`SpawnActionAsync`, split out of `RunActionAsync`), then delete the
  request file. It never throws; nobody may be awaiting it.
- Poll step 5 skips every `tree: none` action (request or schedule)
  while one is still in flight, so the same action cannot start twice.
  Its request file stays until its run ends.
- `IsDispatching` is now `_dispatching || an action runs beside`, so the
  first-Ctrl+C hint also shows for such an action.
- `RunAsync` wraps the loop in try/finally and awaits an in-flight
  beside action before it returns (also for `--once`), logging
  `waiting for action <name> to finish`.
- The beside action's outcome runs on a thread-pool continuation, so
  `_loggedRefusals`, `_undeletedRequests` and the per-run `notAgain`
  set are touched under one lock (`_gate`). Nothing else is shared.
  There is still no thread of mf-watch's own and at most one extra
  child process.

**Cockpit** (`Actions/ActionsFileLite.cs`, `wwwroot/assets/pages/project.js`)

- The schedule text ends with ` · no tree`. The same validation, and
  because the cockpit does read `agent.profiles`, a `write` profile is
  the row's error.
- Run was never blocked by a running command, neither in the endpoint
  nor on the page, so nothing had to be lifted. Only the button's
  `title` differs for a `tree: none` action ("runs at once, also beside
  a running command"). The page recognises the action by the schedule
  text ending in `· no tree`; no DTO field was added.

**Docs**

- Specs: `concepts/actions.md`, `worker/action.md`, `watch/mf-watch.md`
  (new section "Beside a worker run", steps 4 and 5, Shutdown),
  `cockpit/project.md#actions`; a line in `docs/specs/STATUS.md`.
- `docs/decisions/0026-tree-none-actions-beside-the-worker.md`. It
  supersedes one part of 0019, so 0019 keeps `status: accepted` and got
  one pointer line under its title; 0026 has no `supersedes:`
  frontmatter, because that field means the whole record.
- Kit skill `tools/mf-spec/spec-kit/skills/magnaflow/actions.md`, the
  installed copy `.claude/skills/magnaflow/actions.md` (identical), and
  `tools/mf-spec/spec-kit.zip` rebuilt with the command from the root
  `CLAUDE.md`. That command runs `git add tools/mf-spec/spec-kit`, so
  that one path is staged; nothing was committed. The kit version was
  not bumped (skill text only, as in 0044D).

**Tests added**

- Worker: guards do not refuse; not judged on a tree that was dirty
  before; not judged while a command runs afterwards; dirtying a clean
  idle tree is `failed (left the tree dirty)`; a `tree: none` prompt
  with a read profile runs beside a running command; without a profile
  or with a write profile it is exit 2; the two parser rules.
- mf-watch, new `WatchLoopBesideTests.cs` (the fake process runner got
  `OnRunExecutableAsync` so a run can stay in flight): a due `tree:
  none` action starts during the run and one without it does not; two
  run one after the other; the worker ending first does not block the
  poll (the next command is dispatched while the action still runs); a
  request runs during the run and a request for another action waits;
  an exit 2 is not retried during the same run; shutdown starts no new
  one and waits for the one in flight. Plus two in
  `WatchLoopActionsTests.cs` (validation; in the poll it runs as any
  action).
- Cockpit: `· no tree` and the three validation errors.

## Self-answered questions

- **Shutdown: wait or kill?** Wait, as for a worker run. A kill leaves
  a log block without a result line, no `last.yml`, and possibly an
  agent halfway through a board write. Bounded by
  `worker_timeout_minutes`; a second Ctrl+C still ends mf-watch hard.
- **What is "its normal short interval"?** Due schedules: at the start
  of the wait, then every `interval_min_minutes`. Requests: every ~1 s
  slice (one directory listing), so the Run button answers at once.
- **Is the wake file consumed during a run?** No. "Only a sleeping loop
  consumes it" stays true; a wake written during a run cuts the next
  sleep short, as before.
- **Which waits count?** Only a command's worker run (`mf-worker run`).
  Nothing starts beside an ordinary action or the `on_conflict` action.
- **Where is `access: read` checked?** No profile at all: all three
  readers, from `actions.yml` alone. A `write` profile: the worker at
  run time (exit 2) and the cockpit row. mf-watch cannot know and starts
  the action; this is written into the existing exception in
  `concepts/actions.md`.
- **What stops a tight loop on such an exit 2?** An action that ends
  without having run (exit other than 0 and 1) is not started again
  during the same worker run; the next regular poll retries it, and
  notifies `action <name>: failed` each time, as an exit 2 always did.
- **When is a request file deleted?** When its run ends, not when it
  starts, so the cockpit shows *queued* for the same span as in the
  poll.
- **What happens in step 5 while a beside action is still running?**
  `tree: none` actions are skipped there (requests stay); the others
  run as usual, and may overlap it. That is allowed: it does not touch
  the tree.
- **Can two `mf-worker action` processes corrupt each other's files?**
  No. The log, `last.yml` (also its `.tmp`) and the request carry the
  action's name, and mf-watch never runs one action twice at once. The
  agent runner writes no shared file.
- **Is `git add` allowed here?** The zip recipe in the root `CLAUDE.md`
  needs it and the rules forbid only commit, branch, checkout and push,
  so it was run for `tools/mf-spec/spec-kit` only.

## Uncertain, or worth a look

- A beside action that outlives its worker run can end while an
  ordinary action from step 5 is running. If that ordinary action
  leaves the tree dirty at that moment, the `tree: none` action's
  post-run check may blame it too (`failed (left the tree dirty)`). The
  cmd defines the check by "no command running", so this is as
  specified; it is a narrow window and both would be reported.
- By hand, a human can still start the same action twice at once
  (`mf-worker action x` while the watcher runs `x`). Then two processes
  append to one log. Not new in kind, but `tree: none` makes it
  possible during a build. Not in scope.
- The page detects `tree: none` from the schedule text. If the row ever
  needs more than a title, add a `noTree` field to `ActionDto`.
- The new mf-watch tests use real time (5 ms slices, 10 s patience) and
  a few fixed 50–100 ms waits for "nothing else started". They passed
  in repeated runs here; on a very slow CI machine those fixed waits
  can only make a test pass too easily, not fail.
