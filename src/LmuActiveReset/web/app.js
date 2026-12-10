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
};
function ic(name) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'ic'); s.innerHTML = ICONS[name] || '';
  return s;
}
const put = (el, ...kids) => { el.replaceChildren(...kids.flat(Infinity).filter(k => k !== null && k !== undefined && k !== false)); return el; };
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
async function setAccent(name) {
  S.settings.accent = name;
  renderChrome();
  try { await api('settings', { accent: name }); } catch (e) { /* ignore */ }
}
function renderChrome() {
  if (!S) return;
  document.documentElement.dataset.theme = S.settings.theme === 'light' ? 'light' : 'dark';
  const accent = ACCENTS[S.settings.accent] ? S.settings.accent : 'cyan';
  if (accent === 'cyan') delete document.documentElement.dataset.accent; else document.documentElement.dataset.accent = accent;
  try { localStorage.setItem('ar.theme', document.documentElement.dataset.theme); localStorage.setItem('ar.accent', accent); } catch (e) { /* ignore */ }
  $('#themeBtn').replaceChildren(ic(S.settings.theme === 'light' ? 'moon' : 'sun'));
  $('#versionChip').textContent = 'v' + S.version;
  document.title = S.app || 'LMU Active Reset';
  $('#versionChip').title = 'About ' + document.title;
}

