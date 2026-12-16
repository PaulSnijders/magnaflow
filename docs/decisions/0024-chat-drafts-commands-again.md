---
date: 2026-12-08
topic: cockpit, chat, command lifecycle
status: accepted
---

# 0024 — The chat drafts commands; ready stays a second click on the command page

## Situation

Apps built with MagnaFlow (first: the-thing) get an "I want…" button
that opens the cockpit chat for their own project. The person asking
there may be a user of that app, not someone who edits cmd files, so
0042 gave the chat two buttons: Make this a command (a draft holding the
last reply, unedited, title typed by hand) and Build this (the agent
writes a command from the whole conversation and the cockpit queues it
as `ready` in one click). In the first real use the product owner found
the two confusing: they look alike, and neither is what is wanted. The
useful part of Build this is the agent writing a proper command from the
conversation; the useful part of Make this a command is that a human
reads it before it runs.

## Options

1. **Keep both, rename them.** Still two near-identical buttons.
2. **One button: the agent writes the command, the cockpit makes it a
   draft and links to it.** The human reads it on the command page and
   presses Make this command ready, which also wakes the watcher.
3. **Only Build this.** No review before a run; the app user's loop
   "ask for a change, the app builds it" never waits for a developer.
4. **Let the chat agent write the cmd file itself.** Drops plan mode
   for the chat and makes it an actor that writes the lane.

## Measurement

- 0007's invariant is "buttons, not an actor": every write is a human
  click, in plain text and git. Option 4 breaks it.
- One way into the lane from the chat is easier to explain and to use.
- A review step costs one click and a page the human opens anyway via
  the "Drafted as" link; the wake on ready keeps "it starts at once".
- It restores 0007's line that the chat's way into action is a draft,
  so the cockpit writes only drafts and `draft → ready`.

## Choice

Option 2. The chat agent stays read-only in plan mode; the cockpit owns
the fixed prompt and the draft file.

Revisit when apps reach end users who should queue work without a
developer. Then option 3's direct `ready` becomes worth it again: a
`ready` command from outside the human's hand already exists (a prompt
action may write one, concepts/actions.md), and a wrong command is cheap
to undo — it ends in `done` or `aborted` with an rst, every step in git.
The draft step is then what a gate (a role, a confirm by a developer)
would hang on.
