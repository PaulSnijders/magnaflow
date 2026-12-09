---
title: "A read profile can be held to the committed files; chats can be deleted"
cmd: 0050-cmd-read-profile-committed-files.md
done: 2026-12-09
summary: "A read profile with files: committed now starts its agent in .magnaflow/committed/ (tracked files at HEAD only), Reading steps show project-relative paths, and DELETE /api/projects/{name}/chats/{chatId} removes a chat and its transcript. To do by hand after the self-update: add files: committed to app-chat in the-thing and ask its chat for .env and appsettings.json again."
---

# Result

Built as planned. All four solutions pass `dotnet test` (worker 385,
watch 220, run 105, cockpit 671), `node scripts/spec_lint.mjs` reports
0 problems, and the boundary script passes all 17 checks with the real
agent (Claude Code 2.1.340).

## What was built

- **`files: committed`** (`AgentProfiles.cs`, both copies identical):
  parsed into `AgentProfile.CommittedFiles`. Any value other than
  `committed` is invalid, and so is the key on a `write` profile.
  `Argv` is untouched.
- **The view** (`Agents/CommittedView.cs`, new, duplicated in both tools
  and identical apart from the namespaces): a detached git worktree at
  `.magnaflow/committed/`.
  - `PrepareAsync` takes the lock `.magnaflow/committed.lock`, reads the
    project's `HEAD` and the view's, and returns when they are equal
    (two `git rev-parse` calls, asserted in a test).
  - Otherwise it runs `checkout --detach --force <sha>` plus
    `clean -ffdxq` inside the view, or for a missing or broken view
    `worktree prune` and `worktree add --detach --force`.
  - The project's hooks are off for these calls.
- **Worker** (`ActionRunner`): a prompt action whose profile has the key
  prepares the view at step 5 and passes it to the agent as working
  directory. On failure the log gets `the committed files could not be
  prepared: <reason>`, the result is `failed (committed files not
  prepared)`, exit 1, and no agent runs.
- **Cockpit chat** (`ClaudeChatRunner`): the same prepare, then the
  agent starts in the view. On failure it returns the existing
  `ConfigError` with "The chat did not run: the committed files could
  not be prepared: …", so the notice, the stored notice, `done` without
  `finalText` and the `commandError` all come from the path 0044 built.
- **`step` lines** (`ChatFrames`): takes the agent's working directory;
  `Reading` is relative with `/` for a path inside it.
- **Delete** (`ChatEndpoints`, new `ChatActivity` and
  `ChatTranscripts`): 200 `{sessionRemoved}`, 404, 409 while a reply or
  a Make this a command runs for that chat, 403 when the chat is
  disabled.
- **Specs and docs**: `concepts/agent-profiles.md`, `cockpit/chat.md`,
  `worker/action.md`, `concepts/machine-config.md`, decision 0027,
  `STATUS.md`, the kit skill `magnaflow/config.md` with its installed
  copy, and `spec-kit.zip` rebuilt.

## What the real agent showed

Plan round, scratch repository, the chat's read flags:

- In the worktree view Read, Grep and Glob found the tracked file.
  `.env` was "File does not exist". `../../.env`, `../chat/x.json` and
  `../../.git/config` were refused with "--restricted confines the file
  tools to the working directory". `.git` in the view is the pointer
  file.
- **A session started in the project root resumes from the view.** The
  cmd assumed it cannot. Claude Code finds sessions across the worktrees
  of one repository, and the resumed session kept appending to the
  transcript in the project root's folder. See the first self-answered
  question.
- Transcripts are at `~/.claude/projects/<cwd, every non-alphanumeric as
  ->/<sessionId>.jsonl`. For the view the folder ends in
  `--magnaflow-committed`.

Through a scratch cockpit (port 5977, profile `app-chat` with
`files: committed`, model haiku):

- Message 1 asked for `docs/page.md` and `.env`. The steps were
  `Reading docs/page.md` and `Reading .env`; the tracked file was read
  and `.env` was "File does not exist". The marker in `.env` was in no
  frame.
- Message 2 in the same chat came back under the same `sessionId` with
  no notice, and its step was `Reading docs/page.md`. The chat file had
  `sessionFiles: committed`.
- After a new commit in the project, message 3 saw the new file (the
  view had followed `HEAD`).
- `DELETE` answered `{"sessionRemoved":true}` 200. The chat file and the
  transcript under `…--magnaflow-committed/` were gone, a second
  `DELETE` was 404 and `chats` was `[]`.
- The project's `git status --porcelain` was empty and it had one
  branch throughout; `git worktree list` showed the view as detached.

## Decisions taken while implementing

- **Hooks off** for the view's git calls (`-c core.hooksPath=/dev/null`),
  so a project's `post-checkout` hook does not run in the view.
- **`git clean -ffdxq` after every move**, so the view is exactly the
  tracked files even if something was left in it.
