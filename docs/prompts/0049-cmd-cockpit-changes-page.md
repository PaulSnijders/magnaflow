---
title: "Cockpit: a changes page with the dirty files, their diffs and commit details"
status: done
created: 2026-12-09
specs:
  - docs/specs/cockpit/changes.md
  - docs/specs/cockpit/project.md
  - docs/specs/concepts/design.md
attempts: 1
---

## Context

The Git card on `project.html` says `dirty` but not why. On the worker
machine there is no terminal in that flow, so a dirty tree (which
blocks Pull, Sync, Switch and the worker itself) is a guess: a
leftover of an aborted run, a file a build wrote, a mode or
line-ending change. The card also lists the last 10 commits, but a
hash is only text.

This cmd adds one page, `changes.html`, with two views:

- `changes.html?p=<name>`: the working tree against HEAD, file by
  file, with the Commit all form;
- `changes.html?p=<name>&c=<sha>`: one commit, its message and its
  files.

Commit all also gets a question. Today it commits without a word while
a command runs, which takes the agent's half-finished work along. Pull,
Sync and Switch refuse in that state; Commit all will ask instead,
because committing mid-run is sometimes what the human wants.

The behaviour is specified ahead in `docs/specs/cockpit/changes.md`
(new), `docs/specs/cockpit/project.md#git` (the pill and the hashes
become links, Commit all asks while a command runs) and one sentence on diff appearance in
`docs/specs/concepts/design.md#shared-conventions`. Read those first;
this cmd adds the names and the cases the specs leave to the code.

One page for both views is deliberate: both are "a list of files with
a diff per file", and the commit view is the same components with a
different head.

## Task

### 1. Pure logic, with xUnit tests

Two parsers with no git and no I/O, e.g. in `Infrastructure/` next to
`GitCommitMessageSuggester.cs`:

- **Status parser**: the output of `git status --porcelain=v1 -z
  --untracked-files=all --no-renames` (entries `XY <path>` separated by
  NUL) to `(path, status)`. Status word, first match wins: `??` is
  `untracked`; a `U` in either column, `AA` or `DD` is `conflict`; a
  `D` in either column is `deleted`; an `A` in either column is
  `added`; anything else is `modified`. `-z` means no quoting and no
  escaping: do not unquote.
