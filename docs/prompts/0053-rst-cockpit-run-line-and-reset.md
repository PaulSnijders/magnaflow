---
title: "Cockpit: a running command says who works on it and where it is; an interrupted run shows as such and can be reset"
cmd: 0053-cmd-cockpit-run-line-and-reset.md
done: 2026-12-09
summary: "The command page now says whether a worker holds a running command and where it is, an interrupted run shows as interrupted in the lane and the overview, and Reset to ready asks the worker to set it back. To do: add cockpit.worker.command with the full mf-worker path to the installed magnaflow.yml on the worker machine, then the human kill test."
---

# Result

All five parts of the cmd are implemented, in `tools/mf-cockpit` only
(plus the Linux install seed and the specs). 0052 was in the code
(`RunState.cs`, `IProcessProbe.cs`, `RecoverCommand.cs`), so the
precondition held.

- `dotnet build tools/mf-cockpit/MfCockpit.slnx`: 0 errors, 0 warnings
  on the last build. A full rebuild of the test project prints one
  CA1416 warning in `ChatE2ETests.cs` line 117 (`File.SetUnixFileMode`),
  a file this cmd did not touch.
- `dotnet test`: 689 passed, 0 failed.
- `node scripts/spec_lint.mjs`: 0 problems.
- Browser check done, see [Browser](#browser).

## What needs a human

1. **The installed `magnaflow.yml` on the worker machine does not get
   the new key by itself.** `install.sh` seeds
   `~/.config/magnaflow/magnaflow.yml` once and never overwrites it. The
   default is the bare name `mf-worker`, resolved via `PATH`. The
   existing file names `cockpit.run.command` by full path, which
   suggests the cockpit service's `PATH` does not hold the tools. If so,
   Reset to ready will answer `exit -1` with `could not start
   'mf-worker'` until this is added under `cockpit:`:

   ```yaml
   worker:
     command: <install-dir>/mf-worker/mf-worker
   ```

   The config page shows the effective `worker.command`. I did not
   touch the installed file.
2. The human verification of the cmd: read the run line on a real
   running command, then the kill test of 0052 and see the lane say
   `interrupted` until the next poll sets it back.

## What was built

### Server

- `Infrastructure/IProcessProbe.cs` (new): the seam to the process
  table (`StartTimeUtc(pid)`), `SystemProcessProbe`, and
  `ProcessIdentity.IsSame`, the ±2 s guard. `WindowsWatchControl` now
  calls the same `IsSame`, and `SystemWatchProcessSpawner.GetProcess`
  reads through `SystemProcessProbe`, so the cockpit has one guard and
  one lookup.
- `Evidence/RunStateReader.cs` (new): reads `state.yml` with the same
  line parse the worker uses and returns `Live`, `Interrupted` or
  `Unclaimed` plus PID, phase, attempt, max attempts and phase start.
  `EvidenceReader.RunState` is the entry point the rest calls.
- `EvidenceReader.DurationSeconds` has a new optional argument
  `interrupted`: such a run ends at its last evidence write.
- `EvidenceReader.LastStep` walks the `claude.log` tail backwards and
  words the last tool call with `ChatFrames.StepOf`, a new static that
  calls the instance's own `Read`. There is one wording function.
- `AttentionRules.Build` takes the probe. An interrupted run is listed
  at once with the reason `interrupted — no worker process holds this
  run`; its `status` stays `running`. `/api/projects` and
  `/api/overview` pass the probe: a PID lookup, no spawn.
- DTOs: `CommandSummaryDto.RunState` (`live`, `interrupted`,
  `unclaimed`, null when not `running`); `CommandDetailDto.Run`
  (`RunLineDto`: state, pid, phase, attempt, maxAttempts, phaseSince,
  lastOutput, lastStep, now), null when not `running`.
- `POST /api/projects/{name}/commands/{id}/recover` in
  `CommandsEndpoints.cs`. 404 for an unknown project or id. 409 with
  `error` and no spawn for a status other than `running`, a live worker
  or an unclaimed run. Otherwise it runs `<worker.command> recover
  --project <root> <id>` in the project root with a 10 minute limit and
  answers 200 with `{exitCode, output, timedOut, dirtyTree}`. Exit 0
  writes the wake file.
- Config: `cockpit.worker.command` (`WorkerClientConfig`, default
  `mf-worker`), in the startup log line, in `GET /api/config`
  (`workerCommand`) and on the config page under `chat.command`. A
  root-level `worker:` now counts as a flat cockpit field in the legacy
  detection, like `run:`.

### Pages

- `command.js`: `RunLineView` under the meta line. The live line ticks
  once a second; `quiet for N min` in `--status-questions` from 15
  minutes; the last step as a muted second line. The interrupted line
  is in `--status-aborted` with **Reset to ready**. The result of a
  press (`mf-worker recover: exit N`, the output in a `<pre>`, and the
  link `see the changes` for the dirty-tree refusal) is kept in page
  state, so it is still there after the command has left `running`.
- `project.js`: the pill `interrupted` with a `title` on an interrupted
  row. Sound cues are untouched.
- Both pages: a 30 second interval that exists only while something is
  `running`, through the same `load()` as an SSE refetch.
- `style.css`: layout classes and `.pill.interrupted`, existing colour
  variables only.

### Install and docs

- `tools/install/magnaflow.linux.yml`: `cockpit.worker.command` with
  the placeholder path; `install.sh` substitutes it with the same `sed`
  as the others (only comments changed there). There is no Windows seed
  that lists `run.command`, so nothing was added for Windows.
- `tools/mf-cockpit/README.md`: new section Run line and Reset to
  ready, and the key in the config list.

## Spec corrections

The specs edited ahead held. Additions from the code, no reversals:

- `cockpit/command.md#run-line`:
  - the times are counted on the server's clock (each response carries
    `now`), so a browser with a wrong clock shows the same numbers;
  - the reset's spawn has a 10 minute limit, and what the worker said
    stays on the page until a reload;
  - a `state.yml` that cannot be read or names no process counts as no
    `state.yml`.
