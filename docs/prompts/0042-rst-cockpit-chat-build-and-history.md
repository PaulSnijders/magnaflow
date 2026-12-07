---
title: "Cockpit chat: prefill, Build this, working state and chat history"
cmd: 0042-cmd-cockpit-chat-build-and-history.md
done: 2026-12-07
summary: "The cockpit chat now keeps its history on disk, takes msg/ctx prefill links, shows a ticking working state with tool steps, and has Build this, which queues the conversation as a ready command in one commit. To do: after the self-update, run the human check from the cmd, including git status in the-thing's repo."
---

# Result: Cockpit chat — prefill, Build this, working state and history

## What was done

**Server (tools/mf-cockpit)**
- `Chat/ChatStore.cs` replaces `Chat/ChatSessionStore.cs` (deleted) in the same DI slot.
  - One JSON file per chat at `.magnaflow/chat/<id>.json`, camelCase, with the fields of chat.md#history.
  - Methods: `Load`, `List` (newest `updated` first; files that do not parse are skipped and logged to the cockpit log), `Save` (writes `<id>.json.tmp` then `File.Move(overwrite: true)`), `TrySave` (logs, never throws), `New`, `MakeTitle` and `IsValidId` (`^[a-z0-9]{1,64}$`).
  - The id is checked before any path is built; `Save` throws on a bad id.
- `Chat/ChatTurn.cs` holds the logic that is not endpoint wiring:
  - `RunWithResumeFallbackAsync` (the resume-failed notice plus one fresh run)
  - `BuildPrompt` (the fixed prompt)
  - `ParseBuild` (pure: title/body or an error)
- `Api/ChatEndpoints.cs`:
  - `POST .../chat` now takes `{message, chatId?, title?}`, keeps the chat in the store and adds `durationMs` (a server stopwatch over the whole request) to `done`.
  - New endpoints: `GET .../chats`, `GET .../chats/{chatId}` and `POST .../chat/build`.
  - SSE writes go through a small `SseStream`. `TryWrite` swallows the write errors of a disconnected browser, so the chat is still saved after a disconnect.
- `Prompts/DraftWriter.cs`: new `CreateReadyAsync`, one write and one commit `cockpit: create ready <id>`. `CmdFileLite.WriteDraft` has a `status` parameter (default `Draft`). The class comment now says four writes.
- `Models/Dtos.cs`: `ChatRequest` gains `Title`; new `ChatBuildRequest`.

**Page**
- Changed files: `assets/pages/chat.js` (rewritten), `assets/types.js` (`ChatFrame` with notice/durationMs/commandId/buildError, plus new `ChatListItem`, `StoredChat` and `StoredChatMessage`), and `assets/style.css` (the `.chat-layout`/menu, spinner, time and context styles).
- `chat.html` is unchanged: everything renders into `#app`.
- **Address:**
  - `msg` and `ctx` are cut at 2000 characters, and a link carrying either ignores `chat`.
  - `history.replaceState` rewrites the address to `?p=…[&chat=…]` at load and again after the first `start` frame.
  - The `sessionStorage` chat id is gone.
- **Prefill:**
  - `msg` is put into the uncontrolled textarea once, through a `useEffect` on the ref.
  - `ctx` shows as a text-node line above the input.
  - The first send sends `Context: <ctx>\n\n<typed>` plus `title: typed`, then clears ctx.
- **Menu:**
  - New chat sits in a `data-nav-row` div; chats are `<li>` rows (title plus "N min/h/d ago"), and the open chat is highlighted.
  - The list reloads after each reply and after a build.
  - Below 640px the menu is hidden behind a "Chats" button.
- **Working state:**
  - A CSS spinner and a 1 s interval re-render (cleared in `finally`) show `m:ss`.
  - The tool line comes from the last `tool_use` block of an `assistant` event.
  - After `done` the server's `durationMs` shows under the reply, or "timed out after m:ss".
- **Build this:**
  - Shows a user line "Build this", the agent reply, then "Queued as <id>" (a link) or a notice "Could not build: <reason>".
- Make this a command is unchanged. It takes `lastAgentText`, the last reply in the conversation, which is also how a reloaded chat sets it.

**Specs**
- chat.md:
  - Stream contract: the optional `title` in the request.
  - Build this: 409 also for a chat with no file; no fresh retry on a failed resume; "written but not committed".
- STATUS.md: a Recent spec updates line.
- `node scripts/spec_lint.mjs` is green. concepts/command-lifecycle.md needed no change.

**Tests** (504 pass, `dotnet test` on Linux)
- `ChatStoreTests`:
  - round trip, camelCase and a null `markdown`
  - list order and skipping a broken file (logged)
  - the title cut, including a word ending exactly at 60 and a single long word
  - malformed ids
