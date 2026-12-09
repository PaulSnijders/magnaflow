---
title: "A chat profile for the MagnaFlow repo itself"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/agent-profiles.md
attempts: 1
---

## Context

0044 built agent profiles, but this repo has none, so MagnaFlow's own
cockpit chat still runs in plan mode only: it can read outside the
project root and has the machine's MCP servers in its session. This cmd
puts it behind the boundary. You may edit `.magnaflow/config.yml` for
this; that is the whole task.

## Task

- In `.magnaflow/config.yml`, under `agent:`, add:

  ```yaml
    profiles:
      chat:
        access: read
  ```

  No `instructions`, `commands` or `args`.
- Check that a project's `CLAUDE.md` is still loaded under
  `--restricted` (0044 left this open): run the real agent once with
  the chat's flags in this repo and ask it something only the root
  `CLAUDE.md` answers. Write the outcome in
  `docs/specs/concepts/agent-profiles.md` in one sentence. If it is
  **not** loaded, add `instructions:` pointing at a short file that
  tells the chat to read `CLAUDE.md` and `docs/CLAUDE.md` first, and
  say so in the same place, so other projects know to do the same.

## Must not change

- `agent.command` and `agent.args` (the builder).
- No code.

## Verify

- `mf-worker status` (or any worker command that loads the config)
  accepts the file.
- The check above, with the question and the answer in the rst.
- **Human, after the cockpit on this machine is updated**: open the
  chat for this project and ask it to read a file one level above the
  repo; it must be refused.
