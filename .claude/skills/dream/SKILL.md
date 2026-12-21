---
name: dream
description: Dreaming - the project looks back on its own knowledge while nobody is working. Four dreams - learn (anchor what recent work taught into the specs), clean (make specs shorter and sharper, code examples out, grep-able code references in), inspiration (weekly - find a topic, then work out one or two ideas, report only) and report (tell the user what was dreamed). Each dream writes a dream report in docs/dreams/ and commits. At night only when the project turned on the MagnaFlow actions dream-learn, dream-clean and dream-inspiration; by hand with "/dream learn", "/dream clean", "/dream inspiration", "/dream report", or when the user says "ga dromen", "wat is er gedroomd", "droomrapport".
---

# Dream

This project's deviations from this skill are in `docs/specs/PROJECT.md` under `## dream`; they win.

Dreaming keeps the project's knowledge good: what recent work taught is anchored, what is
empty or double goes, and now and then an idea comes up. It is freer than `/spec-drift`:
drift checks mechanically whether specs and code are in step, a dream judges whether the
knowledge is worth its words.

`/dream <learn | clean | inspiration | report>`. No argument: ask which.

## Rules for every dream

- **Git is the safety net.** Start on a clean tree (dirty: say so and stop). Everything a
  dream changes is one commit, so `git revert <hash>` undoes it. That is why a dream does
  not ask first and does not use a branch.
- **A dream changes only what git can revert, and only docs.** Never code, tests, config,
  cmd/rst/qa/rev files in `docs/prompts/`, `docs/specs/STATUS.md`, `CLAUDE.md` files, or
  anything outside the repo (a board, Notion, mail). What it wants changed there goes in
  the dream report. One exception: an inspiration dream that uses the app may make small
  changes in the stable instance's test data (*inspiration*, step 2).
- **With care.** A dream decides what is probably superfluous, never what is true. A rule
  the code does not show may be an intent that is not built yet: keep it, and report the
  contradiction. When in doubt: leave it and name it in the report.
- **Nobody is watching at night.** Started by an action: no questions, no stopping for one.
- **Language**: the dream report follows the project's rule for artifacts (root
  `CLAUDE.md`); `report` talks in the user's language.
- **First dream**: no `docs/dreams/` yet? Create it with this `README.md` in the same commit:

  ```markdown
  # Dreams

  Dream reports: what the `dream` skill looked at while nobody was working, what it
  changed in the specs and what it came up with. One file per dream,
  `YYYY-MM-DD-<learn|clean|inspiration>.md`, in the same commit as the changes it
  describes. A report is a record of one night and is not edited afterwards; a dream that
  went wrong is undone with `git revert` of its `dream:` commit. An idea from an
  inspiration dream is only an idea: it becomes work through `/architect`.
  ```

What a dream may do, per kind of text:

| Text | A dream may |
|---|---|
| Double descriptions | merge them into the file that owns the subject, link from the other |
| Code retold in prose, code examples, field/endpoint lists | remove after finding the definition in the repo that says it (entity, DTO, DDL, template); keep or add the code reference. No definition in the repo (a table someone else creates, an external API): the list stays |
| `data-ui` hooks and other test hooks, literal user-facing texts (refusals, warnings, tooltips), "deliberately not" notes | keep: browser checks and pinned wording lean on them, and the code does not show that an absence is on purpose |
| Something that looks overtaken or superseded | keep, and report the doubt under *Found*. Only a record that names it as overtaken makes it so |
| Headings | before renaming or merging one, grep its name in `docs/` and the code, and fix every pointer to it in the same dream |
| Code references | fix and verify them (the symbol or path exists) |
| Behavior and business rules | rephrase shorter, never change or drop the meaning |
| The Help half of a spec (above `# Technical`) | fix errors and wording only; it is shown in the app |
| `Why:` lines, `BUG:` lines, `DRAFT:` markers | keep |
| Decisions (`docs/decisions/`) | small corrections as its README allows: a dead link, a typo, a pointer to its successor. Never the reasoning or the outcome |
| Context (`docs/context/`) | as its README allows: correct, merge doubles, remove evident noise. Never what someone said |
| Old prompts, board items | nothing: an archive that is only searched may be large |

**Code references.** A spec keeps a reference an agent can grep for: the symbol name
(class, method, component, endpoint, table), and for a concept the `Code:` line with paths.
Never line numbers. "Implemented in `OrderService.ComputeCutoff`" stays; the ten lines of
example code under it go.

