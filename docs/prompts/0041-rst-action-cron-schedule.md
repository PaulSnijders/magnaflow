---
title: "Actions: a cron schedule, and validation per action"
cmd: 0041-cmd-action-cron-schedule.md
done: 2026-12-07
summary: "Actions can now run on a cron schedule (cron: \"0 4 * * 0\"), and a broken action is skipped on its own instead of disabling the whole actions.yml in mf-watch, mf-worker and the cockpit. To do: after the self-update, check a */2 cron action and a bad cron in a real project, and move triferto-forecast's dream-inspiration to cron."
---

# Result

## What changed

- **`CronExpression.cs`** (new), the same in three places with only the namespace different:
  mf-watch, worker-controller and mf-cockpit `Actions/`. It is a five-field parser using a
  `bool[]` per field.
  - It supports names, case-insensitive and also inside ranges.
  - Day-of-week 7 counts as 0.
  - The day fields use the OR rule only when neither one is literally `*`.
  - `Next(after, zone)` walks at most 5×366 days and builds each candidate like
    `ActionSchedule.Occurrence`.
  - `TryParse` rejects an expression that never matches by calling `Next` from 2000-01-01 UTC.
- **mf-watch**
  - `WatchActions.Load` now returns a `WatchActionsFile(Actions, Invalid, Error)` record. `Error`
    is set only for invalid YAML or no `actions:` section, with the same messages as before.
  - Each rule is checked per action, and an action reports only its first broken rule.
  - `WatchAction` gains `Cron`, and `IsScheduled` counts it.
  - `ActionSchedule.NextDue` returns `Cron.Next(lastRunAt ?? watcherStart, zone)` for a cron
    action.
  - `WatchLoop.RunActionsAsync` still keeps one mtime memory. It now records the mtime when the
    file is invalid **or** has at least one invalid action. On an mtime change it logs:
    - the file-level line, or
    - one `actions.yml: action '<name>': <error>; action skipped` line per invalid action.
  - A request for an invalid action is deleted and logged
    `request skipped: action is invalid in actions.yml`.
  - `ConflictAction` uses only valid actions.
- **mf-worker**
  - `ActionsFile.Load`/`Parse` return `ActionsFileResult(Actions, Invalid, Error)`. `Invalid`
    maps each name to its list of `<field> <message>` problems.
  - `ActionDefinition` gains `Cron`, an optional last parameter.
  - `ActionRunner` step 1 refuses an invalid name with exit 2 and
    `<path>: action '<name>': <problems joined "; ">`. Other actions' problems are ignored.
- **Messages in all three tools**
  - The two-schedules rule is now
    `schedule sets <list>; set at most one of every_minutes, at and cron`.
  - The condition rule now reads `… needs every_minutes, at or cron …`.
  - A bad cron gives `cron '<expr>': <parser error>`.
- **mf-cockpit**
  - `ActionLite` and `ActionDto` gain `Error`. `Load` returns every action in file order. An
    invalid one has empty `Kind` and `Schedule`.
  - The schedule text is `cron <expr trimmed>`.
  - `Known` skips invalid actions, so run and log answer 404 for them.
  - The list endpoint gives an invalid row no `last` and `pending: false`.
  - In `project.js`, an invalid row keeps the same five `<td>`s. The schedule and last-run cells
    are merged (`colspan="2"`) and show the error as `action-error`. The row has no buttons, so
    keynav skips it.
  - `types.js` `Action` gains `error`.
- **Kit**
  - `skills/magnaflow/actions.md` covers the cron schedule, the condition line, the
    `dream-inspiration` example, the catch-up and per-action rules, and where to look when an
    action did not run.
  - `SKILL.md` is unchanged, because its summary does not list the schedule fields.
  - I synced `.claude/skills/magnaflow/` from the kit. The other installed copies already matched
    the kit (I diffed them).
  - I rebuilt `spec-kit.zip` with the documented `archive` command. I used a temporary
    `GIT_INDEX_FILE`, so the real index is untouched.
- **Specs**: no change was needed, since they were written ahead. `STATUS.md` has a
  "Recent spec updates" line for 0041.

## Tests

