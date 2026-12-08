// @ts-check
// chat.html (docs/specs/cockpit/chat.md). Page pattern (docs/specs/cockpit/index.md#page-rendering):
// the conversation, the chat list, the busy flag and the in-flight send live in `state`; the
// streamed reply is one message object updated in place and re-rendered per frame (and once a
// second for the working timer). The input box is UI state in the form. Read-only: the chat agent
// never writes; "Make this a command" asks the server to have the agent write a command and puts
// it in the lane as a draft (chat.md#make-this-a-command).
// The conversation itself is stored by the server (.magnaflow/chat/<id>.json); the address
// carries the chat id.
import { html, render, useRef, useEffect, Breadcrumb, LiveBadge, Markdown, ctrlEnter } from "../ui.js";
import * as Cockpit from "../app.js";
import "../keynav.js";

/** @typedef {import("../types.js").ChatFrame} ChatFrame */
/** @typedef {import("../types.js").ChatListItem} ChatListItem */
/** @typedef {import("../types.js").StoredChat} StoredChat */
/** @typedef {import("../types.js").ProjectSummary} ProjectSummary */
/** @typedef {import("../types.js").LiveState} LiveState */
/**
 * @typedef {object} Message
 * @property {"user" | "agent" | "notice" | "drafted"} role
 * @property {string} text  plain text: the user's message, a notice, the streaming preview, a fallback, or (drafted) the command id
 * @property {string | null} [markdown]  the final reply, rendered through md.js
 * @property {boolean} [timedOut]
 * @property {number | null} [durationMs]  the total time, shown under a finished reply
 * @property {number} [startedAt]  set while the reply is in flight (the working state)
 * @property {string} [tool]  the agent's current step, while working
 */

const MAX_PARAM = 2000;

const project = Cockpit.qs("p") || "";
const base = `/api/projects/${encodeURIComponent(project)}`;
document.title = "chat · " + project;

// ---- address (chat.md#address) ----
// msg/ctx are untrusted: cut (never refused), only ever rendered as text, and dropped from the
// address right away so a reload does not prefill again. A link with either always opens a new chat.
const params = new URLSearchParams(location.search);
const prefillMsg = (params.get("msg") || "").slice(0, MAX_PARAM);
const prefillCtx = (params.get("ctx") || "").slice(0, MAX_PARAM);
const fromLink = params.has("msg") || params.has("ctx");
let chatId = fromLink ? null : (params.get("chat") || null);
let prefillPending = prefillMsg; // consumed by the first render of the form
setAddress();

function chatHref(/** @type {string | null} */ id) {
  return "chat.html?p=" + encodeURIComponent(project) + (id ? "&chat=" + encodeURIComponent(id) : "");
}

function setAddress() {
  history.replaceState(null, "", chatHref(chatId) + location.hash);
}

const state = {
  /** @type {LiveState | null} */ live: null,
  /** @type {Message[]} */ messages: [],
  /** @type {ChatListItem[]} */ chats: [],
  busy: false,
  sending: false,
  notFound: false,
  menuOpen: false,
  ctx: prefillCtx,
  lastAgentText: "",
};

const mount = /** @type {HTMLElement} */ (document.getElementById("app"));

// The page scrolls as one (chat.md#layout), so autoscroll works on the window. It follows the
// reply only while the reader is at the bottom of the page: scrolling up mid-stream to reread
// something is not undone by the next frame. Sending always scrolls down.
function rerender(/** @type {boolean} */ forceScroll = false) {
  const root = document.documentElement;
  const atBottom = innerHeight + scrollY >= root.scrollHeight - 8;
  render(html`<${Page} state=${state}/>`, mount);
  if (forceScroll || atBottom) scrollTo(0, root.scrollHeight);
}

