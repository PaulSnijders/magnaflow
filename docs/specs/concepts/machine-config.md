# Technical

MagnaFlow config has exactly two axes, and a value belongs to exactly
one of them:

| Axis | File | Lives | Holds |
|---|---|---|---|
| per machine | `magnaflow.yml` | outside git | daemon settings, machine paths, which projects this machine shows |
| per project | `.magnaflow/config.yml` | in the project's git | how to build, test and run *this* project, for any machine |

Machine-specific values (`git_sync`, `notify_command`, the cockpit's
`projects:` paths, tool binary paths) never go into a project's git.
Project values never go into `magnaflow.yml`. Every tool has its own
loader. There is no shared config library. That follows the standing
decoupling rule, see [design](design.md#i-small-deterministic-composable-tools).

## Machine: `magnaflow.yml`

One file per machine, one top-level section per daemon:

```yaml
watch:     # mf-watch, see ../watch/mf-watch.md#config-watch
  git_sync: false
cockpit:   # mf-cockpit
  port: 5210
  bind: localhost
  projects:
    - name: my-project       # unique; the {name} in every /api/projects/{name} route
      path: C:/GIT/my-project
  chat: { enabled: true, command: claude, args: [], timeout_minutes: 5 }
  run: { command: mf-run, timeout_seconds: 60 }
  watch: { command: mf-watch }   # Windows watch toggle only
  worker: { command: mf-worker } # the command page's Reset to ready (`recover`)
  new_project: { root: ..., spec_kit: ..., templates: [...] }
```

- Each tool reads only its own section and ignores every other key. A
  future tool claims a new section without touching the others.
- Every field has a default. No file at all is valid and means all
  defaults.
- mf-worker and mf-run have no machine config.
- Paths are taken literally. `~` is **not** expanded, so write
  paths out in full. Cockpit directory paths are made absolute against
  the cockpit's working directory. Command values stay as written, so a
  bare name resolves via `PATH`.

### Lookup order {#lookup-order}

Each daemon resolves its file independently. The first hit wins:

1. `--config <path>`. The cockpit also accepts `MF_COCKPIT_CONFIG`, as a
   test seam. An explicit path is authoritative: if it does not exist,
   the result is all defaults, never a further lookup.
2. `magnaflow.yml` next to the binary.
3. The user config dir: `%APPDATA%\MagnaFlow\magnaflow.yml` on Windows,
   `~/.config/magnaflow/magnaflow.yml` elsewhere. This is where the
   installers put it, see [machine install](machine-install.md).
4. The tool's legacy file next to the binary (below).

The cockpit shows the path it actually used in `GET /api/config`, so
"why is it running the default?" can be answered from the dashboard.

### Legacy file names {#legacy-file-names}

Before the merge, each daemon had its own flat file: `mf-watch.yml` or
`mf-cockpit.yml`, fields at the root and no section. They still work and
behave the same, with a one-line deprecation notice on stderr (mf-watch
also writes it to its log):

- Found by step 4 of the lookup: always read as flat, always noticed.
- Any other file: a top-level `watch:` / `cockpit:` key means sectioned.
  Without it, recognizable root-level fields are read as flat, with the
  notice. A file is never refused just for having the old shape.

The cockpit build still copies a flat `mf-cockpit.yml` next to its
binary. Both installers delete it from the install. A dev build run from
`bin/` without any `magnaflow.yml` therefore runs on the legacy file.

### Cockpit writes ("Add project" / remove)

The cockpit is the only tool that writes `magnaflow.yml`.
`MagnaflowYmlAppender` adds or removes exactly one `cockpit: projects:`
entry as a narrow text edit. It never parses and regenerates the file,
so comments, ordering and hand formatting survive. Rules:

- A legacy `mf-cockpit.yml` is refused: merge it first. The deprecation
  path grows no new features.
- A `magnaflow.yml` with cockpit fields flat at the root (no `cockpit:`
  key) is refused on Add project: a new `cockpit:` section would hide
  them. The message says to move them under `cockpit:`; nothing is
  migrated automatically. Another tool's root section (`watch:`) is not
  a cockpit field.
- An existing file is edited where the lookup found it. When no file
  was found, a new one is created in the user config dir, never next to
  the binary, which may not be writable.
- The new entry is written as `- name:` / `path:` with forward slashes.
  Indentation follows the existing structure. It handles four shapes: a
  block list, an inline `projects: []`, a `cockpit:` section without
  `projects:`, and no `cockpit:` section at all.
- A `.bak` copy is written first. Then the file is re-parsed and
  verified: on append the new entry round-trips and every previously
  listed project is still read; on removal the entry is gone and every
  other entry survived. On any failure the original is restored.
  Callers serialize writes with one lock.

## Project: `.magnaflow/config.yml`

Committed with the project, identical on every machine. One file, with
sections owned by different readers:

```yaml
build:
  command: dotnet build        # or commands: [..] — exactly one form
test:                          # optional: absent = no test gate
  commands:
    - dotnet test              # a string: always runs
    - run: npm --prefix web test
      paths: [web/]            # path-scoped: only when the cmd touched web/
defaults:
  max_attempts: 3
  command_timeout_minutes: 30  # each build/test command
  agent_timeout_minutes: 30    # each agent invocation; default command_timeout_minutes
agent:
  command: claude
  args: []
  profiles:                    # optional, see agent-profiles.md
    chat:
      access: read
run:
  command: mf-run              # how the worker invokes mf-run
  services: [...]              # mf-run's service list
  stable:                      # optional, mf-run's stable instance
    after_promote: scripts/hooks/after-promote   # optional hook
hooks:                         # optional
  after_run: scripts/hooks/after-run
  timeout_minutes: 5           # default 5
release:                       # optional, see release.md
  environments: [...]
  steps: [...]
apps:                          # optional, see below: one key per app, never read by MagnaFlow
  thething: {...}
```

| Section | mf-worker | mf-run | mf-cockpit |
|---|---|---|---|
| `build` | required: exactly one of `command` / `commands` (non-empty); a `commands:` entry is a string or a path-scoped mapping, see below | ignored | summary card (`<run> (paths: …)` for a mapping) |
| `test` | optional; only an absent key means no test gate. A `test:` key that is present in any form (`commands: []`, a blank `command`, a bare `test:`, `test: null`, `test: {}`) follows the `build` rule and is malformed with the same "missing required field(s)" message | ignored | summary card |
| `defaults` | `max_attempts`, `command_timeout_minutes`, `agent_timeout_minutes` (at least 1, else malformed: "invalid value") | ignored | `max_attempts` in summary |
| `agent` | `command`, `args` | ignored | ignored |
| `agent.profiles` | validated as a whole, an invalid profile makes the file malformed ("invalid value", naming `agent.profiles.<name>.<key>`); used by a prompt action with `profile:` | ignored | the `chat` profile for the chat; profile names for the Actions card |
| `run.command` | the mf-run executable | ignored | ignored |
| `run.services` | only "any services?": decides whether mf-run is spawned at all | full list, validated, see [mf-run](../run/mf-run.md#config) | service names for the Run card |
| `run.stable` | only "is it there?": decides whether `mf-run promote` is spawned | the whole block, validated, including the `after_promote` hook it runs after a successful promote, see [mf-run](../run/mf-run.md#stable-instance) | the stable row of the Run card |
| `hooks` | `after_run` and `timeout_minutes`, see below | ignored | ignored (a known key: no warning in the config editor) |
| `release` | ignored | ignored | the release card on the dashboard and its endpoint, validated per item, see [release](release.md) |
| `apps` | ignored | ignored | served as-is, one key per request, by the endpoint below; never validated beyond its shape (a known key: no warning in the config editor) |

### Hooks {#hooks}

A hook is a script of the project that a tool runs at a fixed moment. It
is how a project lets something of its own (a board, a chat channel)
follow the lane, without MagnaFlow knowing about it. There are two, each
owned by the tool that runs it:

| Key | Run by | When | argv |
|---|---|---|---|
| `hooks.after_run` | mf-worker | after the outcome commit of a run that ended `done`, `aborted` or `questions` | `<command id> <status>` |
| `run.stable.after_promote` | mf-run | after a successful promote | `<sha>` |

- Both run in the project root and resolve against it, extensionless
  per OS (`.cmd`, `.bat`, `.exe` on Windows, `.sh` elsewhere).
- Neither ever changes an outcome: a failing hook is a warning in the
  rst ([worker run](worker-run.md#after-run-hook)) or a message on the
  stable state ([mf-run](../run/mf-run.md#stable-instance)).
- `hooks.timeout_minutes` (default 5, at least 1, else malformed:
  "invalid value") limits `after_run` only. `after_promote` runs under
  `run.stable.timeout_minutes`.
- A missing `after_run` script is refused per run (exit 2, before the
  claim); `mf-worker status` and actions do not look at it. A missing
  `after_promote` script fails mf-run's validation (exit 2 on every
  verb).
- There are no hooks before a run, per phase or for actions.

### Apps {#apps}

An app that serves a project (The Thing, one instance per target
repository) keeps its settings for that project in the project's git,
under `apps.<key>`. MagnaFlow never interprets them: mf-worker and
mf-run ignore the section, the cockpit only passes one key through.
No secrets go in it: it is in git, so a key or token stays in the app's
own machine-local settings.

```yaml
apps:
  thething:
    grens: standaard
    bells: { Beoordelen: gate-pm, Plan: gate-plan }
    gates: { pm: true, tech: true }
```

`GET /api/projects/{name}/apps/{key}` returns `apps.<key>` as JSON
(no auth of its own, as for every cockpit endpoint). The cockpit reads
`config.yml` fresh on every request and keeps nothing between requests.
There is no write endpoint: the section is edited in the config editor
or in git.

| Case | Status | Body |
|---|---|---|
| unknown project | 404 | none (as the release endpoint) |
| `key` does not match `[a-z0-9][a-z0-9-]*` | 400 | `{ "error": … }` |
| no `config.yml`, no `apps:`, no `apps.<key>`, or either is empty (`apps:` / `thething:` with no value) | 404 | `{ "error": "no apps.<key>" }` |
| the file does not parse as YAML; its root, `apps` or `apps.<key>` is not a mapping | 422 | `{ "error": … }`, short |
| otherwise | 200 | `apps.<key>` as a JSON object; other keys under `apps:` are never returned |

The JSON follows the YAML 1.2 core schema, so an app gets the types it
wrote:

- Mappings become objects and sequences arrays, at any depth. Keys are
  their text, always strings.
- Only a plain (unquoted) scalar is typed: `true`/`false` (also
  `True`, `TRUE`, …) become booleans; `null`, `~` or nothing become
  null; integers (decimal, `0x…`, `0o…`) and floats (`1.5`, `1e3`)
  become numbers.
- Everything else is a string: every quoted or block scalar (`"true"`
  stays the string `"true"`), `.inf`/`.nan` (JSON has no such number),
  and an integer too large for a 64-bit number.
- Aliases are followed; explicit tags (`!!str`, `!foo`) are ignored, so
  the rules above decide.

What is inside `apps.<key>` belongs to the app: the cockpit never
checks it beyond being a mapping.

Edge cases, as implemented:

- An empty file, or one with only comments, is "no `config.yml`"
  (404). "Empty" means a plain null (`apps:`, `~`, `null`); a quoted
  `""` is a string and so not a mapping (422). An empty mapping is
  not empty: `apps: {}` has no key (404), `thething: {}` is `{}` (200).
- 422 also covers a duplicate key anywhere in the file and a key that
  is not a scalar anywhere inside `apps.<key>`. Its error is
  `config.yml is not valid YAML (line L, column C)` without the
  parser's own message, or `<path> is not a mapping`.
- Only the first YAML document of the file counts.
- An integer becomes a 64-bit JSON integer, a float a double: `1e3`
  is `1000`, `+5` is `5`, `007` is `7`. A float that overflows
  (`1e999`), a hex or octal value above the 64-bit maximum and a
  signed hex value (`-0x1F`) stay strings. An explicit tag on a plain
  scalar is ignored, so `!!str 1` is the number `1`.

Why: decisions/0029-apps-section-served-as-is.md

### Path-scoped commands

A `commands:` entry of `build` or `test` is either a string (always
runs, as before) or a mapping:

```yaml
build:
  commands:
    - node more/cmd/mf-klaas-backend.js build    # no paths: always runs
    - run: npm --prefix topo run build
      paths: [topo/]
test:
  commands:
    - run: node more/cmd/mf-klaas-backend.js test
      paths: [klaas-backend/, more/cmd/mf-klaas-backend.js]
```

- `run` is required; `paths` is a non-empty list of repo-relative
  prefixes. No globs.
- A path ending in `/` is a folder and matches everything below it. A
  path without it matches that exact file, or that name as a folder:
  `topo` matches `topo/a.ts` but never `topology.md`.
- `\` is read as `/`, and a leading `./` is dropped.
- The single `command:` form stays a plain string. Actions
  (`actions.yml`) have no `paths`.
- **Invalid, exit 2** with `<file> has an invalid value: <entry>: …`,
  where the entry is named like `build.commands[2]` (counted from 1):
  - a missing or blank `run`;
  - a missing or empty `paths`, or one that is not a list;
  - an absolute path (`/…`, `C:…`) or a `..` segment;
  - any key other than `run` and `paths`, so a typo such as `path:`
    never silently turns into "always runs".
- When the worker runs or skips such a command is in [worker
  run](worker-run.md#path-scoped-checks).
- **Older workers** read every entry as a string: a config with a
  mapping entry is a YAML error there (exit 2 on every run). Roll the
  worker out before committing the first mapping.

### Agent profiles

`agent.profiles` is a mapping of named profiles that say what an agent
may do: `access` (`read` or `write`), and optionally `instructions`,
`commands`, `args`, `timeout_minutes` and `files`. The keys, what MagnaFlow turns
them into and what that guarantees are in
[agent profiles](agent-profiles.md). The worker's own run never uses a
profile.

- A missing file is fatal for mf-worker. It means "no services" for
  mf-run and "no Run card" for the cockpit.
- Unknown top-level keys are ignored by every reader. The cockpit's
  config editor only warns about them, because the file is shared by
  tools with different vocabularies. The cockpit refuses only a YAML
  syntax error, plus a save that conflicts with a concurrent edit on
  disk.
- mf-watch never reads this file.
- `.magnaflow/actions.yml` is a second, optional project file, kept
  apart from this one: mf-watch reads it for schedules, mf-worker runs
  from it, the cockpit shows it. See [actions](actions.md).

DRAFT: generated from code, not human-reviewed.

Code: tools/worker-controller/src/MagnaFlow.WorkerController/Agents/AgentProfiles.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Agents/AgentProfiles.cs, tools/mf-watch/src/MagnaFlow.MfWatch/Config/WatchConfig.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/CockpitConfig.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/MagnaflowYmlAppender.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/ProjectConfigReader.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Config/ProjectConfig.cs, tools/worker-controller/src/MagnaFlow.WorkerController/Config/CheckCommand.cs, tools/mf-run/src/MagnaFlow.MfRun/Config/RunConfig.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Api/AppsEndpoints.cs, tools/mf-cockpit/src/MagnaFlow.MfCockpit/Config/YamlToJson.cs
Why: decisions/0012-one-machine-config.md, prompts/0037-cmd-worker-path-scoped-checks.md, decisions/0025-agent-profiles-per-project.md, prompts/0046-cmd-hooks-after-run-and-promote.md, decisions/0029-apps-section-served-as-is.md
