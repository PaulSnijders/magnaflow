---
title: "Hooks: a project script after a run and after a promote"
cmd: 0046-cmd-hooks-after-run-and-promote.md
done: 2026-12-09
summary: "Both hooks work: hooks.after_run (mf-worker) and run.stable.after_promote (mf-run), with specs and kit skill updated. One deviation to confirm: after_run runs after mf-run start, not before it, because the existing order had to stay."
---

# Report

## What changed

### `hooks.after_run` (mf-worker)

- `ProjectConfig` reads a top-level `hooks:` with `after_run` and
  `timeout_minutes` (default 5; below 1 is malformed, "invalid value").
- `TaskRunner` resolves the script with `ScriptResolver` as the last
  precondition. A miss is exit 2 before the claim, with the tried paths.
- The hook runs `<script> <id> <status>` in the project root:
  - after the `questions` commit and its push;
  - after the terminal commit and its push, before promote.
- Output is appended to `.magnaflow/<id>/hook.log` under
  `=== after_run <status> — <timestamp> ===`.
- A non-zero exit, a timeout, a script that cannot be started or a tree
  left dirty appends `## Warning` to the rst. Because the rst is already
  committed, that lands in a follow-up commit
  `mf-worker: <id> -> after_run hook warning`, limited to the rst path.
- The invoking branch is pushed again only when HEAD moved (the hook
  committed, or the warning commit was made).
- Status and exit code are never touched. A git failure while recording
  the hook's result is one stderr line.
- Not run for a refused run, a failed claim, a stop refusal or a lost
  terminal commit.
- `IGitClient` got two methods: `CommitPathsAsync` (`git commit -- paths`)
  and `GetDirtyPathsAsync` (the paths of `git status --porcelain`).

### `run.stable.after_promote` (mf-run)

- `StableConfig.AfterPromote`; `RunConfig.Load` resolves it against the
  project root and reports a miss as a validation problem (exit 2).
- `StableInstance.PromoteAsync` runs it after `state: ready` is written,
  with argv `[sha or ""]`, cwd the project root and the stable
  `timeout_minutes`. The promote lock is still held.
- Output is appended to `stable-publish.log`. `IProcessSpawner.RunAsync`
  got an optional `appendLog` for that; the publish still truncates.
- A failure rewrites the state as `ready`, same sha and dirty flag, with
  `message: after_promote failed (exit N)`, `(timeout)` or
  `(could not start: …)`. The exit code stays 0.

### Cockpit (two small changes outside the command's list)

- `hooks` is added to `KnownTopLevelKeys`, so the config editor does not
  warn about a key MagnaFlow now defines.
- The stable row showed `message` only for `state: failed`. The command
  says the row "already shows" the hook's message, which was not true.
  `project.js` now also shows it for `ready`.

### Specs and kit

- `worker-run.md`: precondition row, step 8 (promote is now step 9), a
  new section "After-run hook", notes under timeouts, branches and push.
- `mf-run.md`: config, promote step 7, *Not in scope*.
- `machine-config.md`: the yaml example, rows for `run.stable` and
  `hooks`, a new section "Hooks".
- `evidence-layout.md`: `hook.log`.
- `cockpit/config.md` and `cockpit/project.md`: the two cockpit changes.
- Kit skill `config.md` (new section "Hooks") and one row in `SKILL.md`,
  copied to `.claude/skills/magnaflow/`, and `spec-kit.zip` rebuilt.
  Rebuilding the zip ran `git add tools/mf-spec/spec-kit`, so those
  files are staged.

## Verification

- `dotnet test` on all four solutions: worker 361, mf-watch 181,
  mf-run 105, cockpit 564, all passing.
- `node scripts/spec_lint.mjs`: 0 problems.
- Real `mf-run promote` in a scratch repo with a hook that exits 4:
  exit 0, `state: ready`, `message: after_promote failed (exit 4)`, the
  hook's output appended after the publish output, the sha passed. A
  typo in the path made `mf-run status` exit 2.
- Not exercised end to end: a real `mf-worker run` with a hook (covered
  by the xUnit tests with fakes, plus a real-git test of the two new
  git methods), and the cockpit row in a browser.

New tests: `AfterRunHookTests.cs` (14), three in `ProjectConfigTests`,
one in `GitClientTests`, six in `StableInstanceTests`, two in
`RunConfigTests`, one in the cockpit's `ProjectConfigReaderTests`.

## Things the next session should know

- A project that adds `after_promote` with a wrong path blocks its own
  worker runs when it has `run.services`: `mf-run stop` exits 2, the
  worker refuses and the command goes back to `ready` on every poll.
  That is the literal reading of "fails validation"; the kit skill
  warns about it.
- A hook that dirties the tree makes the next run refuse. The warning
  names up to five paths.
- Older workers ignore `hooks:` silently (unknown key). Older mf-run
  ignores `after_promote` the same way. No rollout order is needed.
- The worker waits for the hook before promote, and for promote
  (including `after_promote`) before it exits, so the next dispatch
  waits for both.

## Self-answered questions

- **"Before `mf-run start`" against "must not change the order".**
  Today `mf-run start` runs before the terminal commit, so that a failed
  start lands in the rst inside that commit. A hook after the terminal
  commit cannot also be before start without moving start. I kept the
  order: start, terminal commit and push, hook, promote. The stated
  reason (a slow publish must not delay the report) is met, because the
  publish is the promote. This is the one deviation from the command's
  text.
- **Warning in an rst that is already committed.** One follow-up commit
  holding only the rst, then a push. The hook must run after the
  terminal commit, since it may commit itself and running earlier would
  break the one-commit fold.
- **Warning after `questions`.** There is no rst at a pause, and
  writing one would change the lifecycle. The warning is one stdout
  line plus `hook.log`.
- **Which log.** A new `.magnaflow/<id>/hook.log`, so the cockpit's
  three log tails and its duration calculation are untouched. In a
  project that still tracks `.magnaflow/` it is committed
  (`… -> after_run hook log`) and never counts as dirty.
- **Where a missing `after_run` script is checked.** In the run's
  preconditions, not in `ProjectConfig.Load`, so `mf-worker status` and
  actions keep working with a broken path.
- **Where a missing `after_promote` is checked.** In `RunConfig.Load`,
  so every verb exits 2. The command said "like the other `run.stable`
  paths", but a missing `publish` is a failed promote (exit 1), not a
  validation error; I followed the explicit "exit 2".
- **Lock during `after_promote`.** Held, so a second promote gets exit 3
  until the hook ends.
- **A hook that cannot be started** (for example no executable bit).
  Treated as a failure: warning or message, never an exception.
- **Stop refusal and planning-only abort.** A stop refusal ends `ready`,
  so no hook. A planning-only abort ends `aborted`, so the hook runs.
- **Cockpit.** Not named in the command; I made the two small changes
  above because the command's own claim about the stable row and the
  "unknown key" warning would otherwise be wrong.
