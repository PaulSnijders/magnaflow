---
title: "Actions: a cron schedule, and validation per action"
status: done
created: 2026-12-07
attempts: 1
---

## Context

An action can run daily (`at: "HH:mm"`) or on an interval
(`every_minutes`), but not on a given weekday. Projects work around that
with a condition script: triferto-forecast added
`scripts/actions/weekday.sh` + `.cmd` so `dream-inspiration` runs only
in the night of Saturday to Sunday. This cmd adds a third schedule,
`cron: "<5-field expression>"`, in local time like `at`.

It also makes validation **per action**. Today one invalid action makes
the whole `actions.yml` invalid in all three tools: mf-watch skips every
action, the cockpit shows only the error, and the worker refuses every
name. A typo in a new `cron` must not silence the nightly jobs that
already work. The user chose per action for every rule, not only for
`cron`.

The specs are written ahead and are the contract. Read them first:

- `docs/specs/concepts/actions.md`: "The file" (the `cron` field and the
  per-action validation bullet), "When an action runs" (the `cron` due
  rule), the new **Cron** section, and Condition (a skip settles a
  `cron` slot).
- `docs/specs/worker/action.md`: Order step 1 and the exit-code table.
- `docs/specs/watch/mf-watch.md`: One poll, step 5.
- `docs/specs/cockpit/project.md#actions`: the schedule text and the
  invalid-action row.

Design choices settled here, so the run does not have to make them:

- **No cron library.** None is in the stack. A five-field parser plus
  "next match" is about 100 lines, and Cronos or NCrontab would be a new
  dependency in three projects for that. One file, `CronExpression.cs`,
  **identical** in all three tools (only the namespace differs), like
  the rest of the file format ("duplicated rather than referenced").
  The full tests live in mf-watch. The other two test only that their
  loader uses it.
