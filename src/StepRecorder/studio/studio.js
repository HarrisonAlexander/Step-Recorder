'use strict';
// Step Recorder Studio. Talks to StudioForm (Studio.cs) over chrome.webview messages:
// call(cmd, args) -> Promise of the result; the host pushes {event: ...} messages.

// ------------------------------------------------------------------ bridge
const host = window.chrome && window.chrome.webview;
const pending = new Map();
let seq = 0;
function call(cmd, args = {}) {
  if (!host) return Promise.reject(new Error('Open this page from Step Recorder (steprec app).'));
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    host.postMessage({ id, cmd, args });
  });
}
const cli = (...args) => call('cli', { args });
if (host) host.addEventListener('message', e => {
  const m = e.data;
  if (m && m.event) return onEvent(m);
  const p = pending.get(m.id);
  if (!p) return;
  pending.delete(m.id);
  m.ok ? p.resolve(m.result) : p.reject(new Error(m.error || 'failed'));
});

// ------------------------------------------------------------------ helpers
const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const SVGNS = 'http://www.w3.org/2000/svg';
function h(tag, props, ...kids) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (k.startsWith('aria-') && typeof v === 'boolean') { el.setAttribute(k, String(v)); continue; }
    if (v == null || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k === 'text') el.textContent = v;
    else if (k === 'html') el.innerHTML = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'style') el.style.cssText = v;
    else if (k in el && typeof v !== 'string') el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const c of kids.flat()) if (c != null && c !== false) el.append(c instanceof Node ? c : document.createTextNode(c));
  return el;
}
function s(tag, attrs) { const el = document.createElementNS(SVGNS, tag); for (const [k, v] of Object.entries(attrs || {})) el.setAttribute(k, v); return el; }
const icon = (id, cls = 'icon') => { const sv = s('svg', { class: cls, 'aria-hidden': 'true' }); sv.append(s('use', { href: '#i-' + id })); return sv; };
const esc = t => String(t ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const sleep = ms => new Promise(r => setTimeout(r, ms));
const clone = o => JSON.parse(JSON.stringify(o));
function autosize(t) { t.style.height = 'auto'; t.style.height = Math.max(t.scrollHeight + 2, 34) + 'px'; }
function fmtDate(d) { const x = new Date(d); return isNaN(x) ? '' : x.toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' }) + ', ' + x.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' }); }
function fmtLen(sec) { sec = Math.round(sec || 0); return `${Math.floor(sec / 60)}:${String(sec % 60).padStart(2, '0')}`; }
const slug = t => (t || '').toLowerCase().replace(/^how to\s+/, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 48).replace(/-$/, '') || 'recorded-task';

// Mirrors Instructions.ToHtml (Guide.cs): **bold**, `code`, [[Ctrl+S]].
function markup(text, params) {
  let out = esc(text);
  out = out.replace(/\[\[(.+?)\]\]/g, (_, k) => k.split('+').map(x => `<kbd>${x}</kbd>`).join('+'));
  out = out.replace(/\*\*(.+?)\*\*/g, '<b>$1</b>');
  const byValue = new Map((params || []).filter(p => p.value).map(p => [esc(p.value), p]));
  out = out.replace(/`(.+?)`/g, (_, c) => byValue.has(c)
    ? `<code class="param" title="${esc(byValue.get(c).description || '')}">${c}</code><span class="ptag">${esc(byValue.get(c).name)}</span>`
    : `<code>${c}</code>`);
  return out;
}

const ACTIONS = {
  'Mouse Left Click': 'Click', 'Mouse Left Double Click': 'Double-click', 'Mouse Right Click': 'Right-click',
  'Mouse Right Double Click': 'Right double-click', 'Mouse Middle Click': 'Middle-click', 'Mouse Drag Start': 'Drag',
  'Mouse Drag End': 'Drop', 'Mouse Wheel up': 'Scroll', 'Mouse Wheel down': 'Scroll', 'Keyboard Input': 'Type', 'User Comment': 'Note',
};
const isNote = st => st.action === 'User Comment';
const textOf = st => st.instruction ?? st.aiInstruction ?? st.generatedInstruction ?? st.description ?? '';

// ------------------------------------------------------------------ state
const S = {
  library: [], folder: '', known: null, cur: null, dirty: false, tab: 'steps', view: 'empty',
  color: '#ff7a00', sel: null, recording: false, settings: null, filter: '',
};
const COLORS = ['#ff7a00', '#e5484d', '#1f6feb', '#16a34a', '#f5c518'];

// ------------------------------------------------------------------ toasts and tasks
function toast(kind, title, detail, actions = [], ms = kind === 'err' ? 0 : 4500) {
  const lead = kind === 'run' ? h('div', { class: 'spinner' }) : kind === 'ok' ? h('div', { class: 'dot-ok' }, icon('check')) : h('div', { class: 'dot-err' });
  const acts = actions.length ? h('div', { class: 'tacts' }, actions.map(a => h('button', { class: 'btn btn-sm', onclick: () => { a.run(); el.remove(); } }, a.label))) : null;
  const el = h('div', { class: 'toast ' + kind, role: kind === 'err' ? 'alert' : 'status' }, lead,
    h('div', { class: 'tbody' }, h('b', { text: title }), detail ? h('span', { text: detail }) : null, acts),
    h('button', { class: 'icon-btn', 'aria-label': 'Dismiss', onclick: () => el.remove() }, icon('x')));
  $('#toasts').append(el);
  if (ms) setTimeout(() => el.remove(), ms);
  return el;
}

function openable(result) {
  if (typeof result === 'string') return /^[a-z]:\\/i.test(result) ? result : null;
  if (!result || typeof result !== 'object') return null;
  for (const k of ['html', 'guide', 'training', 'scorm', 'video', 'mp4', 'markdown', 'md', 'assessment', 'report', 'storyboard', 'merged', 'skill', 'installed', 'output', 'path', 'file'])
    if (typeof result[k] === 'string' && /^[a-z]:\\/i.test(result[k])) return result[k];
  for (const v of Object.values(result))
    if (typeof v === 'string' && /^[a-z]:\\.*\.(html|mp4|md|zip)$/i.test(v)) return v;
  return null;
}

async function runTask(label, work, { done = 'Done', describe } = {}) {
  const t = toast('run', label + '…', 'This keeps running in the background.', [], 0);
  try {
    const r = await work();
    t.remove();
    const path = openable(r);
    toast('ok', done, describe ? describe(r) : path || '', path ? [{ label: 'Open', run: () => call('openPath', { path }) }] : [], 8000);
    return r;
  } catch (e) {
    t.remove();
    toast('err', label + ' failed', e.message);
    throw e;
  }
}

// ------------------------------------------------------------------ modal
function modal({ title, sub, body, actions, wide }) {
  return new Promise(resolve => {
    const close = v => { root.remove(); document.removeEventListener('keydown', onKey, true); resolve(v); };
    const onKey = e => { if (e.key === 'Escape') { e.stopPropagation(); close(null); } };
    const foot = h('div', { class: 'modal-foot' });
    const root = h('div', { class: 'backdrop', onmousedown: e => { if (e.target === root) close(null); } },
      h('div', { class: 'modal' + (wide ? ' wide' : ''), role: 'dialog', 'aria-modal': 'true', 'aria-label': title },
        h('div', { class: 'modal-head' }, h('h2', { text: title }), sub ? h('p', { text: sub }) : null),
        h('div', { class: 'modal-body' }, body), foot));
    for (const a of actions) {
      const b = h('button', { class: 'btn ' + (a.cls || ''), onclick: async () => {
        if (a.value === undefined) return close(null);
        const v = typeof a.value === 'function' ? await a.value() : a.value;
        if (v !== false) close(v);
      } }, a.label);
      foot.append(b);
    }
    document.addEventListener('keydown', onKey, true);
    $('#modal-root').append(root);
    const first = root.querySelector('input:not([type=checkbox]):not([type=radio]),textarea');
    (first || foot.lastChild).focus();
    root.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.tagName === 'INPUT' && e.target.type !== 'checkbox') foot.lastChild.click(); });
  });
}
const confirmBox = (title, sub, label, cls = 'btn-primary', extra) =>
  modal({ title, sub, body: extra || h('div'), actions: [{ label: 'Cancel' }, { label, cls, value: true }] });

// ------------------------------------------------------------------ library
async function loadLibrary() {
  try {
    const r = await call('library');
    const before = S.known;
    S.library = r.recordings || [];
    S.folder = r.folder || '';
    S.known = new Set(S.library.map(e => e.path.toLowerCase()));
    renderLibrary();
    // A recording that just finished: open it for review.
    if (before) {
      const fresh = S.library.find(e => !before.has(e.path.toLowerCase()));
      if (fresh && !S.dirty) openRecording(fresh.path);
    }
  } catch (e) { toast('err', 'Could not read the library', e.message); }
}

function renderLibrary() {
  const nav = $('#library');
  nav.replaceChildren();
  const q = S.filter.trim().toLowerCase();
  const items = S.library.filter(e => !q || [e.title, e.app, e.summary, ...(e.tags || [])].join(' ').toLowerCase().includes(q));
  $('#list-count').textContent = `Recordings · ${S.library.length}`;
  if (!S.library.length) nav.append(h('div', { class: 'lib-empty' }, 'No recordings yet. Press ', h('b', { text: 'New recording' }), ' to make the first one.'));
  else if (!items.length) nav.append(h('div', { class: 'lib-empty', text: 'Nothing matches. Press Enter to search inside the steps.' }));
  for (const e of items) {
    const badges = h('span', { class: 'mini-badges' },
      e.narration && h('span', { class: 'mini-badge', title: 'Narrated' }, icon('mic')),
      e.enhanced && h('span', { class: 'mini-badge ai', title: 'Enhanced with AI' }, icon('sparkle')),
      e.hasSkill && h('span', { class: 'mini-badge', title: 'Has a skill' }, icon('puzzle')),
      e.verified && h('span', { class: 'mini-badge ok', title: 'Replay verified' }, icon('shield')));
    nav.append(h('button', {
      class: 'lib-item' + (S.cur && S.cur.path.toLowerCase() === e.path.toLowerCase() ? ' active' : ''), title: e.path,
      onclick: () => openRecording(e.path),
    }, h('div', { class: 't', text: e.title }),
      h('div', { class: 'm' }, e.app ? h('span', { text: e.app }) : null, e.app ? h('span', { class: 'sep', text: '·' }) : null,
        h('span', { text: `${e.steps} step${e.steps === 1 ? '' : 's'}` }), h('span', { class: 'sep', text: '·' }), h('span', { text: fmtLen(e.seconds) }), badges),
      h('div', { class: 'm' }, h('span', { text: fmtDate(e.started) }))));
  }
}

