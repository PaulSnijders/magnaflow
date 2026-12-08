---
title: "Cockpit chat: one Make this a command button (agent-written draft), terminal-style layout, ready wakes the watcher"
status: done
created: 2026-12-08
specs:
  - docs/specs/cockpit/chat.md
  - docs/specs/cockpit/command.md
  - docs/specs/cockpit/project.md
  - docs/specs/concepts/command-lifecycle.md
attempts: 1
---

## Context

0042 gave the chat two buttons. Make this a command makes a draft from
the last reply, unedited, with a title typed into a `prompt()`. Build
this lets the agent write a command from the whole conversation and
queues it as `ready`. The product owner finds the pair confusing and
wants one button: the agent writes the command, the cockpit puts it in
the lane as a **draft**, the chat links to it, and the human makes it
ready on the command page, which then starts at once.
Decision `docs/decisions/0024-chat-drafts-commands-again.md` supersedes
0023: the cockpit no longer creates `ready` commands.

Second, the chat page looks off in real use. The conversation scrolls
in its own box (`.chat-log` has `max-height: 60vh; overflow-y: auto`,
`assets/style.css`), giving a second scrollbar. The input and the
buttons share the generic `.row` (two equal flex columns, min 260px), so
the three buttons float misaligned next to a half-width box. Wanted: the
Claude Code setup: one page that scrolls, the composer as the last item
stuck to the bottom, an input that grows with its text.

The specs are written ahead and are the work order:
- `docs/specs/cockpit/chat.md`: Layout (page scroll, composer), Stream
  contract (`commandId` / `commandError`), Make this a command (the one
  button, replaces the old one and Build this).
- `docs/specs/cockpit/command.md#header`: **Make this command ready**,
  primary, wakes the watcher.
- `docs/specs/cockpit/project.md`: the lane's Make ready also wakes it
  (same endpoint).
- `docs/specs/concepts/command-lifecycle.md`: no cockpit `create ready`
  anymore.

## Task

### 1. Server: one command endpoint, a draft

- `Api/ChatEndpoints.cs`: rename the route `POST .../chat/build` to
  `POST .../chat/command` (request type `ChatCommandRequest {chatId}`,
  replacing `ChatBuildRequest`). Same flow as the build handler today,
  except the write: `DraftWriter.CreateDraftAsync(project.Path, title,
  body, group: null, specs: null)`, so the commit is
  `cockpit: create draft <id>`. **No** wake file here (a draft wakes
  nothing). The stored user line is `Make this a command`. The `done`
  frame carries `commandId` or `commandError` (renamed from
  `buildError`).
- `Chat/ChatTurn.cs`: rename `BuildPrompt` to `CommandPrompt` and
  reword it per chat.md#make-this-a-command step 2: a command for a
  worker that will not see the chat, following the shape of the latest
  cmd files in `docs/prompts/` (the agent runs in the project root and
  can read them), sections context / what to change / what must not
  change / how to verify, title alone on the first line, no preamble,
  **no frontmatter** (the cockpit writes it). Rename
  `ResumeFailedBuildError`; `ParseBuild` may become `ParseCommand`. The
  parser rules stay. If the agent still emits a `---` frontmatter
  block at the top, do not add handling; the prompt forbids it.
- `Prompts/DraftWriter.cs`: remove `CreateReadyAsync` and its tests;
  the class comment goes back to three writes. The `status` parameter of
  `CmdFileLite.WriteDraft` may stay (default draft) or go; no caller
  passes ready anymore.
- `Api/CommandsEndpoints.cs`, `POST .../commands/{id}/ready`: after an
  `Ok` flip, call `MfWatchWakeFile.Write(project.Path)` in a try/catch
  that logs a failure to the cockpit log and still answers 200. Only on
  `Ok`, never on 404/409.

### 2. Page: chat (`assets/pages/chat.js`, `assets/style.css`)