- mf-watch: 177 passed.
  - New `CronExpressionTests`: parsing, every rejection the cmd lists, and the `Next` cases. They
    use a custom CET/CEST zone, plus a summer-offset check.
  - Three cron `ActionScheduleTests`. The existing ones are unchanged.
  - New `WatchLoopActionsTests`:
    - an `at` action runs while a bad cron is logged once over two polls;
    - `at` + `cron` gives the `schedule sets at, cron` message;
    - a request for an invalid action is deleted and logged;
    - a cron action is due at its match, and its `NextActionDue` is set.
- worker-controller: 308 passed.
  - The rule theory now asserts that a valid sibling still loads. New cases cover two schedules
    and a bad cron.
  - New tests: a cron action with a condition parses; all of one action's problems are kept;
    `hello` runs while `bad` has a bad cron; `bad` gives exit 2 with its message.
- mf-cockpit: 471 passed.
  - An invalid action is a row with its error (condition rules, two schedules, bad cron).
  - The row order is checked, with `cron 0 4 * * 0 · if tools/check` as a schedule text.
  - Run and log of an invalid action give 404.
- `node scripts/spec_lint.mjs`: 0 problems.

## Changed existing tests

- mf-watch `An_invalid_condition_skips_…`: it now expects the per-action line ending in
  `; action skipped`.
- mf-watch `An_invalid_actions_yml_is_logged_once_…`: it used an invalid *name* to make the file
  invalid, which is now a per-action error. It now uses invalid YAML.
- mf-cockpit `The_list_reports_a_parse_error_…`: the same change, for the same reason (it used
  `script` + `prompt`).
- mf-cockpit `An_invalid_condition_is_the_inline_error` became
  `An_invalid_action_is_a_row_with_its_error`.

## Not done / uncertain

- **`/spec-drift` was not run as the full skill.** I checked by hand: the four specs the cmd names
  match the code, nothing in `docs/specs` names the changed types or the old messages, and lint is
  green. A full `/spec-drift` in the next session should confirm it.
- **Not checked in a browser.** The invalid-row rendering is checked only by the API tests and by
  reading `project.js`.
- **The human check** from the cmd's Verify section is still open: the `*/2` action, the
  `0 4 * * 9` row, the single log line, and moving triferto-forecast to `cron`.
- **An invalid action and the request queue.** The cockpit never shows it as pending. A
  `.request` written by hand for it is deleted by mf-watch at the next poll.

## Self-answered questions

- **How many problems are reported per action?**
  - mf-watch: the first one only, because the old code stopped at the first rule.
  - mf-worker and the cockpit: all of them, joined by `"; "`, because those tools already
    collected every problem.
  - So the mf-watch log line can name fewer problems than the cockpit row.
- **How errors are worded where the cmd gave no example:**
  - `<field> '<token>' is not a number` for minute, hour and day-of-month. Those fields take no
    names, so "or name" is dropped.
  - `<field> '<item>' has a step that is not a number` (e.g. `*/x`).
  - `<field> '5/2' is not a valid range`: a step after a plain number is outside the spec's
    grammar.
- **Is `@daily` a field-count error?** Yes. It is a single token, so it fails with
  `needs 5 fields …`, the same as the other wrong-count cases.
- **Does a set but invalid `cron` count as a schedule** for the exclusion and condition rules? Yes:
  presence counts, the same as `at` before.
- **How the cockpit shows an invalid action:**
  - The error text has no `action '<name>':` prefix, because the name is already in the row.
  - The schedule and last-run cells are merged with `colspan="2"`.
- **Is a request file for an invalid action pending in the cockpit?** No. Its row shows only the
  error.
- **An invalid name** (`Bad_Name`) is now a per-action error under that key, like any other rule.
- **A null action body** is a per-action error: `script/prompt is missing`.
- **An invalid `on_conflict` action** counts as missing. The conflict falls back to the plain
  notification.
- **Exposing `Invalid` in mf-watch.** I used a record, `WatchActionsFile`, rather than a 3-tuple,
  and it deconstructs to three values.
- **How the zip was rebuilt.** I used a temporary git index rather than `git add` on the real
  index, because the controller owns git state.
