---
title: "Cockpit project page: Pull refreshes the branch list; Actions card back to the bottom"
cmd: 0060-cmd-cockpit-pull-refresh-actions-last.md
done: 2026-12-17
summary: After Pull or Sync the project page now also reloads the branch list, lane, summary and Run card, and the Actions card is back as the last full-width card below the Watcher. Nothing to do beyond the manual check after rollout.
---

# Result

## What changed

All in `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/`:

- `pages/project.js`, `GitCard`'s `pull`: the lone `await loadGit()` on the
  success path is gone. The `finally` block now runs
  `Promise.all([loadGit(), loadBranches(false), loadLane(), refreshSummary(), loadRun()]).catch(() => {})`
  before `setPulling(null)`, so it runs on success, on a refused pull/sync and
  when the POST throws. The result line is set before the refetch, and refetch
  errors are swallowed, so it is never overwritten.
- `pages/project.js`, `Page`: the `<div class="run-actions">` wrapper is gone.
  `RunCard` sits directly after `CheckNow`, and `ActionsCard` is the last child
  of `<main>`, after `WatchCard`. I rewrote the comment above `Page` for the new
  order.
- `style.css`: removed the `.run-actions` comment block and its rules. Only the
  stale `bin/` build outputs still mention the class.

The spec (`docs/specs/cockpit/project.md`) was edited ahead and already
describes this, so I didn't change it.

## Decisions while implementing

- The Pull/Sync button stays disabled ("Pull…"/"Sync…") until the refetch
  finishes, because `setPulling(null)` comes after the awaited refetch. Its
  guards (dirty, ahead/behind) are therefore computed from fresh git data and
  not from the state before the pull.
- I left `doSwitch` as it is (it doesn't refetch the Run card). That's outside
  this cmd's scope.

## Verification

- `dotnet test tools/mf-cockpit`: 822 passed, 0 failed.
- Not exercised in a browser. The human check after rollout from the cmd still
  applies: a new remote branch should appear in the select after Pull, and the
  Actions card should be last.

## Self-answered questions

- Where should the refetch go so it also runs when the POST throws? In
  `finally`, wrapped in `.catch(() => {})`.
- Does the keyboard order need code changes? No. `keynav.js` collects rows in
  DOM order (`querySelectorAll`), so moving `ActionsCard` in the DOM is enough.
- Does the spec need an edit? No. It was edited ahead and matches the
  implementation.
