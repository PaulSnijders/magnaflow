# Technical

`command.html?p=<name>&id=<NNNN[B-Z]-name>` tells one command's whole
story: the four lane files, the evidence, and the two writes that make
sense from here. The id is the lane id without the file type, e.g.
`0005B-fix-lava`. An unknown id is a 404, shown in place of the heading.
Appearance follows [design](../concepts/design.md#shared-conventions).
See [command lifecycle](../concepts/command-lifecycle.md) for the files
and statuses.

## Header

Title, status pill (`malformed` when the cmd file does not parse), and
one meta line: id, attempts (`n/max` when `max_attempts` is set), branch,
group, and the parse error if any. The tab title leads with the status
icon, then `id · project`.

Under the meta line sits the rst's `summary:`. It is plain text, never
markdown-rendered, and shown in full here, whereas the lane row truncates
it. It is not repeated above the Report, whose frontmatter block already
carries it. An rst without the field renders nothing.

**Make this command ready** appears only for a `draft`, as the header's
primary button. It flips exactly `draft → ready`: the server answers
409 for any other current status and commits only that file
(`cockpit: ready <id>`). Then it writes the wake file, as
[Check now](project.md) does, so a running watcher picks the command up
at once instead of after its backed-off sleep. A failed wake write is
logged and does not fail the flip.

## Run line {#run-line}

Only while the command is `running`: one line under the meta line that
says whether someone is working on it and where they are. It is there
without a click. All of it comes from
[`state.yml`](../concepts/evidence-layout.md#state-yml) and the logs;
the cockpit asks no process anything except whether that PID lives.

- **A live worker**: `worker alive (pid 48213) · attempt 1/3: agent ·
  4:12 in this phase · last output 8 s ago`. The phase reads
  `planning`, `attempt n/m: agent`, `attempt n/m: build`, `attempt n/m:
  tests` or `finishing`. Both times tick in the page. `last output` is
  the latest write of the three logs; from 15 minutes without one it
  reads `quiet for 17 min` in the warning colour: the worker lives, the
  agent may not. During `plan` and `agent` a second, muted line shows
  the agent's last step, worded as in the chat's
  [working state](chat.md#working-state) from the last tool call in
  the `claude.log` tail (`Running dotnet build`). No tool call in the
  tail, no second line. The times are counted on the server's clock
  (each response carries it), so a browser whose clock is off shows
  the same numbers.
- **An interrupted run**: `no worker process: this run was interrupted ·
  last output 13:46:38 (2 h ago)`, in the `aborted` colour, with the
  button **Reset to ready**. The button asks the worker:
  `POST …/commands/{id}/recover` spawns `<cockpit.worker.command>
  recover --project <root> <id>`
  ([recover](../worker/recover.md)) and shows its exit code and output
  inline, never swallowed. A refusal for changes in the tree links to
  the [changes page](changes.md). After exit 0 the cockpit writes the
  wake file, as Make this command ready does. The endpoint answers 409
  without spawning when the command is not an interrupted run as the
  cockpit sees it. The cockpit writes no status itself here. The
  spawn has a limit of 10 minutes; a timeout is shown as such. What
  the worker said stays on the page after the command has left
  `running`, until the page is reloaded.
- **No `state.yml`**: `no worker on this machine holds this run: it
  runs by hand or on another machine`, muted, and no button. A
  `state.yml` that cannot be read or names no process (no usable `pid`
  and `started`) counts the same, never as an error on the page.

mf-watch asks for the same recovery by itself at its next poll, so the
button is for when that was refused (changes in the tree that have
since been committed or discarded) or when no watcher runs.

## Lane files

Command, Plan, Questions and Report. The Command card shows the cmd
body only, because its frontmatter is the header. A malformed cmd shows
the raw file instead, so it stays diagnosable. Other files' frontmatter
renders as a key/value block, the body as markdown. Links to sibling
lane files (`./NNNN-{cmd,pln,qa,rst}-name.md`) are rewritten to this
page, and a same-page `#anchor` jumps within it. Every other link opens
in a new tab. Tables and heading ids follow the shared renderer (see
[chat](chat.md#markdown-rendering)).

## Evidence

The recorded session id, then tails of `claude.log`, `build.log` and
`test.log` from `.magnaflow/<id>/`. Each tail is bounded (last 200 lines,
64 KB). Each has a Pretty/Raw toggle: Pretty renders JSON lines (the
agent's stream-json) as collapsible blocks. The page never writes
there. Evidence is machine-local, so a command run on another machine
shows empty tails here, as does a log that was never written (no
`test.log` for a project without a test gate). See
[evidence layout](../concepts/evidence-layout.md).

## Continue on this command

Shown only once the story is over (`done` or `aborted`). Feedback is
required (400); the slug is optional. Ctrl+Enter submits. It creates a
follow-up draft:

- **Id**: the parent's base number plus the next free letter `B..Z`.
  Every file with that base number counts, of any type and
  well-formed or not. A follow-up of `0005B` is `0005C`. All letters
  taken is a 409.
- **Content**: title `<parent title> (follow-up)`, slug defaulting to
  the parent's name. It copies `group`, `specs`, `branch` and `base`.
  The body is the feedback, then a link back to the parent cmd and its
  rst.
- **`resume:`** is the parent's recorded agent session id (from its
  `session.yml`), so the worker continues the same session. Without
  one, the draft is still created, without `resume:`, and the page
  alerts "no recorded session — will start cold". See
  [session resume](../concepts/session-resume.md).

It is committed alone (`cockpit: create follow-up draft <id> (from
<parent>)`) and the browser moves to the new draft.

The endpoint enforces what the card shows: a parent that is not `done`
or `aborted` is a 409 with an `error` naming its status. An unknown
parent is a 409 as well.

## Live updates

`lane` and `evidence` events for this project refetch the whole page
(the summary bar on `lane`). Evidence from *any* command in the project
triggers it; the refetch is cheap.

While the command is `running` the page also refetches every 30
seconds: a worker that dies writes no file, so no event would ever say
so.

DRAFT: generated from code, not human-reviewed.

Why: decisions/0007-cockpit-design.md, decisions/0028-interrupted-runs-recover-themselves.md
