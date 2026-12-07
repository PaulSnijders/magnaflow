---
title: "Cockpit chat: prefill, Build this, working state and chat history"
status: done
created: 2026-12-07
specs:
  - docs/specs/cockpit/chat.md
  - docs/specs/concepts/command-lifecycle.md
attempts: 1
---

## Context

An app built with MagnaFlow (first: the-thing) gets an "I want…" button
that opens the cockpit chat for its own project. A user asks for a
change there and the app builds it. The chat today can only make a
draft (Make this a command), shows little while a reply takes minutes,
and forgets everything: the chatId → agent session map is in memory
(`Chat/ChatSessionStore.cs`) and the conversation exists only in the
DOM.

Checked before writing this cmd: no path exists yet from a chat answer
to a `ready` command in one step. A prompt action may write a `ready`
cmd (concepts/actions.md) and `/architect` flips a draft on approval,
but neither runs from the chat. So Build this is new work.

The specs are written ahead and are the work order:
`docs/specs/cockpit/chat.md` (Layout, Address, Stream contract, Working
state, History, Build this) and `docs/specs/concepts/command-lifecycle.md`
(the new `create ready` row and commit message). Why the chat may queue
`ready` directly: `docs/decisions/0023-chat-queues-ready-commands.md`.
Read chat.md in full first; this cmd only adds the names and choices
the spec leaves to the implementation.

## Task

### 1. Chat store (server)

- Replace `Chat/ChatSessionStore.cs` with a file-backed `Chat/ChatStore.cs`
  (singleton, same DI slot in `Program.cs`). One JSON file per chat:
  `<projectRoot>/.magnaflow/chat/<chatId>.json`, the fields in
  chat.md#history. System.Text.Json, camelCase. No new dependency.
- Methods, roughly: `Load(projectRoot, chatId)`, `List(projectRoot)`
  (newest `updated` first, unparseable files skipped and logged to the
  cockpit log), `Save(projectRoot, chat)` with an atomic write (write
  `<chatId>.json.tmp`, then `File.Move(..., overwrite: true)`). Time via
  `IClock`.
- chatId rule: `^[a-z0-9]{1,64}$`. Anything else is a 400 on POST and a
  404 on GET; it must never reach a path. Use `PathGuard` if it fits,
  the regex is the real guard.
- Title: the first user message as typed (without the `Context:` line:
  the client sends the typed text separately, see 2 and 4), cut to 60
  characters on a word boundary plus `…`.

### 2. Endpoints

- `POST /api/projects/{name}/chat` (`Api/ChatEndpoints.cs`): request
  becomes `{message, chatId?, title?}`, where `title` is the user's own
  typed text when it differs from `message` (prefill context); the
  server uses `title ?? message` for a new chat's title. Session id now
  comes from the stored chat. After the run: append the user message and
  the agent message (`markdown` = finalText or null, `timedOut`,
  `durationMs`), set `sessionId` when one was reported, save. `done`
  gets `durationMs` (server stopwatch over the whole request, including
  a retry).
- **Resume failed**: when a stored `sessionId` was passed and the result
  has no `FinalText`, is not `TimedOut` and the request was not
  cancelled: send the `notice` frame, store a `{role: "notice"}`
  message, clear `sessionId`, run the same message once more without
  resume. Keep this logic in a small testable method, not inline in the
  lambda.
- `GET /api/projects/{name}/chats` and `GET /api/projects/{name}/chats/{chatId}`
  as in chat.md#history. 403 when chat is disabled, 404 for an unknown
  project, like the POST.
