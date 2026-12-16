---
title: "Spec kit 1.8: kit skills are kit-owned, and a kit-update action updates a project unattended"
cmd: 0058-cmd-kit-skills-kit-owned-and-kit-update.md
done: 2026-12-16
summary: "Kit master is now 1.8: every kit skill is overwritten on update (project edits found via git history move to PROJECT.md, own variants are left alone), 0002 has an Unattended mode, and adopt/update add a manual kit-update action; this repo declares its three skills as own variants. To do: the installed-copy sync and zip rebuild happen at the branch-release, then try kit-update in one project."
---

# 0058 — rst

## What changed

Kit master only (`tools/mf-spec/`) plus this repo's `docs/specs/PROJECT.md`.
No tool code. Per the cmd, 0002 was **not** run on this repo and
`spec-kit.zip` was **not** rebuilt (branche-1; both wait for the
branch-release).

- `spec-kit/0002-update-spec-system.md`
  - Step 2 overwrites "every folder under `spec-kit/skills/` except
    `magnaflow/`" (cites decision 0031); a skill the kit does not ship is
    never touched. New **Own variants** paragraph (`- <skill>: own
    variant` under `## Own variants` → left alone, named in summary).
    New **Find project edits** procedure: `git log --format='%h %s'`,
    kit commits = `chore: update spec system` or the 0001 adoption
    commit, `git show <hash> -- <file>` for the rest; move as a rule
    under `## <skill>` (other files: heading named after section/file),
    drop when covered or obsolete, one summary line per edit with its
    commit; no non-kit commit → content-only compare.
  - Step 4 no longer "ensures present" the three skills; only the
    `.scratch/` line in `.ignore` remains there.
  - Step 6 applies step 2's own-variant check + compare to `magnaflow`,
    then 0001 step 5d (ensure `kit-update`, never rewrite it).
  - Step 7: dropped the "architect skill gets the 1.2→1.3 bullets"
    exception; added `PROJECT.md` receiving the `## <skill>` rules.
  - New `## Unattended` section and `## From 1.7 to 1.8` section.
  - "From 1.5 to 1.6" brainstorm bullet and "From 1.2 to 1.3" architect
    bullet reworded: step 2 now overwrites those skills, an own variant
    is left alone, the old repair text kept for reference.
  - Version references 1.7 → 1.8; last step points to Unattended for
    the commit.
- `spec-kit/0001-adopt-spec-system.md`: step 2's skill bullet now says
  kit-owned (decision 0031), tuned through `PROJECT.md` `## <skill>`,
  own-variant escape hatch. New step **5d** with the verbatim
  `kit-update` block, add-only-when-missing, create file with
  `actions:`, append at end of the map.
- Every `spec-kit/skills/*/SKILL.md` (architect, brainstorm, cc-review,
  magnaflow, specs): the identical line right under the H1, "This
  project's deviations from this skill are in `docs/specs/PROJECT.md`
  under `## <name>`; they win." Existing PROJECT.md mentions in `specs`
  (about the README) and `magnaflow` (Rules list) were left in place.
- `spec-kit/docs/specs/PROJECT.md` template: lists every kit skill as
  replaced, `## <skill>` heading example, an Own-variants paragraph and
  an empty `## Own variants` section ("None.").
- `spec-kit/docs/specs/README.md`: stamp 1.8; "Project rules" lists all
  kit skills, `## cc-review` example, own variants, decision 0031.
- `spec-kit/skills/magnaflow/actions.md`: one paragraph on `kit-update`
  before `## Rules`.
- `spec-kit/KIT.md`: version 1.8, "brought to 1.8", Update bullet
  mentions `kit-update`, a 1.8 paragraph, Contents table (skills row
  kit-owned with own-variant note; new `kit-update` row), MagnaFlow
  parts list includes the action.
- `tools/mf-spec/README.md`: paragraph after the install prompt —
  after the first install, updating is the `kit-update` action; adopt
  list mentions kit-owned skills (0031) and the action.
- `tools/mf-spec/system.md`: current version 1.6 → 1.8 (was stale),
  `kit-update` in the MagnaFlow parts, ownership paragraph extended
  (every kit skill is a kit file, history-based move, a project owns
  only what the kit does not ship plus declared own variants; 0031).
- `docs/specs/PROJECT.md` (this repo): `## Own variants` with the three
  lines and the reason; "Nothing yet." removed.

`node scripts/spec_lint.mjs`: `spec_lint: 0 problem(s)`.

## Dry run

Scratch repo under the git-ignored `bin/dryrun0058/` of this checkout
(the sandbox blocks paths outside the working directory; removed
afterwards, tree checked clean of it). Setup: the HEAD (1.7) kit from
`git archive` installed by hand — README stamp 1.7, commands, all five
skills, lint, docs/CLAUDE.md, PROJECT.md template, CLAUDE.md span,
`.gitignore` MagnaFlow lines, `.ignore` with `.scratch/`,
`.magnaflow/config.yml` — committed as `chore: update spec system`
(c298958), then `review: use our staging URL` (d1848cd) appending one
line to `.claude/skills/cc-review/SKILL.md`. Then the working-tree
master copied to `docs/spec-kit/` and the new 0002 followed in
Unattended mode (file copies scripted, judgement by hand).