**Condensed files.** When a dream removes a section or more than about a quarter of a
file, it adds one line as its own paragraph at the end of `# Technical` (in a concept:
directly above the `Code:` paragraph, which must stay last):

```markdown
Condensed: 2026-11-20, full version: git show 40fe9cf7:docs/specs/concepts/orders.md
```

The hash is `HEAD` at the start of the dream (`git rev-parse --short HEAD`). Earlier
`Condensed:` lines stay. Reading a spec that carries such a line and missing something:
run that command before assuming.

## learn

What did recent work teach that the next agent should not have to find out again?

1. **Since when**: the date of the newest `docs/dreams/*-learn.md`; none: 7 days.
2. **Read** what happened since: `git log --since=… --stat`, the new `docs/prompts/*-rst-*`
   (decisions taken while implementing, questions the executor answered itself, what was
   skipped), `*-qa-*`, `*-rev-*` (the findings and the **Feedback** section) and new
   `docs/context/` files.
3. **Look for**: knowledge an executor had to discover that no spec says; the same mistake
   or remark more than once; a rule from a cmd or a review that only lives in the lane; a
   spec that sent an executor the wrong way.
4. **Anchor** each lesson in the spec or concept that owns it, in one or two lines, by the
   writing rules of `docs/specs/README.md`. A lesson about how to work (not about the
   product) belongs in a `CLAUDE.md` or a skill: do not edit those, propose the line in the
   report.
5. A spec that contradicts the code, or a bug you run into: report it, fix neither.
6. **New items only once.** Before you write *Found* and *Proposed*, read those sections
   of the learn and clean reports of the last 30 days, and check whether a cmd in
   `docs/prompts/` or an open board item (when the project has a board) already covers the
   point. Already reported or already in hand: not a new item.
7. **Still open**: an earlier item that nothing settled (the file still says it, no cmd,
   no board item, no commit) is listed once more under *Still open*, one line: its report
   and number, and *seen again* with the cmd or rev when new work ran into it. Items seen
   again go first. This is the one place a finding repeats: it is how the user sees what
   keeps costing time. An item older than 30 days drops off the list; if it still matters,
   it was seen again.

A night with no new lesson is a good night: say so in one line. Little is expected;
nothing invented.

## clean

Which words in the specs are not worth keeping true?

1. **Pick small bites**: first the spec files changed since the last
   `docs/dreams/*-clean.md`, then the largest that are over the size guideline of
   `docs/specs/README.md`. Skip a file a clean dream handled in the last 14 days (the
   reports list them) unless it changed since. Add files in that order while they stay
   within about 5,000 words together (`wc -w`), never more than five; a file that is over
   that by itself is the whole dream. Careful beats much: the rest waits for another night.
2. **Per file**, read it next to the code it references, then by the table above:
   implementation retold and code examples out, doubles merged, references verified,
   rules shortened without losing meaning. The question per paragraph: *what would a
   future agent miss if this were gone, that the code does not tell?* Nothing: out.
3. Records: only what you came across while doing this (a dead link, a decision without a
   pointer to its successor). No sweep of the archive.
4. Do not chase a small file: the goal is high value per word, not few words.
5. **Have it checked before you commit**, by a reader that did not do the cleaning: per
   changed spec one fresh subagent that gets the old version (`git show HEAD:<path>`), the
   new one and the table above, and no account of what you did or why. Its question: which
   rule, number, condition, exception or reason of the old text is in neither the new
   text, another spec, nor plainly in the code; which rephrasing changed a meaning; which
   pointer to this file is now dead. Put back what it finds, in the old wording. Without
   subagents: do this pass yourself per file, old text first, after all the cleaning is done.
6. **The *Removed* list** of the report: per removed section or list one line, what went
   and where that knowledge is now (the symbol, the path, or the other spec). Something you
   cannot write that line for is not removed.

## inspiration

Dream about what would make this product better for the people who use it. Once a week,
and with time: first find a topic, then work out the one or two ideas that are worth it.
Fewer, riper ideas beat many loose ones.

### Step 1: find a topic

1. **Know what is already moving**, so you do not dream what is being built or was just
   decided: the open board items when the project has a board (read only), the cmds in
   `docs/prompts/` at `ready`, `running` or `questions`, the cmds done in the last two
   weeks, the newest files in `docs/context/` (two weeks) and any folder of open customer
   questions the project keeps, and earlier `docs/dreams/*-inspiration.md` (no repeats; an
   idea a decision already weighed and rejected needs a new argument). Also
   `docs/specs/_overview.md` for the whole, when there is one.
