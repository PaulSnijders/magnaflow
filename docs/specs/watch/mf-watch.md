# Technical

`mf-watch` is the dispatcher: a long-running loop over one project that
polls the lane, hands every `ready` command to mf-worker, and tells the
human when they are at bat. It reads frontmatter statuses and exit codes,
nothing else. The worker's own status transitions are the only truth
about what happened. Everything it automates (pull, run, push, notice) a
human can do by hand.

## Usage

```text
mf-watch [--project <path>] [--config <path>] [--once]
```

- `--project`: the project root holding `docs/prompts/`; default the
  current directory. One process watches exactly one project. Several
  projects means several processes, see
  [watch supervision](../concepts/watch-supervision.md).
- `--config`: the machine `magnaflow.yml`; default the lookup in
  [machine config](../concepts/machine-config.md#lookup-order). Only the
  `watch:` section is read.
- `--once`: one poll, then exit. For validation, or for an OS scheduler
  instead of the loop. A scheduler loses the adaptive backoff and the
  per-process stale-running memory (below).
- A flag that expects a value but is the last argument counts as unknown.

## Config (`watch:`)

```yaml
watch:
  git_sync: false            # pull before the scan, push after dispatch
  on_conflict: resolve-conflicts  # action run on a rebase conflict; null = off
  follow_branch: true        # move on when the branch is deleted on the remote
  worker:
    command: mf-worker       # swap for a stub to test without an agent
    args: []                 # appended after `run --project <root> <id>`
  notify_command: null       # shell template with {title} and {message}
  interval_min_minutes: 1
  interval_max_minutes: 15
  idle_grace_minutes: 30
  worker_timeout_minutes: 120
```

Every field is optional. A missing file means all defaults. Validation
refuses only a non-positive `interval_min_minutes`, and an
`interval_max_minutes` below `interval_min_minutes` when both are set. A
max that is only lower than the *default* min is clamped up to min
silently. `git_sync` is an explicit setting, never detected: on the
machine where commands are authored the copy is already current. On a
remote worker machine, pull is the inbox and push the outbox.
`on_conflict` only matters with `git_sync` on, see
[git sync](#git-sync). Default `resolve-conflicts`; `null` or an empty
string turns it off. `follow_branch` also only matters with `git_sync`
on, see [branch follow](#branch-follow).

## One poll

1. `git_sync`: `git pull --rebase --quiet`. The flag is explicit, so the
   repo's own `pull.rebase` does not matter. "New commits" means `HEAD`
   moved. See [git sync](#git-sync) for a failed pull, and
   [branch follow](#branch-follow) for a branch that no longer exists
   on the remote.
2. Scan `docs/prompts/` for `NNNN[B-Z]?-cmd-<name>.md`, in ordinal
   filename order. The id is `NNNN[B-Z]?-<name>`, so a follow-up such as
   `0005B` is just another id. Only the frontmatter `status` and `title`
   are read. Status is trimmed and lowercased. A file with missing or
   invalid frontmatter is skipped with a `scan warning:` log line.
   The scan runs even when the pull failed.
3. A `running` command at a scan is not a run of this mf-watch: it runs
   one worker at a time and waits for it. It may be an interrupted run.
   Only when the pull succeeded (or `git_sync` is off), mf-watch asks
   the worker to set it back: it spawns
   `<worker.command> recover --project <root> <id> <worker.args...>`
   ([recover](../worker/recover.md)), logged prefixed `[<id>]` after
   one line `[<id>] found 'running' with no run in flight — recovering`.
   mf-watch decides nothing itself; the exit code is the answer:
   - 0: the command is `ready` again. This counts as activity, and the
     lane is scanned again, so step 4 dispatches it in this same poll,
     in queue order.
   - 1: it ended `aborted`, notified as after a run.
   - 3: refused (changes in the tree, a worker that is still live, or
     no worker of this machine claimed it: it runs by hand or
     elsewhere). The command stays `running`, and the human is told
     once, with the worker's reason.
   - anything else: `<id>: error`.

   Once per interruption: an id is not tried again by this process
   until mf-watch has dispatched it once more (also after an error).
   The scans after a dispatch ask too, so a run that mf-watch itself
   timed out is set back in the same poll and dispatched at the next
   one. So a refusal does not
   repeat every poll; after the human has cleaned up, the cockpit's
   Reset to ready (or `mf-worker recover` by hand) is the way on.
4. Only when the pull succeeded (or `git_sync` is off): the first
   `ready` command in scan order, strictly one at a time: spawn
   `<worker.command> run --project <root> <id> <worker.args...>` in the
   project root. Each output line is logged prefixed `[<id>]`. While
   that run is awaited, `tree: none` actions may run
   [beside it](#beside-a-worker-run). Then
   re-read that one file's status. A worker exit of 0 or 1 that leaves
   `questions`, `done` or `aborted` is normal. Anything else is an error:
   another exit code, a timeout after `worker_timeout_minutes`, or any
   other status.
   With `git_sync` on, every finished command is synced at once: push
   (with the rejection retry below), then pull. Then the lane is scanned
   again and the next `ready` command is taken. So each command reaches
   the remote as soon as it is done, a command queued or edited on
   another machine meanwhile is run as it is on the remote now, and a
   command readied during a run is picked up in the same poll. A pull
   that fails here (also the rebase-pull of a rejected push) ends
   dispatch for this poll, like a failed first pull: no scheduled
   actions and no final push. Each id is dispatched at most once per poll: a worker that
   leaves its command `ready` (refused) does not loop.
5. [Actions](../concepts/actions.md), only when
   `.magnaflow/actions.yml` exists: first every pending
   `.magnaflow/actions/<name>.request`, even when the pull failed, then
   every due scheduled action, but only when the pull succeeded (or
   `git_sync` is off). Each one runs strictly one at a time:
   spawn `<worker.command> action --project <root> <name> --trigger
   manual|schedule <worker.args...>`, logged prefixed `[action <name>]`,
   bounded by `worker_timeout_minutes`. mf-watch writes no spawn line of
   its own: the worker's `started` line shows the run, so a refusal is a
   single log line. A request file is deleted after its spawn, whatever
   the outcome. A request for a name that is not in `actions.yml`, for an
   invalid action, or while `actions.yml` does not parse, is deleted and
   logged as skipped. A
   request file that cannot be deleted (held open on Windows) is retried
   as a delete on the next poll, never run again. Exit 3 (refused) is
   logged once per action and reason, and the memory clears once the
   action runs. A worker stdout line `skipped: <reason>` is the
   action's [condition](../concepts/actions.md#condition) at work: with
   exit 0 it is only logged (a skip, not activity), with exit 1 it raises
   `action <name>: condition error` instead of `failed`. Due is computed
   from the later of `run_at` and `skipped_at`, so a skip settles its
   slot. An `actions.yml` that does not parse logs
   `actions.yml: <error>; actions skipped` once per file modification
   time and never stops the loop. An invalid action (a bad `cron`,
   two schedules, …) logs `actions.yml: action '<name>': <error>;
   action skipped` once per file modification time; the other actions
   run as usual. `cron` is due as in
   [actions](../concepts/actions.md#when-an-action-runs). An action that moved `HEAD` counts as
   activity. While a `tree: none` action is still running
   [beside the poll](#beside-a-worker-run), this step starts no
   `tree: none` action and leaves their requests in place; the other
   actions run as usual.
6. `git_sync`: `git push --quiet`, after every poll whose pull succeeded,
   even when nothing ran.

## Beside a worker run

An action with [`tree: none`](../concepts/actions.md#the-file) does not
touch the working tree, so it does not have to wait for a build. This
is the only thing mf-watch ever runs next to a worker run, and it is
one extra child process at most.

- While mf-watch waits for a command's worker run (step 4), it looks
  for `tree: none` actions to start: a pending request every ~1 s, and
  due schedules at the start of the wait and then every
  `interval_min_minutes`. Requests come first, then due actions in file
  order. The due rules are the poll's.
- It starts one, as `<worker.command> action --project <root> <name>
  --trigger manual|schedule <worker.args...>`, and does not wait for
  it. Output, the `skipped:` line, the result and the notifications are
  as in step 5. A request file is deleted when its run ends, so the
  cockpit shows *queued* until then.
- One at a time: the next one starts only when the one before is done.
  When several are due, the second follows the first at once.
- When the worker run ends first, the poll goes on (sync, rescan, next
  command, step 5, push) without waiting for the action. It may still
  be running during the next worker run, during the sleep and into the
  next poll; until it is done no other `tree: none` action starts,
  there or in step 5.
- An action that the worker did not run (any exit other than 0 and 1,
  such as the exit 2 for a profile that is not `read`) is not started
  again during the same worker run. The next regular poll retries it.
- Everything else waits for the poll as before: actions without
  `tree: none`, requests for unknown or invalid actions, dispatch and
  `git_sync`. Only a command's worker run is such a wait; nothing
  starts beside another action or the `on_conflict` action.
- The wake file is not consumed here. A wake written during a run cuts
  the next sleep short, as it always did.

## Git sync

`main` has two writers: the worker here and whoever pushes from another
machine. git sync is built for that, with one rule: only local, unpushed
commits are ever replayed. Nothing on the remote is rewritten, there is
never a force-push, and never a merge commit.

- **Diverged on pull**: the rebase replays the local commits onto the
  remote's. Commits that touch different files go through without a
  word. That is the normal case.
- **Push rejected** as non-fast-forward (`fetch first` /
  `non-fast-forward`; a hook's `remote rejected` is not this): log it,
  `git pull --rebase` once, push once more. A second rejection is a
  `git push failed` notification. Any other push failure is notified
  as before.
- **Conflict**: the rebase stopped. mf-watch runs `git rebase --abort`,
  so the tree is back where it was, and logs `git pull --rebase:
  conflict in <files>; rebase aborted, tree unchanged`.
- **Auto-resolve**: when `on_conflict` names an action that exists in a
  valid `.magnaflow/actions.yml`, mf-watch runs it right away, once per
  conflict state (the same state as below), as
  `mf-worker action <name> --trigger conflict`. This happens on every
  pull that conflicts: the first, the one after a command, and the
  one after a rejected push. The action's exit code is not the verdict;
  a second `git pull --rebase` is. If that pull succeeds, mf-watch logs
  `conflict in <files> resolved by action <name>`, notifies
  `mf-watch: git conflict resolved` (an agent edited both sides, so a
  human should look) and the poll goes on as synced. If it does not
  (the action refused, failed, gave up, or a new conflict), the conflict
  is notified as below, the message naming the action's log, and the
  same state does not run the action again. The state remembered is the
  one after that second pull, since the action may have committed: the
  next poll that finds it unchanged logs `git pull still failing` and
  neither runs the action nor notifies. An action that failed or timed
  out also raises its own `action <name>: failed`. Without such an action the
  conflict is notified once and resolving it is the human's job.
- **No dispatch on an unsynced tree**: when the pull fails, for a
  conflict or any other reason (offline, no upstream, a dirty tree,
  which a rebase refuses), the poll still scans, then logs `dispatch
  skipped: the working copy could not be synced` and runs nothing: no
  command and no `recover`. It does not push either: the push would only
  be rejected again. The next poll whose pull succeeds dispatches and
  pushes.
- **Once, not every poll**: a pull failure notifies once per state. The
  state is the failure kind (conflict or other) plus local `HEAD` and
  upstream `HEAD`. A later poll with the same state logs `git pull still
  failing, state unchanged since the last notice` and does not notify.
  A changed state (the remote moved, the human committed) notifies once
  more. A successful pull clears the state. It is per-process memory,
  like stale-running.
- A rebase that cannot even be aborted is a plain pull failure. The
  tree stays mid-rebase, so every next pull fails too and nothing is
  dispatched until a human cleans it up.

Edge: a worker that refuses a command and leaves it `ready` (for example
a dirty tree, exit 3) gets the command dispatched again on every poll,
once per poll.
Each attempt counts as activity and raises an error notification.

## Branch follow

A work branch that is merged and deleted leaves a worker machine on a
branch whose pull fails forever. With `follow_branch` on (the default)
mf-watch moves to the successor by itself, and only then. It never
leaves a branch that still exists on the remote.

On every pull that fails without a conflict, also when the failure was
already notified:

1. The current branch has an upstream (`branch.<name>.remote` and
   `.merge`), and `git ls-remote --heads <remote>` succeeds and does not
   list that upstream branch. Otherwise (also on a detached `HEAD`)
   this is a plain pull failure. The upstream's branch name is the name
   the rule works on, also when the local branch is named differently.
2. **The successor** is a remote branch with the same name shape and
   later numbers. The shape is the name with every run of digits
   replaced by one placeholder, compared exactly: `fase10` and `fase11`
   share a shape, `fase11-fix`, `Fase11` and `dependabot/…` do not. The
   digit runs are compared as numbers, left to right: `fase9` <
   `fase10`, `week49-2` < `week50-1`; the first run that differs
   decides, and leading zeros do not count. A name without a digit has
   no successor. Exactly one later branch is the successor. With none or
   several mf-watch stays where it is. Only remote branches count,
   never a local one.
3. **Guards**: the tree is clean (`git status --porcelain` is empty,
   so an untracked file that is not ignored counts as dirty), and every
   local commit is on the
   remote (`git rev-list HEAD --not --remotes=<remote>` is empty), so
   nothing is left behind on the old branch. Nothing is pruned first:
   after a squash merge the stale remote-tracking ref of the old branch
   is what proves its commits were pushed. A guard that cannot be
   checked (git fails) proves nothing, so that is a plain pull failure.
4. `git fetch <remote>`, `git switch <successor>`, then the pull again.
   The poll goes on as synced, on the new branch's lane, and the switch
   counts as activity. If that pull fails, it is an ordinary pull
   failure on the new branch (`git pull failed`, after the `branch
   switched` notice).

A switch logs `branch <old> is gone on <remote>; switched to <new>` and
notifies `mf-watch: branch switched` with the same sentence. A gone
branch that is not followed logs and notifies `mf-watch: branch gone`
with `branch <old> is gone on <remote>; not switched: <reason>`, once
per state like any pull failure, the reason being part of the state.
The reasons, checked in this order: `no successor`, `several
candidates: <a>, <b>`, `the working tree is dirty`, `<n> local
commit(s) are not on <remote>`, `git fetch failed: <stderr>`, `git
switch failed: <stderr>`. Nothing is dispatched, and
every next poll checks again, so a successor pushed later is picked up.

The old local branch is kept. Numbers that start over (`week52-1` to
`week01-1`) are not later, so that step is a switch by hand in the
[cockpit](../cockpit/project.md#git).

## Adaptive backoff

`BackoffScheduler` is the whole scheduling policy. The interval stays at
`interval_min` while anything happens. Only after `idle_grace` with no
activity does it double per empty poll, up to `interval_max`. Activity
resets both the interval and the idle window at once. Activity means a
pull brought commits, a command was dispatched, or an action moved
`HEAD`. A scheduled action shortens the sleep to its due time without
changing the interval. One that was refused waits for the next regular
poll. Backing off is slow
and waking is instant on purpose: a slow wake-up costs a human waiting
time, a slow back-off costs nothing.

## Wake file

`.magnaflow/mf-watch.wake`: an empty file that cuts the current sleep
short. The sleep runs in ~1 s slices. When the file is found, mf-watch
deletes it (the delete makes it one-shot), logs
`wake requested (.magnaflow/mf-watch.wake) — polling now` and polls.

- A wake is not activity. It resets neither interval nor idle window.
- Only a sleeping loop consumes it. A file written while no watcher runs
  waits for the next instance. `--once` never consumes it.
- If the file is still held open by its writer, the next slice tries
  again.

Writers: `touch` by hand, or the cockpit's
[Check now](../cockpit/project.md#action-row) and an action's
[Run](../cockpit/project.md#actions).

## Instance lock

`.magnaflow/mf-watch.lock`: never two instances on one working copy. A
`--once` racing a running loop is refused too. The open write handle is
the lock, so the OS releases it however the process dies. It is
exclusive on every OS. On Windows the share mode is the lock: others may
open the file for reading only. On Linux and macOS it is an exclusive
`flock`. That is advisory, so plain readers (`cat`) still read the file,
but another .NET `FileStream` is refused, because .NET takes a `flock`
of its own. The cockpit reads the content only on Windows, see
[watch supervision](../concepts/watch-supervision.md#lock-file). While
held, the file contains two lines: the PID, then the
process start time (UTC, round-trip ISO-8601). This is the same shape as
mf-run's PID file, so readers can apply the same PID-reuse guard. On a
clean exit the file is deleted. A hard kill leaves it behind with stale
content. File presence alone therefore does not mean "running", see
[watch supervision](../concepts/watch-supervision.md#lock-file).

## Notifications

`notify_command` is the optional extra channel. Console and log output
always happen. The template is run through the shell (`cmd.exe /d /s /c`
or `/bin/sh -c`) with a 30 s timeout. `{title}` and `{message}` are
substituted verbatim, without quoting. A failing notifier is logged and
otherwise ignored. Pick a non-blocking notifier, because a modal one
stalls the loop.

| Title | When |
|---|---|
| `<id>: done` / `<id>: aborted` | run finished |
| `<id>: questions` | the human must answer |
| `<id>: error` | unexpected exit, timeout or status |
| `<id>: interrupted, queued again` | an interrupted run was set back to `ready`; the worker's line (attempts used) is the message |
| `<id>: stale running` | an interrupted run that `recover` refused to set back; the reason is the message |
| `mf-watch: git pull conflict` | the rebase stopped on a conflict and was aborted, and no `on_conflict` action resolved it; the files are in the message. Once per state |
| `mf-watch: git conflict resolved` | the `on_conflict` action resolved a conflict; the files are in the message |
| `mf-watch: git pull failed` | any other pull failure. Once per state |
| `mf-watch: git push failed` | push failed (also after the rebase-retry) |
| `mf-watch: branch switched` | the branch was deleted on the remote and mf-watch moved to its successor; both names are in the message. See [branch follow](#branch-follow) |
| `mf-watch: branch gone` | the branch was deleted on the remote and mf-watch did not follow; the reason is in the message. Once per state. It takes the place of `git pull failed` |
| `action <name>: failed` | the action exited 1 (failed or timeout), or any exit other than 0, 1 and 3. A refusal (3) is only logged |
| `action <name>: condition error` | the action exited 1 with a `skipped: condition error (…)` line; the reason is the message. A skip (exit 0) is only logged |

The message carries the command's `title:` from its frontmatter. A title
with shell metacharacters reaches the shell as-is.

## Log

`.magnaflow/mf-watch.log` in the watched project is the dispatcher's
diary. It is append-only and never rotated, one line per event in the
form `yyyy-MM-ddTHH:mm:ss <message>` (local time). Every line also goes
to the console. It holds startup (project, config path, `once`), every
pull, spawn, worker and action output line, status outcome, notifier failure,
`sleeping <interval>`, wake and stop. The cockpit tails this file. It is
machine-local and never committed.

## Shutdown

Ctrl+C stops the loop, not the worker. It logs `shutdown requested,
finishing current poll...`. From then on no new poll starts and no
further `ready` command is dispatched, no action is started and no
`recover` is asked for. A sleep ends at once. A worker
already running is left to finish its command, bounded only by
`worker_timeout_minutes`. Its outcome is logged and notified, and the
poll still ends with its `git_sync` push. An action still running
[beside the poll](#beside-a-worker-run) is treated like a worker run:
it is left to finish, mf-watch logs `waiting for action <name> to
finish` and waits for it, also at the end of `--once`. Killing it would
leave its log block without a result and no `last.yml`. Then mf-watch logs
`mf-watch stopped`, releases the lock and exits 0.

While a worker runs (a command, an action in the poll or one beside
it), the first Ctrl+C also logs `worker still running;
Ctrl+C again to abort it`. A second Ctrl+C logs `second Ctrl+C:
aborting` and ends mf-watch hard. The lock file stays behind with stale
content, and mf-watch does not kill the worker itself.

Accepted limitation: in a terminal, Ctrl+C goes to the whole foreground
process group (on Windows: every process on the console), so mf-worker
and its agent receive it too. A worker started from a foreground
mf-watch still dies on the first Ctrl+C and leaves its command
`running`. Under systemd, where there is no terminal, this does not
arise. Detaching the worker from the console (`setsid` /
`CREATE_NEW_PROCESS_GROUP`) was considered and rejected as more spawn
machinery than the case is worth; with a worker running in a terminal,
wait for it or set its command back by hand.

## Exit codes

A subset of the shared table in
[design](../concepts/design.md#shared-conventions). There is no 1: the
outcome of a dispatched command never shows in mf-watch's exit code.

| Code | Meaning |
|---|---|
| 0 | `--once` poll done, or clean shutdown of the loop |
| 2 | usage error, or invalid config (bad YAML, interval rules) |
| 3 | another instance holds the lock for this project |
| 4 | `git_sync` is on but git is not available |

The config is checked before the lock, and the lock before the git check.
A config deprecation notice
([legacy file names](../concepts/machine-config.md#legacy-file-names))
goes to stderr and the log but is never an error.

DRAFT: generated from code, not human-reviewed.

Why: decisions/0006-mf-watch-design.md, decisions/0026-tree-none-actions-beside-the-worker.md, decisions/0028-interrupted-runs-recover-themselves.md
