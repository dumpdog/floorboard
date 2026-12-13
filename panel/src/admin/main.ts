import '../app.css';
import '../studio.css';
import './admin.css';
import { api, ApiError, onRestartNeeded, onSignedOut } from './api';
import { clear, field, h, statusLine } from './dom';
import { adminPage, floorplan, homeAssistant, logs, overview, panelPage, security, speakers, type Shell } from './pages';
import { resolveAdminTheme, shouldAutoEnterSetup, validatePassword } from './logic';
import { setupWizard } from './wizard';

const app = document.getElementById('admin')!;
const TABS: [string, string, (root: HTMLElement, shell: Shell) => Promise<void>][] = [
  ['overview', 'Overview', overview], ['panel', 'Panel', panelPage], ['ha', 'Home Assistant', homeAssistant], ['speakers', 'Speakers', speakers],
  ['floorplan', 'Floor plan', floorplan], ['security', 'Security', security], ['logs', 'Logs', logs], ['admin', 'Admin', adminPage],
];

let restartNeeded = false, banner: HTMLElement | null = null;
let routeListener: (() => void) | null = null;
onRestartNeeded(() => { restartNeeded = true; showBanner(); });
onSignedOut.fn = () => { void start(); };

function showBanner() { if (banner) { banner.hidden = !restartNeeded; } }

async function restart(): Promise<void> {
  try { await api('POST', 'restart'); } catch (e) { if (!(e instanceof ApiError) || e.status !== 0) throw e; }
  clear(app); app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow' }, h('h2', { class: 'card-title' }, 'Restarting'), h('p', {}, 'The host is restarting. This page reloads when it is back.'))));
  const t0 = Date.now();
  const poll = async () => {
    try { const r = await fetch('/healthz', { cache: 'no-store' }); if (r.ok && Date.now() - t0 > 2500) { location.reload(); return; } } catch { /* still down */ }
    if (Date.now() - t0 > 120000) { app.append(h('p', { class: 'status bad' }, 'The host did not come back. If it is not run by Docker with a restart policy, start it again by hand.')); return; }
    setTimeout(poll, 1500);
  };
  setTimeout(poll, 1500);
}

function applyAdminTheme(panel?: { style?: unknown; theme?: unknown } | null): void {
  const { style, theme } = resolveAdminTheme(panel);
  document.documentElement.dataset.style = style;
  document.documentElement.setAttribute('data-theme', theme);
}

async function signOut(): Promise<void> { try { await api('POST', 'logout'); } catch { /* ignore */ } await start(); }
const shell: Shell = {
  restartNeeded() { restartNeeded = true; showBanner(); },
  restart,
  signOut,
  setPanelTheme(style: string, theme: string) { applyAdminTheme({ style, theme }); },
};

function authScreen(state: 'setup' | 'login', min: number): void {
  clear(app);
  const pw = h('input', { type: 'password', autocomplete: state === 'setup' ? 'new-password' : 'current-password', autofocus: true });
  const pw2 = h('input', { type: 'password', autocomplete: 'new-password' }); const st = statusLine();
  const go = async () => {
    const e = state === 'setup' ? validatePassword(pw.value, pw2.value) : pw.value ? null : 'Enter the password.';
    if (e) { st.set(e, 'bad'); return; }
    try { await api('POST', state, { password: pw.value }); await start(); } catch (x) { st.set(x instanceof ApiError ? x.message : String(x), 'bad'); }
  };
  const form = h('form', { class: 'stack', onsubmit: (ev: Event) => { ev.preventDefault(); void go(); } },
    state === 'setup' ? h('p', { class: 'hint' }, `This admin page has no password yet. Choose one (at least ${min} characters). Anyone who can reach this page first can set it, so do this now, on your own network.`) : null,
    field(state === 'setup' ? 'New admin password' : 'Admin password', pw), state === 'setup' ? field('Repeat the password', pw2) : null,
    h('div', { class: 'row' }, h('button', { class: 'btn primary', type: 'submit' }, state === 'setup' ? 'Set password' : 'Sign in'), st.el));
  app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow' }, h('h1', { class: 'brand' }, 'Floorboard admin'), h('h2', { class: 'card-title' }, state === 'setup' ? 'Set admin password' : 'Sign in'), form)));
  pw.focus();
}

async function shellScreen(): Promise<void> {
  clear(app);
  if (routeListener) { window.removeEventListener('hashchange', routeListener); routeListener = null; }
  const content = h('main', { class: 'page' }); const tabs = h('nav', { class: 'tabs', role: 'tablist' });
  const exitWizard = h('a', { class: 'small', href: '#/overview', hidden: true, 'data-testid': 'wiz-exit' }, 'Exit to Admin Dashboard');
  banner = h('div', { class: 'banner', hidden: true, role: 'alert' }, h('span', { class: 'grow' }, 'Saved changes need a restart to take effect.'), h('button', { class: 'btn primary', type: 'button', onclick: () => { if (confirm('Restart the host now? Panels reconnect in a few seconds.')) void restart(); } }, 'Restart now'));
  app.append(h('header', { class: 'top' }, h('div', { class: 'brand' }, 'Floorboard admin'), exitWizard, h('a', { class: 'small', href: '/', target: '_blank', rel: 'noopener' }, 'Open the panel'), tabs), banner, content);
  let seq = 0;
  async function show(id: string) {
    const mine = ++seq;
    const isSetup = id === 'setup';
    tabs.hidden = isSetup;
    exitWizard.hidden = !isSetup;
    clear(content);
    if (isSetup) {
      content.append(h('h1', { class: 'page-title' }, 'Setup Wizard'));
      const body = h('div', { class: 'stack' }); content.append(body);
      try { await setupWizard(body, shell); } catch (e) { if (mine === seq && !(e instanceof ApiError && e.status === 401)) body.append(h('p', { class: 'status bad' }, e instanceof Error ? e.message : String(e))); }
      showBanner();
      return;
    }
    const t = TABS.find(x => x[0] === id) || TABS[0];
    for (const b of Array.from(tabs.children)) { const on = (b as HTMLElement).dataset.id === t[0]; b.setAttribute('aria-selected', String(on)); b.classList.toggle('on', on); }
    content.append(h('h1', { class: 'page-title' }, t[1])); const body = h('div', { class: 'stack' }); content.append(body);
    try { await t[2](body, shell); } catch (e) { if (mine === seq && !(e instanceof ApiError && e.status === 401)) body.append(h('p', { class: 'status bad' }, e instanceof Error ? e.message : String(e))); }
    showBanner();
  }
  for (const [id, label] of TABS) tabs.append(h('button', { class: 'tab', type: 'button', role: 'tab', 'data-id': id, onclick: () => { location.hash = '#/' + id; } }, label));
  const route = () => { void show((location.hash.replace(/^#\/?/, '') || 'overview').split('/')[0]); };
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
  } catch (e) { clear(app); app.append(h('main', { class: 'center' }, h('section', { class: 'card narrow' }, h('h2', { class: 'card-title' }, 'Admin page unavailable'), h('p', { class: 'status bad' }, e instanceof Error ? e.message : String(e)), h('p', { class: 'hint small' }, 'If the host was started with admin.enabled set to false, turn it on in config.json and restart.')))); }
}
void start();
