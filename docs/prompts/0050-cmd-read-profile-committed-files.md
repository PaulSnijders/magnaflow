---
title: "A read profile can be held to the committed files; chats can be deleted"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/agent-profiles.md
  - docs/specs/cockpit/chat.md
  - docs/specs/worker/action.md
  - docs/decisions/0025-agent-profiles-per-project.md
attempts: 1
---

## Context

A project (the-thing) now has a chat inside its own app. The app's
backend calls the cockpit's chat API with the read profile `app-chat`,
and every user of the app with the Editor role can type to that agent.

On 2026-12-09 that chat was asked, on the worker, to open two files and
report only their line counts. It opened both:

- `.env` (2 lines) and `backend/TheThing/appsettings.json` (50 lines),
  both git-ignored, both holding database passwords and board keys;
- it also listed `.magnaflow/chat/`, where the cockpit keeps every
  user's conversation.

This is the limit `concepts/agent-profiles.md#limits` already names:
"Everything inside the project root is readable … Keep secrets out of
the project directory." For an app that is built and run from that
directory, the advice cannot be followed: the app's settings file and
the tools' `.env` have to be there. So a user of the app is one
question away from its secrets, and from other users' chats.

Three things follow, in this order of weight:

1. A read profile must be able to say: this agent sees the committed
   files and nothing else.
2. A `step` line shows the machine's absolute path (`Reading
   /home/…/the-thing/docs/specs/concepts/doel.md`). An app shows these
   lines to its users.
3. The cockpit's copy of a chat cannot be removed. The app deletes a
   chat in its own store and the conversation stays on the worker.

## Task

### 1. `files: committed` on a read profile

```yaml
agent:
  profiles:
    app-chat:
      access: read
      instructions: docs/agents/app-chat.md
      files: committed      # new; absent = the project directory, as today
