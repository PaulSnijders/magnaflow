---
date: 2026-12-09
topic: agent, security, config, chat, actions
status: accepted
---

# 0027 — A read profile can be held to the committed files, in a second directory

Builds on 0025-agent-profiles-per-project.md, which stays accepted.

## Situation

A project put a chat inside its own app, under a `read` profile. On
2026-12-09 a user of that app had the agent open `.env` and the app's
ignored settings file, both with passwords and keys, and list
`.magnaflow/chat/` with every other user's conversation. 0025 named
this limit ("everything inside the project root is readable; keep
secrets out of the project directory"). For an app that is built and
run from that directory the advice cannot be followed.

## Options

1. **A deny list**: flags or settings that refuse `.env`, `.magnaflow/`
   and named patterns inside the project root.
2. **A second directory with the committed files only**, and the agent
   started there (`files: committed` on the profile). The existing
   `--restricted` then keeps it out of the project root.
3. **Committed files for every read profile**, without a key.
4. **A separate OS user per project** (0025's option 3).

## Measurement

- A deny list names what is known today. The next secret file (a new
  tool's key file, a database dump, a log) is readable until someone
  adds it. A directory that holds only what is committed needs no list:
  what git ignores or does not track is simply not there.
- Tested with the real agent (Claude Code 2.1.340) in the plan round of
  prompts/0050: in a detached git worktree under `.magnaflow/committed/`
  the read flags found the tracked files, an untracked `.env` did not
  exist, and reads of the project root, of another chat and of
  `.git/config` were refused as outside the working directory.
- A worktree and not an export: an export inside the project inherits
  the project's `.gitignore`, which ignores `.magnaflow/*`, so the
  agent's search would skip the whole view. A worktree has its own
  `.git` pointer file and shares the object store, so nothing is copied
  but the files.
- The same test showed that the agent CLI resumes a session of the
  project root from the worktree. Such a session holds what it read in
  the root, so the chat itself must refuse that resume.
- The developers' own cockpit chat is asked about work in progress: an
  uncommitted spec, a file the builder just wrote. And a profile with a
  named command may need the project's `.env` for that command. Both
  break when every read profile is moved to the committed files.
- Option 4 also closes the builder's reads and a command's arguments,
  and costs an installer change and file ownership per project. It does
  not by itself hide a project's own `.env` from that project's agents.

## Choice

Option 2. The default stays the project directory, so nothing changes
for a profile without the key; a profile for people outside the team
sets `files: committed`. One view per project at a fixed place, kept at
`HEAD` before each run; when it cannot be prepared no agent starts.
Still open: giving a named command its secrets without a file in the
tree, and option 4.