// Enter: search inside every recording's steps (steprec search).
async function deepSearch(q) {
  const box = $('#search-hits');
  if (!q.trim()) { box.hidden = true; return; }
  box.hidden = false;
  box.replaceChildren(h('div', { class: 'hits-head' }, h('span', { text: 'Searching…' })));
  try {
    const r = await cli('search', q);
    const hits = r.hits || r.results || r.matches || [];
    box.replaceChildren(h('div', { class: 'hits-head' }, h('span', { text: `${hits.length} match${hits.length === 1 ? '' : 'es'} in steps` }),
      h('button', { class: 'icon-btn', 'aria-label': 'Close results', onclick: () => { box.hidden = true; } }, icon('x'))));
    const rx = new RegExp('(' + q.trim().split(/\s+/).map(w => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|') + ')', 'ig');
    for (const hit of hits.slice(0, 60)) {
      const snippet = hit.snippet || hit.text || hit.instruction || hit.match || '';
      box.append(h('button', { class: 'hit', onclick: () => openRecording(hit.path || hit.recording, hit.step) },
        h('b', { text: (hit.title || hit.path || '') + (hit.step ? ` · step ${hit.step}` : '') }),
        h('span', { html: esc(snippet).replace(rx, '<mark>$1</mark>') })));
    }
  } catch (e) { box.replaceChildren(h('div', { class: 'hits-head' }, h('span', { text: e.message }))); }
}

// ------------------------------------------------------------------ open / save
async function guardDirty() {
  if (!S.dirty) return true;
  const v = await modal({
    title: 'Save your changes?', sub: `"${S.cur.rec.title || 'This recording'}" has changes that are not saved.`, body: h('div'),
    actions: [{ label: 'Cancel' }, { label: "Don't save", value: 'discard' }, { label: 'Save', cls: 'btn-primary', value: 'save' }],
  });
  if (!v) return false;
  if (v === 'save') return save();
  setDirty(false);
  return true;
}

async function openRecording(path, focusStep) {
  if (S.cur && S.cur.path.toLowerCase() === path.toLowerCase() && focusStep == null && S.view === 'editor') return;
  if (!await guardDirty()) return;
  try {
    const r = await call('open', { path });
    S.cur = { path, dir: r.dir, base: r.base, rec: r.recording, files: r.files || {}, stamp: Date.now() };
    S.sel = null;
    setDirty(false);
    showView('editor');
    renderEditor();
    renderLibrary();
    if (focusStep != null) focusStepCard(focusStep);
    else $('#tab-steps').scrollTop = 0;
  } catch (e) { toast('err', 'Could not open the recording', e.message); }
}

// Commands that rewrite steps.json (enhance, verify) run in another process. While one runs, that
// recording is read-only here, so nothing typed meanwhile is lost when it is reloaded afterwards;
// and the reload only happens if that recording is still the one open.
function applyLock() {
  const locked = !!(S.cur && S.lockedPath && S.cur.path.toLowerCase() === S.lockedPath.toLowerCase());
  const ed = $('#view-editor');
  ed.inert = locked;
  ed.classList.toggle('locked', locked);
}
async function lockedTask(work) {
  const path = S.cur.path;
  S.lockedPath = path; applyLock();
  try { return await work(); }
  finally {
    S.lockedPath = null; applyLock();
    if (S.cur && S.cur.path.toLowerCase() === path.toLowerCase()) await reload();
    loadLibrary();
  }
}

async function reload() {
  if (!S.cur) return;
  const keep = $('#tab-steps').scrollTop;
  const r = await call('open', { path: S.cur.path });
  Object.assign(S.cur, { dir: r.dir, base: r.base, rec: r.recording, files: r.files || {}, stamp: Date.now() });
  setDirty(false);
  renderEditor();
  $('#tab-steps').scrollTop = keep;
}

async function save() {
  if (S.lockedPath && S.cur && S.cur.path.toLowerCase() === S.lockedPath.toLowerCase()) { toast('err', 'Not saved', 'Wait until the running task finishes.'); return false; }
  if (!S.cur) return false;
  S.cur.rec.title = $('#rec-title').value.trim() || null;
  try {
    const r = await call('save', { path: S.cur.dir, recording: S.cur.rec });
    S.cur.rec = r.recording;
    setDirty(false);
    const keep = $('#tab-steps').scrollTop;
    renderEditor();
    $('#tab-steps').scrollTop = keep;
    toast('ok', 'Saved', 'Guide.html was rebuilt.', [], 2200);
    loadLibrary();
    return true;
  } catch (e) { toast('err', 'Could not save', e.message); return false; }
}

function setDirty(v) {
  S.dirty = v;
  $('#dirty').hidden = !v;
  document.title = (v ? '• ' : '') + 'Step Recorder Studio';
}
const touch = () => setDirty(true);

function showView(v) {
  S.view = v;
  $('#view-empty').hidden = v !== 'empty';
  $('#view-editor').hidden = v !== 'editor';
  $('#view-settings').hidden = v !== 'settings';
  $('#btn-settings').classList.toggle('active', v === 'settings');
}

// ------------------------------------------------------------------ editor
function renderWatch() { $('#btn-watch').hidden = !S.cur.files.videos?.length; }

function renderEditor() {
  queueMicrotask(applyLock);
  const r = S.cur.rec;
  $('#rec-title').value = r.title || '';
  renderWatch();
  const actions = r.steps.filter(x => !isNote(x) && !x.hidden);
  const apps = [...new Set(r.steps.filter(x => x.processName).map(x => (x.windowTitle || '').split(' - ').pop() || x.processName))].filter(Boolean);
  const secs = (new Date(r.stopped) - new Date(r.started)) / 1000;
  $('#rec-meta').textContent = [apps.slice(0, 3).join(', '), fmtDate(r.started), fmtLen(secs) + ' long'].filter(Boolean).join('  ·  ');
  const badges = $('#rec-badges');
  badges.replaceChildren();
  if (r.narration && r.narration.length) badges.append(h('span', { class: 'badge' }, icon('mic'), 'Narrated'));
  if (r.enhanced) badges.append(h('span', { class: 'badge ai', title: `${r.enhanced.engine} ${r.enhanced.model || ''} · ${fmtDate(r.enhanced.time)}` }, icon('sparkle'), 'Enhanced'));
  if (r.verified) badges.append(r.verified.replayPassed
    ? h('span', { class: 'badge ok' }, icon('shield'), 'Replay verified')
    : h('span', { class: 'badge ' + (r.verified.versionChanged ? 'warn' : ''), title: fmtDate(r.verified.time) }, icon('shield'), `${r.verified.found}/${r.verified.checked} controls found`));
  const sugg = r.steps.reduce((n, x) => n + (x.redactions || []).filter(z => z.suggested).length, 0);
  if (sugg) badges.append(h('span', { class: 'badge warn' }, `${sugg} redaction${sugg === 1 ? '' : 's'} to review`));
  if (r.variants && r.variants.length) badges.append(h('span', { class: 'badge' }, icon('merge'), `${r.variants.length} variants`));
  $('#tab-steps-count').textContent = actions.length;
  setTab(S.tab);
  renderSteps();
  renderOverview();
}

function setTab(t) {
  S.tab = t;
  $$('.tab').forEach(b => { b.classList.toggle('active', b.dataset.tab === t); b.setAttribute('aria-selected', b.dataset.tab === t); });
  $('#tab-steps').hidden = t !== 'steps';
  $('#tab-overview').hidden = t !== 'overview';
}

function renderSteps() {
  const ol = $('#steps');
  ol.replaceChildren();
  const r = S.cur.rec;
  if (!r.steps.length) { ol.append(h('li', { class: 'empty-steps', text: 'This recording has no steps.' })); return; }
  let n = 0;
  r.steps.forEach((st, i) => {
    const shown = !isNote(st) && !st.hidden ? ++n : null;
    ol.append(stepCard(st, i, shown));
  });
}

function focusStepCard(number) {
  setTab('steps');
  const card = $(`.step[data-number="${number}"]`);
  if (!card) return;
  card.scrollIntoView({ block: 'center' });
  card.classList.add('focus');
  setTimeout(() => card.classList.remove('focus'), 2200);
}

const FIELDS = [
  { key: 'why', label: 'Why', add: 'Why', ph: 'The reason for this step, so people can adapt when something differs.' },
  { key: 'expected', label: 'Result', add: 'Expected result', ph: 'What should happen afterwards.' },
  { key: 'warning', label: 'Watch out', add: 'Pitfall', ph: 'A mistake people make here.' },
  { key: 'decision', label: 'Decision', add: 'Decision point', ph: 'What to consider before choosing (and what to do otherwise).' },
  { key: 'variant', label: 'Only when', add: 'Only in a variant', ph: 'e.g. the vendor is new', input: true },
  { key: 'narration', label: 'Narration', add: 'Narration', ph: 'What is said at this step.' },
];

// A step's narration is one text here, but also timed segments (rec.narration) that the transcript and
// the video's recorded voice use. Returns a function that spreads an edited text over the step's
// segments: words that did not change stay in their segment, new ones take the place of those they replace.
function narrationSync(st) {
  const words = t => (t || '').split(/\s+/).filter(Boolean);
  const segs = (S.cur.rec.narration || []).filter(x => x.step === st.number);
  const old = segs.flatMap((x, i) => words(x.text).map(w => ({ w, i })));
  // Segments that do not belong to this text (files reordered by older versions) are left alone.
  if (!segs.length || old.map(o => o.w).join(' ') !== words(st.narration).join(' ')) return () => { };
  const norm = w => w.toLowerCase().replace(/[^\p{L}\p{N}]/gu, '') || w;
  const a = old.map(o => norm(o.w));
  return text => {
    const now = words(text), b = now.map(norm), out = segs.map(() => []);
    // Longest common subsequence of words.
    const len = Array.from({ length: a.length + 1 }, () => new Uint32Array(b.length + 1));
    for (let i = a.length - 1; i >= 0; i--) for (let j = b.length - 1; j >= 0; j--)
      len[i][j] = a[i] === b[j] ? len[i + 1][j + 1] + 1 : Math.max(len[i + 1][j], len[i][j + 1]);
    const gap = (i0, i1, j0, j1) => {
      for (let j = j0; j < j1; j++) {
        const at = i1 > i0 ? i0 + Math.floor((j - j0) * (i1 - i0) / (j1 - j0)) : Math.max(0, i0 - 1);
        out[old[at]?.i ?? 0].push(now[j]);
      }
    };
    let i = 0, j = 0, i0 = 0, j0 = 0;
    while (i < a.length && j < b.length) {
      if (a[i] === b[j]) { gap(i0, i, j0, j); out[old[i].i].push(now[j]); i0 = ++i; j0 = ++j; }
      else if (len[i + 1][j] >= len[i][j + 1]) i++;
      else j++;
    }
    gap(i0, a.length, j0, b.length);
    segs.forEach((x, k) => { x.text = out[k].join(' '); });   // an emptied segment keeps its time, but is not used
  };
}

function stepCard(st, i, shownNum) {
  const r = S.cur.rec;
  const note = isNote(st);
  const hasShot = !!st.screenshot;
  const li = h('li', { class: 'step' + (note ? ' note-step' : '') + (st.hidden ? ' hidden-step' : '') + (hasShot ? '' : ' no-shot'), 'data-index': i, 'data-number': st.number });

  // header
  const grip = h('span', { class: 'grip', title: 'Drag to reorder', 'aria-label': 'Drag to reorder' }, icon('grip'));
  grip.addEventListener('mousedown', () => { li.draggable = true; });
  li.addEventListener('dragend', () => { li.draggable = false; li.classList.remove('dragging'); clearDrop(); });
  li.addEventListener('dragstart', e => { S.drag = i; li.classList.add('dragging'); e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', String(i)); });
  li.addEventListener('dragover', e => {
    if (S.drag == null) return;
    e.preventDefault();
    clearDrop();
    const after = e.offsetY > li.offsetHeight / 2 || e.clientY - li.getBoundingClientRect().top > li.offsetHeight / 2;
    li.classList.add(after ? 'drop-after' : 'drop-before');
  });
  li.addEventListener('drop', e => {
    e.preventDefault();
    const after = li.classList.contains('drop-after');
    clearDrop();
    const from = S.drag; S.drag = null;
    if (from == null) return;
    let to = i + (after ? 1 : 0);
    if (from < to) to--;
    if (from === to) return;
    const [m] = r.steps.splice(from, 1);
    r.steps.splice(to, 0, m);
    touch(); renderSteps();
  });

  const tools = h('div', { class: 'step-tools' },
    st.hidden ? h('span', { class: 'hidden-tag', text: 'Hidden from outputs' }) : null,
    h('button', { class: 'icon-btn' + (st.hidden ? ' on' : ''), title: st.hidden ? 'Show in the guide' : 'Hide from the guide', 'aria-label': 'Toggle hidden',
      onclick: () => { st.hidden = !st.hidden || undefined; if (!st.hidden) delete st.hidden; touch(); renderSteps(); } }, icon(st.hidden ? 'eye-off' : 'eye')),
    i < r.steps.length - 1 && !note && !isNote(r.steps[i + 1])
      ? h('button', { class: 'icon-btn', title: 'Merge with the next step', 'aria-label': 'Merge with next', onclick: () => mergeNext(i) }, icon('join')) : null,
    h('button', { class: 'icon-btn danger', title: 'Delete step', 'aria-label': 'Delete step', onclick: () => deleteStep(i) }, icon('trash')));

  li.append(h('div', { class: 'step-head' }, grip,
    h('span', { class: 'num', text: note ? '!' : shownNum ?? '–' }),
    h('span', { class: 'act', text: ACTIONS[st.action] || st.action }),
    h('span', { class: 'where', text: st.windowTitle ? (st.windowTitle || '').replace(/^\*/, '') : '' }), tools));

  // body
  const left = h('div', { class: 'step-text' });
  if (note) {
    const ta = h('textarea', { class: 'note-edit', rows: 2, 'aria-label': 'Note', placeholder: 'A note shown in the guide' });
    ta.value = st.instruction ?? st.comment ?? '';
    ta.addEventListener('input', () => { st.comment = ta.value; st.instruction = null; touch(); autosize(ta); });
    left.append(ta);
    requestAnimationFrame(() => autosize(ta));
  } else {
    left.append(instructionEditor(st));
    const fields = h('div', { class: 'fields' });
    const chips = h('div', { class: 'add-chips' });
    const draw = () => {
      fields.replaceChildren(); chips.replaceChildren();
      for (const f of FIELDS) {
        if (st[f.key] != null) {
          const inp = f.input ? h('input', { placeholder: f.ph, 'aria-label': f.label }) : h('textarea', { rows: 1, placeholder: f.ph, 'aria-label': f.label });
          inp.value = st[f.key];
          const sync = f.key === 'narration' ? narrationSync(st) : null;
          inp.addEventListener('input', () => { st[f.key] = inp.value; sync?.(inp.value); touch(); if (!f.input) autosize(inp); });
          fields.append(h('div', { class: 'field ' + f.key }, h('label', { text: f.label }), inp,
            h('button', { class: 'icon-btn', title: 'Remove', 'aria-label': 'Remove ' + f.label, onclick: () => { st[f.key] = null; sync?.(''); touch(); draw(); } }, icon('x'))));
          if (!f.input) requestAnimationFrame(() => autosize(inp));
          if (f._focus) { f._focus = false; requestAnimationFrame(() => inp.focus()); }
        } else chips.append(h('button', { class: 'chip', onclick: () => { st[f.key] = ''; f._focus = true; touch(); draw(); } }, icon('plus'), f.add));
      }
    };
    draw();
    left.append(fields, chips);
    if (st.keys) left.append(h('details', { class: 'keys' }, h('summary', { text: 'Recorded keys' }), h('pre', { text: st.keys })));
  }
  const right = h('div', { class: 'shot' });
  if (hasShot) mountShot(right, st, { onExpand: () => openLightbox(st, right) });
  li.append(h('div', { class: 'step-body' }, left, hasShot ? right : null));
  return li;
}

function clearDrop() { $$('.drop-before,.drop-after').forEach(x => x.classList.remove('drop-before', 'drop-after')); }

function instructionEditor(st) {
  const wrap = h('div', { class: 'instr-wrap' });
  const params = S.cur.rec.parameters;
  const view = () => {
    const meta = h('div', { class: 'instr-meta' });
    if (st.instruction != null) meta.append(h('span', { class: 'src-tag edited', text: 'Edited' }),
      h('button', { class: 'link', onclick: () => { st.instruction = null; touch(); view(); } }, st.aiInstruction ? 'Back to the AI version' : 'Back to the generated text'));
    else if (st.aiInstruction) meta.append(h('span', { class: 'src-tag ai', text: 'AI' }),
      h('button', { class: 'link', title: st.generatedInstruction || '', onclick: () => { st.instruction = st.generatedInstruction || ''; touch(); view(); } }, 'Use the generated text'));
    else meta.append(h('span', { class: 'src-tag auto', text: 'Auto' }), h('span', { class: 'hint', text: 'Click the text to rewrite it. **bold**, `typed text`, [[Ctrl+S]].' }));
    const div = h('div', { class: 'instr-view', tabindex: 0, role: 'button', 'aria-label': 'Edit instruction', html: markup(textOf(st), params) });
    div.addEventListener('click', edit);
    div.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); edit(); } });
    wrap.replaceChildren(div, meta);
  };
  const edit = () => {
    const shown = textOf(st);
    const ta = h('textarea', { class: 'instr-edit', rows: 1, 'aria-label': 'Instruction', placeholder: st.generatedInstruction || '' });
    ta.value = shown;
    const done = () => {
      const v = ta.value.trim();
      if (!v) { if (st.instruction != null) { st.instruction = null; touch(); } }
      else if (v !== shown) { st.instruction = v; touch(); }
      view();
    };
    ta.addEventListener('blur', done);
    ta.addEventListener('input', () => autosize(ta));
    ta.addEventListener('keydown', e => {
      if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); ta.blur(); }
      if (e.key === 'Escape') { e.stopPropagation(); ta.value = shown; ta.blur(); }
    });
    wrap.replaceChildren(ta, h('div', { class: 'instr-meta' }, h('span', { class: 'hint', text: 'Enter to finish · Shift+Enter for a new line · Esc to cancel' })));
    autosize(ta); ta.focus(); ta.setSelectionRange(ta.value.length, ta.value.length);
  };
  view();
  return wrap;
}

