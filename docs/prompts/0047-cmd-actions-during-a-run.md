---
title: "Actions that do not touch the tree may run during a worker run"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/actions.md
  - docs/specs/worker/action.md
  - docs/specs/watch/mf-watch.md
  - docs/specs/cockpit/project.md
attempts: 1
---

## Context

A project (the-thing) runs agents that judge board items as prompt
actions: a product manager, a technical screen, a plan reviewer. They
read the project and write only to the board, through `magnaboard`.
They never touch the working tree.

Today every action waits for the worker: mf-watch runs actions inside
its single-threaded poll, and `mf-worker action` refuses while a
command is `running` or the tree is dirty. That is right for an action
that edits or commits. For a board-only action it means an idea waits
half an hour for an unrelated build.

This cmd depends on 0044 (agent profiles): a prompt action is only
allowed to run beside a build when its profile makes writing
impossible.

## Task

### 1. `tree: none` in `actions.yml`

```yaml
actions:
  gate-evaluate:
    every_minutes: 5
    condition: scripts/actions/board-has
    condition_args: ["Evaluate"]
    profile: gate          # 0044; must have access: read
    tree: none             # this action does not touch the working tree
    prompt: |
      Follow .claude/skills/factory/evaluate.md.
```

- `tree` is `none` or absent. Any other value makes the action invalid.
- A `prompt` action with `tree: none` needs a `profile` whose `access`
  is `read`; otherwise the action is invalid, with a message that says
  so. A `script` action with `tree: none` is taken at its word.
- For such an action the two guards do not apply: a `running` command
  and a dirty tree do not refuse it.
- The tree check **after** the run applies only when no command is
  `running` at that moment and the tree was clean before the action
  started; then a dirty tree is `failed (left the tree dirty)` as
  today. During a build the tree is the builder's and cannot be judged.
- A `tree: none` action must not commit, pull or push. This is not
  checked.

### 2. mf-watch runs them beside the worker

- While mf-watch waits for a worker run it spawned, it keeps checking,
  at its normal short interval, for `tree: none` actions that are due
  or requested, and runs them as it does now (`mf-worker action <name>
  --trigger …`), **one at a time**, beside the worker. Their output is
  logged as today.
- Everything else waits for the poll, as now: actions without
  `tree: none`, dispatch, `git_sync`.
- When the worker run ends while such an action is still running, the
  poll goes on (sync, next command) without waiting for it. A second
  `tree: none` action does not start until the first is done. Shutdown
  waits for it or kills it, the way the watcher treats a worker run on
  shutdown today; say in the plan which, and why.
- Due rules, conditions, requests, `last.yml` and the log are unchanged.
  Check that two `mf-worker action` processes for *different* actions
  cannot corrupt each other's files; the files are per action, so this
  should already hold.

### 3. Cockpit

- The action row shows `· no tree` after the schedule for such an
  action.
- **Run** for a `tree: none` action is enabled while a command runs
  (it still needs a watcher).

### 4. Specs, in the same commit

- `docs/specs/concepts/actions.md`: the key, the guards, the post-run
  check, and "When an action runs".
- `docs/specs/worker/action.md`: order steps 3 and 6.
- `docs/specs/watch/mf-watch.md`: the wait on a worker run, and
  shutdown.
- `docs/specs/cockpit/project.md#actions`: the row and the button.
- A short decision record that supersedes the "an action never overlaps
  a worker run" part of decision 0019 for `tree: none` actions only.
- The kit skill, the installed copy and `spec-kit.zip`, as the root
  `CLAUDE.md` describes.

## Must not change

- An action without `tree: none` behaves exactly as before, including
  "never overlaps a worker run".
- mf-watch stays the only scheduler; no second daemon, no thread pool:
  one extra child process at a time.
- Exit codes of `mf-worker action`.

## Verify

- xUnit, worker: with `tree: none` the guards do not refuse; the
  post-run check runs only without a `running` command and with a
  clean tree before; a prompt action with `tree: none` and no profile,
  or a `write` profile, is invalid.
- xUnit, mf-watch (through the existing process seam): a due
  `tree: none` action starts while a fake worker run is in flight; an
  action without it does not; two due `tree: none` actions run one
  after the other; the worker run ending first does not block the
  poll.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update**: in a project with a `tree: none`
  script action on `every_minutes: 1` that only prints the time, queue
  a command and see in the action log that it kept running during the
  build.

## Not in scope

- Running two worker runs, or any action that writes to the tree, in
  parallel.
- Enforcing that a `tree: none` script really leaves the tree alone
  during a build.