- One button **Make this a command**, enabled under the old rule (last
  agent message has markdown, nothing in flight). It streams
  `.../chat/command` exactly as Build this did (working state, tool
  line, timer), then shows "Drafted as <id>" linking to
  `command.html?p=…&id=…`, or "Could not make a command: <error>".
  Remove the old `escalate()` (`prompt()` + `POST .../commands` + navigate)
  and the Build this button and their code. The "Queued as" placement
  logic for old chats becomes "Drafted as" for messages after a user
  line `Make this a command`; also accept the old stored `Build this`
  line, so chats from 0042 still show their link.
- Layout per chat.md#layout:
  - Drop `max-height` / `overflow-y` from `.chat-log`; the page
    scrolls. Autoscroll moves to the window: "at bottom" is
    `innerHeight + scrollY >= document.documentElement.scrollHeight - 8`,
    and a forced or following scroll is `scrollTo(0, scrollHeight)`.
    Keep the current rule (follow only while at the bottom; a send
    always scrolls down).
  - The form gets its own class (e.g. `.chat-composer`), not `.row`:
    `position: sticky; bottom: 0`, the page background behind it, a
    little padding and a top border so text scrolling under it does not
    show through. Inside: the context line (if any), the textarea at full
    width, then one right-aligned row with Make this a command
    (secondary) and Send (primary), same height.
  - Auto-grow: on `input` (and after a prefill, and after clearing on
    send) set `height = auto`, then `height = min(scrollHeight,
    0.4 * innerHeight)` px; `overflow-y: auto` only beyond that. Starts
    at two lines. No `field-sizing` (not in every browser).
  - The left menu keeps `position: sticky; top`. The composer stays in
    the normal flow (sticky, not fixed), so it never covers the last
    message when scrolled to the bottom; check that.
  - Narrow screen (< 640px): same composer, buttons may wrap but stay
    right-aligned.
  - Keyboard model: the composer row stays a `data-nav-row`
    (docs/specs/cockpit/index.md#keyboard).

### 3. Page: command (`assets/pages/command.js`)

- `ReadyButton`: label **Make this command ready**, primary style (not
  `secondary`), still only for a `draft`. Behaviour otherwise unchanged
  (the wake happens server-side).
- The lane row's **Make ready** in `project.js` keeps its label and
  look.

## Must not change

- New draft on the project page and `POST /api/projects/{name}/commands`.
- Chat history, prefill, working state, resume fallback from 0042.
- The read-only chat agent (plan mode, fixed args).
- `FlipToReadyAsync` semantics: exactly draft → ready, 409 otherwise.
- Title quoting and slug cap from 0042B.

## Verify

- xUnit, cockpit:
  - `ChatE2ETests`: the former build tests now target `.../chat/command`:
    success creates a **draft** with `cockpit: create draft <id>`, no
    wake file, the id in `commands`; no title → `commandError`, no
    file; no session → 409; lost session → no fresh retry. Note: these
    run only on Linux (POSIX stub), as in 0042.
  - `ChatTurnTests`: parser cases unchanged under the new name.
  - Ready endpoint test (`ApiIntegrationTests` or a new small class): a
    successful flip writes `.magnaflow/mf-watch.wake`; a 409 writes
    none.
  - `DraftWriterTests`: `CreateReadyAsync` tests removed, the rest green.
- `node scripts/spec_lint.mjs` green.
- **Human, after the self-update / `install.ps1`**, in the cockpit on a
  wide and a narrow window: one scrollbar (the page), the composer
  stuck at the bottom, the input growing while typing a long text and
  shrinking after send, the two buttons aligned. Make this a command
  → "Drafted as <id>" → link → command page shows the draft with
  **Make this command ready** → click → the watcher log shows a poll
  within seconds and the command runs.

## Not in scope

- Editing the draft in the browser: the command page shows it; editing
  stays a file/git action.
- A "make ready" inside the chat: the review on the command page is the
  point of decision 0024.
