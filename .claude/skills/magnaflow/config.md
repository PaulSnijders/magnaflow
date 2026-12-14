# `.magnaflow/config.yml`

The project's MagnaFlow config. It is committed and identical on every
machine, so it never holds machine paths or settings such as `git_sync`,
which live in each machine's own `magnaflow.yml`. mf-worker requires the
file. mf-run and the cockpit read only their own parts, and mf-watch
never reads it. Unknown keys are ignored.

```yaml
build:
  command: dotnet build App.sln     # or commands: [..], exactly one form
test:                               # optional: absent = no test gate
  commands:
    - dotnet test App.sln
    - npm --prefix web test
defaults:
  max_attempts: 3                   # optional, default 3
  command_timeout_minutes: 30       # optional, default 30
  agent_timeout_minutes: 30         # optional, default command_timeout_minutes
agent:
  command: claude                   # optional, default claude
  args: ["--permission-mode", "bypassPermissions"]
  profiles: {...}                   # optional, below
run:
  services: [...]                   # optional, below
  stable: {...}                     # optional, below
hooks: {...}                        # optional, below
release: {...}                      # optional, below
apps: {...}                         # optional, below
```

## `build` and `test`

`build` is required; `test` is optional. Each takes exactly one of
`command` (one string) or `commands` (a non-empty list, run in order, the
first failure stops). After every implementation attempt the worker runs
build then test. Red means another attempt, up to `max_attempts`, and
then the cmd is aborted.

**Without `test:`** the worker runs only the build and a green build
passes, so the agent owns the tests: its prompt tells it to run them and
make them pass before it finishes. That suits a slow suite the agent runs
anyway (it can fix a red test in place, where the gate can only start a
new attempt). The project's `CLAUDE.md` should then say how to run the
tests. An empty `test:` (a bare key, `commands: []`, a blank `command`)
is an error, not "off": only leaving the key out switches the gate off.

**Path-scoped commands.** In a monorepo, a `commands:` entry can be a
mapping with `run:` and `paths:`. It then runs only when the cmd touched
a file under one of those repo-relative prefixes. A string entry still
always runs.

```yaml
build:
  commands:
    - node more/cmd/mf-klaas-backend.js build    # string: always runs
    - run: npm --prefix topo run build
      paths: [topo/]                             # only when the cmd touched topo/
test:
  commands:
    - run: node more/cmd/mf-klaas-backend.js test
      paths: [klaas-backend/, more/cmd/mf-klaas-backend.js]
```

- A trailing `/` means a folder. A path without one is that file (or
  that folder): `topo` never matches `topology.md`. There are no globs.
- "Touched" means everything that differs from the cmd's claim commit:
  the run's commits, uncommitted changes, and untracked files that are
  not ignored. A rename counts both paths. The cmd's own lane files
  don't count.
- A skipped command counts as passed. When every test command is
  skipped, the attempt passes (`tests: all skipped, no touched paths`).
  A change to `.magnaflow/config.yml` itself runs every command.
- The agent's prompt lists which checks will run for its changes so far.
- `paths` exists only in `commands:` of `build`/`test`, not in the
  single `command:` form and not in actions.
- Invalid entries stop every run with exit 2: a missing `run`, an empty
  `paths`, an absolute path or `..`, or any key other than `run`/`paths`.
- **The mapping form needs a worker that knows it.** An older mf-worker
  fails on the config with a YAML error (exit 2, every cmd). Update the
  tools on every machine that runs this project first
  (self-update or `install.ps1`), then commit the mapping.

**Only commands that pass today.** A permanently red command makes every
cmd fail. Leave a broken suite out, and say so in a comment, until a cmd
fixes it. That holds per path too: a red check scoped to `topo/` fails
every cmd that touches `topo/`, even when the cmd did not break it.
Scoping does not make a broken check harmless; it only limits which cmds
it blocks. Never put anything here that deploys, installs or restarts the
MagnaFlow tools.

## `defaults`

