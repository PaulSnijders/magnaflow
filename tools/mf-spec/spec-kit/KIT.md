# spec-kit — version 1.9

A self-contained copy of the spec system: one markdown spec per page,
grouped per surface; `concepts/` for cross-cutting logic; a `# Technical`
split between user help and developer notes; the spec-first rule; a
drift audit (`/spec-drift`) with a format lint (Node, no dependencies);
the prompt lane (`docs/prompts/`) and two record genres
(`docs/decisions/`, `docs/context/`). Design rationale lives in the
magnaflow repo under `tools/mf-spec/`.

- **Adopt**: copy this folder into the target repo as `docs/spec-kit/`
  and run `0001-adopt-spec-system.md` there as a prompt in Claude Code
  (it derives the surface config from the repo).
- **Update**: copy the folder again and run
  `0002-update-spec-system.md`. On MagnaFlow, the `kit-update` action
  does this unattended.
- Or both in one go: the install prompt at the top of
  `tools/mf-spec/README.md` in the magnaflow repo downloads
  `tools/mf-spec/spec-kit.zip` (this folder, zipped) and picks 0001 or
  0002.
- Delete the copy when done — and any other copy of the kit (a folder
  holding this `KIT.md`) that ended up somewhere in the repo: a stray
  copy carries its own `docs/CLAUDE.md`, which agents load as if it were
  the project's. The master lives in the magnaflow repo
  (`tools/mf-spec/spec-kit/`); improvements flow back there.

The version is also stamped in `docs/specs/README.md`; the update prompt
reads that stamp. Repos on any 0.x or 1.x version are brought to 1.9
in one run of `0002-update-spec-system.md`.

1.1: context is managed, not only appended — one conversation is one
file, corrections and cleanup are expected, substance stays (see
`docs/context/README.md`). The earlier "never updated; new information
is a new file" rule scattered one conversation over many fragments and
kept mistakes standing.

1.2: code quality is steered through what the kit already has
(decision 0017 in the magnaflow repo). design.md carries engineering
principles next to appearance, so `/architect` checks every cmd against
them; adoption asks once whether to set up a strict build/linter or
only advise, and records the answer in design.md's Quality baseline;
a quality pass per PR (or monthly on `main`) with the built-in
`/security-review` and `/code-review`, triaged by a human and filed as
`docs/context/YYYY-MM-DD-quality-pass.md`; `/spec-drift` shows the date
of the last pass and flags one older than 30 days.

1.3: weight. Docs cost reading — for the human reviewing and for the
agent's context — and every word in a spec is one the next change has
to keep true. `/spec` no longer drafts by "adding what is missing" from
code (that retold the code: field lists, schema concepts copying the
entities); `# Technical` aims for under ~800 words. A decision is one
choice in a few hundred words; investigations stay in the rst or
`context/`. `spec_lint` reports specs that link into scratch folders.
Adopt and update remove every stray copy of the kit. The root CLAUDE.md
is loaded into every turn — and by the MagnaFlow worker into every
run — so the kit's section holds only what every
session needs (~160 words): the hard rule, STATUS, the commands, a
pointer for executing a cmd by hand, language, the `lane:` prefix. The
execution rules moved into `/cmd-go` (they contradicted the worker's own
rules), the quality pass into `docs/specs/README.md`. A cmd is assumed to
run through the worker or `/cmd-go`. Adopt and update report a root
CLAUDE.md over ~1,000 words.

1.4: an optional `magnaflow` skill, so a Claude session in a project
that runs on MagnaFlow knows how to write `.magnaflow/config.yml` and
actions instead of guessing. It comes per project, with the MagnaFlow
question, not per machine: cmds and actions are written on a dev
machine that may have no MagnaFlow install. One skill rather than one
per feature: Claude loads it from its description when the topic comes
up, and its topic files (`config.md`, `actions.md`) only when needed.
It is kit-owned and overwritten on every update; project notes go in
the project's CLAUDE.md. The ignore lines gain `!.magnaflow/actions.yml`.

