---
title: "Cockpit: a changes page with the dirty files, their diffs and commit details"
cmd: 0049-cmd-cockpit-changes-page.md
done: 2026-12-09
summary: "The cockpit has a new changes page (the dirty pill and the commit hashes on the Git card link to it) showing every changed file with its diff, or one commit; Commit all now asks first while a command runs. Still to do by hand after the rollout: the human checks in the cmd's Verify list."
---

# Result

Built as planned; build green, 647 tests pass (`dotnet test` in
`tools/mf-cockpit`), `node scripts/spec_lint.mjs` reports 0 problems. The
page was also exercised in a headless browser against a scratch repo (see
"Checked by hand" below).

## What was built

- `Infrastructure/GitStatusParser.cs` (new, pure): `ParseStatus` (porcelain
  v1 `-z`), `StatusWord` (the cmd's first-match rules), `ParseNumstat`,
  `ParseNameStatus`, and `Join` (listing + counts, sorted ordinal). Also
  holds the `GitChangedFile` record.
- `Infrastructure/GitDiffParser.cs` (new, pure): `Parse(diff, cap = 2000)`
  and `FromAddedText(content, cap)` for an untracked file. `GitDiffLine.Text`
  is **without** the leading ` `/`+`/`-`; the page puts the sign back from
  `kind`.
- `IGitClient` / `GitClient`: `GetChangesAsync`, `GetWorkingDiffAsync`,
  `IsUntrackedAsync`, `ResolveCommitAsync`, `GetCommitAsync`,
  `GetCommitDiffAsync`. All on `GitTimeout`, all through a new private
  `RunUtf8Async`. `FakeGitClient` has the new members (`ChangesToReturn`,
  `UntrackedPaths`, `DiffToReturn`, `DiffCalls`, `ResolveCalls`,
  `CommitsBySha`).
- `Api/GitEndpoints.cs` (now `partial`, for a generated regex): the four GET
  routes, none through the `TtlCache`; `commit-all` answers 409
  `{error, running: true}` while a command runs unless `confirmRunning`.
- `Models/Dtos.cs`: `CommitAllRequest.ConfirmRunning`, `GitChangesResponse`,
  `GitDiffResponse`, `GitCommitResponse`.
- Frontend: `wwwroot/changes.html`, `assets/pages/changes.js`, types in
  `assets/types.js`, styles at the end of `assets/style.css` (`.chg-*`,
  `.diff*`). `CommitAllForm` moved into `assets/ui.js` and is used by both
  `GitCard` (`project.js`) and the new page; it carries the dialog. The Git
  card's pill and short hashes are links.
- Docs: page in `tools/mf-cockpit/README.md`; two additions to
  `docs/specs/cockpit/changes.md` (below); a line in `docs/specs/STATUS.md`.
  `project.md` and `design.md` needed no change.

## A runner bug found on the way (fixed, worth knowing)

`CliWrapProcessRunner` hung until its timeout on **any output that does not
end in a newline**. Every `git … -z` listing ends in NUL, so the first real-git
tests all timed out at 30 s. Cause: the per-line `PipeTarget.ToDelegate`,
merged with the buffer target, never completes on an unterminated last line.
This is almost certainly also the "`format:` hangs on Windows" noted in
`GitClient.GetInfoAsync` (it is not Windows-specific; it reproduced here on
Linux with `printf ab`).

Fix, deliberately narrow: when the caller passes no `onOutputLine`, the
output goes to the string buffer alone and the delegate target is not
attached. A call **with** a line listener (the chat runner, mf-run streaming)
is unchanged and so still has the hang if its process ends without a final
newline. I left that alone as out of scope; it deserves its own cmd.
Regression test: `CliWrapProcessRunnerTests.Output_without_a_final_newline_…`
(uses `git config -z`, so it runs on Windows too).

I did not change `tformat:` back to `format:` in `GetInfoAsync`, nor its
comment.

## Decisions taken while implementing

- **Output encoding.** `IProcessRunner.RunExecutableAsync` got an optional
  last parameter `outputEncoding` (null = the console's encoding, as before).
  Only the new git calls pass UTF-8. On Linux nothing differed; on Windows
  this is what should make a non-ASCII path or content round-trip. The
  real-git test `A_non_ascii_name_and_content_round_trip` passes here; **it
  has not been run on Windows.**
- **Diff flags.** Beyond the cmd's `--no-color --no-ext-diff --no-renames`:
  `--no-textconv` (a textconv filter is an external program too) and
  `--src-prefix=a/ --dst-prefix=b/`. The prefixes were needed: this machine
  has `diff.mnemonicPrefix` on, which turned the headers into `c/… w/…`.
- **`--diff-merges=first-parent`** works on this machine (git 2.56); the
  merge test passes with it. The `-m --first-parent` fallback was not needed
  and is not in the code.
- **Totals.** Both list responses carry `added` and `deleted` next to
  `total`, summed before the 500 cap, so the head line is right for a tree
  with more than 500 files. Additive to the cmd's response shape.
- **A failed git call for one file** is HTTP 200 with `error` set in the diff
  response (`git exit N — output`), so the page shows it in that row.
- **Path checks.** `changes/diff` also rejects a path that resolves to the
  project root itself (`.`, `a/..`): as a pathspec it would diff the whole
  tree. The commit diff route uses `PathGuard` too (stricter than the cmd's
  "empty or absolute"), after the sha check, so a bad sha is 404 before a bad
  path is 400.
- **Untracked symbolic link.** Never followed; the response is a `note`
  ("symbolic link, not shown"). Its target may lie outside the project, and
  git lists the link itself as untracked, so the ls-files gate alone would
  not have stopped it. Test: `An_untracked_symbolic_link_is_not_followed`
  (skipped on Windows, where creating a link needs a privilege).
- **Empty untracked file** gets the note "empty file", otherwise the page
  would word it as "no content difference".
- **Open rows.** The 5-files rule is applied on the first load of the list
  only. A Refresh, and the reload after a commit, keep the rows that are
  open (minus files that are gone) and refetch their diffs, which is what
  changes.md "No live updates" asks. A diff answer that arrives after a newer
  list load is dropped.
- **"no such commit"** replaces the whole page body including Recent
  commits; only a link back to the working tree stays.
- **Dialog.** Cancel is first in the footer with `autofocus`. After Cancel or
  Escape focus goes to the message field when it would otherwise be lost
  (the Commit all button is disabled while the dialog is up, so the shared
  `Dialog`'s "back to the opener" has nothing to return to). The question
  text is the server's `error` sentence plus "Commit anyway?".
- **No nav item** for the page; it is reached from the Git card. The summary
  row's disclosure triangle is a CSS `::before`, because the row is a flex
  box.

## Spec changes

`docs/specs/cockpit/changes.md`, two additions from the code:

- Diffs: an empty untracked file, a folder git lists as one entry and a
  symbolic link say what they are.
- Reading only what git shows: an untracked symbolic link is never followed;
  no diff runs an external diff tool or a textconv filter.

## Checked by hand (headless Chromium against a scratch repo)

- Working tree with 2 files: both rows open, diff with mode lines, `␍` on the
  CRLF line, untracked file with a non-ASCII name shown as added lines, HTML
  in a file shown as text. No horizontal page scroll.
- 9 files: all rows closed; opening one fetches its diff; Refresh keeps it
  open. Arrow-down moves between rows.
- Commit view: full hash, author, date, subject and body, parent link, file
  rows, the commit marked in Recent commits. An unknown sha: "no such
  commit".
- Commit all with a `running` cmd, on both pages: dialog with focus on
  Cancel; Escape and Cancel commit nothing, keep the message and re-enable
  the button; Commit anyway commits. Without a running cmd: no dialog. After
  a commit the changes page shows a clean tree and the new commit on top.

## Not done / uncertain

- The cmd's **Human, after the rollout** checks are still open.
- Not run on Windows: the UTF-8 round-trip and the runner fix.
- A `conflict` row was not produced in a real repo; the status words for the
  conflict codes are covered by the parser tests only.
- The runner still hangs on unterminated output for calls that pass
  `onOutputLine` (see above).
- Pre-existing and untouched: one CA1416 build warning in `ChatE2ETests.cs`.

## Self-answered questions

- **Share the Commit all form or copy it?** Shared, as `CommitAllForm` in
  `assets/ui.js`: with the dialog, two copies would each carry it.
- **Does `text` keep the diff's leading character?** No; `kind` carries it.
- **What does an untracked symbolic link show?** A note; never its target
  (not in the cmd; decided from "Reading only what git shows").
- **Is a path that resolves to the project root valid?** No, 400.
- **How does the head line get totals beyond the 500 cap?** Extra `added`
  and `deleted` fields on the list responses.
- **How is git's error for one file transported?** In the 200 response's
  `error` field.
- **Does a Refresh re-apply the 5-files rule?** No; first load only, then
  open rows stay open.
- **Which sha/path check comes first on the commit diff route?** The sha
  (404), then the path (400).
- **How to fix the encoding "for these calls" only?** An optional
  `outputEncoding` on `IProcessRunner`, default unchanged.
- **Does "no such commit" still show Recent commits?** No.
- **Where does the page appear in the nav?** Nowhere; via the Git card.
