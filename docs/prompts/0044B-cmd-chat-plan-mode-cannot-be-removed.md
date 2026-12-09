---
title: "Chat: cockpit.chat.args can no longer remove plan mode"
status: done
created: 2026-12-09
specs:
  - docs/specs/cockpit/chat.md
attempts: 1
---

## Context

0044 found that in the Claude Code CLI the last flag wins. The chat
without a profile builds its argv as `-p --output-format stream-json
--verbose --permission-mode plan`, then `--resume`, then
`cockpit.chat.args`. So a `--permission-mode` in `cockpit.chat.args`
replaces plan mode. The spec always said config "can narrow the agent
but never remove plan mode"; 0044 changed chat.md to say what is true.
This cmd makes the old sentence true again.

A chat **with** a `chat` profile is not affected: 0044 already puts the
fixed flags last there.

## Task

In `tools/mf-cockpit/src/MagnaFlow.MfCockpit/Chat/ClaudeChatRunner.cs`,
for the chat without a profile:

- Put `--permission-mode plan` **after** `cockpit.chat.args`, as the
  last flag of the argv.
- When `cockpit.chat.args` itself holds `--permission-mode` (as its own
  element or as `--permission-mode=<x>`), drop that flag and its value
  from the argv and log one line to the cockpit log at startup naming
  the dropped value. Do not refuse to start: an existing
  `magnaflow.yml` must keep working.

Make this a command uses the same spawn and gets the same argv.

`docs/specs/cockpit/chat.md`, *Read-only by construction*: say again
that config cannot remove plan mode, and how (the flag is last; a
`--permission-mode` in `chat.args` is dropped).

## Must not change

- The chat with a `chat` profile (0044).
- Every other flag in `cockpit.chat.args` is passed on as written.
- Plan mode stays the agent's good behaviour, not a boundary; the
  boundary is a `chat` profile (`docs/specs/concepts/agent-profiles.md`).
  Do not add `--restricted` or a tool list here: a project without a
  profile must keep chatting as before.

## Verify

- `ClaudeChatRunnerTests`: without a profile the argv ends with
  `--permission-mode plan`; with `chat.args:
  ["--permission-mode", "bypassPermissions", "--model", "x"]` the argv
  holds `--model x`, holds `--permission-mode` exactly once, and its
  value is `plan`; the `=` form is dropped too.
- The existing chat tests pass.
- `node scripts/spec_lint.mjs` green.
