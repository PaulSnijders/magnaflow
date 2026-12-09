---
title: "A killed worker no longer leaves its command stuck: state.yml, mf-worker recover, and mf-watch asks for it"
cmd: 0052-cmd-interrupted-runs-recover.md
done: 2026-12-09
summary: "The worker now records its process in state.yml, mf-worker recover sets an interrupted run back to ready (or aborts it when the attempts are used up), and mf-watch asks for that at every poll. Still to do by hand after the self-update: the kill -9 check in a scratch project."
---

# Report

## What was done

### Worker: `.magnaflow/<id>/state.yml`

- New `Execution/RunState.cs` writes, reads and deletes the file. A write
  goes to `state.yml.tmp` and is renamed over the file. A failed write or
  delete is one stdout line (`[<id>] could not write state.yml (<phase>): …`)
  and the run goes on.
- `TaskRunner.RunAsync` writes it after the last precondition and before the
  claim (`plan`, attempt 0), then `agent`, `build`, `tests` per attempt, then
  `finishing` right before the work-plane staging. A run that never reaches
  the work plane (planning-only abort) gets `finishing` right before its
  terminal step.
- Deleted: after a failed claim's rollback, after the stop-refusal commit and
  push, after a questions pause (after its hook), after a terminal outcome
  (after hook and promote). Kept: a lost terminal commit (exit 4) and any
  `GitException` that leaves the run mid-way.