/* ------------------------------------------------------------------ tabs */
function setTab(t) {
  UI.tab = t;
  if (t.startsWith('reset-')) UI.resetTab = t;
  document.querySelectorAll('.tab').forEach(b => b.classList.toggle('active', b.dataset.tab === t));
  document.querySelectorAll('.pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + t));
  if (S) renderPane(t);
}
function renderPane(t) {
  if (t === 'reset-telemetry') { renderTelemetry(); return; }   // needs nothing from the reset state
  if (t === 'reset-logger') { renderLogger(); loggerRefresh(); return; }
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

/* ------------------------------------------------------------------ settings */
function renderSettingsGeneral() {
  const theme = S.settings.theme === 'light' ? 'light' : 'dark';
  let splashOn = true;
  try { splashOn = localStorage.getItem('ar.splash') !== 'off'; } catch (e) { /* ignore */ }
  const set = RS ? RS.settings : null;
  const seg = (value, label, icon) => h('button', { class: 'seg' + (theme === value ? ' active' : ''), onclick: () => {
    if (theme !== value) $('#themeBtn').click();
    setTimeout(renderSettingsGeneral, 30);
  } }, ic(icon), label);
  const pane = $('#pane-reset-settings');
  if (!pane || !S) return;
  const keep = pane.scrollTop;
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Settings'), h('p', { class: 'lead' }, 'Settings for the whole app. The Active Reset options are on their own pages.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Appearance')),
        h('div', { class: 'seg-row' }, seg('dark', 'Dark', 'moon'), seg('light', 'Light', 'sun')),
        h('div', { class: 'swatches', role: 'radiogroup', 'aria-label': 'Accent colour' },
          Object.entries(ACCENTS).map(([k, [dark, light, label]]) => {
            const on = (S.settings.accent || 'cyan') === k;
            return h('button', { class: 'swatch' + (on ? ' active' : ''), role: 'radio', 'aria-checked': String(on),
              style: '--sw: ' + (theme === 'light' ? light : dark), title: label + ' accent',
              onclick: () => { if (!on) setAccent(k).then(renderSettingsGeneral); } }, h('i'), label);
          })),
        h('label', { class: 'switch-row' },
          h('input', { type: 'checkbox', checked: splashOn, onchange: e => { try { localStorage.setItem('ar.splash', e.target.checked ? 'on' : 'off'); } catch (er) { /* ignore */ } } }),
          h('i', { class: 'switch' }), h('span', null, 'Show the start animation')),
        h('p', { class: 'hint' }, 'Updates and the version history are on the Updates page.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Le Mans Ultimate folder'),
          set ? h('span', { class: 'rs-pill ' + (set.lmu_folder_ok ? 'ok' : 'warn') }, set.lmu_folder_ok ? 'Found' : 'Not found') : null),
        h('div', { class: 'rs-path' }, set ? (set.lmu_folder || 'Not found yet.') : '…'),
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn small', onclick: async () => { await resetApi('reset/detect', {}); renderSettingsGeneral(); } }, ic('search'), 'Find automatically'),
          h('button', { class: 'btn small', onclick: () => chooseLmuFolder().then(renderSettingsGeneral) }, ic('folder'), 'Choose folder…')),
        h('p', { class: 'hint' }, 'Used by Open LMU without EAC and by Active Reset.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Help & support')),
        h('p', null, 'Something not working? Press ', h('b', null, 'Copy log'), ' and send it to whoever helps you. It contains the app ',
          'and Windows version, the Active Reset status and the latest log lines - your Windows user name is left out.'),
        h('div', { class: 'rs-actions' }, supportButton(),
          h('button', { class: 'btn', onclick: () => api('support/reveal', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Show log file')))),
    aboutCard());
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
  return h('section', { class: 'card about-card', style: { marginTop: '12px' } },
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
function renderUpdates() {
  const pane = $('#pane-reset-updates');
  if (!pane || !S) return;
  if (!UPD.list && !UPD.loading && !UPD.error) { loadReleases(false); return; }
  const u = S.update || {};
  const busy = ['checking', 'downloading', 'starting'].includes(u.status);
  const installing = u.status === 'downloading' || u.status === 'starting';
  const pct = u.size > 0 ? Math.min(100, Math.round(100 * u.done / u.size)) : 0;
  const keep = pane.scrollTop;
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Updates'),
      h('p', { class: 'lead' }, 'Check for a new version, see what changed in each version, or go back to an earlier one. ',
        'Your settings, sounds and saved checkpoints are kept.')),
    h('section', { class: 'card upd-now' },
      h('div', { class: 'card-title' }, h('span', null, 'This version'),
        h('span', { class: 'rs-pill ' + (u.status === 'available' ? 'warn' : u.status === 'error' ? 'bad' : 'ok') },
          u.status === 'available' ? 'Update available' : u.status === 'error' ? 'Check failed' : busy ? 'Working…' : 'Installed')),
      h('div', { class: 'upd-version' }, h('b', null, 'v' + S.version), h('span', { class: 'muted' }, S.app || 'LMU Active Reset')),
      h('p', { class: 'muted small' }, updateText(u) || 'Not checked yet.'),
      installing ? h('div', null, h('p', { class: 'small' }, (u.status === 'starting' ? 'Starting the setup for ' : 'Downloading ') + u.version + '…' +
        (u.status === 'downloading' ? ' ' + pct + ' %' + (u.size ? ' of ' + fmtMB(u.size) : '') : '')),
        h('div', { class: 'update-progress' }, h('i', { style: { width: (u.status === 'starting' ? 100 : pct) + '%' } }))) : null,
      u.error && u.status !== 'error' ? h('p', { class: 'hint bad' }, u.error) : null,
      h('div', { class: 'rs-actions' },
        ibtn('btn', 'refresh', 'Check for updates', async () => {
          try { const r = await api('update/check', {}); S.update = r; renderUpdate(r); loadReleases(true); } catch (e) { toast(e.message, 'error'); }
        }, { disabled: busy }),
        u.status === 'available' ? ibtn('btn primary', 'download', 'Install version ' + u.version, installUpdate, { disabled: busy }) : null),
      h('label', { class: 'switch-row' },
        h('input', { type: 'checkbox', checked: S.settings.update_check !== false, onchange: async e => {
          S.settings.update_check = e.target.checked;
          try { await api('settings', { update_check: e.target.checked }); } catch (er) { /* ignore */ }
          setTimeout(pollUpdate, 1500);
        } }),
        h('i', { class: 'switch' }), h('span', null, 'Check for updates automatically')),
      h('p', { class: 'hint' }, 'The automatic check runs when the app starts and every 6 hours, and offers full releases only. ',
        'Pre-releases (test versions) are in the list below and can be installed from there.')),
    h('section', { class: 'card upd-history' },
      h('div', { class: 'card-title' }, h('span', null, 'Version history'),
        ibtn('btn small', 'refresh', UPD.loading ? 'Loading…' : 'Refresh', () => loadReleases(true), { disabled: UPD.loading })),
      UPD.error ? h('p', { class: 'hint bad' }, UPD.error) : null,
      !UPD.list && UPD.loading ? h('p', { class: 'muted small' }, 'Loading the versions from GitHub…') : null,
      UPD.list && !UPD.list.length ? h('p', { class: 'muted small' }, 'No versions found.') : null,
      (UPD.list || []).map(r => {
        const open = UPD.open.has(r.version);
        const action = r.installed ? null : !r.installable ? h('span', { class: 'muted small' }, 'No setup')
          : ibtn('btn small' + (r.newer ? ' primary' : ''), r.newer ? 'download' : 'undo', r.newer ? 'Update to this version' : 'Go back to this version',
              () => installVersion(r), { disabled: busy });
        return h('div', { class: 'upd-row' + (r.installed ? ' current' : '') },
          h('div', { class: 'upd-main' },
            h('b', null, 'v' + r.version),
            r.installed ? h('span', { class: 'rs-pill ok' }, 'Installed') : null,
            r.latest ? h('span', { class: 'rs-pill warn' }, 'Latest') : null,
            r.prerelease ? h('span', { class: 'rs-pill wait' }, 'Pre-release') : null,
            h('span', { class: 'muted small upd-date' }, fmtDay(r.date))),
          h('div', { class: 'upd-btns' },
            h('button', { class: 'btn small', onclick: () => { open ? UPD.open.delete(r.version) : UPD.open.add(r.version); renderUpdates(); } },
              open ? 'Hide changes' : 'What\'s new'),
            action),
          open ? h('div', { class: 'update-notes upd-notes' }, notesView(r.notes)) : null);
      })));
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
    const next = await api('reset/state');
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
    ['LMU running without Easy Anti-Cheat', game.running && !game.eac],
    [set.all_sessions ? 'Offline session, driving' : 'Offline Practice, driving', ['starting', 'active', 'paused'].includes(phase)],
    ['Connected to the car', active],
    ['Checkpoint saved', cp || pit],
  ];
  let next = steps.findIndex(s => !s[1]);
  put(pane,
    h('div', { class: 'pane-head rs-head' },
      h('div', null, h('h2', null, 'Active Reset'),
        h('p', { class: 'lead' }, 'Save your car, drive a corner or a sector, and jump back to try again. ' +
          (basic ? 'Offline Practice only.' : set.all_sessions ? 'Offline sessions only; only your own car is reset.' : 'Offline Practice only.'))),
    ),
    h('section', { class: 'rs-launch' + (game.eac ? ' bad' : '') },
      h('div', { class: 'rs-launch-text' },
        h('b', null, game.eac ? 'LMU is running with Easy Anti-Cheat' : game.running ? 'Le Mans Ultimate is running' : game.launching ? (game.stage || 'Starting Le Mans Ultimate…') : 'Start Le Mans Ultimate without Easy Anti-Cheat'),
        h('span', { class: 'muted small' }, set.lmu_folder_ok ? h('span', null, 'From ', h('code', null, set.lmu_folder), '  ') : 'LMU folder not found.  ',
          h('a', { href: '#', onclick: e => { e.preventDefault(); chooseLmuFolder(); } }, set.lmu_folder_ok ? 'Change' : 'Choose folder'),
          set.lmu_folder_ok ? null : h('span', null, '  ·  ', h('a', { href: '#', onclick: e => { e.preventDefault(); resetApi('reset/detect', {}); } }, 'Find automatically')))),
      h('button', { class: 'btn primary rs-big', disabled: game.running || game.launching || !set.lmu_folder_ok, onclick: () => resetApi('reset/launch', {}) },
        ic('external'), h('span', null, game.running ? 'LMU is open' : game.launching ? 'Starting…' : 'Open LMU without EAC'))),
    game.error ? h('div', { class: 'rs-banner bad' }, ic('x'), h('span', null, game.error)) : null,
    !RS.runtime.ok ? h('div', { class: 'rs-banner bad' }, ic('x'), h('span', null, RS.runtime.problem)) : null,
    basic ? h('div', { class: 'rs-banner basic', title: 'The exact restore is made for specific LMU versions and comes back by itself when it supports yours (for example after an app update).' },
      ic('bolt'), h('div', null, h('b', null, 'Position restore'), ' - for this LMU version Active Reset uses the position restore: position, direction, speed and gear, ',
      'and the car values it has learned (fuel, energy, temperatures, tyre wear, pit limiter - see Restore); ', h('b', null, 'not damage'),
      '. Offline Practice, on track.')) : null,
    h('div', { class: 'rs-grid rs-over' },
      h('section', { class: 'card rs-status ' + cls },
        h('div', { class: 'card-title' }, h('span', null, 'Status'), h('span', { class: 'rs-pill ' + cls }, label)),
        h('div', { class: 'rs-message' }, st.message || 'Waiting for Le Mans Ultimate…'),
        st.detail ? h('div', { class: 'rs-detail muted small' }, st.detail) : null,
        st.readiness ? h('div', { class: 'rs-readiness small' }, st.readiness) : null,
        st.restart_lmu ? h('ol', { class: 'rs-steps' },
          h('li', null, 'Close the ', h('b', null, 'Sector'), ' app completely (also from the system tray) and any other copy of Active Reset.'),
          h('li', null, 'Quit Le Mans Ultimate.'),
          h('li', null, 'Start it again with ', h('b', null, 'Open LMU without EAC'), ' - Active Reset connects by itself when you drive.')) : null,
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn primary rs-big', disabled: !active || !!UI.rsBusy, onclick: () => resetAction('save') },
            ic('flag'), h('span', null, UI.rsBusy === 'save' ? 'Saving…' : 'Save checkpoint'), keyHint(set.save_key)),
          h('button', { class: 'btn rs-big', disabled: (!pit && (!active || !cp)) || !!UI.rsBusy, onclick: () => resetAction('restore') },
            ic('undo'), h('span', null, UI.rsBusy === 'restore' ? 'Restoring…' : 'Restore'), keyHint(set.restore_key))),
        h('p', { class: 'hint' }, 'The keys work while LMU is the active window. ',
          set.save_button || set.restore_button ? 'Your wheel buttons work at any time while connected.' : 'Wheel buttons can be set under Controls.')),
      h('section', { class: 'card rs-cp' },
        h('div', { class: 'card-title' }, h('span', null, 'Checkpoint')),
        cp ? h('div', { class: 'rs-cp-body' },
          h('div', { class: 'rs-big-num' }, st.saved_speed_kmh != null ? Math.round(st.saved_speed_kmh) : '–', h('small', null, ' km/h')),
          h('div', { class: 'muted' }, RS.saved_name && basic ? 'Saved checkpoint “' + RS.saved_name + '”' : 'Saved ' + agoText(st.saved_at)),
          h('div', { class: 'rs-kv' }, h('span', null, 'Restores'), h('b', null, String(st.restore_count || 0))),
          h('div', { class: 'rs-kv', title: kindHelp }, h('span', null, 'Type'), h('b', null, kind)))
          : pit ? h('div', { class: 'rs-cp-body' },
            h('div', { class: 'rs-big-num' }, st.pit_saved_speed_kmh != null ? Math.round(st.pit_saved_speed_kmh) : '–', h('small', null, ' km/h')),
            h('div', { class: 'muted' }, RS.saved_name ? 'Saved checkpoint “' + RS.saved_name + '”' : 'From before the pits'),
            h('div', { class: 'rs-kv' }, h('span', null, 'Restores'), h('b', null, String(st.pit_restores || 0))),
            h('div', { class: 'rs-kv', title: kindHelp }, h('span', null, 'Type'), h('b', null, kind)),
            h('div', { class: 'muted small' }, RS.saved_name ? 'Restored exactly when it was kept with Sector\'s exact copy, otherwise as a position restore with its car values.'
              : 'LMU rebuilt the car in the garage. Restore brings you back here with the saved car values; save again on track for the exact restore.'))
          : h('div', { class: 'muted rs-cp-none' }, 'No checkpoint yet. Drive to where you want to start, then press ', keyHint(set.save_key), '.')),
      h('section', { class: 'card rs-game' },
        h('div', { class: 'card-title' }, h('span', null, 'Le Mans Ultimate'),
          h('span', { class: 'rs-pill ' + (game.eac ? 'bad' : game.running ? 'ok' : game.launching ? 'wait' : 'idle') },
            game.eac ? 'Running with EAC' : game.running ? 'Running' : game.launching ? 'Starting…' : 'Not running')),
        h('ol', { class: 'rs-steps two' }, steps.map(([t, ok], i) => h('li', { class: ok ? 'done' : (i === next ? 'next' : '') },
          h('span', { class: 'rs-step-ic' }, ok ? ic('check') : String(i + 1)), h('span', null, t))))),
      h('section', { class: 'card rs-log' },
        h('div', { class: 'card-title' }, h('span', null, 'Activity'),
          (phase === 'error' || phase === 'stopped') ? h('button', { class: 'btn small', onclick: () => resetApi('reset/reconnect', {}) }, ic('refresh'), 'Reconnect') : null),
        h('div', { class: 'rs-events-wrap' },
          RS.events.length ? h('ul', { class: 'rs-events' }, RS.events.slice(0, 40).map(e => h('li', { class: e.kind },
            h('span', { class: 'muted small' }, new Date(e.t).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })),
            h('span', null, e.message, e.detail ? h('small', { class: 'rs-ev-detail' }, e.detail) : null))))
            : h('p', { class: 'muted' }, 'Nothing has happened yet.'))),
      h('section', { class: 'card rs-attempts-card' },
        h('div', { class: 'card-title' }, h('span', null, 'Attempt timer'),
          h('button', { class: 'btn small', onclick: () => setTab('reset-log') }, ic('clock'), 'Practice log')),
        attemptBox())));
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
  const finishInput = h('input', { type: 'number', id: 'rsFinish', min: 20, max: 20000, step: 10, value: Math.round(A.finish_m || 400) });
  const saveFinish = () => { const m = parseFloat(finishInput.value); if (isFinite(m)) resetApi('reset/finish', { m }); };
  finishInput.addEventListener('change', saveFinish);
  finishInput.addEventListener('keydown', e => { if (e.key === 'Enter') { saveFinish(); finishInput.blur(); } });
  const table = cp => h('table', { class: 'rs-log-table' },
    h('thead', null, h('tr', null, h('th', null, '#'), h('th', null, 'From'), h('th', null, 'Time'), h('th', null, 'To best'), h('th', null, 'Result'),
      h('th', null, 'Started'))),
    h('tbody', null, cp.attempts.map(a => h('tr', { class: (a.best ? 'best ' : '') + a.state },
      h('td', null, String(a.no)), h('td', null, a.from === 'save' ? 'Save' : 'Restore'),
      h('td', { class: 'num' }, a.state === 'running' ? fmtSec(a.running_s) : fmtSec(a.time)),
      h('td', { class: 'num' }, a.best ? 'Best' : fmtDelta(a.delta)),
      h('td', null, ATTEMPT_STATE[a.state] || a.state),
      h('td', { class: 'muted' }, new Date(a.start).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false }))))));
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Practice log'),
      h('p', { class: 'lead' }, 'Every checkpoint with all its attempts. An attempt starts when you save or restore and is timed until the car has ',
        'driven the finish distance past the checkpoint. Restoring earlier counts as an attempt that did not finish.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Finish of an attempt')),
        h('div', { class: 'rs-finish' },
          h('label', null, finishInput, h('span', null, 'metres after the checkpoint')),
          h('button', { class: 'btn small', title: 'Drive to the point where an attempt should end, then press this', onclick: () => resetApi('reset/finish', { here: true }) },
            ic('flag'), 'Set at the car\'s position')),
        h('p', { class: 'hint' }, 'Tip: save the checkpoint before the corner, drive to the exit and press ', h('b', null, 'Set at the car\'s position'),
          '. Times come from LMU\'s position data and are accurate to a few hundredths of a second - good for comparing your attempts.'),
        A.problem ? h('p', { class: 'hint bad' }, A.problem) : null),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Log')),
        h('p', { class: 'muted' }, cps.length ? cps.length + (cps.length === 1 ? ' checkpoint' : ' checkpoints') + ' · ' +
          cps.reduce((n, c) => n + c.attempts.length, 0) + ' attempts this session' : 'Nothing logged yet.'),
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn', disabled: !cps.length, onclick: async () => {
            try { const r = await api('reset/log-export', {}); toast('Saved ' + r.path.split(/[\\/]/).pop(), 'ok'); } catch (e) { toast(e.message, 'error'); } } },
            ic('download'), 'Export as CSV'),
          h('button', { class: 'btn danger', disabled: !cps.length, onclick: () => resetApi('reset/log-clear', {}) }, ic('x'), 'Clear log')))),
    cps.length ? cps.map(cp => h('section', { class: 'card rs-log-cp' },
      h('div', { class: 'card-title' }, h('span', null, 'Checkpoint ' + cp.no),
        h('span', { class: 'muted small' }, (cp.speed_kmh != null ? Math.round(cp.speed_kmh) + ' km/h · ' : '') + 'finish ' + Math.round(cp.finish_m) + ' m · ' +
          cp.restores + (cp.restores === 1 ? ' restore' : ' restores') + ' · best ' + fmtSec(cp.best) + (cp.avg != null ? ' · average ' + fmtSec(cp.avg) : ''))),
      table(cp)))
      : h('div', { class: 'empty' }, h('b', null, 'No attempts yet'), h('span', null, 'Save a checkpoint in an offline session and drive.')));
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
      h('div', null, h('b', null, title)),
      capturing ? h('span', { class: 'rs-capture' }, 'Press the button on your wheel…')
        : (b ? h('span', { class: 'rs-key wide' }, b.label) : h('span', { class: 'muted' }, 'Not set')),
      h('div', { class: 'rs-bind-btns' },
        capturing ? h('button', { class: 'btn small', onclick: () => resetApi('reset/capture-cancel', {}) }, 'Cancel')
          : h('button', { class: 'btn small', onclick: () => resetApi('reset/capture', { action: which }) }, b ? 'Change' : 'Set button'),
        b && !capturing ? h('button', { class: 'btn small danger', title: 'Remove', onclick: () => resetApi('reset/clear-button', { action: which }) }, ic('x')) : null));
  };
  put($('#pane-reset-controls'),
    h('div', { class: 'pane-head' }, h('h2', null, 'Controls'),
      h('p', { class: 'lead' }, 'Choose how you save and restore checkpoints while driving: keyboard keys, buttons on your wheel or button box, or both.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Keyboard')),
        keyRow('save', 'Save checkpoint'), keyRow('restore', 'Restore checkpoint'),
        h('p', { class: 'hint' }, 'Single keys only (no Ctrl, Alt or Shift). The keys only work while LMU is the active window, so pick keys LMU does not use. Changes apply immediately.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Wheel & button box')),
        btnRow('save', 'Save checkpoint'), btnRow('restore', 'Restore checkpoint'),
        RS.capture_note ? h('p', { class: 'hint bad' }, RS.capture_note) : null,
        RS.devices_problem ? h('p', { class: 'hint bad' }, RS.devices_problem) : null,
        h('p', { class: 'hint' }, RS.devices.length ? 'Detected: ' + RS.devices.join(', ') + '.' : 'No wheel or controller detected right now. Is it switched on and connected?',
          ' Every button can be used, also while LMU is the active window. The app only reads the buttons; LMU keeps using the wheel as normal.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Sounds')),
        rsSwitch(s.sound, on => resetApi('reset/sound', { on }), 'Play a sound when a checkpoint is saved, restored or rejected'),
        soundRow('save', 'Checkpoint saved'), soundRow('restore', 'Checkpoint restored'), soundRow('rejected', 'Rejected'),
        h('p', { class: 'hint' }, 'Use your own sound: WAV, MP3, M4A, AAC, WMA or FLAC. The app keeps a converted copy (the first ',
          h('b', null, '5 seconds'), '), so you can move or delete the original file. A new sound is used straight away, also while you drive. ',
          'Each sound has its own volume (0-150%; 100% = as recorded), for the default tones and your own files alike - you hear it after you let go of the slider.'))));
  stackCols($('#pane-reset-controls .rs-grid.two'), [0, 2]);
}

