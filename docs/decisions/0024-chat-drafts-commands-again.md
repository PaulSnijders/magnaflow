---
date: 2026-12-08
topic: cockpit, chat, command lifecycle
status: accepted
supersedes: 0023-chat-queues-ready-commands.md
---

# 0024 — The chat drafts commands; ready stays a second click on the command page

## Situation

0042 gave the chat two buttons: Make this a command (a draft holding
the last reply, unedited, title typed by hand) and Build this (the
agent writes a command from the whole conversation and the cockpit
queues it as `ready`, per 0023). In the first real use the product
owner found the two confusing: they look alike, and neither is what is
wanted. The useful part of Build this is the agent writing a proper
command from the conversation; the useful part of Make this a command
is that a human reads it before it runs.

## Options

1. **Keep both, rename them.** Still two near-identical buttons.
2. **One button: the agent writes the command, the cockpit makes it a
   draft and links to it.** The human reads it on the command page and
   presses Make this command ready, which also wakes the watcher.
3. **Only Build this.** No review before a run.

## Measurement

- One way into the lane from the chat is easier to explain and to use.
- A review step costs one click and a page the human opens anyway via
  the "Drafted as" link; the wake on ready keeps "it starts at once".
- It restores 0007's line that the chat's way into action is a draft,
  so the cockpit writes only drafts and `draft → ready` again.

## Choice

Option 2. 0023's direct `ready` write is removed. When apps reach end
users who should queue work without a developer, revisit with 0023's
reasoning; the draft step is then what a gate would hang on.
