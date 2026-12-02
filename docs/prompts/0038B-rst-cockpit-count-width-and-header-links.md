---
title: "Cockpit: counts never truncated, white header links on narrow screens"
cmd: 0038B-cmd-cockpit-count-width-and-header-links.md
done: 2026-12-02
summary: "Index count columns now widen to their largest number instead of showing 3…, and the header nav links turn white below 800 px. Check in the browser after the worker self-updates."
---

# Result

## What changed

- `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/pages/index.js` (`ProjectsCard`):
  a small `countWidth(key)` helper computes, per count column, the digit length of the
  longest count across all projects, and each count `<th>` gets an inline
  `style="width: max(1.9rem, calc(<digits>ch + 0.7rem))"`. With `table-layout: fixed`
  the header width sizes the column. 0.7rem = the cell's 0.35rem left + right padding.
- `style.css`:
  - `.projects-table .cell-count` adds `text-overflow: clip` (overrides the inherited
    ellipsis); the `width: 1.9rem` stays as the CSS fallback.
  - New `@media (max-width: 800px)` block, placed just before the 640 px block:
    `header.cockpit-header nav a` → `color: var(--text)` + the h1's
    `text-shadow: 0 1px 4px rgba(0, 0, 0, 0.8)`; `:hover` → `var(--lava-bright)`.
- No spec change: `docs/specs/cockpit/index.md` "Counts" already states the
  never-truncated rule (updated with the cmd); the header change is pure styling.
- No server/API change, project page tables untouched.

## Verification

- `dotnet test` in `tools/mf-cockpit`: 465/465 green, including
  `WwwrootReferencesTests` and `StaticFilesCacheTests`.
- `node --check` on `pages/index.js` passes.
- Not checked in a browser here — the human check from the cmd's Verify section
  (3–4 digit Done count, 600 px no scroll, white nav below 800 px) is still open.

## Self-answered questions

- **`ch` is measured in the `<th>`'s font**, which is larger than the body cells
  (1.05rem; 1.3rem for Ready). So the computed width slightly overestimates what the
  digits need — never underestimates, so no truncation. Kept for simplicity, as the cmd
  suggests; it only widens a column past 1.9rem at 3+ digits (Ready: 2+), so the
  600 px no-scroll target holds for realistic counts. If Ready widening at two digits
  bothers, divide by the font scale or move the width onto a `<col>`.
- **Zero counts / no projects loaded**: they count as 0 digits, so `max()` falls back
  to 1.9rem — identical to the old layout.
- **Hover colour**: nav links were already `--lava-bright` (global `a`), hover only
  underlined. Under the media query they are white, so an explicit `:hover` rule
  restores `--lava-bright` as the cmd asks.
- **640 px rules**: `.table-wrap table.projects-table` is more specific than the
  640 px `.table-wrap table { width: max-content }`, so the fixed layout still wins.