/* the position restore: when it is used, its options and what it has learned about the car */
function renderResetRestore() {
  const pane = $('#pane-reset-restore');
  if (!pane || !RS) return;
  const s = RS.settings, st = RS.status || {};
  const basic = st.engine === 'basic';
  const rows = s.basic_car || [];
  const learned = rows.filter(r => r.learned).length;
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Restore'),
      h('p', { class: 'lead' }, 'Active Reset restores ', h('b', null, 'exactly'), ' on the LMU versions it was made for. The ', h('b', null, 'position restore'),
        ' takes over after the garage (LMU rebuilds the car) and on LMU versions the exact restore doesn\'t support yet - the app chooses by itself.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'In use now'),
          h('span', { class: 'rs-pill ' + (st.engine ? 'ok' : 'idle') }, basic ? 'Position restore' : st.engine === 'sector' ? 'Exact restore' : 'No LMU')),
        h('p', { class: 'hint' }, basic ? 'This LMU version gets the position restore: position, direction, speed and gear, and the car values below. Not damage.'
          : st.engine === 'sector' ? 'Exact restore: everything comes back as it was. After the garage the checkpoint is restored as a position restore (below).'
          : 'Start LMU to see which restore your version gets.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Options')),
        rsSwitch(s.through_pits !== false, on => resetApi('reset/through-pits', { on }), 'Keep the checkpoint through the garage'),
        h('p', { class: 'hint' }, 'Save, go to the garage (e.g. to change the setup), drive out and press Restore: you are back at the checkpoint with the saved car values. ',
          'Offline Practice only.'),
        rsSwitch(s.basic_restore_speed !== false, on => resetApi('reset/basic-speed', { on }), 'Restore speed and gear'),
        h('p', { class: 'hint' }, 'Off: the position restore always puts the car back standing still.'),
        rsSwitch(!!s.basic_require_released, on => resetApi('reset/basic-released', { on }), 'Wait for released pedals and a centred wheel'),
        h('p', { class: 'hint' }, 'Off (default): the restore happens at once and your inputs act on the car straight away.'),
        rsSwitch(s.lap_fix !== false, on => resetApi('reset/lap-fix', { on }), 'Restore the lap counter'),
        h('p', { class: 'hint' }, 'After a restore LMU\'s lap counter goes back to the lap of the checkpoint, so crossing the line again ',
          'doesn\'t add a lap to the standings. The lap after a restore is never timed.'),
        rsSwitch(s.exact_after_pits !== false, on => resetApi('reset/exact-after-pits', { on }), 'Exact restore after the pits'),
        h('p', { class: 'hint' }, 'On by default: after a garage or pit visit, Restore uses Sector\'s exact restore for everything except ',
          'the suspension, instead of the position restore. Uses the Active Reset build of Sector\'s module. Suspension and aero setup changes ',
          'are kept. If the car changed too much (another tyre compound, another engine or gearbox configuration, a damaged wheel, damaged aero ',
          'with another aero setup), it falls back to the position restore and the Copy log says why. Switching it on or off ',
          'reconnects the reset and drops the current checkpoint.'),
        rsSwitch(!!s.pit_test, on => resetApi('reset/pit-test', { on }), 'Pit test (diagnostics)' + (s.pit_test_running ? ' - running' : '')),
        h('p', { class: 'hint' }, 'Test version: records the car\'s full physics state at every save, after the pits and after every restore, ',
          'and writes what matches and what changed to the Copy log. It only reads. While it is on, saves and restores use the ',
          'position restore (Sector\'s exact restore is off). Switching it on or off drops the current checkpoint. Turn it off for normal driving. ',
          'Only on the LMU version Sector was made for: on other versions it is ignored.')),
      h('section', { class: 'card rs-carstate-card' },
        h('div', { class: 'card-title' }, h('span', null, 'Car values'),
          s.basic_car_state !== false && rows.length > 1 ? h('span', { class: 'rs-pill ' + (learned === rows.length ? 'ok' : 'wait') }, learned + ' of ' + rows.length + ' learned') : null),
        rsSwitch(s.basic_car_state !== false, on => resetApi('reset/basic-car', { on }), 'Save and restore the car values'),
        s.basic_car_state !== false && rows.length ? h('div', { class: 'rs-carstate' },
          rows.map(r => h('div', { class: 'rs-carrow' + (r.learned ? ' ok' : '') },
            h('span', null, r.label), h('span', { class: 'muted' }, r.status)))) : null,
        h('p', { class: 'hint' }, 'While you drive, the app learns (read-only) where this LMU version keeps each value by following LMU\'s own telemetry; ',
          'what one car taught it is used for every car. Each value is checked again at every save and restore. A damaged car can\'t be saved.'))));
  stackCols($('#pane-reset-restore .rs-grid.two'), [0, 1]);
}