- `max_attempts`: implementation attempts per cmd before it is aborted.
- `command_timeout_minutes`: the limit for each build or test command.
- `agent_timeout_minutes`: the limit for each agent invocation (the plan
  and every implementation attempt). Defaults to
  `command_timeout_minutes`; at least 1.
- Raising the agent timeout may need mf-watch's `worker_timeout_minutes`
  (machine config, default 120) raised too, since that bounds the whole run.

## `agent`

The CLI the worker runs for a cmd and for a `prompt` action. It runs
non-interactively, so nobody can answer a permission prompt. With
Claude Code's default mode every edit is refused and the agent
implements nothing. Set `args` to a permission mode that lets it work,
for example `["--permission-mode", "bypassPermissions"]`.

## `agent.profiles`

Named profiles that say what one agent may do. Use one for every agent
that reads text written by people outside the team (a chat inside the
app, an agent that judges board items): such text must not be able to
make the agent do what the builder can. Without the section nothing
changes.

```yaml
agent:
  args: ["--permission-mode", "bypassPermissions"]   # the builder
  profiles:
    chat:                               # the cockpit chat uses this name
      access: read                      # read | write, required
      instructions: docs/agents/chat.md # optional: appended to the system prompt
      args: ["--model", "sonnet"]       # optional
      timeout_minutes: 5                # optional
    gate:
      access: read
      commands: ["magnaboard"]          # optional: shell commands it may run
    app-chat:                           # a chat inside the app, for its users
      access: read
      files: committed                  # optional: only the committed files
```

- **`access: read`**: the agent has only Read, Grep and Glob. It cannot
  write a file, has no shell except `commands`, and every read outside
  the project root is refused by Claude Code itself, not by the agent's
  good behaviour. MagnaFlow writes the flags; never put
  `--permission-mode`, `--tools` or `--allowedTools` in a read profile's
  `args`. Only `--model`, `--effort`, `--fallback-model`,
  `--max-budget-usd`, `--disallowedTools` and `--append-system-prompt`
  are accepted there.
- **`access: write`**: `agent.args` plus the profile's `args` and
  `instructions`. The builder with other instructions, no limit.
- **`instructions`**: a `read` profile does not load the project's
  `CLAUDE.md` files, and nothing reports it: the agent simply knows
  nothing about the project. Give every `read` profile an
  `instructions` file that tells the agent which files to read first
  (example below). This costs a few reads at the start of each
  conversation or action run.
- **`commands`** (read only): bare command names, no path and no
  arguments. The name is enforced; what the command does with its
  arguments is not (`magnaboard attach ../other/file` runs). Name only
  commands that are safe with any arguments. Commands do not work in
  the chat.
- **`files: committed`** (read only): the agent does not start in the
  project directory but in `.magnaflow/committed/`, a view MagnaFlow
  keeps at the current `HEAD` commit with the tracked files and nothing
  else. `.env`, ignored settings files, uncommitted work and
  `.magnaflow/` (other people's chats) are not in it, and the project
  directory itself is outside what the agent can read. Set it on every
  profile whose users are not the project's developers. Leave it off
  the developers' own `chat` profile, which should see uncommitted
  work. A named command also runs in the view, so it does not find an
  untracked file it needs. The view needs `.magnaflow/*` in
  `.gitignore` and at least one commit; when it cannot be prepared the
  agent does not start. Add the key only after the worker and the
  cockpit on the machine are updated: an older one reads it as an
  unknown key and the profile is invalid.
- **Where a profile is used**: the profile named `chat` replaces the
  machine's `cockpit.chat.args` for this project's cockpit chat. Any
  profile can be given to a prompt action with `profile: <name>` in
  `actions.yml`. The worker's own run of a cmd never uses a profile.
- **Errors**: an invalid profile (unknown key, missing `instructions`
  file, a flag that is not accepted) makes `config.yml` malformed for
  the worker (exit 2, naming `agent.profiles.<name>.<key>`), and the
  chat refuses to run with an invalid `chat` profile.
- **Limits**: without `files: committed`, everything inside the project
  directory is readable, including `.env` and `.magnaflow/`. The
  builder has no read boundary.
  Needs Claude Code 2.1.248 or later.

A minimal instructions file for a `read` profile, here
`docs/agents/chat.md`:

```markdown
# Instructions for the chat

You run read-only inside this repository: its `CLAUDE.md` files are
not loaded for you. Before you answer the first question, read
`CLAUDE.md` (the repo root) and `docs/CLAUDE.md` with the Read tool
and follow what they say about this project.
```

## `run.services`

The project's own long-running dev processes (a web server, a
background service). The worker stops them before a run so ports and
files are free, and starts them after it, so the fresh build is up.
A library or CLI project has none: leave `run:` out. That is the normal
case.