/** The input grows with its text up to about 40% of the window, then scrolls inside itself. */
function autoGrow(/** @type {HTMLTextAreaElement | null} */ el) {
  if (!el) return;
  el.style.height = "auto";
  const max = 0.4 * innerHeight;
  el.style.height = Math.min(el.scrollHeight, max) + "px";
  el.style.overflowY = el.scrollHeight > max ? "auto" : "hidden";
}

/** `0:42`, `12:05`. */
function clock(/** @type {number} */ ms) {
  const s = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
}

/** "just now", "5 min ago", "3 h ago", "2 d ago". */
function ago(/** @type {string} */ iso) {
  const s = Math.max(0, (Date.now() - new Date(iso).getTime()) / 1000);
  if (s < 60) return "just now";
  if (s < 3600) return `${Math.floor(s / 60)} min ago`;
  if (s < 86400) return `${Math.floor(s / 3600)} h ago`;
  return `${Math.floor(s / 86400)} d ago`;
}

// Every raw stream-json line (system/tool-call/assistant/result events) reaches the client as
// its own "line" frame; only the assistant's own text is worth a live preview while streaming.
function extractAssistantPreview(/** @type {any} */ obj) {
  if (obj && obj.type === "assistant" && Array.isArray(obj.message?.content)) {
    const text = obj.message.content.filter((/** @type {any} */ c) => c.type === "text").map((/** @type {any} */ c) => c.text).join("\n");
    return text || null;
  }
  return null;
}

const cut = (/** @type {unknown} */ s) => {
  const t = String(s ?? "").replace(/\s+/g, " ").trim();
  return t.length > 80 ? t.slice(0, 79) + "…" : t;
};

/** The agent's current step from a tool_use block (chat.md#working-state), or null. */
function extractToolStep(/** @type {any} */ obj) {
  if (!obj || obj.type !== "assistant" || !Array.isArray(obj.message?.content)) return null;
  const uses = obj.message.content.filter((/** @type {any} */ c) => c.type === "tool_use");
  if (!uses.length) return null;
  const { name, input = {} } = uses[uses.length - 1];
  switch (name) {
    case "Read": return "Reading " + cut(input.file_path);
    case "Grep": return "Searching " + cut(input.pattern);
    case "Glob": return "Finding " + cut(input.pattern);
    case "Bash": return "Running " + cut(input.command);
    case "WebFetch": return "Fetching " + cut(input.url);
    default: return cut(name) || null;
  }
}

async function checkBusy() {
  try {
    /** @type {ProjectSummary} */
    const summary = await Cockpit.api(base);
    state.busy = summary.counts.running > 0;
    rerender();
  } catch { /* non-fatal */ }
}

async function loadChats() {
  try {
    state.chats = await Cockpit.api(`${base}/chats`);
    rerender();
  } catch { /* non-fatal: the menu just stays as it was */ }
}

/** A user line that asked for a command: today's button, or 0042's "Build this" in older chats. */
const COMMAND_LINES = ["Make this a command", "Build this"];

/** Opens a stored chat (chat.md#history). "Drafted as" lines go after each Make this a command
 * reply that produced a command, in the order of `commands`; any left over go last. */
async function loadChat(/** @type {string} */ id) {
  try {
    /** @type {StoredChat} */
    const chat = await Cockpit.api(`${base}/chats/${encodeURIComponent(id)}`);
    const queue = [...(chat.commands || [])];
    /** @type {Message[]} */
    const messages = [];
    let prevUser = "";
    for (const m of chat.messages || []) {
      if (m.role === "agent") {
        messages.push({ role: "agent", text: "", markdown: m.markdown ?? null, timedOut: !!m.timedOut, durationMs: m.durationMs ?? null });
        if (COMMAND_LINES.includes(prevUser) && m.markdown && queue.length) messages.push({ role: "drafted", text: /** @type {string} */ (queue.shift()) });
      } else {
        messages.push({ role: m.role === "notice" ? "notice" : "user", text: m.text || "" });
        if (m.role === "user") prevUser = m.text || "";
      }
    }
    for (const q of queue) messages.push({ role: "drafted", text: q });
    state.messages = messages;
    const lastAgent = [...messages].reverse().find((m) => m.role === "agent");
    state.lastAgentText = lastAgent?.markdown || "";
  } catch {
    state.notFound = true;
  }
  rerender(true);
}

