---
date: 2026-12-07
topic: cockpit, chat, command lifecycle
status: superseded
---

# 0023 — The cockpit chat may queue a command as `ready` in one click

Superseded by 0024-chat-drafts-commands-again.md.

## Situation

Decision 0007 gave the chat one way into action: "make this a command",
a `draft` in the lane, which a human reads and flips to `ready`. Apps
built with MagnaFlow (first: the-thing) get an "I want…" button that
opens the cockpit chat for their own project. The person asking there is
a user of that app, not someone who edits cmd files. For them the draft
review is a step they cannot judge, and the loop "ask for a change, the
app builds it" stops at it.

## Options

1. **Keep draft-only.** The chat makes a draft; someone opens the
   command page and presses Ready. Safe, but the app user is stuck
   waiting for a developer.
2. **Build this: one click creates the command as `ready`.** The agent
   writes title and body from the conversation; the cockpit writes the
   file in one commit and wakes the watcher.
3. **Let the chat agent write the cmd file itself.** Drops plan mode
   for the chat and makes it an actor that writes the lane.

## Measurement

- 0007's invariant is "buttons, not an actor": every write is a human
  click, in plain text and git. Option 2 keeps that; option 3 breaks it.
- The human gate moves from reading the body to the click. The product
  owner accepted that "roughly right" is good enough at this stage; no
  safety checks yet.
- A `ready` command from outside the human's own hand already exists:
  a prompt action may write one (concepts/actions.md). So the lane
  already accepts it.
- A wrong command is cheap to undo: it ends in `done` or `aborted` with
  an rst, every step in git, and a follow-up or revert fixes it.

## Choice

Option 2. The cockpit gains one write: create a command directly in
`ready`, used only by the chat's Build this. Make this a command stays
as it was, for when a human wants to edit first. The chat agent stays
read-only in plan mode; the cockpit owns the fixed prompt and the file.

Revisit when apps reach users who should not be able to start work:
then Build this needs a gate (a role, a confirm by a developer), not a
removal.
