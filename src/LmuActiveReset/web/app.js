/* LMU Active Reset - (c) 2026 anonymous developer. All rights reserved. Changing or re-using this code is not allowed - see LICENSE. */
/* LMU Active Reset - front end (plain JavaScript, no build step) */
(() => {
'use strict';

const TOKEN = document.querySelector('meta[name=token]').content;
const $ = (s, r = document) => r.querySelector(s);
const sleep = ms => new Promise(r => setTimeout(r, ms));

/* ------------------------------------------------------------------ DOM helpers */
const VALUE_PROPS = new Set(['value', 'checked', 'disabled', 'selected', 'indeterminate', 'hidden']);
function h(tag, props, ...kids) {
  const e = document.createElement(tag);
  if (props) for (const [k, v] of Object.entries(props)) {
    if (v === null || v === undefined || v === false) continue;
    if (k === 'class') e.className = v;
    else if (k === 'style' && typeof v === 'object') for (const [sk, sv] of Object.entries(v)) sk.startsWith('--') ? e.style.setProperty(sk, sv) : (e.style[sk] = sv);
    else if (k.startsWith('on') && typeof v === 'function') e.addEventListener(k.slice(2).toLowerCase(), v);
    else if (VALUE_PROPS.has(k)) e[k] = v;
    else e.setAttribute(k, v === true ? '' : v);
  }
  for (const kid of kids.flat(Infinity)) {
    if (kid === null || kid === undefined || kid === false) continue;
    e.append(kid.nodeType ? kid : document.createTextNode(String(kid)));
  }
  return e;
}
const ICONS = {
  gauge: '<path d="M12 14l4-4"/><path d="M3.34 19a10 10 0 1 1 17.32 0"/><circle cx="12" cy="14" r="1.5"/>',
  bars: '<line x1="6" y1="20" x2="6" y2="13"/><line x1="12" y1="20" x2="12" y2="4"/><line x1="18" y1="20" x2="18" y2="9"/>',
  palette: '<path d="M12 22a10 10 0 1 1 10-10c0 2.8-2.2 4-4 4h-2.2a1.8 1.8 0 0 0-1.3 3.1A1.8 1.8 0 0 1 12 22z"/><circle cx="7.5" cy="10.5" r="1.2"/><circle cx="12" cy="7" r="1.2"/><circle cx="16.5" cy="10.5" r="1.2"/>',
  table: '<rect x="3" y="4" width="18" height="16" rx="2"/><line x1="3" y1="10" x2="21" y2="10"/><line x1="3" y1="15" x2="21" y2="15"/><line x1="9" y1="10" x2="9" y2="20"/>',
  layers: '<polygon points="12 2 2 7 12 12 22 7 12 2"/><polyline points="2 17 12 22 22 17"/><polyline points="2 12 12 17 22 12"/>',
  flag: '<path d="M4 22V4"/><path d="M4 4h12l-2 4 2 4H4"/>',
  grid: '<rect x="3" y="3" width="7" height="18" rx="1.5"/><rect x="14" y="3" width="7" height="8" rx="1.5"/><rect x="14" y="14" width="7" height="7" rx="1.5"/>',
  arrow: '<line x1="5" y1="12" x2="19" y2="12"/><polyline points="12 5 19 12 12 19"/>',
  folder: '<path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/>',
  file: '<path d="M13 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><polyline points="13 2 13 9 20 9"/>',
  x: '<line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>',
  eye: '<path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>',
  eyeoff: '<path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24"/><line x1="1" y1="1" x2="23" y2="23"/>',
  refresh: '<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>',
  download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/>',
  external: '<path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/><polyline points="15 3 21 3 21 9"/><line x1="10" y1="14" x2="21" y2="3"/>',
  search: '<circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/>',
  undo: '<polyline points="1 4 1 10 7 10"/><path d="M3.51 15a9 9 0 1 0 2.13-9.36L1 10"/>',
  upload: '<polyline points="16 16 12 12 8 16"/><line x1="12" y1="12" x2="12" y2="21"/><path d="M20.39 18.39A5 5 0 0 0 18 9h-1.26A8 8 0 1 0 3 16.3"/>',
  sun: '<circle cx="12" cy="12" r="5"/><line x1="12" y1="1" x2="12" y2="3"/><line x1="12" y1="21" x2="12" y2="23"/><line x1="4.22" y1="4.22" x2="5.64" y2="5.64"/><line x1="18.36" y1="18.36" x2="19.78" y2="19.78"/><line x1="1" y1="12" x2="3" y2="12"/><line x1="21" y1="12" x2="23" y2="12"/><line x1="4.22" y1="19.78" x2="5.64" y2="18.36"/><line x1="18.36" y1="5.64" x2="19.78" y2="4.22"/>',
  moon: '<path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z"/>',
  up: '<line x1="12" y1="19" x2="12" y2="5"/><polyline points="5 12 12 5 19 12"/>',
  clock: '<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>',
  gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06A1.65 1.65 0 0 0 4.6 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06A1.65 1.65 0 0 0 9 4.6a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06A1.65 1.65 0 0 0 19.4 9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/>',
  home: '<path d="M3 10.5 12 3l9 7.5"/><path d="M5 9.5V21h14V9.5"/><path d="M10 21v-6h4v6"/>',
  monitor: '<rect x="2" y="4" width="20" height="13" rx="2"/><line x1="8" y1="21" x2="16" y2="21"/><line x1="12" y1="17" x2="12" y2="21"/>',
  bolt: '<polygon points="13 2 3 14 12 14 11 22 21 10 12 10 13 2"/>',
  check: '<polyline points="20 6 9 17 4 12"/>',
  copy: '<rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>',
  pip: '<rect x="2" y="4" width="20" height="16" rx="2"/><rect x="12" y="7" width="7" height="4.5" rx="1"/>',
  lock: '<rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
  play: '<polygon points="7 4 19 12 7 20 7 4"/>',
  chat: '<path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/>',
  rec: '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="4" fill="currentColor"/>',
  chart: '<polyline points="3 17 9 11 13 15 21 7"/><polyline points="15 7 21 7 21 13"/>',
  doc: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/>',
  scale: '<line x1="12" y1="3" x2="12" y2="21"/><line x1="7" y1="21" x2="17" y2="21"/><line x1="4" y1="7" x2="20" y2="7"/><path d="M4 7l-3 7a3.5 3.5 0 0 0 6 0z"/><path d="M20 7l-3 7a3.5 3.5 0 0 0 6 0z"/>',
  chev: '<polyline points="9 6 15 12 9 18"/>',
  back: '<polyline points="15 6 9 12 15 18"/>',
};
function ic(name) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'ic'); s.innerHTML = ICONS[name] || '';
  return s;
}
/* v0.22.8: redrawing a page keeps the scroll position of the lists in it (data-keep names a list; another name = another
   list, which starts at the top) */
const put = (el, ...kids) => {
  const at = {};
  el.querySelectorAll('[data-keep]').forEach(x => { if (x.scrollTop) at[x.dataset.keep] = x.scrollTop; });
  putKids(el, ...kids);
  if (Object.keys(at).length) el.querySelectorAll('[data-keep]').forEach(x => { if (at[x.dataset.keep]) x.scrollTop = at[x.dataset.keep]; });
  return el;
};
/* v0.22.8: while a mouse button is down nothing is redrawn - a button replaced between press and release got no click */
let mouseDown = false, mouseUpAt = 0;
const mouseUp = () => { if (mouseDown) { mouseDown = false; mouseUpAt = performance.now(); } };
document.addEventListener('pointerdown', () => { mouseDown = true; }, true);
for (const ev of ['pointerup', 'pointercancel', 'dragend']) window.addEventListener(ev, mouseUp, true);
window.addEventListener('blur', e => { if (e.target === window) mouseUp(); });
window.addEventListener('pointermove', e => { if (!e.buttons) mouseUp(); }, true);      // released outside the page or in a list
const mouseBusy = () => mouseDown || performance.now() - mouseUpAt < 40;      // (the click comes right after the release)
const putKids = (el, ...kids) => { el.replaceChildren(...kids.flat(Infinity).filter(k => k !== null && k !== undefined && k !== false)); return el; };
const ibtn = (cls, icon, text, onclick, extra) => withIcon(h('button', { class: cls, onclick, ...(extra || {}) }), icon, text);
const withIcon = (btn, icon, text) => { btn.replaceChildren(ic(icon), text ? h('span', null, text) : ''); return btn; };

/* ------------------------------------------------------------------ API */
async function api(path, body) {
  const opt = { headers: { 'X-Token': TOKEN } };
  if (body !== undefined) { opt.method = 'POST'; opt.headers['Content-Type'] = 'application/json'; opt.body = JSON.stringify(body); }
  const r = await fetch('/api/' + path, opt);
  let j = {};
  try { j = await r.json(); } catch (e) { /* empty */ }
  if (!r.ok) throw new Error(j.error || ('Request failed (' + r.status + ')'));
  return j;
}

/* ------------------------------------------------------------------ formatting */
const fmtBytes = n => n > 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB';
const fmtDate = t => t ? new Date(t * 1000).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : '';
function parseT(s) {
  s = String(s).trim();
  if (!s) return NaN;
  if (s.includes(':')) { const [m, r] = s.split(':'); return parseInt(m, 10) * 60 + parseFloat(r); }
  return parseFloat(s);
}
function fmtT(sec) {
  sec = Math.round(sec * 1000) / 1000;
  const m = Math.floor(sec / 60), r = sec - m * 60;
  return m + ':' + r.toFixed(3).padStart(6, '0');
}


/* ------------------------------------------------------------------ state */
let S = null;                     // app name, version and theme (api 'state'); everything about resets is in RS
const UI = { section: 'reset', tab: 'reset-home', resetTab: 'reset-home' };

async function refresh() {
  S = await api('state');
  renderChrome();
  renderUpdate(S.update);
}

/* ------------------------------------------------------------------ updates (GitHub releases) */
let updateHidden = '';                 // "Later" hides the card for that version until the app restarts
let updatePoll = null;
const fmtMB = n => (n / 1048576).toFixed(1) + ' MB';
/* release notes (GitHub Markdown, light): **bold** and `code`; the line about downloading the setup is left out */
function notesView(text) {
  const lines = String(text || '').replace(/\r/g, '').split('\n').filter(l => !/^\s*\*\*Install:\*\*/.test(l));
  while (lines.length && !lines[lines.length - 1].trim()) lines.pop();
  if (!lines.length) return 'No release notes.';
  return lines.map((l, i) => [l.split(/(\*\*[^*]+\*\*|`[^`]+`)/).map(part =>
    /^\*\*[^*]+\*\*$/.test(part) ? h('b', null, part.slice(2, -2)) : /^`[^`]+`$/.test(part) ? h('code', null, part.slice(1, -1)) : part),
    i < lines.length - 1 ? '\n' : '']);
}
function showNotes(u) {
  openModal('What\'s new in ' + u.version, h('div', { class: 'update-notes' }, notesView(u.notes)),
    [h('button', { class: 'btn primary', onclick: () => { $('#modal-root').replaceChildren(); installUpdate(); } }, ic('download'), 'Install update')]);
}
async function installUpdate() {
  try { renderUpdate(await api('update/install', {})); }
  catch (e) { toast(e.message, 'error'); }
}
async function pollUpdate() {
  try { const u = await api('update/state'); if (S) S.update = u; renderUpdate(u); } catch (e) { /* ignore */ }
}
function renderUpdate(u) {
  const bar = $('#updateBar');
  if (!bar || !u) return;
  const busy = u.status === 'downloading' || u.status === 'starting' || u.status === 'checking';
  clearTimeout(updatePoll);
  updatePoll = setTimeout(pollUpdate, busy ? 400 : 60000);
  if (UI.tab === 'reset-updates') renderUpdates();
  { const b = $('#updateBadge'); if (b) b.hidden = u.status !== 'available'; }
  const show = (u.status === 'available' && updateHidden !== u.version) || u.status === 'downloading' || u.status === 'starting';
  bar.hidden = !show;
  if (!show) return;
  const pct = u.size > 0 ? Math.min(100, Math.round(100 * u.done / u.size)) : 0;
  put(bar,
    h('div', { class: 'update-head' }, ic('download'), h('b', null, u.status === 'available' ? 'Update available' : 'Updating')),
    u.status === 'available' ? h('p', null, 'Version ', h('b', null, u.version), ' is ready to install (you have ', S.version, ').') : null,
    u.status === 'downloading' ? h('div', null, h('p', null, 'Downloading ' + u.version + '… ' + pct + ' %' + (u.size ? ' of ' + fmtMB(u.size) : '')),
      h('div', { class: 'update-progress' }, h('i', { style: { width: pct + '%' } }))) : null,
    u.status === 'starting' ? h('p', null, 'Starting the setup - the app closes and the new version starts by itself.') : null,
    u.error ? h('p', { class: 'update-error' }, u.error) : null,
    u.status === 'available' ? h('div', { class: 'update-btns' },
      h('button', { class: 'btn small', onclick: () => { updateHidden = u.version; renderUpdate(u); } }, 'Later'),
      h('button', { class: 'btn small', onclick: () => showNotes(u) }, 'What\'s new'),
      h('button', { class: 'btn small primary', onclick: installUpdate }, 'Install update')) : null);
}

/* ------------------------------------------------------------------ toasts / status */
function toast(msg, kind = '') {
  const t = h('div', { class: 'toast ' + kind }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), kind === 'error' ? 8000 : 4200);
}

/* ------------------------------------------------------------------ window chrome: theme, version, title */
/* accent colours: [dark, light, name] - the full sets are in style.css (data-accent) */
const ACCENTS = {
  cyan: ['#2ee6ff', '#00aef0', 'Cyan'], red: ['#ff3b4a', '#e11d2e', 'Red'], orange: ['#ff9a1f', '#f07800', 'Orange'],
  green: ['#2ef08a', '#10b860', 'Green'], pink: ['#ff4fb8', '#e6249a', 'Pink'],
};
async function setAccent(name, hex) {
  S.settings.accent = name;
  if (hex) S.settings.accent_custom = hex;
  renderChrome();
  try { await api('settings', hex ? { accent: name, accent_custom: hex } : { accent: name }); } catch (e) { /* ignore */ }
}
/* v0.20.1: a custom accent colour - the shades the page uses are worked out from the one colour (and the logo takes the
   preset colour nearest to it) */
function applyCustomAccent(hex) {
  const root = document.documentElement, st = root.style;
  const props = ['--accent', '--accent-2', '--accent-ink', '--accent-rgb', '--accent-text'];
  if (!hex || !/^#[0-9a-f]{6}$/i.test(hex)) { props.forEach(p => st.removeProperty(p)); delete root.dataset.logo; return; }
  const n = parseInt(hex.slice(1), 16), c = [(n >> 16) & 255, (n >> 8) & 255, n & 255];
  const mix = (to, t) => c.map(v => Math.round(v + (to - v) * t));
  const css = a => 'rgb(' + a.join(',') + ')';
  const lum = (0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2]) / 255;
  const light = root.dataset.theme === 'light';
  const main = light && lum > 0.62 ? mix(0, 0.3) : c;            // a very light colour is darkened on the light theme
  const ml = (0.2126 * main[0] + 0.7152 * main[1] + 0.0722 * main[2]) / 255;
  st.setProperty('--accent', css(main));
  st.setProperty('--accent-2', css(main.map(v => Math.round(v * 0.86))));
  st.setProperty('--accent-ink', ml > 0.5 ? '#0b0d10' : '#ffffff');
  st.setProperty('--accent-rgb', main.join(', '));
  st.setProperty('--accent-text', css(light ? mix(0, 0.38) : mix(255, 0.4)));
  // the logo: the preset nearest in hue (cyan is the standard logo)
  const [r, g, b] = c.map(v => v / 255), mx = Math.max(r, g, b), mn = Math.min(r, g, b);
  let hue = 0;
  if (mx !== mn) hue = (mx === r ? (g - b) / (mx - mn) + (g < b ? 6 : 0) : mx === g ? (b - r) / (mx - mn) + 2 : (r - g) / (mx - mn) + 4) * 60;
  const presets = [['', 190], ['red', 355], ['orange', 33], ['green', 148], ['pink', 323]];
  let best = presets[0], bd = 999;
  for (const p of presets) { const d = Math.min(Math.abs(hue - p[1]), 360 - Math.abs(hue - p[1])); if (d < bd) { bd = d; best = p; } }
  if (best[0]) root.dataset.logo = best[0]; else delete root.dataset.logo;
}
function renderChrome() {
  if (!S) return;
  document.documentElement.dataset.theme = S.settings.theme === 'light' ? 'light' : 'dark';
  const accent = ACCENTS[S.settings.accent] || S.settings.accent === 'custom' ? S.settings.accent : 'cyan';
  if (accent === 'cyan') delete document.documentElement.dataset.accent; else document.documentElement.dataset.accent = accent;
  applyCustomAccent(accent === 'custom' ? S.settings.accent_custom : null);
  try { localStorage.setItem('ar.theme', document.documentElement.dataset.theme); localStorage.setItem('ar.accent', accent); } catch (e) { /* ignore */ }
  $('#themeBtn').replaceChildren(ic(S.settings.theme === 'light' ? 'moon' : 'sun'));
  $('#versionChip').textContent = 'v' + S.version;
  document.title = S.app || 'LMU Active Reset';
  $('#versionChip').title = 'About ' + document.title;
  applyBackground();
}

