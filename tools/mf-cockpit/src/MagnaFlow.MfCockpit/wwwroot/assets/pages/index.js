// @ts-check
// index.html, the front door (docs/specs/cockpit/index.md). Same page pattern as project.js:
// server data in `state`, loaders assign and rerender(); dialog contents, tabs and unsaved input
// are useState in the component that owns them.
import {
  html, render, useState, useEffect, useLayoutEffect, useRef, StatusPill, LiveBadge, SoundToggle, Dialog, ctrlEnter,
} from "../ui.js";
import * as Cockpit from "../app.js";
import "../keynav.js";

/** @typedef {import("../types.js").ProjectSummary} ProjectSummary */
/** @typedef {import("../types.js").LiveState} LiveState */
/** @typedef {import("../types.js").GitInfo} GitInfo */
/** @typedef {import("../types.js").NewProjectInfo} NewProjectInfo */
/** @typedef {import("../types.js").BrowseListing} BrowseListing */
/** @typedef {import("../types.js").AddProjectResult} AddProjectResult */
/** @typedef {import("../types.js").ReleaseStatus} ReleaseStatus */
/** @typedef {import("../types.js").ReleaseStep} ReleaseStep */
/** @typedef {import("../types.js").KitStatus} KitStatus */
/** @typedef {import("../types.js").KitProject} KitProject */
/** @typedef {import("../types.js").KitUpdateResult} KitUpdateResult */
/** @typedef {{text: string, cls?: string, title?: string}} Cell */

const state = {
  /** @type {ProjectSummary[] | null} */ projects: null,
  /** Only the first load's failure is shown (in the attention list), as before. @type {string | null} */
  loadError: null,
  /** Branch cell per project, fetched after the table. @type {Record<string, Cell>} */
  branchFor: {},
  /** @type {LiveState | null} */ live: null,
  /** Release card per project (index.md#release), fetched per project after the table; a
   * `configured: false` answer is kept too, so it renders no card. @type {Record<string, ReleaseStatus>} */
  release: {},
  /** The spec kit card (index.md#kit); null until the first answer. @type {KitStatus | null} */
  kit: null,
  /** The last Update all answer, shown until a refetch clears it (see loadKit). @type {{result: KitUpdateResult | null, error: string, at: number} | null} */
  kitAnswer: null,
};

const mount = /** @type {HTMLElement} */ (document.getElementById("app"));
const headerNav = /** @type {HTMLElement} */ (document.getElementById("header-nav"));
function rerender() {
  render(html`<${Page} state=${state}/>`, mount);
  // Index header: sound toggle before the live badge (ontwerp-sound-cues.md). The project pages
  // carry theirs in the summary bar.
  render(html`<${SoundToggle}/><${LiveBadge} live=${state.live}/>`, headerNav);
}

// Announce terminal transitions of each project's newest command (the `latest` field, v0.5 item
// 6). The tracker is silent on the first load and only chimes on an observed change.
const cues = Cockpit.cueTracker();

async function load() {
  const projects = /** @type {ProjectSummary[]} */ (await Cockpit.api("/api/projects"));
  state.projects = projects;
  rerender();
  cues.observe(projects
    .filter((p) => p.latest)
    .map((p) => ({ project: p.name, id: p.latest?.id, status: p.latest?.status })));
  // Slow half, fetched separately per project so an expensive `git status` never delays the fast
  // counts/attention data above. mf-run is not queried here (index.md "Projects table").
  projects.forEach((p) => loadGitBranch(p.name));
  // Release cards: fetched once per project here (later by their own events and the 15 s timer),
  // so a lane event never re-probes every environment.
  projects.filter((p) => !(p.name in state.release)).forEach((p) => loadRelease(p.name));
  loadKit();
}

// The spec kit card (index.md#kit): file I/O only on the server, refetched with the list and on
// any `actions` event. One fetch at a time, with one more after it when an event came meanwhile.
// Update all's own request files raise `actions` at once, so the answer outlives the refetches of
// its first seconds (KIT_ANSWER_MS); the first refetch after that clears it.
const KIT_ANSWER_MS = 15000;
let kitInFlight = /** @type {boolean | null} */ (null);
async function loadKit() {
  if (kitInFlight !== null) { kitInFlight = true; return; }
  try {
    do {
      kitInFlight = false;
      try {
        state.kit = /** @type {KitStatus} */ (await Cockpit.api("/api/kit"));
        if (state.kitAnswer && Date.now() - state.kitAnswer.at > KIT_ANSWER_MS) state.kitAnswer = null;
        rerender();
      } catch {
        // Keep the last answer; a card that never answered stays hidden.
      }
    } while (kitInFlight);
  } finally {
    kitInFlight = null;
  }
}

