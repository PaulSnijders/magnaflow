// @ts-check
// changes.html (docs/specs/cockpit/changes.md): the working tree against HEAD, or with &c=<sha> one
// commit. Both views are a list of file rows with a diff per file. Page pattern
// (docs/specs/cockpit/index.md#page-rendering): server data lives in `state`, loaders assign and
// rerender(). Which rows are open and the diffs fetched so far are page state too, because a
// Refresh keeps the open rows and refetches exactly their diffs.
// No SSE event refetches the data: a diff being read should not move, and every load spawns git.
import { html, render, SummaryBar, CommitAllForm, startProjectChrome } from "../ui.js";
import * as Cockpit from "../app.js";
import "../keynav.js";

/** @typedef {import("../types.js").ChangedFile} ChangedFile */
/** @typedef {import("../types.js").GitChanges} GitChanges */
/** @typedef {import("../types.js").GitCommitDetail} GitCommitDetail */
/** @typedef {import("../types.js").FileDiff} FileDiff */
/** @typedef {import("../types.js").DiffLine} DiffLine */
/** @typedef {import("../types.js").GitInfo} GitInfo */
/** @typedef {import("../types.js").ProjectSummary} ProjectSummary */
/** @typedef {import("../types.js").LiveState} LiveState */
/** @typedef {{loading: boolean, data: FileDiff | null, error: string}} DiffEntry */

const project = Cockpit.qs("p") || "";
const sha = Cockpit.qs("c") || "";
const base = `/api/projects/${encodeURIComponent(project)}`;
const pageHref = `changes.html?p=${encodeURIComponent(project)}`;
const commitHref = (/** @type {string} */ hash) => `${pageHref}&c=${encodeURIComponent(hash)}`;
document.title = (sha ? sha.slice(0, 7) : "changes") + " · " + project;

/** With this many files or fewer every row starts open (changes.md#diffs). */
const OPEN_ALL_UP_TO = 5;

const state = {
  /** @type {string[]} */ projects: [],
  /** @type {ProjectSummary | null} */ summary: null,
  /** @type {LiveState | null} */ live: null,
  loading: true,
  /** @type {GitChanges | null} */ changes: null,
  /** @type {GitCommitDetail | null} */ commit: null,
  /** The list could not be loaded; for the commit view a 404 is `noCommit` instead. */
  error: "",
  noCommit: false,
  /** @type {GitInfo | null} */ git: null,
  gitError: "",
  /** Paths whose row is open. Decided once per first load, then only by the rows themselves. */
  open: /** @type {Set<string>} */ (new Set()),
  /** @type {Map<string, DiffEntry>} */ diffs: new Map(),
};
let firstLoad = true;
/** Bumped per list load, so a diff answer from before a Refresh is dropped. */
let generation = 0;

const mount = /** @type {HTMLElement} */ (document.getElementById("app"));
function rerender() {
  render(html`<${Page} state=${state}/>`, mount);
}

/** @returns {ChangedFile[]} */
function files() {
  if (sha) return state.commit ? state.commit.files : [];
  return state.changes ? state.changes.files : [];
}

async function loadDiff(/** @type {string} */ path) {
  const mine = generation;
  state.diffs.set(path, { loading: true, data: null, error: "" });
  rerender();
  const url = sha
    ? `${base}/git/commits/${encodeURIComponent(sha)}/diff?path=${encodeURIComponent(path)}`
    : `${base}/git/changes/diff?path=${encodeURIComponent(path)}`;
  /** @type {DiffEntry} */
  let entry;
  try {
    entry = { loading: false, data: await Cockpit.api(url), error: "" };
  } catch (err) {
    // One file's failure stays in that file's row and never blocks the others.
    entry = { loading: false, data: null, error: /** @type {Error} */ (err).message };
  }
  if (mine !== generation) return;
  state.diffs.set(path, entry);
  rerender();
}

async function loadList() {
  generation++;
  state.loading = true;
  rerender();
  try {
    if (sha) state.commit = await Cockpit.api(`${base}/git/commits/${encodeURIComponent(sha)}`);
    else state.changes = await Cockpit.api(`${base}/git/changes`);
    state.error = "";
    state.noCommit = false;
  } catch (err) {
    const body = /** @type {any} */ (err).body;
    state.noCommit = !!sha && !!body && body.error === "no such commit";
    state.error = /** @type {Error} */ (err).message;
    state.commit = null;
    state.changes = null;
  }
  const list = files();
  if (firstLoad && !state.error) {
    // The initial open state, decided once: not on a render, and not again on a Refresh.
    state.open = new Set(list.length <= OPEN_ALL_UP_TO ? list.map((f) => f.path) : []);
    firstLoad = false;
  } else {
    // Rows that are open stay open; a row whose file is gone has nothing left to show.
    const present = new Set(list.map((f) => f.path));
    state.open = new Set([...state.open].filter((p) => present.has(p)));
  }
  state.diffs = new Map();
  state.loading = false;
  rerender();
  for (const path of state.open) loadDiff(path);
}