- **Diff parser**: one file's unified diff to lines `{kind, old, new,
  text, cr}` plus `total` and `truncated`. Kinds: `meta` (every line
  before the first `@@`: `diff --git`, `index`, `old mode`/`new mode`,
  `---`/`+++`, `Binary files … differ`), `hunk`, `context`, `add`,
  `del`, `note` (`\ No newline at end of file`). `old`/`new` are the
  line numbers, null where the side has none.
  - Inside a hunk, classify by the first character and stop the hunk by
    the counts in `@@ -a,b +c,d @@`, not by what the line looks like: a
    removed line `-- x` arrives as `--- x` and must stay a `del`.
    `,b`/`,d` are absent when 1.
  - `cr` is true when the line's text ends in `\r`; strip it from
    `text`.
  - A cap (2000 lines): keep the first 2000, set `truncated`, `total`
    is the real count.
  - Empty input is zero lines, not an error.

### 2. git calls, behind `IGitClient`

`Infrastructure/IGitClient.cs` and `GitClient.cs` get what the page
needs; the shape is yours, these are the commands. Every one of them
local, on `GitTimeout`, never throwing for a git-level failure: the
exit code and output go back to be shown, as `GitCommandResult` does
today. `FakeGitClient` in `tests/.../TestSupport.cs` gets the new
members.

Add to every diff-producing call: `--no-color --no-ext-diff
--no-renames`, and `-c core.quotePath=false`. `--no-ext-diff` matters:
a machine with a configured external diff tool must not launch it.
Every call that takes a path from the request uses the global
`git --literal-pathspecs …` and passes the path after `--`.

Working tree:

- the list: the status command of step 1, plus `git diff HEAD
  --numstat -z --no-renames` for `added`/`deleted` per tracked path
  (`-\t-\t` marks a binary file). Untracked files get no counts in the
  list;
- one tracked file: `git diff HEAD <flags> -- <path>`;
- is this path untracked and not ignored: `git ls-files --others
  --exclude-standard -z -- <path>` prints exactly that path. Only then
  is the file read from disk (see step 3).

Commit:

- resolve: `git rev-parse --verify --quiet <sha>^{commit}` gives the
  full hash, or fails;
- head: hash, parents (`%P`), author, date (`--date=iso-strict`),
  subject and body. Use `--pretty=tformat:` with the existing
  `RecordEnd` trick, not `format:` (see the comment in
  `GetInfoAsync`: `format:` hangs on Windows);
- the list: `git show --format= --name-status -z` and `--numstat -z`
  with `--no-renames --diff-merges=first-parent <hash>`;
- one file: `git show --format= <flags> --diff-merges=first-parent
  <hash> -- <path>`.

`--diff-merges=first-parent` needs git 2.31. If a real-git test shows
the machine's git lacks it, `-m --first-parent` is the older spelling;
the behaviour to keep is the spec's: a merge against its first parent,
a root commit as all added.

### 3. Endpoints, in `Api/GitEndpoints.cs`

None of them goes through the `TtlCache`: the page is not on the SSE
path and must show the tree as it is now.

- `GET /api/projects/{name}/git/changes` →
  `{available, branch, total, files: [{path, status, added, deleted,
  binary}], defaultCommitMessage}`. `files` sorted by path (ordinal),
  capped at 500; `total` is the uncapped count. `defaultCommitMessage`
  from `GitCommitMessageSuggester.SuggestDefault` over all paths.
- `GET /api/projects/{name}/git/changes/diff?path=<path>` → the diff
  parser's result plus an optional `note`. Order:
  1. `path` empty, absolute or leaving the project root → 400 (use the
     existing `PathGuard`);
  2. untracked and not ignored (the `ls-files` check) → read the file:
     over 1 MB, or a NUL byte in the first 8000 bytes, gives zero lines
     and `note` "binary file, N bytes" / "N bytes, too large to show";
     otherwise every line as `add` with new line numbers, through the
     same cap. Not a regular file (a nested repository shows as
     `dir/`) gives a `note` saying so;
  3. otherwise the tracked diff. Zero lines with exit 0 is the "no
     content difference" case; the page words it, the server just
     returns zero lines.
  The `ls-files` gate is a security boundary, not a convenience: without
  it this endpoint reads any file under the project root, `.env`
  included. Never read from disk on any other condition.
- `GET /api/projects/{name}/git/commits/{sha}` → `{hash, parents,
  author, date, subject, body, total, files}`. `sha` not matching
  `^[0-9a-fA-F]{7,64}$`, or not resolving to a commit → 404 with
  `{error: "no such commit"}`.
- `GET /api/projects/{name}/git/commits/{sha}/diff?path=<path>` → the
  diff parser's result. Same `sha` check; `path` empty or absolute →
  400. No disk read on this route, ever.

Unknown project is 404 and a missing project path 400, as the other
git endpoints.

### 4. The page

- `wwwroot/changes.html`: copy the shell of `scratchpad.html` (header,
  nav, one `#app` mount) and load `assets/pages/changes.js`.
- `assets/pages/changes.js`: Preact + htm like the other page modules;
  `startProjectChrome` for the breadcrumb (`<project> / changes`) and
  the summary bar; import `keynav.js`. Types in `assets/types.js`.
- File rows are `<details>`/`<summary>`, so the shared keyboard model
  and the "open blocks survive a re-render" rule work without extra
  code. Fetch a file's diff on its first open; keep it in page state.
  The initial open state (5 files or fewer: all open) is decided once
  per load of the list, not on every render.
- Diff rendering per `design.md`: a table or grid with two number
  gutters and the text in `<pre>`-like cells (`white-space: pre`,
  horizontal scroll inside the file block, never the page). `␍` for
  `cr`. All text through the template, never as HTML.
- Commit all: the form as in `GitCard` (`project.js`): message,
  suggested default, Ctrl+Enter, `POST …/git/commit-all`, the same
  outcome texts. Moving the form into `assets/ui.js` and using it from
  both pages is welcome if it stays small; copying is acceptable.
  The Git card's form stays.
- Recent commits: from the existing `GET …/git` (its 10 commits), in
  both views.
- Styles in `style.css`, using the existing colour variables.
- `project.js`, `GitCard`: the dirty/clean pill becomes a link to
  `changes.html?p=<name>`; each commit's short hash a link to
  `changes.html?p=<name>&c=<full hash>`.

### 5. Commit all asks while a command runs

The server enforces the question, as the project spec requires of
every write ("the server answers 409 when the rule fails"); the dialog
is only how the page answers it.