2. **Use the app** before you dream up anything: ideas come from how it feels, not only
   from what the specs say. With a browser (at night the worker's Playwright tools,
   `mcp__playwright__*`; by hand whatever browser the session has), open the project's
   stable instance (`run.stable` in `.magnaflow/config.yml`; never the dev servers, a cmd
   run may stop them), log in the way the project's `CLAUDE.md` says agents log in (a dev
   login, a test account) as the role of the people you dream for, and do one or two of
   their real jobs from start to end, the way the context files say they work. Notice where
   you have to click a lot, look something up on another page, remember a number, wait,
   or do not understand what you see.
   - **Small changes are part of using it**: save a value, take a decision, add a line,
     to feel the whole flow and see what the app answers. Keep them small (a row or a
     decision, never an import, a bulk action or a change of settings), put back or delete
     what you made where the app lets you, and list in the report what you changed and
     what you left behind. This is the stable instance's test data; a dream still changes
     nothing in the repo but docs.
   - **Never a live system**: a page that writes to something outside the instance's own
     test data (a board that production uses too, a link to another system) is read at
     most; create, change or comment on nothing there. The project's `CLAUDE.md` names
     such pages; when in doubt, do not click.
   - Do not start or stop services. No browser, no stable instance, or it does not answer:
     dream from the specs and say so in the report.
3. **Candidates**: write down four to six, one line each: the idea, and why it is not
   already moving (no board item, no cmd, not what the last meeting decided). One that
   overlaps something in flight is dropped here, or kept only as a remark on that item.
4. **Choose one or two**: the ones that help a real person in a real job most, lean on
   something the customer or the users said (a context file, an open question), and have
   a small first version.

### Step 2: work them out

5. Per chosen idea, go back into the app and the code for that flow: walk it again in
   detail, look at the data on stable that it would use, and read the services and specs it
   builds on. Then write:
   - **What and for whom**: who does what better, in their words, with a concrete example
     from the data you saw.
   - **Smallest version**: what alone already helps, and what can wait.
   - **Builds on**: the existing code (symbols) and specs, and what is new.
   - **Open questions for the customer**: what you cannot decide from here, phrased so the
     product owner can ask it as it is.
   - **Risks and doubt**: where it may clash with what is moving, or why it may be wrong.
6. **Report only.** No spec, no cmd, no board item. The user turns an idea into work.
   The report gets a *Walked* section: the pages and the role, the jobs you did, what you
   changed in the test data and what is left of it, and what was awkward, slow or unclear,
   also when it led to no idea. A *Candidates* section lists the ones not chosen, one line
   each. A plain bug you ran into goes under *Found*: walking the app finds real bugs, look
   for them on purpose.

This report may read like a dream: free, concrete, a little bold.

## The dream report

`docs/dreams/YYYY-MM-DD-<learn|clean|inspiration>.md` (a second one the same day:
`-2`). Short, written to be read over coffee: say what the dream was about, not every edit
(the diff has those).

```markdown
# Dream <kind>, <date>

<Two or three sentences: what this dream was about.>

## Still open         (learn only: earlier items nothing settled, seen-again ones first)
## Changed            (per file one line: what and why; "nothing" is a fine dream)
## Removed            (clean only: per removed section or list, where the knowledge is now)
## Kept on purpose    (what looked superfluous but stayed, and why)
## Found              (F1, F2…: contradictions between spec and code, bugs, dead ends)
## Proposed           (P1, P2…: lines for CLAUDE.md or a skill, a cmd worth writing)
## Walked             (inspiration only: pages, role, jobs done, test data changed, what was awkward)
## Candidates         (inspiration only: the ideas not chosen, one line each)
## Ideas              (inspiration only: the one or two worked out)
```

**No links that can break.** Name files and headings as code (`docs/specs/concepts/orders.md`,
heading *Cutoff*), never as a markdown link or a `file.md#anchor`: a report is never
edited afterwards, so a link in it would rot. In the specs a dream edits, links do get
checked (*Finish a dream*).

Leave out an empty section. Number the items of *Found* and *Proposed* and write each so a
fresh session can do it from that item alone: the file and the symbol, what is wrong, and
what done looks like. "Do F3 of `docs/dreams/2026-11-21-learn.md`" must be enough.

## Finish a dream

1. When specs changed: run `node scripts/spec_lint.mjs` and fix what your edits broke:
   zero problems from your edits, broken anchors included. A problem that was there
   before stays, and goes under *Found*.
