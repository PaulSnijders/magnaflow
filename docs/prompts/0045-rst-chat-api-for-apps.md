---
title: "Chat API for apps: profile, readable stream frames and a replayed history"
cmd: 0045-cmd-chat-api-for-apps.md
done: 2026-12-09
summary: "The chat API now sends readable text and step frames and accepts profile, history and client, so an app's backend can run its own chat page on it. chat.html uses the same frames and looks as before. The cockpit needs a rollout on each machine before an app can use it."
---

# Result

All five parts of the command are implemented; every change is
additive. The four solutions build and their tests pass (worker 343,
watch 181, run 97, cockpit 563, of which 33 are new). The existing chat
tests were not edited. `node scripts/spec_lint.mjs` reports 0 problems.
`chat.html` was checked in headless Chromium against a dev cockpit.

## What was built

- **`Chat/ChatFrames.cs`** (new): reads one raw agent line and gives
  the reply text so far and the step wording. It is the only place that
  knows Claude Code's stream-json for display. The endpoint sends the
  unchanged `line` frame, then `text`, then `step`.
- **`chat.js`**: `extractAssistantPreview`, `extractToolStep` and `cut`
  are gone. The page handles `text` and `step` frames and ignores
  `line`. The chat menu shows `client` after the title, small and muted
  (`.chat-list-client` in `style.css`).
- **`ChatRequest`**: optional `Profile`, `History`, `Client`.
- **`ChatEndpoints`**: validates `client` and `profile` before the
  stream starts; a refusal is a 400 with `{error: "<reason>"}`. The
  older 400s (empty message, malformed `chatId`) keep their empty body.
- **`ChatTurn`**: `WithHistory` (the carried-over message),
  `ProfileProblem`, `IsValidClient`, and the second notice text.
  `RunWithResumeFallbackAsync` got one optional trailing parameter
  (`freshMessage`) and passes the chat's stored profile to the runner.
- **`IChatRunner`**: a second `RunAsync` overload with a `profile`
  argument, with a default implementation that calls the old one. That
  is why the test runners in the existing tests compile unchanged.
- **`ClaudeChatRunner`**: a named profile runs through the same
  `AgentProfiles.Argv(…, chat: true)` path as the `chat` profile.
- **`ChatRecord`**: `profile` and `client`, always written (null when
  absent). `ChatListItem` carries `client`.
- **Spec**: `cockpit/chat.md` has a new section *For apps*, the request
  fields and the two frames in *Stream contract*, the server-side
  wording in *Working state*, `profile` and `client` in *History*, the
  carried-over notice, and the label in *Layout*. `STATUS.md` has the
  line.

## What a caller sees

Captured from the dev cockpit with a scripted agent, as an app's
backend would call it (`line` frames shortened):

```text
POST /api/projects/scratch/chat
{"message":"Question from the app","client":"the-thing","history":[{"role":"user","text":"earlier"}]}

{"type":"start","chatId":"369cd87329ab4d82be81e24076bd18f0"}
{"type":"line","text":"{\"type\":\"system\",…"}
{"type":"line","text":"{\"type\":\"assistant\",…"}
{"type":"text","text":"Let me look at the spec first."}
{"type":"line","text":"{\"type\":\"assistant\",…"}
{"type":"step","text":"Reading docs/specs/cockpit/chat.md"}
{"type":"line","text":"{\"type\":\"assistant\",…"}
{"type":"step","text":"Searching plan mode"}
{"type":"line","text":"{\"type\":\"assistant\",…"}
{"type":"text","text":"The chat is **read-only**."}
{"type":"line","text":"{\"type\":\"result\",…"}
{"type":"done","chatId":"369c…","sessionId":"sess-1","finalText":"The chat is …",…}
```

What the agent gets on stdin when history is carried over:

```text
Earlier in this conversation:

> User:
> What does the chat do?
> Short please.

> Agent:
> It answers questions.

The new message:

And then?
```

## Browser check

A dev cockpit on port 5299 with a scripted agent (pauses between its
lines), driven in headless Chromium through the DevTools protocol, the
page sampled every second after Send:

