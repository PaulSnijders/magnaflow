---
title: "Cockpit: quote the title in cmd frontmatter, cap the name slug"
status: done
created: 2026-12-07
specs:
  - docs/specs/concepts/command-lifecycle.md
attempts: 1
---

## Context

Review of 0042 found that Build this can queue a command no tool will
ever run. `CmdFileLite.WriteDraft` writes `title: {title}` unquoted. A
title with `: ` in it (agents write `Cockpit chat: make the header
blue` all the time) is invalid YAML, so the lane shows the command as
`malformed` ("invalid YAML frontmatter: While scanning a plain scalar
value, found invalid mapping") while the chat says "Queued as <id>".
Reproduced against a scratch project with a stub agent. The same bug
was already there for New draft and Follow-up, but there a human
typed the title.

Second, `LaneScanner.Slugify` has no length cap, so a long first line
from the agent becomes a very long file name.

The spec is written ahead: docs/specs/concepts/command-lifecycle.md,
"Files and identity" (name from a title) and "cmd frontmatter" (quoted
title).

## Task

1. `Prompts/CmdFileLite.cs`, `WriteDraft`: write the title as a YAML
   double-quoted scalar: escape `\` as `\\` and `"` as `\"`, and replace
   any line break with a space (a title is one line). A small static
   helper (`YamlQuote`) with its own unit test is fine. This covers all
   three callers in `DraftWriter` (draft, ready, follow-up).
2. `Prompts/LaneScanner.cs`, `Slugify`: after the existing replace,
   cap at 60 characters per the spec: cut at the last `-` at or before
   position 60, hard cut when there is none, trim `-`; empty stays
   `untitled`.

## Must not change

- `WriteStatus` and how existing cmd files are read; files already on
  disk are not rewritten.
- The title text itself: the lane and the command page show the same
  title as before (the quotes are YAML, not part of the value).
- Other frontmatter keys keep their current form.

## Verify

- xUnit, cockpit:
  - `DraftWriterTests` (or `CmdFileLite` tests): `CreateDraftAsync`,
    `CreateReadyAsync` and `CreateFollowUpAsync` with the titles
    `Cockpit chat: make it blue`, `# not a comment`, `"quoted" start`,
    `back\slash` each produce a file that `CmdFileLite.Parse` reads as
    not malformed, with the exact title back.
  - `LaneScannerTests`: a 100-character title gives a slug of at most
    60 characters ending on a word; one 80-character word is cut hard;
    `!!!` gives `untitled`; short titles are unchanged.
- Worker side: one test in `tools/worker-controller` that its `CmdFile`
  parser reads a cmd written with a quoted title containing `: ` as
  valid (copy the fixture text; no project reference to the cockpit).
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update / `install.ps1`**: in the chat, Build
  this on a conversation whose title has a colon; the lane shows the
  command as `ready`, not `malformed`, and the watcher runs it.

## Not in scope

- Quoting `branch`, `base`, `group`, `resume`, `specs`: their values
  come from existing frontmatter or ids, not free text.
- Repairing malformed cmd files already on disk: none exist in this
  repo; fix by hand if one shows up elsewhere.