```yaml
run:
  services:
    - name: web                                    # unique, not "stable"
      command: src/App/bin/Debug/net10.0/App       # the built exe, not `dotnet run`
      args: ["--urls", "http://0.0.0.0:5000"]      # optional
      workdir: src/App                             # optional, default project root
      url: http://localhost:5000                   # optional, port check only
      keep_running: false                          # optional
```

- **The built executable, never `dotnet run`**: that spawns a child and
  rebuilds on start, while the built exe is what the worker just
  produced and starts at once. Make sure the build produces that path.
- `command` and `workdir` both resolve against the project root.
- **Extensionless commands** keep one config valid on every OS. mf-run
  tries the literal path first, then `.cmd`, `.bat`, `.exe` (Windows) or
  `.sh` (Unix). Give a script both a `.cmd` and a `.sh`. The `.sh` is
  exec'd directly, so commit it executable:
  `git update-index --chmod=+x path/to/script.sh`.
- `url` only adds a "port listening" check to the cockpit's Run card.
- `keep_running: true` takes the service out of "all": a worker run and
  the cockpit's Start all / Stop all never stop it; it is started and
  stopped only by name. Use it only for a process that does not run from
  the build output (it would lock `bin/`). Typical use: a copied release
  that a project action manages.

By hand: `mf-run start|stop|restart|status [service]`.

## `run.stable`

An optional published build that a worker run never stops, on its own
port, so the human can keep using the app while the next cmd is built.
It is promoted after every cmd that ends `done` without a `branch:`,
and from the cockpit's **Promote** button (or `mf-run promote`).

```yaml
run:
  stable:
    publish: tools/mf-publish-stable   # resolved like a service command
    command: App                       # resolved inside the published dir
    args: ["--urls", "http://localhost:7300"]
    url: http://localhost:7300         # optional, port check
    link: https://host/app/            # optional, shown verbatim in the cockpit
    timeout_minutes: 15                # publish limit, default 15
    after_promote: scripts/hooks/after-promote   # optional hook, below
```

The **`publish` script** gets one argument, the absolute output
directory, and runs in the project root. It must:

- publish a self-contained, runnable build into that directory (frontend
  included), so that `command` exists there;
- exit 0 on success and non-zero on failure;
- write nothing into the working tree. The worker's next run needs a
  clean tree.

Ship a `.cmd` and a `.sh`, as for services. The build runs with the
published directory as its workdir, not the repo. A failed publish, or a
build that does not start, leaves the previous instance running.
`.magnaflow/run/stable-publish.log` says why.

## Hooks

A hook is a script of the project that MagnaFlow runs at a fixed moment,
so that something of the project's own (a board, a chat channel) can
follow the lane without polling it. MagnaFlow does not know what the
script does. There are two:

```yaml
hooks:
  after_run: scripts/hooks/after-run     # run by mf-worker
  timeout_minutes: 5                     # optional, default 5; after_run only
run:
  stable:
    after_promote: scripts/hooks/after-promote   # run by mf-run
```

| Hook | When | Arguments |
|---|---|---|
| `after_run` | after the commit of a cmd that ended `done`, `aborted` or `questions`, before the promote | `<cmd id> <status>` |
| `after_promote` | after a successful promote (the worker's or the cockpit's button), never after a failed one | `<sha>` (empty when git could not answer) |

Both run in the project root and resolve against it like a service
command: ship a `.cmd` and a `.sh`, and commit the `.sh` executable.

