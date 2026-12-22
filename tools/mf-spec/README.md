# mf-spec — the MagnaFlow spec system

One compact markdown spec per page, per surface, plus concepts for
cross-cutting logic. The specs are the AI's memory (about 20× smaller
than the code), the user's in-app help and the team's documentation:
one source, three uses. Spec-first: specs change before or with the
code, never after.

This file: how to use it. How it works: [system.md](system.md). Why:
[conventions-rationale.md](conventions-rationale.md). The installable
kit is `spec-kit/` — the normative source for target repos; its
contents and update steps are in [KIT.md](spec-kit/KIT.md). History:
`docs/decisions/`.

## Install or update — one prompt

Paste this into Claude Code in the target repo. It works for a first
install and for an update:

```text
Install or update the MagnaFlow spec kit in this repo.
1. Download
   https://github.com/PaulSnijders/magnaflow/raw/main/tools/mf-spec/spec-kit.zip
   and unpack it into docs/ here, so docs/spec-kit/ holds the kit
   (replace an existing docs/spec-kit/). Delete the zip.
2. If docs/specs/README.md has a "spec-kit version" or "mf-spec kit
   version" comment, the kit is already adopted: follow
   docs/spec-kit/0002-update-spec-system.md. If there is no docs/specs/,
   follow docs/spec-kit/0001-adopt-spec-system.md. Anything else: ask me.
   Follow that file as your prompt, including its questions and its
   cleanup of docs/spec-kit/.
```

After the first install, a project that runs on MagnaFlow updates
through its `kit-update` action (adopt and update add it to
`.magnaflow/actions.yml`): a button on the cockpit's Actions card that
downloads the zip and runs `0002` in its Unattended mode — no
questions, one `chore: update spec system` commit, the summary in the
action log. The prompt above remains the way in for a first install, a
project without MagnaFlow, or one that has no action yet.

## Use it in a project

Two ways in:

- **By hand** — the prompt above, or the steps it automates:
  1. Download [`spec-kit.zip`](spec-kit.zip) and unpack it into the
     target repo's `docs/`, so the kit lands in `docs/spec-kit/`.
  2. Run `0001-adopt-spec-system.md` (first install) or
     `0002-update-spec-system.md` (update) as a prompt in Claude Code.
     Adopt:
     - analyzes the repo and proposes the surface config (you confirm
       names, `help` / `help_language`);
     - places the conventions, commands, skills (specs, brainstorm,
       architect, cc-review, dream — all kit-owned and overwritten on update,
       decision 0031), `scripts/spec_lint.mjs` and the record-folder
       READMEs;
     - places the CLAUDE section between `spec-kit:begin`/`end`
       markers (updates replace only that span) and pins line endings
       in `.gitattributes`;
     - creates `docs/specs/PROJECT.md`, where the project's own
       deviations from the kit files go — it wins over them and no
       update touches it (kit 1.5);
     - asks once whether the project runs with MagnaFlow. If yes: the
       worker config, the ignore lines `.magnaflow/*`,
       `!.magnaflow/config.yml` and `!.magnaflow/actions.yml` —
       everything under `.magnaflow/` is machine-local except those two
       files (see system.md) — the `magnaflow` skill in
       `.claude/skills/magnaflow/` (kit 1.4) and the `kit-update`
       action (kit 1.8);
     - writes the initial specs from the code (calibrate the first 2–3,
       then batches). Existing hand-written help is input, not
       overwritten.

     The kit itself is tool-neutral (since kit 1.0); it also runs on
     projects without MagnaFlow.
  3. Delete the `docs/spec-kit/` copy when done.
- **mf-cockpit "Add project"** (`+` on the project list) copies the kit
  into `docs/spec-kit/`, adds the `.gitignore` lines, and seeds
  `0001-adopt-spec-system.md` as a draft in the prompt lane. Mark the
  draft `ready` and it runs the same adopt prompt.

## Daily workflow

- Think and design in Claude Code under a skill that keeps the session
  on `docs/`; implement in a separate run (see *Skills* below).
