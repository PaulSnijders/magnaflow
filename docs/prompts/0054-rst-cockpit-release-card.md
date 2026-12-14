---
title: "Cockpit: a release card on the dashboard, driven by a release: section in the project's config"
cmd: 0054-cmd-cockpit-release-card.md
done: 2026-12-14
summary: "The dashboard now shows a release card for every project with a release: section in .magnaflow/config.yml, and GET /api/projects/<name>/release serves the same data. To see it, add the section to the-thing's config.yml after the cockpit self-updates or install.ps1 has run."
---

# Result

Implemented as `concepts/release.md` and `cockpit/index.md#release`
describe. All 739 cockpit tests pass (31 of them are new), and
`spec_lint` reports 0 problems. I also ran it by hand: the real cockpit
against a scratch project with two local health servers (200 and 503)
and one port with nothing listening. The endpoint answered with the
documented shape. Headless Chromium screenshots at 1200 px and 400 px
showed the boxes, dots, short commits, a muted `503`, `refused`, and
the steps on their arrows (→/← wide, ↓/↑ stacked narrow) with
the last run and `lastLine`.

## What changed

- **Section reader**: `Config/ReleaseConfigReader.cs`. It reads
  `config.yml` untyped, validates each item, and fills the defaults for
  `link` and `confirm`. Step actions are checked through
  `ActionsFileLite.Load`, so `actions.yml` is not parsed a second time.
- **Health probe**: `Release/HealthProbe.cs`, `IHealthProbe` plus
  `HttpHealthProbe`, a typed client registered with
  `AddHttpClient<IHealthProbe, HttpHealthProbe>()`. That comes with the
  ASP.NET shared framework, so no new package. Each probe has a 2 s
  linked-CTS limit (an init-only `Timeout`, which the tests shorten).
  It reads at most 4 KB + 1 bytes and passes the body through as a
  cloned `JsonElement`.
- **lastLine**: `Release/ReleaseLastLine.cs`, a pure function over the
  100-line tail.
- **Endpoint**: `Api/ReleaseEndpoints.cs`, with DTOs `ReleaseDto` and
  friends in `Models/Dtos.cs`. It probes the environments in parallel,
  alongside the watcher check.
- **Shared helper**: `ActionsFileLite.IsPending(root, name)` is new. The
  Actions list, the run endpoint's "already queued" 409 and the release
  endpoint all use it now.
- **Config editor**: `release` is a known top-level key in
  `ProjectConfigReader`.
- **Dashboard**:
  - `index.js` has the `ReleaseCard`, `EnvBox` and `StepControl`
    components. The confirm dialog uses `ui.js`'s `Dialog` with the Add
    project markup (`dialog-header`/`dialog-footer`).
  - `types.js` has the new typedefs.
  - `style.css` has `.release-*` styles that use only the existing
    status colours, plus a `max-width: 699px` block that stacks the chain.
- **`app.js` `live()`**: a handler's `refetch` now receives the SSE
  event, and gets `undefined` on a poll or when the page becomes visible
  again. This is backward compatible: existing handlers ignore the
  argument. `refetchAll` now calls `runHandler(h)` explicitly, so
  `forEach`'s index never leaks in as an event.
- **Kit**:
  - `skills/magnaflow/config.md` has a new `release` section after
    Hooks, and the `SKILL.md` index line mentions the release chain.
  - Copied to `.claude/skills/magnaflow/`. I checked the other installed
    copies (specs README, commands, specs skill, `spec_lint.mjs`,
    `docs/CLAUDE.md`) against the master and they were already
    identical.
  - `spec-kit.zip` rebuilt with the `CLAUDE.md` recipe. That recipe's
    `git add` left `tools/mf-spec/spec-kit/` staged.
- **Docs**: a paragraph in `tools/mf-cockpit/README.md`. The `Code:`
  line in `concepts/release.md` now names the new files.

## Does *busy* show progress? Yes

`mf-worker action` (`ActionRunner`) opens the log with `AutoFlush`.
It writes the `=== action … ===` header when the run starts, appends
every output line as it arrives, and writes the `=== result: … ===`
line only at the end. Every one of those writes falls under
`.magnaflow/actions/`, which raises SSE `actions`, so the card refetches
and *busy* shows the script's latest line live, such as
`[12s] migrated`. Between the request and the header, the newest block
is still the previous run's, and it is complete, so `lastLine` is null
until the new header appears, as the spec says.

