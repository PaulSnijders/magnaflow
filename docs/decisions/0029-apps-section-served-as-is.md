---
date: 2026-12-14
topic: config, cockpit, apps
status: accepted
---

# 0029 — A project's `apps:` section is served as-is, for an app that serves that project

Builds on 0012-one-machine-config.md (two config axes) and the release
endpoint (concepts/release.md), both unchanged.

## Situation

The Thing, an app built with MagnaFlow, reaches its chat, board and
release chain only through the cockpit and Magnaboard. It is to serve
other repositories too: one instance of the app per *target* project
on the same machine (the-thing's decisions 0011 and 0012). Each target
then has settings that only that app understands: which board column
is which phase, which column rings which action, which profiles and
which boundary mode. They belong to the target, in its git, beside
`release:`. Today the app keeps them in its own `appsettings.json`, so
a target's settings live outside the target.

## Options

1. **A `thething:` section that MagnaFlow knows**, validated and served
   by the cockpit.
2. **The app reads the target's `config.yml` from disk**, through a path
   in its own settings.
3. **A reserved key `apps:`** that every tool ignores and the cockpit
   serves untouched: `GET /api/projects/{name}/apps/{key}` returns
   `apps.<key>` as JSON, 404 when absent.

## Measurement

- Option 1 makes MagnaFlow know a board and one app's process, against
  the decoupling rule in concepts/design.md. Every change to the app's
  settings would need a MagnaFlow release.
- Option 2 adds a machine path to every instance and duplicates the
  cockpit's project registry; the app would parse a file whose shape
  MagnaFlow owns.
- Option 3 is the pattern of the release endpoint's `health.body`:
  MagnaFlow passes through what it does not read. It needs no knowledge
  of the content, and a second app can claim its own key.

## Choice

Option 3. `apps:` is a known top-level key for every tool (no warning in
the config editor), its content is never validated beyond being a
mapping of mappings, and the cockpit serves one key per request, read
fresh from the project's `config.yml`. No secrets go in it: it is in
git, so a board key stays in the app's own machine-local settings.