// One fetch per project at a time; an event during a fetch runs it once more afterwards, so the
// card always ends on the state after the last event.
/** @type {Map<string, boolean>} project → "again after this one" */
const releaseInFlight = new Map();
async function loadRelease(/** @type {string} */ name) {
  if (releaseInFlight.has(name)) { releaseInFlight.set(name, true); return; }
  releaseInFlight.set(name, false);
  try {
    do {
      releaseInFlight.set(name, false);
      try {
        state.release[name] = /** @type {ReleaseStatus} */ (await Cockpit.api(`/api/projects/${encodeURIComponent(name)}/release`));
        rerender();
      } catch {
        // Keep the last answer; a project that never answered gets no card.
      }
    } while (releaseInFlight.get(name));
  } finally {
    releaseInFlight.delete(name);
  }
}

/** Every card that is configured: the 15 s timer and a refetch without an event. */
function loadConfiguredReleases() {
  Object.entries(state.release).filter(([, r]) => r.configured).forEach(([name]) => loadRelease(name));
}

/** An `actions` or `run` event refetches its own project's card only, configured or not. */
function onReleaseEvent(/** @type {{project?: string} | undefined} */ evt) {
  if (evt && evt.project) {
    if (state.projects && state.projects.some((p) => p.name === evt.project)) loadRelease(evt.project);
  } else {
    loadConfiguredReleases();
  }
}

async function loadGitBranch(/** @type {string} */ name) {
  try {
    const info = /** @type {GitInfo} */ (await Cockpit.api(`/api/projects/${encodeURIComponent(name)}/git`));
    state.branchFor[name] = { text: (info.branch || "-") + (info.dirty ? " *" : "") };
  } catch {
    state.branchFor[name] = { text: "?" };
  }
  rerender();
}

// ---- cards ----

function AttentionCard({ /** @type {ProjectSummary[] | null} */ projects, /** @type {string | null} */ error }) {
  let items;
  if (!projects) {
    items = html`<li class="muted">${error || "Loading…"}</li>`;
  } else {
    const all = projects.flatMap((p) => p.attention.map((a) => ({ ...a, project: p.name })));
    items = all.length
      ? all.map((a) => html`
        <li>
          <${StatusPill} status=${a.status}/>
          ${" "}<a href=${`command.html?p=${encodeURIComponent(a.project)}&id=${encodeURIComponent(a.id)}`}>${a.project} / ${a.title}</a>
          ${" "}<span class="muted">${a.reason}</span>
        </li>`)
      : html`<li class="muted">Nothing needs attention.</li>`;
  }
  return html`
    <div class="card">
      <h2>Attention</h2>
      <ul class="attention-list" id="attention-list">${items}</ul>
    </div>`;
}

// The count columns (index.md "Projects table"): icon headers in the status pill's colour, the
// word in the title; a zero renders as an empty cell.
const COUNT_COLUMNS = /** @type {const} */ ([
  ["draft", "✎"], ["ready", "▸"], ["running", "↻"], ["questions", "?"], ["done", "✓"], ["aborted", "✕"],
]);

// The highest-id lane command (ontwerp-v0.5.md item 6): id link on line 1, title muted on line 2.
// No pill — the Status column carries the state.
function LatestCell({ /** @type {string} */ name, /** @type {import("../types.js").CommandRef | null} */ latest }) {
  if (!latest) return html`<span class="muted">-</span>`;
  return html`
    <a href=${`command.html?p=${encodeURIComponent(name)}&id=${encodeURIComponent(latest.id)}`} title=${latest.id}>${latest.id}</a>
    <span class="cell-line2 muted" title=${latest.title}>${latest.title}</span>`;
}

