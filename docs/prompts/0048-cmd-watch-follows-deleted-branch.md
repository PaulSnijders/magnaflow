---
title: "mf-watch follows a work branch that was deleted on the remote"
status: done
created: 2026-12-09
specs:
  - docs/specs/watch/mf-watch.md
attempts: 1
---

## Context

Projects work on a numbered work branch: `fase10`, then `fase11`; or
`week49-1`, `week49-2`, `week50-1`. When a branch is finished the human
merges it to main, deletes it (also on the remote) and pushes the next
one. The worker machine (Linux, `git_sync: true`) is still on the old
branch. Its `git pull --rebase` now fails on every poll, nothing is
dispatched, and it stays that way until someone picks the new branch in
the cockpit. Forgetting that is a silent standstill.

mf-watch should make that step itself, but only when it is certain:
never to an older branch, never to `dependabot/...`, never away from a
branch that still exists.

The behaviour is specified in
`docs/specs/watch/mf-watch.md#branch-follow` (written ahead, with the
`follow_branch` config key, the step-1 pointer in One poll and two
notification rows). Read it first; this cmd adds the names and the
cases the spec leaves to the code.

## Task

### 1. The successor rule, as pure logic

A new class, e.g. `Watch/BranchSuccessor.cs`, with no git and no I/O:
given the name of the branch that is gone and the remote's branch
names, it answers one of: the successor, none, or several (with their
names).

- Split a name into runs of ASCII digits and runs of anything else.
  Two names have the same shape when their non-digit runs are equal
  (ordinal, case-sensitive) in the same positions.
- A name without a digit has no successor.
- A candidate is later when, comparing digit runs as numbers from left
  to right, the first run that differs is greater. Leading zeros do not
  count (`week05` is 5). A digit run of any length must not throw: do
  not parse into `int`/`long` blindly.
- Exactly one later candidate is the successor. More than one is
  "several": mf-watch does not guess the nearest, because a leftover
  `week49-3` next to the real `week50-1` would win.

### 2. git calls, behind `IGitClient`

`WatchLoop` keeps talking to git only through `IGitClient`
(`Infrastructure/IGitClient.cs`, `GitClient.cs`); add what the follow
needs there. The shape is yours; these are the commands:

- current branch: `git symbolic-ref --short HEAD` (detached HEAD: no
  follow);
- its upstream: `git config --get branch.<name>.remote` and
  `branch.<name>.merge` (`refs/heads/<x>`); either missing: no follow.
  The upstream branch name `<x>` is the name the rule works on;
- `git ls-remote --heads <remote>`: lines `<sha>\trefs/heads/<name>`.
  Do **not** decide "gone" from the pull's error text (it is
  localised); `ls-remote` is the only test. When it fails (offline, no
  credentials) this is a plain pull failure, handled as today;
- clean tree: `git status --porcelain` is empty;
- nothing left behind: `git rev-list --count HEAD --not
  --remotes=<remote>` is `0`. Do not prune before this check: after a
  squash merge the stale `refs/remotes/<remote>/<old>` is what proves
  the commits were pushed;
- `git fetch --quiet <remote>`, then `git switch <successor>`. `switch`,
  not `checkout`, as the cockpit does: it creates the tracking branch
  from `<remote>/<successor>` and cannot detach HEAD. An existing local
  branch of that name is simply switched to.

`FakeGitClient` in `tests/.../TestSupport.cs` gets the new members.

### 3. `WatchLoop.PullAsync` (the private one)

All three pulls (start of the poll, after a command, after a rejected
push) go through it, so the follow lives there, in the `catch` for a
`GitException` that is not a `GitConflictException`:

- only when `config.FollowBranch` is true;
- **before** the `key == _pullFailureKey` early return. That return
  makes a known failure quiet; the follow has to be tried on every
  failing poll, or a successor pushed an hour later is never seen;
- gone + one successor + both guards pass: fetch, switch, log `branch
  <old> is gone on <remote>; switched to <new>`, notify `mf-watch:
  branch switched` with the same sentence, then run the normal pull
  once more and return `true` (activity) when it succeeds. When that
  pull fails, it is an ordinary pull failure on the new branch;
