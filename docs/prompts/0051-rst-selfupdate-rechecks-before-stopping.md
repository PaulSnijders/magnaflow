---
title: "Self-update checks for a running command again right before it stops the watchers"
cmd: 0051-cmd-selfupdate-rechecks-before-stopping.md
done: 2026-12-09
summary: "install.sh has a new --unless-running flag and the self-update tick passes it, so a command that starts during the publish is no longer killed. Nothing to do now; after the rollout, check that selfupdate.log still shows installed: lines."
---

# Result

## What changed

- `tools/install/mf-selfupdate.sh`
  - New mode `--check-running --repo <repo-root>`: prints the first cmd
    file with `status: running` and exits 0, or prints nothing and exits 1.
    It logs nothing and needs no `--install-dir` / `--config`.
  - The loop of decision 5 moved into one function, `first_running_cmd`
    (`running_cmd` over `watched_projects` plus the repo root). The tick
    and the new mode both call it. Decision 5 logs the same line as before.
  - Decision 6 runs `install.sh --self-update --unless-running …`. Exit 3
    logs `skipped: a command started while publishing` and writes no
    `selfupdate-failed-commit`; every other non-zero exit is a failure as
    before.
  - Header comment: the new log line and the second usage form.
- `tools/install/install.sh`
  - New flag `--unless-running` (argument parsing, `--help`, the usage
    line and the header comment).
  - At the start of step 2, before the daemon inventory and the first
    `systemctl --user stop`, it calls
    `"$script_dir/mf-selfupdate.sh" --check-running --repo "$repo_root"`.
    A running command: remove the staging dir, print
    `skipped: <cmd file> is running`, exit 3. None: print
    `-- no command is running` and go on.
  - Without the flag the block is not entered.
- `tools/install/README.md`: the self-update bullet describes the flag
  and the second check.
- `docs/specs/concepts/machine-install.md`: three sentences added to
  "The check is made twice", see below.

`install.ps1`, decisions 1 to 5 and "every tick exits 0" are untouched.
Step 5 of `install.sh` still copies only `mf-selfupdate.sh`: the shared
check lives in that file, so the installed copy needs nothing else.

## Spec: one addition

The spec written ahead matched the implementation. I added three
sentences to the "The check is made twice" paragraph, because they are
behaviour the spec did not state:

- where the one piece of code lives (`mf-selfupdate.sh --check-running`,
  called by `install.sh` from its own directory);
- a check that cannot be run counts as a failed install (exit 1), with
  nothing stopped;
- with `--dry-run` the check runs for real, since it only reads.

Nothing already in the spec was changed.

## Decisions taken while implementing

- **Fail closed on a broken check.** If `mf-selfupdate.sh --check-running`
  exits with anything but 0 or 1 (missing file, not executable, usage
  error), `install.sh --unless-running` removes the staging dir, prints an
  error and exits 1 without stopping anything. The tick records that as a
  failed install for that HEAD, so it waits for a new commit. The
  alternative, stopping the daemons anyway, defeats the flag.
- **`--dry-run --unless-running` really exits 3** when a command is
  running. The check itself runs (read-only), the staging removal is
  printed as `+ rm -rf …`, and the dry run ends where the real run would.
- **Which copy runs the second check.** During a self-update the first
  check is done by the installed `mf-selfupdate.sh`, the second by the
  repo's copy at the new HEAD (called by the repo's `install.sh`). That is
  the same split as before, where the installed tick ran the repo's
  `install.sh`.

## Rollout note

The currently installed tick does not pass `--unless-running`. The
install that rolls out this commit is therefore still a single-check
install; the second check is active from the tick after it.

## Verification

All of it ran on Linux. No real `install.sh` and no real self-update
were run.

`install.sh` derives the repo root from its own location, and this repo
has 0051 itself on `status: running`, so the dry runs used a copy of the
three files in a temp tree (`$T/repo/tools/install/`) with a fake project
`$T/proj`. Publish lines are filtered out of the output below.

### Fake project with `status: running`

```text
$ MF_SELFUPDATE_PROJECTS=$T/proj $T/repo/tools/install/install.sh --dry-run --unless-running --install-dir $T/inst
== MagnaFlow install (repo: /tmp/tmp.HSy2UxkNLO/repo -> /tmp/tmp.HSy2UxkNLO/inst) ==
-- .NET root: /home/pauls/.local/share/mise/dotnet-root
-- mise shims on unit PATH: /home/pauls/.local/share/mise/shims
+ rm -f /tmp/tmp.HSy2UxkNLO/inst/.staging/mf-cockpit/mf-cockpit.yml
+ /tmp/tmp.HSy2UxkNLO/repo/tools/install/mf-selfupdate.sh --check-running --repo /tmp/tmp.HSy2UxkNLO/repo
+ rm -rf /tmp/tmp.HSy2UxkNLO/inst/.staging
skipped: /tmp/tmp.HSy2UxkNLO/proj/docs/prompts/0001-cmd-x.md is running
exit=3

$ MF_SELFUPDATE_PROJECTS=$T/proj $T/repo/tools/install/mf-selfupdate.sh --check-running --repo $T/repo
/tmp/tmp.HSy2UxkNLO/proj/docs/prompts/0001-cmd-x.md
exit=0
```

