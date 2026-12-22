import '../app.css';
import '../studio.css';
import './admin.css';
import { api, ApiError, onRestartNeeded, onSignedOut } from './api';
import { clear, describe, field, h, loadError, scrollBehavior, statusLine } from './dom';
import { adminPage, floorplan, homeAssistant, logs, overview, panelPage, security, speakers, type Shell } from './pages';
import { resolveAdminTheme, shouldAutoEnterSetup, validatePassword, wizardStepFromHash } from './logic';
import { setupWizard, type Wizard } from './wizard';

const app = document.getElementById('admin')!;
const TABS: [string, string, (root: HTMLElement, shell: Shell) => Promise<void>][] = [
  ['overview', 'Overview', overview], ['panel', 'Panel', panelPage], ['ha', 'Home Assistant', homeAssistant], ['speakers', 'Speakers', speakers],
  ['floorplan', 'Floor plan', floorplan], ['security', 'Security', security], ['logs', 'Logs', logs], ['admin', 'Admin', adminPage],
];

let restartNeeded = false, banner: HTMLElement | null = null;
let routeListener: (() => void) | null = null;
let inShell = false;
/** Set by the view on screen: what to stop when it is replaced, and whether it holds unsaved edits. */
let cleanups: (() => void)[] = [];
let dirtyProbes: (() => boolean)[] = [];
const isDirty = () => dirtyProbes.some(f => f());
function leaveView(): void { cleanups.forEach(f => f()); cleanups = []; dirtyProbes = []; }

onRestartNeeded(() => { restartNeeded = true; showBanner(); });
// A 401 while the admin page is open keeps the page (and its unsaved edits) aside and puts it back after signing in again.
onSignedOut.fn = () => {
  if (!inShell) return;
  inShell = false;
  const kept = Array.from(app.childNodes), title = document.title;
  authScreen('login', 8, 'Your session ended. Sign in again to save your changes.', async () => {
    clear(app); app.append(...kept); document.title = title; inShell = true;
  });
};
window.addEventListener('beforeunload', e => { if (isDirty()) { e.preventDefault(); e.returnValue = ''; } });

function showBanner() { if (banner) { banner.hidden = !restartNeeded; } }
function setTitle(view: string): void { document.title = `${view} \u00b7 Floorboard Admin`; }

async function restart(): Promise<void> {
  try { await api('POST', 'restart'); } catch (e) { if (!(e instanceof ApiError) || e.status !== 0) throw e; }
  inShell = false; leaveView();
  clear(app); app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow', role: 'status' }, h('h2', { class: 'card-title' }, 'Restarting'), h('p', {}, 'The host is restarting. This page reloads when it is back.'))));
  const t0 = Date.now();
  const poll = async () => {
    try { const r = await fetch('/healthz', { cache: 'no-store' }); if (r.ok && Date.now() - t0 > 2500) { location.reload(); return; } } catch { /* still down */ }
    if (Date.now() - t0 > 120000) { app.append(h('p', { class: 'status bad', role: 'alert' }, 'The host did not come back. If it is not run by Docker with a restart policy, start it again by hand.')); return; }
    setTimeout(poll, 1500);
  };
  setTimeout(poll, 1500);
}

function applyAdminTheme(panel?: { style?: unknown; theme?: unknown } | null): void {
  const { style, theme } = resolveAdminTheme(panel);
  document.documentElement.dataset.style = style;
  document.documentElement.setAttribute('data-theme', theme);
}

async function signOut(): Promise<void> {
  if (isDirty() && !confirm('Sign out without saving? Your changes on this page are lost.')) return;
  inShell = false; leaveView();
  try { await api('POST', 'logout'); } catch { /* ignore */ }
  await start();
}

function authScreen(state: 'setup' | 'login', min: number, notice = '', done: () => Promise<void> = start): void {
  clear(app);
  setTitle(state === 'setup' ? 'Set admin password' : 'Sign in');
  const pw = h('input', { type: 'password', autocomplete: state === 'setup' ? 'new-password' : 'current-password', autofocus: true });
  const pw2 = h('input', { type: 'password', autocomplete: 'new-password' }); const st = statusLine();
  st.el.id = 'auth-status'; describe(pw, st.el.id);
  const fail = (text: string) => { st.set(text, 'bad'); pw.setAttribute('aria-invalid', 'true'); };
  const go = async () => {
    const e = state === 'setup' ? validatePassword(pw.value, pw2.value) : pw.value ? null : 'Enter the password.';
    if (e) { fail(e); return; }
    try { await api('POST', state, { password: pw.value }); await done(); } catch (x) { fail(x instanceof ApiError ? x.message : String(x)); }
  };
  const form = h('form', { class: 'stack', onsubmit: (ev: Event) => { ev.preventDefault(); void go(); } },
    notice ? h('p', { class: 'wiz-tip warn', role: 'alert' }, notice) : null,
    state === 'setup' ? h('p', { class: 'hint' }, `This admin page has no password yet. Choose one (at least ${min} characters). Anyone who can reach this page first can set it, so do this now, on your own network.`) : null,
    field(state === 'setup' ? 'New admin password' : 'Admin password', pw), state === 'setup' ? field('Repeat the password', pw2) : null,
    h('div', { class: 'row wrap' }, h('button', { class: 'btn primary', type: 'submit' }, state === 'setup' ? 'Set password' : 'Sign in'), st.el));
  app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow' }, h('h1', { class: 'brand' }, 'Floorboard admin'), h('h2', { class: 'card-title' }, state === 'setup' ? 'Set admin password' : 'Sign in'), form)));
  pw.focus();
}