/* ------------------------------------------------------------------ v0.17.3: Telemetry page
   The MoTeC lap fix (a log recorded with restores) and the converter for LMU's own recordings (.duckdb). Files can be
   picked or dropped anywhere on the window; the window hands the dropped files' paths to the page (see wireDrop). */
const TEL = { results: [], running: false, queue: [] };
const telKind = path => /\.ld$/i.test(path) ? 'fix' : /\.duckdb$/i.test(path) ? 'convert' : '';
const baseName = p => String(p || '').split(/[\\/]/).pop();
function fmtLogTime(v) {
  const hh = Math.floor(v / 3600), m = Math.floor((v % 3600) / 60), sec = v - hh * 3600 - m * 60;
  const ss = (sec < 10 ? '0' : '') + sec.toFixed(3);
  return hh ? `${hh}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`;
}
function fmtLap(v) { const m = Math.floor(v / 60), sec = v - m * 60; return (m ? m + ':' + (sec < 10 ? '0' : '') : '') + sec.toFixed(3); }

function renderTelemetry() {
  const pane = $('#pane-reset-telemetry');
  if (!pane) return;
  const keep = pane.scrollTop;
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Telemetry'),
      h('p', { class: 'lead' }, 'Fix the laps of a MoTeC log recorded with restores, or turn LMU\'s own telemetry recording into a MoTeC log. ',
        'Drop the files anywhere in this window, or pick them below. The original files are never changed.')),
    h('section', { class: 'card tel-drop', id: 'telDrop' },
      h('div', { class: 'tel-drop-icon' }, ic('download')),
      h('div', { class: 'tel-drop-text' },
        h('b', null, 'Drop MoTeC logs (.ld) or LMU recordings (.duckdb) here'),
        h('span', null, 'Several files at once are fine; they are done one after another.')),
      h('div', { class: 'tel-drop-btns' },
        ibtn('btn', 'file', 'Fix a MoTeC log…', () => pickTelemetry('motec')),
        ibtn('btn', 'file', 'Convert an LMU recording…', () => pickTelemetry('duckdb')))),
    h('div', { class: 'rs-grid two tel-info' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'MoTeC lap fix'), h('span', { class: 'muted small' }, '.ld')),
        h('p', { class: 'hint' }, 'MoTeC loggers mark the laps late or not at all after a restore, and a lap crossed in the last 0.2 s of a second ',
          'shows a second off, so full laps show cut or wrong in MoTeC. The fix writes a copy, "… (laps fixed).ld" next to the log, with every lap ',
          'starting where LMU timed it and every restore as the end of a lap. Channels the logger ended early are extended so MoTeC ',
          'doesn\'t cut the last laps.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'LMU recording to MoTeC'), h('span', { class: 'muted small' }, '.duckdb')),
        h('p', { class: 'hint' }, 'LMU can record telemetry itself (a .duckdb file in LMU\'s UserData\\Telemetry folder). The converter writes a ',
          'MoTeC log (.ld, with its .ldx) with the channels and names MoTeC workbooks for LMU recordings use, and a lap at every line ',
          'crossing. It is saved in Documents\\MoTeC (or next to the recording). Convert after the session: LMU keeps the file open while it records.'))),
    h('p', { class: 'hint tel-note' }, 'The lap fix uses LMU\'s lap start times, which this app keeps while it runs: with the app running during the session ',
      'every lap start is exact.'),
    TEL.results.length ? h('section', { class: 'card tel-results' },
      h('div', { class: 'card-title' }, h('span', null, 'Results'),
        TEL.running ? h('span', { class: 'rs-pill wait' }, 'Working…') : h('button', { class: 'btn small', onclick: () => { TEL.results = []; renderTelemetry(); } }, 'Clear')),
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
    h('div', { class: 'tel-res-foot' },
      h('span', { class: 'muted small', title: r.output }, 'Saved as ' + baseName(r.output)),
      ibtn('btn small', 'folder', 'Show in folder', () => api('telemetry/reveal', { path: r.output }).catch(e => toast(e.message, 'error')))));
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
  if (UI.tab !== 'reset-telemetry') { if (UI.section !== 'reset') setSection('reset'); setTab('reset-telemetry'); }
  if (TEL.running) { renderTelemetry(); return; }
  TEL.running = true;
  while (TEL.queue.length) {
    const job = TEL.queue.shift();
    const x = { ...job, state: 'busy' };
    TEL.results.unshift(x);
    renderTelemetry();
    try { x.result = await api(job.kind === 'fix' ? 'motec/fix' : 'motec/convert', { path: job.path }); x.state = 'done'; }
    catch (e) { x.state = 'error'; x.error = e.message; }
    renderTelemetry();
  }
  TEL.running = false;
  renderTelemetry();
}