/** @param {{projects: ProjectSummary[] | null, branchFor: Record<string, Cell>, onAdd: () => void}} props */
function ProjectsCard({ projects, branchFor, onAdd }) {
  let rows = null;
  if (projects && !projects.length) {
    rows = html`<tr><td colspan="10" class="muted">No projects yet — <button type="button" id="add-project-empty-btn" class="secondary" onClick=${onAdd}>+ Add project</button></td></tr>`;
  } else if (projects) {
    rows = projects.map((p) => {
      const branch = branchFor[p.name];
      const line2 = p.exists ? (branch ? branch.text : "…") : "(path missing)";
      return html`
        <tr key=${p.name}>
          <td class="cell-project">
            <a class="project-link" href=${"project.html?p=" + encodeURIComponent(p.name)} title=${p.name}>${p.name}</a>
            <span class="cell-line2 muted" title=${line2}>${line2}</span>
          </td>
          <td class="cell-status">${p.indicator ? html`<${StatusPill} status=${p.indicator}/>` : html`<span class="muted">-</span>`}</td>
          ${COUNT_COLUMNS.map(([key]) => html`<td class="cell-count">${p.counts[key] || ""}</td>`)}
          <td class="cell-watcher">${p.watcherAlive ? html`<span class="pill ready">alive</span>` : html`<span class="muted">-</span>`}</td>
          <td class="cell-latest"><${LatestCell} name=${p.name} latest=${p.latest}/></td>
        </tr>`;
    });
  }
  // A count is never truncated (index.md "Counts"): each count header gets a width from the longest
  // number in its column; the fixed table layout sizes the column from it. 1.9rem is the minimum.
  const countWidth = (/** @type {string} */ key) => {
    const digits = Math.max(0, ...(projects || []).map((p) => String(p.counts[key] || "").length));
    return `width: max(1.9rem, calc(${digits}ch + 0.7rem))`;
  };
  return html`
    <div class="card">
      <h2>
        Projects
        <span class="row-inline" data-nav-row data-nav-late><button id="add-project-btn" class="secondary" onClick=${onAdd}>+ Add project</button></span>
      </h2>
      <div class="table-wrap">
        <table class="projects-table">
          <thead>
            <tr>
              <th class="cell-project">Project</th><th class="cell-status">Status</th>
              ${COUNT_COLUMNS.map(([key, icon]) => html`<th class="cell-count count-${key}" style=${countWidth(key)} title=${key[0].toUpperCase() + key.slice(1)}>${icon}</th>`)}
              <th class="cell-watcher">Watcher</th><th class="cell-latest">Latest</th>
            </tr>
          </thead>
          <tbody id="projects-body">${rows}</tbody>
        </table>
      </div>
    </div>`;
}

// ---- Add project dialog ----

