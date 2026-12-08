---
title: "Cockpit chat: one Make this a command button (agent-written draft), terminal-style layout, ready wakes the watcher"
cmd: 0042C-cmd-cockpit-chat-one-command-button-and-layout.md
done: 2026-12-08
summary: "The chat has one Make this a command button that has the agent write a draft command, the page now scrolls as one with a sticky auto-growing composer, and Make this command ready wakes the watcher. To do: check it on a wide and a narrow window after the self-update."
---

# Report: 0042C cockpit chat, one command button and terminal-style layout

## What was done

### Server
- `Api/ChatEndpoints.cs`: `POST .../chat/build` is now `POST .../chat/command`, and `ChatBuildRequest` became `ChatCommandRequest` in `Models/Dtos.cs`.
  - The flow is unchanged: 400 on a malformed id, 409 with no stored chat or session, no fresh-session retry.
  - The write is now `DraftWriter.CreateDraftAsync(..., group: null, specs: null)`, which commits `cockpit: create draft <id>`. No wake file is written.
  - The stored user line is `Make this a command`, and the `done` frame carries `commandId` or `commandError`.
  - A `GitException` from the commit becomes `commandError = "written but not committed: …"`, as chat.md asks. `CreateDraftAsync` itself is unchanged, so the New draft error text stays the same.
  - The now-unused `using …Watch` is gone.
- `Chat/ChatTurn.cs`:
  - Renames: `BuildPrompt` → `CommandPrompt`, `ResumeFailedBuildError` → `ResumeFailedCommandError`, `ParseBuild`/`BuildParse` → `ParseCommand`/`CommandParse`. The parser logic is untouched.
  - The prompt is reworded per chat.md step 2: a worker that will not see the chat, follow the shape of the latest cmd files in `docs/prompts/` (read a few first), context / what to change / what must not change / how to verify, title alone on the first line, no preamble, no YAML frontmatter.
- `Prompts/DraftWriter.cs`: `CreateReadyAsync` removed, and the class comment is back to three writes, citing decision 0024.
- `Prompts/CmdFileLite.cs`: the `status` parameter of `WriteDraft` is removed and the method always writes `status: draft`, since no caller passed anything else.
- `Api/CommandsEndpoints.cs`, ready endpoint: on an `Ok` flip it writes `.magnaflow/mf-watch.wake`.
  - An `IOException` or `UnauthorizedAccessException` is logged as a warning through `ILoggerFactory` (category `MagnaFlow.MfCockpit.Ready`) and the endpoint still answers 200.
  - A 404 or 409 writes nothing.

### Pages
- `pages/chat.js`:
  - There is one button, **Make this a command** (`#command-btn`, secondary, before **Send**). It streams `.../chat/command` with the usual working state.
  - Afterwards the conversation shows "Drafted as <id>", linking to the command page, or "Could not make a command: <reason>".
  - The button is enabled only when the last reply has markdown, nothing is in flight, and the chat has an id.
  - `escalate()` (the `prompt()` flow), `build()` and the Build this button are removed.
  - Old chats: "Drafted as" placement accepts both `Make this a command` and 0042's stored `Build this` user line (`COMMAND_LINES`). The message role `queued` is now `drafted`.
  - Autoscroll works on the window, and `autoGrow()` sizes the textarea:
    - on input, after a prefill and after the box is cleared on send;
    - up to `0.4 * innerHeight`;
    - `overflow-y: auto` only past that cap.
  - The context line moved inside the form.
- `style.css`:
  - `.chat-log` lost `max-height` and `overflow-y`.
  - New `.chat-composer`: sticky `bottom: 0`, the card's solid background, a top border and padding.
  - New `.chat-composer-actions`: right-aligned, wrapping, `align-items: stretch`, so the bordered secondary button and the borderless primary one are the same height.
  - An override keeps the keyboard-nav focus tint on the composer opaque. The generic `[data-nav-row]:has(:focus-visible)` rule sets a translucent background, which would have let scrolled text show through.
- `types.js`: the `ChatFrame` and `StoredChat` comments are updated (`commandError`, `/chat/command`).
- `pages/command.js`: `ReadyButton` is now **Make this command ready** in primary style (no `secondary` class), with `id="ready-btn"` and a title. The lane's Make ready in `project.js` is untouched.

### Tests and docs
- `ChatE2ETests`:
  - The three former Build this tests now target `/chat/command`. The success test asserts `status: draft`, `cockpit: create draft 0002-blue-header`, **no** wake file, the id in `commands`, and the stored user line `Make this a command`.
  - The 400 and 409 checks moved to the new route.
  - New test: a failing commit gives `commandError` starting with "written but not committed".
  - As before, these tests only exercise the stub on Linux.
- `ChatTurnTests`: the same cases under `ParseCommand`.
- `ApiIntegrationTests`: the ready flip on a draft now also asserts the wake file, and the 409 case asserts there is none.
- `DraftWriterTests`: the three `CreateReadyAsync` tests are removed; the parseable-title theory still covers `CreateDraftAsync`.
- `docs/specs/STATUS.md`: a 0042C line under Recent spec updates. The specs were already ahead and needed no edit.
- Results: `dotnet test tools/mf-cockpit/MfCockpit.slnx` passed 521/521, and `node scripts/spec_lint.mjs` found 0 problems.

### Checked in a browser
I ran the cockpit on a scratch project and config in `/tmp` (since deleted) and drove headless Chromium through Playwright at 1200×800 and 420×800. The test chat was a long stored conversation ending in a 0042-style `Build this` with a command id. Results:
- The log computes to `overflow-y: visible`; only the page scrolls.
- Scrolled to the bottom, the composer sits below the last message ("Drafted as 0002-blue-header") and does not cover it. Mid-scroll it stays stuck at the window's bottom edge with a solid background.
- The two buttons are both 32px high, and Send's right edge lines up with the textarea's right edge.
- Typing 60 lines grows the input to 320px (40% of 800) with `overflow-y: auto`.
- The narrow layout matches the wide one.

I did not test shrink-after-send live; it is the same `autoGrow` call after `el.value = ""`. I also did not run the real-agent end-to-end path (Make this a command, draft, command page, ready, watcher poll). That is in the human verification step.

## Self-answered questions

- **What is "the cockpit log" for a failed wake write?** The cockpit has no log helper for endpoints, so it is the ASP.NET logger (console/journal) via `ILoggerFactory`, at warning level.
- **Where does "written but not committed" come from now that `CreateReadyAsync`, which produced it, is gone?** From the chat endpoint, which catches the `GitException` of `CreateDraftAsync` (only the commit runs git, after the file is written). That leaves New draft's own error untouched, which the command lists under Must not change.
- **Keep or drop the `status` parameter of `CmdFileLite.WriteDraft`?** Dropped, since it was dead code.
- **What happens to the `queued` message role and old `Build this` lines?** The role is renamed `drafted`. Both user lines place a "Drafted as" link, so chats from 0042 keep theirs.
- **What background should the sticky composer have?** The command says "the page background". The composer sits inside the chat card, so I used the card's `--bg-raised`, which is what is visually behind it. `--bg` would have shown as a dark band inside the card.
- **What about the keyboard-nav focus tint on the composer row?** It stays a `data-nav-row`, but its tint is painted over the solid background, so it is never translucent.
- **Should Make this a command need a chat id?** Yes: it is enabled only with a chat id, as Build this was, because the endpoint needs one.
