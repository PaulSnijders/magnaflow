---
title: "Cockpit: the release card no longer refetches on run events; release examples probe 127.0.0.1"
cmd: 0055-cmd-release-card-no-run-refetch.md
done: 2026-12-14
summary: "The dashboard's release card now refetches only on actions events and its 15 s timer, no longer on every service log line; the kit's release examples use 127.0.0.1. Nothing to do beyond switching your own release urls from localhost to 127.0.0.1."
---

# Result

## What changed

- `tools/mf-cockpit/src/MagnaFlow.MfCockpit/wwwroot/assets/pages/index.js`:
  removed the `{ kind: "run", refetch: onReleaseEvent }` handler. The
  `actions` handler, `onReleaseEvent` and the 15 s timer are unchanged.
  `grep 'kind: "run"'` on the file finds nothing.
- `tools/mf-spec/spec-kit/skills/magnaflow/config.md`, `release` section:
  the four example `url`s are now `http://127.0.0.1:731x`, and the
  environment bullet has the `127.0.0.1`-not-`localhost` reason, in the
  same wording as `concepts/release.md#the-section`.
- Ran `0002-update-spec-system.md` in effect: copied
  `spec-kit/skills/magnaflow/` over `.claude/skills/magnaflow/` (only
  `config.md` differed). The other installed copies already matched the
  master byte for byte: the three commands, the specs skill,
  `spec_lint.mjs`, `docs/specs/README.md`, `docs/CLAUDE.md` and the
  CLAUDE.md marked span. The kit version stamp was not changed.
- Rebuilt `tools/mf-spec/spec-kit.zip` with the CLAUDE.md recipe. The
  recipe's `git add` left `tools/mf-spec/spec-kit/skills/magnaflow/config.md`
  staged; I made no commit.
- `docs/specs/concepts/release.md`: in the endpoint JSON example,
  `"url": "http://localhost:7310"` became `http://127.0.0.1:7310`.
- `tools/mf-cockpit/README.md`: no change. Its release paragraph names
  neither `run` events nor a `localhost` url.

## Verification

- Cockpit build: 0 errors. Tests: 739 passed, 0 failed.
- `node scripts/spec_lint.mjs`: 0 problems.
- `diff -r` shows the installed magnaflow skill matches the master. The
  zip's copy of `config.md` contains the new `127.0.0.1` lines.

## Left alone

- `config.md` still has `localhost` in the `run` and `stable` sections
  (`--urls http://localhost:7300` and the port-check `url`s). Those are
  not release probes and the cmd limited the change to the `release`
  section. If the same Windows IPv6 issue applies to mf-run's port
  check, that is a separate cmd.

## Self-answered questions

- **Should the `localhost` in the endpoint JSON example of
  `concepts/release.md` change too?** Yes. It was a leftover that
  contradicted the spec's own new note. Only the example changed; the
  endpoint itself did not.
- **Does the spec-kit version stamp go up?** No. This is a wording fix
  to an example in the magnaflow skill and no rule changed.
- **Does the README need aligning?** No. Its release paragraph had no
  `run` or `localhost` mention.
- **Do the tests change?** No. This is a one-line front-end change with
  no C# behaviour change. The existing suite stays green.