- `POST /api/projects/{name}/chat/build` with `{chatId}`: 400 on a
  malformed id, 409 when the chat has no stored `sessionId`. Otherwise
  the same SSE frames. Resume the session with the fixed build prompt
  (a constant in the cockpit, chat.md#build-this step 2). Parse
  finalText into title/body (a pure static method, unit-tested). Then
  the write (4), then `MfWatchWakeFile.Write`. `done` carries
  `commandId` or `buildError`. Store the exchange: user message
  `Build this`, agent reply, and append the id to `commands`. A build
  whose resume fails does **not** retry fresh (a fresh session knows
  nothing to build): `buildError` "the agent session could not be
  resumed".

### 3. The write

- `Prompts/DraftWriter.cs`: add `CreateReadyAsync(projectRoot, title,
  body)`: the same numbering and slug as `CreateDraftAsync`, written with
  `status: ready`, one commit `cockpit: create ready <id>`. Extend
  `CmdFileLite.WriteDraft` with a status parameter (default draft) rather
  than a second writer. Do not do create + `FlipToReadyAsync`: that is
  two commits and a moment where a draft exists.
- A git failure becomes `buildError` with the git message, as New draft
  surfaces it today. The file is left on disk only if the commit failed
  after writing; say so in the error ("written but not committed").
- Update the class comment (the cockpit's writes) and the "Invariant"
  wording there: four writes now.

### 4. Page (`wwwroot/chat.html`, `assets/pages/chat.js`, `assets/style.css`, `assets/types.js`)

- Address handling per chat.md#address: read `chat`, `msg`, `ctx`; cap
  `msg`/`ctx` at 2000 chars; `history.replaceState` to drop `msg`/`ctx`
  (and to add `chat=` after the first `start` frame of a new chat).
  Drop the `sessionStorage` chatId entirely.
- Prefill: `msg` into the textarea (it is uncontrolled: set it via the
  ref after the first render). `ctx` as a muted line above the input,
  rendered as text (htm text nodes, never `dangerouslySetInnerHTML`,
  never `Markdown`). On the first send: message = `Context: <ctx>\n\n<typed>`,
  `title` = typed; then clear ctx.
- Left menu with New chat on top, chat list (title + relative time),
  current highlighted; reload the list after each reply. Below the
  existing mobile breakpoint the menu is hidden behind a "Chats" button.
  Menu items and New chat join the keyboard model (`data-nav-row` rows,
  see docs/specs/cockpit/index.md#keyboard).
- Opening an old chat: `GET .../chats/{id}`, render user messages as
  text, agent messages through `Markdown`, notices muted, times under
  replies; enable both command buttons when the last agent message has
  markdown. "Queued as <id>" lines come from the `commands` list
  (shown after the reply that created them is enough; exact placement
  is free).
- Working state: an animated indicator (CSS only) and a 1 s interval for
  the elapsed time, cleared on `done` and on error. The tool line from
  `tool_use` blocks per chat.md#working-state.
- Build this button next to Make this a command; disabled while sending.
  Make this a command keeps its exact behaviour.

## Must not change

- The fixed chat args and plan mode; `chat.args` still only appends.
- Make this a command (prompt for title, draft with the last reply,
  navigate to the command page).
- The Ready button and `FlipToReadyAsync` (still exactly draft → ready).
- The chat agent never writes a file; the cockpit writes the cmd.
- No chat file is ever committed; nothing under `.magnaflow/<id>/`
  (run evidence) is touched.
- Link vetting and md.js.

## Failure modes to check

- A target repo whose `.gitignore` does not cover `.magnaflow/chat/`:
  the chat files would dirty the tree and the worker refuses a dirty
  tree. Check that `ProjectScaffolder`'s gitignore line covers it (it
  writes `.magnaflow/*`); do not add any gitignore handling beyond that.
  Older repos are the human's check below.
- Windows: `File.Move(tmp, target, overwrite: true)` while another tab
  reads the file. A failed save is logged and the reply is still
  delivered (the `done` frame goes out before or regardless of the save).
- The browser disconnects mid-reply: the process is killed as today;
  save what there is (user message, agent `markdown: null`) unless the
  request was cancelled before the agent started.
- An agent reply for Build this that starts with prose ("Here is the
  command:"): the parser takes it as the title. Accept that; the fixed
  prompt asks for no preamble. Do not add a heuristic.

## Verify

- xUnit, cockpit:
  - `ChatStoreTests`: save/load round trip; list order by `updated`;
    a broken JSON file skipped; title cut at 60 on a word boundary;
    malformed chatId refused.
  - Build parser tests: `# Title\n\nbody`, `Title: "X"`, `**X**`,
    leading blank lines, empty body → error, no text → error.
  - `DraftWriterTests`: `CreateReadyAsync` writes `status: ready`, one
    commit with `cockpit: create ready <id>`, next free number.
  - `ChatE2ETests` (existing stub agent): a second message after a
    new `ChatStore` instance (restart) still resumes the session; a stub
    that fails on `--resume` triggers the notice frame and one fresh run;
    `GET chats` / `GET chats/{id}` shapes, 404 and 400; build endpoint
    409 without a session, success creates a `ready` cmd and the wake
    file and records the id, a stub reply without a title gives
    `buildError` and no file.
  - Existing tests stay green.
- `node scripts/spec_lint.mjs` green; `/spec-drift` green.
- **Human, after the self-update / `install.ps1`**, in the cockpit:
  open `chat.html?p=<project>&msg=Make%20the%20header%20blue&ctx=page%3A%20%2Fsettings`,
  see the input filled and the context line, the address cleaned; send,
  watch the ticking timer and tool lines, see the total under the reply;
  reload (chat stays), restart the cockpit (chat stays and resumes);
  press Build this and see "Queued as <id>" and the watcher pick it up.
  Try `msg=<b>x</b>` and see it as literal text. In the-thing's repo,
  check `git status` stays clean after a chat.

## Not in scope

- Delete or rename of chats: asked for later, not now.
- Safety checks on Build this (roles, a confirm): decision 0023 says
  when to revisit.
- Replaying the old conversation into a fresh session after a failed
  resume: the spec says the fresh session starts without it.
- The "I want…" button in the-thing: a change in that project.