- **`after_run`** sees a committed tree: the rst and the final status
  are in HEAD, so it can read `docs/prompts/<NNNN>-rst-<name>.md`. It may
  commit (the worker pushes it), and it must leave the tree clean, or
  the next run refuses. Its output goes to `.magnaflow/<id>/hook.log`.
- **`after_promote`** runs under `run.stable.timeout_minutes`. Its
  output is appended to `.magnaflow/run/stable-publish.log`.
- **A hook never changes an outcome.** A failing or timed-out
  `after_run`, or a tree it left dirty, is a `## Warning` in the rst (one
  log line after `questions`, which has no rst). A failing
  `after_promote` leaves the stable state `ready` with the message
  `after_promote failed (exit N)`. Neither is retried, so make the
  script safe to run again by hand.
- **A path that does not resolve is refused**: `after_run` per run (exit
  2, before any work is done), `after_promote` by every `mf-run` verb
  (exit 2), which also blocks worker runs in a project with services.
  Commit the script in the same commit as the key.
- There are no hooks before a run, per phase or for actions. For those,
  use an action.

## `release`

Optional. A project that moves a build along a chain of its own
environments (test, the next version, production, the previous version)
names them here. The cockpit then draws a release card on its dashboard
and offers `GET /api/projects/<name>/release` for the project's own app.
mf-worker, mf-watch and mf-run ignore the section.

```yaml
release:
  environments:                 # drawn in this order, left to right
    - name: test
      label: Test
      url: http://127.0.0.1:7310                      # probed: <url>/health
      link: http://host.tailnet.ts.net:7310/app/      # optional: what the label opens
    - name: prod-next
      label: Next version
      url: http://127.0.0.1:7313
    - name: prod
      label: Production
      url: http://127.0.0.1:7311
    - name: last-prod
      label: Previous version
      url: http://127.0.0.1:7312
  steps:
    - action: prepare            # an action in .magnaflow/actions.yml
      label: Prepare
      from: test
      to: prod-next
      confirm: "Test becomes the next version. Continue?"   # optional
    - action: go-live
      label: Go live
      from: prod-next
      to: prod
    - action: rollback
      label: Roll back
      from: last-prod
      to: prod
```

- An environment needs `name` (`[a-z0-9][a-z0-9-]*`, unique), `label`
  and an absolute `http(s)` `url`; `link` defaults to `url` (the probe
  goes to the machine itself, the link is what a browser elsewhere opens).
  For a server on the cockpit's own machine write `127.0.0.1`, not
  `localhost`: on Windows a probe of `localhost` tries `::1` first and
  can run out of its 2 s against a server that listens on IPv4 only.
- A step names a valid action of `actions.yml` and two neighbouring
  environments, in either direction; it sits on the arrow between them.
  Every step asks before it starts; without `confirm` the question is
  `<label>: <from label> → <to label>?`. Give the actions `tree: none`
  when they work outside the working tree, so they start within a second
  instead of at the next poll.
- An invalid environment or step shows its error and the others work.

Health: every environment answers `GET <url>/health` with a JSON object
(at most 4 KB) that has a `commit` string. A 200 or 503 with such a body
is reachable (503: the process runs, a dependency does not); anything
else shows `timeout`, `refused`, `HTTP <code>` or `no JSON`.

**The scripts are the guard.** The cockpit checks no commit, health or
order: a step button is disabled only while a step runs or no watcher
does. A step's script must itself refuse what cannot be done (going
live with the commit production already runs), and say why in its
output: the card shows the last line of the run's log.

## `apps`

Optional, reserved for apps that serve this project (one key per app,
e.g. `apps.thething`). Every MagnaFlow tool ignores what is inside; the
cockpit only serves one key as JSON at
`GET /api/projects/<name>/apps/<key>` (`key` is `[a-z0-9][a-z0-9-]*`;
404 when absent, 422 when it is not a mapping). Plain YAML values keep
their type (`true`, `3`); quoted ones stay strings. No secrets: the file
is in git, so keys and tokens stay in the app's own machine settings.

```yaml
apps:
  thething:
    gates: { pm: true, tech: true }
```
