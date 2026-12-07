# Technical

`chat.html?p=<name>` is a read-only AI chat about one project. It
answers questions and turns a conversation into a command, as a draft or
straight into the queue. It never does work itself; the lane does. The
nav link appears on every page only when `chat.enabled` is true (default
true). Otherwise every chat endpoint answers 403. Appearance follows
[design](../concepts/design.md#shared-conventions).

## Layout

A menu on the left lists this project's chats, newest first: title and
relative time ("3 h ago"). A **New chat** button sits on top of it and
the open chat is highlighted. On a narrow screen the menu folds away
behind a button above the conversation. The conversation and its input
fill the rest.

## Address

`chat.html?p=<name>[&chat=<id>][&msg=<text>][&ctx=<text>]`

- `chat=<id>` opens that chat: its stored messages are shown and the
  next message continues it. Without `chat`, the page is a new, empty
  chat. Once the first reply of a new chat starts, the server's
  `chatId` is put in the address (`history.replaceState`), so a reload
  or a copied link opens the same chat. An unknown or malformed id shows
  "Chat not found" with the New chat button.
- `msg=<text>` (prefill) puts `<text>` in the input box on load. It is
  never sent by itself: the user reads it, adds to it and sends.
- `ctx=<text>` (page context) shows as one small muted line above the
  input, "Context: <text>". It is prepended to the first message sent
  from this page load, as `Context: <text>`, a blank line, then the
  message. After that send the line is gone.
- `msg` and `ctx` are untrusted text: always rendered as plain text,
  never as HTML or markdown, and cut at 2000 characters each (cut, never
  refused). Right after load both are removed from the address, so a
  reload does not prefill again.
- A link with `msg` or `ctx` always opens a **new** chat; a `chat`
  parameter next to them is ignored.

This is how an app built with MagnaFlow links its own "I want…" button
to the cockpit chat for its project.

## Read-only by construction

Each message spawns `chat.command` (default `claude`) in the project
root as `-p --output-format stream-json --verbose --permission-mode plan`,
with the message on stdin. `chat.args` are appended after the fixed args,
so config can narrow the agent but never remove plan mode. The process
has a hard timeout (`chat.timeout_minutes`, default 5) and is killed when
the browser disconnects. Build this uses the same spawn; the agent only
writes text, the cockpit writes the command file.

## Stream contract

`POST /api/projects/{name}/chat` with `{message, chatId?, title?}` (an
empty message is a 400; a `chatId` that is not 1–64 of `[a-z0-9]` is a
400) answers with an SSE stream of `data:` frames. `title` is the text
the user typed, sent when the page prepended a context line; a new chat
takes its title from `title`, else from `message`.

- `{type: "start", chatId}`: first, always. A new `chatId` (32 hex
  characters) is minted when none was sent. A well-formed `chatId` the
  server has no file for starts a new chat under that id.
- `{type: "notice", text}`: a one-line remark from the cockpit, shown
  muted in the conversation. Used when the stored agent session could
  not be resumed (see [history](#history)).
- `{type: "line", text}`: every raw agent output line, as it arrives. The
  page never shows the raw JSON. From these it previews the assistant's
  text and the agent's current step (see [working state](#working-state)).
  The preview grows in place, and the log follows it only while you are
  scrolled to the bottom. Scroll up to reread and it stays where you
  are; sending a message always scrolls down.
- `{type: "done", chatId, sessionId, finalText, timedOut, exitCode,
  durationMs}`: last. `finalText` is the `result` field of the stream's
  terminal `result` event, the same value the worker harvests. It
  replaces the preview, rendered as markdown. A Build this stream adds
  `commandId` (on success) or `buildError` (one line, on failure).

## Working state {#working-state}

From send until `done` the agent bubble shows a clear working state: an
animated indicator and the elapsed time, ticking every second (`0:42`).

- When a `line` frame carries a tool call (an `assistant` event with a
  `tool_use` block), one short muted line under it says what the agent
  is doing, replaced by each next call: `Reading <file_path>`,
  `Searching <pattern>` (Grep), `Finding <pattern>` (Glob),
  `Running <command>` (Bash), `Fetching <url>`, otherwise the tool name.
  The argument is cut to about 80 characters.
- When done, the total time stays small and muted under the reply
  (`1:37`). A timed-out reply says "timed out after 5:00" (the elapsed
  time), in place of the total.
- The time is stored with the reply, so an old chat shows it too.

## History {#history}

Each chat is a machine-local file `.magnaflow/chat/<chatId>.json` in the
project (`.magnaflow/` is gitignored; the chat is never committed):

| Field | Meaning |
|---|---|
| `id` | the chatId |
| `title` | the first user message as typed (without the context line), cut to 60 characters on a word boundary with `…` |
| `sessionId` | the agent session to `--resume`; null until a reply reported one |
| `created`, `updated` | ISO 8601 UTC |
| `messages` | in order: `{role: "user", text}` and `{role: "agent", markdown, timedOut, durationMs}`; a cockpit notice is `{role: "notice", text}` |
| `commands` | ids of commands created from this chat, oldest first |

- The server writes the file after every reply, also a failed or
  timed-out one (then the agent message has `markdown: null`), in one
  atomic write (temp file, then rename). Two tabs on one chat: the last
  write wins.
- The file is the only continuity: the chat survives a page reload and
  a cockpit restart. The message sent is stored as sent, context line
  included.
- `GET /api/projects/{name}/chats` lists the chats, newest `updated`
  first: `[{id, title, updated}]`. A file that does not parse is
  skipped, never fatal.
- `GET /api/projects/{name}/chats/{chatId}` returns one chat in full;
  404 when there is no such file or the id is malformed.
- **Resume failed**: when a message resumes a stored `sessionId` and the
  run ends without a `result` event, not timed out and not cancelled,
  the server sends a `notice` frame ("The earlier agent session could
  not be resumed; continuing in a fresh session.") and runs the same
  message once more without `--resume`, in the same request and the
  same chat. The fresh session does not see the earlier messages.
- No delete or rename. A chat file can be removed by hand.

## Make this a command

Enabled once a reply has a `finalText`. It prompts for a title and
creates a normal draft whose body is the last reply, unedited, through
the same write as the project page's New draft
(`POST /api/projects/{name}/commands`). Then the browser goes to the new
draft's command page. It does not add to the chat's `commands`.

## Build this {#build-this}

Next to Make this a command, enabled under the same condition. One click
queues the conversation as a `ready` command:

1. `POST /api/projects/{name}/chat/build` with `{chatId}` answers with
   the same SSE frames as a message. A chat without a stored `sessionId`
   is a 409, and so is a chat with no stored file.
2. The server resumes the chat's agent session with a fixed prompt,
   owned by the cockpit: write a command for the conversation so far,
   the title alone on the first line, then a body a worker can execute
   (what, why, done when), with no preamble.
3. From `finalText`: the first non-empty line, stripped of leading `#`
   characters, a `Title:` prefix and surrounding quotes or `**`, is the
   title; the rest, trimmed, is the body. No `finalText`, an empty title
   or an empty body ends in `buildError` and writes nothing.
4. The cockpit creates the command directly as `ready`, in one write and
   one commit (`cockpit: create ready <id>`), then writes the wake file
   as [Check now](project.md) does, so a running watcher polls at once.
5. The conversation shows the exchange as a user line "Build this" and
   the agent's reply, then "Queued as <id>" linking to its command page.
   The chat stays open and records the id in `commands`.

A failed build shows "Could not build: <buildError>" and creates nothing.
A build whose resume fails does not retry in a fresh session (it would
know nothing to build); its `buildError` says the session could not be
resumed. One exception to "creates nothing": when the commit fails after
the file was written, the `buildError` says the file was "written but
not committed".
There is no review step: the click is the human gate, and "roughly
right" is the accepted quality (see the Why below).

## Busy banner

When any command in the project is `running`, a banner says the chat
shares the machine with it. It is informational only and never blocks.
It refreshes on `lane` events, after each reply, and every 15 s.

## Link safety

Replies are model output, so the shared markdown renderer (`md.js`)
vets every link target. Only `http:`, `https:`, `mailto:` and relative
targets become links. Any other scheme (`javascript:`, `data:`, …)
renders as its plain label. The same rule holds on every page that
renders markdown. External links open in a new tab. A same-page
`#anchor`, or a link the page itself rewrote into cockpit navigation,
opens in the same tab.

## Markdown rendering {#markdown-rendering}

`md.js` is the one renderer for every page. It is deliberately not
CommonMark: headings, emphasis, inline code, fenced code blocks, links,
lists, blockquotes, paragraphs and GitHub-style pipe tables.

- **Tables**: a header row, a delimiter row (`---`, with `:---`,
  `---:`, `:---:` alignment), then body rows. Cells take inline markdown,
  and their links follow the same vetting. `\|` is a literal pipe. A
  table scrolls horizontally inside its own box when it is wider than
  the page.
- **Heading ids** follow the spec kit's lint rule (`ANCHOR` and
  `ghSlug` in `scripts/spec_lint.mjs`), so every anchor the lint accepts
  resolves. A `{#slug}` is removed from the visible heading and becomes
  its id. The GitHub-style slug of the heading is a second target when
  it differs. Ids are unique within one rendered text: a duplicate gets
  `-1`, `-2`, … as on GitHub.
  On every page with the sticky summary bar, a heading or anchor the
  page scrolls to stops just below the bar instead of behind it.
- **Lists**: `-`/`*` bullets and `1.` numbered items. An indented line
  under an item continues that item, joined with one space, so inline
  markdown across the line break still works. A blank line keeps the
  item open when the next line is still indented; a non-indented line
  or a new item ends it. An indented marker under an item starts a
  nested list. A fenced code block indented under an item is not
  supported: it ends the list.
- **Long words wrap**: inline code breaks anywhere, and any other word
  longer than its line (a run of paths) breaks too, so a page fits a
  narrow screen without scrolling sideways. Fenced code blocks keep
  their own wrapping, and tables their own horizontal scroll.

DRAFT: generated from code, not human-reviewed.

Why: decisions/0007-cockpit-design.md, decisions/0023-chat-queues-ready-commands.md
