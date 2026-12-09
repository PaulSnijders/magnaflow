---
title: "mf-watch follows a work branch that was deleted on the remote"
cmd: 0048-cmd-watch-follows-deleted-branch.md
done: 2026-12-09
summary: "With git_sync on, mf-watch now moves by itself from a work branch deleted on the remote to its single numbered successor (fase10 to fase11) and otherwise stays put with a 'branch gone' notice. Still to do by hand: the mftest1/mftest2 check on the worker machine after the self-update."
---

# Result

## What was built

- `tools/mf-watch/src/MagnaFlow.MfWatch/Watch/BranchSuccessor.cs` (new, pure):
  `BranchSuccessor.Later(gone, candidates)` returns every later candidate of
  the same shape, in ordinal order. One entry is the successor, zero is
  "none", more is "several". Digit runs are compared as strings (leading
  zeros stripped, longer wins, then ordinal), so no number is ever parsed.
- `IGitClient` / `GitClient`: five new members, used only after a failed
  pull: `UpstreamAsync` (`symbolic-ref --short HEAD` + `config --get
  branch.<name>.remote|merge`; null on detached HEAD or a missing key),
  `RemoteBranchesAsync` (`ls-remote --heads <remote>`), `IsCleanAsync`
  (`status --porcelain`), `UnpushedCountAsync` (`rev-list --count HEAD --not
  --remotes=<remote>`), `SwitchToAsync` (`fetch --quiet <remote>`, then
  `switch <branch>`).
- `WatchLoop.PullAsync` (private): in the non-conflict `catch`, when
  `config.FollowBranch`, `TryFollowBranchAsync` runs before the
  `_pullFailureKey` early return. Followed: log + `mf-watch: branch switched`,
  then `PullAfterSwitchAsync` (goes to git directly, returns `true`). Gone but
  not followed: key `gone <sentence> <SyncState>`, log + `mf-watch: branch
  gone`. Not proven gone: the code below is what it was. The existing
  log/notify tail for a conflict or plain failure moved into
  `ReportPullFailureAsync` unchanged, because the pull after a switch needs
  it too.
- `WatchConfig.FollowBranch` (default `true`), `ConfigDto.FollowBranch`, and
  it counts in `HasAnyLegacyField`.
- Specs: `docs/specs/watch/mf-watch.md#branch-follow` (see below),
  `docs/specs/cockpit/project.md#git` (one sentence in Branch switch).
- Kit: one sentence in the mf-watch bullet of
  `tools/mf-spec/spec-kit/skills/magnaflow/SKILL.md`, copied to
  `.claude/skills/magnaflow/SKILL.md`, `spec-kit.zip` rebuilt.

## What was added to the spec

The section was written ahead; these are the places where the code chose:

- step 1: detached `HEAD` is a plain pull failure; the rule works on the
  upstream's branch name, also when the local name differs;
- step 2: the first digit run that differs decides, leading zeros do not
  count;
- step 3: "clean" is `git status --porcelain` empty, so an untracked,
  not-ignored file counts as dirty; nothing is pruned first; a guard that
  cannot be checked is a plain pull failure;
- step 4: a pull that fails after the switch is an ordinary `git pull failed`
  on the new branch, after the `branch switched` notice;
- the full sentence and the list of reasons, in the order they are checked,
  including the extra `git fetch failed: <stderr>`.

## Verification

- `dotnet test` in `tools/mf-watch`: 220 passed, 0 failed; build has 0
  warnings.
  - `BranchSuccessorTests`: every case from the cmd's Verify list, plus
    leading zeros, the same name, and `v1.2` among `v1.10`, `v0.9`.
  - `WatchLoopBranchFollowTests` (fake git): follow dispatches the new
    branch's cmd in the same poll; each of the six reasons notifies once and
    is quiet on the identical next poll; a changed reason notifies again; a
    successor on a later poll is followed after the failure was notified;
    `follow_branch: false`, a failing `ls-remote`, no upstream and a branch
    that still exists all give today's `git pull failed` with today's
    notify-once; a conflict is never a follow.
  - `GitSyncRealGitTests`: two new cases against real git (bare remote, two
    clones): the follow ends on `fase11` tracking `origin/fase11`, the cmd
    runs and its commit reaches the remote, local `fase10` is kept and not
    pushed back; with an unpushed commit there is no switch and the commit
    is still there.