- gone but not followed: log and notify `mf-watch: branch gone` with
  `branch <old> is gone on <remote>; not switched: <reason>`, return
  null. Reasons: `no successor`, `several candidates: a, b`, `the
  working tree is dirty`, `<n> local commit(s) are not on <remote>`,
  `git switch failed: <git's stderr>`. Notify once per state: put the
  reason into `_pullFailureKey` (e.g. `gone <reason> <SyncState>`), so
  the same state on the next poll is one log line and a changed reason
  notifies again;
- not gone (the upstream is listed), `ls-remote` failed, no upstream or
  detached HEAD: exactly today's path, `git pull failed`.

### 4. Config

`watch.follow_branch`, a bool, default `true`, in `Config/WatchConfig.cs`
next to `GitSync` (also in `ConfigDto` and in the check that tells
whether the section has any key). It has no effect with `git_sync` off,
because then nothing pulls.

### 5. Specs and the kit skill, in the same commit

- `docs/specs/watch/mf-watch.md`: already describes the behaviour.
  Make it match what you built where you had to choose (wording of a
  reason, an extra edge). Leave the `DRAFT:` line.
- `docs/specs/cockpit/project.md#git`, Branch switch: one sentence that
  a watcher with `git_sync` may make this switch itself, linking
  `../watch/mf-watch.md#branch-follow`.
- `tools/mf-spec/spec-kit/skills/magnaflow/SKILL.md`, the mf-watch
  bullet: one sentence that with `git_sync` the watcher follows a work
  branch deleted on the remote to its numbered successor (`fase10` to
  `fase11`) and otherwise stays put. Then the installed copy and
  `spec-kit.zip`, as the root `CLAUDE.md` describes (run
  `tools/mf-spec/spec-kit/0002-update-spec-system.md` on this repo).

## Must not change

- A pull failure on a branch that still exists on the remote: same log
  lines, same notifications, same notify-once.
- The conflict path and the `on_conflict` action.
- With `git_sync: false` mf-watch never runs a git command, as today.
- mf-watch never deletes a branch, local or remote, never prunes, never
  force-pushes.
- No new dependency.

## Verify

- xUnit, `BranchSuccessor` (a theory): `fase10` among `main`, `fase9`,
  `fase11`, `dependabot/nuget/Foo-1.2.3` gives `fase11`; `fase9` with
  `fase10` gives `fase10`; `week49-2` among `week49-1`, `week50-1`
  gives `week50-1`; `week49-1` with `week49-2` gives `week49-2`;
  `fase10` with `fase11`, `fase12` gives several; `fase10` with
  `fase11-fix`, `Fase11`, `feature/fase11` gives none; `main` with
  `main2` gives none; `week52-1` with `week01-1` gives none; a 30-digit
  run does not throw.
- xUnit, `WatchLoop` with `FakeGitClient` (as in `WatchLoopSyncTests`):
  a follow dispatches the new branch's `ready` command in the same
  poll; each not-followed reason notifies `mf-watch: branch gone` once
  and stays quiet on the next identical poll; a successor that appears
  on a later poll is followed although the failure was already
  notified; `follow_branch: false` gives today's `git pull failed`; a
  failing `ls-remote` gives today's `git pull failed`.
- xUnit, real git (as in `GitSyncRealGitTests`: bare remote plus
  clone): delete `fase10` on the remote and push `fase11` with a
  `ready` cmd, the clone ends on `fase11` tracking the remote and the
  cmd is dispatched; the same with an unpushed commit in the clone: no
  switch, still on `fase10`, the commit still there.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update**: on the worker machine, in a test
  project, push `mftest1`, switch the watcher's copy to it in the
  cockpit, then on another machine push `mftest2` and delete `mftest1`
  on the remote. Within a poll the watcher log shows the switch, and
  the cockpit shows `mftest2`.

## Not in scope

- Deleting the old local branch on the worker. It is harmless, and
  `git branch -d` refuses it after a squash merge anyway.
- Numbers that start over (`week52-1` to `week01-1`): not later by the
  rule, so a switch by hand. Guessing here is how a watcher lands on an
  old branch.
- A branch deleted on the remote while a command runs on it: the
  worker's push after the run creates it again on the remote, with the
  run's commits. Existing behaviour and nothing is lost, but the branch
  is back; the human deletes it again once it is merged.
