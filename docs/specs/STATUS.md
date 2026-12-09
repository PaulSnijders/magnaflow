# Spec status

Generated: 2026-10-06 by /spec-drift

Quality pass: none

## Missing specs

none

## Specs without a page

none

## Stale specs (code ahead — enforcement gap)

none

## Spec ahead (implementation pending)

none

## Hotfix debt

none

## Format problems

none

## Recent spec updates

- 2026-12-09 — 0050: concepts/agent-profiles.md (the key `files: committed`, new section The committed view, a guarantees row, the first limit now only for a profile without the key, the boundary test's second action), cockpit/chat.md (the working directory and the "committed files could not be prepared" notice under Read-only by construction, `Reading` relative to the working directory under Working state, `sessionFiles` and that a project-root session is not resumed in the view, the delete call under History, For apps), worker/action.md (Order step 5, exit code 1) and concepts/machine-config.md (the key in the list) updated with the code. Kit skill `magnaflow/config.md` documents `files: committed`. Why: decisions/0027.
- 2026-12-09 — 0049: new page cockpit/changes.md (working tree and commit view, diffs, Commit all, recent commits) implemented with `project.md#git` (the dirty/clean pill and the commit hashes are links; Commit all asks while a command runs, enforced by a 409) and the diff sentence in concepts/design.md; the specs were edited ahead. Two additions to changes.md from the code: an untracked symbolic link is never followed and an empty file, folder or link says what it is (Diffs, Reading only what git shows), and no diff runs an external diff tool or a textconv filter.
- 2026-12-09 — 0047: concepts/actions.md (`tree: none`: the key, Guards, the post-run check, When an action runs: beside a worker run, What an action may do), worker/action.md (Order steps 2, 3 and 6, exit code 2), watch/mf-watch.md (new section Beside a worker run, One poll steps 4 and 5, Shutdown waits for such an action) and cockpit/project.md#actions (`· no tree`, Run during a command) updated with the code. Kit skill `magnaflow/actions.md` documents `tree: none`. Why: decisions/0026.
- 2026-12-09 — 0045: cockpit/chat.md updated with the code: new section For apps (an app's backend may call the chat API; no auth of its own), Stream contract (request fields `profile`, `history`, `client`; frames `text` and `step` next to `line`), Working state (the step wording is the server's), History (`profile` and `client` in the chat file, `client` in the list, the carried-over notice) and Layout (the client label in the menu).
- 2026-12-09 — 0044C: concepts/agent-profiles.md (What a profile becomes): `--restricted` does not load the project's `CLAUDE.md` (checked with the real agent, 2.1.340), so a `read` profile that needs the project's conventions names an `instructions` file that says to read them. This repo now has a `chat` profile (`access: read`, `instructions: docs/agents/chat.md`). No code.
- 2026-12-09 — 0044B: cockpit/chat.md (Read-only by construction): config cannot remove plan mode again. Without a `chat` profile `--permission-mode plan` is the last flag of the argv, and a `--permission-mode` in `cockpit.chat.args` is dropped with one line in the cockpit log at startup. The chat with a profile is unchanged.
- 2026-12-09 — 0044: new concept concepts/agent-profiles.md (`agent.profiles` in config.yml: what a `read` profile guarantees and what it does not, from tests with the real agent). concepts/machine-config.md (the section and its readers row), concepts/actions.md and worker/action.md (`profile` on a prompt action), cockpit/chat.md (Read-only by construction: the `chat` profile, and that plan mode alone is no boundary) and cockpit/project.md#actions (`· profile <name>`) updated with the code. Kit skill `magnaflow` (`config.md`, `actions.md`) documents profiles. Why: decisions/0025.
- 2026-12-09 — 0042D: concepts/design.md (page width: Overview 1100px, every other page 1600px), cockpit/index.md#keyboard (no row highlight on a row with a text field) and cockpit/chat.md#layout (composer background never changes on focus) implemented; the specs were edited ahead and needed no change. The ready endpoint's failed wake write now goes to the cockpit log (command.md#header unchanged).
- 2026-12-08 — 0043: run/mf-run.md (Usage, Config `keep_running` and #keep-running, Integration) and cockpit/project.md#run (Start all / Stop all skip a keep_running service) implemented; the specs were edited ahead and needed no change. Kit skill `magnaflow/config.md` documents `keep_running`.
- 2026-12-08 — 0042C: cockpit/chat.md (Layout: one page scroll, sticky composer, auto-growing input; Stream contract `commandId`/`commandError`; Make this a command as the one agent-written draft), cockpit/command.md#header (Make this command ready, primary, wakes the watcher), cockpit/project.md (lane Make ready wakes it through the same endpoint) and concepts/command-lifecycle.md (no cockpit `create ready`) implemented; the specs were edited ahead and needed no change. Old chats keep their link: a stored "Build this" user line also places "Drafted as".
- 2026-12-07 — 0042B: concepts/command-lifecycle.md "Name from a title" (60-character slug cap on a `-` boundary) and "cmd frontmatter" (cockpit writes `title` double-quoted) implemented; `CmdFileLite.cs` added to its Code line. Line breaks in a title (CR, LF, NEL, LS, PS) become one space.
- 2026-12-07 — 0042: cockpit/chat.md (Layout, Address, Stream contract, Working state, History, Build this) and concepts/command-lifecycle.md (cockpit `create ready`, `cockpit: create ready <id>`) implemented. Small additions where the implementation had to choose: the chat request carries an optional `title` (the typed text when a context line was prepended); Build this on a chat with no stored file is a 409 like one without a session; a failed commit after the write is reported as "written but not committed".
- 2026-12-07 — 0041: concepts/actions.md (`cron` schedule, the Cron section, validation per action), worker/action.md step 1, watch/mf-watch.md one poll step 5 and cockpit/project.md#actions (cron schedule text, invalid-action row) implemented. The specs were edited ahead and needed no change. The kit's magnaflow skill (`actions.md`) documents `cron` and per-action validation.
- 2026-12-02 — 0038: cockpit/index.md (compact Projects table with the server-side `indicator` field, Keyboard) and cockpit/project.md (New draft toggle, quieter Run rows with a log info line, stable sha as date tooltip, lane visible rows up to the newest done, branch switch on select) implemented; the specs were edited ahead and needed no change. The index also stopped refetching on `run` SSE events, since it no longer shows run state.
- 2026-11-25 — 0036B: cockpit/index.md#page-rendering now holds for all seven pages (specs, command, chat, config and scratchpad moved to `assets/pages/`); `app.js` and `md.js` are ES modules, `window.Cockpit` is gone. cockpit/chat.md: the streamed reply autoscrolls only while you are at the bottom. Scratchpad "keep mine" now overwrites at once, as cockpit/scratchpad.md already said (the old page's nested save was swallowed by its own in-flight guard).
- 2026-11-25 — 0036: cockpit/index.md#page-rendering implemented for `index.html` and `project.html` (vendored Preact + htm, `assets/ui.js`, `assets/pages/`); no behaviour change in cockpit/index.md or cockpit/project.md. `app.js` gained one line, `window.Cockpit = Cockpit`, so the ES modules can read the classic helper.
- 2026-11-09 — 0032: optional test gate and `defaults.agent_timeout_minutes` implemented (concepts/worker-run.md step 5 and "Attempts and timeouts", concepts/machine-config.md; evidence-layout.md and cockpit/command.md note that `test.log` may be absent). Small additions where the implementation had to choose: the no-test-gate log line; the plan prompt carries the same rules line as the implementation prompt; `test: null` / `test: {}` are malformed with the existing "missing required field(s)" message; an agent timeout below 1 gets its own "invalid value" message.
- 2026-10-29 — 0031: git sync per command and `on_conflict` auto-resolve implemented (watch/mf-watch.md, worker/action.md, concepts/actions.md, concepts/worker-run.md). Small additions where the implementation had to choose: the rebase-pull of a rejected push that fails also ends dispatch; after an unresolved conflict the state remembered is the one after the second pull (the action may have committed); a failed action also raises its own `action <name>: failed`.
- 2026-10-13 — 0029: project actions implemented (concepts/actions.md, worker/action.md, watch/mf-watch.md step 5, cockpit/project.md#actions). Small additions where the implementation had to choose: a script that does not resolve is exit 2; the worker's refusal is one stdout line `refused: <reason>` that mf-watch reads; mf-watch writes no spawn line for an action; requests for unknown actions are deleted and logged; a request whose delete failed is retried as a delete only.
- 2026-10-06 — 0026: spec kit 1.2 installed (design.md carries engineering principles + a Quality baseline; quality pass in CLAUDE.md; /spec-drift shows the last pass). concepts/design.md gains a Quality baseline section: advise only, no TreatWarningsAsErrors/AnalysisLevel today, a Directory.Build.props advised as a separate cmd.
- 2026-10-05 — 0021: mf-cockpit BUG lines resolved. Markdown links vetted (http/https/mailto/relative only); spec cross-links resolve inside the specs page; follow-up refused (409) unless the parent is done/aborted; config conflict note offers Reload/Overwrite; Add project shows warnings and scaffold output, previews with the server's separator, refuses legacy and flat-root configs with 400, verifies every existing project survives an append, and starts the new project's watcher at once. cockpit/chat.md, specs.md, command.md, config.md, index.md and concepts/machine-config.md updated.
- 2026-10-05 — 0020: mf-worker BUG lines resolved. A re-readied exhausted command resets `attempts:` and replaces its rst (re-run note); a retry without a resumable session resends the full phase prompt, feedback worded per phase; strict CLI parsing (usage errors exit 2 on stderr, help in lane terms); run-all table shows the resulting status; a pln question is a top-level bullet with everything under it. concepts/command-lifecycle.md, concepts/worker-run.md, worker/run.md, worker/next.md, worker/run-all.md updated.
- 2026-10-05 — 0019: mf-watch Ctrl+C no longer cancels the in-flight worker (second Ctrl+C aborts hard); instance lock exclusive on Linux/macOS (`FileShare.None` → exclusive flock, verified broken before); watch/mf-watch.md and concepts/watch-supervision.md#lock-file updated. One narrowed BUG line remains (terminal Ctrl+C reaches the worker via the process group).
- 2026-10-05 — mf-watch.md: terminal Ctrl+C reaching the worker is now an accepted limitation, not a BUG (no 0019B).
- 2026-10-05 — install.ps1 re-run now restarts every watcher that was running (per-project cockpit toggles too), not only start-magnaflow.ps1's -Project; concepts/machine-install.md updated.
- 2026-10-05 — kit description (system.md, README, CLAUDE section, conventions rationale) aligned with the worker: bookkeeping on the invoking branch, no PR by the executor. Lane: 0001 (×2), 0005, 0006, 0008, 0015, 0017 set to done — all verified implemented.
- 2026-10-05 — initial brownfield sync on adoption of the spec kit: 7 cockpit pages, 4 worker subcommands, mf-watch, mf-run, _overview, 8 concepts. All DRAFT; 12 files carry BUG: lines.

3 cosmetic diffs, not listed.