/* ------------------------------------------------------------------ v0.19.0: Logger page
   The app's own telemetry logger: every run in LMU becomes a MoTeC log with the channel names of the team's logs. */
let LG = null;
const LGT = { at: 0, busy: false };
const LG_RATES = [[1, 'Minimum'], [2, 'Low'], [3, 'Normal'], [4, 'High'], [5, 'Full']];
const LG_PREC = [[1, 'Normal'], [2, 'Precise'], [3, 'High range']];
const LG_CAPTURE = ['Every time I get in the car', 'The car moved', 'The car left the pits', 'A timed lap was started', 'A timed lap was completed'];
const LG_MODS = ['No modifier', 'Shift', 'Ctrl', 'Alt'];
const lgKeyText = s => (s.modifier ? LG_MODS[s.modifier] + '+' : '') + s.key;

async function loggerRefresh() {
  if (LGT.busy) return;
  LGT.busy = true;
  try { LG = await api('logger/state'); LGT.at = Date.now(); } catch (e) { /* the badge keeps its last state */ }
  LGT.busy = false;
  renderLoggerBadge();
  if (UI.tab === 'reset-logger') renderLogger();
}
async function loggerSet(patch) {
  try { LG = await api('logger/settings', patch); LGT.at = Date.now(); } catch (e) { toast(e.message, 'error'); }
  renderLoggerBadge();
  renderLogger(true);
}
function renderLoggerBadge() {
  const b = $('#loggerBadge');
  if (!b || !LG) return;
  const [label, cls] = LG.state === 'logging' ? ['Rec', 'ok'] : LG.state === 'off' ? ['Off', 'idle'] : ['On', 'warn'];
  b.textContent = label; b.className = 'rs-pill ' + cls;
  b.title = LG.state === 'logging' ? 'Logging this run' : LG.state === 'off' ? 'Logging is off' : 'Logging is on: waiting for a run';
}
function fmtDur(v) { v = Math.round(v); const hh = Math.floor(v / 3600), m = Math.floor(v % 3600 / 60), sec = v % 60; return (hh ? hh + ':' + String(m).padStart(2, '0') : m) + ':' + String(sec).padStart(2, '0'); }

