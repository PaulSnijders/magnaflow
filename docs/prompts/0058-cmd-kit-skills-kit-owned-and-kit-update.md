---
title: "Spec kit 1.8: kit skills are kit-owned, and a kit-update action updates a project unattended"
status: done
created: 2026-12-16
decisions:
  - docs/decisions/0031-kit-skills-are-kit-owned.md
attempts: 1
---

## Context

Decision `docs/decisions/0031-kit-skills-are-kit-owned.md`: the update
prompt overwrites every skill the kit ships, after moving a project's
own edits to `docs/specs/PROJECT.md`, and it can run without a human, as
a MagnaFlow action, so updating every project no longer means pasting
the install prompt into each one. Read the decision first.

Today `tools/mf-spec/spec-kit/0002-update-spec-system.md` step 2
overwrites `skills/specs/` and (step 6) `skills/magnaflow/`, but step 4
only *ensures present* `architect/`, `brainstorm/` and `cc-review/` and
then leaves them alone. Projects run kit 1.4 to 1.6 and old skill copies
(cc-review from October in most of them).

This cmd changes only the kit (`tools/mf-spec/`) and this repo's
`docs/specs/PROJECT.md`. No tool code. The cockpit button for all
projects is cmd 0059.

## Task

1. **Kit-owned skills (0002 step 2).** Move `architect/`, `brainstorm/`
   and `cc-review/` from step 4's "ensure present" to step 2's
   overwrite list, next to `skills/specs/`. Generalise it as "every
   folder under `spec-kit/skills/`" (except `magnaflow/`, which stays
   behind step 6's MagnaFlow question), so a skill the kit adds later is
   covered without editing this list. A skill folder that is not in the
   kit (a project's own skill, e.g. `dream/`) is never touched.
2. **Find local edits before overwriting.** Extend step 2's compare for
   skills (and keep it for the other overwritten files) with git
   history: `git log --format='%h %s' -- <installed file>`. A commit
   whose subject is not a kit update (`chore: update spec system`, or
   the adoption commit of `0001`) may hold a project edit; read its diff
   (`git show <hash> -- <file>`). For each project edit found:
   - still meaningful and not already covered by the new kit text →
     write it as a rule (not a diff) in `docs/specs/PROJECT.md` under
     `## <skill name>` (create the heading when missing; merge with what
     is there);
   - already covered by the new kit text, or about something the kit no
     longer has → drop it;
   - list every moved or dropped edit in the summary, one line each,
     with the commit it came from.
   A file that differs without any non-kit commit (copied by hand, or
   history lost) is compared on content alone, as today.
3. **Own variant.** If `docs/specs/PROJECT.md` has a line
   `<skill>: own variant` under a heading `## Own variants`, the update
   leaves that installed skill alone and says so in the summary. Add
   this rule, with the heading, to the kit's `docs/specs/PROJECT.md`
   template text (as an option, the list empty) and to step 2.
4. **Kit skills read PROJECT.md.** Each `SKILL.md` under
   `spec-kit/skills/` gets one line near the top: "This project's
   deviations from this skill are in `docs/specs/PROJECT.md` under
   `## <name>`; they win." (`specs` and `magnaflow` may already say
   something like it; make it the same line everywhere.)