- `node scripts/spec_lint.mjs`: 0 problems.
- Not done, as the cmd says it is the human's: the `mftest1` / `mftest2`
  check on the worker machine after the self-update.

## Notes for the next session

- The zip recipe from `CLAUDE.md` runs `git add tools/mf-spec/spec-kit`, so
  the kit `SKILL.md` is already staged; everything else is unstaged. No
  commit was made.
- Kit `0002` on this repo came down to the one copy: every other installed
  file already matched the master (checked with `diff`). The kit version
  stamp (1.6) was not bumped; earlier cmds that only changed skill text
  (0046, 0044, 0031) did not bump it either.
- `docs/specs/concepts/machine-config.md` does not list the `watch:` keys
  (no `on_conflict` there either), so it was left alone.
- A failing pull now costs a few extra git calls per poll (`symbolic-ref`,
  two `config --get`, `ls-remote`) while `follow_branch` is on. On an offline
  machine `ls-remote` fails like the pull did and the outcome is unchanged,
  but it adds its own network timeout to the poll.
- When the user's git has `fetch.prune` on, the failing pull itself removes
  the stale `refs/remotes/<remote>/<old>`. After a squash merge the guard
  then sees the old commits as unpushed and mf-watch stays put with `<n>
  local commit(s) are not on <remote>`. That is the safe side, not a bug, but
  it means the follow does not happen on such a machine after a squash
  merge. Not tested with real git.
- `git switch <successor>` relies on git's own guess to create the tracking
  branch. With two remotes that both have the successor it fails as
  ambiguous and shows up as `git switch failed: …`. Not tested.

## Self-answered questions

- **In which order are the reasons checked?** The spec's order: successor
  first (none, several), then clean tree, then unpushed commits, then fetch
  and switch. So a dirty tree with no successor reports `no successor`.
- **What is `<old>` when local and upstream names differ?** The upstream
  branch name from `branch.<name>.merge`, as the cmd says the rule works on
  it; the same name is used in the log lines.
- **What if `git fetch` fails before the switch?** The cmd lists no reason
  for it. Added `git fetch failed: <stderr>` as a sixth reason and put it in
  the spec.
- **What if a guard command itself fails (`status`, `rev-list`)?** Nothing is
  proven, so no follow and no `branch gone`: today's plain `git pull failed`,
  like a failed `ls-remote`.
- **What does the `still failing` log line say for a gone branch?** The
  existing wording, with the `branch … is gone …; not switched: …` sentence
  in place of the pull's error text.
- **A pull that fails after the switch: is the notice still sent, and which
  state is remembered?** `branch switched` is already out (the switch
  happened); the failure is then reported as an ordinary `git pull failed`
  (or `git pull conflict`) with the normal `failed|conflict <SyncState>` key,
  and the poll returns unsynced. A conflict there does not run the
  `on_conflict` action; it cannot really occur, since the guard ensures there
  are no local commits to replay.
- **Does a follow count as activity when the new branch brought nothing?**
  Yes, the switch itself is activity (spec step 4), so the method returns
  `true` whatever the second pull reports.
- **Does an untracked file block the follow?** Yes: the cmd names `git status
  --porcelain` as the test, and that lists untracked files that are not
  ignored. Written into the spec.
- **Does the kit version get bumped?** No, following the earlier
  skill-text-only changes.
- **Kit `0002` step 6 asks "MagnaFlow?"** Yes for this repo; only
  `.claude/skills/magnaflow/SKILL.md` changed. Nothing under `.magnaflow/`
  was touched.