function renderLogger(force) {
  const pane = $('#pane-reset-logger');
  if (!pane) return;
  // don't redraw under the cursor of a text field the user is typing in
  const ae = document.activeElement;
  if (!force && pane.contains(ae) && ((ae.tagName === 'INPUT' && ae.type === 'text') || ae.tagName === 'SELECT')) return;
  const keep = pane.scrollTop;
  const head = h('div', { class: 'pane-head' }, h('h2', null, 'Logger'),
    h('p', { class: 'lead' }, 'Logs every run in Le Mans Ultimate as a MoTeC file (.ld with its .ldx), with the same channel names as the team\'s logs. ',
      'Laps start exactly where LMU timed them, so MoTeC shows LMU\'s own lap times, restores included.'));
  if (!LG) { put(pane, head, h('p', { class: 'muted' }, 'Loading…')); return; }
  const s = LG.settings, on = s.enabled;
  const status = {
    off: ['Logging is off', `Switch it on here, or press ${lgKeyText(s)} while LMU is running.`],
    waiting: ['Waiting for Le Mans Ultimate', 'A run is logged as soon as you drive.'],
    ready: ['Ready', 'A run is logged as soon as you drive.' + (LG.frame_rate ? ` LMU sends ${LG.frame_rate} frames a second.` : '')],
    logging: ['Logging', LG.run ? [LG.run.track, LG.run.vehicle, LG.run.session].filter(Boolean).join(' · ') + ` · ${fmtDur(LG.run.duration)} · ${LG.run.laps} lap${LG.run.laps === 1 ? '' : 's'}` : ''],
  }[LG.state] || [LG.state, ''];
  const seg = (items, value, onpick, disabled) => h('div', { class: 'seg' }, items.map(([v, label]) =>
    h('button', { class: v === value ? 'on' : '', disabled, onclick: () => { if (v !== value) onpick(v); } }, label)));
  const folderRow = h('div', { class: 'lg-folder' },
    h('span', { class: 'lg-path', title: LG.folder }, LG.folder),
    h('div', { class: 'rs-actions' },
      ibtn('btn small', 'folder', 'Change…', async () => {
        const p = await browse({ mode: 'folder', title: 'Choose the folder for the logs', start: LG.folder });
        if (p) loggerSet({ folder: p });
      }),
      s.folder ? h('button', { class: 'btn small', onclick: () => loggerSet({ folder: '' }) }, 'Default') : null,
      ibtn('btn small', 'external', 'Open', () => api('logger/folder', {}).catch(e => toast(e.message, 'error')))));
  const nameInput = h('input', { type: 'text', value: s.filename, spellcheck: 'false',
    onchange: e => loggerSet({ filename: e.target.value }), onkeydown: e => { if (e.key === 'Enter') e.target.blur(); } });
  const keyInput = h('input', { type: 'text', class: 'lg-key', value: s.key, maxlength: 1, spellcheck: 'false',
    onchange: e => { const k = e.target.value.trim().toUpperCase(); if (/^[A-Z0-9]$/.test(k)) loggerSet({ key: k }); else { toast('Use one letter or digit.', 'error'); e.target.value = s.key; } } });
  const groupRow = g => {
    const v = s.groups[g.id] ?? 3;
    const items = g.base ? LG_PREC : [[0, 'Off'], ...LG_PREC];
    return h('div', { class: 'lg-group' + (v ? '' : ' off') },
      h('div', { class: 'lg-group-name' }, h('b', null, g.id.replace('_', ' ')), h('span', { class: 'muted small' }, g.about)),
      h('span', { class: 'muted small lg-group-n' }, `${g.channels} ch · ${g.max_rate} Hz`),
      seg(items, v, nv => loggerSet({ groups: { [g.id]: nv } })));
  };
  put(pane, head,
    h('section', { class: 'card ov-main' + (LG.state === 'logging' ? ' on' : '') },
      h('div', { class: 'ov-main-text' },
        h('b', null, status[0], LG.building ? h('span', { class: 'rs-pill wait lg-building' }, 'Writing the log…') : null),
        h('span', { class: 'muted small' }, status[1]),
        LG.problem ? h('span', { class: 'small bad' }, LG.problem) : null,
        LG.note ? h('span', { class: 'muted small' }, LG.note) : null),
      rsSwitch(on, v => loggerSet({ enabled: v }), 'Log telemetry')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Recording')),
        h('div', { class: 'lg-field' }, h('span', null, 'Data rate'), seg(LG_RATES, s.data_rate, v => loggerSet({ data_rate: v })),
          h('p', { class: 'hint' }, s.data_rate === 5 ? 'Full: every channel at its full rate (100 Hz, force feedback at 400 Hz).'
            : 'Channels are logged at different rates, as the team\'s logs do at this setting. Full logs every channel at its full rate.')),
        h('div', { class: 'lg-field' }, h('span', null, 'Keep a log when'),
          h('select', { onchange: e => loggerSet({ capture: parseInt(e.target.value, 10) }) },
            LG_CAPTURE.map((t, i) => h('option', { value: i, selected: i === s.capture }, t)))),
        h('div', { class: 'lg-field' }, h('span', null, 'Logging on / off key'),
          h('div', { class: 'lg-keyrow' },
            h('select', { onchange: e => loggerSet({ modifier: parseInt(e.target.value, 10) }) },
              LG_MODS.map((t, i) => h('option', { value: i, selected: i === s.modifier }, t))),
            h('span', { class: 'muted' }, '+'), keyInput),
          h('p', { class: 'hint' }, `Press ${lgKeyText(s)} while LMU is running to switch logging on or off.`)),
        rsSwitch(s.sounds, v => loggerSet({ sounds: v }), 'Sounds (logging on / off, log written)')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Files')),
        h('div', { class: 'lg-field' }, h('span', null, 'Folder'), folderRow),
        rsSwitch(s.class_subfolder, v => loggerSet({ class_subfolder: v }), 'A subfolder per car class'),
        rsSwitch(s.track_subfolder, v => loggerSet({ track_subfolder: v }), 'A subfolder per track'),
        h('div', { class: 'lg-field' }, h('span', null, 'File name'), nameInput,
          h('p', { class: 'hint' }, 'Tokens: <date> <time> <track> <session> <vehicle> <driver>')),
        rsSwitch(s.local_time, v => loggerSet({ local_time: v }), 'Log time in local time (otherwise UTC)'))),
    h('section', { class: 'card lg-channels' },
      h('div', { class: 'card-title' }, h('span', null, 'Channels'),
        h('button', { class: 'btn small', onclick: () => loggerSet({ groups: Object.fromEntries(LG.groups.map(g => [g.id, 3])) }) }, 'All on, high range')),
      h('p', { class: 'hint' }, 'Base channels are always logged; the extra channels can be switched off. Normal keeps files small, Precise and High range ',
        'keep more detail (bigger files).'),
      h('div', { class: 'lg-sub' }, 'Base channels'), LG.groups.filter(g => g.base).map(groupRow),
      h('div', { class: 'lg-sub' }, 'Extra channels'), LG.groups.filter(g => !g.base).map(groupRow)),
    h('section', { class: 'card tel-results' },
      h('div', { class: 'card-title' }, h('span', null, 'Logs of this session')),
      LG.recent.length ? LG.recent.map(r => h('div', { class: 'tel-res' },
        h('div', { class: 'tel-res-head' }, h('b', { title: r.path }, r.name), h('span', { class: 'muted small' }, fmtBytes(r.bytes))),
        h('p', { class: 'tel-sum' }, [r.track, r.vehicle, r.session].filter(Boolean).join(' · ') + ` · ${fmtDur(r.duration)} · ${r.laps} lap${r.laps === 1 ? '' : 's'}`
          + (r.fastest ? ` · fastest ${r.fastest}` : '') + ` · ${r.channels} channels`),
        h('div', { class: 'tel-res-foot' }, h('span', { class: 'muted small' }, r.start),
          ibtn('btn small', 'folder', 'Show in folder', () => api('telemetry/reveal', { path: r.path }).catch(e => toast(e.message, 'error'))))))
        : h('p', { class: 'hint' }, 'No logs yet since the app started. They are saved in the folder above.')));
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

/* one sound of Active Reset: default tone or an imported file */
function soundRow(which, title) {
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
  const slider = h('input', { type: 'range', class: 'snd-range', min: 0, max: 150, step: 5, value: vol,
    title: 'Volume of this sound (100% = as recorded)',
    oninput: e => { label.textContent = e.target.value + '%'; },
    onchange: async e => {
      const volume = parseInt(e.target.value, 10);
      e.target.blur();
      const r = await resetApi('reset/sound-volume', { name: which, volume });
      if (r && volume > 0) play();
    } });
  return h('div', { class: 'rs-bind snd-row' },
    h('div', null, h('b', null, title)),
    custom ? h('span', { class: 'rs-key wide', title: custom }, custom) : h('span', { class: 'muted' }, 'Default tone'),
    h('div', { class: 'rs-bind-btns' },
      h('button', { class: 'btn small', title: 'Play this sound', onclick: play }, ic('play'), 'Play'),
      h('button', { class: 'btn small', onclick: choose }, custom ? 'Change' : 'Choose file…'),
      custom ? h('button', { class: 'btn small danger', title: 'Back to the default tone', onclick: () => resetApi('reset/sound-clear', { name: which }) }, ic('x')) : null),
    h('label', { class: 'snd-vol' }, h('span', { class: 'muted small' }, 'Volume'), slider, label));
}