function mergeNext(i) {
  const r = S.cur.rec, a = r.steps[i], b = r.steps[i + 1];
  const lower = t => t ? t[0].toLowerCase() + t.slice(1) : t;
  a.instruction = textOf(a).replace(/\.\s*$/, '') + '. Then ' + lower(textOf(b));
  if (a.action === 'Keyboard Input' && b.action === 'Keyboard Input') {
    a.keyTokens = [...(a.keyTokens || []), ...(b.keyTokens || [])];
    a.keys = [a.keys, b.keys].filter(Boolean).join(' ');
  }
  for (const f of ['why', 'expected', 'warning', 'decision'])
    if (b[f]) a[f] = a[f] ? a[f] + ' ' + b[f] : b[f];
  // In the order it was spoken, like the timed segments, which move to the kept step.
  if (b.narration) a.narration = (new Date(b.time) < new Date(a.time) ? [b, a] : [a, b]).map(x => x.narration).filter(Boolean).join(' ');
  for (const x of r.narration || []) if (x.step === b.number) x.step = a.number;
  r.steps.splice(i + 1, 1);
  touch(); renderSteps();
  toast('ok', 'Steps merged', 'The first step keeps its screenshot and control.', [], 2500);
}

function deleteStep(i) {
  const r = S.cur.rec;
  const [gone] = r.steps.splice(i, 1);
  touch(); renderSteps();
  toast('ok', 'Step deleted', textOf(gone).replace(/\*\*|`|\[\[|\]\]/g, '').slice(0, 80),
    [{ label: 'Undo', run: () => { r.steps.splice(i, 0, gone); renderSteps(); } }], 6000);
}

// ------------------------------------------------------------------ screenshot editor
// Shapes are kept in screenshot pixels; the SVG's viewBox is the image's natural size, so
// drawing coordinates are the stored coordinates.
let editorSeq = 0;
function mountShot(container, st, opts = {}) {
  const id = ++editorSeq;
  let tool = 'select';
  let nw = 0, nh = 0;
  container.replaceChildren();
  const toolBtn = (t, ic, label) => h('button', { class: 'icon-btn' + (tool === t ? ' on' : ''), 'data-tool': t, title: label, 'aria-label': label, onclick: () => setTool(t) }, icon(ic));
  const swatches = COLORS.map(c => h('button', { class: 'swatch' + (S.color === c ? ' on' : ''), style: `background:${c}`, title: 'Colour', 'aria-label': 'Colour ' + c,
    onclick: () => { S.color = c; $$('.swatch').forEach(x => x.classList.toggle('on', x.style.background === sw(c))); recolorSelected(c); } }));
  const count = h('span', { class: 'shot-count' });
  const bar = h('div', { class: 'shot-tools', role: 'toolbar', 'aria-label': 'Screenshot tools' },
    toolBtn('select', 'pointer', 'Select (V)'), toolBtn('redact', 'redact', 'Redact an area (R)'), toolBtn('box', 'box', 'Box (B)'),
    toolBtn('arrow', 'arrow', 'Arrow (A)'), toolBtn('label', 'label', 'Label (T)'), h('span', { class: 'sep' }), ...swatches, count,
    opts.onExpand ? h('button', { class: 'icon-btn', title: 'Open large', 'aria-label': 'Open large', onclick: opts.onExpand }, icon('expand')) : null);
  const img = h('img', { alt: 'Screenshot for step ' + st.number, draggable: false, src: `${S.cur.base}screenshots/${encodeURIComponent(st.screenshot)}?v=${S.cur.stamp}` });
  const svg = s('svg', { role: 'img', 'aria-label': 'Redactions and annotations' });
  const canvas = h('div', { class: 'canvas tool-select' }, img, svg);
  const sugg = h('div', { class: 'suggest-bar', hidden: true });
  container.append(bar, canvas, sugg);
  container._editor = { setTool, redraw: () => draw(), id };

  function sw(c) { const d = document.createElement('div'); d.style.background = c; return d.style.background; }
  function setTool(t) {
    tool = t;
    $$('[data-tool]', bar).forEach(b => b.classList.toggle('on', b.dataset.tool === t));
    canvas.className = 'canvas tool-' + t;
    S.activeEditor = container._editor;
  }
  img.addEventListener('load', () => {
    nw = img.naturalWidth; nh = img.naturalHeight;
    svg.setAttribute('viewBox', `0 0 ${nw} ${nh}`);
    svg.setAttribute('preserveAspectRatio', 'none');
    container.style.setProperty('--ar', (nw / nh).toFixed(3));
    draw();
  });
  img.addEventListener('error', () => canvas.replaceWith(h('div', { class: 'no-shot-msg', text: 'The screenshot file is missing.' })));

  const stroke = () => Math.max(2, nw / 320);
  const pt = e => { const b = svg.getBoundingClientRect(); return { x: Math.round((e.clientX - b.left) * nw / b.width), y: Math.round((e.clientY - b.top) * nh / b.height) }; };
  const isSel = (kind, i) => S.sel && S.sel.st === st && S.sel.kind === kind && S.sel.i === i;

  function draw() {
    svg.replaceChildren();
    (st.redactions || []).forEach((r, i) => {
      const g = s('g', { class: 'shape' + (isSel('redactions', i) ? ' sel' : ''), 'data-kind': 'redactions', 'data-i': i });
      g.append(s('rect', { x: r.x, y: r.y, width: r.w, height: r.h, rx: stroke(),
        fill: r.suggested ? 'rgba(245,165,36,.28)' : 'rgba(20,22,30,.86)',
        stroke: r.suggested ? '#f5a524' : 'rgba(255,255,255,.35)', 'stroke-width': stroke(), 'stroke-dasharray': r.suggested ? `${stroke() * 3} ${stroke() * 2}` : '' }));
      if (!r.suggested) for (let y = r.y + stroke() * 4; y < r.y + r.h - stroke() * 2; y += stroke() * 5)
        g.append(s('line', { x1: r.x + stroke() * 3, x2: r.x + Math.max(stroke() * 3, r.w - stroke() * 3), y1: y, y2: y, stroke: 'rgba(255,255,255,.12)', 'stroke-width': stroke() * 1.5 }));
      if (r.reason) { const t = s('text', { x: r.x + stroke() * 2, y: r.y + r.h - stroke() * 2, fill: r.suggested ? '#9a5b00' : '#fff', 'font-size': Math.max(12, nw / 95), 'font-family': 'Segoe UI', 'font-weight': 600 }); t.textContent = r.reason; g.append(t); }
      svg.append(g);
    });
    (st.annotations || []).forEach((a, i) => svg.append(annShape(a, i)));
    const nR = (st.redactions || []).length, nA = (st.annotations || []).length;
    count.textContent = [nR && `${nR} redacted`, nA && `${nA} note${nA === 1 ? '' : 's'}`].filter(Boolean).join(' · ');
    const ns = (st.redactions || []).filter(r => r.suggested).length;
    sugg.hidden = !ns;
    if (ns) sugg.replaceChildren(h('span', { text: `AI suggests hiding ${ns} area${ns === 1 ? '' : 's'}` }),
      h('button', { class: 'btn', onclick: () => { st.redactions.forEach(r => delete r.suggested); changed(); } }, 'Accept all'),
      h('button', { class: 'btn btn-ghost', onclick: () => { st.redactions = st.redactions.filter(r => !r.suggested); changed(); } }, 'Dismiss'));
    popover();
  }

  function annShape(a, i) {
    const color = a.color || '#ff7a00';
    const g = s('g', { class: 'shape' + (isSel('annotations', i) ? ' sel' : ''), 'data-kind': 'annotations', 'data-i': i });
    const w = stroke() * 1.4;
    if (a.type === 'arrow') {
      const x2 = a.x + a.w, y2 = a.y + a.h, ang = Math.atan2(a.h, a.w), L = w * 5;
      g.append(s('line', { x1: a.x, y1: a.y, x2: x2 - Math.cos(ang) * L * .6, y2: y2 - Math.sin(ang) * L * .6, stroke: color, 'stroke-width': w, 'stroke-linecap': 'round' }));
      g.append(s('polygon', { fill: color, points: [[x2, y2], [x2 - L * Math.cos(ang - .45), y2 - L * Math.sin(ang - .45)], [x2 - L * Math.cos(ang + .45), y2 - L * Math.sin(ang + .45)]].map(p => p.join(',')).join(' ') }));
      g.append(s('line', { x1: a.x, y1: a.y, x2, y2, stroke: 'transparent', 'stroke-width': w * 6 }));   // easier to click
      if (a.text) g.append(labelShape(a.text, a.x, a.y - Math.max(16, nw / 60) * 1.8, color));
    } else if (a.type === 'label') {
      g.append(labelShape(a.text || 'Label', a.x, a.y, color));
    } else {
      g.append(s('rect', { x: a.x, y: a.y, width: Math.max(1, a.w), height: Math.max(1, a.h), rx: w, fill: 'transparent', stroke: color, 'stroke-width': w }));
      g.append(s('rect', { x: a.x, y: a.y, width: Math.max(1, a.w), height: Math.max(1, a.h), fill: 'transparent', stroke: 'transparent', 'stroke-width': w * 5 }));
      if (a.text) g.append(labelShape(a.text, a.x, a.y + a.h + 4, color));
    }
    return g;
  }
  function labelShape(text, x, y, color) {
    const fs = Math.max(14, nw / 70), g = s('g');
    const t = s('text', { x: x + fs * .45, y: y + fs * 1.05, fill: lum(color) > .6 ? '#111' : '#fff', 'font-size': fs, 'font-family': 'Segoe UI Semibold, Segoe UI', 'font-weight': 600 });
    t.textContent = text;
    const est = text.length * fs * .56 + fs * .9;
    g.append(s('rect', { x, y, width: est, height: fs * 1.45, rx: fs * .35, fill: color }), t);
    requestAnimationFrame(() => { try { const bb = t.getBBox(); if (bb.width) g.firstChild.setAttribute('width', bb.width + fs * .9); } catch { } });
    return g;
  }
  function lum(hex) { const n = parseInt(hex.slice(1), 16); return (0.299 * (n >> 16) + 0.587 * ((n >> 8) & 255) + 0.114 * (n & 255)) / 255; }

  function changed() { touch(); draw(); refreshBadgesSoon(); }
  function recolorSelected(c) { if (S.sel && S.sel.st === st && S.sel.kind === 'annotations') { st.annotations[S.sel.i].color = c; changed(); } }

  // Popover for the selected shape: its text, accept a suggestion, delete.
  let pop = null;
  function popover() {
    if (pop) { pop.remove(); pop = null; }
    if (!S.sel || S.sel.st !== st) return;
    const list = st[S.sel.kind] || [];
    const sh = list[S.sel.i];
    if (!sh) return;
    const scale = canvas.clientWidth / (nw || 1);
    const left = Math.min(Math.max(0, sh.x * scale), canvas.clientWidth - 260);
    const bottom = (sh.type === 'arrow' ? Math.max(sh.y, sh.y + sh.h) : sh.y + (sh.h || 30)) * scale;
    const top = bottom + 8 + 40 < canvas.clientHeight ? bottom + 8 : Math.max(4, sh.y * scale - 44);
    pop = h('div', { class: 'shape-pop', style: `left:${left}px;top:${top}px`, onmousedown: e => e.stopPropagation(), onpointerdown: e => e.stopPropagation() });
    const field = S.sel.kind === 'annotations' ? 'text' : 'reason';
    const inp = h('input', { placeholder: S.sel.kind === 'annotations' ? 'Text (optional)' : 'What is hidden (optional)', 'aria-label': 'Shape text' });
    inp.value = sh[field] || '';
    inp.addEventListener('input', () => { sh[field] = inp.value || null; touch(); });
    inp.addEventListener('change', () => draw());
    inp.addEventListener('keydown', e => { if (e.key === 'Enter') { draw(); } if (e.key === 'Escape') { S.sel = null; draw(); } });
    pop.append(inp);
    if (sh.suggested) pop.append(h('button', { class: 'btn btn-primary', onclick: () => { delete sh.suggested; changed(); } }, 'Accept'));
    pop.append(h('button', { class: 'btn', title: 'Delete (Del)', onclick: () => deleteSel() }, icon('trash')));
    canvas.append(pop);
    if (sh.type === 'label' && !sh.text) inp.focus();
  }

  function deleteSel() {
    if (!S.sel || S.sel.st !== st) return;
    st[S.sel.kind].splice(S.sel.i, 1);
    if (!st[S.sel.kind].length) st[S.sel.kind] = null;
    S.sel = null; changed();
  }
  container._editor.deleteSel = deleteSel;

  let drag = null;
  svg.addEventListener('pointerdown', e => {
    if (!nw) return;
    S.activeEditor = container._editor;
    const p = pt(e);
    const g = e.target.closest('.shape');
    if (tool === 'select' || (g && tool !== 'label' && e.target.closest('.shape'))) {
      if (g) {
        S.sel = { st, kind: g.dataset.kind, i: +g.dataset.i, editor: container._editor };
        const sh = st[S.sel.kind][S.sel.i];
        drag = { mode: 'move', p0: p, orig: { x: sh.x, y: sh.y }, sh, moved: false };
        svg.setPointerCapture(e.pointerId);
      } else S.sel = null;
      redrawAll();
      return;
    }
    if (tool === 'label') {
      const a = { type: 'label', x: p.x, y: p.y, w: 0, h: 0, text: '', color: S.color };
      (st.annotations ||= []).push(a);
      S.sel = { st, kind: 'annotations', i: st.annotations.length - 1, editor: container._editor };
      changed(); setTool('select');
      return;
    }
    drag = { mode: 'new', p0: p, tmp: null };
    svg.setPointerCapture(e.pointerId);
  });
  svg.addEventListener('pointermove', e => {
    if (!drag) return;
    const p = pt(e);
    if (drag.mode === 'move') {
      const dx = p.x - drag.p0.x, dy = p.y - drag.p0.y;
      if (Math.abs(dx) + Math.abs(dy) > 2) drag.moved = true;
      drag.sh.x = drag.orig.x + dx; drag.sh.y = drag.orig.y + dy;
      draw();
      return;
    }
    drag.tmp?.remove();
    const x = Math.min(p.x, drag.p0.x), y = Math.min(p.y, drag.p0.y), w = Math.abs(p.x - drag.p0.x), hh = Math.abs(p.y - drag.p0.y);
    drag.tmp = tool === 'arrow'
      ? annShape({ type: 'arrow', x: drag.p0.x, y: drag.p0.y, w: p.x - drag.p0.x, h: p.y - drag.p0.y, color: S.color }, -1)
      : tool === 'redact' ? s('rect', { x, y, width: w, height: hh, fill: 'rgba(20,22,30,.7)', stroke: '#fff', 'stroke-width': stroke(), 'stroke-dasharray': `${stroke() * 3}` })
      : annShape({ type: 'box', x, y, w, h: hh, color: S.color }, -1);
    svg.append(drag.tmp);
  });
  svg.addEventListener('pointerup', e => {
    if (!drag) return;
    const d = drag; drag = null;
    if (d.mode === 'move') { if (d.moved) changed(); return; }
    d.tmp?.remove();
    const p = pt(e);
    const x = Math.min(p.x, d.p0.x), y = Math.min(p.y, d.p0.y), w = Math.abs(p.x - d.p0.x), hh = Math.abs(p.y - d.p0.y);
    if (tool === 'arrow') {
      if (Math.hypot(p.x - d.p0.x, p.y - d.p0.y) < 8) return;
      (st.annotations ||= []).push({ type: 'arrow', x: d.p0.x, y: d.p0.y, w: p.x - d.p0.x, h: p.y - d.p0.y, color: S.color });
      S.sel = { st, kind: 'annotations', i: st.annotations.length - 1, editor: container._editor };
    } else {
      if (w < 5 || hh < 5) return;
      if (tool === 'redact') { (st.redactions ||= []).push({ x, y, w, h: hh }); S.sel = { st, kind: 'redactions', i: st.redactions.length - 1, editor: container._editor }; }
      else { (st.annotations ||= []).push({ type: 'box', x, y, w, h: hh, color: S.color }); S.sel = { st, kind: 'annotations', i: st.annotations.length - 1, editor: container._editor }; }
    }
    changed();
  });
  window.addEventListener('resize', () => popover());
}

// Redraw every mounted screenshot editor (selection moved between them).
function redrawAll() { $$('.shot').forEach(c => c._editor && c._editor.redraw()); }
let badgeTimer = 0;
function refreshBadgesSoon() { clearTimeout(badgeTimer); badgeTimer = setTimeout(() => { if (S.cur) renderHeaderBadgesOnly(); }, 300); }
function renderHeaderBadgesOnly() {
  const keepSteps = $('#steps').childElementCount;
  const r = S.cur.rec;
  const sugg = r.steps.reduce((n, x) => n + (x.redactions || []).filter(z => z.suggested).length, 0);
  const b = $$('#rec-badges .badge.warn').find(x => /redaction/.test(x.textContent));
  if (b && !sugg) b.remove(); else if (b) b.textContent = `${sugg} redaction${sugg === 1 ? '' : 's'} to review`;
  return keepSteps;
}

function openLightbox(st, cardShot) {
  const lb = $('#lightbox');
  const body = h('div', { class: 'shot' });
  const close = () => { lb.hidden = true; lb.replaceChildren(); S.sel = null; mountShot(cardShot, st, { onExpand: () => openLightbox(st, cardShot) }); document.removeEventListener('keydown', onKey, true); };
  const onKey = e => { if (e.key === 'Escape' && !e.target.closest('input')) { e.stopPropagation(); close(); } };
  lb.replaceChildren(h('div', { class: 'lb-head' }, h('b', { text: `Step ${st.number}: ` + textOf(st).replace(/\*\*|`|\[\[|\]\]/g, '') }),
    h('button', { class: 'btn', onclick: close }, 'Done')), h('div', { class: 'lb-body' }, body));
  lb.hidden = false;
  mountShot(body, st, {});
  document.addEventListener('keydown', onKey, true);
}