1.5: customisations survive updates (decision 0020 in the magnaflow
repo). Kit files are never edited in a project: what it does
differently goes in `docs/specs/PROJECT.md`, under a heading named after
the section or file it changes, and that file wins over the kit's. The
kit's section in the root CLAUDE.md sits between
`<!-- spec-kit:begin -->` and `<!-- spec-kit:end -->`; an update
replaces that span verbatim instead of merging by judgement, and project
rules live outside it. Before overwriting a kit file the update moves
any project edit in it to PROJECT.md, so nothing is lost silently.
Every "From X to Y" step applies whatever the stamp says, so a fork's
own version number cannot skip one.

1.6: brainstorm notes are committed (decision 0021 in the magnaflow
repo). `.scratch/` moves from `.gitignore` to `.ignore`: it travels with
the repo, but agents' default searches skip it, so it stays outside the
record — nobody keeps it true, and a spec still never links into it.

1.7: decisions are edited while fresh (decision 0030 in the magnaflow
repo). "Frozen, always a successor" turned a choice reversed the next
day into two files, half of them a choice that never held. A decision is
now edited in place until real work has leaned on it for a while; only
then does a reversal become a successor that supersedes it.

1.8: kit skills are kit-owned (decision 0031 in the magnaflow repo).
The update overwrites every skill the kit ships — `architect`,
`brainstorm` and `cc-review` too, not only `specs` and `magnaflow` —
after reading each installed file's git history for project edits and
moving those, as rules, to `docs/specs/PROJECT.md` under `## <skill>`,
which each skill points at. A project that needs its own skill lists it
under `## Own variants` there and the update leaves it alone; a skill
the kit does not ship is never touched. `0002` gains an Unattended
mode (no questions, one commit, a clean tree), and with MagnaFlow the
adopt and update prompts add a manual `kit-update` action that runs it,
so updating a project is a button rather than a pasted prompt.

