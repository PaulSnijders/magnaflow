---
title: "Cockpit: the release card no longer refetches on run events; release examples probe 127.0.0.1"
status: done
created: 2026-12-14
specs:
  - docs/specs/cockpit/index.md
  - docs/specs/concepts/release.md
attempts: 1
---

## Context

The review of 0054 found two things.

1. The release card refetches its endpoint on every SSE `run` event of
   its project, and every refetch probes all environments. Every write
   under `.magnaflow/run/` raises `run` (`ProjectWatcher.ClassifyMagnaflow`),
   including each line a keep_running service writes to its log. An
   environment that logs its `/health` request (or a warning on every
   503) therefore makes an open dashboard probe in a loop. `actions`
   events and the 15 s timer already cover everything the card shows.
2. On Windows a probe of `http://localhost:<port>` against a server that
   listens on IPv4 only (`--urls http://0.0.0.0:…`, as the-thing's
   environments do) flipped between reachable and `timeout` on
   successive requests; `127.0.0.1` was stable. The fix is the address
   in the config, not code.

The specs are edited ahead: `cockpit/index.md` "Live updates" (the card
listens to `actions` only; the sentence about the list no longer names
`run`, which `index.js` has not listened to since 0038) and
`concepts/release.md` (examples and a note on `127.0.0.1`).

## Task

1. `wwwroot/assets/pages/index.js`: remove the `{ kind: "run",
   refetch: onReleaseEvent }` handler. The `actions` handler and the
   15 s timer stay as they are.
2. `tools/mf-spec/spec-kit/skills/magnaflow/config.md`, the `release`
   section: the example `url`s become `http://127.0.0.1:<port>`, plus
   the one-line reason from `concepts/release.md#the-section`. Then run
   `docs/prompts/0002-update-spec-system.md` on this repo and rebuild
   `tools/mf-spec/spec-kit.zip` as the root `CLAUDE.md` says, in the
   same commit.
3. `tools/mf-cockpit/README.md`: if its release paragraph names `run`
   events or a `localhost` url, align it.

## Must not change

- The endpoint, the probe and its timeout, and every other handler on
  the dashboard.
- The project page and its `run` handling.

## Verify

- `grep` shows no `kind: "run"` handler left in `index.js`.
- The cockpit solution builds and its tests are green.
- `node scripts/spec_lint.mjs` green; the installed kit copies match
  the master.