function renderResetSetup() {
  const s = RS.settings, rt = RS.runtime;
  put($('#pane-reset-setup'),
    h('div', { class: 'pane-head' }, h('h2', null, 'Setup'),
      h('p', { class: 'lead' }, 'Where Le Mans Ultimate is installed, and the reset module that runs inside the game.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Le Mans Ultimate folder'),
          h('span', { class: 'rs-pill ' + (s.lmu_folder_ok ? 'ok' : 'warn') }, s.lmu_folder_ok ? 'Found' : 'Not found')),
        h('div', { class: 'rs-path' }, s.lmu_folder || 'No folder chosen yet.'),
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn small', onclick: () => resetApi('reset/detect', {}) }, ic('search'), 'Find automatically'),
          h('button', { class: 'btn small', onclick: () => chooseLmuFolder() }, ic('folder'), 'Choose folder…')),
        h('p', { class: 'hint' }, 'In Steam: right-click LMU → Manage → Browse local files shows this folder.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Reset module'), h('span', { class: 'rs-pill ' + (rt.ok ? 'ok' : 'bad') }, rt.ok ? 'Ready' : 'Missing')),
        h('div', { class: 'rs-kv' }, h('span', null, 'Version'), h('b', null, 'v' + rt.revision)),
        h('div', { class: 'rs-kv' }, h('span', null, 'Exact restore for'), h('b', null, rt.build)),
        h('div', { class: 'rs-kv' }, h('span', null, 'Other LMU versions'), h('b', null, 'position restore')),
        rt.problem ? h('p', { class: 'hint bad' }, rt.problem) : null,
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn small', onclick: () => api('reset/logs', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Open reset logs'),
          supportButton('small'),
          h('button', { class: 'btn small', disabled: RS.listener, onclick: () => resetApi('reset/reconnect', {}) }, ic('refresh'), 'Reconnect')),
        h('p', { class: 'hint' }, 'After an LMU update the exact restore may not support the new version yet. Active Reset then uses the position restore ',
          'until an app update adds it - it never connects the exact restore to a version it wasn\'t made for.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Sessions & window')),
        rsSwitch(!!s.all_sessions, on => resetApi('reset/all-sessions', { on }), 'Also in offline Qualifying, Warm-up and Race (not only Practice)'),
        h('p', { class: 'hint' }, 'Only ', h('b', null, 'your own car'), ' is saved and restored. AI cars keep driving and the timing keeps running, so a restore ',
          'in a race changes your gaps and can make the lap or sector times look odd. During a formation lap, full-course yellow or after the ',
          'finish, saving and restoring pause; changing to another session clears the checkpoint.'),
        rsSwitch(s.tray !== false, on => resetApi('reset/tray', { on }), 'Minimize to the system tray'),
        h('p', { class: 'hint' }, 'The window then disappears from the taskbar and Active Reset keeps running (keys and wheel buttons too). ',
          'Double-click the Active Reset icon next to the clock to open it again; right-click it to exit.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Safety')),
        h('ul', { class: 'rs-list' },
          ['Offline only: it refuses to run while Easy Anti-Cheat is loaded.',
           s.all_sessions ? 'Only in an offline session (Practice, Qualifying, Warm-up or Race) while you drive.' : 'Only in an offline Practice session while you drive.',
           'The exact restore only on the LMU versions it was made for; other versions get the position restore, which refuses when it can\'t recognise the version.',
           'Disconnects cleanly before the app closes, never in the middle of a restore.'].map(t => h('li', null, h('span', { class: 'rs-ic' }, ic('check')), h('div', null, h('span', null, t)))))),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Credits')),
        h('p', null, 'Exact restore: the reset module and listener of ', h('b', null, 'Sector'), ' by illandiii (MIT licence). Position restore: the reset ',
          'engine of ', h('b', null, 'Inactive Reset'), ' by Kyraws (MIT licence). The changes made for this app are listed next to their licences. Thank you both!'),
        h('p', { class: 'muted small' }, 'Licence texts: About → Licences, and the reset-runtime and basic-reset folders next to the program.'))));
  stackCols($('#pane-reset-setup .rs-grid.two'), [0, 2, 4]);
}

/* ------------------------------------------------------------------ saved checkpoints (kept on disk, v0.10.1) */
const SV = { data: null, t: 0, loading: false, busy: null };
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
  if (document.activeElement && document.activeElement.id === 'svName') return;      // don't disturb typing
  if (!SV.loading && Date.now() - SV.t > 3000) savedLoad();
  const D = SV.data || { list: [], can_keep: false };
  const st = RS.status || {}, game = RS.game || {};
  const driving = !!st.engine && game.running && !game.eac && ['active', 'paused'].includes(rsPhase());
  const here = D.list.filter(r => r.this_track), elsewhere = D.list.filter(r => !r.this_track);
  const nameInput = h('input', { type: 'text', id: 'svName', maxlength: 80, placeholder: 'e.g. Turn 1 braking', disabled: !D.can_keep });
  const keep = () => savedAct('reset/saved-keep', { name: nameInput.value }, 'keep');
  nameInput.addEventListener('keydown', e => { if (e.key === 'Enter') { nameInput.blur(); keep(); } });
  const row = r => {
    const why = r.usable ? (driving ? '' : 'Drive on track first') : !r.this_track ? 'Saved on another track' : 'Saved with another car';
    return h('div', { class: 'sv-row' + (r.usable ? ' ok' : '') + (D.in_use === r.name && r.usable ? ' current' : '') },
      h('div', { class: 'sv-main' },
        h('b', null, r.name, D.in_use === r.name && r.usable ? h('span', { class: 'rs-pill ok sv-pill' }, 'In use') : null),
        h('span', { class: 'muted small' }, [r.this_track ? null : r.track, r.car, r.speed_kmh != null ? Math.round(r.speed_kmh) + ' km/h' : 'standing',
          fmtSavedDate(r.saved), r.exact ? 'exact (Sector)' : r.car_state ? 'with car values' : 'position only'].filter(Boolean).join(' · '))),
      h('div', { class: 'rs-bind-btns' },
        h('button', { class: 'btn small' + (r.usable ? ' primary' : ''), disabled: !r.usable || !driving || !!SV.busy, title: why,
          onclick: () => savedAct('reset/saved-use', { id: r.id }, 'use:' + r.id) }, ic('undo'), SV.busy === 'use:' + r.id ? 'Going…' : 'Drive here'),
        h('button', { class: 'btn small danger', title: 'Delete this saved checkpoint', disabled: !!SV.busy, onclick: async () => {
          if (await askConfirm('Delete saved checkpoint', 'Delete “' + r.name + '”? This can\'t be undone.', 'Delete')) savedAct('reset/saved-delete', { id: r.id }, 'delete');
        } }, ic('x'))));
  };
  put(pane,
    h('div', { class: 'pane-head' }, h('h2', null, 'Saved checkpoints'),
      h('p', { class: 'lead' }, 'Keep a checkpoint and come back to it in a later session - on the same track with the same car. ',
        'A checkpoint kept with Sector\'s exact copy is restored exactly (everything except the suspension, which follows your setup); ',
        'otherwise as a position restore, with the car values it was kept with.')),
    h('div', { class: 'rs-grid two' },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Keep the current checkpoint')),
        h('div', { class: 'sv-keep' }, nameInput,
          h('button', { class: 'btn primary', disabled: !D.can_keep || !!SV.busy, onclick: keep }, ic('flag'), SV.busy === 'keep' ? 'Keeping…' : 'Keep')),
        h('p', { class: 'hint' }, D.can_keep ? 'Keeps the checkpoint you saved last (position, speed, gear and the car values; with "Exact restore after the pits" on also Sector\'s exact copy). Leave the name empty for the track and the time.'
          : 'Save a checkpoint on track first - then you can keep it here.'),
        h('div', { class: 'rs-actions' }, h('button', { class: 'btn small', onclick: () => api('reset/saved-folder', {}).catch(e => toast(e.message, 'error')) }, ic('folder'), 'Open folder')),
        h('p', { class: 'hint' }, 'Each checkpoint is a few files in this folder: copy them to a teammate\'s folder to share it (car values and the exact copy only work on the same LMU version).')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, D.track ? 'On ' + D.track : 'This track'),
          D.car ? h('span', { class: 'muted small sv-car' }, D.car) : null),
        here.length ? h('div', { class: 'sv-list' }, here.map(row))
          : h('p', { class: 'muted' }, D.track ? 'No saved checkpoints for this track yet.' : 'Start LMU and drive on track to see the checkpoints for that track.')),
      elsewhere.length ? h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Other tracks'), h('span', { class: 'muted small' }, String(elsewhere.length))),
        h('div', { class: 'sv-list' }, elsewhere.map(row))) : null));
  stackCols($('#pane-reset-saved .rs-grid.two'), [0]);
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