- **The one rule:** any behavior change updates the owning spec in the
  same turn and the same commit. Emergency escape: a `hotfix:` commit
  prefix plus a debt line in STATUS.md, folded in later.
- Pick the weight by risk, not by code size:
  - **small** (default): edit the state spec → implement → done;
  - **medium**: prompt files in `docs/prompts/`, all committed (no
    central status file; the lane itself is the overview):
    - `NNNN-cmd-name.md` — goal, decisions, tasks; frontmatter status
      draft → ready → running → questions/done/aborted (after answers:
      back to ready);
    - `NNNN-rst-name.md` — the report the next conversation reads;
    - `NNNN-qa-name.md` — only when questions arise (executor asks,
      human answers beneath);
    - `NNNN-rev-name.md` — the review of the result (`cc-review`), when
      one was done;
  - **exceptional** (migrations, auth, payments): a full pipeline,
    added only for that feature.
- **Numbering**: list `docs/prompts/` on disk and take the highest
  number + 1, never a number remembered from the conversation (else two
  `0001-cmd-*.md` end up side by side). A follow-up keeps its parent's
  number plus a letter (`0008B-`).
- New page or thin area you're touching: `/spec <surface>/<route>`
  writes a one-time draft from code. Deepen it when you work with it
  and remove its `DRAFT:` marker.
- Branches: none by default (work on trunk). Opt in per change with
  `branch:` in the cmd — for multi-session work, parallel work, or the
  PR gate. Bookkeeping stays on the branch the executor was started
  from; the executor pushes the work branch, you open the PR and merge.

## Skills

Every step is a Claude Code session; the skill sets the role. The
installed skills live in `.claude/skills/` (masters in `spec-kit/skills/`).

| Step | How | What it does |
|---|---|---|
| Explore an idea | `/brainstorm` | Challenges the premise, 2–3 directions, writes a scratch note in `.scratch/brainstorm/`. No code, no specs. |
| Design the change | `/architect` | Reads specs first, decides with you, writes the spec edits, a decision record if needed, and the `NNNN-cmd-*.md` (set `ready` when you approve). Does not implement. |
| Execute | the worker (mf-watch → mf-worker), or by hand: `/cmd-go [NNNN]` in a fresh Claude Code session | Picks the next `ready` cmd (or the one named), claims it (`running`, pushed), implements, updates specs, writes the rst. One cmd per run. |
| Review | `cc-review` ("review cmd NNNN") | Lays the rst against the cmd, checks the code with git, exercises the app, reports. |
| Look back at night | `dream` (`/dream learn`, `clean`, `inspiration`, `report`) | Anchors lessons from recent cmds into the specs, trims a few specs, works out an idea now and then; a report per dream in `docs/dreams/`. Nightly only after the project turns on its actions (the `magnaflow` skill, *Dreaming*). |
| Specs and behavior | `specs` | Loads automatically whenever behavior or specs change — carries the spec-first rule. |

`/brainstorm`, `/architect` and `/cmd-go` only start when you type them; `cc-review`
and `specs` also trigger on their own. Small changes can skip the lane:
any session that edits code follows the one rule above.

## Commands and auditing

- `/spec <surface>/<route> | concepts/<slug>` — one-time draft from
  code (new pages, brownfield gaps), or an explicit spec work order.
- `/cmd-go [NNNN]` — execute the next `ready` cmd by hand (see *Skills*).
- `/spec-drift` — the audit. Writes STATUS.md (an exception report) and
  runs `scripts/spec_lint.mjs` for its "Format problems" section.
  Cosmetic diffs are counted, not listed. It also shows the date of the
  last quality pass (`docs/context/*-quality-pass.md`, see
  `docs/specs/README.md#quality-pass`); older than 30 days is a finding, none yet is not.

Run `/spec-drift` when the repo has moved. Steady state: every
STATUS.md section reads "none" and its `Generated:` date is under 14
days old (older or missing is itself a finding). A finding is an
enforcement gap: fix the gap, never wave it through (why:
[conventions-rationale.md](conventions-rationale.md)).
