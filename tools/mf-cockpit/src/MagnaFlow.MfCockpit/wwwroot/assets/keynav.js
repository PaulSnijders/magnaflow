// @ts-check
// Arrow-key navigation for every cockpit page (docs/specs/cockpit/index.md#keyboard). Imported by
// each page module for its side effect: one keydown listener on document. A page is a column of
// rows; a row is the nearest [data-nav-row], <tr> or <li> around a control, else the control itself.
// Up/Down go to the first control of the previous/next row, Left/Right move within the row, no wrap.

const CONTROL = 'a[href], button, select, input, textarea, summary, [tabindex]:not([tabindex="-1"])';
const NON_TEXT_INPUT = new Set(["button", "submit", "reset", "checkbox", "radio", "file", "range", "color", "image"]);

/** The control Escape dropped focus from; the next Up/Down continues there while it is in view. */
let remembered = /** @type {HTMLElement | null} */ (null);

/** @returns {Document | HTMLDialogElement} */
function scope() {
  return /** @type {HTMLDialogElement | null} */ (document.querySelector("dialog[open]")) || document;
}

/** @param {Element} el */
function isTextField(el) {
  if (el instanceof HTMLTextAreaElement) return true;
  if (el instanceof HTMLInputElement) return !NON_TEXT_INPUT.has(el.type);
  return el instanceof HTMLElement && el.isContentEditable;
}

/** @param {Document | HTMLDialogElement} root @returns {HTMLElement[]} */
function controls(root) {
  return /** @type {HTMLElement[]} */ ([...root.querySelectorAll(CONTROL)]).filter((el) =>
    !(/** @type {any} */ (el).disabled) &&
    !(el instanceof HTMLInputElement && el.type === "hidden") &&
    el.getClientRects().length > 0 &&
    !el.closest("[data-nav-skip]"));
}

/** @param {HTMLElement} el @param {Document | HTMLDialogElement} root @returns {Element} */
function rowOf(el, root) {
  const row = el.closest("[data-nav-row], tr, li");
  return row && (root === document || root.contains(row)) ? row : el;
}

/**
 * The scope's rows in reading order, each a list of its controls. A [data-nav-late] row moves after
 * the other rows of its .card ("+ Add project" stays below the project rows).
 * @param {Document | HTMLDialogElement} root
 * @returns {{el: Element, items: HTMLElement[]}[]}
 */
function rows(root) {
  /** @type {Map<Element, HTMLElement[]>} */
  const byRow = new Map();
  for (const c of controls(root)) {
    const r = rowOf(c, root);
    const list = byRow.get(r);
    if (list) list.push(c); else byRow.set(r, [c]);
  }
  const ordered = [...byRow].map(([el, items]) => ({ el, items }));
  for (const late of ordered.filter((r) => r.el.hasAttribute("data-nav-late"))) {
    const card = late.el.closest(".card");
    if (!card) continue;
    let last = -1;
    ordered.forEach((r, i) => { if (r !== late && card.contains(r.el)) last = i; });
    const from = ordered.indexOf(late);
    if (last > from) { ordered.splice(from, 1); ordered.splice(last, 0, late); }
  }
  return ordered;
}

/** Top edge of the free viewport: below the sticky summary bar. */
function topEdge() {
  const bar = document.querySelector(".summary-bar");
  return bar ? Math.max(0, bar.getBoundingClientRect().bottom) : 0;
}

/** Slack for sub-pixel layout: scrollIntoView can leave an edge a fraction of a pixel outside. */
const EDGE_SLACK = 2;

/** @param {Element} el */
function inView(el) {
  const r = el.getBoundingClientRect();
  return r.top >= topEdge() - EDGE_SLACK && r.bottom <= window.innerHeight + EDGE_SLACK && r.height > 0;
}

/** @param {Element} el */
function isChrome(el) {
  return !!el.closest("header, .summary-bar");
}

/** @param {HTMLElement} el */
function focusEl(el) {
  el.focus({ preventScroll: true });
  el.scrollIntoView({ block: "nearest" });
}

/** @param {KeyboardEvent} e */
function onKeyDown(e) {
  if (e.defaultPrevented) return;
  const key = e.key;
  const arrow = key === "ArrowUp" || key === "ArrowDown" || key === "ArrowLeft" || key === "ArrowRight";
  if (!arrow && key !== " " && key !== "Escape") return;
  if (e.altKey || e.ctrlKey || e.metaKey || (e.shiftKey && key !== "Escape")) return;

  const active = /** @type {HTMLElement | null} */ (document.activeElement instanceof HTMLElement ? document.activeElement : null);
  const focused = active && active !== document.body ? active : null;
  const dialog = document.querySelector("dialog[open]");

  if (key === "Escape") {
    if (dialog || !focused) return; // a dialog's Escape is its native cancel
    if (focused.matches(CONTROL) || isTextField(focused)) { remembered = focused; focused.blur(); }
    return;
  }

  if (focused && isTextField(focused)) return; // arrows and Space belong to the caret

  if (key === " ") {
    if (focused instanceof HTMLAnchorElement && focused.hasAttribute("href")) {
      e.preventDefault();
      focused.click();
    }
    return; // buttons, <summary> and selects keep their native Space
  }

  // A select never sees an arrow: its value (and `change`) only moves through the opened list.
  const onSelect = focused instanceof HTMLSelectElement;
  if (onSelect) e.preventDefault();

  const root = scope();
  const all = rows(root);
  if (!all.length) return;
  const vertical = key === "ArrowUp" || key === "ArrowDown";
  const step = key === "ArrowUp" || key === "ArrowLeft" ? -1 : 1;

  let from = focused;
  if (!from && remembered && remembered.isConnected && inView(remembered)) from = remembered;
  remembered = null;

  if (!from || !root.contains(from)) {
    if (!vertical || focused) return; // focus outside the scope (e.g. on the dialog itself) stays native
    const visible = all.filter((r) => !isChrome(r.el) && inView(r.items[0]));
    if (!visible.length) return; // nothing in view: let the page scroll
    e.preventDefault();
    focusEl((step > 0 ? visible[0] : visible[visible.length - 1]).items[0]);
    return;
  }

  const at = all.findIndex((r) => r.items.includes(/** @type {HTMLElement} */ (from)));
  if (at < 0) return; // e.g. a markdown link reached by Tab: arrows stay native
  let target = null;
  if (vertical) target = all[at + step]?.items[0];
  else target = all[at].items[all[at].items.indexOf(/** @type {HTMLElement} */ (from)) + step];
  if (!target) return; // no wrap; at an edge the page scrolls as usual
  e.preventDefault();
  focusEl(target);
}

const FLAG = "__mfKeynavInstalled";
if (!(/** @type {any} */ (window))[FLAG]) {
  /** @type {any} */ (window)[FLAG] = true;
  document.addEventListener("keydown", onKeyDown);
}
