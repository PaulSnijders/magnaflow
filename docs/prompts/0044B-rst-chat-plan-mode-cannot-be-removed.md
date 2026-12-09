---
title: "Chat: cockpit.chat.args can no longer remove plan mode"
cmd: 0044B-cmd-chat-plan-mode-cannot-be-removed.md
done: 2026-12-09
summary: "A chat without a profile now always ends its argv with --permission-mode plan, and a --permission-mode in cockpit.chat.args is dropped with one line in the cockpit log at startup. Nothing to do; an existing magnaflow.yml keeps working."
---

# Result

## What changed

**`tools/mf-cockpit/src/MagnaFlow.MfCockpit/Chat/ClaudeChatRunner.cs`**

- The chat **without** a profile now builds
  `-p --output-format stream-json --verbose [--resume <id>] <chat.args
  without --permission-mode> --permission-mode plan`. Plan mode is the
  last flag, so nothing before it can win.
- The chat **with** a `chat` profile builds exactly the argv of 0044
  (`… --verbose --permission-mode plan [--resume <id>] <profile flags>`).
  The existing profile tests pin this and were not touched.
- New public static `WithoutPermissionMode(args)` returns `(Kept,
  Dropped)`. It removes `--permission-mode <x>` (two elements) and
  `--permission-mode=<x>` (one element); `Dropped` holds each removed
  value, `""` when the flag was the last element and had none.
- New public static `DroppedPermissionModeNotice(args)` returns the one
  log line, or null when nothing was dropped.

**`tools/mf-cockpit/src/MagnaFlow.MfCockpit/Program.cs`**

- Right after the `startup:` line the notice is appended to the cockpit
  log when there is one, for example:
  `config notice: cockpit.chat.args: dropped --permission-mode bypassPermissions; the chat always runs in plan mode`.
  The cockpit starts as usual. It is not written to stderr.

**`tools/mf-cockpit/tests/MagnaFlow.MfCockpit.Tests/ClaudeChatRunnerTests.cs`**

- Four new tests: the two-element form is dropped (`--model x` kept,
  `--permission-mode` exactly once, value `plan`); the `=` form is
  dropped too; the helper reports every dropped value and keeps other
  flags as written; the notice text, and null without a dropped flag.
- The two existing no-profile tests asserted the old order
  (`… --permission-mode plan --resume abc --model machine`). Their
  expected argv is now `… --verbose --resume abc --model machine
  --permission-mode plan`. This is the change the cmd asks for, not a
  weakened test.

**Specs**

- `docs/specs/cockpit/chat.md`, *Read-only by construction*: config can
  narrow the agent but never remove plan mode; without a profile the
  flag is last and a `--permission-mode` in `chat.args` is dropped, with
  one line in the cockpit log at startup. The sentence that plan mode is
  an agreement and not a boundary stays.
- `docs/specs/STATUS.md`: one 0044B line under Recent spec updates.

## Verified

- `dotnet test` in `tools/mf-cockpit`: 534 passed, 0 failed.
- `node scripts/spec_lint.mjs`: 0 problems.

## Not verified

- The `Program.cs` call itself has no test: the notice text is tested,
  the two lines that append it at startup are not. I did not start the
  cockpit with a `--permission-mode` in a real `magnaflow.yml`.
- No run against the real `claude` CLI. That the last flag wins comes
  from the 0044 tests, not from a new one here.

## Left alone, on purpose

- `tools/mf-cockpit/README.md` already says plan mode is "never
  overridable by config". That is true again, so it is unchanged.
- `docs/specs/concepts/agent-profiles.md`: its statements (last flag
  wins; plan mode alone is no boundary) still hold.
- The spec kit and `spec-kit.zip`: the `magnaflow` skill documents the
  project `config.yml`, not `cockpit.chat.args` in `magnaflow.yml`.
- No `--restricted` and no tool list for the chat without a profile.

## Self-answered questions

- **Where does "log at startup" happen?** The runner has no log and runs
  per message. `Program.cs` already writes startup and config notices to
  the cockpit log, so the line goes there, once per cockpit start. The
  runner drops the flag on every message without logging again.
- **`--permission-mode` as the last element, without a value?** The flag
  alone is dropped; the log line says `--permission-mode (no value)`.
- **The element after `--permission-mode` starts with `--`?** It is
  dropped as the value, because the CLI would consume it as the value
  too. So `["--permission-mode", "--model", "x"]` keeps only `x`. This
  is a broken config either way; the log line names what was dropped.
- **The flag appears more than once?** Every occurrence is dropped and
  the one log line names all the values.
- **Look-alike flags (`--permission-mode-x`)?** Only the exact flag and
  the `--permission-mode=` prefix match; anything else passes on.
- **Where does `--resume` go without a profile?** Before `chat.args`, as
  before; only `--permission-mode plan` moved to the end.
- **Should the fixed head change for the chat with a profile too?** No.
  The cmd says that chat must not change, so the two branches now build
  their head differently.
- **Should the notice also go to stderr, like the config notice?** No.
  The cmd asks for one line in the cockpit log only.
