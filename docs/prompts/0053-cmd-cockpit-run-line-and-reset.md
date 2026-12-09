---
title: "Cockpit: a running command says who works on it and where it is; an interrupted run shows as such and can be reset"
status: done
created: 2026-12-09
specs:
  - docs/specs/cockpit/command.md
  - docs/specs/cockpit/project.md
  - docs/specs/cockpit/index.md
  - docs/specs/concepts/evidence-layout.md
  - docs/specs/worker/recover.md
  - docs/specs/concepts/machine-config.md
attempts: 1
---

## Context

A command can run for a long time, and today the cockpit cannot say
whether it is working or dead. On 2026-12-09 command 0332 of a
customer project showed `running` with a duration that kept counting
for two hours; its worker had been killed after 32 seconds. The only
trace was one line in the watcher log.

0052 gave the worker a file that answers this,
`.magnaflow/<id>/state.yml` (PID, start time, phase, attempt), and a
subcommand that sets an interrupted run back, `mf-worker recover`,
which mf-watch now calls by itself. This cmd is the window on both.
**0052 must be `done` before this runs**; if `state.yml` or `recover`
is not in the code yet, stop with a question.

The specs are edited ahead and are the order: `cockpit/command.md`
(Run line, Live updates), `cockpit/project.md` (Lane),
`cockpit/index.md` (Attention), and for the definitions
`concepts/evidence-layout.md#state-yml` and `worker/recover.md`.

## Task

### 1. Read the run state (server)

- `EvidenceReader` reads `state.yml` and decides one of three for a
  `running` command: **live** (file present, a process with that PID
  exists and its start time is within ±2 s of `started`),
  **interrupted** (file present, worker not live), **unclaimed** (no
  file). The guard is the one `WindowsWatchControl` already applies to
  `mf-watch.lock`; reuse that code inside the cockpit. Put the process
  lookup behind a seam so tests do not depend on real PIDs. It must
  work on Linux and Windows.
- A `state.yml` that does not parse counts as unclaimed, never as an
  error on the page.
- The lane rows (`GET /api/projects/{name}/commands`) and the command
  detail carry this state for `running` commands; the detail also
  carries phase, attempt, max attempts, phase start, the PID and the
  latest log write. Shape the DTO as you see fit; the cockpit's own
  pages are the only client.
- **Duration** (`EvidenceReader.DurationSeconds`): a `running` command
  counts to now only when it is live or unclaimed. An interrupted run
  ends at its last evidence write.
- **Last step**: from the `claude.log` tail the detail already reads,
  take the last `assistant` event with a `tool_use` block and word it
  with the function the chat uses (`ChatFrames`, the `"Read" =>
  "Reading " + …` mapping), relative to the project root. One wording
  function for chat and command page, not a copy. Only in the phases
  `plan` and `agent`.

### 2. Command page: the run line

As `cockpit/command.md#run-line`, in `assets/pages/` for
`command.html`:

- Live: `worker alive (pid N) · <phase> · m:ss in this phase · last
  output N s ago`, the two times ticking client-side from the
  timestamps; `quiet for N min` in the warning colour from 15 minutes
  without a log write; the last step as a second muted line.
- Interrupted: the line in the `aborted` colour, the time of the last
  output, and **Reset to ready**.
- Unclaimed: the muted sentence, no button.
- No new colours: use the existing status colours from `style.css`.

### 3. Reset to ready

- `POST /api/projects/{name}/commands/{id}/recover`. It answers 409
  with an `error`, without spawning, unless the cockpit itself sees an
  interrupted run (status `running`, `state.yml` present, worker not
  live). Unknown project or id: 404.
- Otherwise it spawns `<cockpit.worker.command> recover --project
  <root> <id>` through `IProcessRunner`, with a limit of 10 minutes
  (an abort by `recover` may run `mf-run start` and the after-run
  hook), and returns the exit code and the output. The page shows
  both inline. Exit 0: the cockpit writes the wake file, as the ready
  endpoint does. Exit 3 whose reason is the dirty tree: the message
  links to `changes.html?p=<name>`.
- New machine config key `cockpit.worker.command`, default
  `mf-worker`, resolved via `PATH` like `cockpit.run.command`. Show it
  on the config page where `run.command` is shown, log it in the
  startup line, and add it to `tools/install/magnaflow.linux.yml` and
  the Windows seed only if those files list `run.command` today.
- The cockpit writes no cmd file and makes no commit here. The worker
  does.

### 4. Lane, overview, refresh

- Project page lane: an interrupted `running` row shows the pill
  `interrupted` in the `aborted` colour with a `title` that says no
  worker process holds it. Sound cues: none for this; they stay on
  terminal transitions.
- Overview: `AttentionRules.Build` lists an interrupted run at once as
  "interrupted"; the 15-minute "may be stuck" rule stays for every
  other `running` command. The project's Status pill is unchanged
  (`running`).
- While a command is `running`, the command page and the project
  page's lane refetch every 30 seconds, next to the SSE refetch: a
  worker that dies writes no file. Stop the timer when nothing is
  `running`. A refetch keeps open blocks, focus and scroll as every
  live refetch does.

### 5. Specs and docs

- The specs are already written. Correct them in the same commit only
  where the implementation had to differ, and list each point in the
  rst.
- `cockpit/config.md`: `worker.command`, if that page's spec names the
  commands it shows.
- `tools/mf-cockpit/README.md`: the run line, the reset, the config
  key.

## Must not change

- The cockpit never writes inside `.magnaflow/<id>/` and never writes
  a command's status other than `draft → ready`. Reset to ready is a
  spawn of the worker.
- The cockpit never kills a process. A live worker that looks stuck
  (`quiet for …`) gets no button.
- `/api/projects` stays git-free and mf-run-free. A process lookup by
  PID is allowed there; a spawn is not.
- A command that is not `running` renders exactly as before.
- Keyboard model, page width and appearance rules of
  `concepts/design.md`.

## Verify

- xUnit: the three states from a fixture `state.yml` with a fake
  process lookup (live, PID gone, PID alive with another start time,
  no file, unparsable file); duration of an interrupted run stops at
  the last write; `AttentionRules` lists it at once; the recover
  endpoint answers 409 for a live worker, for an unclaimed run and
  for a status other than `running`, spawns the configured command
  with the right arguments otherwise (fake `IProcessRunner`), writes
  the wake file on exit 0 and not on exit 3; the last-step wording
  matches the chat's for the same event.
- The solution builds with 0 warnings, all tests green.
- `node scripts/spec_lint.mjs` green.
- Browser, in this run if a cockpit can be started from the build
  output against a scratch project (not the installed one), else say
  so in the rst: a hand-made `state.yml` with your own PID and start
  time shows the live line with ticking times; with a PID that does
  not exist the row and the page show `interrupted` and the button; a
  press with a stub `cockpit.worker.command` shows the stub's exit
  code and output. `## Browser` section in the rst.
- **Human, after the self-update has rolled this out**: open a
  running command in a real project and read the run line; then the
  kill test of 0052 and see the lane say `interrupted` until the next
  poll sets it back.

## Not in scope

- An AI judgement of whether the agent is doing well. Phase, attempt
  and last output answer "is it alive and where is it" first.
- An expected finish time. Runs vary too much for an honest number.
- A cancel or kill button for a live worker.
- A reset for a `running` command without `state.yml` (0052 says why).
