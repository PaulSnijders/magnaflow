# Technical

`mf-worker recover <cmd-id>` sets an interrupted run back: a command
that is `running` although no worker holds it any more, because the
worker was killed (a watcher stop, an install, a timeout, a reboot). It
is the one place that decides whether that is safe. mf-watch calls it
by itself and the cockpit's Reset to ready button calls it; by hand it
is the same command. What "interrupted" means is in
[evidence layout](../concepts/evidence-layout.md#state-yml).

## Usage

```text
mf-worker recover <cmd-id> [--project <path>]
```

Arguments as for [run](run.md#usage).

## Order

Config, the work-branch guard and the id lookup come first, as for
`run`. On a work branch `recover` is refused like any other refusal
here (exit 3, one `refused:` line). A `hooks.after_run` script that
does not resolve is exit 2, as in the run's preconditions. Then, and
nothing is written until all of these pass:

1. The status is `running`. Any other status is refused.
2. `.magnaflow/<id>/state.yml` exists. Without it no worker on this
   machine claimed the run, so it is not this machine's to judge (it
   may be running by hand or elsewhere): refused. A file that names no
   process (no readable `pid` and `started`) proves nothing either:
   refused.
3. That worker is not live. A live one is refused, naming its PID.
4. The working tree is clean (`git status --porcelain` is empty; a
   `state.yml` itself never counts). A
   dirty tree is refused: what the interrupted agent left behind is for
   a human to commit or discard, never for a new run to build on
   unseen.

Then `attempts:` goes up by one, so an interruption costs an attempt
and a command that keeps getting killed stops:

- **Below `max_attempts`**: the status becomes `ready`, committed alone
  as `mf-worker: <id> -> ready (interrupted, attempt n/m used)`, and
  the invoking branch is pushed as after any outcome commit. Nothing
  else runs. The next run starts as any run from `ready` does; there is
  no session to resume, because an interrupted run never wrote its
  `session.yml`.
- **At `max_attempts`**: the command ends `aborted` through the run's
  own terminal step ([worker run](../concepts/worker-run.md#the-run)
  steps 7 and 8): the fallback rst, whose summary says it was
  interrupted n times, `mf-run start` when configured, the commit
  `mf-worker: <id> -> aborted (interrupted, n attempt(s))`, the push
  and the after-run hook. No promote.

Either way `state.yml` is deleted.

A `recover` that is refused, or that fails, leaves `state.yml` as it
is.

`recover` never looks at why the worker died and never continues the
interrupted work. A branch-mode run killed during implementation
leaves the copy on its work branch, where the work-branch guard
refuses; a run killed with changes in the tree is refused on step 4.
Both stay `running` until a human has dealt with the tree.

## Exit codes

Subset of [design](../concepts/design.md#shared-conventions):

| Code | Meaning |
|---|---|
| 0 | set back to `ready` |
| 1 | ended `aborted` (attempts used up) |
| 2 | usage error, config missing or invalid, unknown id, malformed command |
| 3 | refused, nothing changed |
| 4 | git unavailable, or a git failure (the command may be left `running`) |

## Output

One line on stdout, prefixed `[<id>]`, says what happened: `interrupted
run set back to ready (attempt 1/3 used)` or `interrupted 3 times:
aborted`. A refusal is one stdout line `refused: <reason>`, which
mf-watch and the cockpit show as it is: `<id> is done, not running`,
`<id> was not claimed by a worker on this machine`, `<id> is still
running (pid 48213)`, `the working tree has changes (4 paths)`. The
two others: `<id> has an unreadable state.yml` and `the working copy
is on '<branch>', the work branch of <other id>`. Lines before the
outcome line (the push, and at `max_attempts` `mf-run start` and the
hook around it) are prefixed `[<id>]` too; after a set-back the outcome
line is the last one.

Why: decisions/0028-interrupted-runs-recover-themselves.md