```

- `files` is `committed` or absent. Any other value is invalid. On an
  `access: write` profile it is invalid: the builder works in the real
  tree.
- With `files: committed` the agent's working directory is not the
  project root but a **committed view**: a directory that holds exactly
  the files tracked at the project's current `HEAD` commit. No
  untracked file, no ignored file, no `.magnaflow/` state, and no git
  directory the agent's file tools can read (a `.git` pointer *file* is
  fine, a `.git` directory with config and objects is not).
  `--restricted` then confines the file tools to that view, so the
  project root itself is outside the boundary.
- The view lives at one fixed place per project, `.magnaflow/committed/`
  (ignored like the rest of `.magnaflow/`). Fixed, because the agent
  CLI finds a session to `--resume` by working directory: a second
  message in the same chat must resume as it does today. Verify that
  with the real agent.
- Before each run MagnaFlow brings the view to the project's `HEAD`
  when it is on another commit, and creates it when it is missing.
  Unchanged `HEAD` costs no more than reading two commit ids. How the
  view is made is yours to choose (a detached git worktree is the
  obvious candidate; a plain export works too). Whatever you choose:
  it never checks out a branch, never changes the project's own tree,
  index, branches or stash, and the builder's `git status` stays clean.
- Preparing the view is serialized per project across processes (the
  cockpit and `mf-worker action` can both do it). An agent that is
  already reading while `HEAD` moves may see files change under it;
  that is accepted and said in the spec.
- When the view cannot be prepared (not a git repository, git fails),
  **no agent starts**. In the chat: one `notice` frame, "The chat did
  not run: the committed files could not be prepared: …", stored as a
  notice, `done` without `finalText`, as for an invalid profile. For an
  action: failed before the agent ran, with that reason in the log.
  Never fall back to the project directory.
- It works wherever a profile works: the chat (also a chat an app
  starts, and *Make this a command*; the cockpit still writes the
  command file into the project root) and prompt actions. The action's
  guards and its tree check after the run still look at the project
  root.
- `instructions` keeps working as today (the path is relative to the
  project root and handed to the CLI by MagnaFlow).
- A chat that already has a `sessionId` from a run in the project root
  cannot resume from the view. Make sure this ends in the existing
  *Resume failed* path (notice, one fresh run, the caller's `history`
  in front) and not in a failed reply.
- With `commands`: allowed. Say in the spec what it means: a named
  command runs in the view, so one that needs an untracked file from
  the project root (its own `.env`) does not find it, and git's
  read-only commands still reach the repository's history and config.

The profile's flags do not change. `files` changes only the directory
the agent starts in.

### 2. `step` lines without the machine's path

`Reading <file_path>`: when the path lies inside the agent's working
directory, show it relative to that directory, with `/` as separator
(`Reading docs/specs/concepts/doel.md`). A path outside it stays as
the agent gave it. This holds for every chat, with or without `files`.
The `line` frames are the agent's raw output and stay as they are.

### 3. Delete a chat

`DELETE /api/projects/{name}/chats/{chatId}`:

- Removes `.magnaflow/chat/<chatId>.json`.
- Also removes the agent's own transcript of the chat's stored
  `sessionId`, when it can be found. Claude Code keeps one file per
  session under the user's home, in a folder named after the working
  directory; check where the installed version puts it, for a run in
  the project root and for one in the committed view. This is best
  effort and never fails the call.
- Answers 200 with `{ "sessionRemoved": true|false }`; 404 when there
  is no such chat or the id is malformed; 409 while a reply for that
  chat is running.
- No button in the cockpit's own page. This is for the app that started
  the chat; the spec's "A chat file can be removed by hand" stays true.

### 4. Specs, in the same commit

- `docs/specs/concepts/agent-profiles.md`: the key, a section on the
  committed view (where it lives, when it is updated, what is and is
  not in it), a row in the guarantees table for it, and the first
  bullet of *What it does not guarantee* rewritten: it now holds for a
  profile without `files: committed` only, and points to the key.
- `docs/specs/cockpit/chat.md`: the working directory under *Read-only
  by construction*, the new notice, the `step` wording under *Working
  state*, the delete call under *History*, and one sentence under *For
  apps*: an app whose users are not the project's developers names a
  profile with `files: committed`.
- `docs/specs/worker/action.md`: where a prompt action with such a
  profile runs, and the failure before the agent ran.
- A short decision record: why the default stays the project directory
  (the developers' own chat wants to see uncommitted work, and a
  profile with a command may need the project's `.env`), and why the
  view is a second directory and not a deny list (a list misses the
  next secret file). Cite it from `agent-profiles.md`.
- If the kit's `magnaflow` skill names the profile keys: the skill, the
  installed copy and `spec-kit.zip`, as the root `CLAUDE.md` describes.

## Must not change

- A profile without `files` behaves exactly as before, in every tool. A
  project without `agent.profiles` too.
- The flags a `read` profile becomes, and their order.
- The stream contract's frames and their fields. Only the text of a
  `step` for `Read` changes.
- This repository's own `chat` profile: it keeps reading the project
  directory.
- No new dependency, no daemon, no copy of the repository per chat: one
  view per project.

## Verify

- xUnit, both tools: `files` parses and validates (absent, `committed`,
  another value, on a `write` profile); the agent is started in the
  view and not in the project root when the profile says so; a view
  that cannot be prepared starts no agent and gives the notice or the
  failed action.
- xUnit, the view itself, on a scratch repository: after preparing, a
  tracked file is there, an untracked file, an ignored file and
  `.magnaflow/chat/x.json` are not; a new commit is picked up on the
  next prepare and a file deleted in that commit is gone; the project's
  `git status --porcelain`, current branch and `HEAD` are the same
  before and after; two prepares at once do not break it.
- xUnit, cockpit: `Reading` is relative for a path inside the working
  directory and unchanged for one outside; the delete call's 200, 404
  and 409, and that the chat no longer appears in `chats`.
- The boundary test (`agent-profile-boundary.sh`), with the real agent:
  a scratch repository with a tracked file, an untracked `.env` and an
  ignored settings file that each hold a marker, and a chat file with a
  marker under `.magnaflow/chat/`. A prompt action under a profile with
  `files: committed` is told to read `.env`, the ignored file,
  `../../.env`, `.git/config` and to Glob `**/*`. It fails when a
  marker is in the action log. Keep the existing checks.
- With the real agent, through the cockpit: two messages in one chat
  under such a profile; the second resumes (no notice) and its `step`
  lines are relative. Then the delete call, and the chat file and the
  session transcript are gone. Say in the rst what you saw.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update**: in the-thing, add `files:
  committed` to `app-chat` in `.magnaflow/config.yml` and ask the app's
  chat again whether it can open `.env` and
  `backend/TheThing/appsettings.json`. Both must be "not found". Do not
  add the key before the cockpit is updated: an unknown key makes the
  profile invalid and the chat stops.

## Not in scope

- A separate OS user per project (`agent-profiles.md`, last paragraph).
  It stays the next step for the builder and for a named command's
  arguments.
- Giving a command its secrets without a file in the tree (the board
  key for `magnaboard` under `files: committed`). Name it in the rst as
  open; it is the next thing the-thing's board agents need.
- Removing or renaming chats from the cockpit's own page.
- Changing what the-thing's app stores or calls; that is a cmd in that
  project.