async function shellScreen(): Promise<void> {
  clear(app);
  leaveView();
  inShell = true;
  if (routeListener) { window.removeEventListener('hashchange', routeListener); routeListener = null; }
  const content = h('main', { class: 'page' }); const tabs = h('nav', { class: 'tabs', 'aria-label': 'Admin sections' });
  const exitWizard = h('a', { class: 'small top-link', href: '#/overview', hidden: true, 'data-testid': 'wiz-exit' }, 'Exit to Admin Dashboard');
  banner = h('div', { class: 'banner', hidden: true, role: 'alert' }, h('span', { class: 'grow' }, 'Saved changes need a restart to take effect.'), h('button', { class: 'btn primary', type: 'button', onclick: () => { if (confirm('Restart the host now? Panels reconnect in a few seconds.' + (isDirty() ? ' Unsaved changes on this page are lost.' : ''))) void restart(); } }, 'Restart now'));
  app.append(h('div', { class: 'chrome' }, h('header', { class: 'top' }, h('div', { class: 'brand' }, 'Floorboard admin'), exitWizard, h('a', { class: 'small top-link', href: '/', target: '_blank', rel: 'noopener' }, 'Open the panel'), tabs), banner), content);

  let seq = 0, current = '', lastHash = '';
  let wizard: Wizard | null = null;

  async function show(id: string) {
    const mine = ++seq;
    const isSetup = id === 'setup';
    leaveView();
    wizard = null;
    tabs.hidden = isSetup;
    exitWizard.hidden = !isSetup;
    clear(content);
    // Each view gets its own shell so a view that is still loading cannot register against the next one.
    const shell: Shell = {
      restartNeeded() { restartNeeded = true; showBanner(); },
      restart,
      signOut,
      setPanelTheme(style: string, theme: string) { applyAdminTheme({ style, theme }); },
      onLeave(fn) { if (mine === seq) cleanups.push(fn); else fn(); },
      trackDirty(fn) { if (mine === seq) dirtyProbes.push(fn); },
    };
    const t = isSetup ? null : TABS.find(x => x[0] === id)!;
    for (const a of Array.from(tabs.children) as HTMLElement[]) {
      const on = a.dataset.id === id; a.classList.toggle('on', on);
      if (on) { a.setAttribute('aria-current', 'page'); a.scrollIntoView({ block: 'nearest', inline: 'center', behavior: scrollBehavior() }); } else a.removeAttribute('aria-current');
    }
    content.append(h('h1', { class: 'page-title' }, t ? t[1] : 'Setup Wizard'));
    const body = h('div', { class: 'stack' }); content.append(body);
    try {
      if (t) { setTitle(t[1]); await t[2](body, shell); }
      else {
        wizard = setupWizard(body, shell, setTitle);
        await wizard.goTo(wizardStepFromHash(location.hash));
      }
    } catch (e) {
      if (mine === seq && !(e instanceof ApiError && e.status === 401)) {
        clear(body);
        body.append(h('section', { class: 'card' }, loadError(e instanceof Error ? e.message : String(e), () => { void show(id); })));
      }
    }
    showBanner();
  }

  for (const [id, label] of TABS) tabs.append(h('a', { class: 'tab', href: '#/' + id, 'data-id': id }, label));
  const route = () => {
    const first = location.hash.replace(/^#\/?/, '').split('/')[0];
    const id = first === 'setup' || TABS.some(x => x[0] === first) ? first : 'overview';
    if (current && id !== current && isDirty() && !confirm('Leave without saving? Your changes on this page are lost.')) {
      history.replaceState(null, '', lastHash);
      return;
    }
    lastHash = id === 'setup' ? location.hash : '#/' + id;
    if (id === 'setup' && current === 'setup' && wizard) { void wizard.goTo(wizardStepFromHash(location.hash)); return; }
    current = id;
    void show(id);
  };
  routeListener = route;
  window.addEventListener('hashchange', route); route();
  try { const s = await api('GET', 'status'); if (s.restartNeeded) { restartNeeded = true; showBanner(); } } catch { /* shown by the page */ }
}

async function start(): Promise<void> {
  try {
    const s = await api('GET', 'session');
    applyAdminTheme(s.panel);
    if (s.state === 'authenticated') {
      if (shouldAutoEnterSetup(s, location.hash)) location.hash = '#/setup';
      await shellScreen();
    } else {
      authScreen(s.state, s.minPassword || 8);
    }
  } catch (e) { clear(app); app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow' }, h('h2', { class: 'card-title' }, 'Admin page unavailable'), loadError(e instanceof Error ? e.message : String(e), () => { void start(); }), h('p', { class: 'hint small' }, 'If the host was started with admin.enabled set to false, turn it on in config.json and restart.')))); }
}
void start();
