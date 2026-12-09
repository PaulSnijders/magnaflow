# Technical

`mf-worker action <name>` runs one project action from
`.magnaflow/actions.yml` once and stops. mf-watch spawns it for due
actions and cockpit requests. A human can run it by hand. The mechanism
(file format, schedule, guards, files) is in
[actions](../concepts/actions.md).

## Usage

```text
mf-worker action <name> [--project <path>] [--trigger manual|schedule|conflict]
```

- `<name>` is the key under `actions:`, matched exactly.
- `--project`: as for [run](run.md#usage).
- `--trigger`: recorded in the log header and `last.yml`. Default
  `manual`. mf-watch passes `schedule` for a due action and `conflict`
  for its [`on_conflict`](../watch/mf-watch.md#git-sync) action. Only
  `schedule` evaluates the action's
  [condition](../concepts/actions.md#condition), so
  `--trigger schedule` by hand is how to test one.

## Order

1. Read `actions.yml`. A missing file, invalid YAML, an unknown name or
   an invalid definition of *this* action gives exit 2 with the error.
   Another action's invalid definition does not matter
   ([validation is per action](../concepts/actions.md#the-file)).
2. For a `prompt` action, load `.magnaflow/config.yml` as `run` does, and
   check that the agent is available. With `profile:` the agent gets
   that [profile](../concepts/agent-profiles.md)'s argv in place of
   `agent.args`; a profile that is not in `agent.profiles` gives exit 2,
   naming the action and the profile. So does a
   [`tree: none`](../concepts/actions.md#the-file) prompt action whose
   profile is not `access: read`. A `script` action does not need
   `config.yml`, but its script must resolve; a script that is not found
   gives exit 2, listing the paths tried.
3. Guards: a `running` command in the lane, or a dirty tree, refuses with
   exit 3. The refusal is written to `last.yml` (`refused_at`,
   `refused`) and to stdout as exactly one line, `refused: <reason>`
   (`a command is running (<id>)` or `the working tree is dirty`).
   mf-watch reads that line. Nothing is logged to the action log.
   An action with `tree: none` is not refused by either guard; the
   worker only notes whether the tree was clean, for step 6.
4. Condition, only with `--trigger schedule` and a `condition` in the
   definition: open the log block (header), resolve the condition like a
   script and run it in the project root with argv `condition_args` and
   a fixed 30 s timeout, its output appended to the log only. Exit 0
   goes on to step 5 in the same block. Otherwise close the block with
   the result line, write `skipped_at` and `skipped` to `last.yml`
   (keeping the run fields), and write exactly one stdout line
   `skipped: <reason>`: exit 1 is `skipped: condition` and exit code 0;
   any other exit, a timeout or a condition that does not resolve is
   `skipped: condition error (exit N|timeout|not found)` and exit
   code 1. No `started` line in either case.
5. Run with `timeout_minutes` (for a prompt with a profile: the
   action's own when written, else the profile's): the script in the project root through
   the process seam, or the prompt through `IAgentRunner`, without a
   resume. Stdout first gets `action <name> (<trigger>): started`.
   Output is appended to the action log as it arrives, and a script's
   output is echoed to stdout too. A prompt echoes only its final text.
   A prompt whose profile has `files: committed` does not run in the
   project root: the worker first brings the project's
   [committed view](../concepts/agent-profiles.md#committed-view) to
   `HEAD` and starts the agent there. When the view cannot be prepared
   the agent does not start: the log gets one line, `the committed
   files could not be prepared: <reason>`, and the result is `failed
   (committed files not prepared)`. The guards of step 3, the tree
   check of step 6, the action log and `last.yml` stay with the project
   root.
6. Check the tree. Dirty means failed. For an action with `tree: none`
   the check is made only when the tree was clean in step 3 and no
   command is `running` now; otherwise the result of step 5 stands.
7. Write the result line to the log and the run to `last.yml`, and the
   result to stdout as `action <name>: <result> — <seconds>s`.

## Exit codes

Subset of [design](../concepts/design.md#shared-conventions):

| Code | Meaning |
|---|---|
| 0 | ran, result `ok`; or skipped by its condition (`skipped: condition`) |
| 1 | ran, result `failed` or `timeout`; the committed view could not be prepared (`failed (committed files not prepared)`, no agent ran); or a condition error (`skipped: condition error (…)`) |
| 2 | usage error, `actions.yml` missing or not parsing, unknown name, this action invalid, `config.yml` invalid for a prompt action, unknown `profile`, `tree: none` on a prompt whose profile is not `read` |
| 3 | refused, nothing ran: a command is `running`, or the tree is dirty (never for `tree: none`) |
| 4 | git or agent unavailable |

mf-watch relies on these meanings.

Why: decisions/0019-actions-run-by-watch.md, decisions/0026-tree-none-actions-beside-the-worker.md, decisions/0027-committed-view-for-read-profiles.md