// ------------------------------------------------------------------ overview & knowledge
function renderOverview() {
  const r = S.cur.rec;
  const root = $('#tab-overview');
  root.replaceChildren();
  const wrap = h('div', { class: 'ov' });
  root.append(wrap);

  // About
  const summary = h('textarea', { class: 'textarea', id: 'ov-summary', rows: 3, placeholder: 'One or two sentences: what this procedure achieves and when to use it.' });
  summary.value = r.summary || '';
  summary.addEventListener('input', () => { r.summary = summary.value || null; touch(); });
  const audience = h('input', { class: 'input', id: 'ov-aud', placeholder: 'e.g. New accounts payable staff' });
  audience.value = r.audience || '';
  audience.addEventListener('input', () => { r.audience = audience.value || null; touch(); });
  wrap.append(h('section', { class: 'card' }, h('h2', { text: 'About this procedure' }),
    h('p', { class: 'sub', text: 'Shown at the top of the guide, the training module and the skill.' }),
    h('div', { class: 'form-grid' }, h('label', { for: 'ov-summary', text: 'Summary' }), summary,
      h('label', { for: 'ov-aud', text: 'Audience' }), audience,
      h('label', { text: 'Tags' }), tagEditor(r))));

  // Inputs
  const inputsCard = h('section', { class: 'card' }, h('h2', { text: 'Inputs' }),
    h('p', { class: 'sub', text: 'Values that change from one run to the next. The guide labels them, the skill asks for them, and replay substitutes them.' }));
  const table = h('table', { class: 'grid' });
  const sugBox = h('div', { class: 'suggestions' });
  const drawInputs = () => {
    table.replaceChildren(h('tr', {}, h('th', { text: 'Name' }), h('th', { text: 'Recorded value' }), h('th', { text: 'What it is' }), h('th')));
    (r.parameters || []).forEach((p, i) => {
      const cell = (key, ph) => { const x = h('input', { class: 'input', placeholder: ph, 'aria-label': key }); x.value = p[key] || ''; x.addEventListener('input', () => { p[key] = key === 'name' ? x.value.replace(/[^A-Za-z0-9_]/g, '_') : x.value; if (key === 'name' && x.value !== p.name) x.value = p.name; touch(); }); return h('td', {}, x); };
      table.append(h('tr', {}, cell('name', 'snake_case'), cell('value', 'as typed'), cell('description', 'shown to people and agents'),
        h('td', {}, h('button', { class: 'icon-btn danger', 'aria-label': 'Remove input', onclick: () => { r.parameters.splice(i, 1); if (!r.parameters.length) r.parameters = null; touch(); drawInputs(); } }, icon('x')))));
    });
    if (!(r.parameters || []).length) table.append(h('tr', {}, h('td', { colspan: 4, class: 'muted small', style: 'padding:6px', text: 'No inputs yet. Add one, or pick from what was typed.' })));
  };
  drawInputs();
  const typed = () => {
    const vals = new Set();
    for (const st of r.steps) {
      const toks = st.keyTokens || (st.keys ? st.keys.match(/"[^"]*"|\[[^\]]*\]/g) || [] : []);
      for (const t of toks) if (t.length > 2 && t[0] === '"') vals.add(t.slice(1, -1));
    }
    const have = new Set((r.parameters || []).map(p => p.value));
    return [...vals].filter(v => v.trim() && !have.has(v));
  };
  const showSug = () => {
    sugBox.replaceChildren();
    const list = typed();
    if (!list.length) { sugBox.append(h('span', { class: 'muted small', text: r.steps.some(x => x.keys) ? 'Every typed value is already an input.' : 'Nothing was typed in this recording (record with "Record typed text" on).' })); return; }
    for (const v of list.slice(0, 40)) sugBox.append(h('button', { class: 'chip', title: 'Make this an input', onclick: () => {
      const base = /^[A-Za-z][A-Za-z ]{1,24}$/.test(v) ? v.trim().toLowerCase().replace(/\s+/g, '_') : 'input_' + ((r.parameters || []).length + 1);
      (r.parameters ||= []).push({ name: base, value: v, description: '' }); touch(); drawInputs(); showSug();
    } }, icon('plus'), h('code', { text: v.length > 40 ? v.slice(0, 40) + '…' : v })));
  };
  inputsCard.append(table, h('div', { class: 'row-actions' },
    h('button', { class: 'btn btn-sm', onclick: () => { (r.parameters ||= []).push({ name: 'input_' + (r.parameters.length + 1), value: '', description: '' }); touch(); drawInputs(); } }, icon('plus'), 'Add input'),
    h('button', { class: 'btn btn-sm btn-ghost', onclick: showSug }, icon('wand'), 'Suggest from typed text')), sugBox);
  wrap.append(inputsCard);

  wrap.append(listCard(r, 'prerequisites', 'Before you start', 'What people need first: access, files, prior steps.', 'e.g. You have the Approver role'));
  wrap.append(listCard(r, 'mistakes', 'Common mistakes', 'Shown at the end of the guide and used for quiz feedback.', 'e.g. Selecting only the numbers, not the header row'));

  // Glossary
  const gl = h('section', { class: 'card' }, h('h2', { text: 'Glossary' }), h('p', { class: 'sub', text: 'Terms a newcomer would not know.' }));
  const glRows = h('div', { class: 'list-rows' });
  const drawGl = () => {
    glRows.replaceChildren();
    (r.glossary || []).forEach((g, i) => {
      const t = h('input', { class: 'input', placeholder: 'Term', 'aria-label': 'Term' }); t.value = g.term || '';
      const m = h('input', { class: 'input', placeholder: 'Meaning', 'aria-label': 'Meaning' }); m.value = g.meaning || '';
      t.addEventListener('input', () => { g.term = t.value; touch(); }); m.addEventListener('input', () => { g.meaning = m.value; touch(); });
      glRows.append(h('div', { class: 'list-row', style: 'grid-template-columns:220px 1fr 30px' }, t, m,
        h('button', { class: 'icon-btn danger', 'aria-label': 'Remove term', onclick: () => { r.glossary.splice(i, 1); if (!r.glossary.length) r.glossary = null; touch(); drawGl(); } }, icon('x'))));
    });
  };
  drawGl();
  gl.append(glRows, h('div', { class: 'row-actions' }, h('button', { class: 'btn btn-sm', onclick: () => { (r.glossary ||= []).push({ term: '', meaning: '' }); touch(); drawGl(); glRows.lastChild?.querySelector('input')?.focus(); } }, icon('plus'), 'Add term')));
  wrap.append(gl);

  // Provenance
  const dl = h('dl', { class: 'prov' });
  const row = (k, v) => v && dl.append(h('dt', { text: k }), h('dd', {}, v));
  const secs = (new Date(r.stopped) - new Date(r.started)) / 1000;
  row('Recorded', `${fmtDate(r.started)} (${fmtLen(secs)})`);
  const apps = [...new Map(r.steps.filter(x => x.processName).map(x => [x.processName, `${x.processName}${x.processVersion ? ' ' + x.processVersion : ''}`])).values()];
  row('Applications', apps.join(', '));
  row('Steps', `${r.steps.filter(x => !isNote(x)).length} actions, ${r.steps.filter(isNote).length} notes, ${r.steps.filter(x => x.hidden).length} hidden`);
  if (r.narration?.length) row('Narration', `${r.narration.length} segments · ${r.transcriber || ''}`);
  if (r.enhanced) row('Enhanced', `${r.enhanced.engine}${r.enhanced.model ? ' · ' + r.enhanced.model : ''} · ${fmtDate(r.enhanced.time)}`);
  if (r.verified) row('Checked', `${fmtDate(r.verified.time)} · ${r.verified.found}/${r.verified.checked} controls found${r.verified.versionChanged ? ' · app version changed' + (r.verified.appVersion ? ' to ' + r.verified.appVersion : '') : ''}${r.verified.replayPassed ? ' · replay passed' : ''}`);
  if (r.variants?.length) row('Merged from', r.variants.join('; '));
  row('Folder', h('button', { class: 'link', style: 'font-size:13.5px;text-align:left', onclick: () => call('openPath', { path: S.cur.dir }) }, S.cur.dir));
  wrap.append(h('section', { class: 'card' }, h('h2', { text: 'Recording details' }), dl));
}

function listCard(r, key, title, sub, ph) {
  const card = h('section', { class: 'card' }, h('h2', { text: title }), h('p', { class: 'sub', text: sub }));
  const rows = h('div', { class: 'list-rows' });
  const draw = () => {
    rows.replaceChildren();
    (r[key] || []).forEach((v, i) => {
      const x = h('input', { class: 'input', placeholder: ph, 'aria-label': title }); x.value = v;
      x.addEventListener('input', () => { r[key][i] = x.value; touch(); });
      x.addEventListener('keydown', e => { if (e.key === 'Enter') { r[key].splice(i + 1, 0, ''); touch(); draw(); rows.children[i + 1]?.querySelector('input').focus(); } });
      rows.append(h('div', { class: 'list-row' }, x, h('button', { class: 'icon-btn danger', 'aria-label': 'Remove', onclick: () => { r[key].splice(i, 1); if (!r[key].length) r[key] = null; touch(); draw(); } }, icon('x'))));
    });
  };
  draw();
  card.append(rows, h('div', { class: 'row-actions' }, h('button', { class: 'btn btn-sm', onclick: () => { (r[key] ||= []).push(''); touch(); draw(); rows.lastChild?.querySelector('input').focus(); } }, icon('plus'), 'Add')));
  return card;
}

function tagEditor(r) {
  const box = h('div', { class: 'tags' });
  const input = h('input', { placeholder: 'Add a tag and press Enter', 'aria-label': 'Add tag' });
  const draw = () => {
    box.replaceChildren(...(r.tags || []).map((t, i) => h('span', { class: 'tag' }, t,
      h('button', { 'aria-label': 'Remove tag ' + t, onclick: () => { r.tags.splice(i, 1); if (!r.tags.length) r.tags = null; touch(); draw(); } }, icon('x')))), input);
  };
  input.addEventListener('keydown', e => {
    if ((e.key === 'Enter' || e.key === ',') && input.value.trim()) {
      e.preventDefault(); e.stopPropagation();
      (r.tags ||= []).push(input.value.trim().replace(/,$/, '')); input.value = ''; touch(); draw(); input.focus();
    } else if (e.key === 'Backspace' && !input.value && r.tags?.length) { r.tags.pop(); touch(); draw(); input.focus(); }
  });
  box.addEventListener('click', () => input.focus());
  draw();
  return box;
}

// ------------------------------------------------------------------ actions
async function ensureSaved() { return !S.dirty || await save(); }

const ACTION = {
  async guide() { if (!await ensureSaved()) return; call('openPath', { path: S.cur.dir + '\\Guide.html' }); },
  async watch() {
    const videos = S.cur.files.videos || [];
    let pick = videos[0];   // the newest
    if (videos.length > 1) {
      const list = h('div', { class: 'pick-list', role: 'radiogroup' });
      const draw = () => list.replaceChildren(...videos.map(v => h('label', { class: 'pick' + (pick === v ? ' on' : '') },
        h('input', { type: 'radio', name: 'vid', checked: pick === v, onchange: () => { pick = v; draw(); } }),
        h('div', {}, h('div', { class: 'pt', text: v.split('\\').pop().replace(/\.mp4$/i, '') })))));
      draw();
      pick = await modal({ title: 'Watch a video', sub: 'This recording has more than one. The newest is first.', body: list,
        actions: [{ label: 'Cancel' }, { label: 'Watch', cls: 'btn-primary', value: () => pick }] });
    }
    if (pick) await call('openPath', { path: pick }).catch(e => toast('err', 'Could not open the video', e.message));
  },
  async enhance() {
    if (!await ensureSaved()) return;
    const engine = S.settings?.values?.aiEngine;
    const args = ['enhance', S.cur.dir]; if (engine && engine !== 'auto') args.push('--engine', engine);
    await lockedTask(() => runTask('Enhancing with AI' + (engine && engine !== 'auto' ? ` (${aiName(engine)})` : ''), () => cli(...args), { done: 'Enhanced', describe: r => r.summary || 'Review the AI text (marked AI) and the suggested redactions.' }));
  },
  async storyboard() { if (!await ensureSaved()) return; await runTask('Making the storyboard', () => cli('storyboard', S.cur.dir), { done: 'Storyboard ready' }); },
  async training() { if (!await ensureSaved()) return; await runTask('Making the training module', () => cli('train', S.cur.dir), { done: 'Training module ready' }); },
  async scorm() { if (!await ensureSaved()) return; await runTask('Packaging for SCORM', () => cli('train', S.cur.dir, '--scorm'), { done: 'SCORM package ready' }); },
  async markdown() { if (!await ensureSaved()) return; await runTask('Writing Markdown', () => cli('export', S.cur.dir, '--format', 'md'), { done: 'Markdown ready' }); },
  async skill() {
    const name = h('input', { class: 'input', id: 'sk-name', value: slug(S.cur.rec.title) });
    const install = h('input', { type: 'checkbox', id: 'sk-inst' });
    const v = await modal({
      title: 'Make an agent skill', sub: 'SKILL.md with the procedure, its inputs and the controls to find, plus procedure.json for steprec replay.',
      body: h('div', { class: 'field-stack' }, h('div', {}, h('label', { class: 'lab', for: 'sk-name', text: 'Skill name' }), name),
        h('label', { class: 'check' }, install, h('div', {}, h('b', { text: 'Install into Claude Code' }), h('span', { text: 'Copy it to ~/.claude/skills so agents can use it now. Leave off to review the draft first.' })))),
      actions: [{ label: 'Cancel' }, { label: 'Make skill', cls: 'btn-primary', value: () => name.value.trim() ? { name: slug(name.value), install: install.checked } : false }],
    });
    if (!v || !await ensureSaved()) return;
    await runTask('Making the skill', () => cli('skill', S.cur.dir, '--name', v.name, ...(v.install ? ['--install'] : [])), { done: v.install ? 'Skill installed' : 'Skill ready' });
    loadLibrary();
  },
  async video() {
    let voice = S.cur.rec.narration?.length ? 'narration' : 'tts';
    const seg = h('div', { class: 'seg', role: 'radiogroup', 'aria-label': 'Voiceover' });
    const opts = [['tts', 'Computer voice'], ['narration', 'Recorded narration'], ['none', 'Captions only']];
    const draw = () => seg.replaceChildren(...opts.map(([k, l]) => h('button', { class: voice === k ? 'on' : '', role: 'radio', 'aria-checked': voice === k, disabled: k === 'narration' && !S.cur.rec.audio, onclick: () => { voice = k; draw(); } }, l)));
    draw();
    const v = await modal({ title: 'Make a tutorial video', sub: 'An MP4 from the storyboard: zooms on each control, captions, title and end cards.',
      body: h('div', { class: 'field-stack' }, h('div', {}, h('label', { class: 'lab', text: 'Voiceover' }), seg)),
      actions: [{ label: 'Cancel' }, { label: 'Make video', cls: 'btn-primary', value: () => voice }] });
    if (!v || !await ensureSaved()) return;
    const cur = S.cur;
    const made = await runTask('Rendering the video', () => cli('video', cur.dir, '--voice', v), { done: 'Video ready' });
    // Show Watch video without reloading: the steps may have been edited while this ran.
    const path = openable(made);
    if (/\.mp4$/i.test(path || '')) cur.files.videos = [path, ...(cur.files.videos || []).filter(x => x.toLowerCase() !== path.toLowerCase())];
    if (S.cur === cur) renderWatch();
  },
  async verify() {
    if (!await ensureSaved()) return;
    await lockedTask(() => runTask('Checking against the app', () => cli('verify', S.cur.dir), { done: 'Check finished', describe: r => r.found != null ? `${r.found} of ${r.checked} controls found${r.versionChanged ? ' · the app version changed' : ''}` : '' }));
  },
  async practice() { if (!await ensureSaved()) return; await call('launch', { args: ['practice', S.cur.dir] }); toast('ok', 'Practice started', 'Follow the highlighted control in the application.'); },
  async 'practice-assess'() { if (!await ensureSaved()) return; await call('launch', { args: ['practice', S.cur.dir, '--assess'] }); toast('ok', 'Practice started', 'The attempt is recorded and scored when it ends.'); },
  async assess() {
    const others = S.library.filter(e => e.path.toLowerCase() !== S.cur.path.toLowerCase());
    if (!others.length) return toast('err', 'Nothing to compare', 'Record an attempt first.');
    let pick = null;
    const list = h('div', { class: 'pick-list', role: 'radiogroup' });
    const draw = () => list.replaceChildren(...others.map(e => h('label', { class: 'pick' + (pick === e.path ? ' on' : '') },
      h('input', { type: 'radio', name: 'att', checked: pick === e.path, onchange: () => { pick = e.path; draw(); } }),
      h('div', {}, h('div', { class: 'pt', text: e.title }), h('div', { class: 'pm', text: `${e.app || ''} · ${e.steps} steps · ${fmtDate(e.started)}` })))));
    draw();
    const v = await modal({ title: 'Compare an attempt', sub: `Score another recording against "${S.cur.rec.title || 'this recording'}": missed, extra and out-of-order steps.`, body: list, wide: true,
      actions: [{ label: 'Cancel' }, { label: 'Compare', cls: 'btn-primary', value: () => pick || false }] });
    if (!v || !await ensureSaved()) return;
    await runTask('Scoring the attempt', () => cli('assess', S.cur.dir, v), { done: 'Assessment ready', describe: r => r.score != null ? `Score ${Math.round(r.score)}${r.score <= 1 ? '' : '%'}` : '' });
  },
  async merge() {
    const others = S.library.filter(e => e.path.toLowerCase() !== S.cur.path.toLowerCase());
    if (!others.length) return toast('err', 'Nothing to merge', 'Record the task again (another way) first.');
    const picked = new Set();
    const name = h('input', { class: 'input', id: 'mg-name', value: (S.cur.rec.title || 'Procedure') + ' (all variants)' });
    const list = h('div', { class: 'pick-list' });
    const draw = () => list.replaceChildren(...others.map(e => h('label', { class: 'pick' + (picked.has(e.path) ? ' on' : '') },
      h('input', { type: 'checkbox', checked: picked.has(e.path), onchange: ev => { ev.target.checked ? picked.add(e.path) : picked.delete(e.path); draw(); } }),
      h('div', {}, h('div', { class: 'pt', text: e.title }), h('div', { class: 'pm', text: `${e.app || ''} · ${e.steps} steps · ${fmtDate(e.started)}` })))));
    draw();
    const v = await modal({ title: 'Merge recordings', sub: 'Steps all runs share stay as they are; steps only some runs have become variants ("only when").', wide: true,
      body: h('div', { class: 'field-stack' }, h('div', {}, h('label', { class: 'lab', for: 'mg-name', text: 'Title of the merged procedure' }), name), h('div', {}, h('label', { class: 'lab', text: 'Merge with' }), list)),
      actions: [{ label: 'Cancel' }, { label: 'Merge', cls: 'btn-primary', value: () => picked.size ? name.value.trim() || 'Merged procedure' : false }] });
    if (!v || !await ensureSaved()) return;
    const d = new Date(), pad = n => String(n).padStart(2, '0');
    const out = `${S.folder}\\${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}${pad(d.getMinutes())} ${slug(v)}`;
    const r = await runTask('Merging', () => cli('merge', S.cur.dir, ...picked, '--output', out, '--title', v), { done: 'Merged' });
    await loadLibrary();
    openRecording(r.recording || r.output || r.path || out);
  },
  async burn() {
    const n = S.cur.rec.steps.filter(x => x.redactions?.length).length;
    if (!n) return toast('err', 'No redactions', 'Draw redactions on the screenshots first.');
    const ok = await confirmBox('Apply redactions permanently?', '', 'Apply permanently', 'btn-danger',
      h('div', { class: 'callout bad' }, `The hidden areas of ${n} screenshot${n === 1 ? '' : 's'} are written into the image files and the originals are deleted, along with full-screen copies. This cannot be undone. Outputs already hide redacted areas; do this before sharing the recording folder itself.`));
    if (!ok || !await ensureSaved()) return;
    await runTask('Applying redactions', () => call('burn', { path: S.cur.dir }), { done: 'Redactions applied', describe: r => `${r.burned} screenshot${r.burned === 1 ? '' : 's'} rewritten. ${(r.notes || []).join(' ')}` });
    await reload();
  },
  folder() { call('openPath', { path: S.cur.dir }); },
  async delete() {
    const ok = await confirmBox('Delete this recording?', `"${S.cur.rec.title || 'Untitled'}" and all its files (guide, screenshots, skill, videos) are deleted.`, 'Delete', 'btn-danger');
    if (!ok) return;
    try {
      await call('delete', { path: S.cur.path });
      setDirty(false); S.cur = null; showView('empty'); await loadLibrary();
      toast('ok', 'Recording deleted', '', [], 2500);
    } catch (e) { toast('err', 'Could not delete', e.message); }
  },
  async new() {
    const st = S.settings?.values || {};
    let capture = st.capture || 'window';
    const title = h('input', { class: 'input', id: 'nr-title', placeholder: 'e.g. How to submit an expense report' });
    const narrate = h('input', { type: 'checkbox', checked: !!st.narrate });
    const typed = h('input', { type: 'checkbox', checked: !!st.recordText });
    const seg = h('div', { class: 'seg', role: 'radiogroup', 'aria-label': 'Screenshots' });
    const opts = [['window', 'App window'], ['screen', 'Whole screen'], ['both', 'Both']];
    const draw = () => seg.replaceChildren(...opts.map(([k, l]) => h('button', { class: capture === k ? 'on' : '', role: 'radio', 'aria-checked': capture === k, onclick: () => { capture = k; draw(); } }, l)));
    draw();
    const v = await modal({ title: 'New recording', sub: 'Do the task as you normally would. Rest the cursor on each control before clicking. A small toolbar lets you pause, narrate, add a note or a reason, and stop.',
      body: h('div', { class: 'field-stack' },
        h('div', {}, h('label', { class: 'lab', for: 'nr-title', text: 'What are you recording?' }), title),
        h('div', {}, h('label', { class: 'lab', text: 'Screenshots' }), seg),
        h('label', { class: 'check' }, narrate, h('div', {}, h('b', { text: 'Narrate with the microphone' }), h('span', { text: 'Explain as you go; the speech is transcribed on this computer and attached to the steps.' }))),
        h('label', { class: 'check' }, typed, h('div', {}, h('b', { text: 'Record typed text' }), h('span', { text: 'Needed when the guide must say what to type. Password fields are never read.' })))),
      actions: [{ label: 'Cancel' }, { label: 'Start recording', cls: 'btn-record', value: () => ({ title: title.value, narrate: narrate.checked, recordText: typed.checked, capture }) }] });
    if (!v) return;
    if (!await guardDirty()) return;
    try { await call('startRecording', v); toast('run', 'Starting the recording…', 'The window hides while you record.', [], 3000); }
    catch (e) { toast('err', 'Could not start recording', e.message); }
  },
};
async function act(name) { closeMenus(); if (name !== 'new' && !S.cur) return; try { await ACTION[name](); } catch (e) { console.warn(e); } }

// ------------------------------------------------------------------ settings view
const SETTING_GROUPS = [
  { title: 'Recording', keys: {
    capture: ['Screenshots', 'What each screenshot shows.', ['window', 'screen', 'both']],
    recordText: ['Record typed text', 'Needed when the guide must say what to type. Passwords are never read.'],
    narrate: ['Microphone on at start', 'Narration can also be switched on from the toolbar.'],
    highlight: ['Outline the clicked control', 'Draws a box around the control in each screenshot.'],
    preClickScreenshots: ['Screenshot before the click', 'Shows the open menu as the user saw it, not the result.'],
    allScreens: ['Every monitor', 'With whole-screen screenshots: capture all monitors.'],
    maxScreenshots: ['Keep the newest screenshots', '0 keeps all of them.', 'number'] } },
  { title: 'Narration', keys: {
    transcriber: ['Transcription', 'Local is built in and keeps audio on this computer. Python uses faster-whisper, also on this computer. OpenAI sends the audio.', ['local', 'python', 'openai', 'none']],
    whisperModel: ['Local model', 'Larger is more accurate and slower. Downloaded once, on first use.', ['tiny', 'base', 'small', 'medium', 'large-v3']],
    python: ['Python', 'Only for Python transcription: a Python with faster-whisper installed. Empty uses python on PATH.', 'text'] } },
  { title: 'Screenshots', keys: {
    imageFormat: ['Format', 'JPEG is smaller; PNG is exact.', ['jpeg', 'png']],
    jpegQuality: ['JPEG quality', '1 to 100.', 'number'] } },
  { title: 'App', keys: {
    openGuideWhenDone: ['Open the guide after Stop', ''],
    showToolbar: ['Recording toolbar', 'The small floating bar while recording.'],
    useStudio: ['Use the Studio', 'Off brings back the classic library window (after a restart).'] } },
  { title: 'Storage', keys: {
    recordingsFolder: ['Recordings folder', 'Where new recordings are saved. %VARIABLES% work.', 'text'],
    libraryFile: ['Library file', 'The list of recordings shown here.', 'text'],
    session: ['Session', 'Run a second copy of the app side by side with a different one.', 'text'] } },
];

// Which AI does the work: a subscription through its command-line tool, or an API key. Choices here are
// saved at once, so switching is one click; the rest of the page keeps its Save button.
const AI_ENGINES = [
  { id: 'auto', name: 'Automatic', about: 'Uses the first one that is set up.' },
  { id: 'claude-code', name: 'Claude subscription', about: 'Through Claude Code on this PC. No API charges.', model: 'aiModel' },
  { id: 'codex', name: 'ChatGPT subscription', about: 'Through Codex on this PC. No API charges.', model: 'codexModel' },
  { id: 'claude-api', name: 'Claude API key', about: 'Billed per use to your Anthropic account.', model: 'aiModel', provider: 'anthropic', hint: 'sk-ant-…' },
  { id: 'openai-api', name: 'OpenAI API key', about: 'Billed per use to your OpenAI account. The key is also used if you choose OpenAI transcription.', model: 'openAiModel', provider: 'openai', hint: 'sk-…' },
];
const AI_MODELS = {
  aiModel: ['claude-opus-5-5', 'claude-sonnet-5-5', 'claude-haiku-5-5'],
  codexModel: [], openAiModel: ['gpt-6.3-astra', 'gpt-6.2-sol', 'gpt-6-luna'],
};
const aiName = id => AI_ENGINES.find(e => e.id === id)?.name || id;

function aiSettings(vals) {
  const box = h('section', { class: 'card', id: 'ai-settings' });
  let status = null, statusError = '', result = null, busy = false;
  const store = async values => {
    try { S.settings = await call('settings.set', { values }); Object.assign(vals, values); return true; }
    catch (e) { toast('err', 'Could not save the setting', e.message); return false; }
  };
  const refresh = async () => {
    try { status = await cli('ai'); statusError = ''; } catch (e) { statusError = e.message; }
    draw();
  };
  const saveKey = async (e, key) => {
    try { await call('ai.key', { provider: e.provider, key }); toast('ok', key ? 'Key saved' : 'Key removed', key ? 'Encrypted for your Windows account.' : '', [], 2500); result = null; await refresh(); }
    catch (err) { toast('err', 'Key not saved', err.message); }
  };
  const test = async () => {
    busy = true; result = null; draw();
    const engine = vals.aiEngine;
    try { const r = await cli('ai', 'test', '--engine', engine); result = { ok: true, text: `Working: ${aiName(r.engine)} answered in ${r.seconds} s (model: ${r.model}).` }; }
    catch (e) { result = { ok: false, text: e.message }; }
    busy = false; draw();
  };
  function details(e) {
    const rows = [];
    if (e.provider) {
      const inp = h('input', { class: 'input', type: 'password', placeholder: e.hint, autocomplete: 'off', spellcheck: 'false', 'aria-label': e.name });
      const go = () => inp.value.trim() && saveKey(e, inp.value.trim());
      inp.addEventListener('keydown', ev => { if (ev.key === 'Enter') { ev.preventDefault(); go(); } });
      const saved = status?.engines.find(x => x.engine === e.id)?.detail.startsWith('Key saved');
      rows.push(h('div', { class: 'ai-row' }, h('span', { text: 'API key' }), inp, h('button', { class: 'btn', onclick: go }, saved ? 'Replace' : 'Save key'),
        saved ? h('button', { class: 'btn', onclick: () => saveKey(e, null) }, 'Remove') : null));
    }
    if (e.model) {
      const list = 'models-' + e.model, was = vals[e.model] || '';
      const inp = h('input', { class: 'input', value: was, list, placeholder: e.model === 'codexModel' ? 'Codex default' : AI_MODELS[e.model][0], 'aria-label': 'Model', onchange: async ev => {
        const v = ev.target.value.trim() || (e.model === 'codexModel' ? null : AI_MODELS[e.model][0]);
        if (await store({ [e.model]: v })) { result = null; draw(); }
      } });
      rows.push(h('div', { class: 'ai-row' }, h('span', { text: 'Model' }), inp, h('datalist', { id: list }, ...AI_MODELS[e.model].map(m => h('option', { value: m })))));
    }
    rows.push(h('div', { class: 'ai-row' }, h('button', { class: 'btn', disabled: busy, onclick: test }, busy ? 'Testing…' : 'Test it'),
      result ? h('span', { class: 'ai-result ' + (result.ok ? 'ok' : 'bad'), role: 'status', text: result.text }) : null));
    return h('div', { class: 'ai-details' }, ...rows);
  }
  function draw() {
    const cur = vals.aiEngine || 'auto';
    box.replaceChildren(h('h2', { text: 'AI' }),
      h('p', { class: 'sub', text: 'Used by Enhance with AI. Step text and screenshots, with redacted areas hidden, are sent to the one you pick. Changes here save right away.' }),
      ...(statusError ? [h('div', { class: 'callout bad', text: statusError })] : []),
      h('div', { class: 'ai-list', role: 'radiogroup', 'aria-label': 'AI' }, ...AI_ENGINES.map(e => {
        const st = status?.engines.find(x => x.engine === e.id);
        const ready = e.id === 'auto' ? !!status?.auto : st?.ready;
        const detail = !status ? (statusError ? '' : 'Checking…') : e.id === 'auto' ? (status.auto ? 'Now: ' + aiName(status.auto) : 'Nothing is set up yet') : st?.detail;
        return h('div', { class: 'ai-item' + (cur === e.id ? ' on' : '') },
          h('label', {}, h('input', { type: 'radio', name: 'ai-engine', checked: cur === e.id, onchange: async () => { await store({ aiEngine: e.id }); result = null; draw(); $('#ai-settings input[type=radio]:checked')?.focus(); } }),
            h('div', { class: 'ai-text' }, h('b', { text: e.name }), h('span', { text: e.about })),
            detail ? h('span', { class: 'badge ' + (!status ? '' : ready ? 'ok' : ''), text: detail }) : null),
          cur === e.id ? details(e) : null);
      })));
  }
  draw(); refresh();
  return box;
}

async function showSettings() {
  if (!await guardDirty()) return;
  showView('settings');
  const root = $('#view-settings');
  root.replaceChildren(h('div', { class: 'settings-wrap' }, h('p', { class: 'muted', text: 'Loading…' })));
  let data;
  try { data = await call('settings.get'); S.settings = data; } catch (e) { root.replaceChildren(h('div', { class: 'settings-wrap' }, h('div', { class: 'callout bad', text: e.message }))); return; }
  const vals = data.values, changes = {};
  const saveBtn = h('button', { class: 'btn btn-primary', disabled: true, onclick: async () => {
    try { S.settings = await call('settings.set', { values: changes }); toast('ok', 'Settings saved', 'They apply to the next recording.', [], 2500); showSettings(); }
    catch (e) { toast('err', 'Could not save the settings', e.message); }
  } }, icon('save'), 'Save settings');
  const set = (k, v) => { changes[k] = v; saveBtn.disabled = false; };
  const control = (k, spec, v) => {
    const kind = Array.isArray(spec[2]) ? 'select' : spec[2] || (typeof v === 'boolean' ? 'bool' : typeof v === 'number' ? 'number' : 'text');
    if (kind === 'bool') {
      const inp = h('input', { type: 'checkbox', checked: !!v, 'aria-label': spec[0], onchange: e => set(k, e.target.checked) });
      return h('label', { class: 'switch' }, inp, h('span'));
    }
    if (kind === 'select') { const sel = h('select', { class: 'input', 'aria-label': spec[0], onchange: e => set(k, e.target.value) }, spec[2].map(o => h('option', { value: o, selected: o === v }, o))); return sel; }
    if (kind === 'number') return h('input', { class: 'input', type: 'number', value: v ?? 0, 'aria-label': spec[0], oninput: e => set(k, Number(e.target.value)) });
    return h('input', { class: 'input', value: v ?? '', 'aria-label': spec[0], oninput: e => set(k, e.target.value === '' && v == null ? null : e.target.value) });
  };
  const known = new Set([...SETTING_GROUPS.flatMap(g => Object.keys(g.keys)), 'aiEngine', 'aiModel', 'codexModel', 'openAiModel']);
  const others = Object.keys(vals).filter(k => !known.has(k));
  const groups = [...SETTING_GROUPS];
  if (others.length) groups.push({ title: 'More', keys: Object.fromEntries(others.map(k => [k, [k.replace(/([A-Z])/g, ' $1').replace(/^./, c => c.toUpperCase()), '']])) });
  const wrap = h('div', { class: 'settings-wrap' },
    h('div', { class: 'settings-head' }, h('div', { style: 'flex:1' }, h('h1', { text: 'Settings' }), h('p', { text: data.path + (data.exists ? '' : ' (not created yet: saving creates it)') })),
      h('button', { class: 'btn', onclick: () => call('settings.edit') }, 'Open the file'), saveBtn),
    data.error ? h('div', { class: 'callout bad', text: data.error }) : null,
    aiSettings(vals),
    ...groups.map(g => h('section', { class: 'card' }, h('h2', { text: g.title }),
      ...Object.entries(g.keys).filter(([k]) => k in vals).map(([k, spec]) => h('div', { class: 'set-row' },
        h('div', { class: 'lbl' }, h('b', { text: spec[0] }), spec[1] ? h('span', { text: spec[1] }) : null), control(k, spec, vals[k]))))));
  root.replaceChildren(wrap);
}

// ------------------------------------------------------------------ events from the host
function onEvent(m) {
  if (m.event === 'library-changed') loadLibrary();
  else if (m.event === 'show-settings') { if (S.view !== 'settings') showSettings(); }
  else if (m.event === 'status') {
    S.recording = !!m.recording;
    $('#rec-status').hidden = !m.recording;
    $('#rec-status-text').textContent = m.paused ? 'Paused' : 'Recording';
  } else if (m.event === 'busy') {
    if (m.busy && m.text) S.busyToast = toast('run', m.text, '', [], 0);
    else if (S.busyToast) { S.busyToast.remove(); S.busyToast = null; }
  }
}

// ------------------------------------------------------------------ menus and keys
function closeMenus() { $$('.menu').forEach(m => m.hidden = true); }
document.addEventListener('click', e => {
  const t = e.target.closest('[data-menu]');
  if (t) { const m = $('#menu-' + t.dataset.menu); const open = m.hidden; closeMenus(); m.hidden = !open; e.stopPropagation(); return; }
  const a = e.target.closest('[data-action]');
  if (a) { act(a.dataset.action); return; }
  if (!e.target.closest('.menu')) closeMenus();
});
document.addEventListener('keydown', e => {
  const typing = e.target.closest('input,textarea,select,[contenteditable]');
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') { e.preventDefault(); if (S.cur && S.view === 'editor') save(); return; }
  if ((e.ctrlKey || e.metaKey) && (e.key.toLowerCase() === 'k' || e.key.toLowerCase() === 'f')) { e.preventDefault(); $('#search').focus(); $('#search').select(); return; }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'n') { e.preventDefault(); act('new'); return; }
  if (e.key === 'Escape') { closeMenus(); if (S.sel) { S.sel = null; redrawAll(); } return; }
  if (typing) return;
  if ((e.key === 'Delete' || e.key === 'Backspace') && S.sel?.editor) { e.preventDefault(); S.sel.editor.deleteSel(); return; }
  const tools = { v: 'select', r: 'redact', b: 'box', a: 'arrow', t: 'label' };
  if (tools[e.key.toLowerCase()] && S.activeEditor && !e.ctrlKey && !e.altKey) S.activeEditor.setTool(tools[e.key.toLowerCase()]);
});
window.addEventListener('beforeunload', e => { if (S.dirty) e.preventDefault(); });