function sanitizeDirName(/** @type {string} */ name) {
  const stripped = (name || "").trim().replace(/[<>:"/\\|?*\x00-\x1f]/g, "");
  return stripped.replace(/\s+/g, "-").replace(/-{2,}/g, "-").replace(/^-+|-+$/g, "");
}

function lastPathSegment(/** @type {string} */ path) {
  const parts = path.split(/[\\/]+/).filter(Boolean);
  const last = parts.length ? parts[parts.length - 1] : "";
  return /^[A-Za-z]:$/.test(last) && parts.length === 1 ? "" : last; // a drive root has no name
}

/**
 * Path field plus Browse (docs/specs/cockpit/index.md "Browse"): a server-side folder picker over
 * the cockpit's own machine, inline under Path. The Path field stays the request's source of truth.
 * @param {{path: string, setPath: (v: string) => void, name: string, setName: (v: string) => void,
 *   onKeyDown: (e: KeyboardEvent) => void, submit: () => void}} props
 */
function PathPicker({ path, setPath, name, setName, onKeyDown, submit }) {
  const [open, setOpen] = useState(false);
  const [listing, setListing] = useState(/** @type {BrowseListing | null} */ (null));
  const [error, setError] = useState("");
  const pathRef = useRef(/** @type {HTMLInputElement | null} */ (null));
  const listRef = useRef(/** @type {HTMLUListElement | null} */ (null));
  const focusPath = useRef(false);

  useLayoutEffect(() => { if (listRef.current) listRef.current.scrollTop = 0; }, [listing]);
  useEffect(() => {
    if (focusPath.current && pathRef.current) { focusPath.current = false; pathRef.current.focus(); }
  });

  const load = async (/** @type {string} */ query) => {
    setError("");
    try {
      setListing(await Cockpit.api("/api/browse?" + query));
    } catch (err) {
      const e = /** @type {any} */ (err);
      setError((e.body && e.body.error) || e.message);
    }
  };
  const browseTo = (/** @type {string} */ p) => load("path=" + encodeURIComponent(p));

  const close = () => { setOpen(false); setListing(null); setError(""); };
  const toggle = () => {
    if (open) { close(); return; }
    setOpen(true);
    load("hint=" + encodeURIComponent(path.trim()));
  };
  const use = () => {
    if (!listing) return;
    setPath(listing.path);
    if (!name.trim()) setName(lastPathSegment(listing.path));
    close();
    focusPath.current = true;
  };
  // Ctrl+Enter submits from inside the panel too; a plain Enter there never submits the form
  // (on a panel button it just clicks that button).
  const panelKey = (/** @type {KeyboardEvent} */ e) => {
    if (e.key !== "Enter") return;
    if (e.ctrlKey || e.metaKey) {
      e.preventDefault();
      submit();
    } else if (!(/** @type {HTMLElement} */ (e.target)).closest("button")) {
      e.preventDefault();
    }
  };

  return html`
    <div class="field">
      <label for="existing-path">Path</label>
      <div class="browse-path-row" data-nav-row>
        <input type="text" id="existing-path" ref=${pathRef} placeholder="absolute, or relative to new_project.root"
          value=${path} onInput=${(/** @type {any} */ e) => setPath(e.currentTarget.value)} onKeyDown=${onKeyDown}/>
        <button type="button" id="browse-toggle" class="secondary" aria-expanded=${String(open)} aria-controls="browse-panel" onClick=${toggle}>Browse…</button>
      </div>
      <div id="browse-panel" class="browse-panel" style=${open ? "" : "display:none;"} onKeyDown=${panelKey}>
        <div id="browse-current" class="browse-current">${listing ? listing.path : "-"}</div>
        <div class="browse-toolbar" data-nav-row>
          <button type="button" id="browse-up" class="secondary browse-small" disabled=${!(listing && listing.parent)}
            onClick=${() => listing && listing.parent && browseTo(listing.parent)}>Up</button>
          <span id="browse-roots" class="browse-roots">${listing ? listing.roots.map((r) => html`
            <button type="button" class="secondary browse-small" onClick=${() => browseTo(r)}>${r}</button>`) : null}</span>
        </div>
        <ul id="browse-list" class="browse-list" ref=${listRef}>${listing
          ? (listing.dirs.length
            ? listing.dirs.map((d) => html`
              <li key=${d.path}><button type="button" class="browse-dir" onClick=${() => browseTo(d.path)}><span class="browse-name">${d.name}</span>${d.git ? [" ", html`<span class="pill done">git</span>`] : null}</button></li>`)
            : html`<li class="muted browse-empty">No subfolders.</li>`)
          : null}</ul>
        <div id="browse-error" class="dialog-error">${error}</div>
        <div class="browse-toolbar browse-actions">
          <button type="button" id="browse-use" class="secondary" disabled=${!listing} onClick=${use}>Use this folder</button>
        </div>
      </div>
    </div>`;
}

/**
 * "+ Add project" (ontwerp-v0.4.md "The dialog"). Remounted on every open (the page bumps its
 * key), so each open starts on the Existing tab with empty fields, as the reset did before.
 * @param {{open: boolean, onClose: () => void}} props
 */
function AddProjectDialog({ open, onClose }) {
  const [tab, setTab] = useState("existing");
  const [existingName, setExistingName] = useState("");
  const [existingPath, setExistingPath] = useState("");
  const [newName, setNewName] = useState("");
  const [template, setTemplate] = useState("");
  const [info, setInfo] = useState(/** @type {NewProjectInfo | null} */ (null));
  const [infoError, setInfoError] = useState("");
  const [error, setError] = useState("");
  const [output, setOutput] = useState("");
  const [warnings, setWarnings] = useState(/** @type {{lead: string, items: string[]} | null} */ (null));
  // Set after a successful add that came with warnings: the dialog stays open to show them and the
  // submit button becomes "Open project".
  const [added, setAdded] = useState(/** @type {string | null} */ (null));
  const [submitting, setSubmitting] = useState(false);
  const formRef = useRef(/** @type {HTMLFormElement | null} */ (null));

  useEffect(() => {
    if (!open) return;
    Cockpit.api("/api/new-project")
      .then((/** @type {NewProjectInfo} */ i) => { setInfo(i); setInfoError(""); })
      .catch((/** @type {Error} */ err) => setInfoError(err.message));
  }, [open]);

  const submitForm = () => { if (formRef.current) formRef.current.requestSubmit(); };
  // Ctrl+Enter submits (ontwerp-v0.5.md item 9); the native <dialog> already closes on Esc.
  const onKey = ctrlEnter(submitForm);

  const submit = async (/** @type {Event} */ e) => {
    e.preventDefault();
    if (added) {
      location.href = "project.html?p=" + encodeURIComponent(added);
      return;
    }
    setAdded(null);
    setError("");
    setOutput("");
    setWarnings(null);

    let body;
    if (tab === "existing") {
      const name = existingName.trim();
      const path = existingPath.trim();
      if (!name || !path) { setError("name and path are required"); return; }
      body = { mode: "existing", name, path };
    } else {
      const name = newName.trim();
      if (!name) { setError("name is required"); return; }
      body = { mode: "new", name, template: template || null };
    }

    setSubmitting(true);
    try {
      /** @type {AddProjectResult} */
      const result = await Cockpit.api("/api/projects", {
        method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body),
      });
      if (result.warnings && result.warnings.length) {
        // Registered, but with something to know (no .git, spec kit not copied): show it first.
        setAdded(result.name);
        setWarnings({ lead: `Added "${result.name}" with warnings:`, items: result.warnings });
        return;
      }
      onClose();
      location.href = "project.html?p=" + encodeURIComponent(result.name);
    } catch (err) {
      // A failed scaffold (422) also returns the template's captured output and the directory it
      // left in place; show both rather than discarding them.
      const b = /** @type {any} */ (err).body || {};
      setError(/** @type {Error} */ (err).message + (b.path ? ` (left in place: ${b.path})` : ""));
      if (b.output) setOutput(b.output);
      if (b.warnings && b.warnings.length) setWarnings({ lead: "Warnings:", items: b.warnings });
    } finally {
      setSubmitting(false);
    }
  };

  const root = info && info.root;
  const dirName = sanitizeDirName(newName);
  const preview = root && dirName ? `${root.replace(/[\\/]+$/, "")}${info?.separator}${dirName}` : "-";
  const hint = infoError || (info && !info.root ? "Add cockpit.new_project.root to magnaflow.yml to create new projects here." : "");

  const tabBtn = (/** @type {string} */ t, /** @type {string} */ label) => html`
    <button type="button" class="segmented-btn tab-btn" aria-pressed=${String(tab === t)} onClick=${() => setTab(t)}>${label}</button>`;

  return html`
    <${Dialog} id="add-project-dialog" open=${open} onClose=${onClose}>
      <form id="add-project-form" ref=${formRef} onSubmit=${submit}>
        <div class="dialog-header">
          <h2>Add project</h2>
          <button type="button" id="add-project-close" class="icon-btn" aria-label="Close" onClick=${onClose}>×</button>
        </div>

        <div class="segmented" role="tablist" data-nav-row>
          ${tabBtn("existing", "Existing")}
          ${tabBtn("new", "New")}
        </div>

        <div id="tab-existing" class="add-project-tab" style=${tab === "existing" ? "" : "display:none;"}>
          <div class="field"><label for="existing-name">Name</label><input type="text" id="existing-name" placeholder="my-project"
            value=${existingName} onInput=${(/** @type {any} */ e) => setExistingName(e.currentTarget.value)} onKeyDown=${onKey}/></div>
          <${PathPicker} path=${existingPath} setPath=${setExistingPath} name=${existingName} setName=${setExistingName}
            onKeyDown=${onKey} submit=${submitForm}/>
        </div>

        <div id="tab-new" class="add-project-tab" style=${tab === "new" ? "" : "display:none;"}>
          <div id="new-project-hint" class="muted" style=${hint ? "" : "display:none;"}>${hint}</div>
          <div id="new-project-fields" style=${hint ? "display:none;" : ""}>
            <div class="field"><label for="new-name">Name</label><input type="text" id="new-name" placeholder="my-project"
              value=${newName} onInput=${(/** @type {any} */ e) => setNewName(e.currentTarget.value)} onKeyDown=${onKey}/></div>
            <div class="field">
              <label for="new-template">Template</label>
              <select id="new-template" onChange=${(/** @type {any} */ e) => setTemplate(e.currentTarget.value)}>
                <option value="" selected=${template === ""}>(empty)</option>
                ${(info ? info.templates : []).map((t) => html`<option key=${t} value=${t} selected=${t === template}>${t}</option>`)}
              </select>
            </div>
            <div class="field">
              <label>Target path</label>
              <div class="muted target-preview" id="new-target-preview">${preview}</div>
            </div>
          </div>
        </div>

        <div id="add-project-error" class="dialog-error">${error}</div>
        <pre id="add-project-output" class="dialog-output" style=${output ? "" : "display:none;"}>${output}</pre>
        <div id="add-project-warnings" class="muted" style=${warnings ? "" : "display:none;"}>${warnings
          ? [warnings.lead, html`<ul>${warnings.items.map((w) => html`<li>${w}</li>`)}</ul>`]
          : null}</div>
        <div class="dialog-footer" data-nav-row>
          <button type="button" id="add-project-cancel" class="secondary" onClick=${onClose}>Cancel</button>
          <button type="submit" id="add-project-submit" title="Ctrl+Enter to add" disabled=${submitting}>${added ? "Open project" : "Add project"}</button>
        </div>
      </form>
    <//>`;
}

// ---- Release cards (index.md#release) ----

const NO_WATCHER = "no watcher runs for this project: nothing would pick the request up";

/** `dd-MM HH:mm` in local time. */
function shortTime(/** @type {string | null} */ iso) {
  if (!iso) return "";
  const d = new Date(iso);
  if (isNaN(d.getTime())) return iso;
  const p = (/** @type {number} */ n) => String(n).padStart(2, "0");
  return `${p(d.getDate())}-${p(d.getMonth() + 1)} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** One environment box: label (link), reachability dot, short commit or the reason. */
function EnvBox({ env }) {
  if (env.error) {
    return html`<div class="release-env invalid">
      <strong>${env.name || "?"}</strong>
      <span class="action-error">${env.error}</span>
    </div>`;
  }
  const h = env.health;
  const commit = h && h.body && typeof h.body.commit === "string" ? h.body.commit.slice(0, 7) : "";
  return html`<div class="release-env">
    <div class="release-env-head">
      <span class=${"release-dot" + (h && h.reachable ? " ok" : "")} title=${h && h.reachable ? "reachable" : "unreachable"}></span>
      <a href=${env.link} target="_blank" rel="noopener" title=${env.link}>${env.label}</a>
    </div>
    <div class="release-env-state">
      ${h && h.reachable
        ? html`<code>${commit || "-"}</code>${h.status === 503 ? html` <span class="muted">503</span>` : null}`
        : html`<span class="muted">${(h && h.reason) || "unreachable"}</span>`}
    </div>
  </div>`;
}

/** One step by its arrow: the button, then busy / last run / lastLine. */
function StepControl({ step, forward, disabled, title, onStart }) {
  const last = step.last;
  let status = null;
  if (step.pending) {
    status = html`<em>busy</em>${step.lastLine ? html`<span class="muted release-line" title=${step.lastLine}>${step.lastLine}</span>` : null}`;
  } else if (last) {
    const ok = last.result === "ok";
    status = html`<span>${shortTime(last.runAt)} <span class=${ok ? "release-ok" : "action-error"}>${last.result || "?"}</span></span>
      ${!ok && step.lastLine ? html`<span class="muted release-line" title=${step.lastLine}>${step.lastLine}</span>` : null}`;
  }
  return html`<div class="release-step">
    <span class=${"release-arrow " + (forward ? "fwd" : "back")} aria-hidden="true"></span>
    <button type="button" class="secondary" disabled=${disabled} title=${title} onClick=${() => onStart(step)}>${step.label}</button>
    <div class="release-step-state">${status}</div>
  </div>`;
}

/**
 * The release card of one project. It decides nothing: a step button is disabled only while a
 * step is busy or no watcher runs; the step's script is the guard.
 * @param {{name: string, release: ReleaseStatus}} props
 */
function ReleaseCard({ name, release: r }) {
  const [confirming, setConfirming] = useState(/** @type {ReleaseStep | null} */ (null));
  const [dialogOpen, setDialogOpen] = useState(false);
  const [runError, setRunError] = useState("");
  const [sending, setSending] = useState(false);

  const envs = r.environments || [];
  const steps = r.steps || [];
  const valid = steps.filter((s) => !s.error);
  const disabled = !!r.busy || !r.watcher || sending;
  const title = !r.watcher ? NO_WATCHER : r.busy ? "a step of this release is running" : "";

  const start = (/** @type {ReleaseStep} */ step) => { setRunError(""); setConfirming(step); setDialogOpen(true); };
  const confirm = async (/** @type {Event} */ e) => {
    e.preventDefault();
    const step = confirming;
    setDialogOpen(false);
    if (!step || !step.action) return;
    setSending(true);
    try {
      const res = await Cockpit.api(`/api/projects/${encodeURIComponent(name)}/actions/${encodeURIComponent(step.action)}/run`, { method: "POST" });
      if (res && !res.success) setRunError(res.error || "run failed");
    } catch (err) {
      const body = /** @type {any} */ (err).body;
      setRunError((body && body.error) || /** @type {Error} */ (err).message);
    }
    setSending(false);
    loadRelease(name);
  };

  /** @type {any[]} */
  const chain = [];
  envs.forEach((env, i) => {
    if (i > 0) {
      const a = envs[i - 1].name, b = env.name;
      const here = valid.filter((s) => (s.from === a && s.to === b) || (s.from === b && s.to === a));
      chain.push(html`<div class="release-link" key=${"l" + i}>
        ${here.length
          ? here.map((s) => html`<${StepControl} step=${s} forward=${s.from === a} disabled=${disabled} title=${title || s.confirm} onStart=${start}/>`)
          : html`<span class="release-arrow plain" aria-hidden="true"></span>`}
      </div>`);
    }
    chain.push(html`<${EnvBox} key=${"e" + i} env=${env}/>`);
  });

  return html`
    <div class="card release-card" id=${"release-" + name}>
      <h2><a href=${"project.html?p=" + encodeURIComponent(name)}>${name}</a></h2>
      ${r.error ? html`<div class="action-error">release: ${r.error}</div>` : null}
      ${envs.length ? html`<div class="release-chain" data-nav-row>${chain}</div>` : null}
      ${!r.error && !envs.length ? html`<div class="muted">No environments in release:</div>` : null}
      ${steps.some((s) => s.error) ? html`<ul class="release-invalid">
        ${steps.filter((s) => s.error).map((s, i) => html`<li key=${i}><strong>${s.label || s.action || "step"}</strong> <span class="action-error">${s.error}</span></li>`)}
      </ul>` : null}
      ${runError ? html`<div class="dialog-error">${runError}</div>` : null}
      <${Dialog} id=${"release-confirm-" + name} open=${dialogOpen} onClose=${() => setDialogOpen(false)}>
        <form onSubmit=${confirm}>
          <div class="dialog-header">
            <h2>${confirming ? confirming.label : ""}</h2>
            <button type="button" class="icon-btn" aria-label="Close" onClick=${() => setDialogOpen(false)}>×</button>
          </div>
          <p>${confirming ? confirming.confirm : ""}</p>
          <div class="dialog-footer" data-nav-row>
            <button type="button" class="secondary" onClick=${() => setDialogOpen(false)}>Cancel</button>
            <button type="submit">${confirming ? confirming.label : ""}</button>
          </div>
        </form>
      <//>
    </div>`;
}

// ---- Spec kit card (index.md#kit) ----

/** Why Update all would skip a project, from the last GET; null when it would request it. The
 * server checks again (its watcher check is the Run button's, not the lock file). */
function kitSkipReason(/** @type {KitProject} */ p) {
  if (!p.action) return "no kit-update action";
  if (!p.watcher) return "no watcher runs";
  if (p.pending) return "already queued";
  return null;
}

/** The row's run state: queued, the reason it cannot run, or the last run. */
function KitRunCell({ /** @type {KitProject} */ p }) {
  if (p.pending) return html`<em>queued</em>`;
  if (!p.action) return html`<span class="muted">no kit-update action</span>`;
  if (!p.watcher) return html`<span class="muted">no watcher</span>`;
  if (!p.last) return null;
  // Plain, as on the project page's Actions card.
  return html`<span>${shortTime(p.last.run_at)}: ${p.last.result || "?"}</span>`;
}

/** @param {{kit: KitStatus, answer: {result: KitUpdateResult | null, error: string, at: number} | null}} props */
function KitCard({ kit, answer }) {
  const [dialogOpen, setDialogOpen] = useState(false);
  const [sending, setSending] = useState(false);

  const plan = kit.projects.map((p) => ({ name: p.name, reason: kitSkipReason(p) }));
  const toRequest = plan.filter((x) => !x.reason);
  const toSkip = plan.filter((x) => x.reason);

  const confirm = async (/** @type {Event} */ e) => {
    e.preventDefault();
    setDialogOpen(false);
    setSending(true);
    try {
      const result = /** @type {KitUpdateResult} */ (await Cockpit.api("/api/kit/update", { method: "POST" }));
      state.kitAnswer = { result, error: "", at: Date.now() };
    } catch (err) {
      const body = /** @type {any} */ (err).body;
      state.kitAnswer = { result: null, error: (body && body.error) || /** @type {Error} */ (err).message, at: Date.now() };
    }
    setSending(false);
    loadKit();
  };

  const list = (/** @type {{name: string, reason: string | null}[]} */ items) =>
    html`<ul>${items.map((x) => html`<li key=${x.name}>${x.name}${x.reason ? html` <span class="muted">${x.reason}</span>` : null}</li>`)}</ul>`;

  return html`
    <div class="card kit-card" id="kit-card">
      <h2>
        <span>Spec kit${kit.latest ? html` <span class="muted kit-latest">latest ${kit.latest}</span>` : null}</span>
        <span class="row-inline" data-nav-row>
          <button id="kit-update-all" class="secondary" disabled=${!toRequest.length || sending}
            title=${toRequest.length ? "" : "no project can be requested"} onClick=${() => setDialogOpen(true)}>Update all</button>
        </span>
      </h2>
      <ul class="kit-list">
        ${kit.projects.map((p) => html`
          <li key=${p.name}>
            <a class="kit-name" href=${"project.html?p=" + encodeURIComponent(p.name)} title=${p.name}>${p.name}</a>
            <span class=${"kit-version" + (p.behind ? " behind" : p.version ? "" : " muted")}
              title=${p.behind ? `behind ${kit.latest}` : ""}>${p.version || "-"}</span>
            <span class="kit-run"><${KitRunCell} p=${p}/></span>
          </li>`)}
      </ul>
      ${answer ? html`<div class="kit-answer">
        ${answer.error ? html`<div class="dialog-error">${answer.error}</div>` : null}
        ${answer.result ? html`
          <div>Requested: ${answer.result.requested.length ? answer.result.requested.join(", ") : html`<span class="muted">none</span>`}</div>
          ${answer.result.skipped.length ? html`<div>Skipped: ${answer.result.skipped.map((s, i) => html`${i ? ", " : ""}${s.name} <span class="muted">(${s.reason})</span>`)}</div>` : null}` : null}
      </div>` : null}
      <${Dialog} id="kit-confirm" open=${dialogOpen} onClose=${() => setDialogOpen(false)}>
        <form onSubmit=${confirm}>
          <div class="dialog-header">
            <h2>Update all</h2>
            <button type="button" class="icon-btn" aria-label="Close" onClick=${() => setDialogOpen(false)}>×</button>
          </div>
          <p>Request <code>kit-update</code> in:</p>
          ${toRequest.length ? list(toRequest) : html`<p class="muted">no project</p>`}
          ${toSkip.length ? html`<p>Skipped:</p>${list(toSkip)}` : null}
          <div class="dialog-footer" data-nav-row>
            <button type="button" class="secondary" onClick=${() => setDialogOpen(false)}>Cancel</button>
            <button type="submit" disabled=${!toRequest.length}>Update all</button>
          </div>
        </form>
      <//>
    </div>`;
}

// ---- page ----

function Page({ state: s }) {
  const [dialogOpen, setDialogOpen] = useState(false);
  const [dialogKey, setDialogKey] = useState(0);
  const openDialog = () => { setDialogKey(dialogKey + 1); setDialogOpen(true); };
  return html`
    <main class="narrow">
      <${AttentionCard} projects=${s.projects} error=${s.loadError}/>
      <${ProjectsCard} projects=${s.projects} branchFor=${s.branchFor} onAdd=${openDialog}/>
      ${s.kit && s.kit.projects.length ? html`<${KitCard} kit=${s.kit} answer=${s.kitAnswer}/>` : null}
      ${(s.projects || []).filter((p) => s.release[p.name] && s.release[p.name].configured)
        .map((p) => html`<${ReleaseCard} key=${p.name} name=${p.name} release=${s.release[p.name]}/>`)}
    </main>
    <${AddProjectDialog} key=${dialogKey} open=${dialogOpen} onClose=${() => setDialogOpen(false)}/>`;
}

// ---- boot ----

rerender();

// index.html refetches the whole project list on any project-affecting event (cheap, no payloads
// over SSE either way). project: null → no per-project filtering; the live marker is LiveBadge.
const loadSafely = () => load().catch(() => {});
Cockpit.live({
  project: null,
  onState: (/** @type {LiveState} */ live) => { state.live = live; rerender(); },
  handlers: [
    { kind: "lane", refetch: loadSafely },
    { kind: "projects", refetch: loadSafely },
    { kind: "watch", refetch: loadSafely },
    // A release card follows its own project's actions and services; `actions` never refetches
    // the list (index.md "Live updates").
    // The spec kit card refetches on `actions` from any project (`projects` already reloads the
    // list, which reloads the card).
    { kind: "actions", refetch: (/** @type {any} */ evt) => { onReleaseEvent(evt); loadKit(); } },
  ],
});
// Health changes write no file: the configured cards also refetch every 15 s while visible.
setInterval(() => { if (document.visibilityState === "visible") loadConfiguredReleases(); }, 15000);
load().catch((err) => { state.loadError = err.message; rerender(); });
