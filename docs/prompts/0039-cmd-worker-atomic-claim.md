---
title: "Worker: a failed claim commit leaves the tree clean and the command ready"
status: done
created: 2026-12-03
attempts: 1
---

## Context

Incident on the Linux worker, Triferto, 2026-12-02. After 0304 the
worker took 0305: it wrote `status: running` into the cmd file, then
the claim commit failed (the cause is git's stderr in the host's
`mf-watch.log`; not needed for this cmd). `TaskRunner.RunAsync`
(`tools/worker-controller/src/MagnaFlow.WorkerController/Execution/TaskRunner.cs`,
around the `CommitAsync($"mf-worker: {cmd.Id} -> running")` call) lets
the `GitException` escape to exit 4, but leaves the cmd file written
and staged. That uncommitted `running` made the tree dirty, so every
following `git pull --rebase` of mf-watch failed with "You have
unstaged changes" and dispatch stopped for two hours, until a human
reverted the file by hand on the host. Then everything carried on.

The spec now says the claim is all or nothing:
`docs/specs/concepts/worker-run.md`, "The run", step 1 (edited ahead
with this cmd). With that, the human's manual fix becomes automatic:
the next poll pulls and dispatches the command again.

## Task

1. In `TaskRunner.RunAsync`, before the claim writes anything, keep
   the cmd file's exact bytes, and the rst's bytes when a re-run is
   going to delete it.
2. Wrap the claim (`WriteStatus`, `WriteAttempts`, the rst delete,
   both `StagePathAsync` calls and the claim `CommitAsync`) so that a
   `GitException` from staging or committing triggers a rollback:
   - unstage the claim's paths (`git reset -q -- <cmd> [<rst>]`, a new
     small `IGitClient` method if none fits);
   - write the kept bytes back (byte for byte, BOM included) and
     restore a deleted rst;
   - then rethrow, so the existing `GitException` handling in
     `CommandInfrastructure.cs` still prints git's message and exits 4.
   Do the unstage before the restore. If the unstage or the restore
   fails, still try the other one, and add one stderr line naming the
   files left changed (cmd path, rst path) before the exit 4.
3. Nothing after the claim changes: a git failure later in the run
   still leaves the command committed as `running` (spec: "Lost
   terminal commit").

## Must not change

- The claim commit's message, content and the fold/amend logic that
  relies on it (`claimCommit`).
- mf-watch: no code change. It already treats exit 4 with status
  `ready` as `<id>: error` and dispatches again on the next poll
  (`docs/specs/watch/mf-watch.md`, "Edge").
- Preconditions and their order.

## Verify

- New xUnit tests in the worker-controller tests, with a fake
  `IGitClient` whose `CommitAsync` (and, separately, `StagePathAsync`)
  throws `GitException`:
  - after the run the cmd file's bytes equal the original (use one
    with a BOM and a comment in the frontmatter), status `ready`, and
    the run ends with exit 4;
  - a re-run (attempts exhausted) whose commit fails has its rst back
    and its `attempts:` unchanged;
  - the unstage is called for the claim's paths.
- Existing tests stay green.
- After the self-update has rolled out on the Linux worker, no step
  for the human: the next failed claim shows up as `<id>: error` and
  is retried on the next poll.

## Not in scope

- Auto-stash of a dirty tree in mf-watch before the pull: considered as
  a generic guard, left out because the observed dirt came from the
  worker itself, and stashing unknown changes guesses where this fix
  does not.
- Finding why the claim commit failed that night: read the host's
  `mf-watch.log` around 21:55 on 2026-12-02.