Result: `git log` on the installed kit files showed only d1848cd as a
non-kit commit; its diff became a rule under `## cc-review` in
`PROJECT.md`; cc-review byte-identical to the master afterwards;
`.magnaflow/actions.yml` created with the `kit-update` block; one
commit 4b1184c, `git status --porcelain` empty.

Summary of run 1 (commit body and final message):

```
Spec kit 1.7 -> 1.8, unattended.

Overwritten (kit-owned): docs/specs/README.md; .claude/skills/specs,
architect, brainstorm, cc-review and magnaflow. Unchanged: /spec,
/spec-drift, /cmd-go, spec_lint, docs/CLAUDE.md, the CLAUDE.md span.
Project edits:
- cc-review: moved "use our staging URL" (d1848cd) to PROJECT.md
  under ## cc-review.
Own variants: none.
MagnaFlow: yes (.magnaflow/config.yml exists); ignore lines present;
added the kit-update action to .magnaflow/actions.yml (new file).
Skipped for a human run: "From 1.1 to 1.2" - docs/specs/concepts/design.md
has no engineering principles or Quality baseline section (no design.md).
Root CLAUDE.md: well under 1,000 words.
```

Summary of run 2:

```
Spec kit 1.8 -> 1.8, unattended.
All kit files already match the kit; no project edits found (the only
non-kit commit on a kit file, d1848cd, is already a rule in PROJECT.md
and the installed cc-review equals the kit). kit-update already present,
left unchanged. Skipped for a human run: "From 1.1 to 1.2" (no design.md).
No changes, no commit.
```

Run 2 indeed made no commit and left the tree clean.

Dry-run caveats:
- `magnaflow/conditions/commits-since.cmd` showed up as changed in run 1
  only because of line endings: the setup took the 1.7 copy from
  `git archive` (LF) and run 1 copied the master from this working tree
  (CRLF on that file). A real install takes both from the zip; not a kit
  issue, but the first real kit-update in a Windows-made checkout may
  show the same EOL-only churn on that file.
- Run 2 surfaced a subtlety: d1848cd stays in the file's history
  forever, so every later update sees a non-kit commit. The procedure
  handles it ("already covered" → the rule is in PROJECT.md, the file
  equals the kit → nothing to do), but a cheaper agent might re-report
  it each time. Step 2 only runs the history check "for each file …
  that differs from the new kit's copy", which avoids this when nothing
  changed; it will re-read d1848cd on every kit release that changes
  cc-review. Acceptable; worth watching in real action logs.
- The dry run was me following the prompt, not an independent agent
  with the action's prompt; the human verify step (kit-update from the
  cockpit after the release) is the real test.

## Self-answered questions

- **Heading for project edits in non-skill files** (the cmd defines
  `## <skill name>` only for skills): kept the existing rule, a heading
  named after the section or file it changes.
- **Pre-1.0 "untrack `.magnaflow/<id>/` in its own commit" vs.
  "one commit" in unattended mode:** unattended, it goes into the single
  `chore: update spec system` commit and is named in the summary.
- **"From 1.5 to 1.6" unattended when `.scratch/` is empty or absent:**
  applied (nothing becomes untracked); skipped only when files would
  turn up untracked.
- **Other places that would ask the user unattended** (e.g. "From 1.1
  to 1.2" is named, but nothing else): general rule added — take the
  choice that changes least and name it in the summary.
- **Where `kit-update` goes in an existing `actions.yml`:** appended at
  the end of the `actions:` map with the file's indentation (0001 5d).
- **Does an existing project `PROJECT.md` get the template's new
  `## Own variants` section?** No: it is project-owned (step 7); "From
  1.7 to 1.8" says a project that wants one writes it.
- **Empty own-variants list in the kit template:** a heading with
  "None." rather than a commented example line, so no agent mistakes an
  example for a declaration.
- **0001's "after that they belong to the project" wording** (not named
  in the cmd but contradicting decision 0031): rewritten to kit-owned.
- **This repo's PROJECT.md intro** still says only "the `specs` and
  `magnaflow` skills" are replaced; left as is because the cmd scopes
  the change to the `## Own variants` section and the file is
  project-owned.
- **Specs:** `tools/mf-spec/` is not a surface in our specs, so no state
  spec changed.
- **Dry-run commits:** made only in the scratch repo (the Verify asks
  for them); nothing committed in this repo.

## Not done / for the next session

- Installed-copy sync (0002 on this repo) and `spec-kit.zip` rebuild:
  at the branch-release, per root CLAUDE.md. With the new own-variant
  lines, that run must leave this repo's architect, brainstorm and
  cc-review alone — a good first live check of the rule.
- `kit-update` reads the zip from `main`, so it only delivers 1.8 after
  the release has pushed the rebuilt zip.
- Pre-existing, untouched: 0002 step 6's untrack recipe re-adds only
  `.magnaflow/config.yml`, not `actions.yml`.
