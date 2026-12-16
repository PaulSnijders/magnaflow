# Technical

`index.html` is the cockpit's front door. It shows every registered
project in one table, a cross-project attention list, the spec kit
card, a release card per project that has one, and the Add project
dialog. It takes no parameters and has no summary bar: the
header carries the sound toggle and the live badge. Appearance follows
[design](../concepts/design.md#shared-conventions).

## Attention

Answers "who is at bat?" across all projects. The server recomputes it
on every request (`AttentionRules.Build`) and keeps no memory. A lane
item is listed when it is:

- `questions`: always.
- `aborted`: only while it is the highest lane id in its project
  (ordinal, `0005 < 0005B < 0006`). Any higher id counts as "seen it":
  a follow-up, the next number, even a malformed lane file.
- `running` and [interrupted](../concepts/evidence-layout.md#state-yml)
  ("interrupted"): at once, no waiting period.
- `running` otherwise, with no evidence write for 15 minutes ("may be
  stuck"). Without an evidence directory the cmd file's own mtime is
  used.

`draft` and `ready` never appear. Each item links to
`command.html?p=<name>&id=<id>`. See
[command lifecycle](../concepts/command-lifecycle.md).

## Projects table

Columns: Project, Status, Draft, Ready, Running, Questions, Done,
Aborted, Watcher, Latest. Rows follow registry order (config order,
then projects added since startup). A registered project whose path is
missing stays listed, marked "(path missing)", with empty counts.

The table is built to fit a narrow window. Below 700 px wide it shows
only Project, Status and Latest (the counts and Watcher are hidden),
so it fits a 360 px phone without horizontal scroll; from 700 px up it
shows every column, without horizontal scroll. Project and Latest
always keep a readable share of the width, never collapse to nothing.
Every row is two lines; text that does not fit its column ends in `…`,
with the full text in the `title`.

The table renders from `GET /api/projects`, which is git-free and
mf-run-free (file I/O only), so it is fast on any tree. The branch is
fetched per project afterwards and never blocks the rest; a failure
shows `?`.

- **Project**: the name (link to the project page) on the first line,
  the branch muted on the second, from `/api/projects/{name}/git`,
  with ` *` when the tree is dirty.
- **Status**: one pill for the whole project, the most important state
  in its lane, from the summary's `indicator` field. The first that
  holds wins: any `questions` → questions; any `running` → running;
  any `ready` → ready; any `draft` → draft; otherwise the Latest item's
  own status (`done`, `aborted` or `malformed`). An empty lane shows
  `-`. Questions ranks first because it is the one state that waits
  on the human.
- **Counts** (Draft … Aborted): the headers are icons in the status
  pill's colour, with the word in their `title`. A zero is an empty
  cell. A count is never truncated: its column widens to the largest
  number in it, however many digits.
- **Watcher**: "alive" means `.magnaflow/mf-watch.lock` exists. Presence
  only, no PID check, unlike the project page's Watcher card.
- **Latest**: the highest-id lane item, id (link to the command page)
  on the first line, title muted on the second. No status pill: the
  Status column carries the state.

mf-run is not queried by this page; the services live on the project
page's Run card.

## Spec kit {#kit}

Answers "which projects run an old kit?" and updates them all with one
click, through each project's own `kit-update`
[action](../concepts/actions.md) (shipped by the kit, decision 0031).
The card sits below the projects card and above the release cards. It
is shown when at least one project has a kit version stamp or a
`kit-update` action.

- **Latest**: the version in the first line of `KIT.md` in
  `cockpit.new_project.spec_kit` (`# spec-kit — version X`), shown in
  the card header. Without that setting, or when the file is missing or
  has no version, there is no latest and nothing is marked behind.
- **One row per registered project** that has a stamp or the action, in
  registry order: the name (link to the project page), the installed
  version from the comment in its `docs/specs/README.md`
  (`spec-kit version: X`, or the older `mf-spec kit version: X`, in its
  first 10 lines; `-` when absent), marked behind in the `ready` colour
  when it is lower than the latest (numeric per part, a missing part is
  0, `1.10 > 1.9`; a part that is not a number is never behind), and
  the last `kit-update` run from its `last.yml` (`dd-MM HH:mm` and the
  result, styled as on the project page's Actions card; nothing when
  it never ran, a refusal or skip alone is not a run), *queued* while a
  request is pending. A project without the action (absent, or invalid
  in its `actions.yml`) shows "no kit-update action" muted instead of
  the last run; one whose watcher does not run shows "no watcher"
  muted.
- **Update all** opens a confirm dialog that names the projects it will
  request (those with the action, a running watcher and no pending
  request) and those it skips, with the reason, from the last fetch.
  Confirming sends `POST /api/kit/update`; the card then shows the
  answer, requested and skipped, until the next refetch. The request
  files raise `actions` at once, so refetches in the first 15 s keep
  the answer; the first one after that clears it. The button is
  disabled when no project can be requested. The dialog follows the
  [keyboard](#keyboard) dialog rules.
- `GET /api/kit` returns `{latest, projects: [{name, version, behind,
  action, watcher, pending, last: {run_at, result} | null}]}`, file I/O
  only, like `/api/projects`: `watcher` is the lock file's presence,
  as in the table's Watcher column. The POST asks the same thing the
  Run button asks (the watch control), so a stale lock file can show a
  project as requestable that the answer then skips with `no watcher
  runs`. A project whose path is missing is left out of the GET.
  `POST /api/kit/update` writes, per
  project that can be requested, the same request file and wake file as
  the [Actions card's Run](project.md#actions), and answers
  `{requested: [name], skipped: [{name, reason}]}` with reasons
  `no kit-update action`, `no watcher runs`, `already queued`,
  `path missing`, or the I/O error. It is never a 409 as a whole: one
  project's refusal does not stop the others.
- The requests run like any manual action: at that project's next poll,
  after a running cmd. The card refetches on SSE kind `actions` and
  `projects` from any project.

Keyboard: each row is a row (the project link); Update all is the
card's header row, the first row of the card.

Code: `Api/KitEndpoints.cs`, `Config/KitVersion.cs`, the request
write shared with the Actions card's Run in `Actions/ActionRequest.cs`.

## Release {#release}

One card per project with a `release:` section in its
`.magnaflow/config.yml`, below the projects card, in registry order,
titled with the project name (link to its project page). It renders
from the [release endpoint](../concepts/release.md#endpoint), fetched
per project after the table, so a slow probe never holds up the rest.
See [release](../concepts/release.md).

- **The chain**: one box per environment in config order, with an arrow
  between neighbours. A box shows the label (a link to `link`, new
  tab), a dot in the `done` colour when reachable and the `aborted`
  colour when not, and the short commit from `/health` in monospace. A
  503 adds a muted `503`; an unreachable box shows the reason muted
  instead of the commit. An invalid environment shows its name and
  error, styled like a failed result.
- **Steps**: each valid step sits by the arrow between its `from` and
  `to`, the arrow pointing its way; two steps on one pair stack in file
  order. A step is a button with its label. Under it: *busy* while
  `pending`, with `lastLine` muted when there is one; otherwise the last
  run's local time (`dd-MM HH:mm`) and its result, `ok` in the `done`
  colour, anything else in the `aborted` colour with `lastLine` muted
  under it; nothing when it never ran. Invalid steps are listed under
  the chain with their error, without a button.
- **Starting a step**: the button opens a confirm dialog with the
  step's `confirm` text and two buttons, the step's label and Cancel.
  Confirming sends the actions run request; a refusal (409, 404) shows
  its `error` in the card. The dialog follows the
  [keyboard](#keyboard) dialog rules.
- **Disabled**: every step button is disabled while `busy`, and while
  `watcher` is false (with the Run card's reason in its `title`).
  Nothing else: the card checks no commit, no health, no order. The
  script decides.
- A `configured: false` answer renders no card; an `error` renders the
  card with the error inline.
- Below 700 px the chain stacks vertically, arrows pointing down or up,
  steps beside their arrow.

The chain of one card is one keyboard row (the env links and step
buttons, left to right); each invalid step line is a row of its own.

## Keyboard {#keyboard}

This holds for every cockpit page: whatever the mouse can do, the
keyboard can do, and the arrow keys are the main way around. Tab and
Shift+Tab keep the browser's own order; an arrow with Ctrl, Alt,
Shift or Meta is left to the browser.

- **Rows.** A page is a column of rows in reading order. Controls
  that sit side by side on one line form one row: a table row, a list
  item, the header nav, the summary bar, a card's header buttons, a
  field with its button. Any other control is a row of its own. A
  control is a link, button, select, text field or `<summary>` that is
  visible and enabled. Links inside rendered markdown are not rows
  (Tab still reaches them), so a report full of links reads as text.
- **Up / Down** focus the first control of the previous / next row,
  without wrapping. With nothing focused, Down focuses the first row
  in view below the header and summary bar, Up the last; with no row
  in view the keys scroll the page as usual, so reading a long report
  with the arrows keeps working. The header and summary bar are
  reached by Up from the top row.
- **Left / Right** move between the controls of the current row,
  without wrapping.
- **Enter** and **Space** activate the focused control: follow a link,
  press a button, open or close a block. Space on a link follows it.
- **Selects**: the arrows move focus on and off a select and never
  change its value, so passing over the branch select or the project
  switcher never switches anything. Space or Alt+Down opens the list;
  there the browser's keys pick and Enter confirms.
- **Text fields**: in an input or textarea every arrow belongs to the
  caret. Ctrl+Enter keeps submitting where a page says so.
- **Escape** drops focus from a control or text field. The next Up or
  Down continues from where focus was, when that control is still in
  view, else as with nothing focused.
- **Dialogs**: while one is open, the rows are the dialog's own, and
  Escape closes it (from a text field too). Focus then returns to the
  control that opened it.
- **Visible**: a control reached by keyboard shows a clear focus ring
  and its row a highlight; the mouse shows neither. A row that holds a
  text field (the chat composer) never gets the row highlight: browsers
  count a clicked text field as keyboard focus, so the field's own
  focus ring is its only cue. A focused row is
  scrolled into view clear of the sticky header and summary bar.
- Focus survives a live refetch (see [page rendering](#page-rendering)).

One shared module, `assets/keynav.js`, implements this for every page
(each page module imports it). Rows are found from markup: the nearest
`[data-nav-row]`, `<tr>` or `<li>` around a control; `data-nav-late`
moves a row after the other rows of its card; `data-nav-skip` (on the
rendered markdown) hides controls from the arrows.

On this page the rows are the attention items, the project rows
(first the project link, then the Latest id), "+ Add project",
which counts as the last row of the projects card, after the projects,
then the rows of the spec kit card, and then the rows of each release
card.

## Sound cues

Only each project's Latest item is tracked. A cue plays when it turns
`done`, `questions` or `aborted`. The first render is silent, and at
most one cue plays per refetch (priority aborted > questions > done).
An older command changing status does not chime here; the project page
chimes over its full lane. The toggle is one per browser (default on),
shared with every project page. It shows a pending state until the
first click or key press on the page (browser autoplay rules).

## Add project

Opened by "+ Add project", or by the empty state's button when no
project is registered. Two tabs, Existing and New. Ctrl+Enter submits.
On success the browser goes to the new project's page. A success that
returned `warnings` (no `.git`, spec kit not copied) keeps the dialog
open to list them, and the submit button becomes "Open project". A
failure shows `error`; a failed scaffold also shows the directory it
left in place and the template's captured `output`.

`POST /api/projects` with `{mode: "new"|"existing", name, path?,
template?}`. Any other mode is a 400. One process-wide lock
(`NewProjectEndpoints.ConfigWriteGate`) serializes every
`magnaflow.yml` edit, including Remove project on the
[config page](config.md#remove-project).

**Existing**: name and path are required (400). A relative path
resolves against `cockpit.new_project.root`; a relative path without a
root is a 400. The path must be an existing directory (400). A
duplicate name (case-sensitive) or the same full path
(case-insensitive) is a 409. A missing `.git` is a returned warning,
never a refusal.

**Browse** (Existing tab): a "Browse…" button next to Path opens a
folder picker inline in the dialog, over the cockpit's own machine (not
the browser's). It starts at the folder in Path when that resolves to an
existing directory, else at `cockpit.new_project.root`, else the user's
home directory. It shows the current absolute path, an Up button
(disabled at a root), the roots as buttons (drives on Windows, `/`
elsewhere), and the subfolders sorted case-insensitively; a folder with
a `.git` carries a `git` badge. Clicking a folder enters it. "Use this
folder" writes the current path into Path and, when Name is empty, the
folder's name into Name; typing a path by hand keeps working.

`GET /api/browse?path=<abs>` (without `path`: the start folder as
above, with the Path field's value sent as `hint`) returns `{path, parent, roots, dirs: [{name, path, git}]}`, `parent`
null at a root. Only directory names leave the server, never files.
Hidden folders (the Hidden attribute, or a name starting with `.`) are
left out; a subfolder that cannot be read is still listed. A relative or
empty `path` is a 400, a missing directory a 404, an unreadable one a
403, each with `{error}` shown in the picker. It writes nothing. The
perimeter is the network, as for every cockpit endpoint (decision 0013).

**New** is offered only when `cockpit.new_project.root` is configured.
Otherwise the tab says what to add. `GET /api/new-project` returns
`{root, templates: [names], specKit: bool, separator}`; the target
preview joins root and dir name with the server's `separator`. Only names leave the
server: the request picks a template by name and can never supply a
path or command text. Validation runs in this order, and the order is
the design:

| Check | Refusal |
|---|---|
| name present | 400 |
| name not registered | 409 |
| root configured | 400 |
| sanitized dir name non-empty, not a Windows device name (`CON`, `NUL`, …) | 400 |
| `<root>/<dirname>` does not exist | 409 |
| template name exists in config | 400 |

Sanitizing trims, strips characters invalid in Windows file names and
control characters, turns whitespace into `-`, and collapses repeated
hyphens. There is no override field; the dialog previews the target.

Then, in order: mkdir; the template, if one was chosen (`copy` copies
the source's contents without a top-level `.git`; `command` gets
`{target}` and `{name}` substituted in its args, runs in the target
directory, and has a hard timeout, default 300 s, where a non-zero exit
is a failure); the spec kit into `docs/spec-kit/` (not configured or
missing is a warning); `.gitignore` gains whichever of `.magnaflow/*`,
`!.magnaflow/config.yml` and `!.magnaflow/actions.yml` are missing,
line by line; a commented
`.magnaflow/config.yml` stub, only if absent; `git init` unless the
template left a `.git`; one commit `cockpit: create project <name>`;
and a seeded draft "Adopt spec system" through the normal draft write
(a failure here is a warning). The draft is inert, so the human gate
stays where it always was.

A failed step answers 422 with `{error, output, path, warnings}` and
leaves the directory in place, unregistered, for diagnosis. Re-adding
it via Existing is the recovery.

**Registration is last**, for both modes: append to `magnaflow.yml`,
then the in-memory registry, then SSE kind `projects`. So a failure
never leaves a phantom entry. The append is a text edit, never a
parse-and-regenerate, so comments and ordering survive. `magnaflow.yml`
is not in git, so the guard is a `.bak` copy, a re-parse that must show
the new entry and every project listed before, and a restore plus 500
on any failure. Two configs are refused with a 400 before anything is
scaffolded or written: the legacy `mf-cockpit.yml` filename (the same
message as Remove project), and a `magnaflow.yml` with cockpit fields
flat at the root (move them under `cockpit:`). When no file was loaded,
a new `magnaflow.yml` is created in the user config directory. See
[machine config](../concepts/machine-config.md).

## Serving {#serving}

Every static file from `wwwroot/` (the `.html` pages, `/` itself, and
`assets/`) is sent with `Cache-Control: no-cache` next to its `ETag`.
The browser revalidates on every load and gets a `304` when nothing
changed, so after an install it never mixes an old `app.js` with a new
`style.css`. API responses are not static files and are not covered by
this rule.

## Page rendering {#page-rendering}

This holds for every cockpit page. Each page's script is an ES module
under `assets/pages/` that renders with the vendored Preact + htm
(`assets/vendor/preact-htm.js`). Shared pieces (status pill, live badge,
breadcrumb, log view, summary bar, markdown) are components in
`assets/ui.js`. Text from files, the API or model output is escaped by
the template. The only HTML injected as a string is `md.js` output,
which vets its own links ([markdown rendering](chat.md#markdown-rendering)).

A live refetch re-renders in place. Open `<details>`, expanded lists,
log tails, focus, caret, scroll position and unsaved input survive it.
A guarded handler still skips the refetch while its input is dirty.

## Live updates

SSE kinds `lane`, `projects` and `watch` from any project refetch the
whole list. `evidence` and `run` do not. A release card refetches its
own endpoint on kind `actions` from its project (a step was requested,
writes a log line or ends), and every 15 s while the page is visible
(health changes write no file). Not on `run`: every service log line
raises it, and an environment that logs its `/health` request would
make the card probe in a loop.

A project added at runtime gets its file watcher at once, through
`IProjectWatcherRegistry` (the same registry Remove project uses to
dispose one), so its lane, watcher and service events flow without a
restart. A watcher covers only the directories that exist when it
starts.

DRAFT: generated from code, not human-reviewed.

Why: decisions/0009-cockpit-add-project.md, decisions/0022-cockpit-preact-htm.md, decisions/0031-kit-skills-are-kit-owned.md
