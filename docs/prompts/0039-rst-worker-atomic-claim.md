---
title: "Worker: a failed claim commit leaves the tree clean and the command ready"
cmd: 0039-cmd-worker-atomic-claim.md
done: 2026-12-03
summary: If the worker's claim commit or staging fails, it now undoes the claim, so the tree stays clean and the command stays ready; the next poll retries it. Nothing to do once the Linux worker has self-updated.
---

# Report

## What was done

- `IGitClient.UnstagePathsAsync(paths)`: new method that runs `git reset -q -- <paths>`.
  `GitClient` implements it. The `FakeGitClient` records `unstage <paths>` in `Operations`
  and has `UnstageObserver` and `UnstageFailure` hooks.
- `TaskRunner.RunAsync`, claim block: before anything is written it keeps the cmd file's
  bytes, and the rst's bytes when a re-run is going to delete it. Everything from
  `WriteStatus` to the claim `CommitAsync` is inside `try`. A `GitException` calls
  `RollBackClaimAsync`, which does the following, then a bare `throw;`:
  1. unstages the cmd path, plus the rst path when a re-run deletes it;
  2. writes the kept bytes back with `File.WriteAllBytes`, so a BOM and comments survive,
     and recreates a deleted rst;
  3. if either step failed, writes one stderr line through the runner's `error` sink:
     `[<id>] claim failed and could not be fully undone; files left changed: <cmd>[, <rst>]`.
  Each step runs even if the other fails. The rethrow reaches
  `CommandInfrastructure.GuardEnvironmentAsync`, which prints git's message and exits 4, as before.
- Nothing after the claim changed: the commit message, `claimCommit`, fold/amend and the
  "Lost terminal commit" handling are the same.
- `MagnaFlow.WorkerController.csproj`: `InternalsVisibleTo` for the test project, so a test
  can run the real `GuardEnvironmentAsync` and prove exit 4. `CommandInfrastructure` is `internal`.
- The doc comment on `GuardEnvironmentAsync` now mentions the claim rollback.
- Specs: nothing changed. `docs/specs/concepts/worker-run.md` step 1 was already written
  ahead with this cmd, and the code now matches it.

## Tests

Seven new tests; 302 in total, all passing (`dotnet test` in `tools/worker-controller`):
- `FailedClaimCommit_LeavesTheCmdFileByteForByteAndReady`: the cmd has a BOM and a
  frontmatter comment. Its bytes are unchanged, status is `ready`, there are no commits,
  the unstage was called, and stderr gets nothing extra.
- `FailedClaimCommit_EndsWithExit4`: runs through `GuardEnvironmentAsync`.
- `FailedClaimStage_LeavesTheCmdFileByteForByteAndReady`: `StagePathAsync` throws.
- `FailedReRunClaim_BringsTheRstBackAndKeepsAttempts`: the rst comes back byte for byte,
  `attempts: 3` is unchanged, the unstage covers both paths, and it runs before the restore
  (the rst is still missing when the unstage runs).
- `FailedUnstage_StillRestoresAndNamesTheFilesLeftChanged`: one stderr line naming both paths.
- `GitFailureAfterTheClaim_StillLeavesTheCommandCommittedAsRunning`: a later failure does not roll back.
- `GitClientTests.UnstagePathsAsync_unstages_a_change_and_a_deletion_leaving_the_tree_alone`:
  runs against real git.

## Self-answered questions

- **Which failures roll back?** Only a `GitException`, as the cmd says. An I/O error from
  `WriteStatus` or `WriteAttempts` still escapes without a rollback, as it did before.
- **Which paths are unstaged?** The cmd path always. The rst path when a re-run deletes an
  existing rst. These are unstaged even if the failure came before they were staged;
  `git reset` on a path that isn't staged does nothing.
- **Where does the "files left changed" line go?** Through the runner's `error` sink, which
  is stderr, the same as the other diagnostics. Paths are repo-relative.
- **How do we prove exit 4 when the exception escapes `RunAsync`?** I added `InternalsVisibleTo`
  instead of making `CommandInfrastructure` public. The test calls the real mapping.
- **Does `unstage` count as a mutating operation in the fake?** No. `MutatingOperations` feeds the
  "refusals mutate nothing" tests, and only the claim rollback calls the unstage.

## Uncertain / not done

- Not checked on the live Linux worker; that depends on the self-update rollout.
- In a repo with no commits yet, `git reset` would fail. The rollback would still restore
  the files and report the index as left changed. Not a realistic worker setup.
