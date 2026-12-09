---
title: "Cockpit: wider pages, no focus tint on the chat composer, wake failure in the cockpit log"
status: done
created: 2026-12-09
specs:
  - docs/specs/concepts/design.md
  - docs/specs/cockpit/index.md
  - docs/specs/cockpit/chat.md
  - docs/specs/cockpit/command.md
attempts: 1
---

## Context

Review of 0042C in real use found three small things:

1. Clicking into the chat input turns the whole composer brown-orange.
   The composer is a `data-nav-row`, and `style.css:79`
   (`[data-nav-row]:has(:focus-visible)`) tints every focused row 12%
   orange. Browsers count a clicked textarea as `:focus-visible`, so
   the tint shows on a mouse click too. 0042C even made the tint opaque
   (`.chat-composer[data-nav-row]:has(:focus-visible)`).
2. Every page shares `main { max-width: 1100px }` (`style.css:116`).
   Fine for the Overview; too narrow for project, command, chat, specs,
   config and scratchpad on a normal screen. The chat with its sidebar
   suffers most.
3. The ready endpoint logs a failed wake-file write through the ASP.NET
   logger (`Api/CommandsEndpoints.cs`, category
   `MagnaFlow.MfCockpit.Ready`) instead of the cockpit log the cmd
   asked for. `ICockpitLog` is injectable in an endpoint
   (`Api/ConfigEndpoints.cs` does it), so the 0042C rst's reason does
   not hold.

The specs are written ahead: concepts/design.md (page width under
Cockpit appearance), cockpit/index.md#keyboard (no row highlight on a
row with a text field), cockpit/chat.md#layout (composer focus).

## Task

1. **Composer focus** (`assets/style.css`): remove the
   `.chat-composer[data-nav-row]:has(:focus-visible)` rule and make the
   composer keep its plain `var(--bg-raised)` background whatever has
   focus inside it. Do it generally per index.md#keyboard: the row
   tint rule skips a row that contains a text field, e.g.
   `[data-nav-row]:has(:focus-visible):not(:has(textarea, input[type="text"], input:not([type])))`,
   or an explicit opt-out class on the composer if the selector gets
   unwieldy. Check that the other pages' rows with a text input (New
   draft form, config, scratchpad) look right after this; if a page
   relied on the tint there, the input's focus ring is enough. The
   textarea's own focus ring stays.
2. **Page width** (`assets/style.css`, `assets/pages/index.js`):
   `main` becomes `max-width: 1600px`; the Overview keeps 1100px via a
   class on its `<main>` (e.g. `<main class="narrow">` in `index.js`,
   `main.narrow { max-width: 1100px; }`). Check that cards and tables on
   the wider pages still look right: no line of prose stretches
   unreadably (`.rst-summary` already caps at 80ch; markdown bodies on
   the command and specs pages may get a `max-width: 100ch` for their
   prose if they look too wide, your call, say what you did).
3. **Wake failure log** (`Api/CommandsEndpoints.cs`): inject
   `ICockpitLog` instead of `ILoggerFactory` and append
   `ready <id>: could not write the wake file: <message>`. Behaviour
   otherwise unchanged (still 200).

## Must not change

- The keyboard model itself (rows, arrows, focus ring).
- Overview width and layout.
- The chat's sticky composer and auto-grow from 0042C.

## Verify

- xUnit, cockpit: the existing suite stays green. If the ready-endpoint
  test can make the wake write fail (e.g. a read-only `.magnaflow`
  dir) cheaply, assert the cockpit-log line; otherwise skip that test
  and say so.
- `node scripts/spec_lint.mjs` green.
- Browser check from source (scratch project, as in 0042C): clicking
  in the chat input leaves the composer's background unchanged; arrow
  keys still highlight other rows (lane rows, menu items). Project and
  chat pages are about 1600px wide on a wide window, the Overview
  1100px; narrow (420px) unchanged.
- **Human, after the self-update / `install.ps1`**: the same, on the
  real cockpit.

## Not in scope

- A full-width (no max) layout: 1600px keeps lines readable on very
  wide screens.
- Restyling the chat sidebar beyond what the extra width gives.