/* Two independent card columns (cards of different heights don't leave gaps, so the page fits on one screen) */
function stackCols(grid, left) {
  if (!grid) return;
  const L = h('div', { class: 'rs-col' }), R = h('div', { class: 'rs-col' });
  [...grid.children].forEach((c, i) => (left.includes(i) ? L : R).appendChild(c));
  grid.classList.add('rs-cols');
  grid.replaceChildren(L, R);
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
  if (!pane || !RS) return;
  if (document.activeElement && document.activeElement.classList.contains('ov-range')) return;    // don't disturb dragging a slider
  const o = RS.settings.overlay || { show: false, auto_hide: true, lock: false, scale: 1, opacity: 0.72 };
  const set = RS.settings;
  const range = (key, min, max, step, fmt) => h('label', { class: 'ov-slider' },
    h('span', null, key === 'scale' ? 'Size' : 'Background'),
    h('input', { type: 'range', class: 'ov-range', min, max, step, value: o[key], oninput: e => {
      const v = parseFloat(e.target.value); e.target.nextSibling.textContent = fmt(v); overlayApi({ [key]: v }, true); },
      onchange: () => setTimeout(renderResetOverlay, 250) }),
    h('b', null, fmt(o[key])));
  put(pane,
    h('div', { class: 'pane-head rs-head' },
      h('div', null, h('h2', null, 'Overlay'),
        h('p', { class: 'lead' }, 'A small status window on top of Le Mans Ultimate that shows what Active Reset is doing: ',
          'ready, checkpoint saved, restored, paused or waiting.')),
    ),
    h('section', { class: 'card ov-main' + (o.show ? ' on' : '') },
      h('div', { class: 'ov-main-text' },
        h('b', null, o.show ? 'The status overlay is on' : 'The status overlay is off'),
        h('span', { class: 'muted small' }, o.show
          ? (o.auto_hide ? 'It appears on top of LMU while the game is running.' : 'It is always on screen while the app is open.')
          : 'Switch it on to see the Active Reset status on top of LMU. Nothing is shown over the game while it is off.',
          o.show && o.hide_off_track !== false ? ' Hidden in the menus.' : '')),
      rsSwitch(o.show, on => overlayApi(on ? { show: true } : { show: false, preview: false }), 'Show the status overlay')),
    h('div', { class: 'rs-grid two' + (o.show ? '' : ' ov-off') },
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Preview'),
          o.preview ? h('span', { class: 'rs-pill ok' }, 'Move mode on') : null),
        h('div', { id: 'ovPreview' }, overlayPreview(o, RS.status)),
        h('div', { class: 'rs-actions' },
          h('button', { class: 'btn small' + (o.preview ? ' on' : ' primary'), 'aria-pressed': o.preview ? 'true' : 'false', disabled: !o.show,
            title: o.show ? '' : 'Switch the overlay on first',
            onclick: () => overlayApi(o.preview ? { preview: false } : { preview: true }) },
            ic(o.preview ? 'check' : 'pip'), o.preview ? 'Done moving' : 'Move overlay'),
          h('button', { class: 'btn small', disabled: !o.moved, onclick: () => overlayApi({ reset_position: true }) }, ic('undo'), 'Reset position')),
        h('p', { class: 'hint' }, !o.show ? 'Switch the overlay on (above) to place it on your screen.' : o.preview
          ? 'The overlay is on screen now (also without LMU) - drag it with the mouse to where you want it. Press Done moving when it\'s in place; the place is remembered.'
          : 'Press Move overlay to put it on screen (also without LMU) and drag it to where you want it. Right-click it for more options.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Look & behaviour')),
        range('scale', 0.8, 1.6, 0.05, v => Math.round(v * 100) + '%'),
        range('opacity', 0.3, 1, 0.02, v => Math.round(v * 100) + '%'),
        rsSwitch(o.auto_hide, on => overlayApi({ auto_hide: on }), 'Only while LMU is running'),
        rsSwitch(o.hide_off_track !== false, on => overlayApi({ hide_off_track: on }), 'Hide in the menus'),
        h('p', { class: 'hint' }, 'The overlay disappears in LMU\'s menus, the garage screen, monitor and pause screen, and comes back ',
          'when you drive again - also in the pit lane, where it stays visible. ', o.show && o.hide_off_track !== false && o.off_track
            ? h('b', null, 'Hidden right now: you are in the menus.') : null),
        rsSwitch(o.lock, on => overlayApi({ lock: on, preview: false }), 'Lock position - clicks go through to the game'),
        h('p', { class: 'hint' }, 'When locked the overlay can\'t be dragged or right-clicked. Move overlay unlocks it until you press Done moving.')),
      h('section', { class: 'card' },
        h('div', { class: 'card-title' }, h('span', null, 'Good to know')),
        h('ul', { class: 'rs-list' },
          ['Set LMU\'s display mode to Borderless or Windowed: Windows can\'t draw anything over a game in exclusive Fullscreen.',
           'The overlay never takes the focus away from LMU, so your keys and wheel buttons keep working.',
           'After a save, restore or rejected press it lights up briefly (cyan, violet, red).',
           'It also works when the app is minimized to the system tray.'].map(t => h('li', null, h('span', { class: 'rs-ic' }, ic('check')), h('div', null, h('span', null, t))))))));
  stackCols($('#pane-reset-overlay .rs-grid.two'), [0]);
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
document.addEventListener('mouseover', e => {
  const el = e.target.closest && e.target.closest('[data-tip]');
  if (!el) { tipEl.classList.remove('on'); return; }
  tipEl.replaceChildren(h('b', null, el.dataset.tipTitle || ''), h('span', null, el.dataset.tip));
  tipEl.classList.add('on');
  const r = el.getBoundingClientRect(), w = Math.min(380, window.innerWidth - 20);
  tipEl.style.width = w + 'px';
  let x = Math.min(Math.max(10, r.left), window.innerWidth - w - 10);
  tipEl.style.left = x + 'px';
  const hgt = tipEl.offsetHeight;
  tipEl.style.top = (r.bottom + 8 + hgt > window.innerHeight ? Math.max(8, r.top - hgt - 8) : r.bottom + 8) + 'px';
});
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
  setInterval(() => { if (!document.hidden && (UI.tab === 'reset-logger' || Date.now() - LGT.at > 5000)) loggerRefresh(); }, 1000);

  document.addEventListener('visibilitychange', () => { if (!document.hidden) api('ping').catch(() => {}); });
  // tell the app that the page was closed (only used when it runs in a normal browser tab)
  window.addEventListener('pagehide', () => { try { navigator.sendBeacon('/api/bye?t=' + encodeURIComponent(TOKEN)); } catch (e) { /* ignore */ } });
})();

window.__studio = { get S() { return S; }, get RS() { return RS; }, UI, refresh };   // handy for debugging / tests
})();
