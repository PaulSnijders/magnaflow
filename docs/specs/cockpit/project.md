# Technical

`project.html?p=<name>` is the working page for one project: what is
running, the lane, adding to the lane, git, the watcher, and the
project's actions. Card order is
the reading order and is deliberate. Appearance follows
[design](../concepts/design.md#shared-conventions).

The [Run](#run) and [Actions](#actions) cards share the first place
below the action row: in a viewport of at least 1200px they stand side
by side, Run on the left and Actions on the right, each half the page
width and each as tall as its own content. Below 1200px Actions sits
directly under Run. When only one of the two is shown, it takes the
full width. The Lane follows, so it stays as high on the page as with
Run alone. The reading order, for the
[keyboard rows](index.md#keyboard) too, is Run then Actions.

The page is a window, not an actor. Every write goes through an endpoint
that enforces the same rule the button shows, and the server answers 409
when the rule fails. Buttons explain a disabled state in their `title`
before they are pressed.

## Action row

**Check now** writes `.magnaflow/mf-watch.wake`. A running watcher polls
within about 1 s instead of finishing its backed-off sleep. The button is
enabled only while a watcher runs, because nothing would consume the
file otherwise. One late refetch follows, because the log append does
not reliably raise a file event on Windows.

**New draft** sits next to Check now and shows or hides the
[New draft command](#new-draft-command) card.

## Run

Shown only when the project has `run:` services or a `run.stable`. It
offers Start all and Stop all (hidden when there are no services), and
per service Start/Stop/Restart plus **log**: a log tail of 100 lines
headed by one info line with the details the row leaves out (the PID,
the stopped reason such as a missing pid file, and for stable the
promoted sha). Every read
and click shells out to [mf-run](../run/mf-run.md).
The page tracks no process state itself.

The state combines mf-run's two facts:

| tracked | port listening | shown as |
|---|---|---|
| yes | yes | running |
| no | yes | running (not started by mf-run) |
| yes | no | process up, port not answering |
| no | no | stopped |

The row shows only the state words; the PID and the stopped reason
are on the log's info line.

**Stable row**, only when `run.stable` is configured
([stable instance](../run/mf-run.md#stable-instance)). It sits below the
services. It shows the process state as above, plus mf-run's `state`
(building / ready / failed), its `message` when failed or when a ready
state carries one (a failed `after_promote` hook), `dirty`, and `at`, whose
`title` is the short `sha`. The log's info line shows the full `sha`
and the checked-out HEAD. **Behind** is marked when `sha` differs from the
checked-out HEAD. That HEAD comes with the run data (one
`git rev-parse HEAD`), not from the Git card, so the mark clears on the
same refetch that shows the new promote. The link is `link` shown verbatim when it is set, or
otherwise `url` with the usual loopback-host rewrite. Buttons:
Start/Stop/Restart (service name `stable`), log, and **Promote**. Promote
spawns `mf-run promote` detached and returns at once, so the cockpit's
mf-run timeout never cuts a publish short. The row follows `building`
through the normal refetch. Promote is refused (409) while a command is
`running`, because the publish would read a tree the agent is editing,
and while `state` is `building`. Start all and Stop all never touch
stable, nor a service with
[`keep_running`](../run/mf-run.md#keep-running); such a service has
its own Start/Stop/Restart like any other. A project without `run.stable` gets the card, and the API
response, it always had.

## Lane

Columns: Id, Title, Status, Attempts, Duration, Branch, action. Newest
first. Visible are the newest 10, or more when needed to show every
command above the newest `done` one, so a pile of drafts is never cut
off; the rest sits behind "+ N older". The server's ordinal order (`0005 < 0005B < 0006`)
is reversed only at render time, so a follow-up sits above its parent
(marker ↱). Duration comes from the first line of `claude.log` up to the
last evidence write. It renders as `m:ss` under an hour and `h:mm:ss`
above. A `running` row whose run is
[interrupted](../concepts/evidence-layout.md#state-yml) shows the pill
`interrupted` in the `aborted` colour, its `title` saying that no
worker process holds it, and its duration stops at the last evidence
write; the [command page](command.md#run-line) has the details and the
reset. While any command is `running`, the lane refetches every 30
seconds, because a worker that dies raises no event. A `draft` row offers **Make ready**, which flips exactly
`draft → ready` and wakes the watcher, through the same endpoint as the
command page's [button](command.md#header). See [command lifecycle](../concepts/command-lifecycle.md).

Sound cues announce terminal transitions over the *full* lane, so a
command below the fold still chimes. They are silent on first render. At
most one cue plays per refetch, with priority aborted > questions >
done.

## New draft command

Hidden until **New draft** in the action row opens it; it closes again
on that button or after a successful create. Title and body produce `docs/prompts/NNNN-cmd-<slug>.md` with
`status: draft`, the next free number, committed immediately.
Ctrl+Enter submits.

## Git

This card is loaded separately from the fast data, because it spawns git
(which takes seconds on a large untracked tree). A git error never
blocks the rest of the page.

- **Branch switch**: choosing a branch in the select runs `git switch
  <branch>` at once; there is no separate button. Only branches from
  the listed set, and choosing the current one does nothing. The select
  is disabled, with the reason in its `title`, while a guard below
  holds or a switch is in flight; after a failure it shows the branch
  git is actually on. The lane is branch state, so moving a machine between
  work branches is a checkout and nothing more. It is refused on a dirty
  tree or while a command runs. After the switch it warns, but never
  refuses, when a watcher or services are still up. A watcher with
  `git_sync` may make this switch itself, when its branch was deleted
  on the remote: see [branch follow](../watch/mf-watch.md#branch-follow).
- **↻** runs `git fetch` and reloads the list. It is the only control on
  the page that reaches the network.
- The header shows the branch, dirty or clean, and `↑N ↓M`: commits
  ahead of and behind the upstream as last fetched (`git rev-list
  --left-right --count HEAD...@{u}`, local only). Without an upstream it
  is left out. A divergence shows after **↻**, or after a refused Pull,
  since a pull fetches too. The dirty or clean pill is a link to the
  [changes page](changes.md), which lists the changed files with their
  diffs.
- Below the header: the last 10 commits of the branch. Each short hash
  is a link to that commit on the [changes page](changes.md#commit).
- **Pull** runs exactly `git pull --ff-only`. It is refused on a dirty
  tree or while a command runs. The button is then disabled and its
  `title` says why.
- **Sync** takes the Pull button's place when the copy is both ahead and
  behind, which `--ff-only` refuses. It runs `git pull --rebase`, then
  `git push`. Only local commits are replayed, never a merge or a
  force-push. Same guards as Pull (409, disabled with a `title`). On a
  conflict the rebase is aborted, so the tree is as it was, and the
  conflicting files are shown inline with git's own output. When only
  behind, the button stays Pull.
- **Commit all** commits everything and pushes, and is disabled on a
  clean tree. It reports one of: nothing to commit, committed (no
  remote), or committed and pushed. While a command runs it asks
  first: a dialog says that a command is running and that the commit
  will include whatever the agent has changed so far, with **Commit
  anyway** and **Cancel** (the default). Unlike Pull, Sync and Switch
  it is not refused, because committing a half-finished run is
  sometimes exactly what is wanted. The server enforces the question:
  the endpoint answers 409 while a command runs unless the request
  says it was confirmed. The same form is on the
  [changes page](changes.md#commit-all), next to what it will commit.

git's own exit code and output are always shown inline, never
swallowed.

## Watcher

A Start/Stop toggle, the lock line (PID and start time from
`.magnaflow/mf-watch.lock`), and the log tail. The last 10 lines are
visible, "load all" shows the rest of the fetched 100, and the expanded
state survives a live refresh. See
[watch toggle](../concepts/watch-supervision.md) for the Linux
(systemd) versus Windows (spawn/kill) split.

## Actions

Shown only when the project has `.magnaflow/actions.yml`. It sits next
to the Run card (see the top of this page), so the buttons that move
an environment are beside the services they move. See [actions](../concepts/actions.md). One row per
action, in file order: name, `description`, the schedule (`every N min`,
`daily HH:mm`, `cron <expr>` as written, or `manual`, followed by `· if <condition>` when the action
has one, `· profile <name>` when it runs under an
[agent profile](../concepts/agent-profiles.md) and `· no tree` when it
has [`tree: none`](../concepts/actions.md#the-file)), the last run (`run_at`, trigger, result, duration), a newer
refusal if there is one, and a newer skip if there is one:
`skipped <skipped_at>: condition` muted, a `condition error (…)` styled
like a failed result. Each row has **Run** and
a log tail of the last 100 lines of `.magnaflow/actions/<name>.log`,
collapsed by default.

**Run** writes `.magnaflow/actions/<name>.request` and the wake file. The
row then shows *queued* until the request file is gone. The button is
disabled, and the endpoint answers 409, while no watcher runs (nothing
would consume the request) and while a request for that action is
already pending. Its `title` names the by-hand equivalent,
`mf-worker action <name>`. An unknown name is 404. A running command
never disables Run. For most actions the request then waits for the
poll after the run; a `tree: none` action is started within about 1 s,
[beside the run](../watch/mf-watch.md#beside-a-worker-run), and its
`title` says so.

An `actions.yml` that does not parse shows the error inline instead of
rows. An invalid action keeps its row, in file order, with its name and
its error styled like a failed result in place of the schedule and last
run; it has no Run button and no log tail, and its endpoints answer 404
as for an unknown name. An `actions.yml` that git ignores
(`git check-ignore`) gets a warning line: add `!.magnaflow/actions.yml`
to `.gitignore`, or the actions stay on this machine.

## Live updates

One SSE stream (`/api/events`). The lane, watcher, run and actions cards
refetch their own data. A change to `.magnaflow/actions.yml` or under
`.magnaflow/actions/` raises kind `actions`. The Git card is deliberately not on this fast path.
Expanded lists and log tails survive a refetch.

The run card's status read is cached per project for a few seconds, so
that every open page can refetch it on one event. A change to
`.magnaflow/stable/state.yml` drops that cache before its `run` event,
so the stable row follows building → ready without waiting out the
cache. The files a publish writes under `.magnaflow/stable/` raise no
event. The HEAD that Behind compares with is read on every refetch, outside
that cache.

DRAFT: generated from code, not human-reviewed.

Why: decisions/0007-cockpit-design.md, decisions/0018-stable-instance.md
