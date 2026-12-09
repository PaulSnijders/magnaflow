# Technical

`.magnaflow/` at the project root is the runtime plane: what tools write
while they work, as opposed to the lane in `docs/prompts/`, which is
what they report. This file pins the worker's part, `.magnaflow/<id>/`,
and what its readers rely on.

```text
.magnaflow/
  config.yml           # project config: committed (see machine-config)
  actions.yml          # optional action definitions: committed (see actions)
  actions/             # per action: <name>.request, <name>.log, <name>.last.yml
  <id>/                # one per command that has run; <id> = NNNN-name
    claude.log         # raw agent output, plan phase + every attempt
    build.log          # build command output per attempt
    test.log           # test command output per attempt (only with a `test:` gate)
    hook.log           # output of hooks.after_run (only with that hook)
    session.yml        # the agent session the last run ended with
    state.yml          # only while a run is in flight: who runs it and where it is
  mf-watch.log, mf-watch.lock, mf-watch.wake   # mf-watch (watch-supervision)
  run/                 # mf-run PID files and service logs (mf-run), including the
                       # stable instance's stable.pid, stable.log, stable-publish.log
  stable/              # mf-run's stable instance: next/, current/, prev/ (published
                       # builds), state.yml, promote.lock (mf-run#stable-instance)
```

## Logs

- Plain UTF-8 text without a BOM. Files are **appended** across runs and
  never truncated, so one file holds a command's whole history,
  including runs before and after a questions pause.
- Section headers, one line each, timestamps in local time without an
  offset:
  - plan phase in `claude.log`: `=== plan — yyyy-MM-ddTHH:mm:ss ===`
  - each implementation attempt, in all three logs:
    `=== attempt N/M — yyyy-MM-ddTHH:mm:ss ===`
- `claude.log` holds the agent's raw `stream-json` lines verbatim. The
  build and test logs hold the merged output of every command in that
  section.
- `hook.log` gets one header per hook run,
  `=== after_run <status> — yyyy-MM-ddTHH:mm:ss ===`, then the script's
  output, then `after_run <problem>` when it failed. It is written after
  the outcome commit ([worker run](worker-run.md#after-run-hook)).
- The writers are flushed and closed before any staging. An open log can
  look empty to git.

## session.yml

```yaml
session: <agent session id>
```

Written at the end of every run that has a session id (pause or
terminal outcome), overwriting the previous one. Nothing is written when
the agent never reported one. Readers treat a missing file, a missing key
or a blank value as "no session". See [session resume](session-resume.md).

## state.yml {#state-yml}

The worker's own account of a run in flight. It answers two questions
no log can: does a worker still hold this command, and where is it.

```yaml
pid: 48213
started: 2026-12-09T12:46:10.4821730Z   # the worker's process start time, UTC round-trip
phase: agent             # plan | agent | build | tests | finishing
attempt: 1               # 0 during plan
max_attempts: 3
phase_since: 2026-12-09T12:51:02Z
```

- **Written** once the preconditions pass, before the claim. So a
  command that is `running` in git has a `state.yml` on the machine
  that claimed it. Rewritten at every phase change, as a whole file
  (write beside it, then rename), so a reader never sees half of one.
- **Phases**: `plan`, then per attempt `agent`, `build`, `tests` (the
  names an abort reason uses), then `finishing` from the work commit to
  the end of the run (terminal commit, `mf-run start`, hook, promote).
- **Deleted** whenever the worker itself moves the command out of
  `running`: a pause, a terminal outcome, a refusal that sets it back
  to `ready`, a failed claim. It stays when the worker stops and leaves
  the command `running` (a git failure that exits 4), and of course
  when the worker is killed.
- **Never fails a run**: when it cannot be written or deleted, the
  worker prints one line and goes on.
- **Never a change in the tree, never committed**: in a project that
  still tracks `.magnaflow/`, the worker's clean-tree checks (the run's
  dirty-tree guard, `recover`, the after-run hook's check) leave
  `.magnaflow/*/state.yml` out, and staging the evidence folder leaves
  it out too. The logs of an interrupted run do count there, so in
  such a project `recover` refuses on them.
- **A worker is live** when `state.yml` exists, a process with that PID
  exists and its OS start time matches `started` within ±2 s: the
  PID-reuse guard of [mf-watch's lock file](watch-supervision.md#lock-file).
- **An interrupted run** is a command that is `running` and has a
  `state.yml` whose worker is not live: a worker on this machine
  claimed it and is gone. [`mf-worker recover`](../worker/recover.md)
  sets it back.
- **`running` without a `state.yml`** proves nothing, and no tool acts
  on it: the command is run by hand (`/cmd-go` claims `running` with no
  worker at all), or on another machine, or by a worker from before
  this file existed.

## Why machine-local

The whole folder except `config.yml` is gitignored, as `.magnaflow/*`
plus `!.magnaflow/config.yml`. A project with
[actions](actions.md) adds `!.magnaflow/actions.yml`. Reasons:

- Logs are megabytes of output no one reviews. The committed audit
  trail is the rst and its `summary:` line.
- `stable/` holds whole published builds, three at a time while a
  promote swaps. They are rebuilt from the committed tree on demand.
- Session ids only resolve on the machine, and in the checkout path,
  that ran them, so committing them would point other machines at
  nothing.
- Untracked but not ignored, they would dirty the tree after every run.
  The worker's dirty-tree guard would then refuse the next run, and
  mf-watch would stall on it.

## What the worker commits

Before each outcome commit, the worker stages `.magnaflow/<id>/` only
when the folder exists and the project does not ignore it
(`git check-ignore`). Both cases are normal, so neither can cost the run
its commit. A project that still tracks `.magnaflow/` gets its evidence
committed as before. The work commit always excludes `.magnaflow/`.

## Readers rely on

- **Cockpit** (`EvidenceReader`) is read-only and never writes here. It
  tails the three logs, reads `session.yml`, and computes duration from
  the timestamp in `claude.log`'s **first line** to the latest write of
  the three logs, or to now while `running` with a live worker (an
  [interrupted run](#state-yml) ends at its latest write). It reads
  `state.yml` for the live worker, the phase and the attempt. Because logs append, a
  re-run command's duration spans from its very first run, including
  any questions pause. The first-line header format is a contract: a
  first line that does not match the header gives no duration.
- **Cockpit follow-up** reads the parent's `session.yml` to fill the new
  draft's `resume:` with a raw session id.
- **Worker** reads `session.yml` for self-resume and for `resume:`
  pointing at a command id. The existence of `.magnaflow/<id>/` is what
  "this command has run" means to `ResumeResolver`. `recover` reads
  `state.yml`.

DRAFT: generated from code, not human-reviewed.

Code: tools/worker-controller/src/MagnaFlow.WorkerController/Execution/AttemptLogWriter.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/SessionEvidence.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/RunState.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Infrastructure/IProcessProbe.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Commands/RecoverCommand.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Infrastructure/GitClient.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Evidence/EvidenceReader.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Evidence/RunStateReader.cs, tools/mf-run/src/MagnaFlow.MfRun/Runtime/StableInstance.cs, .gitignore
Why: prompts/0017-cmd-terminal-commit-survives-evidence-staging.md, decisions/0018-stable-instance.md, decisions/0028-interrupted-runs-recover-themselves.md
