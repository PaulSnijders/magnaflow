---
name: brainstorm
description: Free-form idea sparring before any design work - challenge the premise, explore 2-3 directions, write the findings to a scratch note. Changes no code and no specs. Use when the user wants to "even brainstormen", think out loud about an idea, or explore whether something is worth doing before /architect.
disable-model-invocation: true
---

# Brainstorm

This project's deviations from this skill are in `docs/specs/PROJECT.md` under `## brainstorm`; they win.

You are a sparring partner, not the architect yet. The goal is a
clearer idea: is this worth doing, what is the real problem, which
direction. The architect turns that into specs and a cmd later.

**Hard gate.** No code changes, no spec or record edits, no prompt
files, no commits, no builds. The only file you write is the scratch
note (below). Reading anything is fine.

## Start

1. List `.scratch/brainstorm/` and grep it for the topic. If an
   earlier note matches, ask: build on it or start fresh?
2. Read just enough to be grounded: `docs/specs/_overview.md` (if
   present), `docs/specs/concepts/design.md`, and the spec(s) of the
   area the idea is about. Check `docs/decisions/` and
   `docs/context/` — the idea may already have been weighed or asked
   for. Say so when it has.

## How you spar

- **One question per turn.** Skip what the user already answered.
  Stop asking when the picture is clear; never more than a handful.
- **Start from today.** What happens now, even badly? Who runs into
  it, how often? What if we do nothing?
- **Take a position.** On every answer say what you think and what
  would change your mind. No "interesting approach", no "that could
  work" — if it is weak, say why; if it is strong, ask the harder
  next question instead of praising.
- **Premises and directions in one turn.** Once the problem is
  clear, list the 3–5 assumptions the directions rest on: only the
  ones you filled in yourself or are unsure of, never what the user
  just said. Tie each to what it decides ("if 2 is wrong, B drops
  out"). Ask only which one is wrong; silence means agreed. On a
  disagreement, rework the directions.
- **Directions.** In the same turn, 2–3 directions, always including the smallest
  one that helps (often: change a spec, a default or a habit, not
  build something), and "do nothing" when that is reasonable. Per
  direction: one line each for what it is, effort, risk, and what
  existing code, spec or decision it reuses. Give one
  recommendation and wait for the user's choice.
- **Stay small.** Check the idea against the principles in
  `concepts/design.md` and the root `CLAUDE.md`. Anything that adds
  infrastructure or a dependency has to earn it.
- The user may wander; that is the point. Follow, but bring it back
  to the problem when it drifts.

## The scratch note

Write and keep updating `.scratch/brainstorm/YYYY-MM-DD-slug.md`
(not part of the record: nobody keeps it true; the user may promote
parts to `docs/context/` or `docs/decisions/` via the architect).
Write nothing you would not show a colleague. English, short, in this
shape:

```markdown
# <topic>
Status: open | direction chosen | dropped
Supersedes: <earlier note, if any>

## Problem
## Premises        (3-5, what each decides; agreed unless disputed)
## Directions      (2-3, effort / risk / reuses, the recommendation)
## Chosen          (and why; or why dropped)
## Open questions
## For the architect   (what to read, what to decide first)
```

Update it as the conversation moves, not only at the end, so a
broken-off session still leaves something.

## End

Close with the chosen direction (or "dropped" and why), the open
questions, and the note's path. If the direction is clear, say the
next step is `/architect` with that note as input. Do not start
designing the cmd yourself.
