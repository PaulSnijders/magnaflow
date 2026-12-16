# MagnaFlow

Monorepo of small deterministic tools for a spec-first AI development platform.
MagnaFlow is built with its own spec system. Read `docs/specs/concepts/design.md`
first — its principles govern all design decisions.

## Layout

- `tools/<name>/` — one standalone C#/.NET console app per tool (own solution, src/, tests/)
- `tools/mf-spec/` — the spec system itself: `README.md` + `system.md` describe it,
  `spec-kit/` is the installable master. Not a surface in our own specs.
- `docs/specs/` — state specs of the tools: one surface per tool
  (`cockpit`, `worker`, `watch`, `run`) + `concepts/`
- `docs/decisions/`, `docs/context/`, `docs/prompts/` — the record genres and the lane
- `assets/` — logo and banner (linked into the cockpit build and the installer)

## Dogfooding notes

- After changing `tools/mf-spec/spec-kit/`, run its `0002-update-spec-system.md`
  on this repo too — the installed copies (`.claude/commands/`, `.claude/skills/specs/`,
  `.claude/skills/magnaflow/`, `scripts/spec_lint.mjs`, `docs/specs/README.md`,
  `docs/CLAUDE.md`) must match the master. Also rebuild
  `tools/mf-spec/spec-kit.zip` in the same commit (the install prompt
  downloads it) — from bash:
  `git add tools/mf-spec/spec-kit && git -c core.autocrlf=false archive --format=zip --prefix=spec-kit/ -o tools/mf-spec/spec-kit.zip $(git write-tree --prefix=tools/mf-spec/spec-kit/)`
- Work mostly happens on `branche-N`, rolled into `main` by the
  `branch-release` skill. On a branche-N the kit sync and the zip above
  wait for that release; the per-commit spec rule does not.
- A behaviour change to `.magnaflow/config.yml`, `actions.yml` or the run/stable
  config also updates `tools/mf-spec/spec-kit/skills/magnaflow/` in the same commit.
- Rolling out new tool code: the live worker (Linux) self-updates within ~5 min
  of a `tools/` commit once no cmd is `running` (`install.sh --self-update`);
  elsewhere `tools/install/install.ps1` by hand. An install stops the watcher
  that runs the worker, so it never belongs in a cmd's build/test.

## Rules of thumb

- Plain text (Markdown/YAML) + git for all state; never move files, change status in place
- Core logic gets xUnit tests; external processes go behind `IProcessRunner`/`IAgentRunner`
- KISS — no new dependencies without a concrete need
- New prompt in `docs/prompts/`: read the next `NNNN` off disk (highest number
  present + 1), never from what the conversation remembers — a resumed thread's
  view of the lane is stale. Follow-ups keep the parent's number: `0008B-`

<!-- spec-kit:begin — managed by the spec kit; edits inside are replaced on update -->
## Specs (spec-first)

State specs live in `docs/specs/` — conventions in `docs/specs/README.md`
(read it before touching specs or behavior), this project's deviations
from the kit in `docs/specs/PROJECT.md` (they win); the design plane
(lane, records) in `docs/CLAUDE.md`.

The one hard rule: **any change that affects behavior updates the
affected spec in the same turn and the same commit.** No exceptions
except commits prefixed `hotfix:`, which add a debt line to
`docs/specs/STATUS.md` and must be folded into the specs afterwards.

Check `docs/specs/STATUS.md` for open items at the start of a session.
`/spec <route>` drafts a missing spec from code; `/spec-drift` is the
audit and should always be green. Executing a cmd from `docs/prompts/`
by hand (not through the worker): follow `.claude/commands/cmd-go.md`.
Quality pass: `docs/specs/README.md#quality-pass`.

Language: converse in the user's language; write all artifacts (specs'
`# Technical`, prompt files, STATUS.md, commit messages) in English.
Only a spec's Help section follows its surface's `help_language`.
Bookkeeping commits (status/rst/qa without code) are prefixed `lane:`
and include `[skip ci]`.
<!-- spec-kit:end -->
