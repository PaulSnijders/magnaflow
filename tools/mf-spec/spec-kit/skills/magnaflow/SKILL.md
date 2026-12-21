---
name: magnaflow
description: "How this project is run by MagnaFlow (mf-worker, mf-watch, mf-run, mf-cockpit): the `.magnaflow/` files, `config.yml` (build, test, agent, run services, stable instance) and `actions.yml` (named jobs started from the cockpit or on a schedule). Use when creating or changing a MagnaFlow action, turning nightly dreaming on or off, editing `.magnaflow/config.yml`, or when the user asks what MagnaFlow can do or why the worker, watcher or an action behaves as it does."
---

# MagnaFlow in this project

This project's deviations from this skill are in `docs/specs/PROJECT.md` under `## magnaflow`; they win.

MagnaFlow is a set of small tools that run this repo's prompt lane
(`docs/prompts/`) on a machine:

- **mf-watch** polls the lane. It hands each `ready` cmd to the worker,
  one at a time, then runs the project's due or requested actions. With
  `git_sync` on it pulls first, and pushes and pulls again after each
  cmd, so a finished cmd reaches the remote at once and the next cmd is
  run as the remote has it now. A rebase conflict goes to the
  `resolve-conflicts` action, when the project has one (`actions.md`).
  With `git_sync` it also follows a work branch that was deleted on the
  remote to its numbered successor (`fase10` to `fase11`), and
  otherwise stays put.
- **mf-worker** executes one cmd: the agent plans and implements it, then
  the build and test commands from `config.yml` run, and the worker
  commits the result and sets the status. `mf-worker action <name>` runs
  one action.
- **mf-run** stops the project's own dev processes before a worker run
  and starts them again after it. Optionally it also keeps a published
  *stable instance* running that a worker run never stops.
- **mf-cockpit** is the window: the lane, the run evidence, and the Run,
  Watcher and Actions cards.

The tools need not be installed on the machine where you write cmds,
config or actions. They only need to be installed where the watcher runs.

## Files

| File | In git | Owned by |
|---|---|---|
| `.magnaflow/config.yml` | yes | the project: build, test, agent, run |
| `.magnaflow/actions.yml` | yes, optional | the project: named jobs |
| everything else in `.magnaflow/` | never | the tools, machine-local |

The machine-local rest is the worker's per-cmd logs, `session.yml` and
`state.yml`,
the watcher's log and lock, mf-run's `run/` and `stable/`, and the
actions' `.log`, `.last.yml` and `.request`. `.gitignore` carries:

```gitignore
.magnaflow/*
!.magnaflow/config.yml
!.magnaflow/actions.yml
```

Never commit or hand-edit the machine-local files. Read them to answer
"why".

## A cmd that stays `running`

A worker that is killed (the watcher was stopped, an install, the
watcher's timeout, a reboot) leaves its cmd `running`. While it runs,
the worker keeps `.magnaflow/<id>/state.yml` with its own process, the
phase and the attempt.

- **By itself**: at its next poll mf-watch asks `mf-worker recover
  <id>`. When that worker is gone and the tree is clean, the cmd goes
  back to `ready` at the cost of one attempt and is run again. When the
  attempts are used up it ends `aborted`. The watcher's log says
  `recovering` and then the outcome.
- **A human is needed** when `recover` refuses; the log and the
  notification `<id>: stale running` give the reason. Changes in the
  tree: commit or discard them. On a work branch: check out the
  orchestration branch. No `state.yml`: the cmd is run by hand
  (`/cmd-go`) or on another machine, and no tool touches it; when it is
  really dead, set `status:` by hand and commit.
- **By hand** it is the same command: `mf-worker recover <id>` in the
  project root, or Reset to ready in the cockpit. `mf-worker run` on a
  `running` cmd is always refused.
- Stopping the watcher does not cancel a cmd: the next start runs it
  again. To cancel, stop the watcher and set the status by hand.

## Standing rules

- **Leave the tree clean.** The worker and every action refuse to start
  on a dirty tree, and an action that leaves it dirty has failed.
  Untracked files count.
- **Code work goes through a cmd in the lane.** An action that wants code
  changed writes a cmd file. It does not edit the code itself.
- **Nothing installs, updates or restarts the MagnaFlow tools**: no cmd,
  action, build or test. The human rolls them out by hand.
- Project-specific notes go in the project's own `CLAUDE.md`. This skill
  is overwritten by every spec-kit update; where
  `docs/specs/PROJECT.md` has a `## magnaflow` section, it wins over
  this skill.

## Topics

| Read | When |
|---|---|
| [config.md](config.md) | editing `.magnaflow/config.yml`: build/test commands, agent, agent profiles, `run.services`, `run.stable`, hooks, the release chain |
| [actions.md](actions.md) | creating, changing or debugging an action in `.magnaflow/actions.yml`; turning nightly dreaming on or off (*Dreaming*) |
