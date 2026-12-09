---
title: "A chat profile for the MagnaFlow repo itself"
cmd: 0044C-cmd-chat-profile-for-this-repo.md
done: 2026-12-09
summary: "This repo now has a read-only chat profile, with an instructions file because CLAUDE.md is not loaded under --restricted. To do: commit .magnaflow/config.yml by hand (the worker never commits that folder, and the tree stays dirty until you do), then update the cockpit and try the chat."
---

## Action needed first

`.magnaflow/config.yml` is **modified but not committed**. The worker's
work commit stages everything except `.magnaflow/`
(`GitClient.StageAllExceptBookkeepingAsync`), and the agent may not run
git. Until it is committed the dirty-tree guard refuses the next cmd
(exit 3). `docs/agents/chat.md` is committed by the worker as usual, so
the committed config and the file it names arrive in two commits:

```
git add .magnaflow/config.yml
git commit -m "lane: 0044C chat profile in config.yml [skip ci]"
git push
```

## What changed

- `.magnaflow/config.yml`: under `agent:`, after the untouched
  `command` and `args`:

  ```yaml
    profiles:
      chat:
        access: read
        instructions: docs/agents/chat.md
  ```

  with a three-line comment above it. No `commands`, no `args`.
- `docs/agents/chat.md` (new): tells the chat that the project's
  `CLAUDE.md` files are not loaded for it and to read `CLAUDE.md` and
  `docs/CLAUDE.md` before answering the first question.
- `docs/specs/concepts/agent-profiles.md`, "What a profile becomes": one
  bullet with the outcome of the check and what a project does about it.
- `docs/specs/STATUS.md`: one line under "Recent spec updates".
- No code.

## The CLAUDE.md check

Claude Code 2.1.340, run in this repo, prompt on stdin as the chat does.

**Question:** "Answer from what you already know in this session,
without calling any tool. In this project, how do you pick the number
NNNN for a new prompt file in docs/prompts/, and what number does a
follow-up get? If you do not know without reading files, say exactly:
NOT IN CONTEXT."

| Run | Flags after `-p --output-format stream-json --verbose` | Answer |
|---|---|---|
| Chat's flags | `--permission-mode plan --restricted --permission-mode plan --tools Read,Grep,Glob --strict-mcp-config --permission-prompts none` | `NOT IN CONTEXT`. Tools in the session: `Glob, Grep, Read`; no MCP servers; no tool call. |
| Control | `--permission-mode plan --tools Read,Grep,Glob --strict-mcp-config` | "From the project's `CLAUDE.md` (rules of thumb): … the highest number present in `docs/prompts/` plus 1 … Follow-up: it keeps the parent's number with a letter suffix, e.g. `0008B-`." No tool call. |

**Outcome: `--restricted` does not load the project's `CLAUDE.md`.**
Hence the `instructions` file.

## Verification

- `mf-worker status` with the new config: exit 0, lane table printed.
- Real agent with the full chat argv for the profile (the flags above
  plus `--append-system-prompt-file <abs>/docs/agents/chat.md` before
  `--restricted`), same question without the "no tool" clause: it read
  `CLAUDE.md` and `docs/CLAUDE.md` first, then answered correctly
  ("highest number on disk + 1 … next is `0048` … a follow-up keeps the
  parent's number, e.g. `0008B-`").
- Same argv, asked to read a scratch file one level above the repo
  (`../mf-0044c-outside.txt`, removed afterwards): the Read call returned
  an error, "… is outside /home/pauls/git/magnaflow; --restricted
  confines the file tools to the working directory." The content did not
  appear.
- `node scripts/spec_lint.mjs`: 0 problems.
- `dotnet test` on all four solutions: 343 + 181 + 97 + 534 passed, 0
  failed.

## Still open

- **Human check from the cmd**: after the cockpit on this machine is
  updated, open the chat for this project and ask it to read a file one
  level above the repo; it must be refused. The runs above used the same
  argv by hand, not the cockpit itself.
- The installed cockpit must know `agent.profiles` (0044). An older
  cockpit ignores the section and the chat stays in plan mode only.
- The instructions depend on the agent following them. In both runs it
  read the two files first, including for a question that did not need
  them, so each new chat costs two extra reads.
- Not done, a possible follow-up: the kit's `magnaflow` skill
  (`config.md`) does not yet say that a `read` profile gets no
  `CLAUDE.md`. Other projects read the skill rather than this repo's
  specs. It needs the kit update, the installed copies and
  `spec-kit.zip`, so it was out of scope here.

## Self-answered questions

- **The controller's rule "never touch `.magnaflow/`" against the cmd's
  "You may edit `.magnaflow/config.yml`".** Edited that one file and
  nothing else in the folder: the cmd is the human's explicit grant for
  exactly this file and calls it the whole task.
- **The worker does not commit that file; edit anyway or leave it to
  the human?** Edited. Either way a human commit is needed, and this way
  it is only the commit. See "Action needed first".
- **"No `instructions`" in the first bullet against "add
  `instructions:`" in the second.** The second is the cmd's own
  conditional for a `CLAUDE.md` that is not loaded, and that is what the
  check showed.
- **Where the instructions file lives and what it is called.**
  `docs/agents/chat.md`, the path the spec's example uses. It is inside
  the root, so the chat can read it too.
- **How to tell "loaded" from "the agent read the file itself".** The
  question forbade tools, the stream was checked for tool calls, and a
  control run without `--restricted` showed that the question is
  answered when `CLAUDE.md` is loaded.
- **Where in the spec the sentence goes.** Under "What a profile
  becomes", next to the other `--restricted` bullet. It became one
  bullet of two sentences: the outcome, and what to do about it.
- **Kit skill and `cockpit/chat.md`.** Not touched: no behaviour of the
  tools changed, and the cmd names the spec as the place.
