---
date: 2026-12-09
topic: watch, worker, cockpit, lifecycle
status: accepted
---

# 0028 — An interrupted run is set back by the tools, not by a human

Supersedes one part of 0006-mf-watch-design.md: "a stale `running` is
never picked up again: it is surfaced and left to the human". 0006
itself stays accepted.

## Situation

On 2026-12-09 a command in a customer project showed `running` for two
hours with a clean tree. Its worker had been killed 32 seconds after it
started: the self-update published a new build, saw no command running
when it began, and stopped the watchers a minute later, by which time
the watcher had dispatched the next command. mf-watch logged the stale
`running` once. The cockpit showed `running` with a duration that kept
counting. The scheduled actions of that project were refused and the
self-update was blocked, both until a human would edit the status by
hand on a machine nobody sits at.

A worker is killed by ordinary things: a watcher stop, an install,
`worker_timeout_minutes`, a reboot. 0006 treated the result like
`questions`: the human is at bat. But for `questions` the human has
something to decide. Here there is usually nothing to decide, only
something to notice.

## Options

1. **Leave it to the human, but show it** in the cockpit, with a reset
   button.
2. **The tools set it back themselves** when it is provably safe, and
   leave it to the human only when it is not.
3. **Continue the interrupted work**: resume the agent session in the
   tree as it was left.

## Measurement

- What must never happen: a second executor on a command that someone
  is still working on. `running` alone does not prove a dead worker: a
  by-hand `/cmd-go` claims `running` with no worker process at all, and
  a run on another machine looks the same after a pull. So the proof
  has to be positive: a worker on this machine claimed the run, and
  that process is gone.
- What must stay bounded (principle VI): a command that kills its own
  worker every time must stop by itself.
- What a new run may build on: only what a human could have seen. Half
  an implementation in the tree is not that.
- 0006's standing invariant: everything automated stays something a
  human can do by hand.

## Choice

Option 2, with option 1's button as the way on where the tools refuse.

- The worker records its own process in `.magnaflow/<id>/state.yml`
  before it claims a command, and one worker subcommand,
  `mf-worker recover`, decides: `running`, a `state.yml` whose process
  is gone, and a clean tree. Then back to `ready`.
- It costs one attempt, and at `max_attempts` the command ends
  `aborted`. That is the bound.
- mf-watch asks for it at a poll and the cockpit on a click. Neither
  writes a status: the worker stays the only tool that moves a command
  out of `running`. By hand it is the same command.
- A tree with changes, a copy left on a work branch, or a `running`
  without a `state.yml` is refused and waits for a human, as before.

Option 3 was not taken: it needs the session id recorded mid-run and a
judgement about a half-finished tree. Starting over loses the
interrupted work of that attempt, which on a clean tree is planning
only.

One consequence is deliberate: stopping a watcher still kills its
worker, and starting it again now starts that command again. Stopping
the watcher is therefore no longer a way to cancel a command.

Current behavior: `specs/worker/recover.md`,
`specs/concepts/evidence-layout.md#state-yml`,
`specs/watch/mf-watch.md#one-poll`.