### Same project with `status: done`

```text
$ MF_SELFUPDATE_PROJECTS=$T/proj $T/repo/tools/install/install.sh --dry-run --unless-running --install-dir $T/inst
…
+ /tmp/tmp.HSy2UxkNLO/repo/tools/install/mf-selfupdate.sh --check-running --repo /tmp/tmp.HSy2UxkNLO/repo
-- no command is running
-- stopping running MagnaFlow daemons (restarted after the install)
+ systemctl --user stop mf-cockpit.service
+ systemctl --user stop mf-watch@-home-pauls-git-klaas.service
+ systemctl --user stop mf-watch@-home-pauls-git-magnaflow.service
…
+ pkill -x mf-cockpit
+ pkill -x mf-watch
+ rm -rf /tmp/tmp.HSy2UxkNLO/inst/mf-run
+ mv /tmp/tmp.HSy2UxkNLO/inst/.staging/mf-run /tmp/tmp.HSy2UxkNLO/inst/mf-run
…
exit=0

$ MF_SELFUPDATE_PROJECTS=$T/proj $T/repo/tools/install/mf-selfupdate.sh --check-running --repo $T/repo
exit=1
```

The install dir was still empty after both dry runs.

### Without the flag

`install.sh --dry-run` (no `--unless-running`) with the same fake
project: 0 lines mention `check-running` or `no command is running`.

### The repo root is part of the check

```text
$ MF_SELFUPDATE_PROJECTS= tools/install/mf-selfupdate.sh --check-running --repo /home/pauls/git/magnaflow
/home/pauls/git/magnaflow/docs/prompts/0051-cmd-selfupdate-rechecks-before-stopping.md
exit=0
```

### The tick's handling of exit 3

A throwaway git repo with two commits touching `tools/`, an
`installed-commit` at the first, and a stub `tools/install/install.sh`
that echoes its arguments and exits `$STUB_RC`:

```text
### stub exits 3
stub install.sh --self-update --unless-running --install-dir /tmp/tmp.kKzL7QZTsa/inst --config /dev/null
2026-12-09T16:06:01+01:00 skipped: a command started while publishing
tick exit=0  failed-file:
### stub exits 1
stub install.sh --self-update --unless-running --install-dir /tmp/tmp.kKzL7QZTsa/inst --config /dev/null
2026-12-09T16:06:01+01:00 failed: install.sh exited 1 for b06b532..90a4d91 (see journalctl --user -u mf-selfupdate)
tick exit=0  failed-file: 90a4d91
### stub exits 0
stub install.sh --self-update --unless-running --install-dir /tmp/tmp.kKzL7QZTsa/inst --config /dev/null
2026-12-09T16:06:01+01:00 installed: b06b532..90a4d91
tick exit=0  failed-file:
```

### Syntax, usage and lint

```text
$ bash -n install.sh && bash -n mf-selfupdate.sh && echo syntax ok
syntax ok

$ mf-selfupdate.sh --repo x
usage: mf-selfupdate.sh --repo <repo-root> --install-dir <dir> --config <path>
       mf-selfupdate.sh --check-running --repo <repo-root>
exit=2

$ node scripts/spec_lint.mjs
spec_lint: 0 problem(s)
```

`spec_lint` was run before and again after the three spec sentences
were added; both runs report 0 problems.

## Not verified

- A real `install.sh --unless-running` (non-dry-run) hitting a running
  command, and a real timer tick. Both would stop the watcher running
  this worker.
- The fail-closed branch (check exits something other than 0 or 1) was
  not exercised.
- **Human, after the rollout**: `tail ~/tools/magnaflow/selfupdate.log`
  shows `installed:` lines as before; `skipped: a command started while
  publishing` appears only when a command starts during a publish.

## Self-answered questions

- **Mode on `mf-selfupdate.sh` or a sourced file?** A mode
  (`--check-running`). `install.sh` always runs from the repo and calls
  the copy next to it; the installed copy stays one self-contained file,
  so step 5 copies nothing extra.
- **What does `--dry-run` with the flag do exactly ("would exit 3")?**
  It runs the read-only check for real, prints the check command and the
  result, and really exits 3 when a command is running.
- **What if the check itself cannot run?** Fail closed: exit 1, nothing
  stopped, staging removed. Added to the spec.
- **Exit codes of the check mode?** 0 = a command is running (path on
  stdout), 1 = none, 2 = usage error.
- **Does the systemd unit change?** No. The flag is added inside the
  tick's call to `install.sh`; the unit's `ExecStart` is the same.
- **Does the spec need a change?** Only the three added sentences above;
  nothing in the pre-written text had to be corrected.
