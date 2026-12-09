# Technical

What one worker run of one command does, from refusal checks to the
final commit. All four subcommands that execute (`run`, `next`,
`run-all`) go through this one loop (`TaskRunner.RunAsync`). Statuses and
file formats are in [command lifecycle](command-lifecycle.md); the
runtime files in [evidence layout](evidence-layout.md).

## Preconditions

Checked in this order. Nothing is written or committed until all pass.

| Check | Exit |
|---|---|
| command malformed (bad frontmatter, orphaned sibling) | 2 |
| `git --version` fails | 4 |
| `<agent.command> --version` fails or is not found (60 s limit) | 4 |
| working tree dirty (`git status --porcelain` non-empty) | 3 |
| current branch is some command's `branch:` (work-branch guard) | 3 |
| status is not `ready` (separate hint for `running` and `questions`) | 3 |
| a `specs:` file does not exist | 2 |
| `resume:` does not resolve ([session resume](session-resume.md)) | 2 |
| `branch:` is new and no base resolves, or `base:` does not exist | 2 |
| `hooks.after_run` does not resolve to a script ([after-run hook](#after-run-hook)) | 2 |

- **Dirty-tree guard**: the worker refuses rather than mix someone
  else's changes into its commits. A human's qa answer and `ready` flip
  must therefore be committed before the next run. This is also why
  `.magnaflow/*` is gitignored ([evidence layout](evidence-layout.md#why-machine-local)).
- **Work-branch guard**: on a work branch the lane is a frozen mid-run
  snapshot. Orchestrating from there would misread the queue and write
  bookkeeping onto the work branch. The message names the default branch
  to check out. The subcommands check this before scanning too.
- A detached HEAD fails the branch lookup and ends the run with exit 4.

## The run

1. **Claim**: write [`state.yml`](evidence-layout.md#state-yml) (from
   here on it follows the run's phase, and it is deleted when the run
   ends), then write `status: running`, commit only the cmd file
   (`mf-worker: <id> -> running`). No push. The claim is all or
   nothing: when staging or the claim commit fails, the worker unstages
   what it staged and writes the cmd file (and an rst a re-run deleted)
   back to its exact earlier bytes, so the tree is as clean as it was
   and the command is still `ready`. It then exits 4 with git's error
   on stderr. mf-watch reports that as `<id>: error` and dispatches the
   command again on its next poll. If the cleanup itself fails, stderr
   says which files are left changed.
2. **Plan phase**, still on the invoking branch, once per run. The agent
   gets the plan prompt and replies with its plan, which stays in the
   session. It writes a pln only when something needs a human. Open
   questions are copied into the qa file, the status becomes `questions`,
   the run commits and exits 0. Build and tests are skipped, no work
   branch is created, and mf-run is neither stopped nor started. The
   [after-run hook](#after-run-hook) runs after that commit.
3. **mf-run stop**, only when the project has `run.services`. It runs
   right before implementation, so the app keeps running through
   planning and pauses. A failed stop (non-zero, or not found) refuses
   the implementation. The status reverts to `ready`, that is committed,
   the run exits 3, and no execution attempt is consumed.
4. **Branch**: no `branch:` means work on the invoking branch. An
   existing branch is checked out; a new one is created from `base:`, or
   else from the default branch (`origin/HEAD`, then `main`, then
   `master`).
5. **Implement, build, test**, in the same agent session. Each attempt
   runs the agent, then every `build` command in order, then every `test`
   command. The first failing command stops its section. Its output
   (the last 16 000 chars) goes back to the agent as the next prompt.
   A project without `test:` has no test gate: a green build passes
   the attempt (logged as `attempt i/n: no test gate (test: not
   configured)` in place of `attempt i/n: tests`), no `test.log` is
   written, and the rules line of both the plan and the implementation
   prompt tells the agent that it owns the tests (run them and make
   them pass before it finishes) instead of saying the worker will run
   them. Path-scoped commands may be skipped; see [path-scoped
   checks](#path-scoped-checks).
6. **Work commit**: `git add -A` of everything except `.magnaflow/` and
   `docs/prompts/`. In branch mode it is committed as `command <id>:
   <title>`, the work branch is pushed, and the invoking branch is
   checked out again. Branchless, the work stays staged.
7. **Terminal**: write `attempts:` and `done` or `aborted`, write the
   fallback rst if the agent wrote none, run `mf-run start` (when
   configured), then make the terminal commit and push the invoking
   branch.
8. **After-run hook**: only when `hooks.after_run` is configured. The
   project's script runs after the terminal commit and its push; see
   [after-run hook](#after-run-hook).
9. **Promote**: only after `done`, only without `branch:`, and only when
   `run.stable` is configured. The worker runs `mf-run promote` and waits
   for it before it exits.

**Aborted work is committed too.** Whatever the agent left in the tree
after the last failed attempt lands in the work commit (or the folded
commit on trunk) and is pushed. Nothing is discarded, so a human can
inspect it. A branchless abort therefore puts failing code on the
invoking branch.

## Attempts and timeouts

- `max_attempts` (per command, else `defaults.max_attempts`, default 3,
  at least 1) bounds the whole run. `attempts:` in the cmd file counts
  across runs and pauses. A run that starts with `attempts >=
  max_attempts` is a re-run after an abort and resets it to 0 in its
  claim commit ([command lifecycle](command-lifecycle.md#statuses-and-who-moves-them)).
- A plan-phase agent crash or timeout costs one attempt. A successful
  plan does not. Each implementation attempt costs one, whether the
  agent, the build or the tests failed.
- `defaults.agent_timeout_minutes` applies to each agent invocation
  (plan and every implementation attempt). It falls back to
  `defaults.command_timeout_minutes`, so a config without it behaves as
  before. `command_timeout_minutes` (default 30) applies to each
  individual build or test command. A timeout counts as a failure of
  that step. git calls have a fixed 2-minute limit. `mf-run stop` and
  `mf-run start` have none. An action's `prompt` runs under the
  action's own `timeout_minutes`, not either of these. The after-run
  hook has its own limit, `hooks.timeout_minutes` (default 5).
- The whole run is still bounded from outside by mf-watch's
  `worker_timeout_minutes` (machine config, default 120). A project
  that raises the agent timeout raises that one too, or mf-watch kills
  the run and the command is left `running`: an
  [interrupted run](#interrupted-runs).
- **Retry prompt.** A retry that can resume the failed attempt's
  session sends only the failure feedback. When there is no session to
  resume (a crash before any session id was reported), the fresh
  session gets the full prompt of the phase it retries (plan or
  implementation) with the feedback appended. That way it always sees the
  command.
- **Feedback per phase.** `plan`: the agent run failed while planning,
  before any change; plan again. `agent`: the agent run failed before
  finishing the implementation; check the tree and complete it.
  `build` / `tests`: the step failed after your changes; fix it. Each
  wraps the failure output (the last 16 000 chars).

## Path-scoped checks

Only when some `build`/`test` entry has `paths:` ([config
shape](machine-config.md#path-scoped-commands)). Without one the worker
never asks git and logs nothing extra.

- **Start point**: the claim commit (`mf-worker: <id> -> running`), in
  both modes. A run resumed from `questions`, or a re-readied abort,
  makes its own claim commit and so its own start point. Within the run
  every attempt diffs against it, so earlier attempts' changes count.
  In branch mode the diff runs from the claim commit on the invoking
  branch to the work branch's tree: a reused branch's earlier commits
  count, and a stale branch can only add paths, which runs more checks,
  never fewer. A branchless re-run does not see earlier *runs*: their
  work is already in the claim commit.
- **Touched files**: `git diff --name-only --no-renames <start>`
  (commits since, staged and unstaged changes; a rename counts as both
  paths) plus `git ls-files --others --exclude-standard` (untracked, not
  ignored). The cmd's own cmd/pln/qa/rst files and its `.magnaflow/<id>/`
  evidence folder do not count. Computed once per attempt, after the
  agent and before the first build command, so build output never
  changes which tests run.
- **Run or skip**: a command with `paths` runs when a touched file
  matches one of them; otherwise it is skipped, and a skip counts as
  passed. Commands without `paths` always run. A touched
  `.magnaflow/config.yml` runs every command.
- **Logs**: the console says
  `attempt i/n: build 2/3 skipped (no change under topo/)`, and
  `build.log` / `test.log` say `skipped build 2/3: <run> (no change
  under topo/)`. After each attempt header both logs get one summary
  line, `touched paths: 4 (klaas-backend/ 3, (root) 1)` (count per
  top-level folder, root files last), plus `.magnaflow/config.yml
  changed: every command runs` when that applies.
- **All tests skipped**: the attempt passes, like the no-gate case, with
  its own line `attempt i/n: tests: all skipped, no touched paths` (also
  in `test.log`, after the skip lines). The test gate still exists, so
  the prompt's rules line is unchanged.
- **Prompt**: the plan prompt, the implementation prompt and the
  build/tests failure feedback carry a `# Checks after each attempt`
  section. It lists every command as `always runs` or `runs only when
  your changes touch <paths> — currently will run / will be skipped`,
  computed from the touched files at that moment.

## mf-run around the run

Only when `.magnaflow/config.yml` has at least one `run.services`. The
worker knows nothing else about services. It spawns `<run.command>
stop|start --project <root>` (default `mf-run`) and reads only the exit
code ([mf-run](../run/mf-run.md#integration)). Start runs after both
`done` and `aborted`, because the last build is often how an abort is
diagnosed. A failed start is a `## Warning` in the rst, never a retry and
never a status change.

**Promote** ([stable instance](../run/mf-run.md#stable-instance)) runs
after the terminal commit, so it publishes a committed tree that no agent
is editing. The cost is that the next dispatch waits for the publish. It
is skipped after `aborted` and `questions`, and for a `branch:` command,
whose work is not on the invoking branch. The rst is already committed by
then, so a failed promote is never written into it. The worker prints one
line with the exit code to stdout (mf-watch's log), and mf-run's
`state.yml` shows `failed` on the cockpit's Run card. A failed promote
never changes the status or the worker's exit code. `mf-run promote` has
its own publish limit (`run.stable.timeout_minutes`).

## After-run hook {#after-run-hook}

Only when `.magnaflow/config.yml` has `hooks.after_run`
([config](machine-config.md#hooks)). It is a script of the project, like
an action's script: the worker knows nothing about what it does (a
project typically reports the outcome to its own board).

- **When**: after the outcome commit and its push, once per run that
  ended `done`, `aborted` or `questions`. For `done` and `aborted` that
  is after `mf-run start` (which runs before the terminal commit, so its
  warning lands in that commit) and before promote, so a slow publish
  never delays the hook. It does not run for a refused run, a failed
  claim, a stop refusal (the command is `ready` again) or a lost terminal
  commit.
- **How**: `<script> <command id> <status>`, in the project root, on the
  invoking branch, with a limit of `hooks.timeout_minutes`. The path
  resolves against the project root like an action's `script`
  (extensionless per OS). A script that does not resolve is refused in
  the preconditions, before the claim.
- **Log**: its output is appended to `.magnaflow/<id>/hook.log` under a
  header `=== after_run <status> — <timestamp> ===`
  ([evidence layout](evidence-layout.md)).
- **It may commit**, and it sees a committed tree: the rst and the final
  status are in HEAD. It must leave the tree clean. When HEAD moved, the
  worker pushes the invoking branch once more.
- **It never changes the outcome.** A non-zero exit, a timeout, a script
  that cannot be started or a tree left dirty is a `## Warning` in the
  rst, never a retry, never a status change and never another exit
  code. The rst is already committed by then, so the warning lands in a
  follow-up commit `mf-worker: <id> -> after_run hook warning` that
  holds only the rst (nothing the hook left staged), and is pushed.
  After `questions` there is no rst and none is written: the warning is
  one line on stdout (mf-watch's log) plus `hook.log`.
- A tree left dirty makes the next run refuse on the dirty-tree guard.
  The warning names the paths.
- In a project that still tracks `.magnaflow/`, `hook.log` is committed
  too (`mf-worker: <id> -> after_run hook log`, or with the warning); it
  never counts as dirty.
- If recording the result fails (a git error), one stderr line says so.
  Status and exit code stay as they were.

## Branches

Two planes ([design](design.md#iii-git-is-the-database)): bookkeeping
(cmd, pln, qa, rst) commits on the **invoking** branch, and code plus
its spec updates on the work branch. Note that this is the branch
mf-worker was started from, not `base:`. Merging is human. The worker
pushes but never opens a pull request.

**Branchless, one commit per run**: the claim commit is amended at the
end to carry the work, the bookkeeping and the terminal status, as
`command <id>: <title>`. The amend happens only when all of these hold,
and they are checked right before it:

- the run reached the work plane;
- HEAD is still the claim commit, so the agent did not commit on its own;
- the claim commit is on no remote-tracking ref. An unanswerable check
  counts as "on a remote".

Otherwise the run lands as a work commit plus `mf-worker: <id> ->
done|aborted (N attempt(s))`. A pause, a stop refusal or a planning-only
abort is always two commits (claim plus outcome). An [after-run
hook](#after-run-hook) can add its own commits, and a warning commit,
on top.

**Push**: when a remote exists (`origin`, else the first one), the work
branch is pushed after its commit and the invoking branch after each
outcome commit (and once more after an after-run hook that moved HEAD),
with `--set-upstream`. A failed push is a warning. The
commits stay local and the exit code is unchanged. On the invoking
branch, mf-watch's `git_sync` carries them out right after the command:
its push, with a rebase-pull when rejected, sends them, see
[mf-watch](../watch/mf-watch.md#git-sync).

**Lost terminal commit**: if staging cmd, pln or rst, or the commit
itself, fails, the run says on stderr which command it was, that its
status and rst are written but uncommitted, and that the next run will
refuse on a dirty tree. Exit 4. Staging the evidence directory can never
cause this; see [evidence layout](evidence-layout.md#what-the-worker-commits).
A git failure anywhere else mid-run also exits 4 and leaves the command
committed as `running`: an [interrupted run](#interrupted-runs).

## Interrupted runs {#interrupted-runs}

A worker that is killed (a watcher stop or restart, an install, mf-watch's
`worker_timeout_minutes`, a reboot) or that stops on a git failure
leaves its command `running` with nobody working on it. The run itself
cannot repair that. [`mf-worker recover`](../worker/recover.md) does,
from outside: on a clean tree it sets the command back to `ready` at
the cost of one attempt, or ends it `aborted` when the attempts are
used up. mf-watch asks for it at its next poll
([mf-watch](../watch/mf-watch.md#one-poll)); the cockpit's Reset to
ready asks for it on a click. A tree with changes, or a copy left on a
work branch, is refused and waits for a human.

## Agent invocation

`<agent.command> -p --output-format stream-json --verbose [--resume
<session>] <agent.args...>`, run in the project root. The prompt goes in
on stdin, because specs can be large. Every raw line is streamed to
`claude.log`. The session id and final text are picked from the JSON
lines. Anything else about autonomy (permission flags) comes verbatim
from `agent.args`. The worker adds none, because headless Claude cannot
ask and a denied tool ends the run. See [machine and project
config](machine-config.md) for the config file.

Every prompt starts with the same rules. The agent stays in scope and
never touches `.magnaflow/`, the cmd file or the qa file. It never runs
`git commit/branch/checkout/push`, because the worker owns git. The
implementation prompt pins the rst's four frontmatter keys and asks for
a "Self-answered questions" section.

## Conventions loading

Each phase's prompt carries the **target** project's conventions:
`CLAUDE.md` at its root, plus the first existing of
`.specify/memory/constitution.md` and `docs/constitution.md`. Both
sources are included when both exist, joined by a `---` rule. Missing
files are skipped silently. The paths are fixed, not configurable. They
are followed by the full text of every `specs:` file and then the cmd
body.

DRAFT: generated from code, not human-reviewed.

Code: tools/worker-controller/src/MagnaFlow.WorkerController/Execution/TaskRunner.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/TaskRunner.Recover.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/RunState.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Commands/RecoverCommand.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/PromptBuilder.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/ConventionLoader.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Agents/ClaudeCodeRunner.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Config/ProjectConfig.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Infrastructure/GitClient.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Execution/TouchedPaths.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Config/CheckCommand.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Commands/CommandInfrastructure.cs
Why: decisions/0005-worker-v0-2-direction.md, decisions/0018-stable-instance.md, prompts/0011-rst-worker-one-commit-per-run.md, prompts/0015-rst-plan-file-only-on-questions.md, prompts/0037-cmd-worker-path-scoped-checks.md, prompts/0046-cmd-hooks-after-run-and-promote.md, decisions/0028-interrupted-runs-recover-themselves.md
