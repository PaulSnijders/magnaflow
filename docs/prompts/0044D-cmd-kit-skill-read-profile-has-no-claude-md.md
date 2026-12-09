---
title: "Kit skill: a read profile gets no CLAUDE.md, so it needs instructions"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/agent-profiles.md
attempts: 1
---

## Context

0044C showed, with the real agent, that a profile with `access: read`
runs under `--restricted` and that the project's `CLAUDE.md` files are
then not loaded. This repo's chat profile therefore has
`instructions: docs/agents/chat.md`, which tells the agent to read
`CLAUDE.md` and `docs/CLAUDE.md` first. The outcome is in
`docs/specs/concepts/agent-profiles.md` ("What a profile becomes").

Other projects never read this repo's specs: they read the kit's
`magnaflow` skill. It does not say this yet, so a project that adds a
`read` profile gets a chat or a gate agent that knows nothing about the
project, without any error.

## Task

- `tools/mf-spec/spec-kit/skills/magnaflow/config.md`, in the
  `agent.profiles` part:
  - one short paragraph: a `read` profile does not load the project's
    `CLAUDE.md`; give it `instructions:` that tell the agent which files
    to read first;
  - add `instructions: docs/agents/chat.md` to the `chat` example when
    it is not there, and show a minimal instructions file (four or five
    lines, modelled on this repo's `docs/agents/chat.md`, without
    MagnaFlow's own name in it);
  - one line that the instructions cost a few reads at the start of
    each conversation or action run.
- `tools/mf-spec/spec-kit/skills/magnaflow/actions.md`: where `profile`
  on a prompt action is described, one sentence pointing at that
  paragraph, since a gate agent has the same gap.
- Update the installed copy under `.claude/skills/magnaflow/` and
  rebuild `tools/mf-spec/spec-kit.zip`, as the root `CLAUDE.md`
  describes, in the same commit.

## Must not change

- No code, and no change to `docs/specs/concepts/agent-profiles.md`
  beyond what is needed if a sentence there turns out to be wrong.
- `.magnaflow/config.yml` and `docs/agents/chat.md` of this repo.

## Verify

- The kit master and the installed copy are identical (`diff`), and the
  zip holds the new text.
- `node scripts/spec_lint.mjs` green.