2. Commit the changed docs and the report together, only your own paths:
   `dream: <kind> <date> [skip ci]`, with the attribution line of the root `CLAUDE.md`
   when it has one. A dream that changed nothing still commits its report.
3. By hand: push as the project does. At night the watcher pushes. The tree is clean
   afterwards.

## At night

Dreaming at night is **off unless the project turns it on**: the kit installs this skill,
never the actions. Turning it on is the recipe *Dreaming* in the `magnaflow` skill's
`actions.md`: three actions in `.magnaflow/actions.yml` (`dream-learn`, `dream-clean`,
`dream-inspiration`), each its own fresh session with its own time limit; their times set
the order, learn before clean. Turning one off is removing its action; the skill stays and
does nothing. Whether a night dreams at all is the action's `condition`, not this skill's:
learn and clean run every night with work (`commits-since 16 dream: review: lane:` skips
one without), inspiration once a week by its `cron`. A dream that is started, dreams; the
cockpit button and `/dream <kind>` by hand always do.

## report

For the morning, in the conversation; writes nothing. It tells what was dreamed **and
checks it**: a dream works unattended on the project's knowledge, so somebody looks at
what it did before it is trusted.

1. `git pull` first: the dreams are committed by the worker, so without it the report looks
   at an old checkout. A dirty tree or a pull that fails: say so and stop.
2. The dream commits since the last time the user was here: those the pull brought in, and
   otherwise the last 24 hours (after a weekend 72):
   `git log --since="24 hours ago" --grep="^dream:" --format="%h %s"`. None: say why
   from `.magnaflow/actions/dream-<kind>.last.yml` (skipped by its condition, refused,
   failed, or not run), or that dreaming is not turned on.
3. **Check each dream** against its diff (`git show <hash>`), not against its own report:
   - *Stayed in its lane?* Only docs it may touch (the table above); nothing in code,
     `docs/prompts/`, `STATUS.md`, a `CLAUDE.md`; no file deleted or renamed. An
     inspiration dream: only its report. Anything else is a finding by itself.
   - *Nothing lost?* Read what was removed. For each removed rule, paragraph or section:
     is it really in the code, or still said elsewhere in the specs? Check the larger
     removals by grepping the symbol or the rule. A rule that was only in the spec and is
     now gone is the worst a dream can do. A clean dream's *Removed* list says where each
     thing went: check a sample of its lines, and all of the diff only when the sample
     fails or the list is missing.
   - *Meaning kept?* Where a rule was rephrased, does it still say the same: same
     condition, same exception, same number?
   - *What was added true?* A lesson a learn dream anchored: does the rst, rev or code it
     came from say that, and is it in the spec that owns it?
   - *Form*: the Help half untouched except for errors; `Code:`, `Why:`, `BUG:` and
     `DRAFT:` lines still there; references point at symbols that exist; a `Condensed:`
     line where much was cut, and its `git show` command works; `node scripts/spec_lint.mjs`
     clean.
   - *Honest report?* Does the dream report tell what the diff did, or is something
     changed that it does not mention?

   This is a check, not a second dream: do not improve the specs here.
4. **Tell**, per dream, in plain language and short: what it was about, what changed
   (files, lines out and in), a verdict (**good**, **look at** with the points, or
   **revert** with the reason), what needs the user's eyes (*Still open* first, then
   *Found* and *Proposed*), and the ideas. Say what you could not check.
5. **End with the pick list**: the *Still open*, *Found* and *Proposed* items by their
   number, each with where you would send it, and ask the user per item:
   - **board** (when the project has one) or **cmd**: real work that stands alone (a bug,
     a cmd worth writing). On the user's yes it becomes a board item as the project's
     board README describes, or a cmd through `/architect`, with the item's text and the
     path of the dream report.
   - **here**: a line or two (a proposed `CLAUDE.md` or skill line, a dead comment): do it
     in this conversation on the user's yes.
   - **own chat**: what needs thinking with the user first; the numbered item is its brief.
   - **drop**.

   An item that is already on the board or already done: say so, do not offer it again.
6. Change nothing yourself. For a dream that went wrong, propose `git revert <hash>`, or
   for one wrong edit in a good dream the line to put back, and do it when the user says
   so. When a dream went too far or not far enough in a way that will repeat, that is
   feedback for this skill: propose the line to change (in the kit, or under `## dream`
   in `docs/specs/PROJECT.md`).