async function loadGit() {
  try {
    state.git = await Cockpit.api(`${base}/git`);
    state.gitError = "";
  } catch (err) {
    state.gitError = /** @type {Error} */ (err).message;
  }
  rerender();
}

const reload = () => Promise.all([loadList(), loadGit()]);

function onToggle(/** @type {string} */ path, /** @type {boolean} */ open) {
  if (open === state.open.has(path)) return;
  if (open) state.open.add(path); else state.open.delete(path);
  if (open && !state.diffs.has(path)) loadDiff(path);
  else rerender();
}

// ---- components ----

const counts = (/** @type {{added: number | null, deleted: number | null}} */ c) =>
  html`<span class="chg-counts"><span class="chg-add">+${c.added ?? 0}</span> <span class="chg-del">−${c.deleted ?? 0}</span></span>`;

const SIGN = { add: "+", del: "-", context: " " };

/** @param {{diff: FileDiff}} props */
function DiffView({ diff }) {
  if (diff.error) return html`<div class="run-result run-error">${diff.error}</div>`;
  if (!diff.lines.length) {
    return html`<div class="chg-note muted">${diff.note ||
      "no content difference — git lists this file as changed but prints no diff. Often a line-ending normalisation (core.autocrlf, .gitattributes) or a file that was only touched."}</div>`;
  }
  const left = diff.total - diff.lines.length;
  return html`
    ${diff.note ? html`<div class="chg-note muted">${diff.note}</div>` : null}
    <div class="diff" data-nav-skip>
      <div class="diff-body">
        ${diff.lines.map((/** @type {DiffLine} */ l) => html`
          <div class=${"diff-line diff-" + l.kind}>
            <span class="diff-num">${l.old ?? ""}</span>
            <span class="diff-num">${l.new ?? ""}</span>
            <span class="diff-text">${(/** @type {Record<string, string>} */ (SIGN)[l.kind] ?? "") + l.text}${l.cr ? html`<span class="diff-cr" title="carriage return: this line ends in CR LF">␍</span>` : null}</span>
          </div>`)}
      </div>
    </div>
    ${diff.truncated ? html`<div class="chg-note muted">… ${left} more ${left === 1 ? "line" : "lines"} not shown</div>` : null}`;
}

/** @param {{file: ChangedFile, open: boolean, entry: DiffEntry | undefined}} props */
function FileRow({ file, open, entry }) {
  let body = null;
  if (open) {
    if (!entry || entry.loading) body = html`<div class="chg-note muted">Loading…</div>`;
    else if (entry.error) body = html`<div class="run-result run-error">${entry.error}</div>`;
    else if (entry.data) body = html`<${DiffView} diff=${entry.data}/>`;
  }
  return html`
    <details class="chg-file" open=${open}
      onToggle=${(/** @type {any} */ e) => onToggle(file.path, e.currentTarget.open)}>
      <summary>
        <span class=${"chg-status " + file.status}>${file.status}</span>
        <span class="chg-path">${file.path}</span>
        ${file.binary ? html`<span class="muted">binary</span>` : (file.added == null ? null : counts(file))}
      </summary>
      ${body}
    </details>`;
}

/** @param {{list: ChangedFile[], total: number, open: Set<string>, diffs: Map<string, DiffEntry>}} props */
function FileList({ list, total, open, diffs }) {
  const left = total - list.length;
  return html`
    <div class="chg-files">
      ${list.map((f) => html`<${FileRow} key=${f.path} file=${f} open=${open.has(f.path)} entry=${diffs.get(f.path)}/>`)}
    </div>
    ${left > 0 ? html`<div class="chg-note muted">… ${left} more ${left === 1 ? "file" : "files"} not shown</div>` : null}`;
}

const filesWord = (/** @type {number} */ n) => `${n} ${n === 1 ? "file" : "files"}`;

const RefreshButton = ({ /** @type {boolean} */ loading }) => html`
  <button id="changes-refresh" class="secondary" disabled=${loading} onClick=${reload}
    title="Read the list again; open rows stay open and refetch their diff">Refresh</button>`;

