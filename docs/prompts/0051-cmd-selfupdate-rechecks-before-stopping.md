---
title: "Self-update checks for a running command again right before it stops the watchers"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/machine-install.md
attempts: 1
---

## Context

On 2026-12-09 the self-update killed a worker 32 seconds after it
started (project Triferto, command 0332). The watcher log shows it:

```text
13:46:08 [0331-…] worker finished (exit 0); status is now 'done'
13:46:10 [0332-…] spawning worker
13:46:11 [0332-…] planning
13:46:42 mf-watch starting: project=… once=False     <- no "shutdown requested" before it
13:46:43 [0332-…] found with status 'running' but mf-watch did not start it
```

`mf-selfupdate.sh` checks for a `running` command once (its decision
5), then runs `install.sh`, which publishes four tools first and stops
the daemons only after that. Publishing takes a minute or more. A
command dispatched in that minute is killed when the watchers stop.
The tick had seen nothing running, between 0331 and 0332.

The spec is edited ahead:
`docs/specs/concepts/machine-install.md#self-update`, the paragraph
"The check is made twice" and decision 6.

## Task

### 1. `install.sh --unless-running`

- A new optional flag. With it, `install.sh` runs the running-command
  check after the publish and immediately before it stops the first
  daemon (the start of its step 2, before `systemctl --user stop`).
- The check is the one `mf-selfupdate.sh` already has (`running_cmd`
  over `watched_projects` plus the repo root). Use one implementation
  for both moments, not a copy. How is yours to choose: a mode on
  `mf-selfupdate.sh` that `install.sh` calls from its own directory,
  or a small sourced file next to both. Mind that the timer runs the
  copy of `mf-selfupdate.sh` in `<install-dir>/`, while `install.sh`
  runs from the repo: whatever you share must be found from both
  places, and step 5 of `install.sh` (where it copies
  `mf-selfupdate.sh` into the install dir) must copy what the
  installed copy needs.
  `MF_SELFUPDATE_PROJECTS` keeps replacing the lookup of the running
  `mf-watch@` instances, at both moments.
- A command is running: stop nothing, remove the staging directory,
  print `skipped: <cmd file> is running` and exit 3. Nothing running:
  go on exactly as today.
- Without the flag `install.sh` behaves exactly as today: a manual
  install stops the daemons whatever is running.
- `--dry-run` with the flag prints the check and its result and
  changes nothing.
- `--help` lists the flag.

### 2. `mf-selfupdate.sh`

- Decision 6 runs `install.sh --self-update --unless-running …`.
- Exit 3 from `install.sh` is not a failure: log
  `skipped: a command started while publishing` and do not write
  `selfupdate-failed-commit`. Every other non-zero exit is a failure
  as today.
- The header comment's list of log lines gets the new one.

### 3. Docs

- `tools/install/README.md`: the flag and the second check, where it
  describes the self-update.
- The spec is already written; correct it in the same commit only if
  the implementation had to differ, and say so in the rst.

## Must not change

- The order publish first, stop second: a failed publish still leaves
  everything running.
- `install.ps1`, and `install.sh` without the new flag.
- Decisions 1 to 5 of the tick, and "every tick exits 0".

## Verify

There are no automated tests for the install scripts and this cmd adds
no test framework. Verify by hand, on Linux or in Git Bash, and paste
the commands and their output in the rst:

- A fake project directory with a `docs/prompts/0001-cmd-x.md` whose
  frontmatter says `status: running`, passed in
  `MF_SELFUPDATE_PROJECTS`: `install.sh --dry-run --unless-running`
  reports the skip and would exit 3; with the status changed to `done`
  it goes on to the stop step.
- `bash -n` on both scripts.
- `node scripts/spec_lint.mjs` green.
- Do **not** run a real `install.sh` or the self-update from the
  worker run: it would stop the watcher that runs you.
- **Human, after the self-update has rolled this out**:
  `tail ~/tools/magnaflow/selfupdate.log` shows `installed:` lines as
  before; the new skip line appears only when a command starts during
  a publish.

## Not in scope

- Closing the last gap (between the second check and the stop, under a
  second). A run killed there is an interrupted run, which 0052 sets
  back automatically.
- Letting a watcher finish its worker before it stops. It would make
  every install wait for a build.
