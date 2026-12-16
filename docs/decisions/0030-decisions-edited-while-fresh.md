---
date: 2026-12-16
topic: specs, mf-spec, genres, decisions
status: accepted
---

# 0030 — Decisions are edited while fresh, superseded once they have history

Supersedes one part of 0016-genres-and-gate.md: "You never update a
decision — you write a new one that supersedes it." The rest of 0016
stands.

## Situation

Since 0016 a decision was frozen: a changed mind meant a new file that
supersedes the old one. Of the 29 decisions in this repo three were
superseded. Two (0019 by 0026, 0006 by 0028) came about two months
later, after code had been built on them, and replaced one part each —
the successor there is worth reading. The third (0023 by 0024) came one
day later, after the first real use: two files of together ~700 words,
half of them a choice that never held, and every reader of 0024 sent
through 0023 first. Other projects on the kit show the same: decisions
get adjusted soon after they are written, and the rule either produced
such pairs or was quietly ignored.

## Options

1. **Keep frozen.** Every change of mind is a successor.
2. **Mutable like a spec.** Always edit in place; git is the history.
3. **Edit while fresh, supersede once it has history.** In place until
   real work has leaned on the choice for a while; then a reversal is a
   successor.

## Measurement

- What a reader needs is the choice that holds and why. A reversal the
  next day carries no lesson; a reversal after two months of work does.
- Git already keeps every earlier text, so editing loses nothing that
  frozen kept — except visibility, which only matters once the choice
  has had consequences.
- Option 2 loses that visibility exactly where it matters: a concept's
  `Why:` line would silently point at a different argument than the one
  the code was built on.

## Choice

Option 3, judged by the writer, no fixed period: weeks, shipped code or
other records building on it mean history. Kit 1.7 carries the rule
(the decisions README, the genre table, `docs/CLAUDE.md`). 0023 was
folded into 0024 under it.