1.9: the `dream` skill joins the kit. Dreaming looks back on a
project's knowledge while nobody works: learn anchors what recent cmds
and reviews taught into the specs, clean makes a few specs shorter each
night, inspiration walks the stable instance weekly and works out one
or two ideas, and report checks the dreams in the morning; each writes
a report in `docs/dreams/`. It lived as a copy per project and the
copies drifted. The kit ships the skill, never its nightly actions:
dreaming is off until a project adds them (the recipe *Dreaming* in the
`magnaflow` skill's `actions.md`), and removing them turns it off
again. Learn now lists earlier findings nothing settled under *Still
open*, those seen again first, because findings that were reported once
and then left kept coming back.

The spec system stays tool-neutral: it installs the spec system and
nothing else. The MagnaFlow parts (`.magnaflow/config.yml` for the
worker, its gitignore lines, the `magnaflow` skill, the `kit-update`
action) come only with a yes
to the one MagnaFlow question in the adopt and update prompts. It coexists with GitHub Spec Kit: we own `docs/specs/` and
`/spec*`, they own `specs/` and `/speckit.*`.

## Contents

| Kit file | Goes to | Owner after adoption |
|---|---|---|
| `docs/specs/README.md` | `docs/specs/README.md` | kit (overwritten on update) |
| `docs/specs/config.yml` | `docs/specs/config.yml` | project (derived once) |
| `commands/spec.md`, `commands/spec-drift.md`, `commands/cmd-go.md` | `.claude/commands/` | kit |
| `skills/specs/`, `skills/brainstorm/`, `skills/architect/`, `skills/cc-review/`, `skills/dream/` (every skill folder but `magnaflow/`) | `.claude/skills/<name>/` | kit (deviations in `PROJECT.md` under `## <skill>`; an `own variant` there is left alone — decision 0031) |
| `skills/magnaflow/` (`SKILL.md`, `config.md`, `actions.md`, `conditions/`) | `.claude/skills/magnaflow/`, only with a yes to the MagnaFlow question | kit |
| `kit-update` action (in `0001` step 5d) | `.magnaflow/actions.yml`, only with a yes to the MagnaFlow question | project once added (never rewritten) |
| `scripts/spec_lint.mjs` | `scripts/spec_lint.mjs` | kit |
| `docs/CLAUDE.md` | `docs/CLAUDE.md` | kit |
| `docs/specs/PROJECT.md` | `docs/specs/PROJECT.md` | project (deviations from the kit files; wins over them) |
| `docs/decisions/README.md`, `docs/context/README.md` | same paths | project once created |
| `CLAUDE-section.md` | marked span in `CLAUDE.md` | kit inside the markers (replaced on update), project outside |

## Deliberately not in the kit

Considered and rejected, so the next adopter does not re-derive them.
Each guards something that only matters at dozens of files or in a real
PR workflow, and until then costs more than it returns. Every check is
also something that can fail for the wrong reason.

| Rejected | Why |
|---|---|
| A docs CI gate (`.github/workflows/docs.yml`) | Pays off only with a team and a PR flow. The lint runs locally through `/spec-drift`; the STATUS.md date says when nobody ran it. |
| `naming-lint` as a CI check | Guards a mistake that happens once or twice a year; the folder README catches it cheaper. |
| `docs-root-allowlist` | The genre table already keeps the `docs/` root small. A linter here adds a failure mode without adding a rule. |
| `spec-missing` as a CI check | `/spec-drift` already reports it, and a missing spec needs a judgement call — a person, not a red build. |
| `spec-stale-in-pr`, and its pre-commit variant | Assumes a PR workflow with a reviewer. In a repo that commits straight to `main` it is friction you switch off within two weeks. The STATUS.md expiry replaces it. |
| Commit-message rules with a `Spec:` trailer | Pays off only through the check above, which is not there. |
| Audit-state frontmatter in STATUS.md (`audited_at`, `unaudited_commits`, `freshness`) and `ACCEPTED.md` | Sha bookkeeping in every report to make "stale" precise. A 14-day date on the `Generated:` line catches the same neglect, and re-running on a quiet repo is seconds. Accepting a finding hid an enforcement gap instead of fixing it. |
| A mandatory `Date`/`Topic`/`Status` header on records | At a handful of files per folder, grep on the content works; the frontmatter the READMEs ask for is the minimum for that grep. |
| `title`/`description`/`status` frontmatter on specs (Google's Open Knowledge Format) | Duplicates the spec's opening paragraph, which already is the description; git is the timestamp and `/spec-drift` the freshness check. No consumer reads OKF bundles from a repo like this. |
| An index README per folder | `ls` is the index until a folder passes roughly fifteen files. |
| A `TEMPLATE.md` per genre | The folder README is a dozen lines — the agent writes the file from it. |
| A `/decision` command | Creating one file with a sequence number does not need a command. |
| A `/quality` command or quality scores | Overlaps the built-in `/security-review` and `/code-review` and adds a report to ignore; LLM-assigned scores are noisy. The quality pass uses the built-ins (decision 0017). |
| A `/spec-fold-in` command | Folding a delta into the specs is ordinary spec-first work with the diff in front of you; a command only made it look like a separate phase. |
| `HANDOVER.md` | Overlaps almost entirely with CLAUDE.md; the cadence belongs there. |
| Year subfolders in `context/` | Below about three years they add a level without adding findability. |
| Markers in every kit file, with a project part below them | Most project changes alter a kit rule rather than add one; text appended under a marker leaves two contradicting rules in one file. One `PROJECT.md` that wins says which applies. |
| Optional "layers" of the kit (core + magnaflow) | The MagnaFlow coupling is one question in two prompts; a layer structure around it is more machinery than what it isolates. |
