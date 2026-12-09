---
title: "Kit skill: a read profile gets no CLAUDE.md, so it needs instructions"
cmd: 0044D-cmd-kit-skill-read-profile-has-no-claude-md.md
done: 2026-12-09
summary: "The kit's magnaflow skill now says a read profile loads no CLAUDE.md and needs an instructions file, with an example; installed copy and zip are in sync. Nothing to do for you."
---

# Result

Docs only: two files of the kit's `magnaflow` skill, their installed
copies and the zip. No code, no spec, no `.magnaflow/` change.

## What changed

- `tools/mf-spec/spec-kit/skills/magnaflow/config.md`, section
  `agent.profiles`:
  - new bullet **`instructions`** (after `access: write`): a `read`
    profile does not load the project's `CLAUDE.md` files and nothing
    reports it; give every `read` profile an `instructions` file that
    names the files to read first; this costs a few reads at the start
    of each conversation or action run.
  - after the bullet list, a minimal `docs/agents/chat.md` example
    (heading plus four lines), modelled on this repo's file, without
    the name MagnaFlow.
  - the YAML example is unchanged: `chat` already had
    `instructions: docs/agents/chat.md`.
- `tools/mf-spec/spec-kit/skills/magnaflow/actions.md`, step 2: one
  sentence after the `profile: <name>` explanation, linking to
  `config.md#agentprofiles`.
- `.claude/skills/magnaflow/config.md` and `actions.md`: overwritten
  from the master.
- `tools/mf-spec/spec-kit.zip`: rebuilt with the line from the root
  `CLAUDE.md`.

## Verified

- `diff -r tools/mf-spec/spec-kit/skills/magnaflow .claude/skills/magnaflow`: no differences.
- `unzip -p` of the zip shows the new text in both `config.md` and
  `actions.md`.
- `node scripts/spec_lint.mjs`: 0 problems.
- `dotnet build` / `dotnet test` were not run: no code was touched.

## Notes for the next session

- The zip recipe runs `git add tools/mf-spec/spec-kit`, so the two
  master files are staged; the installed copies and the zip are
  unstaged. All five files belong in the same commit.
- The anchor `config.md#agentprofiles` is GitHub's slug for the heading
  `` ## `agent.profiles` ``. Nothing checks it; `spec_lint` does not
  look at skill files.
- The example file is placed after the bullet list, not inside the
  `instructions` bullet, to keep the list readable. The bullet says
  "example below".

## Self-answered questions

- **Bump the kit version (1.6 in `KIT.md`)?** No. The profile text was
  added to this skill earlier without a bump, and the update prompt
  always overwrites `skills/magnaflow/`, so projects get the text on
  their next update anyway.
- **Run the whole `0002-update-spec-system.md` on this repo?** No. Only
  two skill files changed, so only `.claude/skills/magnaflow/` was
  overwritten; the other installed copies already matched.
- **May `git add` be run, given that the controller owns git?** Yes.
  The zip recipe in the root `CLAUDE.md` needs it, and the rule forbids
  commit, branch, checkout and push only.
- **Does `docs/specs/concepts/agent-profiles.md` need a correction?**
  No. Its text on `--restricted` and `CLAUDE.md` matches what the skill
  now says.
- **Is a spec update needed under the hard rule?** No. Behaviour did
  not change, only the kit's guidance.
- **What does the example file call the agent?** "the chat", because
  the example path is `docs/agents/chat.md`. A gate profile needs its
  own wording; the skill does not show a second example.