- `cockpit/config.md`: names `worker.command`.
- `concepts/evidence-layout.md`: `RunStateReader.cs` in the `Code:`
  line.
- `STATUS.md`: one Recent spec updates line.

## Tests

`RunStateTests.cs` (new) covers the Verify list:

- the states with a fake probe: live (inside the ±2 s), PID gone, PID
  alive with another start time, no file, four unparsable files;
- duration of an interrupted run stops at the last write;
- `AttentionRules` lists an interrupted run at once, and leaves a live
  and an unclaimed run to the 15 minute rule;
- lane and detail carry the state through the real endpoints, and the
  same files read as interrupted once the PID is gone;
- the last step equals `ChatFrames.Read(...).Step` for the same event,
  and is absent in the `build` phase;
- recover: 409 without a spawn for a live worker, an unclaimed run and
  a `done` command, 404 for unknown ids; the spawn's executable,
  arguments and working directory; the wake file on exit 0 and not on
  exit 3; `dirtyTree` on the dirty-tree refusal;
- `GET /api/config` shows the configured worker command.

`AttentionRulesTests` pass a `FakeProcessProbe` (new in
`TestSupport.cs`); `CockpitConfigTests` assert the default.

Not covered by a test: that the 10 minute limit is passed to the
runner (`FakeProcessRunner` does not record the timeout), and the page
scripts themselves, which were checked in the browser instead.

## Browser

A cockpit from `bin/Debug` on port 5391 against a scratch project in
`/tmp` with three `running` commands, driven in headless Chromium over
its debug port. The installed cockpit was not touched; the scratch
folder, the cockpit and the browser are gone again.

- **Live** (`state.yml` with the scratch cockpit's own PID and start
  time): `worker alive (pid 3110448) · attempt 1/3: agent · 3:34 in
  this phase · last output 3 min ago`, second line `Running dotnet
  build`. Three seconds later the phase time read `3:37`.
- **Quiet**: with the log's mtime set 17 minutes back, `quiet for 17
  min` in `rgb(255, 192, 77)`, the questions colour.
- **Interrupted** (PID 999999): the lane pill reads `interrupted` in
  `rgb(229, 72, 77)` with its `title`, duration `2:00` and not
  counting; the command page reads `no worker process: this run was
  interrupted · last output 14:28:05 (2 h ago)` with the button; the
  overview lists it under Attention.
- **Press** with a stub `cockpit.worker.command` that prints and exits
  3: the page shows `mf-worker recover: exit 3`, the link `see the
  changes` to `changes.html?p=scratch`, and the stub's two lines,
  including the arguments it got (`recover --project <root>
  0002-dead`). No wake file was written.
- **Unclaimed**: the muted sentence, no button, pill `running`.
- **Config page**: `worker.command` with the stub's path.

Not checked in the browser: a press that ends in exit 0 (covered by
the endpoint test), and the 30 second refetch firing (the interval is
plain code; I did not wait for it).

## Self-answered questions

- **Which seam for the process lookup?** A new `IProcessProbe` in the
  cockpit, mirroring the worker's. `IWatchProcessSpawner` can also
  spawn and kill, which the lane reader must not hold.
- **A `state.yml` that is there but names no process?** Unclaimed, so
  no button. The cmd says an unparsable file counts as unclaimed, and
  `recover` would refuse it anyway.
- **HTTP status when the worker refuses or aborts?** 200 with the exit
  code and output: the spawn happened. 409 is only for "not spawned".
- **How to recognise the dirty-tree refusal?** Exit 3 and the worker's
  fixed wording `the working tree has changes`. The server sets
  `dirtyTree`, so the page parses no text. If the worker's wording
  changes, the link disappears and the output still shows.
- **A timeout of the spawn?** Reported as `timedOut` with the output so
  far and a `timed out after 10 minutes` line; no wake file.
- **Phase wording for cases the spec does not list?** `plan` reads
  `planning`; an unknown phase is shown as written; with attempt 0 the
  `attempt n/m:` prefix is left out.
- **"last output" when no log exists yet?** That part of the line is
  left out.
- **Is the last step shown for an interrupted run?** No, only for a
  live worker in `plan` or `agent`: a dead run has no current step.
- **Whose clock do the ticking times use?** The server's. The cmd says
  "from the timestamps"; a cockpit opened from another machine with a
  different clock would otherwise show wrong ages.
- **The overview's "may be stuck" for a live but quiet worker?**
  Unchanged: the 15 minute rule still holds for every `running` command
  that is not interrupted.
- **The Attention item's status for an interrupted run?** `running`,
  with the reason saying interrupted. The cmd says the project's Status
  pill stays `running`, and the lane status is still `running` in git.
- **Does the command page's header pill change?** No. The spec puts
  `interrupted` on the lane row and in the run line only.
- **Windows seed?** No file lists `run.command`, so nothing was added.
- **The kit skill `magnaflow/`?** Unchanged: `cockpit.worker.command`
  is machine config, not `.magnaflow/config.yml`.

## Uncertain

- Whether the cockpit service on the worker machine finds `mf-worker`
  on its `PATH`: see point 1 under What needs a human.
- The last step comes from the 200-line `claude.log` tail, which can
  span phases. Right after a new attempt starts, before the agent's
  first tool call, the line can show the last step of the previous
  attempt. The spec asks for exactly this source, so I left it.
