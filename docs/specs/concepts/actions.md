# Technical

Actions are a project's own named jobs: a script, or a fixed prompt for
the agent, started from the cockpit or on a schedule. They are an
optional extension. A project without `.magnaflow/actions.yml` behaves
exactly as before. mf-watch decides *when* an action runs, `mf-worker
action` runs it ([worker action](../worker/action.md)), and the cockpit
shows it and requests a run ([project page](../cockpit/project.md#actions)).

## The file

`.magnaflow/actions.yml`, committed, identical on every machine:

```yaml
actions:
  check-board:
    description: Sync the board, queue new items as cmds   # optional
    script: tools/check-board        # resolved against the project root
    args: ["--assignee", "paul"]     # optional, passed as argv
    every_minutes: 10                # optional schedule
    timeout_minutes: 30              # optional, default 30
  nightly-deps:
    script: tools/update-deps
    at: "02:30"                      # optional schedule, local time
  dream-learn:
    at: "02:00"
    condition: scripts/actions/commits-since   # optional, schedule only
    condition_args: ["16", "dream:", "review:", "lane:"]
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream learn`.
  dream-inspiration:
    cron: "0 4 * * 0"                # optional schedule: Sunday 04:00, local time
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream inspiration`.
  resolve-conflicts:
    prompt: |
      Run git pull --rebase. Resolve every conflict, build and test,
      finish the rebase and git push.
  screen-board:
    every_minutes: 15
    profile: gate                    # optional, prompt only: an agent profile
    tree: none                       # optional: it does not touch the working tree
    prompt: |
      Judge every new board item and comment on it.
```

- A name matches `[a-z0-9][a-z0-9-]*`; it is used in file names.
- Exactly one of `script` and `prompt`. `script` resolves like an mf-run
  `command`: the literal first, then per OS `.cmd`/`.bat`/`.exe` or
  `.sh` ([mf-run](../run/mf-run.md#config)). `prompt` is sent as is to
  the project's `agent.command`/`agent.args` from `config.yml`, in a
  fresh session.
- At most one of `every_minutes` (positive integer), `at` (`HH:mm`) and
  `cron` (see [Cron](#cron)). None means manual only.
- `condition` (optional, for both kinds) names a script that resolves
  exactly like `script`, with an optional `condition_args` list passed
  as argv. It needs `every_minutes`, `at` or `cron`, because only a
  scheduled run evaluates it, see [Condition](#condition). `condition_args`
  without `condition` is invalid, and so is an empty `condition`.
- `profile` (optional, `prompt` only) names an
  [agent profile](agent-profiles.md) from `agent.profiles` in
  `config.yml`. The agent then runs under that profile's flags instead
  of `agent.args`: a `read` profile cannot write and reads nothing
  outside the project. Without `profile` the prompt runs as before, with
  the builder's rights. `profile` on a `script` action is invalid, and so
  is an empty one or a name that is not a valid profile. The timeout is
  the action's own `timeout_minutes` when written, else the profile's,
  else 30.
- `tree: none` (optional) says the action does not touch the working
  tree: it changes no file, and does not commit, pull or push. The
  [guards](#guards) then do not apply and mf-watch may run it
  [beside a worker run](#when-an-action-runs). `none` is the only value;
  anything else is invalid. A `prompt` action with `tree: none` needs a
  `profile` whose `access` is `read`, so that writing is impossible and
  not just promised; without a profile, or with a `write` one, the
  action is invalid and the error says so. A `script` action is taken
  at its word.
- Validation is per action. An action that breaks a rule above is
  invalid on its own: mf-watch skips it, `mf-worker action` refuses
  that name with exit 2, and the cockpit shows its error in its row.
  The other actions are not affected. Only a file that does not parse
  as YAML, or has no `actions:` section, invalidates every action.
  One exception: mf-watch never reads `config.yml`, so it cannot tell
  that a `profile` does not exist, or that the profile of a `tree: none`
  action is not `read`. It still starts that action, and
  `mf-worker action` refuses it with exit 2 each time.
- `.magnaflow/*` is gitignored, so a project that uses actions needs
  `!.magnaflow/actions.yml` in its `.gitignore`. A new project from the
  cockpit gets the line. Without it the file works on one machine and
  never travels; the cockpit warns about that.

## When an action runs

mf-watch is the only scheduler, and it runs actions inside its poll,
after dispatch and before the push
([one poll](../watch/mf-watch.md#one-poll)). Its loop is single-threaded,
so an action never overlaps a worker run and needs no lock. Queued work
waits for the next poll. The one exception is an action with
`tree: none`, see "Beside a worker run" below.

- **Manual**: the cockpit writes `.magnaflow/actions/<name>.request`
  (empty) and the wake file. Every poll runs each pending request once and
  then deletes the file, whatever the outcome. Requests also run when
  the pull failed: the human asked, and resolve-conflicts exists for
  exactly that state.
- **Scheduled**: only on a poll whose pull succeeded, or with `git_sync`
  off. "Last run" below means the later of `run_at` and `skipped_at` in
  `last.yml`, so a [skip](#condition) settles its slot like a run. Due
  means:
  - `every_minutes: N`: the last run started N minutes ago or more, or
    there is no run yet.
  - `at: HH:mm`: the last run started before the most recent HH:mm
    (local time). Without a run, the watcher's start time counts as the
    last run, so a new machine does not fire a nightly job at noon. A
    watcher that was down at HH:mm catches up once at its next poll.
  - `cron: <expr>`: the first time the expression matches after the
    last run is at or before now (local time). The baseline without a
    run, and the single catch-up, are the same as for `at`. For a weekly
    expression that means a machine that was off on the day runs it
    once at its next poll, even days later.
- **On a conflict**: the action named by mf-watch's `on_conflict`
  (default `resolve-conflicts`) runs as soon as a `git_sync` pull stops
  on a rebase conflict, once per conflict state, whether or not it has
  a schedule. A second pull decides whether it worked, see
  [git sync](../watch/mf-watch.md#git-sync). A project without that
  action keeps the plain conflict notification.
- **Beside a worker run**, only with `tree: none`: while mf-watch waits
  for a command's worker run, it starts such an action when it is
  requested or due, by the same rules as above, one at a time. It does
  not wait for the poll, and the poll does not wait for it
  ([mf-watch](../watch/mf-watch.md#beside-a-worker-run)). Outside a
  worker run it runs in the poll like any other action.
- A due action shortens mf-watch's sleep to its due time. A refused
  action (below) is retried at the next regular poll, never in a tight
  loop.
- "Run" means it got past the guards and its condition. A refusal does
  not count as a run, and is retried. A skip does not count as a run
  either, but it settles the slot.

A project's [release](release.md) chain names some of its actions as
steps; they stay ordinary actions, started through the same request.

## Cron

`cron` is a standard five-field expression, `minute hour day-of-month
month day-of-week`, read in the machine's local time like `at`.

- Fields and ranges: minute 0–59, hour 0–23, day-of-month 1–31, month
  1–12 or `jan`–`dec`, day-of-week 0–7 or `sun`–`sat`, where 0 and 7
  are both Sunday. Names are case-insensitive.
- Each field is `*` or a comma-separated list of items. An item is a
  number, a range `a-b` (`a` ≤ `b`), or either `*` or a range followed
  by a step `/n` (n ≥ 1): `*/15`, `1-5`, `1,3,5`, `9-17/2`, `mon-fri`.
- When both day-of-month and day-of-week are restricted (neither is
  `*`), a day matches if either one matches, as in standard cron.
  Otherwise the restricted one alone decides.
- Anything else is invalid: a wrong field count, a value out of range,
  `?`, `L`, `W`, `#`, macros such as `@daily`, a seconds field. So is
  an expression that matches no time in the next five years
  (`0 0 31 2 *`). The error names the action, the expression and the
  field: `cron '<expr>': <field> <reason>`.
- A local time that a daylight-saving change skips or repeats is
  handled as `at` handles it: one run, never two.

The parser is one small file, duplicated in mf-worker, mf-watch and the
cockpit like the rest of the file format; there is no cron library.

## Condition

A scheduled action with a `condition` runs only when the condition
holds. So "is there anything to do?" lives in the schedule, and no agent
session starts just to find out that there is not.

- Only `--trigger schedule` evaluates it. A button press, a
  `mf-worker action <name>` by hand (default trigger `manual`) and the
  `on_conflict` run never do: a human asked, or the conflict is the
  reason.
- `mf-worker action` evaluates it after the [guards](#guards) and before
  the script or agent starts. A refusal still comes first and is
  retried as before.
- It runs in the project root through the process seam, like a script
  action, with a fixed timeout of 30 s. Its output goes to the action
  log.
- Exit 0: the action runs, in the same log block. Exit 1: **skip**.
  Anything else, a timeout, or a condition script that does not resolve:
  **condition error**. The action does not run in either case.
- A skip and a condition error both write `skipped_at` and `skipped` to
  `last.yml` (`condition`, or `condition error (exit N)`,
  `condition error (timeout)`, `condition error (not found)`). Both
  settle the slot: an `at` action is next due the following day, a
  `cron` action at its next match, an `every_minutes` action after N
  minutes. A broken condition therefore
  errors once per slot, not on every poll.
- A skip is not a failure and does not notify. A condition error
  notifies `action <name>: condition error`
  ([mf-watch](../watch/mf-watch.md#notifications)).
- A condition must not change the tree. It is not checked for that: it
  is a read-only question, and the guards run again before the next
  command anyway.

## Guards

`mf-worker action` refuses (exit 3, nothing run) while any command in
the lane is `running`, or while the working tree is dirty. Inside
mf-watch neither happens during its own worker run. What is left is a
stale `running`, a `/cmd-go` by hand, or a human mid-edit, and in those
cases the action must not touch the tree. mf-watch logs a refusal once
per action and reason and does not notify.

After the run the worker checks the tree again. An action that leaves it
dirty has failed: a dirty tree would make the worker refuse every next
command.

An action with `tree: none` is never refused by these guards: a
`running` command and a dirty tree are not its business. Its check
after the run applies only when the tree can be judged: it was clean
before the action started, and no command is `running` when it ends.
Then a dirty tree is `failed (left the tree dirty)` as for any action.
During a build the tree is the builder's, and nothing is concluded from
it.

## What an action may do

Anything a human could do in the working copy. It may commit. Pushing
is optional, because the poll's `git_sync` push follows. Code changes
by the agent belong in the lane: a script action writes a cmd file
(`status: ready`, optionally with `branch:` so that a human merges an
automatic fix) and commits it, and the next poll dispatches it. A
`prompt` action is meant for work that is not a cmd, such as resolving
a rebase conflict or triage that writes nothing to the tree. A prompt
action that reads text from outside the team (board items, user
feedback) gets a `read` [profile](agent-profiles.md), so that text
cannot make it do what the builder can.

An action with `tree: none` may do none of this: no file in the working
copy, no commit, no pull, no push. It works somewhere else, such as a
board. For a prompt the `read` profile enforces the first part. For a
script nothing is checked during a build: a script that writes anyway
puts its changes into the builder's commit.

## Files

| File | In git | Written by | Holds |
|---|---|---|---|
| `.magnaflow/actions.yml` | yes | human | the definitions |
| `.magnaflow/actions/<name>.request` | no | cockpit, `touch` | run once, at the next poll |
| `.magnaflow/actions/<name>.log` | no | mf-worker | every run, appended |
| `.magnaflow/actions/<name>.last.yml` | no | mf-worker | the last run and the last refusal |

The log gets one header per run, `=== action <name> (manual|schedule|conflict) —
yyyy-MM-ddTHH:mm:ss ===`, then the merged output (for a prompt, the
agent's raw output, followed by its final text), then
`=== result: <result> — <seconds>s ===`. `<result>` is `ok`,
`failed (exit N)`, `failed (left the tree dirty)` or `timeout`. With a
condition, the condition's output comes first in the block; a skip or a
condition error ends the block with `skipped (condition)` or the
`condition error (…)` reason as `<result>`.

`last.yml` holds `run_at`, `trigger`, `result` and `duration_seconds`
for the last run, plus `refused_at` and `refused` (the reason) for a
refusal newer than that run, and `skipped_at` and `skipped` (the reason)
for a skip or condition error newer than that run. A run clears both.
mf-watch reads `run_at` and `skipped_at` to decide what is due, and the
cockpit shows the rest. Missing means never run.

The kit's `magnaflow` skill ships one ready-made condition,
`commits-since`: exit 0 when `HEAD` has a commit from the last N hours
whose subject starts with none of the given prefixes, so an action's own
commits and bookkeeping do not count as work.

Code: tools/worker-controller/src/MagnaFlow.WorkerController/Actions/, tools/worker-controller/src/MagnaFlow.WorkerController/Commands/ActionCommand.cs, tools/mf-watch/src/MagnaFlow.MfWatch/Actions/, tools/mf-watch/src/MagnaFlow.MfWatch/Watch/WatchLoop.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Actions/, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/ActionsEndpoints.cs
Why: decisions/0019-actions-run-by-watch.md, decisions/0025-agent-profiles-per-project.md, decisions/0026-tree-none-actions-beside-the-worker.md