/**
 * POSTs one request and drives `agent` from its SSE frames: the working state while it runs,
 * the rendered reply once "done" arrives. Returns the "done" frame (null when the stream broke).
 * @param {string} url @param {object} body @param {Message} agent
 * @returns {Promise<ChatFrame | null>}
 */
async function stream(url, body, agent) {
  const ticker = setInterval(() => rerender(), 1000);
  /** @type {ChatFrame | null} */
  let doneFrame = null;
  try {
    const res = await fetch(url, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    if (!res.ok || !res.body) {
      throw new Error(res.status === 409 ? "this chat has no agent session to write a command from yet" : `${res.status} ${res.statusText}`);
    }

    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";
    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });

      let sep;
      while ((sep = buffer.indexOf("\n\n")) >= 0) {
        const frame = buffer.slice(0, sep);
        buffer = buffer.slice(sep + 2);
        const dataLine = frame.split("\n").find((l) => l.startsWith("data: "));
        if (!dataLine) continue;
        /** @type {ChatFrame} */
        const payload = JSON.parse(dataLine.slice("data: ".length));

        if (payload.type === "start") {
          if (payload.chatId && payload.chatId !== chatId) {
            chatId = payload.chatId;
            setAddress();
          }
        } else if (payload.type === "notice") {
          // Goes before the reply it concerns: the fresh run's reply is the bubble already shown.
          state.messages.splice(state.messages.indexOf(agent), 0, { role: "notice", text: payload.text || "" });
          rerender();
        } else if (payload.type === "line") {
          let obj = null;
          try { obj = JSON.parse(payload.text || ""); } catch { /* not a JSON line; nothing to preview */ }
          const preview = extractAssistantPreview(obj);
          const step = extractToolStep(obj);
          if (preview) agent.text = preview; // still streaming — plain text, replaced by rendered markdown once "done" arrives
          if (step) agent.tool = step;
          if (preview || step) rerender();
        } else if (payload.type === "done") {
          doneFrame = payload;
          if (payload.finalText) {
            agent.markdown = payload.finalText;
          } else if (!agent.text) {
            agent.text = payload.timedOut ? "(timed out — no response)" : "(no response)";
          }
          agent.timedOut = !!payload.timedOut;
          agent.durationMs = payload.durationMs ?? (agent.startedAt ? Date.now() - agent.startedAt : null);
        }
      }
    }
    if (!doneFrame) throw new Error("the reply stream ended early");
  } catch (err) {
    agent.markdown = null;
    agent.timedOut = false;
    agent.text = "error: " + /** @type {Error} */ (err).message;
  } finally {
    clearInterval(ticker);
    delete agent.startedAt;
    delete agent.tool;
  }
  return doneFrame;
}

/** @param {string} typed  what the user typed */
async function send(typed) {
  // The page context goes in front of the first message of this page load only (chat.md#address).
  const message = state.ctx ? `Context: ${state.ctx}\n\n${typed}` : typed;
  const title = state.ctx ? typed : undefined;
  state.ctx = "";
  state.messages.push({ role: "user", text: message });
  /** @type {Message} */
  const agent = { role: "agent", text: "", startedAt: Date.now() };
  state.messages.push(agent);
  state.sending = true;
  rerender(true);

  const done = await stream(`${base}/chat`, { message, chatId, title }, agent);
  state.lastAgentText = done?.finalText || "";
  state.sending = false;
  rerender();
  checkBusy();
  loadChats();
}