// ------------------------------------------------------------------ wiring
$('#btn-new').addEventListener('click', () => act('new'));
$('#btn-save').addEventListener('click', () => save());
$('#btn-guide').addEventListener('click', () => act('guide'));
$('#btn-watch').addEventListener('click', () => act('watch'));
$('#btn-enhance').addEventListener('click', () => act('enhance'));
$('#btn-refresh').addEventListener('click', () => loadLibrary());
$('#btn-settings').addEventListener('click', () => showSettings());
$('#btn-stop').addEventListener('click', () => call('stop'));
$('#rec-title').addEventListener('input', () => { S.cur.rec.title = $('#rec-title').value || null; touch(); });
$('#rec-title').addEventListener('keydown', e => { if (e.key === 'Enter') e.target.blur(); });
$$('.tab').forEach(b => b.addEventListener('click', () => setTab(b.dataset.tab)));
const search = $('#search');
search.addEventListener('input', () => { S.filter = search.value; renderLibrary(); if (!search.value) $('#search-hits').hidden = true; });
search.addEventListener('keydown', e => { if (e.key === 'Enter') deepSearch(search.value); if (e.key === 'Escape') { search.value = ''; S.filter = ''; renderLibrary(); $('#search-hits').hidden = true; search.blur(); } });

(async function start() {
  if (!host) { $('#empty-hint').textContent = 'Open this page from Step Recorder (steprec app).'; return; }
  call('settings.get').then(d => { S.settings = d; }).catch(() => { });
  call('status').then(st => onEvent({ event: 'status', ...st })).catch(() => { });
  await loadLibrary();
})();