- `ChatTurnTests`:
  - the parser cases from the cmd, plus a prose first line, which is accepted as the title
  - the fallback cases: failed resume, successful resume, timed out, new chat, cancelled
- `DraftWriterTests`: `CreateReadyAsync` (ready, one commit, next number) and the commit-failure message.
- `ChatE2ETests`: six new tests against a POSIX shell stub written per test, run with `IGitClient` swapped for `FakeGitClient` in the build tests:
  - restart-resume (a new `CockpitFactory`, so a new `ChatStore`) and the GET shapes
  - notice plus one fresh run
  - id checks (404/400/409)
  - build success: a ready cmd, the commit message, the wake file, `commands`
  - build without a title gives `buildError` and no file
  - build on a lost session does not retry

**Smoke run.** I ran the real cockpit against a scratch git repo and a stub agent, driven from headless Chromium over CDP.
- `?msg=<b>x</b> Make…&ctx=page: /settings&chat=zzz` filled the input with the literal `<b>x</b>`, showed the context line and cleaned the address.
- Sending showed `0:04` and a cut "Reading …" line, then the total `0:06`, and put `chat=<id>` in the address. The menu highlighted the chat, titled from the typed text without the context.
- Build this produced "Queued as 0001-blue-header", a `cockpit: create ready …` commit and `mf-watch.wake`. A reload restored everything.
- The narrow layout showed the "Chats" button.

## Decisions taken while implementing

- **Saving and `done`:**
  - The chat is saved (`TrySave`) before the `done` frame is written, and a save failure only logs. A disconnect does not stop the save, because frame writes no longer throw.
  - "Cancelled before the agent started" means `RequestAborted` was already set after the `start` frame. Then nothing is saved.
- **Build this:**
  - A timed-out build gives `buildError` "the agent timed out"; a build cancelled by a disconnect gives "cancelled". Neither creates anything.
  - The build exchange is stored even when it fails; the id goes into `commands` only on success.
  - The build run may report a new `session_id`. It is stored like any reply's.
- **`ParseBuild`:** it strips `Title:`, `**…**` and quotes (`"`, `'`, backticks) repeatedly, so `## **Title: X**` gives `X`. A title that is empty after stripping (e.g. a line `##`) is the "no title" error.
- **"Queued as" placement in an old chat:** after each agent reply with markdown that follows a user "Build this", consuming `commands` in order; any ids left over go at the end. A Build this whose reply parsed but whose commit failed would still take an id in this placement. The cmd allowed free placement, and this is rare.
- **Notice placement while streaming:** the notice is inserted before the agent bubble already shown. The bubble then fills with the fresh run's reply, matching the stored order (user, notice, agent).
- **Frame names:** frames are now serialised with the Web (camelCase) options. The names were already lowercase anonymous properties, so nothing changed on the wire.

## Self-answered questions

- **What does Build this answer for a chat id with no stored file?** 409, the same as "no stored sessionId" (the file is the only place a session id lives). Added to chat.md.
- **Which `durationMs` is shown under a reply?** The server's, from the `done` frame. The 1 s browser timer is only the live preview.
- **Does `title` count for an existing chat?** No. Only a new chat takes `title ?? message`; later messages never change the title.
- **What does Make this a command use after a Build this?** The last reply, which is then the build reply, because a reloaded chat also enables the buttons from the last agent message (the cmd says so for loading). Make this a command itself is unchanged.
- **Where are the new E2E tests run?** On Linux, with a shell stub. They return early on Windows, the mirror of the existing `.cmd`-only tests. I did not write `.cmd` versions: a Windows stub that reads a mode file and prints `\n` inside JSON could not be tested here, and a broken one would fail Windows runs.
- **What does a 60-character cut "on a word boundary" do in the edge cases?** A word that ends exactly at character 60 is kept whole. A single word longer than 60 is cut hard. The ellipsis comes after the 60 characters.

## Skipped / uncertain

- I did not run `/spec-drift` as a full audit, because it regenerates STATUS.md wholesale. I checked by hand that chat.md and concepts/command-lifecycle.md match the code, and the lint is green.
- I did not test on Windows: the `File.Move` overwrite while another tab reads, and the `.cmd` E2E tests, which still only run there. The code catches any save exception and logs it, so a sharing violation costs the save, not the reply.
- The human checks from the cmd remain: the real `claude` agent's tool lines and resume, a cockpit restart on the live machine, the watcher picking up a Build this command, and `git status` staying clean in the-thing's repo (older repos may lack the `.magnaflow/*` gitignore line; the scaffolder writes it for new ones).