- **A broken view** (its `.git` pointer gone) is detected by asking git
  for the prefix: inside a broken view git answers for the project
  around it with prefix `.magnaflow/committed/`. Without this check the
  two commit ids would compare equal and the stale directory would be
  used.
- **The lock** is an exclusive open of the lock file, retried for up to
  60 s. An agent run does not hold it; only the prepare does.
- **The chat's prepare is not cancelled** when the browser disconnects.
  It is short, and a half-made view would only cost the next run a
  rebuild.
- **`ChatRunResult` and `IChatRunner` are unchanged.** The endpoint asks
  `ChatTurn.CommittedFiles` for the profile itself, so stub runners in
  the existing tests keep working.
- **The view tests run in the worker's test project only**
  (`CommittedViewTests`, real git). The cockpit's copy of the file is
  byte-identical apart from the namespaces; its tests cover the runner,
  the endpoint and the failure path.
- **The boundary script's second action is `tree: none`.** An untracked
  `.env` makes the tree dirty, and the guard would refuse any other
  action. The script's `.gitignore` is now `.magnaflow/*` with the two
  config files excepted, because the view must be ignored.

## Skipped, open or uncertain

- **Human check still to do** (from the cmd): after the self-update, add
  `files: committed` to `app-chat` in the-thing and ask the app's chat
  for `.env` and `backend/TheThing/appsettings.json`. Not before the
  cockpit and worker are updated: an older one reads the key as unknown
  and the profile is invalid.
- **the-thing's `.gitignore` must ignore `.magnaflow/committed`** (the
  scaffolder's `.magnaflow/*` does). If it does not, the chat answers
  "…could not be prepared: .magnaflow/committed is not ignored by git".
- **Existing chats in the-thing** started in the project root. Their
  next message gets the "could not be resumed" notice and a fresh
  session with the app's `history`. Their old transcripts, which hold
  what was read on 2026-12-09, stay under `~/.claude/projects/` until
  the app calls delete for those chats or someone removes them by hand.
- **Open, named by the cmd**: a named command's secrets under
  `files: committed`. `magnaboard` runs in the view and does not find
  the project's `.env`, so its board key has to come from somewhere
  else. This is the next thing the-thing's board agents need.
- **The agent's own reply can still name the machine's path.** In the
  cockpit run the "File does not exist" error it quoted contained the
  view's absolute path. Only the `step` text is rewritten, as the cmd
  asked; the spec says so.
- **Submodules and Git LFS content** are not filled in the view. Stated
  in the spec, not built.
- **Windows** was not run. `CommittedView` clears read-only attributes
  before deleting a broken view there, and `Reading` compares paths
  case-insensitively with both separators; only the latter has a test.
- **`git add tools/mf-spec/spec-kit` was run** for the zip, as the root
  `CLAUDE.md` prescribes, so the kit's `config.md` is already staged.
  Nothing was committed.
- A symlinked project path is not resolved for the `Reading` comparison:
  if the agent reports the real path and the registry holds the link,
  the step stays absolute.

## Self-answered questions

- **Can a project-root session resume from the view?** The cmd says it
  cannot; with a worktree it can. The cmd requires the Resume failed
  path, so the cockpit decides it: the chat file has a new field
  `sessionFiles` (`committed` or null), and a chat under a
  `files: committed` profile whose session lacks the mark is not
  resumed. It gets the existing notice and one fresh run with the
  caller's `history`. This is a field in the chat file only; no stream
  frame changed.
- **What does Make this a command do on such a chat?** It starts no
  agent and answers the existing `commandError` "the agent session
  could not be resumed", as a failed resume does there.
- **Worktree or export?** Worktree. Its own `.git` pointer file keeps
  the agent's search from inheriting the project's `.gitignore`, which
  ignores `.magnaflow/*`, and it copies no objects.
- **What if `.magnaflow/committed` is not ignored?** The prepare fails
  with that reason and no agent starts; otherwise the builder's
  `git status` would be dirty.
- **No commit yet, not a repository, or the project root is a
  subdirectory of a repository?** The prepare fails; no agent starts.
- **Where does the action fail, and with which result?** At step 5,
  after the guards and the condition, with `failed (committed files not
  prepared)` and exit 1. It is not a usage error: the config is valid.
- **Where is the transcript looked for?** In every folder under
  `<CLAUDE_CONFIG_DIR or ~/.claude>/projects/`, by file name, because a
  session can be in the root's folder or the view's. Only when the
  stored `sessionId` is a plain UUID, so the value never forms another
  path. A folder of the same name next to the file is removed too.
- **When is `sessionRemoved` true?** Only when a transcript file was
  actually deleted.
- **Does delete answer 403 when the chat is disabled?** Yes, like every
  other chat endpoint.
- **Does a Make this a command in flight also give 409 on delete?** Yes;
  its save would write the chat file back.
- **Is `instructions` read from the view or the root?** From the root,
  uncommitted edits included, as the cmd says.
- **Is the delete 409 valid across cockpit restarts or a second
  cockpit?** No. The running set is in memory, in this process; the spec
  says "in this cockpit".