- **Due = the first match after the baseline is at or before now.** The
  baseline is the same as for `at`: the later of `run_at`/`skipped_at`,
  else the watcher's start. That is exactly `at`'s rule ("the last run
  was before the most recent occurrence"), so it needs only `Next`, not
  a backwards search, and it needs no catch-up logic of its own. It does
  mean a weekly action missed on Sunday runs once at the next poll after
  the machine is back, even days later. The spec says so.
- **Day-of-month OR day-of-week** when both are restricted (standard
  Vixie cron). Names (`sun`–`sat`, `jan`–`dec`) are in: they cost a
  lookup table.
- **"Never matches" is a validation error** (`0 0 31 2 *`). The check is
  `Next` from a fixed date: no match within 5 years. It needs no extra
  code beyond `Next`, and otherwise the action would silently never run.
- **DST**: each candidate local wall time becomes an instant the way
  `ActionSchedule.Occurrence` already does it for `at`
  (`zone.GetUtcOffset(local)`). Do not add special handling.
- **Per-action validation keeps the file-level errors as they are**:
  invalid YAML and a missing `actions:` section still invalidate
  everything, with today's messages.

## Task

### 1. The parser: `CronExpression.cs` (three identical copies)

Paths: `tools/mf-watch/src/MagnaFlow.MfWatch/Actions/CronExpression.cs`,
`tools/worker-controller/src/MagnaFlow.WorkerController/Actions/CronExpression.cs`,
`tools/mf-cockpit/src/MagnaFlow.MfCockpit/Actions/CronExpression.cs`.

- `public static bool TryParse(string text, out CronExpression? cron, out string? error)`.
  The fields are split on whitespace and must be exactly 5. Each field
  is a list of items (`*`, `n`, `a-b`, `*/s`, `a-b/s`), with names for
  month and day-of-week (case-insensitive, also inside ranges:
  `mon-fri`). Each field becomes a set (a `bool[]` or bitmask). Day-of-week
  7 becomes 0. Remember whether day-of-month and day-of-week were
  literally `*`, for the OR rule.
- `error` is `<field> <reason>`, with the field named `minute`, `hour`,
  `day-of-month`, `month` or `day-of-week`, or
  `needs 5 fields (minute hour day-of-month month day-of-week)`, or
  `never matches`. Callers prefix `cron '<expr>': `. Examples:
  `day-of-week 9 is out of range 0-7`, `minute '*/0' has a step below 1`,
  `hour '5-2' is not a valid range`, `month 'foo' is not a number or name`.
- `public DateTimeOffset? Next(DateTimeOffset after, TimeZoneInfo zone)`:
  the first matching minute strictly after `after`, as local wall time
  in `zone`. Walk days from `after`'s local date, skip days whose month
  and day do not match, then walk matching hours and minutes in order.
  Build each candidate like `ActionSchedule.Occurrence` and return the
  first one `> after`. Stop after 5 years and return null.
- `TryParse` itself checks "never matches" with
  `Next(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc)`.
  Within 5 years of 2000 there are leap days, so `0 0 29 2 *` is valid.
- No `?`, `L`, `W`, `#`, `@macros` or seconds field. All of them fail
  with the field error. Do not add them.

### 2. mf-watch (`tools/mf-watch/`)

- `Actions/WatchActions.cs`:
  - `WatchAction` gains `CronExpression? Cron`. `IsScheduled` includes it.
    The DTO gains `string? Cron`.
  - `Load` returns valid actions **and** invalid ones:
    `(IReadOnlyList<WatchAction>? Actions, IReadOnlyList<(string Name, string Error)> Invalid, string? Error)`
    (or a small record, your choice). `Error` is still only for invalid
    YAML or no `actions:` section. Every rule that today returns early
    for the whole file becomes a per-action error, and the loop goes on.
  - Mutual exclusion over the three fields. Message:
    `schedule sets <list>; set at most one of every_minutes, at and cron`,
    where `<list>` names the fields actually set, in that order
    (`at, cron`). This replaces `every_minutes/at are both set …`, in
    all three tools.
  - `cron` must parse: `cron '<expr>': <parser error>`.
  - The condition rule's message becomes
    `condition needs every_minutes, at or cron (only a scheduled run evaluates it)`,
    in all three tools.
- `Actions/ActionSchedule.cs`, `NextDue`: a cron action returns
  `action.Cron.Next(lastRunAt ?? watcherStart, zone)`. A null result
  (never) is never due. Update the class summary.
- `Watch/WatchLoop.cs`, `RunActionsAsync`:
  - The file-level error is unchanged (`actions.yml: <error>; actions skipped`,
    once per mtime).
  - On a file mtime change, log every invalid action once:
    `actions.yml: action '<name>': <error>; action skipped`. Use the same
    mtime memory as today, so a valid file with one bad action logs once
    per edit, not once per poll.
  - `known` is the valid names. A request for an invalid name is deleted
    and logged `[action <name>] request skipped: action is invalid in actions.yml`.

### 3. mf-worker (`tools/worker-controller/`)

- `Actions/ActionsFile.cs`: `ActionDefinition` gains `CronExpression? Cron`,
  and the DTO gains `Cron`. Same three rule changes as in mf-watch. `Parse`
  returns the valid definitions plus a per-name error map, instead of
  `(null, joined problems)`. File-level errors stay as they are.
- `Actions/ActionRunner.cs`, step 1: a file-level error gives exit 2 as
  today. A name with a validation error gives exit 2 with
  `<path>: action '<name>': <its problems joined by "; ">`. An unknown
  name gives exit 2 as today. Any other action's problems are ignored.
- The worker does not use `Cron` beyond validation. It does not decide
  when an action runs.

### 4. mf-cockpit (`tools/mf-cockpit/`)

- `Actions/ActionsFileLite.cs`: the same rules. `Load` returns every
  action in file order. An invalid one is an `ActionLite` with a new
  `string? Error` set, and `Kind`/`Schedule` may be empty for it. The
  schedule text for cron is `cron <expr trimmed>`, then
  ` · if <condition>` as today. Valid actions keep their exact current
  text.
- `Known` (in `Api/ActionsEndpoints.cs`) returns only valid names, so
  run and log answer 404 for an invalid one.
- `Models/Dtos.cs`: `ActionDto` gains `string? Error`.
- `wwwroot/assets/pages/project.js`: a row with `error` shows the name
  and the error in the failed-result style. It has no Run button, no
  log tail, and no last-run line. Rows without an error are unchanged.
  Keyboard navigation (0040, `assets/keynav.js`) finds rows from the
  markup: an invalid row has no control, so it is skipped and needs no
  keynav change. Keep the row's markup in the same shape as the others.

### 5. Kit: the `magnaflow` skill (`tools/mf-spec/spec-kit/skills/magnaflow/actions.md`)

- "Making one", step 1, Schedule: add `cron: "m h dom mon dow"` (local
  time; `*`, lists, ranges, steps, `sun`–`sat`, 0 and 7 = Sunday). It is
  one of the three, never two.
- Step 4 (condition): "Only with `every_minutes`, `at` or `cron`."
- Examples: one cron example, the `dream-inspiration` block from
  `docs/specs/concepts/actions.md` with a comment
  `# Sunday 04:00, the night of Saturday to Sunday`, plus one line: a
  weekday condition script is no longer needed for this.
- Rules: a missed `cron` slot catches up once at the next poll, like `at`.
  An invalid action is skipped on its own and the others still run.
- "Why did it not run?": the `action '<name>': …; action skipped` line in
  mf-watch.log, and the error on the action's row in the cockpit.
- `SKILL.md`: only if its summary lists the schedule fields, add `cron`.
- Then run `tools/mf-spec/spec-kit/0002-update-spec-system.md` on this
  repo and rebuild `tools/mf-spec/spec-kit.zip` as the root `CLAUDE.md`
  describes, in the same commit.

## Must not change

- A valid `actions.yml` with only `every_minutes`/`at`: the same due
  times, schedule texts, logs, `last.yml` and exit codes. The existing
  `ActionScheduleTests` stay green unchanged.
- File-level errors (invalid YAML, no `actions:`): same messages, same
  behaviour.
- Condition, guards, the `refused:`/`skipped:` handling, the conflict
  flow and dispatch are untouched.
- No new NuGet package.

## Verify

- xUnit, mf-watch, a new `CronExpressionTests`:
  - Parsing: `*`, a number, a list `1,3,5`, a range `1-5`, a step `*/15`,
    a range with a step `9-17/2`, names `mon-fri` and `JAN`, day-of-week
    0 and 7 both Sunday.
  - Rejected with the expected field: 4 or 6 fields, `60 * * * *`,
    `* 24 * * *`, `* * 0 * *`, `* * * 13 *`, `* * * * 8`, `*/0`, `5-2`,
    `?`, `L`, `@daily`, `0 0 31 2 *` (never matches). `0 0 29 2 *` is valid.
  - `Next` with a fixed zone (`TimeZoneInfo.FindSystemTimeZoneById` for
    Europe/Amsterdam, or a custom zone built with
    `TimeZoneInfo.CreateCustomTimeZone`, which is portable across
    Windows and Linux; prefer the custom one):
    - `0 4 * * 0` from Wednesday gives the coming Sunday 04:00. From
      Sunday 04:00 exactly, it gives the next Sunday.
    - `*/15 * * * *` from 10:07 gives 10:15.
    - Day-of-month OR day-of-week: `0 0 1 * 1` matches the 1st and every
      Monday. `0 0 * * 1` only Mondays.
    - Year rollover: `0 0 1 1 *` from 31 Dec.
- `ActionScheduleTests`: a cron action with no run and a watcher started
  Sunday 03:00, at 04:00 → due. A last run Sunday 04:00, on Monday → not
  due, and `NextDue` is the next Sunday 04:00. A last run two Sundays
  ago, on Tuesday → due (the single catch-up).
- `WatchActions` / `WatchLoopActionsTests`: a file with one valid `at`
  action and one bad `cron` → the valid one loads and runs when due, and
  the bad one is logged once as `action skipped` (two polls, one log
  line). `at` + `cron` on one action → the `schedule sets at, cron; …`
  message. A request for the invalid action → deleted, logged skipped.
- Worker `ActionsFileTests` / `ActionRunnerTests`: a cron action parses.
  `mf-worker action good` runs while `bad` has an invalid cron. `bad`
  → exit 2 with its error. A condition on a cron action is valid.
- Cockpit: `ActionsFileLite` gives a `cron 0 4 * * 0` schedule text, an
  invalid row with its error in file order, and a 404 for run/log of the
  invalid name (`ActionsApiIntegrationTests`).
- `node scripts/spec_lint.mjs` green. `/spec-drift` green.
- **Human, after the self-update / `install.ps1`**: in a project, give a
  test action `cron: "*/2 * * * *"` and see it run every two minutes and
  show `cron */2 * * * *` on the card. Add a second action with
  `cron: "0 4 * * 9"` and see its row with the error while the first
  keeps running. In mf-watch.log the error appears once.
  In triferto-forecast, switch `dream-inspiration` to
  `cron: "0 4 * * 0"` and drop the weekday condition (a project change,
  not part of this cmd).

## Not in scope

- A "next run" time on the Actions card. The card does not show one for
  `at` either.
- Quartz-style extensions (`?`, `L`, `W`, `#`), `@daily` macros and a
  seconds field: the requested set covers the need.
- A cap on the catch-up for long gaps: `at` has none, and the user asked
  for the same behaviour.
