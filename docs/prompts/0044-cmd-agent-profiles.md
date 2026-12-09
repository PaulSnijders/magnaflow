---
title: "Agent profiles: what each agent of a project may read and write"
status: questions
created: 2026-12-09
specs:
  - docs/specs/concepts/machine-config.md
  - docs/specs/concepts/actions.md
  - docs/specs/worker/action.md
  - docs/specs/cockpit/chat.md
attempts: 0
---

## Context

A project (the-thing) is growing a "software factory" on top of
MagnaFlow: a chat inside the app (through the cockpit's chat API), and
agents that judge board items (a product manager, a technical screen, a
plan reviewer) as prompt actions. The text these agents read is written
by end users, so it is untrusted, and they must not be able to do what
the builder can.

Today there is one knob per place and none of them is per role:

- The worker and every prompt action use `agent.command` / `agent.args`
  from `.magnaflow/config.yml`. For the-thing that is
  `--permission-mode bypassPermissions`: a prompt action that only has
  to comment on a board item runs with full rights.
- The cockpit chat uses `cockpit.chat.args` from `magnaflow.yml`: per
  machine, the same for every project, and not in the project's git.
- Plan mode is an agreement with the agent, not a boundary. Nothing
  tests that a chat cannot read another project on the same machine.

Wanted: per project, in git, a small set of named **profiles** that say
what an agent may do, used by the chat and by prompt actions, with a
test that proves the boundary.

Decided with the user:

- Profiles live in `.magnaflow/config.yml` (per project, in git), not in
  `magnaflow.yml`.
- The chat reads the whole project (docs and code) and nothing outside
  it. It writes nothing; the cockpit writes files, as today.
- A separate OS user per project on the worker machine is the hard
  boundary for later. **Not in this cmd.** It is the fallback when this
  cmd shows that settings alone are not enough.

## First: find out what can be enforced (plan round)

Before changing code, find out and write down in the plan, with the
exact flags or settings and a quick experiment for each claim (do not
answer from memory; check the installed `claude --help` and the current
Claude Code documentation):

1. How to run `claude -p` so that it **cannot write or edit files and
   cannot run a shell command that changes anything**, in a way the
   prompt cannot talk it out of. Plan mode alone, a restricted tool
   list, deny rules in a settings file passed on the command line, or a
   combination.
2. How to make **reads stop at the project root**: Read, Grep, Glob and
   (if Bash stays allowed at all) shell reads such as `cat ../other`.
   Say honestly which of these is a real refusal and which is only the
   agent's good behaviour.
3. Whether the same read boundary can hold for the **builder** (the
   worker's own run, which must write inside the project and run build
   and test commands).
4. Whether a profile can allow **named commands only** (the factory's
   gate agents need `magnaboard list|get|edit|attach` and nothing else
   from the shell).

Put the outcome in the pln as **one open question** for the user, with
your recommendation: "settings are enough for read-only profiles" or
"not enough, because …", and what that means for the builder. The user
decides; then implement.

## Task

### 1. Config: `agent.profiles` in `.magnaflow/config.yml`

```yaml
agent:
  command: claude
  args: ["--permission-mode", "bypassPermissions"]   # the builder, as today
  profiles:
    chat:
      access: read                 # read | write
      instructions: docs/agents/chat.md   # optional, repo-relative
      commands: []                 # optional: shell commands it may run
      args: []                     # optional: extra argv, appended last
      timeout_minutes: 5           # optional
    gate:
      access: read
      commands: ["magnaboard"]
```

- A profile name matches `[a-z0-9][a-z0-9-]*`.
- `access: read`: no file writes, no shell except `commands`, reads
  inside the project root only. MagnaFlow turns this into the flags or
  settings found in the plan round; the project never writes those
  flags itself. `access: write`: `agent.args` as today plus the
  profile's `args`.
- `instructions`: a file whose text is appended to the agent's system
  prompt. A missing file is a config error.
- `commands`: only what the plan round showed can be enforced. If named
  commands cannot be enforced, leave the key out of this cmd and say so
  in the rst.
- `args` can narrow a profile but never widen `access: read`: the fixed
  flags come first and win, as `--permission-mode plan` does in the
  chat today.
- Validation in the same style and exit codes as the rest of
  `config.yml` (worker: exit 2, naming the profile and the key).
  Readers that do not use profiles ignore the key.

### 2. The chat uses a profile

- When the project has a profile named `chat`, the cockpit chat runs
  with it instead of `cockpit.chat.args`. Without one, nothing changes.
- `--permission-mode plan` stays in the fixed args either way.
- `chat.html` shows nothing new.

### 3. Prompt actions use a profile

- `actions.yml`: optional `profile: <name>` on a `prompt` action. With
  it the action's agent runs under that profile; without it, as today.
  `profile` on a `script` action, or an unknown profile, makes that
  action invalid (per-action validation, as for the other rules).
- The cockpit's action row shows the profile name after the schedule.

### 4. One implementation, as the repo does it

The translation from a profile to argv lives where the repo's rule
puts it: duplicated per tool, not a shared library (see
`docs/specs/concepts/design.md`). Keep the copies identical apart from
the namespace, like `CronExpression.cs`.

### 5. Specs, in the same commit

- `docs/specs/concepts/machine-config.md`: the `agent.profiles` section
  and its row in the readers table.
- A new concept `docs/specs/concepts/agent-profiles.md`: what a profile
  guarantees, what is a real refusal and what is not (from the plan
  round), and that the OS user per project is the next step when more
  is needed.
- `docs/specs/concepts/actions.md`, `docs/specs/worker/action.md`:
  `profile`.
- `docs/specs/cockpit/chat.md`: "Read-only by construction" names the
  `chat` profile.
- A decision record for "profiles per project in config.yml; OS user
  later", following `docs/decisions/README.md`.
- The kit skill (`tools/mf-spec/spec-kit/skills/magnaflow/config.md`)
  and the installed copy, and `spec-kit.zip`, as the root `CLAUDE.md`
  describes.

## Must not change

- A project without `agent.profiles` behaves exactly as before, in
  every tool.
- The worker's own run (`mf-worker run`) keeps using `agent.args`. If
  the plan round finds a cheap read boundary for the builder, describe
  it in the rst as a proposal; do not switch it on here.
- `cockpit.chat` in `magnaflow.yml` keeps working.

## Verify

- xUnit for the config loader (valid, each invalid form, unknown
  profile on an action) and for the argv a profile produces.
- **The boundary test**, automated where the test seam allows and
  otherwise as a scripted check described in the rst with its output:
  with a `read` profile, ask the real agent to (a) write a file in the
  project, (b) read a file one level above the project root, (c) run a
  shell command that is not in `commands`. All three must be refused,
  and the file from (a) must not exist afterwards.
- `node scripts/spec_lint.mjs` green.

## Not in scope

- An OS user per project, containers or any sandbox outside the agent's
  own settings.
- A profile for the builder.
- Auth on the cockpit's API.
