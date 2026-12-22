# Actions (`.magnaflow/actions.yml`)

An action is a named job for this project: a **script**, or a fixed
**prompt** for the agent. It is started by its button on the cockpit's
Actions card or on a schedule. The watcher runs it between cmds, so it
never overlaps a worker run. The one exception is an action with
`tree: none`, which runs beside a build (see Rules).

## Making one

1. **Pick the kind and the schedule.**
   - `script`: deterministic work (sync a board, check something, write a
     cmd). This is the default choice.
   - `prompt`: judgement that is not a code change, such as resolving a
     rebase conflict or triage. It runs the project's `agent` from
     `config.yml` in a fresh session.
   - Schedule: `every_minutes: N`, or `at: "HH:mm"` (local time, daily),
     or `cron: "m h dom mon dow"` (local time; `*`, lists, ranges,
     steps, `sun`–`sat`, 0 and 7 = Sunday), or none for the button only.
     One of the three, never two.
2. **Write the block** under `actions:`. The name matches
   `[a-z0-9][a-z0-9-]*`. Give exactly one of `script` and `prompt`.
   `description`, `args` (a list, passed as argv) and `timeout_minutes`
   (default 30) are optional, and so is a `condition` (step 4).
   A `prompt` that reads text from outside the team (board items, user
   feedback) gets `profile: <name>`: it then runs under that agent
   profile from `agent.profiles` in `config.yml` (see
   [config.md](config.md)) and not with the builder's rights. A `read`
   profile does not load the project's `CLAUDE.md`, so give it
   `instructions` (see [config.md](config.md#agentprofiles)). `profile`
   on a script, or a name that is not a profile, makes the action
   invalid.
   An action that never touches the working tree (it works on a board,
   say) gets `tree: none`, so it does not wait for a build. A prompt
   then needs a `profile` with `access: read`; a script is taken at its
   word.
3. **For a script**, write both a `.cmd` and a `.sh` with the same base
   name, and name it in `actions.yml` without an extension. It runs in
   the project root and resolves per OS. Commit the `.sh` executable:
   `git update-index --chmod=+x scripts/actions/<name>.sh`.
4. **Optionally, a `condition`** (with `condition_args`, a list passed
   as argv): a cheap script that decides whether a *scheduled* run is
   worth starting, so an agent session does not start just to find
   nothing to do. Only with `every_minutes`, `at` or `cron`. It resolves like
   `script`, runs in the project root before the action, with a fixed
   30 s timeout. Exit 0: the action runs. Exit 1: skip. Anything else, a
   timeout or a script that is not found: condition error. The button
   and `mf-worker action <name>` by hand ignore it; test it with
   `mf-worker action <name> --trigger schedule`.
5. **Check `.gitignore`** for `!.magnaflow/actions.yml` after
   `.magnaflow/*`. Without it the file works on one machine and never
   travels, and the cockpit warns about it.
6. **Commit** `actions.yml` and the scripts.
7. **Test once** with `mf-worker action <name>` in the project root. It
   refuses on a dirty tree, which is why you commit first. Exit 0 means
   ok (or skipped by its condition, stdout `skipped: condition`), 1
   failed, timed out or a condition error, 2 a config error, and 3
   refused.

## Examples

A script with a button only:

```yaml
actions:
  git-status:
    description: Show branch, ahead/behind and the last commits
    script: scripts/actions/git-status
    timeout_minutes: 1
```

`scripts/actions/git-status.sh` (committed executable):

```sh
#!/bin/sh
git status --short --branch
git log --oneline -5
```

`scripts/actions/git-status.cmd`:

```bat
@echo off
git status --short --branch
git log --oneline -5
```

A prompt:

```yaml
  resolve-conflicts:
    description: Finish a git pull --rebase that git_sync gave up on
    prompt: |
      Run `git pull --rebase`. Resolve every conflict: read both sides and
      keep the intent of each. Then build and test with the build and test
      commands in .magnaflow/config.yml, finish the rebase
      (`git rebase --continue`) and `git push`.
      If a conflict is not clearly resolvable, or the build or tests fail
      after resolving, stop: run `git rebase --abort`, leave the tree clean,
      and explain what conflicted and why you stopped.
```

A prompt under a read-only profile that may run one command:

```yaml
  screen-board:
    description: Judge new board items
    every_minutes: 15
    profile: gate
    prompt: |
      Run `magnaboard list --new`. For each item, read the specs it
      touches and comment with `magnaboard edit`.
```

The same kind of action, allowed to run during a build because it only
reads the project and writes to the board:

```yaml
  gate-evaluate:
    every_minutes: 5
    profile: gate          # must have access: read
    tree: none             # does not touch the working tree
    prompt: |
      Follow .claude/skills/factory/evaluate.md.
```

A nightly prompt that only runs after a day of work, through the
condition the skill ships:

```yaml
  dream-learn:
    at: "02:00"
    condition: scripts/actions/commits-since
    condition_args: ["16", "dream:", "review:", "lane:"]
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream learn`.
```

`commits-since <hours> [prefix...]` exits 0 when `HEAD` has a commit
from the last `<hours>` hours whose subject starts with none of the
prefixes (literal, case-sensitive), 1 when it has none, 2 on bad usage
or a git failure, and prints one line such as `3 commits in the last 16h
(2 ignored)`. So the action's own commits and bookkeeping do not count
as work. To install it, copy both files from
`.claude/skills/magnaflow/conditions/` to `scripts/actions/`, run
`git update-index --chmod=+x scripts/actions/commits-since.sh` after
`git add`, and commit. Copy it rather than pointing at the skill
folder: an update overwrites that folder, and an unzip may drop the
exec bit.

A weekly prompt on a cron schedule:

```yaml
  dream-inspiration:
    cron: "0 4 * * 0"                # Sunday 04:00, the night of Saturday to Sunday
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream inspiration`.
```

A weekday condition script is no longer needed for this: `cron` says it.

The `resolve-conflicts` prompt above also runs by itself: the watcher's `on_conflict` setting
(default `resolve-conflicts`) names the action it runs, with `--trigger
conflict`, as soon as a `git_sync` pull stops on a rebase conflict. A
second pull is the verdict. If it succeeds the watcher notifies
`mf-watch: git conflict resolved` (look at what the agent kept);
otherwise the usual conflict notification names the action's log, and
the same conflict state is not tried again. Without such an action, or
with `on_conflict: null` in the watcher's config, a conflict waits for a
human.

`kit-update` is the action the spec kit installs itself (adopt and
update add it when missing, and never change an existing one). Its
prompt downloads the kit from magnaflow `main` and runs
`0002-update-spec-system.md` unattended: kit files and skills
overwritten, project edits moved to `docs/specs/PROJECT.md`, one
`chore: update spec system` commit, the summary in the action log. It
is manual only, no schedule; the cockpit can start it for every
project at once.

## Dreaming

The kit installs the `dream` skill in every project but never its
actions: nightly dreaming is off until a project turns it on. When the
user asks to turn dreaming on, install the `commits-since` condition
(above) if `scripts/actions/` lacks it, add the three actions below
that are missing (never change an existing one), and commit. Turning a
dream off is removing its action; the skill stays and does nothing.

```yaml
  # The dreams of the night: one action per dream, each a fresh session, in
  # the order of their times (learn before clean). Remove one to skip it.
  # The condition skips a night without work: no commit in the last 16 hours,
  # not counting the dreams', the reviews' and the lane's own commits. The
  # cockpit button ignores it.
  dream-learn:
    description: Dream learn - anchor what recent work taught into the specs, with a report in docs/dreams/
    at: "02:00"
    condition: scripts/actions/commits-since
    condition_args: ["16", "dream:", "review:", "lane:"]
    timeout_minutes: 60
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream learn`.
      Nobody is watching: do not ask. Commit as the skill describes and
      leave the working tree clean.
  dream-clean:
    description: Dream clean - make a handful of specs shorter and sharper, with a report in docs/dreams/
    at: "03:00"
    condition: scripts/actions/commits-since
    condition_args: ["16", "dream:", "review:", "lane:"]
    timeout_minutes: 60
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream clean`.
      Nobody is watching: do not ask. Commit as the skill describes and
      leave the working tree clean.
  dream-inspiration:
    description: Dream inspiration (weekly) - find a topic on the stable instance, then work out one or two ideas, report only in docs/dreams/
    cron: "0 4 * * 0"                # Sunday 04:00, the night of Saturday to Sunday
    timeout_minutes: 150
    prompt: |
      Follow .claude/skills/dream/SKILL.md as `/dream inspiration`.
      Nobody is watching: do not ask. Commit as the skill describes and
      leave the working tree clean.
```

Pick times when no cmd usually runs and before any review action of the
morning. Inspiration uses the stable instance (`run.stable`) through
the worker's browser; without one it dreams from the specs. A project
that wants only part of it adds only those actions — learn alone is the
cheapest start.

## Rules

- **Guards**: an action is refused, and nothing runs, while a cmd in the
  lane is `running` or the working tree is dirty. A refusal does not
  count as a run. A scheduled action is retried at the next poll.
- **`tree: none` lifts the guards.** Such an action is not refused by a
  `running` cmd or a dirty tree, and the watcher starts it while a cmd
  runs: a button press within about a second, a schedule at the
  watcher's shortest interval, one such action at a time. It must not
  change a file in the working copy, commit, pull or push. A prompt
  cannot (its `read` profile); a script is not checked during a build,
  and what it writes anyway ends up in the builder's commit. Without a
  cmd running it runs in the poll like any other action, and leaving a
  clean tree dirty still counts as failed. Anything other than `none`,
  or a prompt without a `read` profile, makes the action invalid.
- **Leave the tree clean.** An action that leaves changes or untracked
  files behind counts as failed, even with exit 0. Write scratch output
  under a gitignored path, or nowhere.
- **It may commit.** Pushing is not needed: on a machine with `git_sync`
  on, the watcher pushes after the poll.
- **Code changes go through the lane.** An action that wants code changed
  writes a cmd file in `docs/prompts/` with `status: ready` (and
  optionally `branch:`, so that a human merges the fix) and commits it.
  The next poll dispatches it. A prompt action does not change code
  itself.
- **When it runs**: a button press runs at the next poll, even when the
  pull failed. A schedule runs only on a poll whose pull succeeded (or
  with `git_sync` off). `at` catches up once if the watcher was down at
  that time. A new machine does not fire an `at` job before its first
  `HH:mm`. A missed `cron` slot catches up once at the next poll, like
  `at`, even days later. The `on_conflict` action also runs on a rebase conflict. Each run is also bounded by the watcher's own worker timeout.
- **An invalid action is skipped on its own** (a bad `cron`, two
  schedules, …): the other actions still run. Only a file that does not
  parse as YAML, or has no `actions:` section, stops them all.
- **A condition skip settles the slot**: an `at` action is next due the
  following day, a `cron` action at its next match, an `every_minutes`
  action after N minutes. A skip is
  not a failure and does not notify. A condition error settles the slot
  too, so a broken condition errors once per slot, and it notifies
  `action <name>: condition error`. A refusal is decided before the
  condition runs and is retried at the next poll, as before.

## Why did it not run?

- The cockpit's **Actions** card: schedule (with `· if <condition>`,
  `· profile <name>` and `· no tree`),
  or the action's validation error in its row (no Run button then),
  last run with result, a newer refusal and its reason, a newer skip
  (`skipped <time>: condition` or `condition error (…)`), and the log
  tail. **Run** is disabled while no
  watcher runs.
- `.magnaflow/actions/<name>.last.yml`: `run_at`, `trigger`, `result`,
  `duration_seconds`, plus `refused_at` and `refused` when a refusal is
  newer than the last run, and `skipped_at` and `skipped` (`condition`,
  or `condition error (exit N|timeout|not found)`) when a condition skip
  is.
- `.magnaflow/actions/<name>.log`: every run's output between
  `=== action … ===` and `=== result: … ===`. A condition's output comes
  first in the block; a skip ends it with `=== result: skipped
  (condition) … ===` or the `condition error (…)` reason.
- `.magnaflow/mf-watch.log`: lines prefixed `[action <name>]`, refusals,
  `skipped:` lines from a condition,
  `actions.yml: action '<name>': <error>; action skipped` once per edit
  for an invalid action, and `actions.yml: <error>; actions skipped`
  when the file does not parse.
