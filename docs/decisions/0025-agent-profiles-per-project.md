---
date: 2026-12-09
topic: agent, security, config, chat, actions
status: accepted
---

# 0025 — Agent profiles per project in config.yml; an OS user per project later

## Situation

A project is building a "software factory" on MagnaFlow: a chat inside
its app and agents that judge board items. They read text written by
end users. Until now there was one set of agent flags per project
(`agent.args`, for the builder: full rights) and one per machine for
the chat (`cockpit.chat.args`, plan mode). Nothing was per role, and
nothing tested that a chat cannot read another project on the machine.

## Options

1. **Profiles in `magnaflow.yml`**, next to `cockpit.chat`. Per machine,
   not in the project's git, and prompt actions (run by the worker)
   would not see them.
2. **Named profiles in the project's `.magnaflow/config.yml`**, turned
   into Claude Code flags by MagnaFlow, used by the chat and by prompt
   actions.
3. **A separate OS user per project** on the worker machine: the
   operating system is the boundary, for every agent including the
   builder.

## Measurement

- What an agent may do belongs to the project and must travel with it,
  reviewed in git like the rest of its config. That rules out option 1.
- The plan round of prompts/0044 tested what Claude Code's own flags
  enforce (prompts/0044-rst-agent-profiles.md). A read-only agent is a
  real boundary from flags alone: `--restricted` with a tool list of
  `Read,Grep,Glob` leaves nothing to write or run with and refuses
  every read outside the project root. Plan mode alone, which the chat
  relied on, is not: it read a file above the project.
- The same flags do not hold for the builder, which must write and run
  build scripts, and they limit a named shell command by name only,
  not by its arguments. Only option 3 closes those.
- Option 3 costs an installer change, file ownership per project and a
  way for the watcher to start workers as another user. Option 2 is one
  config section and no change on the machine.

## Choice

Option 2 now, for the agents that read untrusted text: the chat and
prompt actions. The builder stays on `agent.args`. Option 3 is the next
step, as its own cmd, when a project needs the builder's reads or a
named command's arguments closed. Until then the argument gap is
accepted and written down in the concept.