5. **Unattended mode.** Add a section `## Unattended` to 0002. It
   applies when the prompt says so (the `kit-update` action does):
   - ask nothing. Step 6's MagnaFlow question is answered by the repo:
     yes when `.magnaflow/config.yml` exists. "From 1.1 to 1.2"
     (design.md sections) is skipped and named in the summary as an
     open question for a human run;
   - "From 1.5 to 1.6" changes `.gitignore` so `.scratch/` files may
     appear untracked; unattended, skip that step when it would leave
     untracked files, and name it in the summary (an action that leaves
     the tree dirty fails);
   - end with a clean tree: one commit `chore: update spec system` with
     the summary as its body, or no commit when nothing changed. Do not
     push (mf-watch's git sync pushes after the action). Delete the
     `docs/spec-kit/` copy before committing, as the last step already
     says;
   - the summary is also the agent's final message, so it lands in the
     action log.
6. **The kit-update action.** 0002 step 6 (MagnaFlow yes) ensures an
   action `kit-update` in `.magnaflow/actions.yml`: add it when the
   name is missing (create the file with `actions:` when there is
   none, and keep the `!.magnaflow/actions.yml` ignore line rule of
   step 5b); never change an existing `kit-update`. Do the same in
   `0001-adopt-spec-system.md`'s MagnaFlow step. The definition:
   ```yaml
     kit-update:
       description: Update the MagnaFlow spec kit from magnaflow main, unattended
       timeout_minutes: 60
       prompt: |
         Update the MagnaFlow spec kit in this repo, unattended.
         Download https://github.com/PaulSnijders/magnaflow/raw/main/tools/mf-spec/spec-kit.zip,
         unpack it into docs/ so docs/spec-kit/ holds the kit (replace an existing
         docs/spec-kit/), and delete the zip. Then follow
         docs/spec-kit/0002-update-spec-system.md in its Unattended mode.
         Nobody is watching: do not ask. Leave the working tree clean.
   ```
   The prompt stays this short on purpose: what the update does lives in
   0002, so a kit release changes behaviour without touching any
   project's `actions.yml`. Manual only, no schedule.
7. **Kit docs.** `KIT.md` (version 1.8, a `From 1.7 to 1.8` section in
   0002 describing items 1–6 for a repo coming from 1.7: run the
   compare on the three skills and add the action), the version stamp in
   `spec-kit/docs/specs/README.md`, the kit's magnaflow skill
   `actions.md` (one short paragraph: `kit-update`, what it does, that it
   is manual and that the cockpit can start it for every project),
   `tools/mf-spec/README.md` (the "Install or update" section: after the
   first install, updating is the `kit-update` action) and
   `tools/mf-spec/system.md` where it says which installed files a
   project owns. Cite decision 0031 where the ownership rule is stated.
8. **This repo.** Add to `docs/specs/PROJECT.md`:
   ```markdown
   ## Own variants

   - architect: own variant
   - brainstorm: own variant
   - cc-review: own variant
   ```
   with one sentence why: this repo's copies are written for the
   MagnaFlow tools themselves (CLI tools, the live lane, the cockpit),
   and the kit master is their generic sibling. Keep "Nothing yet." out
   of the file once something is in it.

## Must not change

- Project-owned files stay untouched (0002 step 7's list), apart from
  the `## <skill>` sections and the action this cmd adds.
- A project skill that the kit does not ship is never touched.
- An existing `kit-update` action is never rewritten.
- No tool code, no new dependency.
- On `branche-1` the installed-copy sync and the `spec-kit.zip`
  rebuild wait for the branch-release (root `CLAUDE.md`, Dogfooding):
  do not run 0002 on this repo and do not rebuild the zip in this run.

## Verify

- `node scripts/spec_lint.mjs` green.
- A dry run in a scratch repo in the scratchpad: a minimal 1.7 kit
  install (README stamp, `.claude/skills/cc-review/SKILL.md` with one
  commit `chore: update spec system` and one later commit `review: use
  our staging URL` that adds a line, `.magnaflow/config.yml`). Follow
  the new 0002 in Unattended mode against the master folder (copy
  `tools/mf-spec/spec-kit` to `docs/spec-kit/` instead of
  downloading). Expect: cc-review overwritten with the master, the
  staging-URL rule under `## cc-review` in `PROJECT.md`, the
  `kit-update` action in `actions.yml`, one commit with the summary as
  body, a clean tree. Run it a second time: no commit. Put both
  summaries in the rst.
- By the human, after the branch-release: start `kit-update` from the
  cockpit in one project (or paste the install prompt once in a
  project that has no action yet) and read the action log.

## Not in scope

- The cockpit button that starts `kit-update` in every project: cmd 0059.
- A schedule or version condition on `kit-update`: first see the button
  work a few times.
- Removing the `cc-review` plugin from claude.ai: the human does that
  once the-thing has its own copy.
