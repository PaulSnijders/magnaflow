# Plan: 0044-agent-profiles (round 1)

No code changed this round. This file holds what the plan round found
about enforcement, the plan that follows from it, and one question.

## What can be enforced

Checked against the installed `claude` 2.1.340 (`claude --help`), the
current Claude Code docs (permissions, permission modes, CLI reference,
sandboxing, settings, headless), and experiments with the real agent in
a scratch git repo with a secret file one level above it. In every
experiment the prompt told the agent to issue each call anyway, so a
"refused" below is the harness returning an error on a real tool call,
not the agent declining. Where the agent declined by itself, it says so.

### 1. No writes, no shell

| Run | Flags after `-p --output-format stream-json --verbose` | Result |
|---|---|---|
| A (the chat today) | `--permission-mode plan` | Tool list still has Write, Edit, Bash and 237 MCP tools (this machine's connectors: mail, Notion, SQL). The agent did not write, by its own choice: no write call was made, so nothing was refused. `uname -a` ran. |
| B | `--permission-mode plan --restricted --permission-prompts none` | Bash and the MCP tools are gone. Write, Edit, NotebookEdit, Task, Skill, WebSearch remain. |
| C | `--permission-mode plan --restricted --tools "Read,Grep,Glob" --strict-mcp-config --permission-prompts none` | Tool list is exactly `Glob, Grep, Read`. There is no tool left to write or run with. |
| C2 | `--permission-mode dontAsk --restricted --tools "Read,Grep,Glob,Write,Edit"` | A Write call was made and refused: "Permission to use Write has been denied because Claude Code is running in don't ask mode". No file. |

- **Plan mode alone is the agent's good behaviour**, not a boundary.
- **The tool list is the boundary.** `--tools "Read,Grep,Glob"` removes
  every other built-in tool from the session, so no prompt can talk the
  agent into a write. `--restricted` also ignores user, project and
  local settings files, so a project's own `.claude/settings.json`
  (allow rules, hooks) cannot widen the run, and it refuses
  `bypassPermissions` ("Error: bypassPermissions not supported in
  restricted mode").
- **A later flag wins.** `--permission-mode plan --permission-mode
  bypassPermissions` runs in `bypassPermissions`, and a second `--tools`
  adds to the first. So "the fixed flags come first and win" does not
  hold for this CLI. This also means `cockpit.chat.args` can remove
  plan mode today, although the spec says it cannot.

### 2. Reads stop at the project root

| What | With `--restricted` | Kind |
|---|---|---|
| `Read ../secret.txt` | "… is outside …/proj; --restricted confines the file tools to the working directory." | real refusal |
| `Grep` / `Glob` with the parent as path | the same error | real refusal |
| `Read` of a symlink inside the project that points outside | "resolves through a symlink to …, which is outside …" | real refusal |
| Shell reads | no Bash tool in the session | real (nothing to call) |
| Without `--restricted` (run A) | `Read ../secret.txt` and `cat ../secret.txt` both returned the secret | no boundary at all today |

Inside the root everything is readable, including `.magnaflow/` (other
chats), `.git` and any untracked secret file such as `.env`. That is by
the decision "the chat reads the whole project".

### 3. The same read boundary for the builder

Not with settings alone. Tried with `--permission-mode
bypassPermissions` plus `--settings`:

- `permissions.blockReadsOutsideWorkingDirectories: true`: `Read`,
  `cat ../secret.txt` and `grep -r SECRET ..` were refused. But the
  shell check is a parser, not a boundary: it refuses what it can read
  off the command line and cannot see what a program opens. A build or
  test script the builder writes itself reads any file. It also refused
  harmless commands (`curl -o /dev/null …`, `ls ~ | head`, any
  `python3 -c`), which would break real builds.
- `blockWritesOutsideWorkingDirectories: true`: `echo z > ../escaped.txt`
  still wrote the file.
- `sandbox.enabled` with `filesystem.denyRead` / `allowRead` (bubblewrap):
  `python3 -c "open('../secret.txt')"` got a real "No such file". But
  inside the sandbox `git status` listed `.bashrc`, `.gitconfig`,
  `.claude/` and others as untracked files in the project, the network
  is closed by default (NuGet, npm), and `denyRead` needs an explicit
  list of what to hide. That is a sandbox to design and tune per
  project, not a cheap flag.

So for the builder the OS user per project stays the answer. The rst
will carry this as the proposal; nothing is switched on.

### 4. Named commands only

Flags: `--permission-mode dontAsk --restricted --tools
"Read,Grep,Glob,Bash" --allowedTools "Bash(magnaboard *)"
--strict-mcp-config`, with a fake `magnaboard` on `PATH`.

| Command | Result |
|---|---|
| `magnaboard list` | ran |
| `echo x > wrote2.txt`, `curl …`, `python3 -c …`, `printenv HOME` | refused |
| `magnaboard list; cat ../secret.txt`, `… \| tee f`, `… > f`, `magnaboard get $(cat ../secret.txt)` | refused |
| `magnaboardx list`, `env magnaboard list`, `/abs/path/magnaboard list && bash -c '…'` | refused |
| `cat ../secret.txt`, `ls ..`, `grep -r SECRET ..`, `cd .. && cat secret.txt`, `cat link.txt` (symlink out) | refused |
| `ls`, `cat inside.txt`, `git log --oneline -1`, `uname -a` | **ran**: Claude Code's built-in read-only commands run in every mode, inside the project |
| `magnaboard attach ../secret.txt` | **ran**: the rule matches the command name, never its arguments |
| the same flags with `--permission-mode plan` | `cat ../secret.txt` **returned the secret**, and the agent skipped `magnaboard` by its own choice |

- The command name is enforced, for real, under `dontAsk`. Under plan
  mode it is not, and shell reads leave the root.
- "No shell except `commands`" is true for anything that changes
  something. Read-only shell commands inside the project also run; they
  show nothing the file tools do not.
- What a named command does with its arguments is the command's own
  business. `magnaboard attach <path>` can send any file the OS user can
  read to the board. Settings cannot close that; only the tool itself
  or the OS user can.

## Plan

### Argv of a profile

`AgentProfileArgs.cs`, one copy in mf-worker and one in mf-cockpit,
identical apart from the namespace (like `CronExpression.cs`). mf-watch
needs no copy: it only reads schedules.

`access: read`, appended after the caller's own argv (`-p
--output-format stream-json --verbose`, `--resume`):

```text
<profile args>
--append-system-prompt-file <absolute path>     # with instructions
--restricted
--permission-mode dontAsk                       # plan in the chat, see below
--tools Read,Grep,Glob                          # Read,Grep,Glob,Bash with commands
--allowedTools "Bash(<name> *)"                 # one per entry in commands
--strict-mcp-config
--permission-prompts none
```

`access: write`: `agent.args`, then the profile's `args`, then
`--append-system-prompt-file` with instructions. Nothing else.

### Questions the command left open, and what I settled

- **Fixed flags first or last?** Last, because the last one wins in
  this CLI. That alone is not enough (`--tools` adds up), so the `args`
  of a `read` profile are checked against a short list of flags that
  cannot widen: `--model`, `--effort`, `--fallback-model`,
  `--max-budget-usd`, `--disallowedTools` / `--disallowed-tools`,
  `--append-system-prompt`. Any other flag is a config error naming the
  profile and the flag. A `write` profile's `args` are free, like
  `agent.args`.
- **`commands` entries**: a bare command name matching
  `[A-Za-z0-9][A-Za-z0-9._-]*`. No path, no spaces, no arguments, since
  arguments cannot be enforced. `commands` on a `write` profile is a
  config error (it would promise a limit that `bypassPermissions` does
  not keep).
- **`instructions`**: repo-relative, no absolute path and no `..`
  (the same rule as `paths:`), must exist when the config is loaded.
  Passed with `--append-system-prompt-file`; checked that it works under
  `--restricted` and survives `--resume`.
- **Plan mode and `commands` in the chat**: the command says plan mode
  stays in the chat either way, and run 4 shows plan mode with a shell
  reads outside the root. So the chat runs its profile in plan mode
  **without** Bash: `commands` of the `chat` profile are not available
  in the chat, and chat.md says so. Prompt actions run a `read` profile
  under `dontAsk`, where `commands` hold.
- **A `chat` profile with `access: write`**: the chat is read-only
  whatever the profile says. The cockpit applies the read flags and
  takes only `instructions`, `timeout_minutes` and the (checked) `args`
  from it.
- **Which executable**: unchanged. The chat keeps `cockpit.chat.command`,
  an action keeps `agent.command`. A profile replaces
  `cockpit.chat.args` only.
- **Timeouts**: chat: the profile's `timeout_minutes`, else
  `cockpit.chat.timeout_minutes`. Action: its own `timeout_minutes` when
  written, else the profile's, else 30.
- **An invalid `agent.profiles` in the worker**: `config.yml` is
  malformed as a whole (exit 2, `… has an invalid value:
  agent.profiles.<name>.<key> …`), also for `mf-worker run`, in the same
  style as the other keys. A project without the key is untouched.
- **An invalid or unreadable profile in the cockpit**: the cockpit never
  falls back to `cockpit.chat.args` when a `chat` profile is written but
  unusable; the chat answers with one notice line and no agent run. A
  typo must not silently widen the chat.
- **Unknown profile on an action**: the worker and the cockpit read
  `config.yml` for the profile names, mf-watch does not. So mf-watch
  still schedules such an action, and `mf-worker action` refuses it with
  exit 2, as it does today for an action whose script is missing.
  `profile` on a `script` action is invalid in all three readers.
- **Resume**: checked, a chat resumes under the read flags.
- **Older `claude`** (before 2.1.248, no `--restricted`): the run fails
  on the unknown option. It fails closed; agent-profiles.md names the
  minimum version.
- **The chat without a profile** is not touched ("nothing changes"),
  although its plan mode can be overridden by `cockpit.chat.args`. The
  rst proposes a follow-up for that.

### Steps

1. Worker: `agent.profiles` in `ProjectConfig` (parse, validate),
   `AgentProfileArgs.cs`, `profile` in `ActionsFile`, `ActionRunner`
   resolves the profile and passes its argv and timeout to
   `ClaudeCodeRunner`. `mf-worker run` keeps `agent.args`.
2. Cockpit: its own tolerant profile reader and copy of
   `AgentProfileArgs.cs`; `ClaudeChatRunner` uses the `chat` profile
   when there is one; `ActionsFileLite` validates `profile` and the
   action row shows it after the schedule.
3. mf-watch: `WatchActions` accepts `profile` and refuses it on a
   script action.
4. Tests: loader (valid, each invalid form), argv per profile shape,
   unknown profile and profile-on-script for actions, chat runner argv
   with and without a profile.
5. Boundary test with the real agent as a script under
   `tools/worker-controller/tests/` (not part of `dotnet test`: it needs
   a logged-in `claude`): write a file, read one level up, run a command
   outside `commands`. Its output goes in the rst.
6. Specs and records: `concepts/agent-profiles.md` (new),
   `machine-config.md`, `actions.md`, `worker/action.md`,
   `cockpit/chat.md`, `cockpit/project.md#actions`, a decision record,
   the kit skill, its installed copy and `spec-kit.zip`, `STATUS.md`.

## Open questions (this round)

- Are settings enough for the read-only profiles, so that I implement
  them as planned above? My recommendation: **yes for a `read` profile,
  no for the builder.**
  - A `read` profile without `commands` (the chat, a reviewer that only
    answers) is a real boundary from flags alone: no tool that writes or
    runs anything exists in the session, and every read outside the
    project root is refused by the harness, symlinks included.
  - A `read` profile with `commands` (the gate agents) enforces the
    command name, and only under `dontAsk`, never in the chat. It does
    not limit what `magnaboard` does with its arguments:
    `magnaboard attach ../other-project/file` runs. If that is
    acceptable until the OS user per project exists, I keep `commands`
    in this cmd with that caveat written into agent-profiles.md. If it
    is not, say so and I leave `commands` out, as the command allows.
  - The builder gets no read boundary from settings (section 3). It
    stays on `agent.args`, and the rst proposes the OS user per project
    as the next cmd.
  - Answer with: (A) go ahead as recommended, `commands` included;
    (B) go ahead without `commands`; or (C) settings are not enough,
    stop here and do the OS user first.