- `pid` and `started` come through a new seam, `Infrastructure/IProcessProbe.cs`
  (`SystemProcessProbe` = `Process.GetProcessById` + `StartTime`, the lookup
  mf-run's PID file guard uses). `TaskRunner` takes it as an optional last
  constructor argument.

### Worker: `mf-worker recover <cmd-id>`

- `Commands/RecoverCommand.cs` plus `Execution/TaskRunner.Recover.cs`
  (`TaskRunner` is now `partial`). Registered in `WorkerCli`, listed in the
  usage text.
- To reuse the run's terminal path, the closures inside `RunAsync` became
  private members of `TaskRunner`: `PushToRemoteAsync`, `RunMfRunAsync`,
  `RunAfterRunHookAsync`, `TryResolveAfterRunHook` and `EndTerminalAsync`
  (steps 7 and 8: attempts and status, fallback rst, `mf-run start`, fold or
  terminal commit, push, outcome line, hook). The run and `recover` both call
  `EndTerminalAsync`; there is no second terminal path. The code moved
  unchanged; the 385 existing worker tests passed before any new test was
  added.
- Set-back commit: `git commit -- <cmd file>` (`CommitPathsAsync`), so it
  holds the cmd file alone whatever the index holds. If that commit fails,
  the cmd file's bytes are written back, `state.yml` stays and the command
  exits 4.
- `RstFile.WriteInterruptedFallback` is the fallback rst for the abort.
- `recover` prints through plain `Console.Out`, not the grey Spectre markup
  the other subcommands use: a console wraps long lines when its output is
  not a terminal, and mf-watch and the cockpit read the `refused:` line and
  the outcome line as they are.

### mf-watch

- `NotifyNewStaleRunning` is gone. `RecoverInterruptedAsync` runs at every
  scan of a synced poll; `RecoverOneAsync` spawns
  `<worker.command> recover --project <root> <id> <worker.args...>` under
  `worker_timeout_minutes` and maps the exit code as the spec says.
- Memory is `_recoverTried`; `RunOneAsync` removes the id when it dispatches.
  On an unsynced poll nothing is spawned and nothing is remembered.
- While a `recover` runs, `IsDispatching` is true (the abort path runs
  `mf-run start` and the hook), so the first Ctrl+C says a worker is running.

### Docs and kit

- READMEs of worker and mf-watch: the subcommand, the file, the changed
  notifications.
- Kit skill `skills/magnaflow/SKILL.md`: new section "A cmd that stays
  `running`", and `state.yml` in the list of machine-local files. Installed
  copy `.claude/skills/magnaflow/SKILL.md` is identical; `spec-kit.zip` was
  rebuilt with the command from the root `CLAUDE.md`. That command runs
  `git add tools/mf-spec/spec-kit`, so that one file is already staged. No
  kit version bump (0050 did not bump for a skill change either).
- `docs/specs/STATUS.md`: one line under Recent spec updates.

## Where the specs were corrected or extended

The behaviour the specs ordered is implemented as written. These points were
added because the code had to decide something the spec did not say:

- `worker/recover.md`
  - A fifth refusal: a `state.yml` that names no process (no readable `pid`
    and `started`) is `refused: <id> has an unreadable state.yml`.
  - The work-branch guard is a `refused:` line on stdout with exit 3
    (`the working copy is on '<branch>', the work branch of <other id>`),
    not the stderr lines `run` prints, so mf-watch and the cockpit can show
    it.
  - A `hooks.after_run` script that does not resolve is exit 2, before the
    four checks.
  - Step 4: a `state.yml` itself never counts as a change.
  - Output: the lines around the outcome line; after a set-back the outcome
    line is the last one.
- `concepts/evidence-layout.md#state-yml`: two bullets (a failure never
  fails a run; never a change in the tree and never committed in a project
  that tracks `.magnaflow/`). `Code:` line extended.
- `watch/mf-watch.md`: the scans after a dispatch ask too; once per
  interruption also after an error; no `recover` after a shutdown request.
- `concepts/worker-run.md`, `concepts/command-lifecycle.md`: `Code:` lines
  only. `worker/recover.md` has no `Code:` line, like `worker/run.md`.

## Projects that still track `.magnaflow/`

How a leftover or in-flight `state.yml` is kept out (the cmd asked to say):

- `GitClient.IsWorkingTreeCleanAsync` and `GetDirtyPathsAsync` run
  `git status --porcelain -- . ':(exclude,glob).magnaflow/*/state.yml'`.
  That covers the run's dirty-tree guard, `recover` step 4 and the after-run
  hook's left-dirty check.
- `GitClient.StageIfPresentAsync` stages a folder with
  `:(exclude)<folder>/state.yml`, so no outcome commit or hook-log commit
  can hold it. The work commit already excluded `.magnaflow/`.
- Proven against real git in
  `RecoverRealGitTests.InAProjectThatTracksMagnaflow_StateYmlIsNeitherAChangeNorCommitted`.
- Not solved, and not asked: in such a project an interrupted run also
  leaves its logs modified or untracked, and those do count as changes, so
  `recover` refuses there and a human commits or discards them. In the
  normal gitignored setup none of this applies.
- mf-watch's own clean check (branch follow) and the cockpit's dirty pill
  were not touched; in a tracking project they would show an in-flight
  `state.yml` as dirty.

## Verification

- `dotnet build`: worker-controller and mf-watch 0 warnings, 0 errors (clean
  rebuild). The worker solution had one existing warning (CS8602 in
  `ActionsFileTests.cs`, from 0047); I fixed it with one `!` because the cmd
  asks for 0 warnings. mf-cockpit has one warning of its own, untouched.
- `dotnet test`: worker-controller 426 passed (385 before), mf-watch 231
  passed, mf-run 105, mf-cockpit 671.
- `node scripts/spec_lint.mjs`: 0 problems.
- New tests: `RunStateTests` (lifecycle, file format, write failure,
  liveness tolerance), `RecoverTests` (every refusal, set-back, abort with
  rst, `mf-run start` and hook, the re-run bound, failed commit),
  `RecoverRealGitTests` (commit content, clean-tree check, tracked
  `.magnaflow/`), `CliTests` (strict parsing, usage, help),
  `WatchLoopRecoverTests` (the five cases of the cmd plus queue order,
  errors, shutdown, nothing written in the lane).
- Two old mf-watch tests were removed because their behaviour is replaced:
  `WorkerCrashLeavingStatusStuckRunningIsNotifiedAsErrorAndNotAgainNextPoll`
  and `RunningStatusFoundOnStartupIsNotifiedOnceNotEveryPoll`.
- **Process liveness, which OS**: only Linux was exercised. The xUnit tests
  use the fake probe, except one that checks the worker's own freshly
  written `state.yml` against the real process table. By hand, with the
  built binary in a scratch repo under `/tmp`: a live `sleep` process with
  its real start time was refused (`is still running (pid …)`), a dead PID
  was set back, a dirty tree was refused, and the third interruption ended
  `aborted` with the fallback rst. The Windows path (same .NET calls) was
  not run.
- **Not done, for the human** after the self-update: the `kill -9` check
  from the cmd's Verify list. Nothing was installed or restarted from this
  run.

## Uncertain or worth knowing

- A run that mf-watch itself kills on `worker_timeout_minutes` is asked
  about right after, in the same poll. Whether the agent process dies with
  the worker depends on CliWrap killing the whole process tree on a timeout;
  I believe it does but did not verify it. If an agent survived and wrote
  after `recover` ran, the next run would refuse on the dirty tree.
- `recover` on a lost terminal commit: the working file says `done` or
  `aborted`, so it is refused on status; `state.yml` stays until the next
  claim overwrites it.
- A worker killed between its outcome commit and the end of the hook or
  promote leaves a `state.yml` beside a command that is no longer `running`.
  It is harmless (`recover` refuses on status), but the cockpit (0053)
  should not read "a state.yml exists" as "running".
- `process.StartTime` on Linux is derived from boot time and clock ticks.
  Reading it twice gave the same value in every test, well inside ±2 s, but
  a large clock step between the write and a later `recover` could move it.
  That would make a live worker look dead; the clean-tree check is then the
  remaining guard.
- The `run`-on-`running` refusal text still says "reset status to ready
  manually". I left it byte for byte because the cmd forbids changing
  existing output; a pointer to `mf-worker recover` would be better.

## Self-answered questions

- **When is `state.yml` deleted on an outcome: at the status commit, or at
  the end of the run?** The spec says both "when the worker moves the
  command out of `running`" and "`finishing` … to the end of the run (hook,
  promote)". Answer: at the very end, after hook and promote, so a reader
  sees a live `finishing` worker throughout.
- **How to keep `state.yml` out of the tree checks and commits in a project
  that tracks `.magnaflow/`?** Answer: pathspec excludes in the worker's git
  client, see above. I did not touch `.git/info/exclude` or write a nested
  `.gitignore`: both would change the project behind its back.
- **What if `state.yml` exists but is unreadable?** Answer: refuse, exit 3.
  Nothing is proven.
- **Does the work-branch guard of `recover` print like `run`'s?** Answer: as
  a `refused:` stdout line, because its readers are mf-watch and the
  cockpit.
- **Is an unresolvable `hooks.after_run` checked on the set-back path too,
  where no hook runs?** Answer: yes, exit 2 on both paths; the next run
  would refuse on it anyway, and one rule is easier to predict.
- **What is n in "interrupted n times"?** Answer: the `attempts` value after
  the increment, as the spec's example reads, even when earlier attempts
  were ordinary failures.
- **Which line is "the worker's last stdout line" when a push line is
  printed too?** Answer: `recover` prints its outcome line after the push,
  and mf-watch strips the `[<id>] ` prefix for the message.
- **Do the scans after a dispatch ask for `recover` too?** Answer: yes, the
  spec says "at a scan". Each id is still dispatched once per poll, so a
  command that keeps getting interrupted costs one attempt per poll and
  stops at `max_attempts`.
- **Does mf-watch remember an id after an error or a timeout of `recover`?**
  Answer: yes, once per interruption for every outcome, or a broken worker
  would be spawned every poll.
- **Does `recover` start after a shutdown request?** Answer: no, like a
  dispatch or an action.
- **Message for exit 3 without a `refused:` line?** Answer: `the worker
  refused to set it back (exit 3)`.
- **Kit version bump for a skill-only change?** Answer: none, as 0050 did.
