---
title: "Config: a reserved apps: section, served as-is by the cockpit"
cmd: 0057-cmd-config-apps-section.md
done: 2026-12-14
summary: "The cockpit now serves apps.<key> of a project's config.yml at GET /api/projects/<name>/apps/<key>, and apps: no longer warns in the config editor; worker and mf-run needed no change. After the self-update, do the curl check on the-thing from the cmd's Verify."
---

# 0057 — rst

## What was done

- **Known key.** `apps` was added to `ProjectConfigReader.KnownTopLevelKeys`.
  The new test `Validate_AppsIsAKnownTopLevelKey` checks it.
- **Other tools.** No code change was needed in either tool. Each got one
  test that loads the same `config.yml` with and without a nested `apps:`
  section and compares the two results serialized to JSON:
  - worker-controller: `ProjectConfigTests.Load_IgnoresAnAppsSection_SameConfigAsWithoutIt`, which also covers build, test with a path-scoped entry, defaults, agent, run and hooks;
  - mf-run: `RunConfigTests.AnAppsSectionIsIgnored_SameConfigAsWithoutIt`.

  Both pass on the existing `IgnoreUnmatchedProperties`.
- **Conversion.** `tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/YamlToJson.cs`
  converts a `YamlNode` to a `JsonNode`.
  - Only `ScalarStyle.Plain` scalars get a type; the cmd's regexes decide which type.
  - It throws `YamlToJsonException` for a key that is not a scalar, and for a duplicate key (that one can't happen after YamlDotNet's own check).
  - `ConvertScalar` is public: the endpoint reuses it for its "is this a plain null" check.
- **Endpoint.** `tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/AppsEndpoints.cs`
  (`MapAppsApi`) is mapped in `Program.cs` right after `MapReleaseApi()`.
  - The check order is: project, then key pattern, then `AppsEndpoints.Read(configPath, key)`.
  - `Read` loads the file fresh every time with `YamlStream`.
  - A 200 is the JSON text, `Content-Type: application/json`.
  - A 404 or 422 is `{ "error": … }`.
- **Tests.**
  - `AppsApiIntegrationTests.cs` covers:
    - every row of the status table, with several cases per row;
    - that a second key under `apps:` is never in the body;
    - the fresh read: the file is changed between two requests on the same factory.
  - `YamlToJsonTests.cs` covers:
    - every scalar rule;
    - block scalars, tags, aliases and key order;
    - maps inside lists inside maps;
    - a key that is not a scalar.
  - Full suites pass: cockpit 802, worker-controller 427, mf-run 106. `spec_lint` reports 0 problems.
- **Spec.** In `machine-config.md`:
  - the `Code:` line gains `AppsEndpoints.cs` and `YamlToJson.cs`;
  - `#apps` gains an "Edge cases, as implemented" list with the decisions below.
- **Kit.** `spec-kit/skills/magnaflow/config.md`:
  - gains an `## apps` section after `release`;
  - gains `apps: {...}` in the overview block, plus `release: {...}`, which was missing there.

  The update prompt 0002 was followed for this repo:
  - every other installed system file, and the managed CLAUDE.md section, already matched the master;
  - `.claude/skills/magnaflow/` was overwritten from the master;
  - `spec-kit.zip` was rebuilt with the documented `git archive` command. That command stages `tools/mf-spec/spec-kit` with `git add`; nothing was committed.

## Notes for the next session

- Duplicate keys: YamlDotNet's `YamlStream.Load` rejects them, and a test
  confirms the endpoint answers 422. The endpoint catches both
  `YamlException` and `ArgumentException` for this, because the exception
  type differs between YamlDotNet versions.
- An I/O error while reading the file is not caught, so it is a 500. That
  case isn't in the spec's table.
- Nothing was verified on the live machine: that step is the human's curl
  check after the self-update.

## Self-answered questions

These are all also written into `machine-config.md#apps`.

- **An empty file, or one with only comments?** 404 `no apps.<key>`, the
  same as having no file.
- **What counts as "empty"?** A plain null: no value, `~` or `null`. A
  quoted `""` is a string, so it is "not a mapping" (422).
- **An empty mapping?** `thething: {}` is 200 with `{}`, because it is a
  mapping and not "no value". `apps: {}` is 404, because the key is absent.
- **Duplicate key, or a key that is not a scalar?** 422 for both. A key
  that is not a scalar gives 422 at any depth inside `apps.<key>`.
- **The 422 error text?**
  - Bad YAML: `config.yml is not valid YAML (line L, column C)`, without the parser message, to keep it short.
  - Wrong shape: `<path> is not a mapping`.
- **A file with several YAML documents?** Only the first one counts.
- **Number forms?**
  - Integers are emitted as `long` and floats as `double`, so `1e3` comes out as `1000`.
  - `+5` is 5 and `007` is 7.
  - `1e999` (overflow), a hex or octal value above `long.MaxValue`, and `-0x1F` (no match for the hex regex) stay strings.
- **A tag on a plain scalar?** Ignored, as the spec says, so `!!str 1` is
  the number 1.
- **The 400 body?** `invalid app key '<key>': use [a-z0-9][a-z0-9-]*`.
- **Beyond the cmd:** `release: {...}` was added to the kit overview block
  next to `apps: {...}`, because the overview didn't mention `release` at all.
