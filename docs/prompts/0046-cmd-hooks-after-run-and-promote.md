---
title: "Hooks: a project script after a run and after a promote"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/worker-run.md
  - docs/specs/run/mf-run.md
  - docs/specs/concepts/machine-config.md
attempts: 1
---

## Context

A project (the-thing) keeps its ideas and its work on a Magnaboard
board. A board item becomes a command (frontmatter `board: <number>`,
an unknown key that every tool ignores), and the board has to follow
the lane: when the command ends, the rst summary goes onto the item and
the item moves to Test; when the new build runs on the stable instance,
the item's light for that environment turns green.

Today a project can only do that with a scheduled action that polls the
lane and the stable state and remembers what it already reported. Two
hooks make it direct. MagnaFlow stays unaware of the board: a hook is a
script of the project, like an action's script.

## Task

### 1. `hooks.after_run` (mf-worker)

```yaml
hooks:
  after_run: scripts/hooks/after-run     # resolved like an action script
  timeout_minutes: 5                     # optional, default 5
```

- Run by `mf-worker run` after the terminal commit of a command that
  ended `done` or `aborted`, and after the pause commit of one that
  ended `questions`. Before `mf-run start` and before promote, so a
  slow publish does not delay the report.
- argv: `<command id> <status>` (`done`, `aborted` or `questions`).
  Working directory: the project root. Output goes to the run's
  machine-local log (see `docs/specs/concepts/evidence-layout.md`).
- Resolves like an action's `script` (extensionless per OS). A script
  that does not resolve is a config error at the start of the run
  (exit 2), before the claim, so a typo is found before work is done.
- A hook never changes the outcome. A non-zero exit, a timeout or a
  dirty tree afterwards is a `## Warning` in the rst (as a failed
  `mf-run start` is), never a retry and never a status change.
- The hook may commit. It must leave the tree clean.
- Not run for a refused or failed claim: nothing ran.

### 2. `run.stable.after_promote` (mf-run)

```yaml
run:
  stable:
    after_promote: scripts/hooks/after-promote   # resolved against the project root
```

- Run by `mf-run promote` after step 6 (`state: ready` written), so
  both the worker's promote and the cockpit's Promote button fire it.
  Not run after a failed promote.
- argv: `<sha>` (empty string when git could not answer). Working
  directory: the project root. Output is appended to
  `.magnaflow/run/stable-publish.log`. Limit: `timeout_minutes` of the
  stable instance.
- Its failure does not fail the promote: the build is running. The
  exit code stays 0, `state.yml` keeps `state: ready` and gets
  `message: after_promote failed (exit N)` (or `(timeout)`), which the
  cockpit's stable row already shows.
- A path that does not resolve fails validation (exit 2), like the
  other `run.stable` paths.

### 3. Specs, in the same commit

- `docs/specs/concepts/worker-run.md`: the hook's place in the order,
  and the warning.
- `docs/specs/run/mf-run.md`: config, promote step 7, *Not in scope*
  ("a hook is not a deploy").
- `docs/specs/concepts/machine-config.md`: `hooks` and
  `run.stable.after_promote`, with their readers.
- The kit skill `tools/mf-spec/spec-kit/skills/magnaflow/config.md`,
  the installed copy and `spec-kit.zip`, as the root `CLAUDE.md`
  describes.

## Must not change

- A project without these keys behaves exactly as before.
- Exit codes of `mf-worker run` and `mf-run promote`.
- The order of the terminal commit, `mf-run start` and promote relative
  to each other.

## Verify

- xUnit, worker: the hook runs with the right argv for `done`,
  `aborted` and `questions`; a failing hook, a timeout and a hook that
  leaves the tree dirty each give the warning and leave the status
  alone; a missing script is exit 2 before the claim; no hook, no
  change.
- xUnit, mf-run: `after_promote` runs after a good promote with the
  sha, not after a failed one; its failure keeps exit 0 and writes the
  message; a missing script is exit 2.
- `node scripts/spec_lint.mjs` green.

## Not in scope

- Anything about Magnaboard, or a `board:` key that MagnaFlow reads.
- Hooks before a run, per phase, or for actions.