async function makeCommand() {
  if (!chatId) return;
  state.messages.push({ role: "user", text: "Make this a command" });
  /** @type {Message} */
  const agent = { role: "agent", text: "", startedAt: Date.now() };
  state.messages.push(agent);
  state.sending = true;
  rerender(true);

  const done = await stream(`${base}/chat/command`, { chatId }, agent);
  if (done?.commandId) {
    state.messages.push({ role: "drafted", text: done.commandId });
  } else {
    const reason = done ? (done.commandError || "no command was written") : agent.text.replace(/^error: /, "");
    state.messages.push({ role: "notice", text: "Could not make a command: " + reason });
  }
  if (done?.finalText) state.lastAgentText = done.finalText;
  state.sending = false;
  rerender(true);
  checkBusy();
  loadChats();
}

function commandHref(/** @type {string} */ id) {
  return `command.html?p=${encodeURIComponent(project)}&id=${encodeURIComponent(id)}`;
}

/** Under a reply: the working state while in flight, the total time once done.
 * @param {{m: Message}} props */
function ReplyFooter({ m }) {
  if (m.startedAt) {
    return html`<div class="chat-working">
      <span class="chat-spinner" aria-hidden="true"></span><span class="chat-elapsed">${clock(Date.now() - m.startedAt)}</span>
      ${m.tool ? html`<div class="chat-tool muted">${m.tool}</div>` : null}
    </div>`;
  }
  if (m.timedOut) return html`<div class="chat-time muted">timed out after ${clock(m.durationMs ?? 0)}</div>`;
  if (m.durationMs != null) return html`<div class="chat-time muted">${clock(m.durationMs)}</div>`;
  return null;
}

/** @param {{message: Message}} props */
function ChatMessage({ message: m }) {
  if (m.role === "user") return html`<div class="chat-msg user">${m.text}</div>`;
  if (m.role === "notice") return html`<div class="chat-notice muted">${m.text}</div>`;
  if (m.role === "drafted") {
    return html`<div class="chat-notice" data-nav-row>Drafted as <a href=${commandHref(m.text)}>${m.text}</a></div>`;
  }
  // The rendered reply is itself the bubble, so `.chat-msg.agent > *:first-child` still reaches
  // the markdown's own first block. The time then sits just under the bubble.
  const footer = html`<${ReplyFooter} m=${m}/>`;
  if (m.markdown) return [html`<${Markdown} class="chat-msg agent" source=${m.markdown}/>`, footer];
  if (!m.text && m.startedAt) return html`<div class="chat-msg agent">${footer}</div>`;
  return [html`<div class="chat-msg agent">${m.text}</div>`, footer];
}

/** The composer (chat.md#layout): sticks to the bottom of the window as the page's last item.
 * @param {{sending: boolean, canCommand: boolean, ctx: string}} props */
function ChatForm({ sending, canCommand, ctx }) {
  // Uncontrolled: the DOM keeps what is typed across every re-render, and submit reads it there.
  const inputRef = useRef(/** @type {HTMLTextAreaElement | null} */ (null));
  useEffect(() => {
    // The msg prefill (chat.md#address): put in the box once, never sent by itself.
    if (prefillPending && inputRef.current) {
      inputRef.current.value = prefillPending;
      prefillPending = "";
      inputRef.current.focus();
    }
    autoGrow(inputRef.current);
  }, []);
  const onSubmit = (/** @type {Event} */ e) => {
    e.preventDefault();
    const el = inputRef.current;
    const message = el ? el.value.trim() : "";
    if (!el || !message || sending) return;
    el.value = "";
    autoGrow(el);
    send(message);
  };
  // Ctrl+Enter sends (ontwerp-v0.5.md item 9), through the form so `required` holds.
  const onKeyDown = ctrlEnter(() => {
    const form = document.getElementById("chat-form");
    if (form) /** @type {HTMLFormElement} */ (form).requestSubmit();
  });
  return html`
    <form id="chat-form" class="chat-composer" data-nav-row onSubmit=${onSubmit}>
      ${ctx ? html`<div id="chat-context" class="chat-context muted">Context: ${ctx}</div>` : null}
      <textarea id="chat-input" rows="2" placeholder="Ask about this project…" required
        ref=${inputRef} onKeyDown=${onKeyDown} onInput=${() => autoGrow(inputRef.current)}></textarea>
      <div class="chat-composer-actions">
        <button type="button" id="command-btn" class="secondary"
          title="Have the agent write this conversation up as a draft command"
          disabled=${!canCommand} onClick=${makeCommand}>Make this a command</button>
        <button type="submit" id="send-btn" title="Ctrl+Enter to send" disabled=${sending}>Send</button>
      </div>
    </form>`;
}