// ------------------------------------------------------------------ self test (steprec app --studio-selftest <dir>)
window.addEventListener('error', e => { if (window.__selftesting) call('selftest.log', { text: 'error: ' + e.message + ' @' + e.lineno }); });
window.addEventListener('unhandledrejection', e => { if (window.__selftesting) call('selftest.log', { text: 'rejection: ' + (e.reason && e.reason.stack || e.reason) }); });
window.__selftest = async function () {
  window.__selftesting = true;
  call('selftest.log', { text: 'selftest started' });
  const shot = name => call('selftest.capture', { name });
  let ok = true;
  try {
    await sleep(400);
    if (!S.library.length) await loadLibrary();
    if (!S.library.length) throw new Error('the library is empty');
    await openRecording(S.library[0].path);
    await sleep(900);
    await shot('01-editor');
    const vids = S.cur.files.videos;
    if (!Array.isArray(vids) || $('#btn-watch').hidden !== !vids.length) throw new Error('Watch video does not match the videos in the folder');
    if (vids.length > 1) {
      $('#btn-watch').click();
      await sleep(300);
      if ($$('#modal-root .pick').length !== vids.length) throw new Error('Watch video does not list every video');
      await shot('01-watch-video');
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    }
    call('selftest.log', { text: 'videos: ' + vids.length });

    const r = S.cur.rec;
    const first = r.steps.find(x => x.screenshot && !isNote(x));
    r.summary = 'Chart six months of sales in Excel so the trend is easy to see.';
    r.parameters = [{ name: 'file_name', value: 'demo-sales.xlsx', description: 'The workbook to chart' }];
    r.mistakes = ['Selecting only the numbers, so the chart has no labels.'];
    first.why = 'The chart needs the header row to name the series.';
    first.decision = 'Use a line chart instead when the data is a trend over many months.';
    first.redactions = [{ x: 10, y: 10, w: 220, h: 40, reason: 'account name' }, { x: 300, y: 60, w: 160, h: 30, reason: 'email', suggested: true }];
    first.annotations = [{ type: 'box', x: 40, y: 120, w: 260, h: 90, text: 'Start here', color: '#ff7a00' }, { type: 'arrow', x: 520, y: 260, w: -180, h: -90, color: '#e5484d' }];
    const ok1 = await save();
    if (!ok1) throw new Error('save failed');
    await call('open', { path: S.cur.path }).then(back => {
      const b = back.recording.steps.find(x => x.number === first.number);
      if (b.why !== first.why || (b.redactions || []).length !== 2 || back.recording.summary !== r.summary) throw new Error('save round trip lost data');
    });
    await reload();
    await sleep(900);
    await shot('02-edited');
    // Narration: correcting words in the text also corrects the timed segments, each in its place.
    const said = S.cur.rec.steps.find(x => x.number === first.number), t0 = new Date(S.cur.rec.started).getTime();
    S.cur.rec.audioStarted = new Date(t0).toISOString();
    S.cur.rec.narration = ['Open any folder.', "That's the Budget Drive."].map((text, i) => ({ start: new Date(t0 + i * 2000).toISOString(), end: new Date(t0 + i * 2000 + 1500).toISOString(), text, step: said.number }));
    said.narration = "Open any folder. That's the Budget Drive.";
    if (!await save()) throw new Error('save failed');
    const type = (sel, v) => { const el = $(sel); el.value = v; el.dispatchEvent(new Event('input')); };
    const box = `.step[data-number="${first.number}"] .field.narration textarea`;
    const texts = () => S.cur.rec.narration.map(x => x.text).join('|');
    const expect = (v, segs) => { type(box, v); if (texts() !== segs) throw new Error('narration segments: ' + texts() + ' instead of ' + segs); };
    expect('', '|');
    expect('Open any folder. Now eject it safely.', 'Open any folder.|Now eject it safely.');
    expect("That's the Budget Drive.", "|That's the Budget Drive.");
    expect("Open any folder. That's the Butcher Drive.", "Open any folder.|That's the Butcher Drive.");
    $(box).scrollIntoView({ block: 'center' });
    await shot('02-narration');
    if (!await save()) throw new Error('save failed');
    await reload();
    if ($(box).value !== "Open any folder. That's the Butcher Drive." || texts() !== "Open any folder.|That's the Butcher Drive.") throw new Error('the narration edit was not saved');
    const vtt = await (await fetch(S.cur.base + 'narration.vtt')).text();
    if (!vtt.includes("00:00:02.000 --> 00:00:03.500\n[step 1] That's the Butcher Drive.") || vtt.includes('Budget')) throw new Error('narration.vtt was not updated');
    call('selftest.log', { text: 'narration edited' });
    const card = $$('.step').find(c => c.querySelector('.canvas'));
    card.scrollIntoView({ block: 'start' });
    $('#tab-steps').scrollTop -= 8;
    const g = card.querySelector('.shape[data-kind="annotations"]');
    if (g) g.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, clientX: g.getBoundingClientRect().left + 3, clientY: g.getBoundingClientRect().top + 3, pointerId: 1 }));
    await sleep(400);
    await shot('03-shot-editor');
    S.sel = null;
    setTab('overview'); $('#tab-overview').scrollTop = 0;
    await sleep(300);
    await shot('04-overview');
    setTab('steps');
    $('[data-menu="publish"]').click();
    await sleep(200);
    await shot('05-publish-menu');
    closeMenus();
    await showSettings();
    await sleep(400);
    await shot('06-settings');
    for (let i = 0; i < 60 && $('#ai-settings').textContent.includes('Checking'); i++) await sleep(500);
    const was = S.settings.values.aiEngine;
    for (const id of ['codex', 'openai-api', 'auto']) {
      $$('#ai-settings input[type=radio]')[AI_ENGINES.findIndex(e => e.id === id)].click();
      await sleep(500);
      if ((await call('settings.get')).values.aiEngine !== id) throw new Error('switching to ' + id + ' did not stick');
      await shot('06-ai-' + id);
    }
    // Saving and removing a key, unless this user already has one.
    if ((await cli('ai')).engines.find(e => e.engine === 'claude-api').detail === 'No key entered') {
      $$('#ai-settings input[type=radio]')[3].click();
      await sleep(500);
      $('#ai-settings input[type=password]').value = 'sk-ant-selftest-not-a-key-0000';
      const press = label => $$('#ai-settings button').find(b => b.textContent === label).click();
      const waitFor = async text => { for (let i = 0; i < 60 && !$('#ai-settings').textContent.includes(text); i++) await sleep(500); if (!$('#ai-settings').textContent.includes(text)) throw new Error('no "' + text + '" in the AI settings'); };
      press('Save key'); await waitFor('Key saved, ending in 0000');
      await shot('06-ai-key');
      press('Remove'); await waitFor('No key entered');
      call('selftest.log', { text: 'ai key saved and removed' });
    }
    await call('settings.set', { values: { aiEngine: was } });
    // Settings are written into the file in place (comments kept), then read back.
    await call('settings.set', { values: { jpegQuality: 77, useStudio: true } });
    const st = await call('settings.get');
    if (st.values.jpegQuality !== 77) throw new Error('settings.set did not stick');
    await call('settings.set', { values: { jpegQuality: 80 } });
    // A CLI command run as a child process.
    const gd = await cli('guide', S.cur.dir);
    if (!gd.guide) throw new Error('cli guide returned no path');
    call('selftest.log', { text: 'settings and cli ok: ' + gd.guide });
    act('new');
    await sleep(400);
    await shot('07-new-recording');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    const back = await call('open', { path: S.cur ? S.cur.path : S.library[0].path });
    if (!back.recording.steps.length) throw new Error('reopen failed');
  } catch (e) {
    ok = false;
    call('selftest.log', { text: 'FAILED: ' + (e.stack || e.message) });
    toast('err', 'Self test failed', e.message);
    await sleep(200);
    await shot('99-error');
  }
  call('selftest.done', { ok });
};
