---
date: 2026-12-16
topic: spec-kit, skills, update
status: accepted
---

# 0031 — Kit skills are kit-owned; an update overwrites them

## Situation

The spec kit ships five skills: `specs`, `magnaflow`, `architect`,
`brainstorm` and `cc-review`. The update prompt (`0002`) overwrites the
first two, but installs the other three only when missing: "once present
they are the project's". In practice no project adapted them on purpose,
and every improvement to the master stayed in the magnaflow repo. A
review of cc-review use across twelve projects (2026-12-16) found four
versions side by side: two generations of kit copies, the master, and a
separately uploaded `cc-review` plugin for projects without a copy.
Updating meant pasting the install prompt into every project by hand.

## Options

- **A. Keep them project-owned**, and let the update only report that a
  newer master exists. Nothing changes without a human per project.
- **B. Kit-owned, like `specs` and `magnaflow`.** The update overwrites
  every kit skill. A project's own rules move to `docs/specs/PROJECT.md`
  under `## <skill>`, which the skill reads and which wins. A project
  that really needs a different skill declares it there as its own
  variant, and the update leaves that one alone.
- **C. One global plugin** for all projects, outside the kit.

## Measurement

The skills are meant to work the same everywhere and to read project
details from `config.yml`, `CLAUDE.md` and `PROJECT.md`, not from their
own text (cc-review already does). Improvements must reach every project
without handwork. A plugin lives outside git, is versioned apart from the
kit it describes, and cannot see a project's deviations next to the
specs. Overwriting is safe only if local edits are found first: git
history tells which commits on a skill file were not kit updates.

## Choice

B. Every kit skill is kit-owned: the update compares, moves project
edits to `PROJECT.md`, reports them, and overwrites. An explicit
`own variant` line in `PROJECT.md` is the escape hatch (the magnaflow
repo uses it for its tool-specific `architect`, `brainstorm` and
`cc-review`). The update runs unattended as a MagnaFlow action, so one
request per project — or one button for all — keeps every project
current. The `cc-review` plugin is retired.