/* ------------------------------------------------------------------ tabs */
function setTab(t) {
  UI.tab = t;
  if (t.startsWith('reset-')) UI.resetTab = t;
  document.querySelectorAll('.tab').forEach(b => b.classList.toggle('active', b.dataset.tab === t));
  document.querySelectorAll('.pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + t));
  if (S) renderPane(t);
  if (t === 'reset-log' && RS) resetRefresh();        // the whole practice log
}
function renderPane(t) {
  if (t === 'reset-telemetry') { renderTelemetryPage(); return; }   // needs nothing from the reset state
  if (t === 'reset-bop') { renderBop(); bopLoad(false); return; }
  if (t === 'reset-launch') { renderLaunch(); if (!LCH.data) launchLoad(false); return; }
  if (t === 'reset-updates') { renderUpdates(); return; }
  if (t === 'reset-settings') { if (!RS) resetRefresh(); renderSettingsGeneral(); return; }
  if (t.startsWith('reset-') && !RS) { resetRefresh(); return; }
  ({ 'reset-home': renderResetHome, 'reset-log': renderResetLog, 'reset-controls': renderResetControls, 'reset-restore': renderResetRestore,
     'reset-saved': renderResetSaved, 'reset-setup': renderResetSetup, 'reset-overlay': renderResetOverlay })[t]();
}

/* ------------------------------------------------------------------ the menu (v0.18.0: Updates and Settings are tabs at its bottom) */
const SECTIONS = { reset: { title: 'Active Reset', nav: '#resetTabs', first: () => UI.resetTab || 'reset-home' } };
function setSection(sec) {
  UI.section = 'reset';
  document.body.dataset.section = UI.section;
  fitZoom();
  $('#sectionTitle').textContent = SECTIONS.reset.title;
  rsSig = ''; resetRefresh();
  setTab(SECTIONS.reset.first());
  renderChrome();
}

/* ------------------------------------------------------------------ v0.20.0: backgrounds behind the pages
   Every background is drawn in code (no pictures): static ones once per window size, animated ones at most 30 times a
   second - and only while the window is visible. Animated backgrounds stand still while LMU runs (unless the user
   allows it) and when Windows asks for less motion, so they take nothing from the game. */
function rng(seed) { let a = seed >>> 0; return () => { a = (a + 0x6D2B79F5) >>> 0; let t = a; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
const hexRgb = hx => { const n = parseInt(/^#[0-9a-f]{6}$/i.test(hx || '') ? hx.slice(1) : '3b82f6', 16); return [(n >> 16) & 255, (n >> 8) & 255, n & 255]; };
const accentRgb = () => (getComputedStyle(document.documentElement).getPropertyValue('--accent-rgb') || '46, 230, 255').trim();
function vignette(c, w, hh, a) {
  const g = c.createRadialGradient(w / 2, hh / 2, Math.min(w, hh) * 0.25, w / 2, hh / 2, Math.max(w, hh) * 0.75);
  g.addColorStop(0, 'rgba(0,0,0,0)'); g.addColorStop(1, 'rgba(0,0,0,' + a + ')');
  c.fillStyle = g; c.fillRect(0, 0, w, hh);
}
const BGS = {
  carbon: { label: 'Carbon fibre', draw(c, w, hh) {
    const t = document.createElement('canvas'); t.width = t.height = 16;
    const p = t.getContext('2d');
    p.fillStyle = '#121315'; p.fillRect(0, 0, 16, 16);
    const cell = (x, y, horiz) => {
      const g = horiz ? p.createLinearGradient(x, y, x, y + 8) : p.createLinearGradient(x, y, x + 8, y);
      g.addColorStop(0, '#1b1c1f'); g.addColorStop(0.5, '#2c2e33'); g.addColorStop(1, '#17181a');
      p.fillStyle = g; p.fillRect(x + 0.5, y + 0.5, 7, 7);
    };
    cell(0, 0, true); cell(8, 8, true); cell(8, 0, false); cell(0, 8, false);
    c.fillStyle = c.createPattern(t, 'repeat'); c.fillRect(0, 0, w, hh);
    const sheen = c.createLinearGradient(0, 0, w, hh);
    sheen.addColorStop(0, 'rgba(255,255,255,0.05)'); sheen.addColorStop(0.45, 'rgba(255,255,255,0)'); sheen.addColorStop(1, 'rgba(255,255,255,0.03)');
    c.fillStyle = sheen; c.fillRect(0, 0, w, hh); vignette(c, w, hh, 0.55);
  } },
  aluminium: { label: 'Brushed aluminium', draw(c, w, hh) {
    const g = c.createLinearGradient(0, 0, 0, hh);
    g.addColorStop(0, '#41464d'); g.addColorStop(0.5, '#2b2f34'); g.addColorStop(1, '#383c42');
    c.fillStyle = g; c.fillRect(0, 0, w, hh);
    const r = rng(7);
    for (let i = 0; i < hh * 1.6; i++) {
      const y = r() * hh, a = r() * 0.07;
      c.fillStyle = (r() < 0.5 ? 'rgba(255,255,255,' : 'rgba(0,0,0,') + a + ')';
      c.fillRect(r() * w * 0.3 - w * 0.2, y, w * (0.6 + r()), 1);
    }
    const sh = c.createLinearGradient(0, 0, w, 0);
    sh.addColorStop(0, 'rgba(255,255,255,0)'); sh.addColorStop(0.35, 'rgba(255,255,255,0.07)'); sh.addColorStop(0.6, 'rgba(255,255,255,0)');
    c.fillStyle = sh; c.fillRect(0, 0, w, hh); vignette(c, w, hh, 0.45);
  } },
  asphalt: { label: 'Asphalt', draw(c, w, hh) {
    c.fillStyle = '#1c1d20'; c.fillRect(0, 0, w, hh);
    const r = rng(11);
    for (let i = 0; i < 18; i++) {
      const x = r() * w, y = r() * hh, rad = 80 + r() * 260, g = c.createRadialGradient(x, y, 0, x, y, rad);
      const v = r() < 0.5 ? '255,255,255' : '0,0,0';
      g.addColorStop(0, 'rgba(' + v + ',0.05)'); g.addColorStop(1, 'rgba(' + v + ',0)');
      c.fillStyle = g; c.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    }
    const n = Math.round(w * hh / 14);
    for (let i = 0; i < n; i++) {
      const l = r(), s = r() < 0.92 ? 1 : 2;
      c.fillStyle = l < 0.5 ? 'rgba(0,0,0,' + (0.2 + l * 0.4) + ')' : 'rgba(' + (150 + l * 60 | 0) + ',' + (150 + l * 60 | 0) + ',' + (155 + l * 60 | 0) + ',' + (0.08 + (l - 0.5) * 0.3) + ')';
      c.fillRect(r() * w, r() * hh, s, s);
    }
    vignette(c, w, hh, 0.5);
  } },
  wood: { label: 'Dark wood', draw(c, w, hh) {
    const r = rng(23), pw = 150;
    for (let x = 0, k = 0; x < w; x += pw, k++) {
      const base = [52 + r() * 14, 33 + r() * 9, 22 + r() * 7];
      c.fillStyle = 'rgb(' + base.map(v => v | 0).join(',') + ')'; c.fillRect(x, 0, pw, hh);
      for (let i = 0; i < 46; i++) {
        const gx = x + r() * pw, amp = 2 + r() * 7, f = 0.004 + r() * 0.01, ph = r() * 6.28, a = 0.06 + r() * 0.12;
        c.strokeStyle = r() < 0.6 ? 'rgba(20,11,6,' + a + ')' : 'rgba(120,80,50,' + a * 0.7 + ')';
        c.lineWidth = 0.6 + r() * 1.6; c.beginPath();
        for (let y = 0; y <= hh; y += 8) { const xx = gx + Math.sin(y * f + ph) * amp + Math.sin(y * f * 3.1 + ph) * amp * 0.3; y ? c.lineTo(xx, y) : c.moveTo(xx, y); }
        c.stroke();
      }
      if (r() < 0.5) {      // a knot now and then
        const kx = x + 30 + r() * (pw - 60), ky = r() * hh;
        for (let j = 6; j > 0; j--) { c.strokeStyle = 'rgba(25,13,7,0.25)'; c.lineWidth = 1; c.beginPath(); c.ellipse(kx, ky, j * 3, j * 7, 0, 0, 6.29); c.stroke(); }
      }
      c.fillStyle = 'rgba(0,0,0,0.55)'; c.fillRect(x, 0, 2, hh);
      c.fillStyle = 'rgba(255,255,255,0.04)'; c.fillRect(x + 2, 0, 1, hh);
    }
    vignette(c, w, hh, 0.55);
  } },
  space: { label: 'Space', draw(c, w, hh) {
    const g = c.createLinearGradient(0, 0, w, hh);
    g.addColorStop(0, '#04050b'); g.addColorStop(1, '#0a0f20');
    c.fillStyle = g; c.fillRect(0, 0, w, hh);
    const r = rng(5);
    const neb = [[0.72, 0.25, '120,60,200'], [0.85, 0.55, '40,90,210'], [0.25, 0.8, '200,50,140'], [0.55, 0.4, '40,160,200']];
    c.globalCompositeOperation = 'lighter';
    for (const [fx, fy, col] of neb) for (let i = 0; i < 6; i++) {
      const x = w * fx + (r() - 0.5) * w * 0.25, y = hh * fy + (r() - 0.5) * hh * 0.25, rad = Math.max(w, hh) * (0.12 + r() * 0.18);
      const ng = c.createRadialGradient(x, y, 0, x, y, rad);
      ng.addColorStop(0, 'rgba(' + col + ',0.10)'); ng.addColorStop(1, 'rgba(' + col + ',0)');
      c.fillStyle = ng; c.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    }
    c.globalCompositeOperation = 'source-over';
    const n = Math.round(w * hh / 1800);
    for (let i = 0; i < n; i++) {
      const x = r() * w, y = r() * hh, s = r(), a = 0.3 + r() * 0.7;
      c.fillStyle = 'rgba(255,255,255,' + a + ')';
      c.beginPath(); c.arc(x, y, s < 0.97 ? 0.4 + s * 0.7 : 1.6, 0, 6.29); c.fill();
      if (s > 0.985) { const sg = c.createRadialGradient(x, y, 0, x, y, 8); sg.addColorStop(0, 'rgba(200,220,255,0.35)'); sg.addColorStop(1, 'rgba(200,220,255,0)'); c.fillStyle = sg; c.fillRect(x - 8, y - 8, 16, 16); }
    }
  } },
  // a gamer-keyboard RGB wave: the colours run across the window from left to right (rainbow, or one colour pulsing)
  waves: { label: 'RGB wave', animated: true, scale: 0.25, draw(c, w, hh, t) {
    const colour = S && S.settings.wave_color || 'rainbow';
    c.fillStyle = '#05060a'; c.fillRect(0, 0, w, hh);
    const g = c.createLinearGradient(0, hh * 0.15, w, hh * 0.85);       // slightly diagonal, like across a keyboard
    const shift = (t * 0.00006) % 1;
    if (colour === 'rainbow') {
      for (let i = 0; i <= 12; i++) g.addColorStop(i / 12, 'hsla(' + Math.round((i / 12 - shift) * 360 + 3600) % 360 + ',95%,55%,0.55)');
    } else {
      const [R, G, B] = hexRgb(colour);
      for (let i = 0; i <= 24; i++) {
        const a = 0.08 + 0.5 * Math.pow(0.5 + 0.5 * Math.cos(((i / 24) * 2 - shift * 2) * Math.PI * 2), 2);
        g.addColorStop(i / 24, 'rgba(' + R + ',' + G + ',' + B + ',' + a.toFixed(3) + ')');
      }
    }
    c.fillStyle = g; c.fillRect(0, 0, w, hh);
    const v = c.createLinearGradient(0, 0, 0, hh);      // darker at the top, brightest along the bottom edge
    v.addColorStop(0, 'rgba(5,6,10,0.75)'); v.addColorStop(0.55, 'rgba(5,6,10,0.25)'); v.addColorStop(1, 'rgba(5,6,10,0)');
    c.fillStyle = v; c.fillRect(0, 0, w, hh);
  } },
  stars: { label: 'Drifting stars', animated: true, init(w, hh) {
    const r = rng(3), n = Math.round(w * hh / 2600);
    return { s: Array.from({ length: n }, () => ({ x: r() * w, y: r() * hh, z: 0.2 + r() * 0.8, p: r() * 6.28 })) };
  }, draw(c, w, hh, t, st) {
    c.fillStyle = '#04060c'; c.fillRect(0, 0, w, hh);
    const g = c.createRadialGradient(w * 0.75, hh * 0.2, 0, w * 0.75, hh * 0.2, Math.max(w, hh) * 0.6);
    g.addColorStop(0, 'rgba(60,70,140,0.16)'); g.addColorStop(1, 'rgba(0,0,0,0)'); c.fillStyle = g; c.fillRect(0, 0, w, hh);
    for (const s of st.s) {
      const x = ((s.x - t * 0.006 * s.z) % w + w) % w;
      const tw = 0.55 + 0.45 * Math.sin(t * 0.0015 * s.z + s.p);
      c.fillStyle = 'rgba(255,255,255,' + (0.25 + 0.6 * s.z * tw) + ')';
      c.fillRect(x, s.y, s.z > 0.85 ? 2 : 1, s.z > 0.85 ? 2 : 1);
    }
  } },
  aurora: { label: 'Aurora', animated: true, scale: 0.35, draw(c, w, hh, t) {
    c.fillStyle = '#030712'; c.fillRect(0, 0, w, hh);
    c.globalCompositeOperation = 'lighter';
    const bands = [['46,240,170', 0.30, 0.00011], ['60,140,255', 0.42, 0.00008], ['170,80,255', 0.36, 0.00013]];
    bands.forEach(([col, fy, sp], k) => {
      for (let x = 0; x <= w; x += 5) {
        const y = hh * fy + Math.sin(x / w * 5 + t * sp * 6.283 + k * 2) * hh * 0.08 + Math.sin(x / w * 11 - t * sp * 4) * hh * 0.03;
        const hgt = hh * (0.18 + 0.1 * Math.sin(x / w * 7 + t * sp * 5 + k));
        const g = c.createLinearGradient(0, y - hgt, 0, y + hgt * 0.3);
        g.addColorStop(0, 'rgba(' + col + ',0)'); g.addColorStop(0.75, 'rgba(' + col + ',0.30)'); g.addColorStop(1, 'rgba(' + col + ',0)');
        c.fillStyle = g; c.fillRect(x, y - hgt, 5, hgt * 1.3);
      }
    });
    c.globalCompositeOperation = 'source-over';
  } },
  racingline: { label: 'Racing line', animated: true, init(w, hh) {
    // an imagined circuit (no real track): a closed curve from a few harmonics
    const pts = [], cx = w * 0.58, cy = hh * 0.52, rx = Math.min(w * 0.36, hh * 0.62), ry = hh * 0.36;
    for (let i = 0; i <= 720; i++) {
      const a = i / 720 * 6.2832;
      const rr = 1 + 0.18 * Math.sin(3 * a + 0.6) + 0.08 * Math.sin(5 * a + 1.9) + 0.05 * Math.cos(7 * a);
      pts.push([cx + Math.cos(a) * rx * rr, cy + Math.sin(a) * ry * rr * (1 + 0.12 * Math.cos(2 * a))]);
    }
    return { pts };
  }, draw(c, w, hh, t, st) {
    c.fillStyle = '#06080c'; c.fillRect(0, 0, w, hh);
    const acc = accentRgb(), P = st.pts, n = P.length - 1;
    c.lineJoin = 'round'; c.lineCap = 'round';
    c.strokeStyle = 'rgba(255,255,255,0.07)'; c.lineWidth = 14; c.beginPath(); P.forEach(([x, y], i) => i ? c.lineTo(x, y) : c.moveTo(x, y)); c.stroke();
    c.strokeStyle = 'rgba(255,255,255,0.10)'; c.lineWidth = 1; c.stroke();
    const head = Math.floor(t * 0.012) % n, trail = 110;
    for (let k = trail; k > 0; k--) {
      const i0 = (head - k + n) % n, i1 = (i0 + 1) % n, a = (1 - k / trail);
      c.strokeStyle = 'rgba(' + acc + ',' + (a * 0.55) + ')'; c.lineWidth = 3;
      c.beginPath(); c.moveTo(P[i0][0], P[i0][1]); c.lineTo(P[i1][0], P[i1][1]); c.stroke();
    }
    const [hx, hy] = P[head];
    const g = c.createRadialGradient(hx, hy, 0, hx, hy, 26); g.addColorStop(0, 'rgba(' + acc + ',0.55)'); g.addColorStop(1, 'rgba(' + acc + ',0)');
    c.fillStyle = g; c.fillRect(hx - 26, hy - 26, 52, 52);
    c.fillStyle = 'rgb(' + acc + ')'; c.beginPath(); c.arc(hx, hy, 3.5, 0, 6.29); c.fill();
  } },
  rain: { label: 'Rain on glass', animated: true, init(w, hh) {
    const r = rng(17);
    const bokeh = Array.from({ length: 26 }, () => ({ x: r() * w, y: r() * hh, r: 30 + r() * 90, c: ['255,170,60', '80,150,255', '255,80,90', '200,200,220'][r() * 4 | 0], a: 0.10 + r() * 0.14 }));
    const drops = Array.from({ length: Math.round(w * hh / 9000) }, () => ({ x: r() * w, y: r() * hh, r: 1 + r() * 3.2, v: 0, wait: r() * 8000 }));
    return { bokeh, drops, r, last: 0 };
  }, draw(c, w, hh, t, st) {
    c.fillStyle = '#080a0f'; c.fillRect(0, 0, w, hh);
    for (const b of st.bokeh) { const g = c.createRadialGradient(b.x, b.y, 0, b.x, b.y, b.r); g.addColorStop(0, 'rgba(' + b.c + ',' + b.a + ')'); g.addColorStop(1, 'rgba(' + b.c + ',0)'); c.fillStyle = g; c.fillRect(b.x - b.r, b.y - b.r, b.r * 2, b.r * 2); }
    const dt = st.last ? Math.min(100, t - st.last) : 16; st.last = t;
    for (const d of st.drops) {
      if (d.wait > 0) d.wait -= dt;
      else if (d.r > 2.4) { d.v = Math.min(0.12, d.v + 0.0004 * dt); d.y += d.v * dt; if (d.y > hh + 10) { d.y = -10; d.x = st.r() * w; d.v = 0; d.wait = st.r() * 9000; } }
      else d.wait = 2000 + st.r() * 6000;
      if (d.v > 0.02) { c.strokeStyle = 'rgba(200,215,235,0.07)'; c.lineWidth = d.r * 0.9; c.beginPath(); c.moveTo(d.x, d.y - 40); c.lineTo(d.x, d.y); c.stroke(); }
      c.fillStyle = 'rgba(210,225,245,0.28)'; c.beginPath(); c.arc(d.x, d.y, d.r, 0, 6.29); c.fill();
      c.fillStyle = 'rgba(255,255,255,0.35)'; c.beginPath(); c.arc(d.x - d.r * 0.3, d.y - d.r * 0.35, d.r * 0.3, 0, 6.29); c.fill();
    }
  } },
};
// v0.20.1: an accent colour that goes with each background (Settings → Match the background); the RGB wave uses its colour
const BG_ACCENT = { carbon: '#cbd5e1', aluminium: '#7dd3fc', asphalt: '#facc15', wood: '#e0a060', space: '#a78bfa', waves: 'wave', stars: '#93c5fd',
  aurora: '#34d399', rain: '#60a5fa' };
const BG_ORDER = ['none', 'carbon', 'aluminium', 'asphalt', 'wood', 'space', 'waves', 'stars', 'aurora', 'racingline', 'rain'];
const WAVE_COLOURS = ['rainbow', '#3b82f6', '#22d3ee', '#a855f7', '#ec4899', '#ef4444', '#f97316', '#22c55e', '#e5e7eb'];
const BGR = { name: 'none', raf: 0, st: null, w: 0, h: 0, lastDraw: 0, t0: performance.now() };
const reduceMotion = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : { matches: false, addEventListener() {} };
function bgMoving() {
  const b = BGS[BGR.name];
  if (!b || !b.animated || document.hidden || reduceMotion.matches) return false;
  return !!(S && S.settings.bg_motion_with_lmu) || !(RS && RS.game && RS.game.running);
}
function bgFrame(now) {
  BGR.raf = 0;
  const b = BGS[BGR.name], cv = $('#bgCanvas');
  if (!b || !cv) return;
  if (now - BGR.lastDraw >= 33 || !BGR.lastDraw) {            // at most 30 frames a second
    BGR.lastDraw = now;
    b.draw(cv.getContext('2d'), BGR.w, BGR.h, now - BGR.t0, BGR.st);
  }
  if (bgMoving()) BGR.raf = requestAnimationFrame(bgFrame);
}
function bgResize() {
  const b = BGS[BGR.name], cv = $('#bgCanvas'), host = $('#bg');
  if (!b || !cv || !host) return;
  const sc = b.scale || 1, r = host.getBoundingClientRect();
  BGR.w = Math.max(1, Math.round(r.width * sc)); BGR.h = Math.max(1, Math.round(r.height * sc));
  cv.width = BGR.w; cv.height = BGR.h;
  BGR.st = b.init ? b.init(BGR.w, BGR.h) : null;
  BGR.lastDraw = 0;
  cancelAnimationFrame(BGR.raf); BGR.raf = 0;
  bgFrame(performance.now());
}
/* called whenever the settings or LMU's state change: picks the background and starts or stops its motion */
function applyBackground() {
  const name = S && BGS[S.settings.background] ? S.settings.background : 'none';
  document.body.classList.toggle('has-bg', name !== 'none');
  document.body.classList.toggle('bg-static', name !== 'none' && !BGS[name].animated);
  document.documentElement.style.setProperty('--bg-dim', String(S ? S.settings.bg_dim ?? 0.35 : 0.35));
  if (name !== BGR.name) { BGR.name = name; if (name !== 'none') requestAnimationFrame(bgResize); else { cancelAnimationFrame(BGR.raf); BGR.raf = 0; } return; }
  if (name !== 'none' && !BGR.raf && bgMoving()) BGR.raf = requestAnimationFrame(bgFrame);
}
window.addEventListener('resize', () => { clearTimeout(bgResize.t); bgResize.t = setTimeout(() => { if (BGR.name !== 'none') bgResize(); }, 150); });
document.addEventListener('visibilitychange', applyBackground);
reduceMotion.addEventListener && reduceMotion.addEventListener('change', applyBackground);
/* a small still picture of a background (Settings) */
function bgPreview(name, canvas) {
  const b = BGS[name]; if (!b) return;
  const w = canvas.width = 236, hh = canvas.height = 148;
  const c = canvas.getContext('2d');
  b.draw(c, w, hh, 52000, b.init ? b.init(w, hh) : null);
}
async function setBg(patch) {
  Object.assign(S.settings, patch);
  applyBackground();
  if (patch.background || patch.wave_color) { if (BGR.name !== 'none') bgResize(); }
  try { await api('settings', patch); } catch (e) { /* ignore */ }
}

/* ------------------------------------------------------------------ settings */
function renderSettingsGeneral() {
  const theme = S.settings.theme === 'light' ? 'light' : 'dark';
  let splashOn = true;
  try { splashOn = localStorage.getItem('ar.splash') !== 'off'; } catch (e) { /* ignore */ }
  const set = RS ? RS.settings : null;
  const pane = $('#pane-reset-settings');
  if (!pane || !S) return;
  if (document.activeElement && document.activeElement.classList.contains('bg-range')) return;     // don't disturb dragging the slider
  const seg = (value, label, icon) => h('button', { class: 'seg' + (theme === value ? ' active' : ''), role: 'radio', 'aria-checked': String(theme === value), onclick: () => {
    if (theme !== value) $('#themeBtn').click();
    setTimeout(renderSettingsGeneral, 30);
  } }, ic(icon), label);
  const keep = pane.scrollTop;
  const bgName = BGS[S.settings.background] ? S.settings.background : 'none';
  const animated = !!(BGS[bgName] && BGS[bgName].animated);
  const tiles = BG_ORDER.map(name => {
    const b = BGS[name];
    const cv = b ? h('canvas', { width: 236, height: 148 }) : null;
    if (cv) requestAnimationFrame(() => bgPreview(name, cv));
    return h('button', { class: 'bg-tile' + (bgName === name ? ' active' : ''), role: 'radio', 'aria-checked': String(bgName === name), 'aria-label': b ? b.label : 'Plain',
      onclick: () => { if (bgName !== name) setBg({ background: name }).then(renderSettingsGeneral); } },
      cv || h('i', { class: 'none-fill' }), b && b.animated ? h('em', null, 'MOVES') : null, h('span', null, b ? b.label : 'Plain'));
  });
  const wc = S.settings.wave_color || 'rainbow';
  const dim = h('b', null, Math.round((S.settings.bg_dim ?? 0.35) * 100) + '%');
  put(pane,
    pageHead('Settings', 'Settings for the whole app. The Active Reset options are on their own pages.'),
    h('div', { class: 'grid2' },
      h('section', { class: 'card' },
        cardTitle('Appearance'),
        h('div', { class: 'set-rows' },
          setRow('Theme', { control: h('div', { class: 'seg-row', role: 'radiogroup', 'aria-label': 'Theme' }, seg('dark', 'Dark', 'moon'), seg('light', 'Light', 'sun')) }),
          setRow('Accent colour', { control: h('div', { class: 'swatches', role: 'radiogroup', 'aria-label': 'Accent colour', style: { margin: 0 } },
            Object.entries(ACCENTS).map(([k, [dk, lt, label]]) => {
              const on = (S.settings.accent || 'cyan') === k;
              return h('button', { class: 'swatch' + (on ? ' active' : ''), role: 'radio', 'aria-checked': String(on), 'aria-label': label,
                style: '--sw: ' + (theme === 'light' ? lt : dk), title: label + ' accent',
                onclick: () => { if (!on) setAccent(k).then(renderSettingsGeneral); } }, h('i'));
            }),
            h('label', { class: 'swatch custom-swatch' + (S.settings.accent === 'custom' ? ' active' : ''), title: 'Your own colour',
              style: '--sw: ' + (S.settings.accent_custom || '#8b5cf6') },
              h('i'), h('input', { type: 'color', value: S.settings.accent_custom || '#8b5cf6', 'aria-label': 'Your own accent colour',
                oninput: e => { S.settings.accent = 'custom'; S.settings.accent_custom = e.target.value; renderChrome(); },
                onchange: e => setAccent('custom', e.target.value).then(renderSettingsGeneral) }))) }),
          BG_ACCENT[bgName] && !(bgName === 'waves' && (S.settings.wave_color || 'rainbow') === 'rainbow') ? (() => {
            const hx = bgName === 'waves' ? S.settings.wave_color : BG_ACCENT[bgName];
            const on = S.settings.accent === 'custom' && (S.settings.accent_custom || '').toLowerCase() === hx.toLowerCase();
            return setRow('Match the background', { hint: on ? 'The accent colour matches ' + BGS[bgName].label.toLowerCase() + '.' : 'An accent colour that goes with ' + BGS[bgName].label.toLowerCase() + '.',
              control: h('button', { class: 'btn small', disabled: on, onclick: () => setAccent('custom', hx).then(renderSettingsGeneral) },
                h('i', { class: 'dot-sw', style: { background: hx } }), on ? 'In use' : 'Use this colour') });
          })() : null,
          setRow('Show the start animation', { hint: 'The logo when the app opens.', checked: splashOn,
            onchange: v => { try { localStorage.setItem('ar.splash', v ? 'on' : 'off'); } catch (er) { /* ignore */ } } })),
        h('p', { class: 'hint' }, 'Updates and the version history are on the Updates page.')),
      h('section', { class: 'card' },
        cardTitle('Le Mans Ultimate folder', set ? h('span', { class: 'rs-pill ' + (set.lmu_folder_ok ? 'ok' : 'warn') }, set.lmu_folder_ok ? 'Found' : 'Not found') : null),
        h('div', { class: 'rs-path' }, set ? (set.lmu_folder || 'Not found yet.') : '…'),
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn small', onclick: async () => { await resetApi('reset/detect', {}); renderSettingsGeneral(); } }, ic('search'), 'Find automatically'),
          h('button', { class: 'btn small', onclick: () => chooseLmuFolder().then(renderSettingsGeneral) }, ic('folder'), 'Choose folder…')),
        h('p', { class: 'hint' }, 'Used by Open LMU without EAC and by Active Reset.')),
      h('section', { class: 'card span2' },
        cardTitle('Background'),
        h('div', { class: 'bg-tiles', role: 'radiogroup', 'aria-label': 'Background' }, tiles),
        bgName === 'waves' ? setRow('Wave colours', { control: h('div', { class: 'wave-colours', role: 'radiogroup', 'aria-label': 'Wave colour' },
          WAVE_COLOURS.map(c => h('button', { class: c === wc ? 'on' : '', role: 'radio', 'aria-checked': String(c === wc), 'aria-label': c === 'rainbow' ? 'Rainbow' : c, title: c === 'rainbow' ? 'Rainbow' : '',
            style: { '--c': c === 'rainbow' ? 'conic-gradient(red, yellow, lime, cyan, blue, magenta, red)' : c },
            onclick: () => setBg({ wave_color: c }).then(renderSettingsGeneral) })),
          h('input', { type: 'color', value: wc === 'rainbow' ? '#3b82f6' : wc, 'aria-label': 'Any colour', title: 'Any colour', onchange: e => setBg({ wave_color: e.target.value }).then(renderSettingsGeneral) })) }) : null,
        bgName !== 'none' ? h('label', { class: 'range-row' }, h('span', { class: 'set-title' }, 'Dim the background'),
          h('input', { type: 'range', class: 'bg-range', min: 0, max: 0.85, step: 0.05, value: S.settings.bg_dim ?? 0.35, 'aria-label': 'Dim the background',
            oninput: e => { const v = parseFloat(e.target.value); dim.textContent = Math.round(v * 100) + '%'; S.settings.bg_dim = v; applyBackground(); },
            onchange: e => { e.target.blur(); setBg({ bg_dim: parseFloat(e.target.value) }); } }), dim) : null,
        animated ? setRow('Keep it moving while LMU is running', {
          hint: 'Off (recommended): the background stands still while LMU runs, so it takes nothing from the game.',
          info: 'Animated backgrounds use a little graphics card time. While Le Mans Ultimate runs they stand still unless this is on. They also stand still while the window is hidden and when Windows is set to show fewer animations.',
          checked: !!S.settings.bg_motion_with_lmu, onchange: v => setBg({ bg_motion_with_lmu: v }) }) : null),
      h('section', { class: 'card' },
        cardTitle('Help & support'),
        h('p', { style: { margin: 0, lineHeight: 1.55 } }, 'Something not working? Press ', h('b', null, 'Copy log'), ' and send it to whoever helps you. It contains the app ',
          'and Windows version, the Active Reset status and the latest log lines - your Windows user name is left out.'),
        h('div', { class: 'rs-actions' }, supportButton(),
          h('button', { class: 'btn', onclick: () => api('support/reveal', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Show log file'))),
      aboutCard()));
  pane.scrollTop = keep;
}

function updateText(u) {
  if (!u) return '';
  if (u.status === 'checking') return 'Checking for updates…';
  if (u.status === 'available') return 'Version ' + u.version + ' is available.';
  if (u.status === 'current') return 'You have the latest version.';
  if (u.status === 'downloading' || u.status === 'starting') return 'Installing version ' + u.version + '…';
  if (u.status === 'error') return u.error;
  return '';
}

const DISCLAIMER = () => (S.app || 'LMU Active Reset') + ' is a fan-made tool. It is not affiliated with, endorsed by or sponsored by Motorsport Games, ' +
  'Studio 397, Le Mans Ultimate, the ACO or the FIA World Endurance Championship. All trademarks belong to their owners.';
const CREDITS = 'Active Reset uses the reset module of Sector by illandiii and, on other LMU builds, the reset engine of Inactive Reset by Kyraws (both MIT licence).';

/* the About card at the bottom of the Settings page */
function aboutCard() {
  return h('section', { class: 'card about-card' },
    h('div', { class: 'about' },
      h('img', { src: '/logo.png', alt: '', class: 'about-logo' }),
      h('div', null,
        h('h3', null, S.app || 'LMU Active Reset'),
        h('p', { class: 'muted' }, 'Version ' + S.version + ' · Active Reset for Le Mans Ultimate.'),
        h('p', null, CREDITS),
        h('div', { class: 'about-btns' },
          h('button', { class: 'btn', onclick: () => $('#versionChip').click() }, ic('doc'), 'Licences & error log'),
          h('button', { class: 'btn', onclick: () => setTab('reset-updates') }, ic('refresh'), 'Updates')),
        h('p', { class: 'disclaimer' }, DISCLAIMER()))));
}

/* ------------------------------------------------------------------ v0.18.0: Updates page - check, version history, any version */
const UPD = { list: null, loading: false, error: '', open: new Set() };
async function loadReleases(force) {
  UPD.loading = true; UPD.error = '';
  renderUpdates();
  try { UPD.list = (await api('update/releases', { force: !!force })).releases || []; }
  catch (e) { UPD.error = e.message; }
  UPD.loading = false;
  renderUpdates();
}
function fmtDay(d) {
  const t = Date.parse(d + 'T12:00:00Z');
  return isNaN(t) ? d : new Date(t).toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' });
}
/* the first line of a version's notes, as plain text (v0.20.0: one line per version) */
function notesLine(text) {
  for (const raw of String(text || '').replace(/\r/g, '').split('\n')) {
    const l = raw.replace(/^\s*(#+|[-*]|\d+\.)\s*/, '').replace(/\*\*([^*]+)\*\*/g, '$1').replace(/`([^`]+)`/g, '$1').trim();
    if (l && !/^Install:/i.test(l) && !/^v?\d+\.\d+(\.\d+)?\b/.test(l)) return l;      // not the version heading
  }
  return 'No release notes.';
}
function renderUpdates() {
  const pane = $('#pane-reset-updates');
  if (!pane || !S) return;
  if (!UPD.list && !UPD.loading && !UPD.error) { loadReleases(false); return; }
  const u = S.update || {};
  const busy = ['checking', 'downloading', 'starting'].includes(u.status);
  const installing = u.status === 'downloading' || u.status === 'starting';
  const pct = u.size > 0 ? Math.min(100, Math.round(100 * u.done / u.size)) : 0;
  const keep = pane.scrollTop;
  const good = !['available', 'error'].includes(u.status);
  put(pane,
    pageHead('Updates', 'Check for a new version, see what changed, or go back to an earlier one. Settings, sounds and saved checkpoints are kept.'),
    h('div', { class: 'stack' },
      h('section', { class: 'card upd-now ' + (u.status === 'available' ? 'top-accent' : u.status === 'error' ? 'top-bad' : 'top-good') },
        h('div', { class: 'status-card' },
          h('div', { class: 'status-ic ' + (u.status === 'error' ? 'bad' : good ? 'good' : '') }, ic(u.status === 'available' ? 'download' : u.status === 'error' ? 'x' : 'check')),
          h('div', { class: 'grow' },
            h('div', { class: 'eyebrow' }, 'This version'),
            h('div', { class: 'big' }, 'v' + S.version + (u.status === 'available' ? ' · version ' + u.version + ' is available' : u.status === 'current' ? ' · up to date' : '')),
            h('div', { class: 'muted small' }, updateText(u) || 'Not checked yet.')),
          h('div', { class: 'rs-actions', style: { margin: 0 } },
            ibtn('btn', 'refresh', 'Check for updates', async () => {
              try { const r = await api('update/check', {}); S.update = r; renderUpdate(r); loadReleases(true); } catch (e) { toast(e.message, 'error'); }
            }, { disabled: busy }),
            u.status === 'available' ? ibtn('btn primary', 'download', 'Install version ' + u.version, installUpdate, { disabled: busy }) : null)),
        installing ? h('div', null, h('p', { class: 'small' }, (u.status === 'starting' ? 'Starting the setup for ' : 'Downloading ') + u.version + '…' +
          (u.status === 'downloading' ? ' ' + pct + ' %' + (u.size ? ' of ' + fmtMB(u.size) : '') : '')),
          h('div', { class: 'update-progress' }, h('i', { style: { width: (u.status === 'starting' ? 100 : pct) + '%' } }))) : null,
        u.error && u.status !== 'error' ? h('p', { class: 'hint bad' }, u.error) : null,
        h('div', { style: { marginTop: '10px' } },
          setRow('Check for updates automatically', { hint: 'At start and every 6 hours, for full releases only. Pre-releases (test versions) can be installed from the list below.',
            checked: S.settings.update_check !== false, onchange: async v => {
              S.settings.update_check = v;
              try { await api('settings', { update_check: v }); } catch (er) { /* ignore */ }
              setTimeout(pollUpdate, 1500);
            } }))),
      h('section', { class: 'card upd-history', style: { margin: 0 } },
        cardTitle('Version history', ibtn('btn small', 'refresh', UPD.loading ? 'Loading…' : 'Refresh', () => loadReleases(true), { disabled: UPD.loading })),
        UPD.error ? h('p', { class: 'hint bad' }, UPD.error) : null,
        !UPD.list && UPD.loading ? h('p', { class: 'muted small' }, 'Loading the versions from GitHub…') : null,
        UPD.list && !UPD.list.length ? h('p', { class: 'muted small' }, 'No versions found.') : null,
        (UPD.list || []).map(r => {
          const open = UPD.open.has(r.version);
          const toggle = () => { open ? UPD.open.delete(r.version) : UPD.open.add(r.version); renderUpdates(); };
          const action = r.installed ? null : !r.installable ? h('span', { class: 'muted small' }, 'No setup')
            : h('button', { class: 'btn small' + (r.newer ? ' primary' : ''), disabled: busy, onclick: () => installVersion(r) }, r.newer ? 'Update' : 'Go back');
          return h('div', { class: 'upd-line' + (r.installed ? ' current' : '') + (open ? ' open' : '') },
            h('button', { class: 'tog', 'aria-expanded': String(open), 'aria-label': (open ? 'Hide' : 'Show') + ' the changes of ' + r.version, onclick: toggle }, ic('chev')),
            h('span', { class: 'v' }, 'v' + r.version),
            h('span', { class: 'd' }, fmtDay(r.date)),
            h('span', { class: 'p' },
              r.installed ? h('span', { class: 'rs-pill ok' }, 'Installed') : null,
              r.latest ? h('span', { class: 'rs-pill warn' }, 'Latest') : null,
              r.prerelease ? h('span', { class: 'rs-pill wait' }, 'Pre') : null),
            h('span', { class: 'sum', title: notesLine(r.notes), onclick: toggle, style: { cursor: 'pointer' } }, notesLine(r.notes)),
            h('span', null, action),
            open ? h('div', { class: 'update-notes upd-notes', 'data-keep': 'notes-' + r.version }, notesView(r.notes)) : null);
        }))));
  pane.scrollTop = keep;
}
async function installVersion(r) {
  const older = !r.newer;
  const ok = await askConfirm(older ? 'Go back to version ' + r.version + '?' : 'Install version ' + r.version + '?',
    h('div', null,
      h('p', { style: { marginTop: 0 } }, 'The app closes, the setup installs version ' + r.version + ' and starts it again. Your settings, sounds and saved checkpoints are kept.'),
      older ? h('p', null, 'What was added after ' + r.version + ' (for example support for newer LMU versions) is not in it. You can update again from the Updates page at any time.') : null,
      r.prerelease ? h('p', { style: { marginBottom: 0 } }, 'This is a pre-release: a test version.') : null),
    older ? 'Go back' : 'Install');
  if (!ok) return;
  try { const v = await api('update/install-version', { version: r.version }); S.update = v; renderUpdate(v); renderUpdates(); }
  catch (e) { toast(e.message, 'error'); }
}

async function chooseLmuFolder() {
  const start = RS && RS.settings ? RS.settings.lmu_folder : '';
  const p = await browse({ mode: 'folder', title: 'Choose the folder with Le Mans Ultimate.exe', start });
  if (p) await resetApi('reset/folder', { path: p });
}

/* start animation: the logo fades in, holds briefly (~1.25 s after start), then fades into the app */
const splashStarted = performance.now();
function finishSplash() {
  const sp = $('#splash');
  if (!sp) return;
  let on = true;
  try { on = localStorage.getItem('ar.splash') !== 'off'; } catch (e) { /* ignore */ }
  const wait = on ? Math.max(0, 1250 - (performance.now() - splashStarted)) : 0;
  setTimeout(() => {
    sp.classList.add('out');
    setTimeout(() => sp.remove(), 700);
  }, wait);
}

/* ------------------------------------------------------------------ Active Reset (driving Sector's reset runtime) */
let RS = null;            // last reset/state
let rsSig = '';
const RS_PHASES = {
  off: ['Switched off', 'idle'], setup: ['Setup needed', 'warn'], idle: ['Waiting for LMU', 'idle'],
  waiting: ['Waiting for driving', 'wait'], starting: ['Connecting', 'wait'], active: ['Ready', 'ok'],
  paused: ['Paused', 'wait'], blocked: ['Blocked', 'bad'], error: ['Error', 'bad'], stopped: ['Disconnected', 'idle'],
  stopping: ['Stopping', 'wait'],
};
/* short words for the status pill in the side menu (the full text is the tooltip and is shown on the page) */
const RS_SHORT = {
  off: 'Off', setup: 'Setup', idle: 'Waiting', waiting: 'Waiting', starting: 'Connecting', active: 'Ready',
  paused: 'Paused', blocked: 'Blocked', error: 'Error', stopped: 'Stopped', stopping: 'Stopping',
};
const rsPhase = () => (RS && RS.status && RS.status.phase) || 'off';

async function resetApi(path, body) {
  try { RS = await api(path, body); rerenderReset(); return RS; }
  catch (e) { toast(e.message, 'error'); return null; }
}
async function resetRefresh() {
  try {
    // the whole practice log only for its own page
    const next = await api('reset/state', { log: UI.tab === 'reset-log' });
    if (mouseBusy()) return;                 // the next poll draws it
    const sig = JSON.stringify(next);
    RS = next;
    if (sig !== rsSig) { rsSig = sig; renderResetPanes(); }
  } catch (e) { /* the next poll retries */ }
}
function rerenderReset() { rsSig = JSON.stringify(RS); renderResetPanes(); }
function renderResetPanes() {
  if (!RS) return;
  if (UI.tab === 'reset-home') renderResetHome();
  else if (UI.tab === 'reset-log') renderResetLog();
  else if (UI.tab === 'reset-controls') renderResetControls();
  else if (UI.tab === 'reset-restore') renderResetRestore();
  else if (UI.tab === 'reset-saved') renderResetSaved();
  else if (UI.tab === 'reset-setup') renderResetSetup();
  else if (UI.tab === 'reset-overlay') renderResetOverlay();
  else if (UI.tab === 'reset-settings') renderSettingsGeneral();
  if (S) renderChrome();
  const b = $('#resetBadge');
  if (b) {
    const ph = rsPhase(), [label, cls] = RS_PHASES[ph] || [ph, 'idle'];
    b.textContent = RS_SHORT[ph] || label; b.title = label; b.className = 'rs-pill ' + cls;
  }
}

function agoText(sec) {
  if (!sec) return '';
  const d = Math.max(0, Date.now() / 1000 - sec);
  if (d < 60) return 'just now';
  if (d < 3600) return Math.floor(d / 60) + ' min ago';
  return Math.floor(d / 3600) + ' h ago';
}
const rsSwitch = (checked, onchange, label) => h('label', { class: 'switch-row' },
  h('input', { type: 'checkbox', checked, onchange: e => onchange(e.target.checked) }), h('i', { class: 'switch' }), h('span', null, label));

/* v0.20.0: building blocks of the pages - a page head, a setting row (title, info button, short explanation, switch) */
const pageHead = (title, lead, actions) => h('div', { class: 'pane-head rs-head' },
  h('div', null, h('h2', null, title), lead ? h('p', { class: 'lead' }, lead) : null),
  actions ? h('div', { class: 'page-actions' }, actions) : null);
const infoBtn = (title, text) => text ? h('button', { class: 'info-btn', type: 'button', 'aria-label': 'More about: ' + title,
  'data-tip': text, 'data-tip-title': title }, 'i') : null;
const swEl = (checked, onchange, label, disabled) => h('label', { class: 'sw' },
  h('input', { type: 'checkbox', checked, disabled, 'aria-label': label, onchange: e => onchange(e.target.checked) }), h('i', { class: 'switch' }));
function setRow(title, o = {}) {
  return h('div', { class: 'set-row' + (o.hint ? '' : ' center') },
    h('div', { class: 'set-text' },
      h('div', { class: 'set-title' }, title, infoBtn(title, o.info)),
      o.hint ? h('div', { class: 'set-hint' }, o.hint) : null),
    o.control || (o.onchange ? swEl(o.checked, o.onchange, title, o.disabled) : null));
}
const cardTitle = (title, right) => h('div', { class: 'card-title' }, h('span', null, title), right || null);
const fmtClock = t => new Date(t).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false });

async function resetAction(action) {
  if (UI.rsBusy) return;
  UI.rsBusy = action; renderResetPanes();
  try {
    const r = await api('reset/action', { action });
    if (!r.ok) toast(r.error || 'Rejected.', 'error');
  } catch (e) { toast(e.message, 'error'); }
  UI.rsBusy = null; rsSig = ''; await resetRefresh();
}

function renderResetHome() {
  const pane = $('#pane-reset-home');
  if (!RS) { put(pane, h('div', { class: 'empty' }, h('b', null, 'Loading Active Reset…'))); return; }
  const st = RS.status || {}, set = RS.settings, game = RS.game;
  const phase = rsPhase();
  const [label, cls] = RS_PHASES[phase] || [phase, 'idle'];
  const basic = st.engine === 'basic';
  const active = phase === 'active' && (RS.listener || basic);
  const cp = !!st.checkpoint;
  const pit = !cp && !!st.pit_checkpoint;      // the exact checkpoint ended in the garage; the copy restores as a position restore
  // one Active Reset for the user: "exact restore" (Sector's module) or "position restore" (Inactive Reset's engine)
  const kind = basic || pit ? 'Position restore' : 'Exact restore';
  const kindHelp = basic || pit
    ? 'Puts the car back at the checkpoint with its speed, gear and the saved car values (fuel, energy, temperatures, tyre wear, pit limiter). Not restored: damage, and the car\'s movement in a corner (it settles in a moment).'
    : 'Puts the car back exactly as it was: every moving part, suspension, tyres, engine, fuel, energy and battery (damage: experimental).';
  const keyHint = k => h('kbd', null, k);
  const steps = [
    ['LMU folder chosen', set.lmu_folder_ok],
    ['LMU without Easy Anti-Cheat', game.running && !game.eac],
    [set.all_sessions ? 'Offline session, driving' : 'Offline Practice, driving', ['starting', 'active', 'paused'].includes(phase)],
    ['Connected to the car', active],
    ['Checkpoint saved', cp || pit],
  ];
  const next = steps.findIndex(s => !s[1]);
  const folderLine = h('span', null, set.lmu_folder_ok ? h('span', null, 'From ', h('code', null, set.lmu_folder), '  ·  ') : 'LMU folder not found.  ',
    h('a', { href: '#', onclick: e => { e.preventDefault(); chooseLmuFolder(); } }, set.lmu_folder_ok ? 'Change' : 'Choose folder'),
    set.lmu_folder_ok ? null : h('span', null, '  ·  ', h('a', { href: '#', onclick: e => { e.preventDefault(); resetApi('reset/detect', {}); } }, 'Find automatically')));
  // what the hero card says: the next step until everything is ready, then the status
  let eyebrow = 'Next step', title, sub = null, action = null, heroCls = 'warn';
  if (game.eac) {
    eyebrow = 'Status'; heroCls = 'bad'; title = 'LMU is running with Easy Anti-Cheat';
    sub = 'Quit Le Mans Ultimate and start it again with Open LMU without EAC - Active Reset only works offline, without Easy Anti-Cheat.';
  } else if (next === 0) {
    title = 'Choose the Le Mans Ultimate folder';
    sub = 'Active Reset needs to know where LMU is installed. In Steam: right-click LMU → Manage → Browse local files.';
    action = [h('button', { class: 'btn', onclick: () => resetApi('reset/detect', {}) }, ic('search'), 'Find automatically'),
      h('button', { class: 'btn primary rs-big', onclick: () => chooseLmuFolder() }, ic('folder'), h('span', null, 'Choose folder…'))];
  } else if (next === 1) {
    title = game.launching ? (game.stage || 'Starting Le Mans Ultimate…') : 'Start Le Mans Ultimate without Easy Anti-Cheat';
    sub = folderLine;
    action = h('button', { class: 'btn primary rs-big', disabled: game.launching, onclick: () => resetApi('reset/launch', {}) },
      ic('external'), h('span', null, game.launching ? 'Starting…' : 'Open LMU without EAC'));
  } else {
    eyebrow = next === 4 ? 'Next step' : 'Status';
    heroCls = cls;
    title = st.message || (next === 2 ? (set.all_sessions ? 'Drive in an offline session' : 'Drive in an offline Practice session')
      : next === 3 ? 'Connecting to the car…' : next === 4 ? 'Save your first checkpoint' : label);
    sub = st.detail || (next === 4 ? h('span', null, 'Drive to where you want to start, then press ', keyHint(set.save_key), '.') : null);
    if (phase === 'error' || phase === 'stopped') action = h('button', { class: 'btn', onclick: () => resetApi('reset/reconnect', {}) }, ic('refresh'), 'Reconnect');
  }
  const banners = [
    game.error ? h('div', { class: 'rs-banner bad' }, ic('x'), h('span', null, game.error)) : null,
    !RS.runtime.ok ? h('div', { class: 'rs-banner bad' }, ic('x'), h('span', null, RS.runtime.problem)) : null,
    basic ? h('div', { class: 'rs-banner basic', title: 'The exact restore is made for specific LMU versions and comes back by itself when it supports yours (for example after an app update).' },
      ic('bolt'), h('div', null, h('b', null, 'Position restore'), ' - for this LMU version Active Reset uses the position restore: position, direction, speed and gear, ',
      'and the car values it has learned (fuel, energy, temperatures, tyre wear, pit limiter - see Restore); ', h('b', null, 'not damage'),
      '. Offline Practice, on track.')) : null,
    st.restart_lmu ? h('ol', { class: 'rs-steps' },
      h('li', null, 'Close the ', h('b', null, 'Sector'), ' app completely (also from the system tray) and any other copy of Active Reset.'),
      h('li', null, 'Quit Le Mans Ultimate.'),
      h('li', null, 'Start it again with ', h('b', null, 'Open LMU without EAC'), ' - Active Reset connects by itself when you drive.')) : null,
  ].filter(Boolean);
  put(pane,
    pageHead('Active Reset', 'Save your car, drive a corner or a sector, and jump back to try again. ' +
      (basic ? 'Offline Practice only.' : set.all_sessions ? 'Offline sessions only; only your own car is reset.' : 'Offline Practice only.'),
      // v0.22.0: always here, not only as the next step
      h('button', { class: 'btn small', disabled: game.running || game.launching || !set.lmu_folder_ok,
        title: game.running ? 'LMU is running' : !set.lmu_folder_ok ? 'Choose the LMU folder first' : 'Start Le Mans Ultimate without Easy Anti-Cheat',
        onclick: () => resetApi('reset/launch', {}) }, ic('external'), game.launching ? 'Starting…' : 'Open LMU without EAC')),
    h('section', { class: 'card hero ' + heroCls },
      h('ol', { class: 'steps-bar', 'aria-label': 'Getting ready' }, steps.map(([t, ok], i) =>
        h('li', { class: ok ? 'done' : (i === next ? 'next' : '') }, h('i'), h('span', null, (i + 1) + ' · ' + t)))),
      h('div', { class: 'hero-next' },
        h('div', { class: 'grow' },
          h('div', { class: 'card-title' }, h('span', null, eyebrow), h('span', { class: 'rs-pill ' + cls }, label)),
          h('div', { class: 'hero-title' }, title),
          sub ? h('div', { class: 'hero-sub' }, sub) : null,
          st.readiness ? h('div', { class: 'rs-readiness small' }, st.readiness) : null),
        action ? h('div', { class: 'rs-actions', style: { margin: 0, flex: 'none' } }, action) : null),
      banners.length ? h('div', { class: 'hero-banners' }, banners) : null,
      h('div', { class: 'hero-keys' },
        h('button', { class: 'btn primary', disabled: !active || !!UI.rsBusy, onclick: () => resetAction('save') },
          ic('flag'), h('span', null, UI.rsBusy === 'save' ? 'Saving…' : 'Save checkpoint'), keyHint(set.save_key)),
        h('button', { class: 'btn', disabled: (!pit && (!active || !cp)) || !!UI.rsBusy, onclick: () => resetAction('restore') },
          ic('undo'), h('span', null, UI.rsBusy === 'restore' ? 'Restoring…' : 'Restore'), keyHint(set.restore_key)),
        h('p', { class: 'hint' }, 'Keys work while LMU is the active window; ',
          set.save_button || set.restore_button ? 'wheel buttons at any time while connected.' : 'wheel buttons can be set under Controls.'))),
    h('div', { class: 'ov3' },
      h('section', { class: 'card rs-cp' },
        cardTitle('Checkpoint', cp || pit ? h('span', { class: 'muted small', title: kindHelp, style: { textTransform: 'none', letterSpacing: 0 } }, kind) : null),
        h('div', { class: 'card-body' },
          cp ? [
            h('div', { class: 'rs-big-num' }, st.saved_speed_kmh != null ? Math.round(st.saved_speed_kmh) : '–', h('small', null, ' km/h')),
            h('div', { class: 'muted' }, RS.saved_name && basic ? 'Saved checkpoint “' + RS.saved_name + '”' : 'Saved ' + agoText(st.saved_at)),
            h('div', { class: 'rs-kv' }, h('span', null, 'Restores'), h('b', null, String(st.restore_count || 0)))]
          : pit ? [
            h('div', { class: 'rs-big-num' }, st.pit_saved_speed_kmh != null ? Math.round(st.pit_saved_speed_kmh) : '–', h('small', null, ' km/h')),
            h('div', { class: 'muted' }, RS.saved_name ? 'Saved checkpoint “' + RS.saved_name + '”' : 'From before the pits'),
            h('div', { class: 'rs-kv' }, h('span', null, 'Restores'), h('b', null, String(st.pit_restores || 0))),
            h('div', { class: 'muted small' }, RS.saved_name ? 'Restored exactly when it was kept with Sector\'s exact copy, otherwise as a position restore with its car values.'
              : 'LMU rebuilt the car in the garage. Restore brings you back here with the saved car values; save again on track for the exact restore.')]
          : [h('div', { style: { fontSize: '15px', fontWeight: 650 } }, 'No checkpoint yet'),
             h('div', { class: 'muted small' }, 'Drive to where you want to start, then press ', keyHint(set.save_key), '.')])),
      h('section', { class: 'card rs-attempts-card' },
        cardTitle('Attempt timer', h('a', { href: '#', onclick: e => { e.preventDefault(); setTab('reset-log'); }, style: { textTransform: 'none', letterSpacing: 0 } }, 'Practice log →')),
        h('div', { class: 'card-body' }, attemptBox())),
      h('section', { class: 'card rs-log' },
        h('div', { class: 'card-title' }, h('span', null, 'Activity')),
        h('div', { class: 'rs-events-wrap' },
          RS.events.length ? h('ul', { class: 'rs-events', 'data-keep': 'events' }, RS.events.slice(0, 40).map(e => h('li', { class: e.kind },
            h('span', { class: 'muted small' }, fmtClock(e.t)),
            h('span', null, e.message, e.detail ? h('small', { class: 'rs-ev-detail' }, e.detail) : null))))
            : h('p', { class: 'muted' }, 'Nothing has happened yet.')))));
}

/* "Copy log": everything needed to help, on the clipboard (and saved as support-log.txt) */
async function copySupportLog() {
  try {
    const r = await api('support/log', {});
    if (r.copied) toast('Log copied - paste it where you ask for help (it is also saved as support-log.txt).', 'ok');
    else toast('The log could not be copied to the clipboard; it was saved as support-log.txt instead.', 'error');
    if (!r.copied && r.path) api('support/reveal', {}).catch(() => {});
  } catch (e) { toast(e.message, 'error'); }
}
const supportButton = (size = '') => h('button', { class: 'btn ' + size, title: 'Copies the app version, the Active Reset status and the latest log lines (your Windows user name is left out)',
  onclick: copySupportLog }, ic('copy'), 'Copy log');

/* ------------------------------------------------------------------ attempt timer & practice log */
const fmtSec = v => v == null ? '–' : (v >= 60 ? Math.floor(v / 60) + ':' + (v % 60).toFixed(2).padStart(5, '0') : v.toFixed(2)) + (v >= 60 ? '' : ' s');
const fmtDelta = v => v == null ? '' : (v === 0 ? '' : '+' + v.toFixed(2));
const ATTEMPT_STATE = { running: 'Driving…', done: 'Finished', aborted: 'Restored before the finish', timeout: 'Not finished' };

function attemptBox() {
  const A = RS.attempts || {};
  const cp = (A.checkpoints || [])[0];
  if (!cp) return h('p', { class: 'hint' }, 'Attempts are timed from the checkpoint to ', h('b', null, Math.round(A.finish_m || 400) + ' m'),
    ' after it. Save a checkpoint to start.');
  const cur = cp.attempts[0];
  const prog = A.progress_m, fin = cp.finish_m;
  const live = cur && cur.state === 'running';
  return h('div', { class: 'rs-attempt' },
    h('div', { class: 'rs-attempt-now' + (live ? ' live' : cur && cur.best ? ' best' : '') },
      h('span', { class: 'muted small' }, live ? 'Attempt ' + cur.no + ' · driving' : cur ? 'Attempt ' + cur.no + ' · ' + (ATTEMPT_STATE[cur.state] || cur.state) : ''),
      h('b', null, live ? fmtSec(cur.running_s) : cur && cur.time != null ? fmtSec(cur.time) : '–'),
      cur && cur.time != null && cur.delta ? h('span', { class: 'rs-delta' }, fmtDelta(cur.delta)) : cur && cur.best ? h('span', { class: 'rs-delta best' }, 'Best') : null),
    live && prog != null ? h('div', { class: 'rs-progress', title: Math.round(prog) + ' of ' + Math.round(fin) + ' m' },
      h('i', { style: { width: Math.min(100, 100 * prog / fin) + '%' } })) : null,
    h('div', { class: 'rs-kv' }, h('span', null, 'Best'), h('b', null, fmtSec(cp.best))),
    h('div', { class: 'rs-kv' }, h('span', null, 'Finished attempts'), h('b', null, cp.finished + ' of ' + cp.attempts.length)),
    A.problem ? h('p', { class: 'hint bad' }, A.problem) : null);
}

function renderResetLog() {
  const pane = $('#pane-reset-log');
  if (!pane || !RS) return;
  if (document.activeElement && document.activeElement.id === 'rsFinish') return;     // don't disturb typing
  const A = RS.attempts || {}, cps = A.checkpoints || [];
  const keep = pane.scrollTop;
  const finishInput = h('input', { type: 'number', id: 'rsFinish', min: 20, max: 20000, step: 10, value: Math.round(A.finish_m || 400), 'aria-label': 'Finish distance in metres' });
  const saveFinish = () => { const m = parseFloat(finishInput.value); if (isFinite(m)) resetApi('reset/finish', { m }); };
  finishInput.addEventListener('change', saveFinish);
  finishInput.addEventListener('keydown', e => { if (e.key === 'Enter') { saveFinish(); finishInput.blur(); } });
  UI.plOpen = UI.plOpen || new Set();
  const table = cp => {
    const all = UI.plOpen.has(cp.no), list = all ? cp.attempts : cp.attempts.slice(0, 6);
    return [h('table', { class: 'rs-log-table' },
      h('thead', null, h('tr', null, h('th', null, '#'), h('th', null, 'From'), h('th', null, 'Time'), h('th', null, 'To best'), h('th', null, 'Result'),
        h('th', null, 'Started'))),
      h('tbody', null, list.map(a => h('tr', { class: (a.best ? 'best ' : '') + a.state },
        h('td', null, String(a.no)), h('td', null, a.from === 'save' ? 'Save' : 'Restore'),
        h('td', { class: 'num' }, a.state === 'running' ? fmtSec(a.running_s) : fmtSec(a.time)),
        h('td', { class: 'num' }, a.best ? 'Best' : fmtDelta(a.delta)),
        h('td', null, ATTEMPT_STATE[a.state] || a.state),
        h('td', { class: 'muted' }, fmtClock(a.start)))))),
      cp.attempts.length > 6 ? h('a', { href: '#', class: 'pl-more', style: { display: 'inline-block' }, onclick: e => {
        e.preventDefault(); all ? UI.plOpen.delete(cp.no) : UI.plOpen.add(cp.no); renderResetLog(); } }, all ? 'Show fewer' : 'Show all ' + cp.attempts.length) : null];
  };
  const total = cps.reduce((n, c) => n + c.attempts.length, 0);
  put(pane,
    pageHead('Practice log', 'Every attempt of this session, timed from the checkpoint to the finish distance. Restoring earlier counts as an attempt that did not finish.',
      [h('button', { class: 'btn', disabled: !cps.length, onclick: async () => {
        try { const r = await api('reset/log-export', {}); toast('Saved ' + r.path.split(/[\\/]/).pop(), 'ok'); } catch (e) { toast(e.message, 'error'); } } },
        ic('download'), 'Export as CSV'),
       h('button', { class: 'btn danger', disabled: !cps.length, onclick: () => resetApi('reset/log-clear', {}) }, ic('x'), 'Clear log')]),
    h('div', { class: 'stack' },
      h('section', { class: 'card status-card top-accent' },
        h('div', { class: 'grow' },
          h('div', { class: 'card-title', style: { marginBottom: '4px' } }, h('span', null, 'Finish of an attempt')),
          h('div', { class: 'muted small' }, 'Tip: save before the corner, drive to the exit and press Set at the car\'s position. Times come from LMU\'s position data ',
            'and are accurate to a few hundredths of a second.'),
          A.problem ? h('div', { class: 'hint bad' }, A.problem) : null),
        h('label', { class: 'rs-finish', style: { margin: 0 } }, finishInput, h('span', { class: 'muted' }, 'metres after the checkpoint')),
        h('button', { class: 'btn', title: 'Drive to the point where an attempt should end, then press this', onclick: () => resetApi('reset/finish', { here: true }) },
          ic('flag'), 'Set at the car\'s position')),
      h('div', { class: 'pl-summary' }, cps.length ? [h('b', null, cps.length + (cps.length === 1 ? ' checkpoint' : ' checkpoints')), '·', total + ' attempts this session'] : 'Nothing logged yet.'),
      cps.length ? h('div', { class: 'grid2' }, cps.map(cp => h('section', { class: 'card rs-log-cp', style: { margin: 0 } },
        cardTitle('Checkpoint ' + cp.no, h('span', { class: 'muted small', style: { textTransform: 'none', letterSpacing: 0 } },
          (cp.speed_kmh != null ? Math.round(cp.speed_kmh) + ' km/h · ' : '') + 'finish ' + Math.round(cp.finish_m) + ' m')),
        h('div', { class: 'pl-stats' },
          h('div', null, h('span', null, 'Best'), h('b', { class: 'best' }, fmtSec(cp.best))),
          h('div', null, h('span', null, 'Average'), h('b', null, fmtSec(cp.avg))),
          h('div', null, h('span', null, 'Restores'), h('b', null, String(cp.restores)))),
        table(cp))))
        : h('div', { class: 'empty' }, h('b', null, 'No attempts yet'), h('span', null, 'Save a checkpoint in an offline session and drive.'))));
  pane.scrollTop = keep;
}

/* key names used by the reset listener (no modifiers) */
function keyName(e) {
  const c = e.code;
  let m;
  if ((m = /^F(\d{1,2})$/.exec(c))) return 'F' + m[1];
  if ((m = /^Key([A-Z])$/.exec(c))) return m[1];
  if ((m = /^Digit(\d)$/.exec(c))) return 'D' + m[1];
  if ((m = /^Numpad(\d)$/.exec(c))) return 'NumPad' + m[1];
  const map = { Space: 'Space', Enter: 'Enter', Tab: 'Tab', Backspace: 'Backspace', Insert: 'Insert', Delete: 'Delete', Home: 'Home',
    End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', ArrowLeft: 'Left', ArrowUp: 'Up', ArrowRight: 'Right', ArrowDown: 'Down',
    NumpadMultiply: 'Multiply', NumpadAdd: 'Add', NumpadSubtract: 'Subtract', NumpadDecimal: 'Decimal', NumpadDivide: 'Divide',
    NumpadEnter: 'Enter', Semicolon: 'Oem1', Equal: 'OemPlus', Comma: 'OemComma', Minus: 'OemMinus', Period: 'OemPeriod', Slash: 'Oem2',
    Backquote: 'Oem3', BracketLeft: 'Oem4', Backslash: 'Oem5', BracketRight: 'Oem6', Quote: 'Oem7', IntlBackslash: 'Oem102' };
  return map[c] || null;
}
document.addEventListener('keydown', e => {
  if (!UI.keyCapture) return;
  e.preventDefault(); e.stopPropagation();
  if (e.key === 'Escape') { UI.keyCapture = null; rerenderReset(); return; }
  if (['Shift', 'Control', 'Alt', 'Meta'].includes(e.key)) return;
  const name = keyName(e);
  if (!name || !RS.keys.includes(name)) { toast('That key cannot be used. Choose a single key such as F6.', 'error'); return; }
  const which = UI.keyCapture; UI.keyCapture = null;
  const s = RS.settings;
  resetApi('reset/keys', { save: which === 'save' ? name : s.save_key, restore: which === 'restore' ? name : s.restore_key });
}, true);

function renderResetControls() {
  if (document.activeElement && document.activeElement.classList.contains('snd-range')) return;    // don't disturb dragging a volume slider
  const s = RS.settings;
  const keyRow = (which, title) => h('div', { class: 'rs-bind' },
    h('div', null, h('b', null, title), h('span', { class: 'muted small' }, which === 'save' ? 'Stores the car as it is now' : 'Puts the car back to the checkpoint')),
    UI.keyCapture === which ? h('span', { class: 'rs-capture' }, 'Press a key… (Esc cancels)')
      : h('kbd', { class: 'rs-key' }, which === 'save' ? s.save_key : s.restore_key),
    h('button', { class: 'btn small', onclick: () => { UI.keyCapture = UI.keyCapture === which ? null : which; rerenderReset(); } },
      UI.keyCapture === which ? 'Cancel' : 'Change'));
  const btnRow = (which, title) => {
    const b = which === 'save' ? s.save_button : s.restore_button;
    const capturing = RS.capture === which;
    return h('div', { class: 'rs-bind' },
      h('div', null, h('b', null, title), h('span', { class: 'muted small' }, b ? b.label : 'Not set')),
      capturing ? h('span', { class: 'rs-capture' }, 'Press the button on your wheel…') : h('span'),
      h('div', { class: 'rs-bind-btns' },
        capturing ? h('button', { class: 'btn small', onclick: () => resetApi('reset/capture-cancel', {}) }, 'Cancel')
          : h('button', { class: 'btn small' + (b ? '' : ' primary'), onclick: () => resetApi('reset/capture', { action: which }) }, b ? 'Change' : 'Set button'),
        b && !capturing ? h('button', { class: 'btn small danger', title: 'Remove', 'aria-label': 'Remove this button', onclick: () => resetApi('reset/clear-button', { action: which }) }, ic('x')) : null));
  };
  const n = RS.devices.length;
  put($('#pane-reset-controls'),
    pageHead('Controls', 'Which keys and wheel buttons save and restore, and the sounds you hear.'),
    h('div', { class: 'grid2' },
      h('section', { class: 'card' },
        cardTitle('Keyboard'),
        keyRow('save', 'Save checkpoint'), keyRow('restore', 'Restore checkpoint'),
        h('p', { class: 'hint' }, 'Single keys only (no Ctrl, Alt or Shift). They work while LMU is the active window, so pick keys LMU doesn\'t use.')),
      h('section', { class: 'card' },
        cardTitle('Wheel & button box', h('span', { class: 'wheel-pill' + (n ? '' : ' none'), title: n ? RS.devices.join(', ') : '' },
          n ? n + (n === 1 ? ' controller connected' : ' controllers connected') : 'No controller found')),
        btnRow('save', 'Save checkpoint'), btnRow('restore', 'Restore checkpoint'),
        RS.capture_note ? h('p', { class: 'hint bad' }, RS.capture_note) : null,
        RS.devices_problem ? h('p', { class: 'hint bad' }, RS.devices_problem) : null,
        h('p', { class: 'hint' }, n ? 'Works at any time, also while LMU is the active window. The app only reads the buttons.'
          : 'No wheel or controller detected right now. Is it switched on and connected?')),
      h('section', { class: 'card span2' },
        cardTitle('Sounds'),
        setRow('Play a sound when a checkpoint is saved, restored or rejected', { checked: s.sound, onchange: on => resetApi('reset/sound', { on }) }),
        h('div', { class: 'snd-tiles' },
          soundTile('save', 'Checkpoint saved', 'var(--accent)'), soundTile('restore', 'Checkpoint restored', 'var(--blue)'), soundTile('rejected', 'Rejected', 'var(--bad)')),
        h('p', { class: 'hint' }, 'Your own sound: WAV, MP3, M4A, AAC, WMA or FLAC. The app keeps a converted copy (the first 5 seconds), so you can move or delete ',
          'the original. Volume 0-150% (100% = as recorded); you hear it after you let go of the slider.'))));
}

/* the pause after a restore (v0.24.0): the same slider on the Restore and the Overlay page - one setting, shown twice; the sounds
   are on the Overlay page only */
function pauseCard(sounds) {
  const p = RS.settings.pause || { seconds: 0, max: 10, sound: false, volume: 100 };
  const shown = !!(RS.settings.overlay && RS.settings.overlay.show);
  const listen = () => api('reset/countdown-test', {}).catch(e => toast(e.message, 'error'));
  const secs = v => v > 0 ? v + ' s' : 'Instant';
  const range = (label, max, step, value, fmt, send) => h('label', { class: 'range-row' },
    h('span', { class: 'set-title' }, label),
    h('input', { type: 'range', class: 'pause-range', min: 0, max, step, value, 'aria-label': label,
      oninput: e => { e.target.nextSibling.textContent = fmt(parseInt(e.target.value, 10)); },
      onchange: e => { const v = parseInt(e.target.value, 10); e.target.blur(); send(v); } }),
    h('b', null, fmt(value)));
  return h('section', { class: 'card pause-card' },
    cardTitle('Pause after a restore'),
    h('p', { class: 'hint' }, 'The car goes back to the checkpoint first. Then LMU waits, so you can see what is ahead, and drives on after the countdown. ',
      'Press Restore again to drive on at once.'),
    range('Pause', p.max, 1, p.seconds, secs, v => resetApi('reset/pause', { seconds: v })),
    sounds && setRow('Countdown sounds', { hint: 'A note every second and a different one when you can drive.', checked: !!p.sound, onchange: on => resetApi('reset/pause', { sound: on }) }),
    sounds && setRow('Sound', { hint: 'You hear two notes and "go" when you choose one.', control: h('div', { class: 'pause-pick' },
      h('select', { class: 'pause-style', 'aria-label': 'Countdown sound', onchange: async e => {
        const style = e.target.value; e.target.blur();
        if (await resetApi('reset/pause', { style })) listen();
      } }, (p.styles || []).map(s => h('option', { value: s.id, selected: s.id === p.style }, s.name))),
      h('button', { class: 'btn small', onclick: listen }, ic('play'), 'Play')) }),
    sounds && range('Volume', 150, 5, p.volume, v => v + '%', async v => {
      const r = await resetApi('reset/pause', { volume: v });
      if (r && v > 0) listen();
    }),
    p.seconds > 0 && p.problem ? h('p', { class: 'hint bad' }, 'Not available right now: ' + p.problem) : null,
    p.seconds > 0 && p.exact === false ? h('p', { class: 'hint bad' }, 'With "Exact restore after the pits" off, only the position restore pauses. Switch it on for the exact restore.') : null,
    h('p', { class: 'hint' }, 'Your wheel has no force during the pause: hold it the way you need it when the driving goes on. ',
      shown ? 'The countdown shows on the overlay.' : 'To see the countdown, switch on the status overlay' + (sounds ? ' above.' : ' on the Overlay page. The countdown sounds are there too.')));
}
const pauseDragging = () => !!(document.activeElement && /pause-(range|style)/.test(document.activeElement.className));

/* the restore: which one is used now, its options (v0.20.0: with an info button each) and the car values it has learned */
function renderResetRestore() {
  const pane = $('#pane-reset-restore');
  if (!pane || !RS || pauseDragging()) return;
  const s = RS.settings, st = RS.status || {};
  const basic = st.engine === 'basic', exact = st.engine === 'sector';
  const rows = s.basic_car || [];
  const learned = rows.filter(r => r.learned).length;
  const carOn = s.basic_car_state !== false;
  const keep = pane.scrollTop;
  const diag = h('details', { class: 'diag', open: !!(UI.diagOpen || s.pit_test), ontoggle: e => { UI.diagOpen = e.target.open; } },
    h('summary', { class: 'muted small', style: { cursor: 'pointer', padding: '10px 0 4px' } }, 'Diagnostics'),
    setRow('Pit test' + (s.pit_test_running ? ' - running' : ''), {
      hint: 'Compares the car at saves, after the pits and after restores, and writes it to the Copy log. Reads only.',
      info: 'Test version: records the car\'s full physics state at every save, after the pits and after every restore, and writes what matches and what changed to the Copy log. It only reads. While it is on, saves and restores use the position restore (Sector\'s exact restore is off). Switching it on or off drops the current checkpoint. Turn it off for normal driving. Only on the LMU version Sector was made for: on other versions it is ignored.',
      checked: !!s.pit_test, onchange: on => resetApi('reset/pit-test', { on }) }));
  put(pane,
    pageHead('Restore', 'How a checkpoint is put back, and what comes back with it. The app chooses the restore by itself.'),
    h('div', { class: 'stack' },
      h('section', { class: 'card status-card ' + (st.engine ? 'top-good' : '') },
        h('div', { class: 'status-ic' + (st.engine ? ' good' : '') }, ic(st.engine ? 'check' : 'clock')),
        h('div', { class: 'grow' },
          h('div', { class: 'eyebrow' }, 'In use now'),
          h('div', { class: 'big' }, basic ? 'Position restore' : exact ? 'Exact restore' : 'No LMU yet'),
          h('div', { class: 'muted small' }, basic ? 'This LMU version gets the position restore: position, direction, speed and gear, and the car values on the right. Not damage.'
            : exact ? 'Everything comes back as it was. After the garage (LMU rebuilds the car) the checkpoint is restored as a position restore.'
            : 'Start LMU to see which restore your version gets.')),
        h('div', { style: { display: 'flex', gap: '8px', flex: 'none' } },
          h('span', { class: 'rs-pill ' + (exact ? 'ok' : 'idle') }, 'Exact'), h('span', { class: 'rs-pill ' + (basic ? 'ok' : 'idle') }, 'Position'))),
      pauseCard(false),
      h('div', { class: 'grid2' },
        h('section', { class: 'card' },
          cardTitle('Options'),
          h('div', { class: 'set-rows' },
            setRow('Keep the checkpoint through the garage', { hint: 'Offline Practice only.',
              info: 'Save, go to the garage (for example to change the setup), drive out and press Restore: you are back at the checkpoint with the saved car values. Offline Practice only.',
              checked: s.through_pits !== false, onchange: on => resetApi('reset/through-pits', { on }) }),
            setRow('Restore speed and gear', { hint: 'Position restore: the car comes back moving, as at the save.',
              info: 'On: the position restore puts the car back with the speed and gear it had at the save, so you can practise a corner at full speed. Off: the position restore always puts the car back standing still. The exact restore always restores everything.',
              checked: s.basic_restore_speed !== false, onchange: on => resetApi('reset/basic-speed', { on }) }),
            setRow('Wait for released pedals and a centred wheel', { hint: 'The restore waits until you let go.',
              info: 'Off (default): the restore happens at once and your inputs act on the car straight away. On: the restore waits until the pedals are released and the wheel is centred, so you don\'t start with a stab of throttle.',
              checked: !!s.basic_require_released, onchange: on => resetApi('reset/basic-released', { on }) }),
            setRow('Restore the lap counter', { hint: 'LMU\'s lap counter goes back to the lap of the checkpoint.',
              info: 'After a restore LMU\'s lap counter goes back to the lap of the checkpoint, so crossing the line again doesn\'t add a lap to the standings. The lap after a restore is never timed.',
              checked: s.lap_fix !== false, onchange: on => resetApi('reset/lap-fix', { on }) }),
            setRow('Exact restore after the pits', { hint: 'Everything except the suspension comes back exactly after a setup change.',
              info: 'On by default: after a garage or pit visit, Restore uses Sector\'s exact restore for everything except the suspension, instead of the position restore. Suspension and aero setup changes are kept. If the car changed too much (another tyre compound, another engine or gearbox configuration, a damaged wheel, damaged aero with another aero setup), it falls back to the position restore and the Copy log says why. Switching it on or off reconnects the reset and drops the current checkpoint.',
              checked: s.exact_after_pits !== false, onchange: on => resetApi('reset/exact-after-pits', { on }) }),
            setRow('Fast restore (test)', { hint: s.fast_restore && s.fast_restore_module === false
              ? 'On, but Sector\'s original module is in use now: switch on "Exact restore after the pits" for the full gain.'
              : 'A much shorter freeze at an exact restore. Off = exactly as before.',
              info: 'New in 0.22.8 and still being tested. The exact restore checks before, during and after writing that it still has LMU\'s car - about 87 Windows calls for each of some 15,000 values. Fast restore does the same restore, with every value compared, written and read back as before, but checks the car\'s addresses at every step and once every 64 checks. The app also reacts to the keys sooner. Every restore\'s time is in the Copy log. If anything looks wrong, switch it off and send the Copy log. Switching it reconnects the reset and drops the current checkpoint.',
              checked: !!s.fast_restore, onchange: on => resetApi('reset/fast-restore', { on }) })),
          diag),
        h('section', { class: 'card rs-carstate-card' },
          cardTitle('Car values', carOn && rows.length > 1 ? h('span', { class: 'rs-pill ' + (learned === rows.length ? 'ok' : 'wait') }, learned + ' of ' + rows.length + ' learned') : null),
          carOn && rows.length > 1 ? h('div', { class: 'cv-bar' }, h('i', { style: { width: Math.round(100 * learned / rows.length) + '%' } })) : null,
          setRow('Save and restore the car values', { info: 'Used by the position restore: the values below are saved with the checkpoint and put back at a restore.',
            checked: carOn, onchange: on => resetApi('reset/basic-car', { on }) }),
          carOn && rows.length ? h('div', { class: 'rs-carstate' },
            rows.map(r => h('div', { class: 'rs-carrow' + (r.learned ? ' ok' : '') },
              h('span', null, r.label), h('span', { class: 'muted' }, r.status)))) : null,
          h('p', { class: 'hint' }, 'While you drive, the app learns (read-only) where this LMU version keeps each value by following LMU\'s own telemetry; ',
            'what one car taught it is used for every car. Each value is checked again at every save and restore. A damaged car can\'t be saved.')))));
  pane.scrollTop = keep;
}

/* ------------------------------------------------------------------ Telemetry page (v0.20.0: the Logger and the MoTeC tools are its two tabs)
   Logger: the app's own telemetry logger - every run in LMU becomes a MoTeC log with the channel names of the team's logs;
   Advanced sets the rate of each channel. MoTeC tools: the lap fix (a log recorded with restores) and the converter for
   LMU's own recordings (.duckdb). Files can be picked or dropped anywhere on the window (see wireDrop). */
const TEL = { results: [], running: false, queue: [], all: (() => { try { return localStorage.getItem('ar.telAll') === '1'; } catch (_) { return false; } })() };
const telKind = path => /\.ld$/i.test(path) ? 'fix' : /\.duckdb$/i.test(path) ? 'convert' : '';
const baseName = p => String(p || '').split(/[\\/]/).pop();
function fmtLogTime(v) {
  const hh = Math.floor(v / 3600), m = Math.floor((v % 3600) / 60), sec = v - hh * 3600 - m * 60;
  const ss = (sec < 10 ? '0' : '') + sec.toFixed(3);
  return hh ? `${hh}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`;
}
function fmtLap(v) { const m = Math.floor(v / 60), sec = v - m * 60; return (m ? m + ':' + (sec < 10 ? '0' : '') : '') + sec.toFixed(3); }

UI.telTab = 'logger';     // logger | motec | channels (Advanced, part of the Logger tab)
function telShell() {
  const pane = $('#pane-reset-telemetry');
  let body = $('#telBody');
  if (!body) {
    body = h('div', { id: 'telBody' });
    put(pane, pageHead('Telemetry', 'Log every run as a MoTeC file, and fix or convert logs for MoTeC.'), h('div', { class: 'subtabs', id: 'telTabs', role: 'tablist' }), body);
  }
  const lgPill = LG ? (LG.state === 'logging' ? ['Rec', 'ok'] : LG.state === 'off' ? ['Off', 'idle'] : ['On', 'warn']) : null;
  put($('#telTabs'),
    h('button', { class: UI.telTab !== 'motec' ? 'on' : '', role: 'tab', 'aria-selected': String(UI.telTab !== 'motec'), onclick: () => setTelTab('logger') },
      ic('rec'), 'Logger', lgPill ? h('span', { class: 'rs-pill ' + lgPill[1] }, lgPill[0]) : null),
    h('button', { class: UI.telTab === 'motec' ? 'on' : '', role: 'tab', 'aria-selected': String(UI.telTab === 'motec'), onclick: () => setTelTab('motec') },
      ic('file'), 'MoTeC tools'));
  return body;
}
function setTelTab(t) { UI.telTab = t; $('#pane-reset-telemetry').scrollTop = 0; renderTelemetryPage(); }
function renderTelemetryPage() {
  if (UI.telTab === 'motec') renderTelemetry();
  else if (UI.telTab === 'channels') renderChannels();
  else { renderLogger(true); loggerRefresh(); }
}

function renderTelemetry() {
  if (UI.tab !== 'reset-telemetry' || UI.telTab !== 'motec') return;
  const pane = $('#pane-reset-telemetry');
  const keep = pane.scrollTop;
  put(telShell(),
    h('section', { class: 'card tel-drop', id: 'telDrop' },
      h('div', { class: 'tel-drop-icon' }, ic('download')),
      h('div', { class: 'tel-drop-text' },
        h('b', null, 'Drop MoTeC logs (.ld) or LMU recordings (.duckdb) anywhere in this window'),
        h('span', null, 'Several files at once are fine; they are done one after another. The original files are never changed.'))),
    h('div', { class: 'grid2', style: { marginTop: '12px' } },
      h('section', { class: 'card' },
        cardTitle('MoTeC lap fix', h('span', { class: 'muted small', style: { textTransform: 'none' } }, '.ld')),
        h('div', { style: { fontSize: '16px', fontWeight: 700, margin: '2px 0 6px' } }, 'Fix the laps of a log recorded with restores'),
        h('p', { class: 'hint', style: { marginTop: 0 } }, 'MoTeC loggers mark the laps late or not at all after a restore, and a lap crossed in the last 0.2 s of a second ',
          'shows a second off. The fix writes a copy, "… (laps fixed).ld" next to the log, with every lap starting where LMU timed it and every ',
          'restore as the end of a lap. Channels the logger ended early are extended so MoTeC doesn\'t cut the last laps.'),
        h('div', { class: 'rs-actions' }, ibtn('btn primary', 'file', 'Fix a MoTeC log…', () => pickTelemetry('motec')))),
      h('section', { class: 'card' },
        cardTitle('LMU recording to MoTeC', h('span', { class: 'muted small', style: { textTransform: 'none' } }, '.duckdb')),
        h('div', { style: { fontSize: '16px', fontWeight: 700, margin: '2px 0 6px' } }, 'Turn LMU\'s own recording into a MoTeC log'),
        h('p', { class: 'hint', style: { marginTop: 0 } }, 'LMU can record telemetry itself (a .duckdb file in LMU\'s UserData\\Telemetry folder). The converter writes a ',
          'MoTeC log (.ld with its .ldx) with the channel names MoTeC workbooks for LMU recordings use, and a lap at every line crossing. ',
          'It is saved in Documents\\MoTeC (or next to the recording). Convert after the session: LMU keeps the file open while it records.'),
        h('div', { class: 'rs-actions' }, ibtn('btn primary', 'file', 'Convert an LMU recording…', () => pickTelemetry('duckdb'))),
        h('label', { class: 'tel-opt' },
          h('input', { type: 'checkbox', checked: TEL.all, onchange: e => { TEL.all = e.target.checked; try { localStorage.setItem('ar.telAll', TEL.all ? '1' : '0'); } catch (_) { /* not kept */ } } }),
          h('span', null, h('b', null, 'All channels'), h('span', { class: 'muted small' }, 'Adds everything else LMU recorded, such as virtual energy, battery, regen, force feedback and tyre rim temperature. The usual channels stay the same; the file gets bigger.'))))),
    h('p', { class: 'hint tel-note' }, 'The lap fix uses LMU\'s lap start times, which this app keeps while it runs: with the app running during the session ',
      'every lap start is exact.'),
    TEL.results.length ? h('section', { class: 'card tel-results' },
      cardTitle('Results', TEL.running ? h('span', { class: 'rs-pill wait' }, 'Working…') : h('button', { class: 'btn small', onclick: () => { TEL.results = []; renderTelemetry(); } }, 'Clear')),
      TEL.results.map(telResult)) : null);
  pane.scrollTop = keep;
}

function telResult(x) {
  const r = x.result;
  const state = x.state === 'busy' ? ['wait', x.kind === 'fix' ? 'Fixing…' : 'Converting…'] : x.state === 'error' ? ['bad', 'Failed']
    : ['ok', x.kind === 'fix' ? 'Laps fixed' : 'Converted'];
  const head = h('div', { class: 'tel-res-head' }, h('b', { title: x.path }, baseName(x.path)), h('span', { class: 'rs-pill ' + state[0] }, state[1]));
  if (x.state === 'busy') return h('div', { class: 'tel-res' }, head);
  if (x.state === 'error') return h('div', { class: 'tel-res' }, head, h('p', { class: 'hint bad' }, x.error));
  const full = r.laps.filter(l => l.full);
  const summary = x.kind === 'convert'
    ? `${r.channels} channels, ${fmtLogTime(r.duration)} recorded, ${full.length} lap${full.length === 1 ? '' : 's'}` + (r.fastest ? `, fastest ${r.fastest}.` : '.')
    : `${full.length} full lap${full.length === 1 ? '' : 's'}, ${r.restores} restore${r.restores === 1 ? '' : 's'}, ${r.splits} split${r.splits === 1 ? '' : 's'}. ` +
    (r.estimated ? `${r.estimated} line crossing${r.estimated === 1 ? ' was' : 's were'} estimated (±0.02 s): no exact time was found.`
                 : 'Every full lap time is exact.');
  return h('div', { class: 'tel-res' }, head,
    h('p', { class: 'tel-sum' }, summary),
    full.length ? h('div', { class: 'tel-laps' },
      h('span', { class: 'th' }, 'Lap'), h('span', { class: 'th' }, 'Starts in the log'), h('span', { class: 'th num' }, 'Lap time'),
      full.map(l => [
        h('span', null, l.lmu_lap ? 'Lap ' + l.lmu_lap : 'Lap'),
        h('span', { class: 'muted' }, fmtLogTime(l.start)),
        h('span', { class: 'num' }, fmtLap(l.length), (l.source || '').startsWith('estimated') ? h('span', { class: 'muted small' }, ' est.') : null)])) : null,
    (r.notes || []).map(t => h('p', { class: 'hint' }, t)),
    r.setup ? telSetup(x) : null,
    h('div', { class: 'tel-res-foot' },
      h('span', { class: 'muted small', title: r.output }, 'Saved as ' + baseName(r.output)),
      ibtn('btn small', 'folder', 'Show in folder', () => api('telemetry/reveal', { path: r.output }).catch(e => toast(e.message, 'error')))));
}

/* v0.23.0: the car setup LMU stored in the recording */
const SETUP_NAMES = { GENERAL: 'General', LEFTFENDER: 'Left fender', RIGHTFENDER: 'Right fender', FRONTWING: 'Front wing', REARWING: 'Rear wing', BODYAERO: 'Body and ducts',
  SUSPENSION: 'Suspension', CONTROLS: 'Controls', ENGINE: 'Engine', DRIVELINE: 'Driveline', FRONTLEFT: 'Front left', FRONTRIGHT: 'Front right', REARLEFT: 'Rear left', REARRIGHT: 'Rear right' };
const SETUP_ITEMS = { FWSetting: 'Front wing', RWSetting: 'Rear wing', TCSetting: 'TC', ABSSetting: 'ABS', RearBrakeSetting: 'Brake balance', PackerSetting: 'Packers',
  TractionControlMapSetting: 'TC map', TCPowerCutMapSetting: 'TC power cut', TCSlipAngleMapSetting: 'TC slip angle', AntilockBrakeSystemMapSetting: 'ABS map', RearSplitSetting: 'Torque split' };
const setupLabel = n => { if (SETUP_ITEMS[n]) return SETUP_ITEMS[n]; const t = n.replace(/Setting$/, '').replace(/3rd/, ' 3rd ').replace(/([a-z])([A-Z0-9])/g, '$1 $2').replace(/ +/g, ' ').trim().toLowerCase(); return t[0].toUpperCase() + t.slice(1); };
function telSetup(x) {
  const secs = x.result.setup.sections.map(s => ({ name: s.name, items: s.items.filter(i => !/^(N\/A|Non-adjustable|Detached)$/.test(i[1].trim())) })).filter(s => s.items.length);
  return h('div', { class: 'tel-setup' },
    h('details', { open: x.setupOpen, ontoggle: e => { x.setupOpen = e.target.open; } },
      h('summary', null, 'Car setup', h('span', { class: 'muted small' }, ' ' + x.result.setup.car)),
      h('div', { class: 'tel-setup-grid' }, secs.map(s => h('div', { class: 'tel-setup-sec' }, h('b', null, SETUP_NAMES[s.name] || s.name),
        s.items.map(i => h('div', { class: 'kv' }, h('span', { class: 'muted' }, setupLabel(i[0])), h('span', null, i[1]))))))),
    x.svm ? h('p', { class: 'hint' }, 'Saved as ' + baseName(x.svm.output) + '. ',
      x.svm.car_found ? '' : 'No setup of this car was found on this PC, so the file only names the car class; LMU may not accept it for this car. ',
      'To load it in LMU, copy it into the track\'s folder in LMU\'s UserData\\player\\Settings. The tyre compound is not in it: choose the tyres in LMU.') : null,
    h('div', { class: 'tel-res-foot' },
      h('span', { class: 'muted small' }, 'As LMU stored it in the recording.'),
      x.svm ? ibtn('btn small', 'folder', 'Show in folder', () => api('telemetry/reveal', { path: x.svm.output }).catch(e => toast(e.message, 'error')))
        : ibtn('btn small', 'file', 'Save setup (.svm)', async () => {
          try { x.svm = await api('motec/setup', { path: x.path }); } catch (e) { toast(e.message, 'error'); return; }
          renderTelemetry();
        })));
}

async function pickTelemetry(mode) {
  const path = await browse({ mode, title: mode === 'motec' ? 'Choose the MoTeC log to fix' : 'Choose the LMU telemetry recording' });
  if (path) runTelemetry([path]);
}

/* fix or convert the files one after another; newest result on top */
async function runTelemetry(paths) {
  for (const p of paths) {
    const kind = telKind(p);
    if (!kind) { toast(baseName(p) + ': only MoTeC logs (.ld) and LMU recordings (.duckdb) can be used here.', 'error'); continue; }
    TEL.queue.push({ path: p, kind });
  }
  UI.telTab = 'motec';
  if (UI.tab !== 'reset-telemetry') { if (UI.section !== 'reset') setSection('reset'); setTab('reset-telemetry'); }
  if (TEL.running) { renderTelemetry(); return; }
  TEL.running = true;
  while (TEL.queue.length) {
    const job = TEL.queue.shift();
    const x = { ...job, state: 'busy' };
    TEL.results.unshift(x);
    renderTelemetry();
    try { x.result = await api(job.kind === 'fix' ? 'motec/fix' : 'motec/convert', { path: job.path, all_channels: TEL.all }); x.state = 'done'; }
    catch (e) { x.state = 'error'; x.error = e.message; }
    renderTelemetry();
  }
  TEL.running = false;
  renderTelemetry();
}

/* ---------- Logger tab */
let LG = null;
const LGT = { at: 0, busy: false };
const LG_RATES = [[1, 'Minimum'], [2, 'Low'], [3, 'Normal'], [4, 'High'], [5, 'Full']];
const LG_PREC = [[1, 'Normal'], [2, 'Precise'], [3, 'High range']];
const LG_CAPTURE = ['Every time I get in the car', 'The car moved', 'The car left the pits', 'A timed lap was started', 'A timed lap was completed'];
const LG_MODS = ['No modifier', 'Shift', 'Ctrl', 'Alt'];
const lgKeyText = s => (s.modifier ? LG_MODS[s.modifier] + '+' : '') + s.key;
const loggerVisible = () => UI.tab === 'reset-telemetry' && UI.telTab === 'logger';

async function loggerRefresh() {
  if (LGT.busy) return;
  LGT.busy = true;
  try { LG = await api('logger/state'); LGT.at = Date.now(); } catch (e) { /* the badge keeps its last state */ }
  LGT.busy = false;
  renderLoggerBadge();
  if (loggerVisible() && !mouseBusy()) renderLogger();
}
async function loggerSet(patch) {
  try { LG = await api('logger/settings', patch); LGT.at = Date.now(); } catch (e) { toast(e.message, 'error'); }
  renderLoggerBadge();
  if (loggerVisible()) renderLogger(true);
}
function renderLoggerBadge() {
  const b = $('#loggerBadge');
  if (!b || !LG) return;
  const [label, cls] = LG.state === 'logging' ? ['Rec', 'ok'] : LG.state === 'off' ? ['Off', 'idle'] : ['On', 'warn'];
  b.textContent = label; b.className = 'rs-pill ' + cls;
  b.title = LG.state === 'logging' ? 'Logging this run' : LG.state === 'off' ? 'Logging is off' : 'Logging is on: waiting for a run';
}
function fmtDur(v) { v = Math.round(v); const hh = Math.floor(v / 3600), m = Math.floor(v % 3600 / 60), sec = v % 60; return (hh ? hh + ':' + String(m).padStart(2, '0') : m) + ':' + String(sec).padStart(2, '0'); }
const lgSeg = (items, value, onpick, disabled, label) => h('div', { class: 'seg', role: 'radiogroup', 'aria-label': label || null }, items.map(([v, text]) =>
  h('button', { class: v === value ? 'on' : '', role: 'radio', 'aria-checked': String(v === value), disabled, onclick: () => { if (v !== value) onpick(v); } }, text)));

function renderLogger(force) {
  if (!loggerVisible()) return;
  const pane = $('#pane-reset-telemetry');
  // don't redraw under the cursor of a text field the user is typing in
  const ae = document.activeElement;
  if (!force && pane.contains(ae) && ((ae.tagName === 'INPUT' && ae.type === 'text') || ae.tagName === 'SELECT')) return;
  const keep = pane.scrollTop;
  const body = telShell();
  if (!LG) { put(body, h('p', { class: 'muted' }, 'Loading…')); return; }
  const s = LG.settings, on = s.enabled;
  const status = {
    off: ['Logging is off', `Switch it on here, or press ${lgKeyText(s)} while LMU is running.`],
    waiting: ['Waiting for Le Mans Ultimate', 'A run is logged as soon as you drive.'],
    ready: ['Ready', 'A run is logged as soon as you drive.' + (LG.frame_rate ? ` LMU sends ${LG.frame_rate} frames a second.` : '')],
    logging: ['Logging', LG.run ? [LG.run.track, LG.run.vehicle, LG.run.session].filter(Boolean).join(' · ') + ` · ${fmtDur(LG.run.duration)} · ${LG.run.laps} lap${LG.run.laps === 1 ? '' : 's'}` : ''],
  }[LG.state] || [LG.state, ''];
  const nameInput = h('input', { type: 'text', value: s.filename, spellcheck: 'false', 'aria-label': 'File name',
    onchange: e => loggerSet({ filename: e.target.value }), onkeydown: e => { if (e.key === 'Enter') e.target.blur(); } });
  const keyInput = h('input', { type: 'text', class: 'lg-key', value: s.key, maxlength: 1, spellcheck: 'false', 'aria-label': 'Key',
    onchange: e => { const k = e.target.value.trim().toUpperCase(); if (/^[A-Z0-9]$/.test(k)) loggerSet({ key: k }); else { toast('Use one letter or digit.', 'error'); e.target.value = s.key; } } });
  const groupRow = g => {
    const v = s.groups[g.id] ?? 3;
    const items = g.base ? LG_PREC : [[0, 'Off'], ...LG_PREC];
    return h('div', { class: 'lg-group' + (v ? '' : ' off') },
      h('div', { class: 'lg-group-name' }, h('b', null, g.id.replace('_', ' ')),
        h('span', { class: 'muted small' }, g.about + ` · ${g.channels} ch · up to ${g.max_rate} Hz` + (g.custom ? ` · ${g.custom} own rate${g.custom === 1 ? '' : 's'}` : ''))),
      lgSeg(items, v, nv => loggerSet({ groups: { [g.id]: nv } }), false, g.id.replace('_', ' ')));
  };
  const logging = LG.state === 'logging';
  put(body,
    h('section', { class: 'card status-card ' + (logging ? 'top-bad' : on ? 'top-accent' : '') },
      h('div', { class: 'status-ic' + (logging ? ' bad' : '') }, ic('rec')),
      h('div', { class: 'grow' },
        h('div', { class: 'big', style: { display: 'flex', alignItems: 'center', gap: '10px' } }, status[0],
          LG.building ? h('span', { class: 'rs-pill wait lg-building' }, 'Writing the log…') : null),
        h('div', { class: 'muted small' }, status[1]),
        LG.problem ? h('div', { class: 'small bad' }, LG.problem) : null,
        LG.note ? h('div', { class: 'muted small' }, LG.note) : null),
      h('span', { class: 'muted small' }, 'Log telemetry'), swEl(on, v => loggerSet({ enabled: v }), 'Log telemetry')),
    h('div', { class: 'grid2', style: { marginTop: '12px' } },
      h('div', { class: 'col' },
        h('section', { class: 'card' },
          cardTitle('Recording'),
          h('div', { class: 'set-rows' },
            setRow('Data rate', { hint: s.data_rate === 5 ? 'Full: every channel at its full rate (100 Hz, force feedback at 400 Hz).'
              : 'Channels are logged at different rates, as the team\'s logs do at this setting.',
              info: 'How often the channels are logged. Normal and Full are the rates of the team\'s logs; High doubles Normal, Low halves it and Minimum is a fifth of it. Channels with their own rate (Channels → Advanced) keep it.',
              control: lgSeg(LG_RATES, s.data_rate, v => loggerSet({ data_rate: v }), false, 'Data rate') }),
            setRow('Keep a log when', { info: 'A run is always recorded; it is kept as a MoTeC file only when this happened during it.',
              control: h('select', { 'aria-label': 'Keep a log when', onchange: e => loggerSet({ capture: parseInt(e.target.value, 10) }) },
                LG_CAPTURE.map((t, i) => h('option', { value: i, selected: i === s.capture }, t))) }),
            setRow('Logging on / off key', { hint: `Press ${lgKeyText(s)} while LMU is running.`,
              control: h('div', { class: 'lg-keyrow' },
                h('select', { 'aria-label': 'Modifier', onchange: e => loggerSet({ modifier: parseInt(e.target.value, 10) }) },
                  LG_MODS.map((t, i) => h('option', { value: i, selected: i === s.modifier }, t))),
                h('span', { class: 'muted' }, '+'), keyInput) }),
            setRow('Sounds (logging on / off, log written)', { checked: s.sounds, onchange: v => loggerSet({ sounds: v }) }))),
        h('section', { class: 'card' },
          cardTitle('Files'),
          h('div', { class: 'lg-folder' },
            h('span', { class: 'lg-path', title: LG.folder }, LG.folder),
            h('div', { class: 'rs-actions' },
              ibtn('btn small', 'folder', 'Change…', async () => {
                const p = await browse({ mode: 'folder', title: 'Choose the folder for the logs', start: LG.folder });
                if (p) loggerSet({ folder: p });
              }),
              s.folder ? h('button', { class: 'btn small', onclick: () => loggerSet({ folder: '' }) }, 'Default') : null,
              ibtn('btn small', 'external', 'Open', () => api('logger/folder', {}).catch(e => toast(e.message, 'error'))))),
          h('div', { class: 'lg-field', style: { marginTop: '14px' } }, h('span', null, 'File name'), nameInput,
            h('p', { class: 'hint' }, 'Tokens: <date> <time> <track> <session> <vehicle> <driver>')),
          h('div', { class: 'set-rows' },
            setRow('A subfolder per car class', { checked: s.class_subfolder, onchange: v => loggerSet({ class_subfolder: v }) }),
            setRow('A subfolder per track', { checked: s.track_subfolder, onchange: v => loggerSet({ track_subfolder: v }) }),
            setRow('Log time in local time', { hint: 'Otherwise UTC.', checked: s.local_time, onchange: v => loggerSet({ local_time: v }) })))),
      h('div', { class: 'col' },
        h('section', { class: 'card lg-channels', style: { margin: 0 } },
          cardTitle('Channels', h('div', { style: { display: 'flex', gap: '8px' } },
            h('button', { class: 'btn small', onclick: () => loggerSet({ groups: Object.fromEntries(LG.groups.map(g => [g.id, 3])) }) }, 'All on, high range'),
            h('button', { class: 'btn small primary', onclick: () => setTelTab('channels') }, 'Advanced…'))),
          h('p', { class: 'hint', style: { marginTop: 0 } }, 'Base channels are always logged; the extra channels can be switched off. Normal keeps files small, Precise and ',
            'High range keep more detail (bigger files). Advanced sets the rate of each channel.'),
          h('div', { class: 'lg-groups' },
            h('div', { class: 'lg-sub' }, 'Base channels'), LG.groups.filter(g => g.base).map(groupRow),
            h('div', { class: 'lg-sub' }, 'Extra channels'), LG.groups.filter(g => !g.base).map(groupRow))),
        h('section', { class: 'card tel-results', style: { margin: 0 } },
          cardTitle('Logs of this session'),
          LG.recent.length ? LG.recent.map(r => h('div', { class: 'tel-res' },
            h('div', { class: 'tel-res-head' }, h('b', { title: r.path }, r.name), h('span', { class: 'muted small' }, fmtBytes(r.bytes))),
            h('p', { class: 'tel-sum' }, [r.track, r.vehicle, r.session].filter(Boolean).join(' · ') + ` · ${fmtDur(r.duration)} · ${r.laps} lap${r.laps === 1 ? '' : 's'}`
              + (r.fastest ? ` · fastest ${r.fastest}` : '') + ` · ${r.channels} channels`),
            h('div', { class: 'tel-res-foot' }, h('span', { class: 'muted small' }, r.start),
              ibtn('btn small', 'folder', 'Show in folder', () => api('telemetry/reveal', { path: r.path }).catch(e => toast(e.message, 'error'))))))
            : h('p', { class: 'hint' }, 'No logs yet since the app started. They are saved in the folder on the left.')))));
  pane.scrollTop = keep;
}

/* ---------- Logger → Advanced: the rate of every channel (v0.20.0) */
const CH = { data: null, loading: false, q: '', group: '', changed: false };
async function channelsLoad() {
  CH.loading = true;
  try { CH.data = await api('logger/channels'); } catch (e) { toast(e.message, 'error'); }
  CH.loading = false;
  if (UI.tab === 'reset-telemetry' && UI.telTab === 'channels') renderChannels();
}
async function channelSet(patch) {
  try { LG = await api('logger/settings', patch); } catch (e) { toast(e.message, 'error'); }
  renderLoggerBadge();
  await channelsLoad();
}
function renderChannels() {
  if (UI.tab !== 'reset-telemetry' || UI.telTab !== 'channels') return;
  const body = telShell();
  if (!CH.data) { put(body, h('p', { class: 'muted' }, 'Loading the channels…')); if (!CH.loading) channelsLoad(); return; }
  const D = CH.data;
  const groups = [...new Set(D.channels.map(c => c.group))];
  const tbody = h('tbody');
  const custom = D.channels.filter(c => c.custom != null).length;
  const draw = () => {
    const q = CH.q.trim().toLowerCase();
    const list = D.channels.filter(c => (!q || c.name.toLowerCase().includes(q)) && (!CH.group || c.group === CH.group) && (!CH.changed || c.custom != null));
    const rows = [];
    let last = null;
    for (const c of list) {
      if (c.group !== last) { last = c.group; rows.push(h('tr', { class: 'grp' }, h('td', { colspan: 5 }, c.group.replace('_', ' ') + (c.base ? ' · base' : ' · extra') + (c.group_on ? '' : ' · switched off')))); }
      let cell;
      if (c.fixed) cell = h('span', { class: 'dim' }, c.rate + ' Hz (fixed)');
      else {
        const opts = [h('option', { value: '', selected: c.custom == null }, 'Data rate (' + c.auto + ' Hz)')];
        if (!c.base) opts.push(h('option', { value: '0', selected: c.custom === 0 }, 'Off'));
        (c.ffb ? D.ffb_rates : D.rates).forEach(r => opts.push(h('option', { value: String(r), selected: c.custom === r }, r + ' Hz')));
        cell = h('select', { class: c.custom != null ? 'custom' : '', disabled: !c.group_on, 'aria-label': 'Rate of ' + c.name,
          onchange: e => channelSet({ channel_rates: { [c.name]: e.target.value === '' ? null : parseInt(e.target.value, 10) } }) }, opts);
      }
      rows.push(h('tr', null, h('td', null, c.name), h('td', { class: 'dim' }, c.unit || ''), h('td', { class: 'dim' }, c.normal + ' Hz'), h('td', { class: 'dim' }, c.full + ' Hz'), h('td', null, cell)));
    }
    put(tbody, rows.length ? rows : h('tr', null, h('td', { colspan: 5, class: 'dim' }, 'No channel matches.')));
  };
  const search = h('input', { type: 'search', placeholder: 'Find a channel', value: CH.q, 'aria-label': 'Find a channel', oninput: e => { CH.q = e.target.value; draw(); } });
  put(body,
    h('div', { class: 'rs-head', style: { marginBottom: '10px' } },
      h('div', null,
        h('a', { href: '#', onclick: e => { e.preventDefault(); setTelTab('logger'); } }, '← Logger'),
        h('div', { class: 'hero-title' }, 'Channel rates'),
        h('div', { class: 'hero-sub' }, 'How often each channel is logged. Channels on “Data rate” follow the Recording setting (now ' + LG_RATES[D.data_rate - 1][1] + '). ',
          'A change is used from the next run on.')),
      h('div', { class: 'page-actions' }, h('button', { class: 'btn', disabled: !custom, onclick: () => channelSet({ channel_rates_reset: true }) }, ic('undo'), 'Reset all to data rate'))),
    h('section', { class: 'card', style: { maxWidth: '1280px' } },
      h('div', { class: 'ch-tools' }, search,
        h('select', { 'aria-label': 'Group', onchange: e => { CH.group = e.target.value; draw(); } },
          h('option', { value: '' }, 'All groups'), groups.map(g => h('option', { value: g, selected: CH.group === g }, g.replace('_', ' ')))),
        h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: CH.changed, onchange: e => { CH.changed = e.target.checked; draw(); } }), 'Only own rates (' + custom + ')'),
        h('span', { class: 'muted small' }, 'About ', h('b', null, D.mb_per_hour + ' MB'), ' per hour of driving'))),
    h('section', { class: 'card', style: { maxWidth: '1280px', marginTop: '12px', padding: '6px 8px 12px' } },
      h('table', { class: 'ch-table' },
        h('thead', null, h('tr', null, h('th', null, 'Channel'), h('th', null, 'Unit'), h('th', null, 'Normal'), h('th', null, 'Full'), h('th', null, 'Logged at'))),
        tbody),
      h('p', { class: 'hint', style: { padding: '0 10px' } }, 'Force feedback can go up to 400 Hz, the other channels up to 100 Hz (LMU\'s frame rate). Base channels can\'t be switched off; ',
        'a channel of a switched-off group isn\'t logged.')));
  draw();
}

/* ------------------------------------------------------------------ v0.20.0: Balance of Performance
   The BoP of every track (Hypercar and LMGT3) from LMU's official BoP document, kept up to date from the repository.
   The page opens on the track and class LMU is on and marks your car; any track can be picked. */
const BOP = { data: null, source: '', car: null, loading: false, at: 0, track: null, cls: null, manual: false, sort: null, error: null, checking: false, checked: null };
const BOP_COLS = {
  hypercar: [['weight', 'Min. weight', 'kg'], ['power1', 'Power stage 1', 'kW'], ['stage1_end', 'Stage 1 end', 'km/h'], ['stage2_start', 'Stage 2 start', 'km/h'],
    ['power2', 'Power stage 2', 'kW'], ['deploy_speed', 'Deploy speed', 'km/h'], ['stint_energy', 'Stint energy', 'MJ'], ['docking', 'Docking', 's']],
  lmgt3: [['weight', 'Min. weight', 'kg'], ['power1', 'Power stage 1', '%'], ['stage1_end', 'Stage 1 end', 'km/h'], ['stage2_start', 'Stage 2 start', 'km/h'],
    ['power2', 'Power stage 2', '%'], ['stint_energy', 'Stint energy', 'MJ'], ['wing_min', 'Rear wing min.', 'deg'], ['wing_max', 'Rear wing max.', 'deg'], ['ride_height', 'Min. ride height', 'mm']],
};
// a change that makes the car slower (red) or faster (green), as the document colours them
const BOP_WORSE_UP = new Set(['weight', 'ride_height', 'docking']), BOP_WORSE_DOWN = new Set(['power1', 'power2', 'stint_energy']);
async function bopLoad(check) {
  if (BOP.loading) return;
  BOP.loading = true;
  try {
    const r = await api('bop', { check: !!check });
    BOP.data = r.data; BOP.source = r.source; BOP.car = r.car; BOP.error = r.error; BOP.checking = r.checking; BOP.checked = r.checked; BOP.at = Date.now();
  } catch (e) { BOP.error = e.message; }
  BOP.loading = false;
  if (UI.tab === 'reset-bop' && (check || !mouseBusy())) renderBop();
}
const bopNorm = t => ' ' + String(t || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9.]+/g, ' ') + ' ';
/* rules: every group must have one of its words in the text (whole words); the score is the number of groups */
function bopScore(rules, text) {
  const t = bopNorm(text);
  for (const g of rules || []) if (!g.some(k => t.includes(bopNorm(k)))) return 0;
  return (rules || []).length;
}
function bopBest(items, text) {
  let best = null, score = 0, tie = false;
  for (const it of items) { const s = bopScore(it.match, text); if (s > score) { best = it; score = s; tie = false; } else if (s && s === score) tie = true; }
  return tie ? null : best;
}
/* the track, class and car LMU is on, as rows of the tables (null where they can't be told) */
function bopLive() {
  const D = BOP.data, car = BOP.car;
  if (!D || !car) return {};
  const track = car.track ? bopBest(D.tracks, car.track) : null;
  const cc = String(car.class || '').toLowerCase();
  const cls = /hyper/.test(cc) ? 'hypercar' : /gt3/.test(cc) ? 'lmgt3' : null;
  let model = null;
  const t0 = track || D.tracks[0];
  if (cls) { const m = bopBest(t0[cls], car.vehicle + ' ' + car.class); model = m && m.model; }
  else {      // no class: only when exactly one car of both classes fits
    const hm = bopBest(t0.hypercar, car.vehicle), gm = bopBest(t0.lmgt3, car.vehicle);
    if (hm && !gm) model = hm.model; else if (gm && !hm) model = gm.model;
  }
  const mcls = cls || (model ? (t0.hypercar.some(c => c.model === model) ? 'hypercar' : 'lmgt3') : null);
  return { track: track && track.track, cls: mcls, model, live: !!car.live };
}
const bopVal = (v, key) => v == null ? '–' : ['docking', 'wing_min', 'wing_max'].includes(key) && Number.isInteger(v) ? v.toFixed(1) : String(v);
function bopChg(key, d) {
  if (d == null) return null;
  const cls = BOP_WORSE_UP.has(key) ? (d > 0 ? 'worse' : 'better') : BOP_WORSE_DOWN.has(key) ? (d < 0 ? 'worse' : 'better') : 'same';
  return h('span', { class: 'chg ' + cls, title: 'Changed by ' + (d > 0 ? '+' : '') + d + ' in this BoP' }, (d > 0 ? '+' : '') + d);
}
function renderBop() {
  const pane = $('#pane-reset-bop');
  if (!pane) return;
  if (document.activeElement && document.activeElement.id === 'bopTrack') return;     // the track list is open
  const keep = pane.scrollTop;
  const D = BOP.data;
  const refresh = h('button', { class: 'btn', disabled: BOP.checking, onclick: () => bopLoad(true) }, ic('refresh'), BOP.checking ? 'Checking…' : 'Check for a newer BoP');
  const head = pageHead('Balance of Performance', 'What LMU\'s BoP gives each car on each track: minimum weight, power and energy. From LMU\'s official BoP document.', refresh);
  if (!D) { put(pane, head, h('div', { class: 'empty' }, h('b', null, BOP.error ? 'The BoP could not be loaded' : 'Loading the BoP…'), BOP.error ? h('span', null, BOP.error) : null)); return; }
  const live = bopLive();
  if (!BOP.manual || !BOP.track) { BOP.track = live.track || BOP.track || D.tracks[0].track; BOP.cls = live.cls || BOP.cls || 'hypercar'; }
  const T = D.tracks.find(t => t.track === BOP.track) || D.tracks[0];
  const cls = BOP.cls === 'lmgt3' ? 'lmgt3' : 'hypercar';
  const cols = BOP_COLS[cls];
  const mine = live.model && cls === live.cls ? live.model : null;      // the same car on every track
  let rows = T[cls].slice();
  if (BOP.sort) {
    const { key, dir } = BOP.sort;
    rows.sort((a, b) => key === 'car' ? dir * (a.manufacturer + a.model).localeCompare(b.manufacturer + b.model)
      : dir * ((a[key] ?? -Infinity) - (b[key] ?? -Infinity)));
  }
  const sortBy = key => { BOP.sort = BOP.sort && BOP.sort.key === key ? (BOP.sort.dir === 1 ? { key, dir: -1 } : null) : { key, dir: key === 'car' ? 1 : -1 }; renderBop(); };
  const myRow = mine ? T[cls].find(c => c.model === mine) : null;
  const following = !BOP.manual && !!live.track;
  const dateText = D.date ? new Date(D.date + 'T12:00:00Z').toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' }) : '';
  put(pane, head,
    h('div', { class: 'stack' },
      h('div', { class: 'bop-info', style: { margin: '-6px 2px 0' } },
        h('span', null, 'BoP ', h('b', null, D.bop_version || '?'), dateText ? ' · ' + dateText : ''),
        h('span', null, BOP.source === 'downloaded' ? 'Updated from GitHub' : 'The BoP that came with this app version'),
        BOP.error ? h('span', { class: 'bad' }, BOP.error) : null),
      h('section', { class: 'card' },
        h('div', { class: 'bop-bar' },
          h('label', null, 'Track',
            h('select', { id: 'bopTrack', onchange: e => { BOP.track = e.target.value; BOP.manual = true; e.target.blur(); renderBop(); } },
              D.tracks.map(t => h('option', { value: t.track, selected: t.track === T.track }, t.track + (t.track === live.track ? '  (you are here)' : '') + (t.new_track ? '  · new' : ''))))),
          h('div', { class: 'seg', role: 'radiogroup', 'aria-label': 'Class' },
            [['hypercar', 'Hypercar'], ['lmgt3', 'LMGT3']].map(([k, l]) => h('button', { class: cls === k ? 'on' : '', role: 'radio', 'aria-checked': String(cls === k),
              onclick: () => { if (cls !== k) { BOP.cls = k; BOP.manual = true; renderBop(); } } }, l))),
          following ? h('span', { class: 'bop-follow' }, live.live ? 'Following the game' : 'Last track you drove')
            : live.track ? h('button', { class: 'btn small', onclick: () => { BOP.manual = false; renderBop(); } }, ic('undo'), 'Back to my track')
            : h('span', { class: 'bop-follow off' }, 'Drive in LMU and the page follows your track and car')),
        T.layouts.length || T.tyres || T.ambient_correction != null ? h('div', { class: 'bop-info', style: { marginTop: '12px' } },
          T.layouts.length ? h('span', null, 'Layouts: ', h('b', null, T.layouts.join(', '))) : null,
          T.tyres ? h('span', null, 'Dry tyres: ', h('b', null, T.tyres.join(', '))) : null,
          cls === 'hypercar' && T.ambient_correction != null ? h('span', null, 'Ambient correction factor: ', h('b', null, String(T.ambient_correction))) : null) : null),
      myRow ? h('section', { class: 'card top-accent' },
        h('div', { class: 'bop-mine' },
          h('div', { class: 'car' }, h('span', null, 'Your car'), h('b', null, myRow.manufacturer + ' ' + myRow.model), h('span', null, T.track)),
          [['weight', 'Min. weight', 'kg'], ['power1', 'Power stage 1', cls === 'hypercar' ? 'kW' : '%'], ['power2', 'Power stage 2', cls === 'hypercar' ? 'kW' : '%'], ['stint_energy', 'Stint energy', 'MJ']]
            .map(([k, l, u]) => h('div', { class: 'bop-num' }, h('span', null, l), h('b', null, bopVal(myRow[k], k)), h('small', null, u), bopChg(k, (myRow.changes || {})[k]))))) : null,
      h('section', { class: 'card', style: { padding: '8px 10px 12px' } },
        h('div', { class: 'bop-wrap' },
          h('table', { class: 'bop-table' },
            h('thead', null, h('tr', null,
              h('th', { class: BOP.sort && BOP.sort.key === 'car' ? 'sorted' : '', onclick: () => sortBy('car'), scope: 'col' }, 'Car'),
              cols.map(([k, l, u]) => h('th', { class: BOP.sort && BOP.sort.key === k ? 'sorted' : '', onclick: () => sortBy(k), scope: 'col', title: 'Sort by ' + l },
                l + (BOP.sort && BOP.sort.key === k ? (BOP.sort.dir === 1 ? ' ↑' : ' ↓') : ''), h('small', null, u))))),
            h('tbody', null, rows.map(c => h('tr', { class: c.model === mine ? 'mine' : '' },
              h('td', null, h('b', null, c.manufacturer), h('span', { class: 'm' }, c.model)),
              cols.map(([k]) => h('td', null, bopVal(c[k], k), bopChg(k, (c.changes || {})[k])))))))),
        h('p', { class: 'hint', style: { padding: '0 10px' } },
          'Minimum weight includes the driver (82 kg). ', cls === 'hypercar' ? 'Power is the maximum at Nmax including the ambient correction factor; ' : 'Power is the maximum allowed power; ',
          'between the two power stages it is interpolated in a straight line. Changes from the previous BoP are marked in red (slower) and green (faster). ',
          'Click a column to sort.'))));
  pane.scrollTop = keep;
}

/* drag & drop: the page only sees a dropped file's name, so the files go to the window (WebView2), which answers with
   their paths. Dropping anywhere works; files that aren't MoTeC logs or LMU recordings are refused. */
function wireDrop() {
  const hasFiles = e => !!e.dataTransfer && [...e.dataTransfer.types].includes('Files');
  let depth = 0;
  const off = () => { depth = 0; document.body.classList.remove('dragging-files'); };
  document.addEventListener('dragenter', e => { if (hasFiles(e)) { depth++; document.body.classList.add('dragging-files'); } });
  document.addEventListener('dragleave', e => { if (hasFiles(e) && --depth <= 0) off(); });
  document.addEventListener('dragover', e => { if (hasFiles(e)) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  document.addEventListener('drop', e => {
    if (!hasFiles(e)) return;
    e.preventDefault(); off();
    const files = [...e.dataTransfer.files];
    const bad = files.filter(f => !telKind(f.name)), good = files.filter(f => telKind(f.name));
    if (bad.length) toast((bad.length === 1 ? bad[0].name + ' is' : bad.length + ' files are') + ' not a MoTeC log (.ld) or an LMU recording (.duckdb).', 'error');
    if (!good.length) return;
    const wv = window.chrome && window.chrome.webview;
    if (!wv || !wv.postMessageWithAdditionalObjects) { toast('Drag and drop works in the app window. Use the buttons on the Telemetry page.', 'error'); return; }
    wv.postMessageWithAdditionalObjects('telemetry-files', good);
  });
  const wv = window.chrome && window.chrome.webview;
  if (wv) wv.addEventListener('message', e => {
    const d = e.data;
    if (d && d.type === 'telemetry-files' && Array.isArray(d.paths) && d.paths.length) runTelemetry(d.paths);
  });
}

/* one sound of Active Reset (v0.20.0: a tile) - the default tone or an imported file, its volume, play and choose */
function soundTile(which, title, dot) {
  const custom = (RS.settings.custom_sounds || {})[which];
  const play = () => api('reset/sound-test', { name: which }).catch(e => toast(e.message, 'error'));
  const choose = async () => {
    const path = await browse({ mode: 'sound', title: 'Choose a sound for “' + title + '”' });
    if (!path) return;
    const r = await resetApi('reset/sound-import', { name: which, path });
    if (r) { toast('Sound for “' + title + '” imported', 'ok'); play(); }
  };
  const vol = ((RS.settings.sound_volume || {})[which]) ?? 100;
  const label = h('b', { class: 'snd-pct' }, vol + '%');
  const slider = h('input', { type: 'range', class: 'snd-range', min: 0, max: 150, step: 5, value: vol, 'aria-label': 'Volume of “' + title + '”',
    oninput: e => { label.textContent = e.target.value + '%'; },
    onchange: async e => {
      const volume = parseInt(e.target.value, 10);
      e.target.blur();
      const r = await resetApi('reset/sound-volume', { name: which, volume });
      if (r && volume > 0) play();
    } });
  return h('div', { class: 'snd-tile', style: { '--dot': dot } },
    h('div', { class: 'snd-tile-head' }, title),
    h('div', { class: 'snd-file', title: custom || '' }, custom || 'Default tone'),
    h('label', { class: 'snd-vol' }, slider, label),
    h('div', { class: 'rs-bind-btns' },
      h('button', { class: 'btn small', onclick: play }, ic('play'), 'Play'),
      h('button', { class: 'btn small', onclick: choose }, custom ? 'Change…' : 'Choose…'),
      custom ? h('button', { class: 'btn small danger', title: 'Back to the default tone', 'aria-label': 'Back to the default tone', onclick: () => resetApi('reset/sound-clear', { name: which }) }, ic('x')) : null));
}

function renderResetSetup() {
  const s = RS.settings, rt = RS.runtime, st = RS.status || {};
  const engineLine = st.engine === 'sector' ? h('div', { class: 'ok-line' }, 'The exact restore supports this LMU version')
    : st.engine === 'basic' ? h('div', { class: 'ok-line warn' }, 'This LMU version gets the position restore until an app update adds the exact restore')
    : null;
  put($('#pane-reset-setup'),
    pageHead('Setup', 'Where Le Mans Ultimate is installed, and the reset module that runs inside the game.'),
    h('div', { class: 'grid2' },
      h('div', { class: 'col' },
        h('section', { class: 'card' },
          cardTitle('Le Mans Ultimate folder', h('span', { class: 'rs-pill ' + (s.lmu_folder_ok ? 'ok' : 'warn') }, s.lmu_folder_ok ? 'Found' : 'Not found')),
          h('div', { class: 'rs-path' }, s.lmu_folder || 'No folder chosen yet.'),
          h('div', { class: 'rs-actions' },
            h('button', { class: 'btn small', onclick: () => resetApi('reset/detect', {}) }, ic('search'), 'Find automatically'),
            h('button', { class: 'btn small', onclick: () => chooseLmuFolder() }, ic('folder'), 'Choose folder…')),
          h('p', { class: 'hint' }, 'In Steam: right-click LMU → Manage → Browse local files shows this folder.')),
        h('section', { class: 'card' },
          cardTitle('Reset module', h('span', { class: 'rs-pill ' + (rt.ok ? 'ok' : 'bad') }, rt.ok ? 'Ready' : 'Missing')),
          h('div', { class: 'tiles' },
            h('div', { class: 'tile' }, h('span', null, 'Reset module'), h('b', null, 'v' + rt.revision)),
            h('div', { class: 'tile' }, h('span', null, 'LMU version'), h('b', { title: rt.lmu_version || '' }, rt.lmu_version ? rt.lmu_version.replace(/^LMU\s+/i, '') : st.engine === 'basic' ? 'not supported yet' : '–')),
            h('div', { class: 'tile' }, h('span', null, 'Steam build'), h('b', null, rt.steam_build || '–'))),
          engineLine,
          rt.problem ? h('p', { class: 'hint bad' }, rt.problem) : null,
          h('div', { class: 'rs-actions' },
            h('button', { class: 'btn small', onclick: () => api('reset/logs', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Open reset logs'),
            supportButton('small'),
            h('button', { class: 'btn small', disabled: RS.listener, onclick: () => resetApi('reset/reconnect', {}) }, ic('refresh'), 'Reconnect')),
          h('p', { class: 'hint' }, 'After an LMU update the exact restore may not support the new version yet. Active Reset then uses the position restore ',
            'until an app update adds it - it never connects the exact restore to a version it wasn\'t made for.')),
        h('section', { class: 'card' },
          cardTitle('Credits'),
          h('p', { style: { margin: 0, lineHeight: 1.55 } }, 'Exact restore: the reset module and listener of ', h('b', null, 'Sector'), ' by illandiii (MIT licence). Position restore: the reset ',
            'engine of ', h('b', null, 'Inactive Reset'), ' by Kyraws (MIT licence). The changes made for this app are listed next to their licences. Thank you both!'),
          h('p', { class: 'muted small' }, 'Licence texts: About → Licences, and the reset-runtime and basic-reset folders next to the program.'))),
      h('div', { class: 'col' },
        h('section', { class: 'card' },
          cardTitle('Sessions & window'),
          h('div', { class: 'set-rows' },
            setRow('Also in offline Qualifying, Warm-up and Race', { hint: 'Not only Practice. Only your own car is saved and restored.',
              info: 'Only your own car is saved and restored. AI cars keep driving and the timing keeps running, so a restore in a race changes your gaps and can make the lap or sector times look odd. During a formation lap, full-course yellow or after the finish, saving and restoring pause; changing to another session clears the checkpoint.',
              checked: !!s.all_sessions, onchange: on => resetApi('reset/all-sessions', { on }) }),
            s.all_sessions ? setRow('Formation lap (test)', { hint: 'Also save and restore before the race is green.',
              info: 'Not tested much yet, so it is off by default. Only your own car goes back: LMU\'s starting order and race rules don\'t, so LMU may give a penalty or the start may go wrong. Switching it reconnects the reset, so save a new checkpoint afterwards.',
              checked: !!s.formation_lap, onchange: on => resetApi('reset/formation-lap', { on }) }) : null,
            setRow('Minimize to the system tray', { hint: 'Keys and wheel buttons keep working.',
              info: 'The window then disappears from the taskbar and Active Reset keeps running (keys and wheel buttons too). Double-click the Active Reset icon next to the clock to open it again; right-click it to exit.',
              checked: s.tray !== false, onchange: on => resetApi('reset/tray', { on }) }))),
        h('section', { class: 'card' },
          cardTitle('Safety'),
          h('ul', { class: 'rs-list' },
            ['Offline only: it refuses to run while Easy Anti-Cheat is loaded.',
             s.all_sessions ? 'Only in an offline session (Practice, Qualifying, Warm-up or Race) while you drive.' : 'Only in an offline Practice session while you drive.',
             'The exact restore only on the LMU versions it was made for; other versions get the position restore, which refuses when it can\'t recognise the version.',
             'Disconnects cleanly before the app closes, never in the middle of a restore.'].map(t => h('li', null, h('span', { class: 'rs-ic' }, ic('check')), h('div', null, h('span', null, t)))))))));
}

/* ------------------------------------------------------------------ saved checkpoints (kept on disk, v0.10.1) */
const SV = { data: null, t: 0, loading: false, busy: null, track: null };
async function savedLoad() {
  SV.loading = true;
  try { SV.data = await api('reset/saved', {}); } catch (e) { /* the next render retries */ }
  SV.loading = false; SV.t = Date.now();
  if (UI.tab === 'reset-saved') renderResetSaved();
}
async function savedAct(path, body, busy) {
  SV.busy = busy; renderResetSaved();
  try {
    const r = await api(path, body);
    if (r && r.ok === false) toast(r.error || 'Rejected.', 'error');
    else if (r && r.message) toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'error'); }
  SV.busy = null; SV.t = 0; rsSig = ''; await resetRefresh(); await savedLoad();
}
const fmtSavedDate = s => s ? new Date(s * 1000).toLocaleString([], { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false }) : '';

function renderResetSaved() {
  const pane = $('#pane-reset-saved');
  if (!pane || !RS) return;
  const ae = document.activeElement;
  if (ae && (ae.id === 'svName' || ae.id === 'svTrack')) return;      // don't disturb typing or an open track list
  if (!SV.loading && Date.now() - SV.t > 3000) savedLoad();
  const D = SV.data || { list: [], can_keep: false };
  const st = RS.status || {}, game = RS.game || {};
  const driving = !!st.engine && game.running && !game.eac && ['active', 'paused'].includes(rsPhase());
  // v0.20.0: one list, with a track to choose (how many checkpoints each track has is in the list)
  const trackOf = r => r.this_track ? (D.track || r.track || 'This track') : (r.track || 'Unknown track');
  const counts = new Map();
  if (D.track) counts.set(D.track, 0);
  D.list.forEach(r => counts.set(trackOf(r), (counts.get(trackOf(r)) || 0) + 1));
  const tracks = [...counts.keys()].sort((a, b) => (a === D.track ? -1 : b === D.track ? 1 : a.localeCompare(b)));
  if (!SV.track || !counts.has(SV.track)) SV.track = D.track && counts.has(D.track) ? D.track : tracks[0] || null;
  const shown = D.list.filter(r => trackOf(r) === SV.track);
  const nameInput = h('input', { type: 'text', id: 'svName', maxlength: 80, placeholder: 'e.g. Turn 1 braking', disabled: !D.can_keep, 'aria-label': 'Name' });
  const keep = () => savedAct('reset/saved-keep', { name: nameInput.value }, 'keep');
  nameInput.addEventListener('keydown', e => { if (e.key === 'Enter') { nameInput.blur(); keep(); } });
  const row = r => {
    const why = r.usable ? (driving ? '' : 'Drive on track first') : !r.this_track ? 'Saved on another track' : 'Saved with another car';
    const inUse = D.in_use === r.name && r.usable;
    return h('div', { class: 'sv-row' + (r.usable ? ' ok' : '') + (inUse ? ' current' : '') },
      h('div', { class: 'sv-main' },
        h('b', null, r.name, inUse ? h('span', { class: 'rs-pill ok sv-pill' }, 'In use') : null),
        h('span', { class: 'muted small' }, [r.car, r.speed_kmh != null ? Math.round(r.speed_kmh) + ' km/h' : 'standing', r.usable ? null : why].filter(Boolean).join(' · '))),
      h('span', { class: 'sv-date' }, fmtSavedDate(r.saved)),
      h('span', { class: 'sv-kind' }, r.exact ? 'exact' : r.car_state ? 'with car values' : 'position only'),
      h('div', { class: 'rs-bind-btns' },
        h('button', { class: 'btn small' + (r.usable ? ' primary' : ''), disabled: !r.usable || !driving || !!SV.busy, title: why,
          onclick: () => savedAct('reset/saved-use', { id: r.id }, 'use:' + r.id) }, ic('undo'), SV.busy === 'use:' + r.id ? 'Going…' : 'Drive here'),
        h('button', { class: 'btn small danger', title: 'Delete this saved checkpoint', 'aria-label': 'Delete ' + r.name, disabled: !!SV.busy, onclick: async () => {
          if (await askConfirm('Delete saved checkpoint', 'Delete “' + r.name + '”? This can\'t be undone.', 'Delete')) savedAct('reset/saved-delete', { id: r.id }, 'delete');
        } }, ic('x'))));
  };
  const plural = n => n + (n === 1 ? ' checkpoint' : ' checkpoints');
  put(pane,
    pageHead('Saved', 'Keep a checkpoint and come back to it in a later session, on the same track with the same car. A checkpoint kept with ' +
      'Sector\'s exact copy is restored exactly (everything except the suspension, which follows your setup); otherwise as a position restore.'),
    h('div', { class: 'stack' },
      h('section', { class: 'card top-accent' },
        cardTitle('Keep the current checkpoint'),
        h('div', { class: 'sv-keep' }, nameInput,
          h('button', { class: 'btn primary', disabled: !D.can_keep || !!SV.busy, onclick: keep }, ic('flag'), SV.busy === 'keep' ? 'Keeping…' : 'Keep checkpoint')),
        h('p', { class: 'hint' }, D.can_keep ? 'Keeps the checkpoint you saved last (position, speed, gear and the car values; with "Exact restore after the pits" on also Sector\'s exact copy). Leave the name empty for the track and the time.'
          : 'Save a checkpoint on track first - then you can keep it here.')),
      h('section', { class: 'card' },
        h('div', { class: 'sv-head' },
          h('div', { class: 'card-title' }, h('span', null, 'Saved checkpoints')),
          tracks.length ? h('label', null, 'Track',
            h('select', { id: 'svTrack', onchange: e => { SV.track = e.target.value; e.target.blur(); renderResetSaved(); } },
              tracks.map(t => h('option', { value: t, selected: t === SV.track }, t + '  ·  ' + plural(counts.get(t)) + (t === D.track ? '  (you are here)' : ''))))) : null,
          D.car && SV.track === D.track ? h('span', { class: 'muted small sv-car' }, D.car) : null,
          h('span', { class: 'grow' }),
          h('button', { class: 'btn small', onclick: () => api('reset/saved-folder', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Open folder')),
        shown.length ? h('div', { class: 'sv-table' },
          h('div', { class: 'sv-th' }, h('span', null, 'Name'), h('span', null, 'Kept'), h('span', null, 'Type'), h('span')),
          shown.map(row))
          : h('p', { class: 'muted' }, !tracks.length ? (D.track ? 'No saved checkpoints yet.' : 'No saved checkpoints yet. Start LMU and drive on track to keep one.')
            : 'No saved checkpoints for this track yet.'),
        h('p', { class: 'hint' }, 'Each checkpoint is a few files in the folder: copy them to a teammate\'s folder to share one (car values and the exact copy only work on the same LMU version). ',
          'Checkpoints of another track can be deleted here, and used when you drive there.'))));
}

/* Small windows (laptops): scale the whole page down a little, so every page still fits without scrolling.
   The layout is made for a window of about 1460 × 880; never smaller than 78 %. */
function fitZoom() {
  // the pages are made to fit one screen
  const z = Math.max(0.78, Math.min(1, window.innerHeight / 880, window.innerWidth / 1280));
  const app = $('#app');
  if (!app) return;
  if (z < 0.995) { app.style.zoom = String(Math.round(z * 1000) / 1000); app.style.setProperty('--z', String(Math.round(z * 1000) / 1000)); }
  else { app.style.zoom = ''; app.style.removeProperty('--z'); }
}

/* ------------------------------------------------------------------ Active Reset status overlay */
function overlayPreview(o, st) {
  const phase = rsPhase(), cp = !!(st && st.checkpoint);
  const [text, color] = phase === 'active' ? (cp ? ['Checkpoint ready', '#22c55e'] : ['Ready · save a checkpoint', '#2dd4bf'])
    : phase === 'paused' ? ['Paused', '#f59e0b'] : phase === 'starting' ? ['Connecting…', '#f59e0b']
    : phase === 'blocked' ? ['Blocked · Easy Anti-Cheat', '#ef4444'] : phase === 'error' ? ['Error · open the app', '#ef4444']
    : phase === 'off' ? ['Off', '#8b93a1'] : ['Waiting for LMU', '#8b93a1'];
  return h('div', { class: 'ov-stage' },
    h('div', { class: 'ov-pill', style: { '--ov-bg': `rgba(16,18,22,${o.opacity})`, '--ov-dot': color, transform: `scale(${o.scale})` } },
      h('i', { class: 'ov-dot' }),
      h('div', { class: 'ov-texts' }, h('small', null, 'ACTIVE RESET'), h('b', null, text)),
      cp && (phase === 'active' || phase === 'paused') ? h('span', { class: 'ov-count' }, '↺ ' + ((st && st.restore_count) || 0)) : null));
}

let ovTimer = null;
function overlayApi(patch, quiet) {
  Object.assign(RS.settings.overlay, patch);
  clearTimeout(ovTimer);
  ovTimer = setTimeout(() => resetApi('reset/overlay', patch), quiet ? 180 : 0);
  if (quiet) { const st = $('#ovPreview'); if (st) put(st, overlayPreview(RS.settings.overlay, RS.status)); } else renderResetOverlay();
}

function renderResetOverlay() {
  const pane = $('#pane-reset-overlay');
  if (!pane || !RS || pauseDragging()) return;
  if (document.activeElement && document.activeElement.classList.contains('ov-range')) return;    // don't disturb dragging a slider
  const o = RS.settings.overlay || { show: false, auto_hide: true, lock: false, scale: 1, opacity: 0.72 };
  const range = (key, label, min, max, step, fmt) => h('label', { class: 'range-row' },
    h('span', { class: 'set-title' }, label),
    h('input', { type: 'range', class: 'ov-range', min, max, step, value: o[key], 'aria-label': label, oninput: e => {
      const v = parseFloat(e.target.value); e.target.nextSibling.textContent = fmt(v); overlayApi({ [key]: v }, true); },
      onchange: () => setTimeout(renderResetOverlay, 250) }),
    h('b', null, fmt(o[key])));
  put(pane,
    pageHead('Overlay', 'A small status window on top of Le Mans Ultimate: ready, saved, restored, paused or waiting.'),
    h('div', { class: 'stack' },
      h('section', { class: 'card ov-hero ' + (o.show ? 'top-accent' : '') },
        h('div', null,
          setRow('Show the status overlay', { hint: o.show
            ? (o.auto_hide ? 'It appears on top of LMU while the game is running.' : 'It is always on screen while the app is open.') + (o.hide_off_track !== false ? ' Hidden in the menus.' : '')
            : 'Nothing is shown over the game while it is off.',
            checked: o.show, onchange: on => overlayApi(on ? { show: true } : { show: false, preview: false }) }),
          h('div', { class: 'rs-actions', style: { marginTop: '6px' } },
            h('button', { class: 'btn small' + (o.preview ? ' on' : ' primary'), 'aria-pressed': o.preview ? 'true' : 'false', disabled: !o.show,
              title: o.show ? '' : 'Switch the overlay on first',
              onclick: () => overlayApi(o.preview ? { preview: false } : { preview: true }) },
              ic(o.preview ? 'check' : 'pip'), o.preview ? 'Done moving' : 'Move overlay'),
            h('button', { class: 'btn small', disabled: !o.moved, onclick: () => overlayApi({ reset_position: true }) }, ic('undo'), 'Reset position')),
          h('p', { class: 'hint' }, !o.show ? 'Switch the overlay on to place it on your screen.' : o.preview
            ? 'The overlay is on screen now (also without LMU) - drag it with the mouse to where you want it. Press Done moving when it\'s in place; the place is remembered.'
            : 'Press Move overlay to put it on screen (also without LMU) and drag it to where you want it. Right-click it for more options.')),
        h('div', { id: 'ovPreview' }, overlayPreview(o, RS.status))),
      pauseCard(true),
      h('div', { class: 'grid2' + (o.show ? '' : ' ov-off') },
        h('section', { class: 'card' },
          cardTitle('Look & behaviour'),
          range('scale', 'Size', 0.8, 1.6, 0.05, v => Math.round(v * 100) + '%'),
          range('opacity', 'Background', 0.3, 1, 0.02, v => Math.round(v * 100) + '%'),
          setRow('Only while LMU is running', { checked: o.auto_hide, onchange: on => overlayApi({ auto_hide: on }) }),
          setRow('Hide in the menus', { hint: o.show && o.hide_off_track !== false && o.off_track ? 'Hidden right now: you are in the menus.' : 'Comes back when you drive again, also in the pit lane.',
            info: 'The overlay disappears in LMU\'s menus, the garage screen, monitor and pause screen, and comes back when you drive again - also in the pit lane, where it stays visible.',
            checked: o.hide_off_track !== false, onchange: on => overlayApi({ hide_off_track: on }) }),
          setRow('Lock position', { hint: 'Clicks go through to the game.',
            info: 'When locked the overlay can\'t be dragged or right-clicked. Move overlay unlocks it until you press Done moving.',
            checked: o.lock, onchange: on => overlayApi({ lock: on, preview: false }) })),
        h('section', { class: 'card' },
          cardTitle('Good to know'),
          h('ul', { class: 'rs-list' },
            ['Set LMU\'s display mode to Borderless or Windowed: Windows can\'t draw anything over a game in exclusive Fullscreen.',
             'The overlay never takes the focus away from LMU, so your keys and wheel buttons keep working.',
             'After a save, restore or rejected press it lights up briefly (cyan, violet, red).',
             'It also works when the app is minimized to the system tray.'].map(t => h('li', null, h('span', { class: 'rs-ic' }, ic('check')), h('div', null, h('span', null, t)))))))));
}

/* ------------------------------------------------------------------ confirm dialog */
function askConfirm(title, text, okText) {
  return new Promise(resolve => {
    let closeFn;
    const done = v => { if (v !== undefined) resolve(v); closeFn && closeFn(); };
    closeFn = openModal(title, h('div', { style: { padding: '22px 22px', minHeight: '0' } }, text),
      [h('span'), h('div', { style: { display: 'flex', gap: '8px' } },
        h('button', { class: 'btn', onclick: () => done(false) }, 'Cancel'),
        h('button', { class: 'btn primary', onclick: () => done(true) }, okText || 'OK'))]);
  });
}

/* ------------------------------------------------------------------ modal + file browser */
/* ------------------------------------------------------------------ modal + file browser */
function openModal(title, bodyEl, footEls) {
  const root = $('#modal-root');
  const close = () => { root.replaceChildren(); document.removeEventListener('keydown', onKey); };
  const onKey = e => { if (e.key === 'Escape') close(); };
  document.addEventListener('keydown', onKey);
  const feet = [footEls].flat().filter(Boolean);
  if (feet.length === 1) feet.unshift(h('span'));   // one button: on the right, like every other dialog
  const modal = h('div', { class: 'modal' },
    h('div', { class: 'modal-head' }, h('span', null, title), h('button', { class: 'icon-btn', onclick: close, title: 'Close' }, ic('x'))),
    h('div', { class: 'modal-body' }, bodyEl), h('div', { class: 'modal-foot' }, feet));
  const overlay = h('div', { class: 'overlay', onmousedown: e => { if (e.target === overlay) close(); } }, modal);
  root.replaceChildren(overlay);
  return close;
}

/* mode: 'folder' (pick a folder) | 'sound' (pick one sound file) | 'motec' (pick one MoTeC .ld log) | 'duckdb' (one LMU recording) */
function browse({ mode, title, start = '', filename = '' }) {
  return new Promise(resolve => {
    let cur = null; const sel = new Set(); let closeFn = null; let finished = false;
    const side = h('div', { class: 'fb-side' }), crumbs = h('div', { class: 'crumbs' }), list = h('div', { class: 'fb-list' });
    const nameInput = h('input', { type: 'text', value: filename, placeholder: 'report.pdf' });
    const info = h('span', { class: 'muted' });
    const okBtn = h('button', { class: 'btn primary', onclick: confirmPick }, '');
    const finish = v => { if (finished) return; finished = true; closeFn && closeFn(); resolve(v); };
    function sep(p) { return p.includes('\\') ? '\\' : '/'; }
    function confirmPick() {
      if (mode === 'files') finish([...sel]);
      else if (mode === 'sound' || mode === 'pack' || mode === 'motec' || mode === 'duckdb') finish([...sel][0] || null);
      else if (mode === 'folder') finish(cur.path);
      else { let n = nameInput.value.trim() || 'report.pdf'; if (!/\.pdf$/i.test(n)) n += '.pdf'; finish(cur.path.replace(/[\\/]$/, '') + sep(cur.path) + n); }
    }
    async function load(path) {
      try { cur = await api('fs', { path, show_all: mode === 'save', kind: mode === 'sound' || mode === 'pack' || mode === 'motec' || mode === 'duckdb' ? mode : '' }); } catch (e) { toast(e.message, 'error'); return; }
      sel.clear(); draw();
    }
    function draw() {
      put(side,
        h('h5', null, 'Places'),
        cur.shortcuts.map(s => h('button', { onclick: () => load(s.path) }, ic('folder'), s.name)),
        cur.drives.length ? [h('h5', null, 'Drives'), cur.drives.map(d => h('button', { onclick: () => load(d) }, ic('folder'), d))] : null);
      const parts = []; const s = sep(cur.path);
      const segs = cur.path.split(/[\\/]/).filter(Boolean); let acc = cur.path.startsWith('/') ? '/' : '';
      segs.forEach((seg, i) => { acc = i === 0 && /^[A-Za-z]:$/.test(seg) ? seg + '\\' : acc + (acc && !acc.endsWith(s) ? s : '') + seg;
        const target = acc; parts.push(h('button', { onclick: () => load(target) }, seg), h('span', { class: 'muted' }, '›')); });
      put(crumbs, cur.parent ? h('button', { onclick: () => load(cur.parent), title: 'Up one folder' }, ic('up')) : '', parts.slice(0, -1));
      const entries = cur.entries.filter(e => mode === 'save' ? (e.dir || /\.pdf$/i.test(e.name)) : mode === 'folder' ? e.dir : true);
      put(list, entries.map(e => {
        const row = h('div', { class: 'fb-row' + (sel.has(e.path) ? ' sel' : '') });
        row.append(mode === 'files' && !e.dir ? h('input', { type: 'checkbox', checked: sel.has(e.path) }) : ic(e.dir ? 'folder' : 'file'),
          h('span', { class: 'fn', title: e.name }, e.name), h('span', { class: 'fm' }, e.dir ? '' : fmtBytes(e.size) + ' · ' + fmtDate(e.mtime)));
        row.addEventListener('click', () => {
          if (e.dir) return load(e.path);
          if (mode === 'save') { nameInput.value = e.name; return; }
          if (mode === 'sound' || mode === 'pack' || mode === 'motec' || mode === 'duckdb') { sel.clear(); sel.add(e.path); draw(); return; }
          sel.has(e.path) ? sel.delete(e.path) : sel.add(e.path); draw();
        });
        return row;
      }), entries.length ? '' : h('div', { class: 'empty', style: { margin: '30px 10px' } }, mode === 'files' ? 'No .xml files in this folder.' : mode === 'sound' ? 'No sound files (WAV, MP3, M4A, AAC, WMA, FLAC) in this folder.' : mode === 'pack' ? 'No .bin or .zip files in this folder.' : mode === 'motec' ? 'No MoTeC logs (.ld) in this folder.' : mode === 'duckdb' ? 'No LMU telemetry recordings (.duckdb) in this folder.' : 'Empty folder.'));
      info.textContent = mode === 'files' ? `${sel.size} file${sel.size === 1 ? '' : 's'} selected`
        : mode === 'sound' || mode === 'pack' || mode === 'motec' || mode === 'duckdb' ? (sel.size ? [...sel][0].split(/[\\/]/).pop() : mode === 'pack' ? 'Pick the build pack file' : mode === 'motec' ? 'Pick a MoTeC log (.ld)' : mode === 'duckdb' ? 'Pick an LMU recording (.duckdb)' : 'Pick a sound file') : cur.path;
      okBtn.replaceChildren(mode === 'sound' ? 'Use this sound' : mode === 'pack' ? 'Use this file' : mode === 'motec' ? 'Fix this log' : mode === 'duckdb' ? 'Convert this recording' : mode === 'files' ? `Add ${sel.size || ''} file${sel.size === 1 ? '' : 's'}`.replace('  ', ' ') : mode === 'folder' ? 'Use this folder' : 'Save here');
      okBtn.disabled = (mode === 'files' || mode === 'sound' || mode === 'pack' || mode === 'motec' || mode === 'duckdb') && !sel.size;
    }
    const body = h('div', { class: 'fb-main' }, crumbs, list);
    const wrap = h('div', { style: { display: 'flex', width: '100%', minHeight: '0' } }, side, body);
    const foot = [mode === 'save' ? h('div', { class: 'fb-name' }, h('span', { class: 'muted' }, 'File name'), nameInput) : info,
                  h('div', { style: { display: 'flex', gap: '8px' } }, h('button', { class: 'btn', onclick: () => finish(null) }, 'Cancel'), okBtn)];
    closeFn = openModal(title, wrap, foot);
    // closing with Esc / click outside resolves with null
    const obs = new MutationObserver(() => { if (!document.contains(wrap)) { obs.disconnect(); finish(null); } });
    obs.observe($('#modal-root'), { childList: true });
    load(start);
  });
}

/* ------------------------------------------------------------------ hover explanations */
/* ------------------------------------------------------------------ hover explanations */
const tipEl = h('div', { id: 'tip', class: 'tip' });
document.body.append(tipEl);
function showTip(el) {
  if (!el) { tipEl.classList.remove('on'); return; }
  tipEl.replaceChildren(h('b', null, el.dataset.tipTitle || ''), h('span', null, el.dataset.tip));
  tipEl.classList.add('on');
  const r = el.getBoundingClientRect(), w = Math.min(380, window.innerWidth - 20);
  tipEl.style.width = w + 'px';
  let x = Math.min(Math.max(10, r.left), window.innerWidth - w - 10);
  tipEl.style.left = x + 'px';
  const hgt = tipEl.offsetHeight;
  tipEl.style.top = (r.bottom + 8 + hgt > window.innerHeight ? Math.max(8, r.top - hgt - 8) : r.bottom + 8) + 'px';
}
document.addEventListener('mouseover', e => showTip(e.target.closest && e.target.closest('[data-tip]')));
document.addEventListener('focusin', e => showTip(e.target.closest && e.target.closest('[data-tip]')));   // v0.20.0: info buttons by keyboard
document.addEventListener('focusout', () => tipEl.classList.remove('on'));
document.addEventListener('scroll', () => tipEl.classList.remove('on'), true);

/* ------------------------------------------------------------------ init */
function wire() {
  $('#themeBtn').onclick = async () => {
    S.settings.theme = S.settings.theme === 'light' ? 'dark' : 'light';
    renderChrome();
    try { await api('settings', { theme: S.settings.theme }); } catch (e) { /* ignore */ }
  };
  document.querySelectorAll('.tab').forEach(b => {
    if (b.dataset.icon) b.prepend(ic(b.dataset.icon));
    b.title = b.textContent.trim().replace(/\s*\d+$/, '');
    b.addEventListener('click', () => setTab(b.dataset.tab));
  });
  wireDrop();
  fitZoom();
  window.addEventListener('resize', () => { clearTimeout(fitZoom.t); fitZoom.t = setTimeout(fitZoom, 80); });
  { const b = $('#sideCopyLog'); if (b) { b.prepend(ic('copy')); b.onclick = copySupportLog; } }
  $('#brandHome').onclick = () => setTab('reset-home');
  $('#versionChip').onclick = () => {
    const close = openModal('About', h('div', { class: 'about' },
      h('img', { src: '/logo.png', alt: '', class: 'about-logo' }),
      h('div', null,
        h('h3', null, S.app || 'LMU Active Reset'),
        h('p', { class: 'muted' }, 'Version ' + S.version + ' · Active Reset for Le Mans Ultimate: save your car in an offline session and jump back to it.'),
        h('p', { class: 'muted small' }, CREDITS),
        h('h4', null, 'Found a problem?'),
        h('p', { class: 'muted' }, 'Press ', h('b', null, 'Copy log'), ' (Settings → Help & support, or Copy log for help in the menu) and send it with a short description of what you did.'),
        h('div', { class: 'about-btns' },
          h('button', { class: 'btn', onclick: async () => { try { const r = await api('log', {}); if (!r.log) toast('No errors have been logged so far - the folder with the settings is opened.', 'ok'); } catch (err) { toast(err.message, 'error'); } } }, ic('folder'), 'Open error log folder'),
          h('button', { class: 'btn', onclick: showLicences }, ic('doc'), 'Licences')),
        h('p', { class: 'disclaimer' }, DISCLAIMER()))),
      [h('span', { class: 'muted small' }, '© 2026 · all rights reserved · freeware'), h('button', { class: 'btn', onclick: () => close() }, 'Close')]);
  };
  const showLicences = async () => {
    let txt = '';
    try { txt = (await api('licences')).text; } catch (err) { toast(err.message, 'error'); return; }
    const close2 = openModal('Licences', h('pre', { class: 'licences' }, txt), [h('span'), h('button', { class: 'btn', onclick: () => close2() }, 'Close')]);
  };
}

/* ============================================================ v0.21.0: Launch - set up a session and start LMU
   v0.22.0: the page edits the app's own launch setup, also with LMU closed. Start opens LMU if needed (without Easy
   Anti-Cheat), puts the setup into LMU's menu and loads the session. LMU's menu only tells the label of each setting's
   current value: the lists below are the app's own, and LMU's own words replace them once the app has seen them. */
const LCH = { seq: 0, data: null, loading: false, error: null, cls: null, model: null, wx: 'PRACTICE', tab: 'car', pending: false, preset: '', naming: false, saving: false, dirty: false };
const LCH_CLASS_ORDER = ['Hypercar', 'LMP2', 'LMP3', 'GT3', 'GTE', 'Innovative'];
const LCH_SESS = [['PRACTICE', 'Practice'], ['QUALIFY', 'Qualifying'], ['RACE', 'Race']];
const LCH_KEYS = {
  PRACTICE: { length: 'SESSSET_Practice_Length', start: 'SESSSET_practice1_starting_time', priv: 'SESSSET_private_prac' },
  QUALIFY: { length: 'SESSSET_Qualify_Length', start: 'SESSSET_qualify_starting_time', priv: 'SESSSET_private_qual' },
  RACE: { start: 'SESSSET_race_starting_time', formation: 'SESSSET_formation', grid: 'SESSSET_Grid_Position' },
};
// numbers: [step, min, max, unit, default]
const LCH_NUM = { SESSSET_Practice_Length: [5, 5, 1440, 'min', 60], SESSSET_Qualify_Length: [5, 5, 1440, 'min', 20], SESSSET_AI_Strength: [1, 70, 120, '%', 100],
  SESSSET_Damage_Multi: [10, 0, 100, '%', 100], SESSSET_Num_Opponents: [1, 0, 60, '', 0], SESSSET_cuts_allowed: [1, 0, 63, '', 63],
  SESSSET_tires_available_in_garage: [1, 0, 96, '', 56], SESSSET_Grid_Position: [1, 1, 60, 'P', 1] };
const LCH_CLOCK = new Set(['SESSSET_practice1_starting_time', 'SESSSET_qualify_starting_time', 'SESSSET_race_starting_time']);
// lists: [labels by value, default]
const LCH_LIST = {
  SESSSET_formation: [['Rolling', 'Fast Rolling'], 1],
  SESSSET_Tire_Wear: [['Off', 'Realistic', '2x', '3x'], 1],
  SESSSET_Fuel_Usage: [['Off', 'Realistic', '2x', '3x'], 1],
  SESSSET_Mech_Failures: [['Off', 'Normal', 'Time Scaled'], 1],
  SESSSET_flag_rules: [['None', 'Penalties Only', 'Full', 'Full w/o DQ'], 3],
  SESSSET_cut_rules: [['Off', 'Default', 'Lenient', 'Strict'], 1],
  SESSSET_AI_Aggression: [['Low', 'Medium', 'High'], 1],
  SESSSET_race_timescale: [['None', 'Normal'].concat(Array.from({ length: 60 }, (_, i) => (i + 2) + 'x')), 1],
};
const LCH_SWITCH = { SESSSET_private_prac: 1, SESSSET_private_qual: 1, SESSSET_tire_warmers: 1 };
const LCH_GRIP = [['preset:SATURATED.RRBIN', 'Saturated'], ['preset:HEAVY.RRBIN', 'Heavy'], ['preset:MEDIUM.RRBIN', 'Medium'], ['preset:LIGHT.RRBIN', 'Light'], ['green', 'Green'], ['natural', 'Natural']];
const LCH_SCALE = ['Static', 'Normal'].concat(Array.from({ length: 14 }, (_, i) => (i + 2) + 'x'));
const LCH_SKY = ['Clear', 'Light Clouds', 'Partially Cloudy', 'Mostly Cloudy', 'Overcast', 'Cloudy & Drizzle', 'Cloudy & Light Rain', 'Overcast & Light Rain', 'Overcast & Rain', 'Overcast & Heavy Rain', 'Overcast & Storm'];

async function launchLoad(refresh) {
  if (LCH.loading || LCH.pending) return;
  LCH.loading = true;
  const seq = LCH.seq;
  try {
    const r = await api('launch', { refresh: !!refresh });
    // v0.22.8: an answer from before an edit (or a loaded preset) is dropped, not drawn over it; the next poll follows soon
    if (seq === LCH.seq && !LCH.pending) {
      if (LCH.dirty && LCH.data) r.draft = LCH.data.draft;     // keep edits that are still being saved
      LCH.data = r; LCH.error = null;
    }
  }
  catch (e) { LCH.error = e.message; }
  LCH.loading = false;
  if (UI.tab === 'reset-launch' && !mouseBusy()) renderLaunch();
}
async function launchCall(path, body) {
  if (LCH.pending) return;
  if (LCH.dirty) await lchFlush();
  LCH.pending = true; LCH.seq++; renderLaunch();
  let ok = false;
  try {
    LCH.data = await api(path, body); ok = true;
    // v0.22.8: another setup: the lists show its track, class and car
    if (path === 'launch/preset/load' || path === 'launch/copy') { LCH.venue = null; LCH.cls = null; LCH.model = null; }
  }
  catch (e) { toast(e.message, 'error'); }
  LCH.pending = false; renderLaunch();
  return ok;
}
// every change edits the app's launch setup (saved right away; LMU is not touched until Start)
function lchEdit(fn) {
  const D = LCH.data;
  if (!D || D.busy) return;
  const d = JSON.parse(JSON.stringify(D.draft || {}));
  d.settings = d.settings || {}; d.amounts = d.amounts || {}; d.grip = d.grip || {}; d.scale = d.scale || {}; d.weather = d.weather || {};
  fn(d);
  D.draft = d; LCH.dirty = true; LCH.seq++;
  renderLaunch();
  clearTimeout(LCH.timer); LCH.timer = setTimeout(lchFlush, 300);
}
async function lchFlush() {
  clearTimeout(LCH.timer);
  if (!LCH.dirty || !LCH.data) return;
  const d = LCH.data.draft;
  LCH.seq++;
  try {
    const r = await api('launch/draft', { draft: d });
    if (LCH.data.draft === d) { LCH.data = r; LCH.dirty = false; } else { r.draft = LCH.data.draft; LCH.data = r; }
  } catch (e) { toast(e.message, 'error'); LCH.dirty = false; }
  if (UI.tab === 'reset-launch') renderLaunch();
}

const lchMin = m => m >= 60 ? Math.floor(m / 60) + ' h' + (m % 60 ? ' ' + (m % 60) + ' min' : '') : m + ' min';
const lchClock = v => v < 0 ? 'Track default' : String(Math.floor(v / 60)).padStart(2, '0') + ':' + String(v % 60).padStart(2, '0');
const lchLearned = (key, v) => { const L = LCH.data && LCH.data.labels && LCH.data.labels[key]; return L ? L[String(v)] : null; };
function lchLabel(key, v) {
  if (v === undefined || v === null) return 'As in LMU';
  if (LCH_CLOCK.has(key)) return lchClock(v);
  if (LCH_NUM[key]) { const u = LCH_NUM[key][3]; return u === 'min' ? lchMin(v) : u === 'P' ? 'P' + v : v + u; }
  return lchLearned(key, v) || (LCH_LIST[key] && LCH_LIST[key][0][v]) || 'Level ' + v;
}
const lchLock = () => !LCH.data || !!LCH.data.busy || LCH.pending;
// ‹ value › for a setting of the launch setup
function lchStep(key, o = {}) {
  const D = LCH.data, v = D.draft.settings ? D.draft.settings[key] : undefined;
  const dis = lchLock() || o.disabled;
  const go = dir => lchEdit(d => {
    const cur = d.settings[key];
    if (LCH_NUM[key]) { const [st, lo, hi, , def] = LCH_NUM[key]; d.settings[key] = cur == null ? def : Math.min(hi, Math.max(lo, cur + dir * st)); }
    else if (LCH_CLOCK.has(key)) { const b = cur == null || cur < 0 ? 720 : cur; d.settings[key] = cur == null ? 720 : Math.min(1410, Math.max(0, b + dir * 30)); }
    else if (LCH_LIST[key]) { const [l, def] = LCH_LIST[key]; d.settings[key] = cur == null ? def : Math.min(l.length - 1, Math.max(0, cur + dir)); }
  });
  return h('div', { class: 'lch-step' + (dis ? ' off' : '') },
    h('button', { type: 'button', disabled: dis, 'aria-label': 'Less', onclick: () => go(-1) }, '‹'),
    h('span', { class: v == null ? 'muted' : '' }, lchLabel(key, v)),
    h('button', { type: 'button', disabled: dis, 'aria-label': 'More', onclick: () => go(1) }, '›'));
}
// ‹ typed number › (temperatures, race length)
function lchNumIn(value, o) {
  const dis = lchLock() || o.disabled;
  const set = v => { if (Number.isFinite(v)) o.set(Math.min(o.max, Math.max(o.min, Math.round(v)))); };
  return h('div', { class: 'lch-step' + (dis ? ' off' : '') },
    h('button', { type: 'button', disabled: dis, 'aria-label': 'Less', onclick: () => set((value == null ? o.def : value) - (value == null ? 0 : o.step)) }, '‹'),
    h('span', { class: 'lch-num' },
      h('input', { type: 'number', step: o.step, min: o.min, max: o.max, disabled: dis, value: value == null ? '' : String(value), placeholder: value == null ? 'LMU' : '', 'aria-label': o.label,
        onkeydown: e => { if (e.key === 'Enter') e.target.blur(); }, onchange: e => { if (e.target.value !== '') set(+e.target.value); } }), o.unit),
    h('button', { type: 'button', disabled: dis, 'aria-label': 'More', onclick: () => set((value == null ? o.def : value) + (value == null ? 0 : o.step)) }, '›'));
}
// ‹ label › over a fixed list of values
function lchPick(list, value, set, o = {}) {
  const dis = lchLock() || o.disabled;
  const i = list.findIndex(x => x[0] === value);
  const go = dir => set(list[i < 0 ? (o.def || 0) : Math.min(list.length - 1, Math.max(0, i + dir))][0]);
  return h('div', { class: 'lch-step' + (dis ? ' off' : '') },
    h('button', { type: 'button', disabled: dis, 'aria-label': 'Less', onclick: () => go(-1) }, '‹'),
    h('span', { class: i < 0 ? 'muted' : '' }, i < 0 ? 'As in LMU' : list[i][1]),
    h('button', { type: 'button', disabled: dis, 'aria-label': 'More', onclick: () => go(1) }, '›'));
}
const lchRow = (label, control, info) => h('div', { class: 'lch-row' }, h('span', null, label, infoBtn(label, info)), control);
function lchToggle(key, label) {
  const v = LCH.data.draft.settings ? LCH.data.draft.settings[key] : undefined;
  return swEl(v == null ? !!LCH_SWITCH[key] : !!v, on => lchEdit(d => { d.settings[key] = on ? 1 : 0; }), label, lchLock());
}

// a layout named after its circuit ("Circuit de la Sarthe · WEC") is shown alone; others with the circuit first
const lchTrackName = t => t.layout.startsWith(t.venue) ? t.layout : t.venue + ' · ' + t.layout;
function lchCarSummary(car, team) {
  if (!car) return 'LMU\'s current car';
  if (team) return car.model + ' · ' + (team.name || 'team livery #' + (team.number || '?')) + (car.series ? ' · ' + car.series : '');
  return car.model + ' · ' + (car.custom ? 'Custom Team #397 (plain)' : '#' + car.number + ' ' + car.team) + (car.livery && !car.custom ? ' · ' + car.livery : '') + (car.series ? ' · ' + car.series : '');
}
function lchPicked() {
  const D = LCH.data, d = D.draft || {};
  const team = d.team_livery ? (D.team_liveries || []).find(t => t.livery_id === d.team_livery) || null : null;
  const carId = team ? team.vehicle : d.car;
  const car = carId ? (D.cars || []).find(c => c.id.toLowerCase() === String(carId).toLowerCase()) || null : null;
  const track = d.track ? (D.tracks || []).find(t => t.id === d.track) || null : null;
  return { d, team, car, track };
}

function renderLaunch() {
  const pane = $('#pane-reset-launch');
  if (!pane) return;
  const ae = document.activeElement;
  if (ae && pane.contains(ae) && (ae.tagName === 'SELECT' || ae.type === 'text' || ae.type === 'number')) return;   // don't redraw while typing
  const keep = pane.scrollTop;
  const D = LCH.data;
  const lmu = D ? D.lmu.state : 'closed';
  const presetBar = D ? h('div', { class: 'lch-presets' },
    h('select', { 'aria-label': 'Preset', onchange: e => { LCH.preset = e.target.value; e.target.blur(); renderLaunch(); } },
      h('option', { value: '', selected: !LCH.preset }, (D.presets || []).length ? 'Presets…' : 'No presets yet'),
      (D.presets || []).map(p => h('option', { value: p.name, selected: p.name === LCH.preset }, p.name))),
    LCH.preset ? h('button', { class: 'btn small', disabled: lchLock(), title: 'Put this preset into the launch setup', onclick: () => launchCall('launch/preset/load', { name: LCH.preset }).then(ok => { if (ok) toast('Preset loaded'); }) }, 'Load') : null,
    LCH.preset ? h('button', { class: 'btn small ghost', title: 'Delete this preset', onclick: () => { const n = LCH.preset; LCH.preset = ''; launchCall('launch/preset/delete', { name: n }); } }, ic('x')) : null,
    LCH.saving ? h('span', { class: 'lch-inline' },
      h('input', { type: 'text', id: 'lchPresetName', placeholder: 'Preset name', maxlength: 80, onkeydown: e => { if (e.key === 'Enter') e.target.nextSibling.click(); if (e.key === 'Escape') { LCH.saving = false; renderLaunch(); } } }),
      h('button', { class: 'btn small', onclick: () => { const n = ($('#lchPresetName').value || '').trim(); if (!n) return; LCH.saving = false; LCH.preset = n;
        launchCall('launch/preset/save', { name: n, summary: lchSummaryText() }); } }, 'Save'),
      h('button', { class: 'btn small ghost', onclick: () => { LCH.saving = false; renderLaunch(); } }, 'Cancel'))
      : h('button', { class: 'btn small', title: 'Save this launch setup as a preset file', onclick: () => { LCH.saving = true; renderLaunch(); setTimeout(() => { const i = $('#lchPresetName'); if (i) i.focus(); }, 0); } }, ic('download'), 'Save as preset'),
    h('button', { class: 'btn small ghost', disabled: lmu !== 'menu' || lchLock(), title: lmu === 'menu' ? 'Take over everything LMU\'s menu has set now' : 'Open LMU\'s main menu to copy its setup',
      onclick: () => launchCall('launch/copy', {}).then(ok => { if (ok) toast('Copied from LMU'); }) }, ic('refresh'), 'Copy from LMU'),
    h('button', { class: 'btn small ghost', title: 'Presets are files: share them with your team, or put a teammate\'s preset file in this folder', onclick: () => api('launch/preset/folder') }, ic('folder'), 'Preset folder')) : null;
  const head = pageHead('Launch', 'Set up your session here, also with LMU closed. Start opens LMU if needed (without Easy Anti-Cheat), puts the setup into it and loads straight into the session.', presetBar);
  if (!D) { put(pane, head, h('div', { class: 'empty' }, h('b', null, LCH.error ? 'The Launch page could not be loaded' : 'Reading…'), LCH.error ? h('span', null, LCH.error) : null)); return; }
  const { d, team: pickedTeam, car: curCar, track: curTrack } = lchPicked();
  const lock = lchLock();
  const noCatalog = !(D.tracks || []).length || !(D.cars || []).length;
  const note = noCatalog ? h('div', { class: 'lch-note' }, 'Open LMU once with the app running (its main menu) so the app can read your cars and tracks. They stay known after that.',
    lmu === 'closed' ? h('button', { class: 'btn small', onclick: () => api('reset/launch').then(() => toast('Opening LMU…')).catch(e => toast(e.message, 'error')) }, ic('play'), 'Open LMU') : null) : null;

  // ---------- track
  const tracks = D.tracks || [];
  const venues = [...new Set(tracks.map(t => t.venue))].sort();
  const venue = LCH.venue || (curTrack ? curTrack.venue : venues[0]);
  const layouts = tracks.filter(t => t.venue === venue);
  const trackCard = h('section', { class: 'card' },
    cardTitle('Track', h('span', { class: 'muted small' }, curTrack ? lchTrackName(curTrack) : 'LMU\'s current track')),
    h('div', { class: 'lch-track' },
      h('select', { class: 'lch-sel', 'aria-label': 'Track', disabled: lock, onchange: e => { LCH.venue = e.target.value; e.target.blur(); renderLaunch(); } },
        venues.map(v => h('option', { value: v, selected: v === venue }, v))),
      h('div', { class: 'lch-chips', role: 'radiogroup', 'aria-label': 'Layout' },
        layouts.map(t => h('button', { class: 'lch-chip' + (curTrack && t.id === curTrack.id ? ' on' : ''), role: 'radio', 'aria-checked': String(!!curTrack && t.id === curTrack.id),
          title: t.event && t.event !== t.layout ? 'LMU\'s event: ' + t.event + (/ · (WEC|ELMS)$/.test(t.layout) ? '. LMU\'s WEC and ELMS versions of a circuit can differ, for example in pit lane and garages.' : '') : null,
          disabled: lock, onclick: () => { LCH.venue = null; lchEdit(x => { x.track = t.id; }); } }, t.layout, t.length_km ? h('small', null, t.length_km + ' km') : null)))));

  // ---------- car > livery
  const cars = D.cars || [];
  const teams = D.team_liveries || [];
  const classes = LCH_CLASS_ORDER.filter(c => cars.some(x => x.cls === c)).concat([...new Set(cars.map(x => x.cls))].filter(c => c && !LCH_CLASS_ORDER.includes(c)));
  if (!LCH.cls || !classes.includes(LCH.cls)) LCH.cls = (curCar && curCar.cls) || classes[0];
  const inClass = cars.filter(c => c.cls === LCH.cls);
  const models = [...new Set(inClass.map(c => c.model))].sort();
  if (!LCH.model || !models.includes(LCH.model)) LCH.model = curCar && curCar.cls === LCH.cls ? curCar.model : models[0];
  const ofModel = inClass.filter(c => c.model === LCH.model);
  // LMU's series ("WEC 2025", "ELMS 2026"): newest first, as filter chips
  const seriesList = [...new Set(ofModel.map(c => c.series).filter(Boolean))]
    .sort((a, b) => ((+(b.match(/\d{4}/) || [0])[0]) - (+(a.match(/\d{4}/) || [0])[0])) || a.localeCompare(b));
  if (LCH.seriesFor !== LCH.model) { LCH.seriesFor = LCH.model; LCH.series = ''; }
  const hasCustom = ofModel.some(c => c.custom) || teams.some(t => t.model === LCH.model);
  if (LCH.series && LCH.series !== 'custom' && !seriesList.includes(LCH.series)) LCH.series = '';
  if (LCH.series === 'custom' && !hasCustom) LCH.series = '';
  // "Custom": your team liveries and the Custom Team cars
  const liveries = ofModel.filter(c => !LCH.series || (LCH.series === 'custom' ? c.custom : c.series === LCH.series))
    .sort((a, b) => (a.custom - b.custom) || (b.season - a.season) || (a.series || '').localeCompare(b.series || '') || ((+a.number || 0) - (+b.number || 0)) || (a.livery || '').localeCompare(b.livery || ''));
  const teamsHere = teams.filter(t => t.model === LCH.model && (!LCH.series || LCH.series === 'custom'))
    .sort((a, b) => ((b.livery_id === d.team_livery) - (a.livery_id === d.team_livery)) || (!!b.pickable - !!a.pickable) || (a.name || '~').localeCompare(b.name || '~'));
  const thumb = c => h('div', { class: 'lch-thumb', style: { '--hue': String(([...c.model].reduce((a, ch) => a + ch.charCodeAt(0), 0) * 37) % 360) } }, h('b', null, c.number || '–'));
  const carCard = h('section', { class: 'card' },
    cardTitle('Car', h('span', { class: 'muted small' }, lchCarSummary(curCar, pickedTeam))),
    h('div', { class: 'seg lch-class', role: 'radiogroup', 'aria-label': 'Class' },
      classes.map(c => h('button', { class: c === LCH.cls ? 'on' : '', role: 'radio', 'aria-checked': String(c === LCH.cls),
        onclick: () => { LCH.cls = c; LCH.model = null; renderLaunch(); } }, c))),
    h('div', { class: 'lch-car' },
      h('div', { class: 'lch-models', 'data-keep': 'models-' + LCH.cls, role: 'listbox', 'aria-label': 'Car' },
        models.map(m => {
          const n = inClass.filter(c => c.model === m).length;
          return h('button', { class: 'lch-model' + (m === LCH.model ? ' on' : ''), role: 'option', 'aria-selected': String(m === LCH.model),
            onclick: () => { LCH.model = m; renderLaunch(); } }, h('span', null, m), h('small', null, n + (n === 1 ? ' livery' : ' liveries')));
        })),
      h('div', { class: 'lch-liveries' },
        h('div', { class: 'lch-liv-head' }, h('b', null, LCH.model || ''), h('span', { class: 'muted small' }, 'Pick a livery')),
        seriesList.length > 1 || hasCustom ? h('div', { class: 'lch-chips lch-series', role: 'radiogroup', 'aria-label': 'Series' },
          [['', 'All']].concat(hasCustom ? [['custom', 'Custom']] : []).concat(seriesList.map(x => [x, x])).map(([v, l]) =>
            h('button', { class: 'lch-chip small' + (LCH.series === v ? ' on' : ''), role: 'radio', 'aria-checked': String(LCH.series === v),
              onclick: () => { LCH.series = v; renderLaunch(); } }, l,
              h('small', null, String(!v ? ofModel.length : v === 'custom' ? ofModel.filter(c => c.custom).length + teams.filter(t => t.model === LCH.model).length : ofModel.filter(c => c.series === v).length))))) : null,
        h('div', { class: 'lch-liv-grid', 'data-keep': 'liveries-' + LCH.model + '-' + LCH.series },
          teamsHere.map(t => {
            const on = d.team_livery === t.livery_id, naming = LCH.naming === t.livery_id;
            const tcar = cars.find(c => c.id.toLowerCase() === t.vehicle.toLowerCase());
            return h('div', { class: 'lch-liv team' + (on ? ' on' : '') + (t.pickable ? ' pick' : ' nopick'), role: t.pickable ? 'button' : null, tabindex: t.pickable && !lock ? 0 : null,
                title: (t.team ? t.team + ' · ' : 'Team livery · ') + '#' + (t.number || '?') + (tcar && tcar.series ? ' · ' + tcar.series : ''),
                onclick: e => { if (!t.pickable || lock || naming || e.target.closest('.lch-link,.lch-x,input,.btn')) return; lchEdit(x => { x.team_livery = t.livery_id; x.car = t.vehicle; }); },
                onkeydown: e => { if (e.key === 'Enter' && e.target === e.currentTarget) e.currentTarget.click(); } },
              h('div', { class: 'lch-thumb team' }, ic('flag')),
              h('div', { class: 'lch-liv-text' },
                naming ? h('span', { class: 'lch-inline' },
                    h('input', { type: 'text', id: 'lchLiveryName', value: t.name || '', placeholder: 'Name this livery', maxlength: 60,
                      onkeydown: e => { if (e.key === 'Enter') e.target.nextSibling.click(); if (e.key === 'Escape') { LCH.naming = null; renderLaunch(); } } }),
                    h('button', { class: 'btn small', onclick: () => { const n = $('#lchLiveryName').value; LCH.naming = null; launchCall('launch/livery/name', { livery_id: t.livery_id, name: n }); } }, 'Save'))
                  : h('b', null, h('span', { class: 'nm' }, t.name || 'Team livery #' + (t.number || '?'))),
                h('span', null, (t.team || 'Team livery') + ' · #' + (t.number || '?') + ' · ',
                  h('span', { class: 'lch-link', onclick: () => { LCH.naming = naming ? null : t.livery_id; renderLaunch(); setTimeout(() => { const i = $('#lchLiveryName'); if (i) { i.focus(); i.select(); } }, 0); } },
                    naming ? 'Cancel' : t.name ? 'Rename' : 'Name it'))),
              t.current === false && !on ? h('button', { class: 'lch-x', type: 'button', title: 'Remove this livery from the list', 'aria-label': 'Remove',
                onclick: () => launchCall('launch/livery/forget', { livery_id: t.livery_id }) }, '×') : null);
          }),
          liveries.map(c => h('button', { class: 'lch-liv' + (curCar && c.id === curCar.id && !pickedTeam ? ' on' : ''), disabled: lock, title: c.desc,
              onclick: () => lchEdit(x => { x.car = c.id; x.team_livery = null; }) },
            thumb(c),
            h('div', { class: 'lch-liv-text' },
              h('b', null, h('span', { class: 'nm' }, c.custom ? 'Custom Team #397 · plain' : '#' + c.number + (c.livery ? ' · ' + c.livery : ''))),
              h('span', null, (c.series ? c.series + ' · ' : '') + (c.custom ? 'team liveries go on this car in LMU' : c.team))))))),
      ),
    h('p', { class: 'muted small lch-foot' }, 'Team liveries come from your teams in LMU\'s online service, which the app doesn\'t use. With the app running, click through your team liveries in LMU\'s own car picker: each one you click is added here, with its car, number and team, and stays selectable (also with LMU closed). Name it once to recognise it.'));

  // ---------- sessions
  const amounts = d.amounts || {};
  const sessCard = h('section', { class: 'card' },
    cardTitle('Sessions'),
    h('div', { class: 'lch-sessions' },
      LCH_SESS.map(([k, label]) => {
        const K = LCH_KEYS[k], on = !!amounts[k], dis = !on;
        return h('div', { class: 'lch-sess' + (on ? '' : ' off') },
          h('div', { class: 'lch-sess-head' }, h('b', null, label),
            swEl(on, v => lchEdit(x => { x.amounts[k] = v ? 1 : 0; }), label, lock)),
          K.length ? lchRow('Length', lchStep(K.length, { disabled: dis }))
            : lchRow('Length', lchNumIn(d.race_minutes, { step: 15, min: 1, max: 1440, def: 60, unit: 'min', label: 'Race length in minutes', disabled: dis, set: v => lchEdit(x => { x.race_minutes = v; }) })),
          lchRow('Start time', lchStep(K.start, { disabled: dis })),
          K.priv ? lchRow('Private', lchToggle(K.priv, 'Private ' + label), 'Only you on track in this session.') : null,
          K.formation ? lchRow('Start', lchStep(K.formation, { disabled: dis })) : null,
          K.grid ? lchRow('Grid position', lchStep(K.grid, { disabled: dis })) : null,
          lchRow('Starting grip', lchPick(LCH_GRIP, d.grip[k], v => lchEdit(x => { x.grip[k] = v; }), { disabled: dis }), 'How much rubber is on the track at the start.'),
          lchRow('RealRoad time scale', lchPick(LCH_SCALE.map((l, i) => [i, l]), d.scale[k], v => lchEdit(x => { x.scale[k] = v; }), { disabled: dis }),
            'How fast the track rubbers in and changes. Static: the grip stays as it starts.'));
      })));

  // ---------- weather: one for the whole session, or one per part of it (LMU's weather slots: start ... finish)
  const W = d.weather[LCH.wx] || null;
  const SLOTS = ['Start', '25%', '50%', '75%', 'Finish'];
  const wxSet = patch => lchEdit(x => {
    const cur = Object.assign({ sky: 0, rain: 0, temp: 22 }, x.weather[LCH.wx] || {});
    // a quick weather or a change of the whole session: every slot
    if (cur.slots) cur.slots = cur.slots.map(sl => Object.assign({}, sl, patch));
    x.weather[LCH.wx] = Object.assign(cur, patch);
  });
  const slotSet = (i, patch) => lchEdit(x => {
    const cur = x.weather[LCH.wx];
    cur.slots = cur.slots.map((sl, j) => j === i ? Object.assign({}, sl, patch) : sl);
    if (i === 0) Object.assign(cur, patch);
  });
  const perSlot = !!(W && W.slots);
  const skyList = LCH_SKY.map((l, i) => [i, lchLearned('WNV_SKY', i) || l]);
  const rainList = Array.from({ length: 11 }, (_, i) => [i * 10, i * 10 + '%']);
  const wxCard = h('section', { class: 'card' },
    cardTitle('Weather', h('div', { class: 'seg small', role: 'tablist' },
      LCH_SESS.map(([k, l]) => h('button', { class: LCH.wx === k ? 'on' : '', role: 'tab', 'aria-selected': String(LCH.wx === k), onclick: () => { LCH.wx = k; renderLaunch(); } }, l)))),
    h('div', { class: 'lch-wx-presets' },
      h('span', { class: 'muted small' }, 'Quick:'),
      [['Sunny', { sky: 0, rain: 0 }], ['Cloudy', { sky: 4, rain: 0 }], ['Rain', { sky: 8, rain: 100 }]].map(([l, p]) =>
        h('button', { class: 'btn small ghost', disabled: lock, onclick: () => wxSet(p) }, l)),
      h('button', { class: 'btn small ghost', disabled: lock || !W, title: 'Use the weather LMU has set for this session', onclick: () => lchEdit(x => { delete x.weather[LCH.wx]; }) }, 'As in LMU'),
      W ? h('span', { class: 'lch-wx-mode' }, swEl(perSlot, on => lchEdit(x => {
          const cur = x.weather[LCH.wx];
          if (on) cur.slots = SLOTS.map(() => ({ sky: cur.sky || 0, rain: cur.rain || 0, temp: cur.temp == null ? 22 : cur.temp }));
          else delete cur.slots;
        }), 'Changes during the session', lock), h('span', { class: 'small' }, 'Changes during the session')) : null),
    !W ? h('p', { class: 'muted' }, 'As LMU has it set. Pick a quick weather above to set your own.')
      : perSlot ? h('div', { class: 'lch-wx' },
        W.slots.map((sl, i) => h('div', { class: 'lch-slot' },
          h('span', { class: 'lch-slot-t' }, SLOTS[i] || 'Slot ' + (i + 1)),
          h('div', { class: 'lch-sky', 'data-sky': String(sl.sky || 0) }),
          h('small', { class: 'muted' }, 'Sky'), lchPick(skyList, sl.sky, v => slotSet(i, { sky: v })),
          h('small', { class: 'muted' }, 'Rain chance'), lchPick(rainList, sl.rain, v => slotSet(i, { rain: v })),
          h('small', { class: 'muted' }, 'Temperature'), lchNumIn(sl.temp, { step: 1, min: -20, max: 60, def: 22, unit: '°C', label: SLOTS[i] + ' temperature in °C', set: v => slotSet(i, { temp: v }) }))))
      : h('div', { class: 'lch-wx1' },
        h('div', { class: 'lch-sky', 'data-sky': String(W.sky || 0) }),
        lchRow('Sky', lchPick(skyList, W.sky, v => wxSet({ sky: v }))),
        lchRow('Rain chance', lchPick(rainList, W.rain, v => wxSet({ rain: v }))),
        lchRow('Temperature', lchNumIn(W.temp, { step: 1, min: -20, max: 60, def: 22, unit: '°C', label: 'Temperature in °C', set: v => wxSet({ temp: v }) })),
        h('p', { class: 'muted small' }, 'The same all through the session. Switch on "Changes during the session" to set the start, 25%, 50%, 75% and finish apart.')));

  // ---------- opponents & rules
  const rawClasses = [...new Set(cars.map(c => c.cls_raw === 'Hypercar' ? 'Hyper' : c.cls_raw).filter(Boolean))].sort();
  const chosen = Array.isArray(d.classes) ? d.classes : [];
  const pickClass = c => lchEdit(x => { const cur = Array.isArray(x.classes) ? x.classes : []; x.classes = cur.includes(c) ? cur.filter(y => y !== c) : cur.concat([c]); });
  const oppCard = h('section', { class: 'card' },
    cardTitle('Opponents'),
    h('div', { class: 'lch-chips' },
      rawClasses.map(c => h('button', { class: 'lch-chip' + (chosen.includes(c) ? ' on' : ''), disabled: lock, onclick: () => pickClass(c) }, c === 'Hyper' ? 'Hypercar' : c.replace('_', ' ')))),
    lchRow('Fill the grid', swEl(!!d.full_grid, v => lchEdit(x => { x.full_grid = v; }), 'Fill the grid', lock || !chosen.length),
      'A full season grid of the chosen classes; off = one car per model.'),
    lchRow('Number of opponents', lchStep('SESSSET_Num_Opponents')),
    lchRow('Opponent difficulty', lchStep('SESSSET_AI_Strength')));
  const rulesCard = h('section', { class: 'card' },
    cardTitle('Car & rules'),
    lchRow('Damage', lchStep('SESSSET_Damage_Multi')),
    lchRow('Tyre wear', lchStep('SESSSET_Tire_Wear')),
    lchRow('Tyre warmers', lchToggle('SESSSET_tire_warmers', 'Tyre warmers')),
    lchRow('Available tyres', lchStep('SESSSET_tires_available_in_garage')),
    lchRow('Fuel usage', lchStep('SESSSET_Fuel_Usage')));
  // LMU's Advanced options (assists are left to the driver in LMU)
  const advCard = h('section', { class: 'card' },
    cardTitle('Advanced'),
    lchRow('Time scale', lchStep('SESSSET_race_timescale')),
    lchRow('Flag rules', lchStep('SESSSET_flag_rules')),
    lchRow('Track limits rules', lchStep('SESSSET_cut_rules')),
    lchRow('Mechanical failures', lchStep('SESSSET_Mech_Failures')),
    lchRow('AI aggression', lchStep('SESSSET_AI_Aggression')),
    lchRow('Track limits points allowed', lchStep('SESSSET_cuts_allowed')),
    h('p', { class: 'muted small' }, 'The names of these options are the app\'s own until it has seen LMU\'s menu with them; then LMU\'s words show.'));
  // ---------- tabs and start bar
  const onSess = LCH_SESS.filter(([k]) => amounts[k]).map(([, l]) => l);
  const S = d.settings || {};
  const tabs = [['car', 'Track & car', (curTrack ? curTrack.layout : 'LMU\'s track') + ' · ' + (curCar ? curCar.model : 'LMU\'s car')],
    ['sessions', 'Sessions', onSess.join(', ') || 'none on'],
    ['weather', 'Weather', LCH_SESS.some(([k]) => d.weather[k]) ? (LCH_SESS.some(([k]) => d.weather[k] && d.weather[k].slots) ? 'set · changing' : 'set') : 'as in LMU'],
    ['rules', 'Opponents & rules', chosen.length ? chosen.map(c => c === 'Hyper' ? 'Hypercar' : c).join(', ') : 'no opponents'],
    ['advanced', 'Advanced', lchLabel('SESSSET_flag_rules', S.SESSSET_flag_rules) + ' · ' + lchLabel('SESSSET_Mech_Failures', S.SESSSET_Mech_Failures) + ' failures']];
  if (!tabs.some(t => t[0] === LCH.tab)) LCH.tab = 'car';
  const body = { car: [trackCard, carCard], sessions: [sessCard], weather: [wxCard],
    rules: [h('div', { class: 'grid2' }, oppCard, rulesCard)], advanced: [h('div', { class: 'grid2' }, advCard)] }[LCH.tab];
  const status = D.busy || D.progress || (lmu === 'closed' ? 'LMU will be started' : lmu === 'menu' ? 'LMU is in its menu' : lmu === 'session' || lmu === 'loading' ? 'LMU is in a session' : lmu === 'other' ? 'LMU is in another mode' : 'LMU is starting');
  const teamUnknown = pickedTeam && !pickedTeam.pickable;
  const canStart = !D.busy && !LCH.pending && onSess.length > 0 && !teamUnknown;
  const bar = h('div', { class: 'lch-bar' },
    h('div', { class: 'lch-bar-text' },
      h('b', null, curTrack ? lchTrackName(curTrack) : 'LMU\'s current track'),
      h('span', null, lchCarSummary(curCar, pickedTeam)),
      D.error ? h('span', { class: 'bad' }, D.error)
        : h('span', { class: 'muted' }, !onSess.length ? 'Switch on at least one session' : lmu === 'session' || lmu === 'loading' ? 'Start waits until LMU is back in its main menu' : onSess.join(' · '))),
    h('span', { class: 'lch-lmu ' + (D.busy ? 'busy' : lmu) }, status),
    h('button', { class: 'btn primary lch-start', disabled: !canStart, onclick: () => launchCall('launch/start', {}) }, ic('play'), D.busy ? 'Starting…' : 'Start session'));
  put(pane, head,
    h('div', { class: 'lch-tabs', role: 'tablist', 'aria-label': 'Launch sections' },
      tabs.map(([k, l, sub]) => h('button', { class: 'lch-tab' + (LCH.tab === k ? ' on' : ''), role: 'tab', 'aria-selected': String(LCH.tab === k),
        onclick: () => { LCH.tab = k; pane.scrollTop = 0; renderLaunch(); } }, h('b', null, l), h('span', null, sub)))),
    note,
    h('div', { class: 'stack lch' + (LCH.pending ? ' pending' : '') }, body),
    bar);
  pane.scrollTop = keep;
}
function lchSummaryText() {
  const { d, team, car, track } = lchPicked();
  const s = LCH_SESS.filter(([k]) => (d.amounts || {})[k]).map(([, l]) => l).join(', ');
  return [track ? lchTrackName(track) : '', car ? lchCarSummary(car, team) : '', s].filter(Boolean).join(' · ');
}

(async function init() {
  wire();
  try {
    await refresh();
    await resetRefresh();
  }
  catch (e) { toast('Cannot reach the app backend: ' + e.message, 'error'); }
  setSection('reset');
  finishSplash();
  setInterval(() => api('ping').catch(() => {}), 5000);
  setInterval(() => { if (!document.hidden) resetRefresh(); }, 500);
  loggerRefresh();
  setInterval(() => { if (!document.hidden && (loggerVisible() || Date.now() - LGT.at > 5000)) loggerRefresh(); }, 1000);
  setInterval(() => { if (!document.hidden && UI.tab === 'reset-bop') bopLoad(false); }, 3000);
  setInterval(() => { if (!document.hidden && UI.tab === 'reset-launch') launchLoad(false); }, 3000);   // v0.21.0: follow LMU's menu

  document.addEventListener('visibilitychange', () => { if (!document.hidden) api('ping').catch(() => {}); });
  // tell the app that the page was closed (only used when it runs in a normal browser tab)
  window.addEventListener('pagehide', () => { try { navigator.sendBeacon('/api/bye?t=' + encodeURIComponent(TOKEN)); } catch (e) { /* ignore */ } });
})();

window.__studio = { get S() { return S; }, get RS() { return RS; }, UI, refresh };   // handy for debugging / tests
})();