| Time | Bubble | Working line | Timer |
|---|---|---|---|
| 1 s | (empty, spinner) | none | `0:01` |
| 2 s | Let me look at the spec first. | none | `0:02` |
| 3–4 s | same | Reading docs/specs/cockpit/chat.md | ticking |
| 5–6 s | same | Searching plan mode | ticking |
| 7 s | The chat is \*\*read-only\*\*. (plain text) | Searching plan mode | `0:07` |
| 8 s | rendered markdown with the list | gone | total `0:08` under the reply |

Send and Make this a command were disabled while the reply ran and
enabled after it, and the chat id was in the address from the first
frame. The menu listed the app's chat as "Question from the app" with
`the-thing` small and muted after it, and the cockpit's own chat
without a label. This is the behaviour the page had before.

Not checked in the browser: a timed-out reply ("timed out after …"),
Make this a command, and the narrow-screen menu. Their code paths in
`chat.js` were not touched.

## Decisions taken while implementing

- **A `text` frame is the current assistant message, not the whole
  turn.** When the agent writes text, calls a tool and writes again,
  the second `text` frame replaces the first. This is what the page
  previewed before, and `done` replaces it with `finalText` anyway. A
  caller that wants every intermediate remark has the `line` frames.
- **No `text` frame for unchanged text.** The parser remembers the last
  text it reported per request.
- **History entries are quoted line by line** (`> `). An entry that
  contains "The new message:" on its own line cannot pass for the
  cockpit's heading; a test pins that.
- **Make this a command runs under the chat's stored profile.** The
  command says Make this a command must not change; for every chat
  without a stored profile it is byte-for-byte the same call. For a
  chat an app started under a profile, resuming its session with other
  flags would have run the draft-writing turn under different rights
  than the conversation.
- **New 400s have a JSON body** (`{error}`), because the command asks
  for "a 400 naming the reason". `chat.html` never triggers them.

## Uncertain or untested

- **No run with the real agent.** The frames were tested against
  recorded stream-json lines and a scripted agent. The shapes are the
  ones `chat.js` already parsed, so this is the same knowledge moved to
  the server, but a real `claude` session was not run through the new
  frames.
- **A named profile's `commands` do nothing in the chat**, as the
  command says. An app that needs board data must put it in the
  message.
- **`history` and an existing session.** History is only used without a
  session. An app that keeps the conversation itself and talks to two
  cockpits (two machines) gets a carry-over on the machine that has no
  session, and a plain resume on the other; the two sessions can
  diverge in what they remember. That is the design in the command.
- **Size.** A 60 000-character history goes to the agent on stdin, like
  every message, so there is no argv limit. The request body itself is
  not limited beyond ASP.NET's default (about 30 MB).
- **Rollout.** The cockpit is not self-updating: run the installer on
  each machine before an app calls the new fields. An older cockpit
  ignores `profile`, `history` and `client` silently and runs the chat
  as `chat`, and sends no `text` or `step` frames.

## Self-answered questions

- **What is "the reply text so far"?** The text blocks of the assistant
  message the agent is on, joined by a line break: the page's preview
  as it was.
- **When several tool calls are in one line?** The last one gives the
  step, as the page did.
- **Frame order?** `line`, then `text`, then `step`, each right after
  the line it was read from.
- **A later message without `profile`?** Uses the stored one.
- **A later message naming a profile on a chat started without one?**
  A 400, like naming a different one: "this chat was started without a
  profile".
- **A stored profile that later disappears, becomes invalid or becomes
  `write`?** No agent starts; the reply is the "The chat did not run:
  …" notice, as for an invalid `chat` profile. It never falls back to
  wider rights.
- **What counts as "the first message"?** A request whose chat has no
  file on the server yet, also when the caller chose the `chatId`.
- **A `history` entry with another role, or without text?** Left out,
  not refused.
- **How is the history cut?** Whole entries are dropped from the oldest
  end until the rest is at most 60 000 characters of entry text; when
  the newest alone is longer, its beginning is cut.
- **`history` on a chat with stored messages but no session** (the
  first reply failed)? Used: that run starts a fresh session.
- **An invalid `client`?** A 400. An empty string counts as absent.
- **`client` on a later message?** Ignored; the stored label stays.
- **`profile` and `client` in the chat file when absent?** Written as
  null. Older chat files without the fields read as null.
- **Does Make this a command take the new fields?** No. It uses the
  chat's stored profile and nothing else.
- **Kit skill, decision record?** Neither. No project config changed,
  and nothing here meets the bar for a decision record.