/** @param {{s: typeof state}} props */
function ChatMenu({ s }) {
  return html`
    <aside id="chat-menu" class=${"chat-menu" + (s.menuOpen ? " open" : "")}>
      <div data-nav-row><button type="button" id="new-chat-btn" onClick=${() => { location.href = chatHref(null); }}>New chat</button></div>
      <ul class="chat-list">
        ${s.chats.map((/** @type {ChatListItem} */ c) => html`
          <li class=${c.id === chatId ? "current" : ""}>
            <a href=${chatHref(c.id)} aria-current=${c.id === chatId ? "page" : null}>
              <span class="chat-list-title">${c.title || "(untitled)"}</span>
              <span class="chat-list-time muted">${ago(c.updated)}</span>
            </a>
          </li>`)}
      </ul>
    </aside>`;
}

function Page({ state: s }) {
  const canCommand = !s.sending && !!s.lastAgentText && !!chatId;
  return html`
    <main>
      ${s.busy ? html`<div id="busy-banner" class="busy-banner">
        A command is currently running in this project — the chat shares the machine with it.
      </div>` : null}
      <div class="chat-layout">
        <div class="chat-menu-toggle" data-nav-row>
          <button type="button" id="chats-btn" class="secondary" aria-expanded=${s.menuOpen ? "true" : "false"}
            onClick=${() => { s.menuOpen = !s.menuOpen; rerender(); }}>Chats</button>
        </div>
        <${ChatMenu} s=${s}/>
        <div class="card chat-main">
          <h2>Chat (read-only)</h2>
          ${s.notFound
            ? html`<p id="chat-not-found">Chat not found.</p>
                <div data-nav-row><button type="button" onClick=${() => { location.href = chatHref(null); }}>New chat</button></div>`
            : html`
              <div class="chat-log" id="chat-log">${s.messages.map((/** @type {Message} */ m) => html`<${ChatMessage} message=${m}/>`)}</div>
              <${ChatForm} sending=${s.sending} canCommand=${canCommand} ctx=${s.ctx}/>`}
        </div>
      </div>
    </main>`;
}

// ---- boot ----

const crumb = document.getElementById("breadcrumb");
if (crumb) {
  render(html`<${Breadcrumb} segments=${[
    { label: "mf-cockpit", href: "index.html" },
    { label: project, href: "project.html?p=" + encodeURIComponent(project) },
    { label: "chat" },
  ]}/>`, crumb);
}
Cockpit.wireNav(project);

const liveSlot = document.getElementById("live");
function renderLive() {
  if (liveSlot) render(html`<${LiveBadge} live=${state.live}/>`, liveSlot);
}
renderLive();
rerender();
if (chatId) loadChat(chatId);
loadChats();

// Live marker + refresh the "a command is running" busy banner on lane changes (ontwerp-v0.5.md
// item 1); the 15s interval below stays as a belt-and-braces fallback, and every reply re-checks.
Cockpit.live({
  project,
  onState: (/** @type {LiveState} */ live) => { state.live = live; renderLive(); },
  handlers: [{ kind: "lane", refetch: () => checkBusy() }],
});

checkBusy();
setInterval(checkBusy, 15000);