/** @param {{s: typeof state}} props */
function WorkingTree({ s }) {
  const c = s.changes;
  let head;
  if (s.error) head = html`<span class="run-result run-error">${s.error}</span>`;
  else if (!c) head = "Loading…";
  else if (!c.available) head = `git not available for this project${c.error ? " — " + c.error : ""}`;
  else {
    head = [
      "branch ", html`<strong>${c.branch || "-"}</strong>`, " ",
      c.total === 0
        ? [html`<span class="pill done">clean</span>`, " the working tree is clean: nothing differs from HEAD"]
        : [html`<span class="pill aborted">dirty</span>`, " ", filesWord(c.total), " ", counts(c)],
    ];
  }
  const available = !!(c && c.available);
  const dirty = available && (c?.total ?? 0) > 0;
  return html`
    <div class="card">
      <h2>
        Working tree
        <span class="row-inline" data-nav-row><${RefreshButton} loading=${s.loading}/></span>
      </h2>
      <div id="changes-head" class="muted">${head}</div>
      <${CommitAllForm} base=${base} source=${c} available=${available} dirty=${dirty}
        defaultMessage=${c ? c.defaultCommitMessage : null} onCommitted=${reload}/>
      ${dirty && c ? html`<${FileList} list=${c.files} total=${c.total} open=${s.open} diffs=${s.diffs}/>` : null}
    </div>`;
}

/** @param {{s: typeof state}} props */
function CommitView({ s }) {
  const c = s.commit;
  const back = html`<a href=${pageHref}>← working tree</a>`;
  if (s.noCommit) {
    return html`<div class="card"><h2>Commit</h2><div id="changes-head">no such commit: <code>${sha}</code> · ${back}</div></div>`;
  }
  let body;
  if (s.error) body = html`<div class="run-result run-error">${s.error}</div>`;
  else if (!c) body = html`<div class="muted">Loading…</div>`;
  else {
    body = html`
      <div id="changes-head">
        <div><code>${c.hash}</code></div>
        <div class="muted">${c.author}, ${Cockpit.formatDate(c.date)}</div>
        <pre class="chg-message">${c.body ? c.subject + "\n\n" + c.body : c.subject}</pre>
        <div class="muted" data-nav-row>
          ${c.parents.length
            ? [c.parents.length === 1 ? "parent " : "parents ", c.parents.map((p, i) => [i ? ", " : null,
                html`<a href=${commitHref(p)} title="Open the parent commit"><code>${p.slice(0, 7)}</code></a>`,
                c.parents.length > 1 && i === 0 ? " (first, compared with)" : null])]
            : "root commit: no parent, every file is added"}
          ${" · "}${back}
        </div>
        <div class="muted">${filesWord(c.total)} ${counts(c)}</div>
      </div>
      <${FileList} list=${c.files} total=${c.total} open=${s.open} diffs=${s.diffs}/>`;
  }
  return html`
    <div class="card">
      <h2>
        Commit
        <span class="row-inline" data-nav-row><${RefreshButton} loading=${s.loading}/></span>
      </h2>
      ${body}
    </div>`;
}

/** @param {{git: GitInfo | null, error: string, shown: string | null}} props */
function RecentCommits({ git, error, shown }) {
  let body;
  if (error) body = html`<div class="muted">${error}</div>`;
  else if (!git) body = html`<div class="muted">Loading…</div>`;
  else if (!git.available) body = html`<div class="muted">git not available for this project</div>`;
  else if (!git.commits || !git.commits.length) body = html`<div class="muted">no commits yet</div>`;
  else {
    body = html`<ul class="specs-tree">${git.commits.map((c) => html`
      <li key=${c.hash} class=${c.hash === shown ? "chg-shown" : ""}>
        <a href=${commitHref(c.hash)}><code>${c.hash.slice(0, 7)}</code></a> ${c.message}
        ${" "}<span class="muted">— ${c.author}, ${Cockpit.formatDate(c.date)}</span>
        ${c.hash === shown ? html` <span class="pill ready">shown</span>` : null}
      </li>`)}</ul>`;
  }
  return html`<div class="card"><h2>Recent commits</h2>${body}</div>`;
}

/** @param {{state: typeof state}} props */
function Page({ state: s }) {
  return html`
    <${SummaryBar} project=${project} projects=${s.projects} summary=${s.summary} live=${s.live}/>
    <main>
      ${sha ? html`<${CommitView} s=${s}/>` : html`<${WorkingTree} s=${s}/>`}
      ${s.noCommit ? null : html`<${RecentCommits} git=${s.git} error=${s.gitError} shown=${s.commit ? s.commit.hash : null}/>`}
    </main>`;
}

// ---- boot ----

const refreshSummary = startProjectChrome({ project, label: "changes", chrome: state, rerender });
rerender();

// The summary bar follows lane and watch events; the page's own data does not (changes.md
// "No live updates").
Cockpit.live({
  project,
  onState: (/** @type {LiveState} */ live) => { state.live = live; rerender(); },
  handlers: [
    { kind: "lane", refetch: refreshSummary },
    { kind: "watch", refetch: refreshSummary },
  ],
});

reload();
