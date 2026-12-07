---
title: "Cockpit: quote the title in cmd frontmatter, cap the name slug"
cmd: 0042B-cmd-cockpit-quoted-title-and-slug-cap.md
done: 2026-12-07
summary: "Cockpit now writes cmd titles double-quoted (titles with a colon no longer make malformed commands) and caps name slugs at 60 characters. After the self-update, check once that Build this on a title with a colon shows up as ready."
---

## What was done

- `CmdFileLite.YamlQuote(string)` (new, public static): returns a YAML
  double-quoted scalar. `\` becomes `\\`, `"` becomes `\"`, and every line
  break (`\r\n`, `\r`, `\n`, U+0085, U+2028, U+2029) becomes one space.
  `WriteDraft` now writes `title: {YamlQuote(title)}`. It is the only line
  that changed in `WriteDraft`. `WriteStatus`, `Parse` and every other key
  are untouched, so New draft, Build this and Follow-up all get the fix.
- `LaneScanner.Slugify`: after the existing replace and trim, a slug longer
  than `MaxSlugLength` (60) is cut at `LastIndexOf('-', 60)`, or hard-cut
  at 60 when there is no `-` past position 0, then `Trim('-')`. An empty
  result still gives `untitled`.
- Tests, cockpit (`DraftWriterTests`, `LaneScannerTests`):
  - Theories over the four titles from the cmd run through
    `CreateDraftAsync`, `CreateReadyAsync` and `CreateFollowUpAsync`. Each
    written file is parsed back with `CmdFileLite.Parse`: no error, the exact
    title back (for a follow-up, `<title> (follow-up)`). For the follow-up
    test the parent is itself created through `CreateDraftAsync`, so both
    files have to parse.
  - `YamlQuote` cases, plus one test that writes a title with an embedded
    `\n` and reads it back as one line.
  - Slug cap tests: a 100-character multi-word title gives at most 60
    characters, cut at a `-` of the full slug. An 80-character single word
    is hard-cut to 60. `!!!` gives `untitled`. Short titles are unchanged.
- Tests, worker (`CmdFileTests.Parse_AcceptsADoubleQuotedTitleWithAColon`):
  a fixture copied as text, with `title: "Cockpit chat: make it \\ \"blue\""`.
  It parses as `ready`, with the unescaped title back.
- One existing assertion changed: `title: Add export button` is now
  `title: "Add export button"`. The value is unchanged; only its YAML form
  is new.
- Specs: `concepts/command-lifecycle.md` was already written ahead. I only
  added `CmdFileLite.cs` to its `Code:` line, because the quoting lives
  there. `STATUS.md` has a "Recent spec updates" line for 0042B.
- Verified: cockpit tests 526/526, worker tests 309/309, `spec_lint` 0
  problems.

## Not done / for the human

- The manual check in Verify is still open: after the self-update or
  `install.ps1`, use Build this in the chat on a title containing a colon.
  The lane should show the command as `ready` and the watcher should run it.
- Files already on disk keep their unquoted titles. They are not rewritten,
  as the cmd required.

## Self-answered questions

- *Which line breaks count?* CR, LF and CRLF, plus NEL/LS/PS, because YAML
  parsers also treat those as breaks. Each becomes one space. Other control
  characters are left alone (out of scope).
- *Cap exactly at a `-` at position 60?* `LastIndexOf('-', 60)` includes
  index 60, so the cut leaves exactly 60 characters on a word boundary.
  That meets "at or before position 60".
- *Does the cap also apply to an explicit follow-up slug?* Yes. It goes
  through the same `Slugify`, and the spec rule covers every name the
  cockpit derives.
- *Is changing the existing `title: Add export button` assertion allowed?*
  Yes. It checks the YAML form, which this command changes on purpose. The
  title value read back is the same.
