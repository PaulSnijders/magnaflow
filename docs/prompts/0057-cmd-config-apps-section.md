---
title: "Config: a reserved apps: section, served as-is by the cockpit"
status: ready
created: 2026-12-14
specs:
  - docs/specs/concepts/machine-config.md
  - docs/specs/cockpit/config.md
attempts: 0
---

## Context

Decision `docs/decisions/0029-apps-section-served-as-is.md`: an app that
serves a project (The Thing, one instance per target repository) keeps
its per-project settings in that project's git, in `.magnaflow/config.yml`
under a reserved key `apps:`. MagnaFlow never interprets it: every tool
ignores it, the cockpit serves one `apps.<key>` untouched. Same pattern
as the release endpoint passing the `/health` body through.

The specs are edited ahead and are the contract for this run:

- `docs/specs/concepts/machine-config.md`: the `apps:` line in the
  example, the `apps` row of the per-tool table, and the new section
  `### Apps {#apps}` (endpoint, status table, scalar rules).
- `docs/specs/cockpit/config.md`: `apps` in the list of known keys of
  the unknown-key warning.

Read `#apps` before you start; where this cmd and the spec differ, the
spec wins.

## Task

1. **Known key.** `ProjectConfigReader.KnownTopLevelKeys`
   (`tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/ProjectConfigReader.cs`)
   gets `apps`. Add a case to `ProjectConfigReaderTests`: a file with an
   `apps:` section validates with no warning.
2. **Other tools unchanged.** mf-worker
   (`tools/worker-controller/src/MagnaFlow.WorkerController/Config/ProjectConfig.cs`)
   and mf-run (`tools/mf-run/src/MagnaFlow.MfRun/Config/RunConfig.cs`)
   already deserialize with `IgnoreUnmatchedProperties`, so this should
   need no code change. Prove it with one test in each solution: a
   `config.yml` with an `apps:` section of nested mappings, sequences and
   booleans loads exactly as the same file without it (no exit 2, no
   warning, same values). If either does fail, fix it there and say so in
   the rst.
3. **Endpoint.** `GET /api/projects/{name}/apps/{key}` in a new
   `tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/AppsEndpoints.cs`
   (`MapAppsApi`), mapped in `Program.cs` next to `MapReleaseApi()`.
   Statuses and bodies exactly as the table in `machine-config.md#apps`:
   - Unknown project → bare 404 via `ProjectResolver.Find`, as
     `ReleaseEndpoints`.
   - `key` not matching `^[a-z0-9][a-z0-9-]*$` → 400 `{ "error": … }`.
   - Read `.magnaflow/config.yml` fresh on every request with
     YamlDotNet's `YamlStream` (RepresentationModel; already a
     dependency). No cache, nothing kept between requests.
   - No file, no `apps`, no `apps.<key>`, or either with an empty/null
     value → 404 `{ "error": "no apps.<key>" }` (the real key in the text).
   - YAML parse error, a root that is not a mapping, `apps` or
     `apps.<key>` not a mapping, or a mapping key that is not a scalar
     → 422 `{ "error": "<short reason>" }`.
   - Otherwise 200 with `apps.<key>` converted to JSON.
   Put the conversion in its own small static class (e.g.
   `Config/YamlToJson.cs`, building a `System.Text.Json.Nodes.JsonNode`)
   so it is unit-testable without HTTP. Rules from the spec:
   - Typing only for `ScalarStyle.Plain` scalars; every other style
     (single/double quoted, literal, folded) → string.
   - Plain: `true|True|TRUE|false|False|FALSE` → bool;
     `null|Null|NULL|~` or empty → null; integers
     `[-+]?[0-9]+`, `0o[0-7]+`, `0x[0-9a-fA-F]+` → number (64-bit;
     out of range → string); floats
     `[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?` → number;
     `.inf`, `.nan` and anything else → string.
   - Explicit tags are ignored. Aliases: `YamlStream` resolves them to
     the anchored node; that is enough.
   - Keys are their scalar text; key order is kept.
4. **Tests** (xUnit, cockpit tests): a `AppsApiIntegrationTests.cs`
   modelled on `ReleaseApiIntegrationTests.cs` covering every row of the
   status table (404 unknown project, 400 bad key such as `Thing` and
   `-x`, 404 no file / no `apps` / no key / empty key, 422 broken YAML /
   `apps: [a]` / `apps: { thething: 3 }`, 200), and that a second key
   under `apps:` is not in the body. Unit tests on the conversion: each
   scalar rule (`"true"` and `'1'` stay strings, `True` is a boolean,
   `0x1F` is 31, `1e3` a number, `~` null, `.inf` a string, a 20-digit
   integer a string), nesting of maps in lists in maps, and that a change
   to the file between two requests shows in the second (fresh read).
5. **Spec bookkeeping.** Add `AppsEndpoints.cs` (and the conversion
   class) to the `Code:` line of `machine-config.md`; add whatever the
   implementation had to decide to `#apps` in the same commit.
6. **Kit.** `tools/mf-spec/spec-kit/skills/magnaflow/config.md`: one
   short paragraph on `apps:` (after the `release` section): reserved
   for apps that serve the project, ignored by every MagnaFlow tool,
   served by `GET /api/projects/<name>/apps/<key>`, no secrets. Add
   `apps: {...}` to the overview block at the top of that file. Then run
   `0002-update-spec-system.md` on this repo so the installed copy
   `.claude/skills/magnaflow/config.md` matches, and rebuild
   `tools/mf-spec/spec-kit.zip` in the same commit (root `CLAUDE.md`,
   Dogfooding).

## Must not change

- The release endpoint, the config editor's other behaviour, every other
  tool's config handling.
- No validation of what is inside `apps.<key>`: that belongs to the app.
- No write endpoint for `apps:`; editing happens in the config editor or
  in git.
- No new NuGet dependency (YamlDotNet and System.Text.Json are there).

## Verify

- `node scripts/spec_lint.mjs` green; the cockpit, worker-controller and
  mf-run solutions build and their tests are green.
- By the human, after the self-update rolled out (the run installs
  nothing): add an `apps.thething` section to the-thing's
  `.magnaflow/config.yml` on the machine;
  `curl http://localhost:5210/api/projects/the-thing/apps/thething`
  returns it as JSON with booleans as booleans; `.../apps/nope` gives
  404; the config editor shows no unknown-key warning; a worker run on
  the-thing is unaffected.

## Not in scope

- The Thing reading the section: a cmd in the-thing, after this one.
- Secrets in `apps:`: never; they stay in the app's machine-local
  settings.