## Decisions while implementing

- The card's step button `title` is the step's confirm text normally,
  the Actions card's "no watcher runs for this project: nothing would
  pick the request up" without a watcher, and "a step of this release is
  running" while busy.
- **When the dashboard fetches**:
  - `load()` (which runs on every lane/projects/watch event) fetches a
    release card only for a project it has no answer for yet. Lane
    activity therefore never re-probes every environment.
  - After that, only that project's `actions`/`run` events and the 15 s
    timer refetch it. The timer covers only configured projects.
  - Fetches are serialized per project, with a "run again" flag so the
    last event of a burst is never lost.
- A failed release fetch keeps the previous answer. A project that
  never answered gets no card.
- A run request that answers 200 with `success: false` (an IO error
  while writing the request file) also shows its `error` in the card,
  like a 409/404.
- A pair of neighbours without a step shows a plain arrow; an empty
  chain shows "No environments in release:".

## Not done / worth knowing

- **One build warning**, CA1416 in `tests/…/ChatE2ETests.cs:117`
  (`File.SetUnixFileMode`). It is older than this command: I did not
  touch that file. It is the only warning on a clean build, so "0
  warnings" is not literally true for the test project.
- **Adding `release:` doesn't show live.** Editing `.magnaflow/config.yml`
  raises the SSE kind `evidence`, which the dashboard does not handle.
  A card for a newly added section therefore appears on the next page
  load, or on that project's next `actions`/`run` event, not instantly.
  I did not change the watcher's classification, because that is
  outside this command.
- **Existing spec drift on `run`.** `cockpit/index.md` "Live updates"
  says kind `run` refetches the whole projects list, but `index.js`
  never subscribed to `run` for the list, before or after this command.
  The new `run` handler only refreshes release cards. Either the spec
  sentence or the page needs a follow-up.
- **The manual check in the command's Verify section is still open**:
  the-thing's real section (Dutch labels), Prepare end to end, with a
  live watcher.

## Self-answered questions

The command left these open; I settled each from the specs, the code
or the conventions:

1. **Does `mf-worker action` write the log during the run?** Yes,
   streamed with AutoFlush (see above), so *busy* shows progress.
2. **A `config.yml` that does not parse** gives `configured: false`.
   This is the same tolerance the Run card has
   (`ReadRunServiceNames` → null), and the config editor already
   reports the YAML error.
3. **A bare `release:` (null)** is "not a mapping", so the whole section
   gets the error `release: must be a mapping with environments and
   steps`.
4. **Duplicate environment names**: the first stays valid, and each
   later one gets `name '<x>' is used twice`. Steps resolve names
   against the first.
5. **Neighbours are counted on the full list, invalid environments
   included**, because those keep their place. A step that touches an
   invalid environment gets `<from|to> '<x>' is an invalid environment`.
6. **An invalid step** gets `pending: false`, `last: null`,
   `lastLine: null`, and never counts towards `busy`, the same as an
   invalid action on the Actions card. A missing `actions.yml` makes
   every step's action unknown. An action that exists but is invalid
   gets `action '<x>' is invalid in .magnaflow/actions.yml`.
7. **A blank `confirm` counts as not written** and gets the default.
   When an environment can't be resolved, the default uses the name
   as written.
8. **Probe reasons**:
   - Any `HttpRequestException` (no connection, DNS) is `refused`.
   - A body over 4 KB, an empty body, and JSON that is not an object
     are all `no JSON`, with `status` still filled in.
   - A status other than 200/503 is `HTTP <code>`, with `status` filled
     in.
9. **`last`** is null when `last.yml` has no `run_at` (for example, only
   a refusal was recorded), following the spec's "null when it never
   ran".
10. **The no-`release:` response** is literally `{"configured":false}`.
    A section error returns the full shape, with `watcher` still checked
    and empty lists.
11. **The newest log block** starts after the last line that begins
    `=== action `. If the 100-line tail has no header, because one very
    long run pushed it out, the whole tail counts as the block.
12. **SSE per project**: with `project: null`, `live()` gave a handler
    no way to know the event's project, so I passed the event through
    (described above). That was the smallest change that lets a card
    refetch only its own project.
13. **The last-run time** is the browser's local `dd-MM HH:mm` of
    `runAt`. The short commit is the first 7 characters of
    `body.commit`, but only when it is a string; otherwise the box shows
    `-`.
