# Technical

`changes.html?p=<name>` answers "why is this tree dirty?": every file
that differs from HEAD, with its diff, and the Commit all form. With
`&c=<sha>` the same page shows one commit instead: its message and the
files it changed. Appearance follows
[design](../concepts/design.md#shared-conventions).

The page reads; its one write is the existing
[Commit all](project.md#git). It never discards, stages or reverts.

## Working tree

Without `c`. The comparison is the working tree against HEAD, staged
and unstaged together, plus every untracked file that git does not
ignore: exactly what Commit all would commit. Staged versus unstaged is
not shown, because Commit all does not care.

The head line shows the branch, the number of files and the total
`+added −deleted`. A clean tree says so and shows no file list.

One row per file, sorted by path: a status word, the path, and
`+added −deleted`. The words are `modified`, `added`, `deleted`,
`untracked` and `conflict`. A rename shows as a `deleted` and an
`added` (or `untracked`) row: no rename detection, so a row is always
one path. Untracked files are listed one by one, never as a folder. At
most 500 rows are shown; beyond that one line says how many are left
out.

## Commit

With `c=<sha>`, a hex object name of at least 7 characters. The head
shows the full hash, author, date, the whole message (subject and
body) and a link per parent, so history can be walked back. The file
rows are as above, with the words `modified`, `added` and `deleted`.

The comparison is against the first parent. A merge commit therefore
shows what the merge brought into the branch; a root commit shows
every file as added. A `sha` that is no commit in this repo shows "no
such commit" in place of the page body.

## Diffs

A file row opens and closes. With 5 files or fewer every row starts
open; with more, every row starts closed. A file's diff is fetched the
first time its row opens, so a tree with hundreds of changed files
costs one listing, not hundreds of diffs.

The diff is git's own unified diff for that one path, rendered with
old and new line numbers. Lines before the first hunk (mode changes,
`Binary files … differ`) are shown as git wrote them: a file that is
dirty only because its mode changed says exactly that. More cases that
explain a dirty tree without a visible text change:

- a line that ends in a carriage return shows `␍` at its end, so a
  file whose line endings changed does not look identical on both
  sides;
- a file git lists as changed but for which it prints no diff says "no
  content difference", with a hint at line-ending normalisation.

An untracked file has no diff in git; the page shows its content as
added lines. A binary untracked file, or one over 1 MB, shows its size
instead. An empty one, a folder git lists as one entry (a nested
repository) and a symbolic link say what they are. A diff over 2000 lines is cut there, with one line saying how
many lines are left out.

git's own error for one file is shown in that file's row and never
blocks the other rows.

## Commit all

Shown in the working-tree view only, above the file list, and disabled
on a clean tree. It is the same form as on the project page's Git
card: a message, the same suggested default, Ctrl+Enter, the same
endpoint, the same three outcomes, and the same
[question while a command runs](project.md#git). After a commit the page reloads
its data, so it shows a clean tree and the new commit on top of the
recent commits.

## Recent commits

Below the file list, in both views: the last 10 commits of the
checked-out branch, each hash a link to its commit view, the one being
shown marked. The commit view also links back to the working tree.

## Reading only what git shows

The `path` of a diff request is taken literally, never as a pattern,
and must stay inside the project. The content of an untracked file is
served only when git itself lists that path as untracked and not
ignored. An ignored file (`.env`, `.magnaflow/` logs) is never
readable through this page, whatever path is asked for. An untracked
symbolic link is never followed, because its target may lie outside
the project. No diff runs an external diff tool or a textconv filter,
whatever the machine's git config says. `sha` is
validated as hex and resolved to a commit before it reaches any other
git command.

## No live updates

The data loads when the page opens, on **Refresh**, and after a
commit. No SSE event refetches it: a diff being read should not move,
and every load spawns git. Rows that are open stay open over a
refresh and refetch their diff. The summary bar still follows `lane`
and `watch` events. The page works while a command runs, which makes
it a window on what the agent has changed so far.

Why: decisions/0007-cockpit-design.md
