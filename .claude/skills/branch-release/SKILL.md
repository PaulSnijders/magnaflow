---
name: branch-release
description: Roll the current work branch (branche-N) into main - sync the installed spec-system copies with the kit master, rebuild spec-kit.zip, lint and test, merge to main, push, and open branche-N+1. Use when the user says "rol branche-N uit", "merge naar main", "release de branche" or "nieuwe branche".
---

# Branch release: branche-N → main → branche-N+1

Work happens on `branche-N` (N = 1, 2, …); now and then it rolls into
`main`. The spec-first rule still holds per commit on the branch — every
behaviour change carries its own spec update. What waits for the release
is the dogfooding of the spec kit: the installed copies in this repo and
`tools/mf-spec/spec-kit.zip`, which the install prompt downloads from
`main`.

Stop and report at the first step that fails; never force anything.

## 1. Preconditions

- The current branch is `branche-N`. On `main` or anything else: stop.
- The working tree is clean (`git status --porcelain` empty).
- `git fetch`. Push `branche-N` if it is ahead of its origin; stop if it
  is behind or diverged.
- No file in `docs/prompts/` has `status: running` — the worker is busy.
  List any `status: ready` ones in the summary; they stay on the branch.
- If `origin/main` has commits not in `branche-N` (hotfixes), merge
  `origin/main` into `branche-N` first and push.

## 2. Spec kit

If `git diff --quiet origin/main...HEAD -- tools/mf-spec/spec-kit`
reports changes:

1. Bring the installed copies in line with the master, as
   `tools/mf-spec/spec-kit/0002-update-spec-system.md` steps 2, 3 and 6
   do (overwrite only — this repo's project edits live in
   `docs/specs/PROJECT.md`): `docs/specs/README.md`,
   `.claude/commands/{spec,spec-drift,cmd-go}.md`,
   `.claude/skills/specs/`, `.claude/skills/magnaflow/`,
   `scripts/spec_lint.mjs`, `docs/CLAUDE.md`, and the marked span in
   `CLAUDE.md`.
2. The version in `KIT.md` and in the `spec-kit version` comment of both
   READMEs must agree. If the kit changed behaviour since main and the
   version did not move, ask the user whether to bump it.
3. Rebuild the zip (bash):
   `git add tools/mf-spec/spec-kit && git -c core.autocrlf=false archive --format=zip --prefix=spec-kit/ -o tools/mf-spec/spec-kit.zip $(git write-tree --prefix=tools/mf-spec/spec-kit/)`
   and check that `unzip -l` lists as many files as
   `git ls-files tools/mf-spec/spec-kit`.
4. Commit as `chore: update spec system` and push.

No kit changes: say so and skip.

## 3. Gate

- `node scripts/spec_lint.mjs` is green.
- Every `build.commands` and `test.commands` entry of
  `.magnaflow/config.yml` passes (run them in that order, in the
  background if long).
- `docs/specs/STATUS.md`: list open `hotfix:` debt lines. They do not
  block, but say them.

## 4. Confirm

Show in a few lines: the commits since main (`git log --oneline
origin/main..HEAD`), whether the kit was synced, the gate result. Then ask
one question: merge `branche-N` into main and push?

## 5. Merge and next branch

On a yes:

```bash
git checkout main && git pull --ff-only
git merge --no-ff branche-N -m "release branche-N: <one-line summary>"
git push
git checkout -b branche-<N+1> && git push -u origin branche-<N+1>
```

Leave `branche-N` as it is. End with one reminder: switch the worker's
checkout to `branche-<N+1>` in the cockpit (Git card), or it keeps
working on `branche-N`.
