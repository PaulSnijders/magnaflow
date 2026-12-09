---
title: "Chat API for apps: profile, readable stream frames and a replayed history"
status: done
created: 2026-12-09
resume: 0044-agent-profiles
specs:
  - docs/specs/cockpit/chat.md
attempts: 1
---

## Context

An app built with MagnaFlow (the-thing) gets its own chat page. Its
backend calls the cockpit's chat API on the same machine
(`POST /api/projects/{name}/chat`) and relays the stream to its own
frontend. The app keeps the conversation itself, in Magnaboard, so one
chat is the same on every environment of the app; the cockpit only
runs the agent and holds the agent session.

Three things in the API are built for `chat.html` and not for another
caller:

- The `line` frames carry the agent's raw output. A caller has to know
  Claude Code's stream-json to show "Reading …" or the growing reply.
  `chat.html` does that in the browser; an app should not have to copy
  it, and it would break when the agent is another one.
- A caller cannot choose a profile (0044): the chat always runs as
  `chat`.
- When the agent session is gone (another machine, a cleaned-up
  session, a resume that fails), the fresh session knows nothing of the
  conversation. The app has the messages and could hand them over.

Read `docs/specs/cockpit/chat.md` and
`docs/specs/concepts/agent-profiles.md` (0044) first; everything there
stays true. All changes are additive.

One consequence of 0044 to keep in mind: the chat runs a profile in
plan mode **without a shell**, so a profile's `commands` do not work in
the chat. A chat cannot call `magnaboard` or any other tool of the
project. What the agent should know from outside the repo (a board
item, the page the user is on) is text the calling app puts in the
message. Do not add a shell to the chat for this.

## Task

### 1. Readable frames next to `line`

The server parses each agent line once and sends, next to the unchanged
`line` frame:

- `{type: "text", text}`: the assistant's reply text so far, whenever
  it grows (the whole text, not a delta, so a caller can replace what
  it shows).
- `{type: "step", text}`: one short line for a tool call, with the
  wording the spec's [working state](../specs/cockpit/chat.md#working-state)
  already defines (`Reading <file_path>`, `Searching <pattern>`, …, the
  argument cut to about 80 characters).

Move that wording from the page's JavaScript to the server, and let
`chat.html` use the new frames, so there is one implementation. The
page must look and behave as it does now.

### 2. `profile` in the request

`POST …/chat` accepts `profile: <name>`. Rules:

- Absent: as after 0044 (the `chat` profile when the project has one).
- Present: must be a profile of the project with `access: read`;
  anything else is a 400 naming the reason. A caller can never get a
  `write` profile through the chat.
- The profile is stored in the chat file (`profile`) on the first
  message and used for every later one; a later request naming another
  profile is a 400.

### 3. `history` in the request

`POST …/chat` accepts `history: [{role: "user"|"agent", text}]`.

- It is used only when the message starts a **fresh** agent session: a
  chat the server has no session for, or the retry after a failed
  resume. Then the history is put in front of the message as plain
  quoted text under a fixed heading owned by the cockpit ("Earlier in
  this conversation: …"), and the message follows. With a session that
  resumes, `history` is ignored.
- Untrusted text: never interpreted, cut from the oldest end to a total
  of about 60 000 characters (cut, never refused).
- When history was used after a failed resume, the `notice` frame says
  the conversation was carried over instead of "does not see the
  earlier messages".
- The chat file stores the message as the user sent it, without the
  history.

### 4. Chats an app started stay out of the way

`POST …/chat` accepts `client: <label>` (1–40 characters of
`[a-z0-9-]`), stored in the chat file on the first message. The
cockpit's chat menu lists such a chat with its label, muted, after the
title; `GET …/chats` returns `client` (null when absent). Nothing else
changes.

### 5. Spec

`docs/specs/cockpit/chat.md`: the new frames in *Stream contract*, the
request fields, `profile` and `client` in the *History* table, and the
changed notice. Say in one paragraph, near *Address*, that an app's
backend may call this API directly, and that the API has no auth of its
own (localhost only).

## Must not change

- `line` frames, `start`, `notice` and `done` as they are; a caller
  that reads only those keeps working.
- Make this a command.
- A request without the new fields behaves exactly as today.

## Verify

- Tests for the endpoint: `text` and `step` frames for a recorded agent
  stream; `profile` absent, valid, unknown, `write` (400) and changed
  on a later message (400); `history` used on a fresh session, ignored
  on a resume, used on the failed-resume retry, and cut at the limit;
  `client` stored and listed.
- The existing chat tests pass unchanged.
- Browser: `chat.html` still shows the preview, the working line and
  the total time as before.
- `node scripts/spec_lint.mjs` green.

## Not in scope

- Auth or CORS on the cockpit API: the caller is a backend on the same
  machine.
- Archive, delete or rename of chats in the cockpit.
- Token-by-token streaming.
