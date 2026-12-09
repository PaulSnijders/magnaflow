---
title: "Cockpit: wider pages, no focus tint on the chat composer, wake failure in the cockpit log"
cmd: 0042D-cmd-cockpit-wider-pages-and-calm-composer.md
done: 2026-12-09
summary: "Cockpit pages other than the Overview are now up to 1600px wide, clicking the chat input no longer tints the composer, and a failed wake write on Make ready goes to the cockpit log. Check it on the real cockpit after the self-update / install.ps1."
---

## What was done

- **Composer focus** (`wwwroot/assets/style.css`): the shared row tint is now
  `[data-nav-row]:has(:focus-visible):not(:has(textarea, input:not([type]), input[type="text"], input[type="search"]))`.
  `tr` and `li` rows keep the old rule unchanged, because no table row or list item in the cockpit
  holds a text field (I grepped every page module). I removed the 0042C override
  `.chat-composer[data-nav-row]:has(:focus-visible)` and its comment, so the composer keeps its plain
  `var(--bg-raised)` background. The textarea's own focus ring is unchanged.
- **Page width**: `main` is now `max-width: 1600px`, and the new `main.narrow { max-width: 1100px; }` is
  used only by `pages/index.js` (`<main class="narrow">`).
- **Prose cap**: a new `.md-prose` class sits on the rendered lane files (`pages/command.js`) and on
  the specs viewer (`pages/specs.js`). Only its direct prose children (p, lists, blockquote,
  headings, dl) are capped at `max-width: 100ch`. Tables and fenced code keep the full 1600px width
  and their own horizontal scroll. Chat bubbles were already 80–90% of the log and are unchanged.
- **Wake failure** (`Api/CommandsEndpoints.cs`): the ready endpoint now takes `ICockpitLog` instead
  of `ILoggerFactory` and appends `ready <id>: could not write the wake file: <message>`. It still
  returns 200 with the same catch filter.
- **Test**: `ApiIntegrationTests.Ready_flip_with_unwritable_wake_file_still_succeeds_and_logs_to_cockpit_log`
  creates `.magnaflow/mf-watch.wake` as a *directory*, which makes the write throw on every OS without
  needing a read-only permission trick. It swaps in `FakeCockpitLog` and asserts the 200, the flipped
  status and the log line.
- `docs/specs/STATUS.md`: added a 0042D line under Recent spec updates. The specs were already ahead
  and needed no edit.

## Verification

- `dotnet test` (mf-cockpit): 522/522 passed (521 before plus the new test).
- `node scripts/spec_lint.mjs`: 0 problems.
- **Browser, from source**: I ran the cockpit on the scratch project from 0042C (`/tmp/mf0042/proj`)
  with my own config and port. Headless Chromium was driven over CDP with real mouse and key events.
  My scratch dir is deleted. Results:
  - At 1900px wide, `main` measured 1100px on the Overview and 1600px on project, chat, command and specs.
  - At 420px, every page is unchanged (about full width).
  - A real mouse click in the chat input: the textarea matches `:focus-visible` and shows its solid
    outline. The composer's background stays `rgb(13, 11, 24)` with no background image, before and
    after the click.
  - The arrow keys still tint the other rows: a chat menu `li` gets `rgba(255, 140, 26, 0.12)`, and so
    does the project page's branch row.
  - At 1900px, a paragraph in the command page's lane file is capped at about 731px (100ch).
- **Not done here**: the human check on the real cockpit after the self-update / `install.ps1`.

## Side effects worth knowing

- Every `data-nav-row` that holds a text field loses the row tint, even when the arrows focus a
  *button* in it. Examples: the project page's "commit message + Commit all" row, the New draft form
  and the follow-up form on the command page. The button's own focus ring is still the cue. This is
  what index.md#keyboard now says ("a row that holds a text field never gets the row highlight").
  I did not add an exception for it.
- Inputs with `type="file"` (scratchpad, hidden) don't count as text fields, so their rows keep the tint.

## Self-answered questions

- **Selector or opt-out class?** I used the selector. It reads fine, and it covers every page
  generally as the spec states the rule, not only the chat. I added `input[type="search"]` to the
  command's example for completeness. No search inputs exist today.
- **Do `tr`/`li` rows need the same exclusion?** No. No table row or list item holds a text field,
  so only `[data-nav-row]` got it.
- **Cap the markdown prose at 100ch?** Yes, but only for prose elements on the command and specs pages
  (`.md-prose`), so that wide tables and code blocks can still use the extra width.
- **Can the wake failure be tested cheaply?** Yes. A directory where the wake file belongs makes
  `File.WriteAllText` throw (`UnauthorizedAccessException`/`IOException`) on Linux and Windows,
  with no file-permission tricks.