- `CommitAllRequest` gets `ConfirmRunning` (bool, default false; JSON
  `confirmRunning`). In `POST …/git/commit-all`, after the message
  check: when `ProjectResolver.HasRunningCommand(project)` and
  `ConfirmRunning` is not true → 409 with `{error, running: true}`,
  `error` in the style of the pull's: "a command is currently running —
  committing now includes whatever the agent has changed so far".
  With `confirmRunning: true`, or with no command running, the endpoint
  does what it does today.
- The page does not decide from its own lane data whether to ask. It
  posts without the flag; on a 409 whose body has `running: true` it
  opens the dialog, and **Commit anyway** posts again with
  `confirmRunning: true`. That is one code path for both pages and has
  no race with a run that started a second ago. Any other 409 or error
  is shown inline as today.
- The dialog is the existing `Dialog` from `assets/ui.js`: the
  sentence above as a question, **Commit anyway** and **Cancel**.
  Focus starts on Cancel; Escape and Cancel close it and leave the
  message in the field, the button enabled again. The keyboard rules
  for dialogs in `cockpit/index.md#keyboard` hold as they are.
- Both forms get it: `GitCard` in `project.js` and the new page. This
  is the reason to share the form through `assets/ui.js` after all, if
  the two would otherwise each carry the dialog.

### 6. Docs in the same commit

- `docs/specs/cockpit/changes.md`, `project.md#git`, `design.md`:
  already describe the behaviour. Adjust where you had to choose
  differently. `changes.md` gets no `DRAFT:` line; it was written by
  hand.
- `tools/mf-cockpit/README.md`: the new page in its page list.

## Must not change

- The Git card's behaviour: branch switch, ↻, Pull, Sync, their guards
  and texts. The pill and the hashes gain a link; Commit all gains the
  question of step 5 and is otherwise as it was (with no command
  running: no dialog, the same request, the same outcomes).
- `GET /api/projects/{name}/git` and its cache.
- The page writes nothing but Commit all: no discard, no stage, no
  revert, no stash.
- No new dependency; no diff or highlighting library.

## Verify

- xUnit, status parser: modified, staged add, deletion, untracked,
  conflict codes; a path with a space, with ` -> ` in its name and
  with non-ASCII characters comes through unchanged.
- xUnit, diff parser: two hunks with correct numbers on both sides; a
  hunk header without counts; a removed line that starts with `-- ` and
  an added line that starts with `++ `; `\ No newline at end of file`;
  a mode-only change (meta lines, no hunk); a binary file; a new and a
  deleted file; CR flag; the 2000-line cap with `total`; empty input.
- xUnit, real git (a temp repo, as `GitClientHeadTests`): the list
  shows a modified, a staged-added, a deleted and two untracked files
  in a new folder, each as its own row; a file with a non-ASCII name
  and non-ASCII content round-trips on Windows and Linux (if the
  process runner's output encoding mangles it, fix the encoding for
  these calls); commit view of a normal commit, the root commit (all
  added) and a merge (first parent only).
- xUnit, API: an ignored file (`.env` in `.gitignore`, present on
  disk) asked through `changes/diff` returns no content; `../x` and an
  absolute path are 400; a `sha` of `HEAD`, of `--help` and of 40 hex
  characters that match no commit are 404; unknown project 404.
- xUnit, API, commit-all (a lane with a `running` cmd, `FakeGitClient`):
  without the flag 409 with `running: true` and nothing committed;
  with `confirmRunning: true` it commits; with no running command it
  commits without the flag, as today.
- `WwwrootReferencesTests` green with the new page.
- `node scripts/spec_lint.mjs` green.
- **Human, after the rollout** (self-update on the worker, or
  `install.ps1`): in a test project touch a tracked file and add a
  new one; the project page's `dirty` pill opens the page with both
  files open and their diffs; with more than 5 changed files all rows
  start closed and open one by one; Commit all from the page leaves a
  clean tree and the new commit in the list; a hash on the project
  page opens that commit, and the parent link walks back. While a
  command runs, Commit all on either page first shows the dialog;
  Cancel commits nothing, Commit anyway commits.

## Not in scope

- Discarding or reverting a change from the page. It is destructive
  and a different kind of write than the cockpit has; it needs its own
  decision.
- Refusing Commit all outright while a command runs, as Pull, Sync
  and Switch do. Asking is enough: the commit is the human's own
  decision and nothing is lost by it.
- Rename detection, word-level or syntax highlighting, side-by-side
  view.
- A full log browser. Ten recent commits plus the parent link is
  enough to walk back.
- The stable row's sha as a link.
