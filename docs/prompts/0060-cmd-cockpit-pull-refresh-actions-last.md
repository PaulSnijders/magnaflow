---
title: "Cockpit project page: Pull refreshes the branch list; Actions card back to the bottom"
status: done
created: 2026-12-17
specs:
  - docs/specs/cockpit/project.md
attempts: 1
---

## Context

Two small changes on `project.html`. The spec is edited ahead and is
the contract: `docs/specs/cockpit/project.md` (intro, `## Git` → Pull,
`## Actions`). Where this cmd and the spec differ, the spec wins.

1. After **Pull** (or **Sync**) the Git card reloads only `loadGit()`,
   so the header and the commit list are fresh (the endpoint invalidates
   the git TtlCache), but the branch select is not. A pull fetches, so a
   branch that is new on the remote is already in `refs/remotes/` — it
   just never reaches the select until a page reload or ↻.
2. The Actions card was moved up beside the Run card (the `.run-actions`
   grid). The product owner wants it back as the last card of the page,
   below the Watcher, full width.

## Task

All in `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/`.

1. **Pull refresh** (`pages/project.js`, `GitCard`'s `pull`): after
   the POST, success or failure, refetch the way `doSwitch` does:
   `Promise.all([loadGit(), loadBranches(false), loadLane(), refreshSummary(), loadRun()])`.
   Put it in a place that also runs when the POST throws (a refused
   pull also fetched), and swallow errors of the refetch itself as
   `doSwitch`'s failure path does, so the pull's own result line is
   never replaced by a refetch error. `loadBranches(false)` — no second
   fetch; the pull already fetched.
2. **Actions last** (`pages/project.js`, `Page`): remove the
   `<div class="run-actions">` wrapper; render `RunCard` where the
   wrapper was and `ActionsCard` as the last child of `<main>`, after
   `WatchCard`. Update the comment above `Page` to the new order.
3. **CSS** (`style.css`): remove the `.run-actions` rules and their
   comment block; nothing else uses them.

## Must not change

- The endpoints, the git cache, Pull/Sync semantics and guards.
- ↻ stays the only control that fetches explicitly.
- The Actions and Run cards' own content and behaviour.

## Verify

- `dotnet test` for `tools/mf-cockpit` stays green (no test covers the
  layout; do not add a browser test for this).
- Human, after the rollout: on a project page, create a branch on the
  remote, press Pull → the new branch is in the select without a reload
  and can be switched to; the commit list shows pulled commits. The
  Actions card is the last card, full width, below the Watcher; Run is
  full width directly under the action row; keyboard rows follow the
  visual order.
