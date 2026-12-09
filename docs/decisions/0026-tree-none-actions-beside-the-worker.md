---
date: 2026-12-09
topic: watch, worker, actions
status: accepted
---

# 0026 — An action that does not touch the tree may run beside a worker run

Supersedes one part of 0019-actions-run-by-watch.md: "an action can
never overlap a worker run". That still holds for every action without
`tree: none`. 0019 itself stays accepted.

## Situation

A project runs agents that judge board items as prompt actions: a
product manager, a technical screen, a plan reviewer. They read the
project and write only to the board. Under 0019 every action waits for
the worker, because the worker and the actions share one working copy.
For these actions that means an idea waits half an hour for an
unrelated build, while nothing they do could disturb it.

## Options

1. **Leave it.** Serialization stays free and total.
2. **A second scheduler** (an OS timer, or a second watcher) for
   board-only jobs. It gives up the button, the log and the one place
   that knows what runs.
3. **A flag per action, `tree: none`**, and mf-watch starts such an
   action while it waits for a worker run: one extra child process at a
   time, no thread pool.
4. **A separate worktree per action**, so that any action could run in
   parallel. That is new machinery for git state, and commits from two
   trees meeting on one branch.

## Measurement

- **The reason for serialization was the tree** (0019: dirty tree,
  locked ports, rebase conflicts). An action that does not touch the
  tree has none of these, so the reason does not apply to it.
- **The claim can be enforced for a prompt.** Agent profiles (0025)
  make a `read` agent unable to write. So a prompt action only gets
  `tree: none` with a `read` profile, and an invalid combination is
  refused, not trusted. A script is taken at its word; a script that
  lies writes into the builder's commit, which is visible and its
  author's fault.
- **mf-watch stays the only scheduler** and still executes nothing
  itself. The by-hand path is unchanged: `mf-worker action <name>`.
- **The files are per action** (`<name>.log`, `<name>.last.yml`,
  `<name>.request`), and mf-watch never runs the same action twice at
  once, so two `mf-worker action` processes cannot write the same file.
- **Shutdown waits** for such an action, as it does for a worker run: a
  kill would leave a log block without a result and an agent halfway
  through a board write.

## Choice

Option 3. The guards and "never overlaps a worker run" remain the rule;
`tree: none` is the declared exception, enforced by a `read` profile
where it can be.

Current behavior: `specs/concepts/actions.md`, `specs/worker/action.md`,
`specs/watch/mf-watch.md#beside-a-worker-run`,
`specs/cockpit/project.md#actions`.
