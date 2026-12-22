import './style.css';
import { App } from '@capacitor/app';
import { SplashScreen } from '@capacitor/splash-screen';
import { isNative, httpGet, kv, setKeepAwake, localInterfaces, localNetworkAccess, openAppSettings } from './native';
import { isLocalHost, normaliseHostInput } from './lib/url';
import { checkHost } from './lib/validate';
import { planProbe, runProbe, parseSubnet, sweepNote } from './lib/subnet';
import { loadHost, saveHost, forgetHost, loadKeepAwake, saveKeepAwake } from './lib/storage';

// "Floorboard Alpha", plus "Debug" when the native debug build says so (window.FloorboardApp comes from MainActivity on Android)
const fbNative = (window as unknown as { FloorboardApp?: { isDebug?: () => boolean; version?: () => string } }).FloorboardApp;
const IS_DEBUG = !!fbNative?.isDebug?.();
const APP_NAME = 'Floorboard Alpha' + (IS_DEBUG ? ' Debug' : '');
const APP_VERSION = fbNative?.version?.() || '0.1.0-alpha';

// Android system bar icons follow the setup screen's theme, which follows the system (the panel sends its own).
const fbAndroid = (window as unknown as { FloorboardAndroid?: { setTheme(theme: string): void } }).FloorboardAndroid;
if (fbAndroid) {
  const light = window.matchMedia('(prefers-color-scheme: light)');
  const apply = () => fbAndroid.setTheme(light.matches ? 'light' : 'dark');
  light.addEventListener('change', apply);
  apply();
}

const root = document.getElementById('app')!;
const MARK = `<svg viewBox="0 0 48 48" aria-hidden="true"><rect x="3" y="3" width="42" height="42" rx="10" fill="#2a3136" stroke="#03a9f4" stroke-width="2"/><path d="M12 12h14v10H12zM30 12h6v10h-6zM12 26h8v10h-8zM24 26h12v10H24z" fill="none" stroke="#f1f4f6" stroke-width="2" stroke-linejoin="round"/><circle cx="31" cy="31" r="2.4" fill="#ffd89a"/></svg>`;

const esc = (s: string) => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!));
const bare = (origin: string) => origin.replace(/^https?:\/\//, '');
const open = (origin: string) => window.location.replace(origin + '/');
const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T | null;
const say = (el: HTMLElement, text: string, cls = '') => { el.textContent = text; el.className = 'msg ' + cls; };

// Bumped whenever the user leaves a screen: a late answer from an earlier check must not switch host.
let generation = 0;

/** Only local hosts need Android's local network permission; a public https host does not. */
async function mayReach(origin: string): Promise<boolean> {
  if (!isLocalHost(new URL(origin).hostname)) return true;
  return (await localNetworkAccess(true)).granted;
}

function connecting(origin: string) {
  root.innerHTML = `<div class="center"><div class="spin" aria-hidden="true"></div><div id="connmsg" role="status" aria-live="polite"></div><button id="cancel">Change server</button></div>`;
  $('connmsg')!.textContent = `Connecting to ${bare(origin)}`;
  $('cancel')!.onclick = () => {
    generation++;
    window.stop();
    void setup(origin, '', true);
  };
}

async function boot() {
  const q = new URLSearchParams(location.search);
  let wantSetup = q.get('setup') === '1';
  if (isNative() && !wantSetup) {
    try { wantSetup = (await App.getLaunchUrl())?.url?.startsWith('floorboard://setup') ?? false; } catch { /* none */ }
  }
  void setKeepAwake(await loadKeepAwake(kv));
  const saved = await loadHost(kv);
  if (saved && !wantSetup) return connect(saved);
  // set by MainActivity when the panel itself failed to load
  const failed = q.get('error');
  const notice = failed ? (saved ? `The panel did not load from ${bare(saved)}. ${failed}` : failed) : '';
  await setup(saved, notice);
  await hideSplash();
}

async function connect(saved: string) {
  const mine = ++generation;
  connecting(saved);
  await hideSplash();
  if (!(await mayReach(saved))) { if (mine === generation) { await setup(saved, ''); await showAccess(); } return; }
  if (mine !== generation) return;
  const r = await checkHost(saved, httpGet, 3000);
  if (mine !== generation) return;
  if (r.ok) { open(saved); return; }
  await setup(saved, `The saved host is not answering (${bare(saved)}). ${r.error}`);
}
const hideSplash = async () => { if (isNative()) try { await SplashScreen.hide(); } catch { /* ignore */ } };

/** Shows or removes the "Local network access is off" card. */
async function showAccess(): Promise<boolean> {
  const access = await localNetworkAccess(false), slot = $('perm');
  if (!slot) return access.granted;
  if (access.granted) { slot.hidden = true; slot.innerHTML = ''; return true; }
  const settings = !!access.permanentlyDenied;
  slot.innerHTML = `<h2>Local network access is off</h2><p class="msg">Floorboard needs it to reach a host on your network.${settings ? ' Allow it in the app\'s settings, under Permissions.' : ''}</p>
    <div class="row"><button id="allow" class="primary">${settings ? 'Open app settings' : 'Allow access'}</button></div>`;
  slot.hidden = false;
  $('allow')!.onclick = async () => {
    if (settings) { await openAppSettings(); return; }
    await localNetworkAccess(true);
    await showAccess();
  };
  return false;
}

async function setup(saved: string | null, notice: string, focus = false) {
  const keep = await loadKeepAwake(kv);
  root.innerHTML = `<div class="wrap">
    <div class="brand">${MARK}<div><h1 id="title" tabindex="-1">${APP_NAME}</h1><p class="sub">Connect to your Floorboard host</p></div></div>
    <section class="card" id="perm" role="alert" hidden></section>
    ${notice ? `<div class="card" id="noticecard"><p class="msg err" id="notice" role="alert">${esc(notice)}</p></div>` : ''}
    <section class="card"><h2>Find on this network</h2>
      <div class="row"><button id="scan" class="primary">Search</button><p class="msg" id="scanmsg" role="status" aria-live="polite">Looks for a host on port 8095.</p></div>
      <label class="field" for="subnet">Other subnet (optional)</label>
      <div class="row"><input id="subnet" type="text" inputmode="decimal" autocomplete="off" placeholder="192.0.2" aria-describedby="scanmsg"/></div>
      <div class="bar" id="bar" aria-hidden="true" hidden><i></i></div><div id="found"></div></section>
    <section class="card"><h2>Enter an address</h2>
      <label class="field" for="addr">Host address</label>
      <div class="row"><input id="addr" type="text" inputmode="url" autocapitalize="off" autocomplete="off" spellcheck="false" placeholder="192.0.2.10" value="${esc(saved ?? '')}" aria-describedby="addrmsg"/><button id="go" class="primary">Connect</button></div>
      <p class="msg" id="addrmsg" role="status" aria-live="polite">A bare address uses http on port 8095. Plain http works on your local network only; use https elsewhere.</p>
      <div class="row">${saved ? '<button id="retry">Retry saved host</button><button id="forget">Forget</button>' : ''}</div></section>
    <section class="card"><h2>Settings</h2>
      <label class="toggle"><span>Keep screen on<br><span class="msg">For a tablet or foldable used as a wall panel</span></span><input id="keep" type="checkbox" ${keep ? 'checked' : ''}/></label></section>
    <p class="foot">${APP_NAME} ${APP_VERSION} &middot; the panel itself comes from your host</p></div>`;
  if (focus) $('title')!.focus();
  const addr = $<HTMLInputElement>('addr')!, subnet = $<HTMLInputElement>('subnet')!;
  const addrmsg = $('addrmsg')!, list = $('found')!;
  const invalid = (input: HTMLInputElement, bad: boolean) => { if (bad) input.setAttribute('aria-invalid', 'true'); else input.removeAttribute('aria-invalid'); };

  let checking = false;
  const busy = (on: boolean) => {
    checking = on;
    root.querySelectorAll<HTMLButtonElement>('#go, #retry, button.host').forEach(b => { b.disabled = on; });
  };
  /** Checks a host and opens it; progress and errors go to `out`, next to what was tapped. */
  const tryOrigin = async (origin: string, out: HTMLElement) => {
    if (checking) return;
    const mine = ++generation;
    $('noticecard')?.remove();
    busy(true);
    say(out, 'Checking…');
    if (!(await mayReach(origin))) {
      await showAccess();
      if (mine === generation) { busy(false); say(out, 'Local network access is off.', 'err'); }
      return;
    }
    const r = await checkHost(origin, httpGet, 4000);
    if (mine !== generation) return;
    if (!r.ok) { busy(false); say(out, r.error, 'err'); return; }
    await saveHost(kv, origin); connecting(origin); open(origin);
  };
  $('go')!.onclick = () => {
    const n = normaliseHostInput(addr.value);
    invalid(addr, !n.ok);
    if (!n.ok) { say(addrmsg, n.error, 'err'); return; }
    void tryOrigin(n.origin, addrmsg);
  };
  addr.onkeydown = e => { if (e.key === 'Enter') $('go')!.click(); };
  addr.oninput = () => invalid(addr, false);
  if (saved) {
    $('retry')!.onclick = () => void tryOrigin(saved, addrmsg);
    $('forget')!.onclick = async () => { generation++; await forgetHost(kv); await setup(null, '', true); };
  }
  ($<HTMLInputElement>('keep')!).onchange = async e => { const on = (e.target as HTMLInputElement).checked; await saveKeepAwake(kv, on); await setKeepAwake(on); };

  const scanBtn = $<HTMLButtonElement>('scan')!, scanmsg = $('scanmsg')!, bar = $('bar')!;
  const stop = (text: string, cls = '') => { bar.hidden = true; scanBtn.disabled = false; say(scanmsg, text, cls); };
  scanBtn.onclick = async () => {
    scanBtn.disabled = true; list.innerHTML = ''; invalid(subnet, false);
    const sub = subnet.value.trim(), extra = sub ? parseSubnet(sub) : null;
    if (sub && !extra) { invalid(subnet, true); stop('Use a subnet like 10.20.30.0/24.', 'err'); return; }
    if (!(await localNetworkAccess(true)).granted) { await showAccess(); stop('Local network access is off.', 'err'); return; }
    await showAccess();
    const cands = planProbe(extra ? [extra] : await localInterfaces());
    if (!cands.length) { stop('Could not read this device\'s network. Enter the address instead.', 'err'); return; }
    const fill = bar.firstElementChild as HTMLElement;
    fill.style.transform = 'scaleX(0)'; bar.hidden = false; say(scanmsg, 'Searching…');
    let checked = 0;
    const found = await runProbe(cands, async o => (await checkHost(o, httpGet, 900)).ok, {
      concurrency: 48, budgetMs: 4000,
      onProgress: (d, t) => { checked = d; fill.style.transform = `scaleX(${d / t})`; },
      onFound: o => {
        const b = document.createElement('button'); b.className = 'host';
        b.disabled = checking;
        b.innerHTML = `<span>Floorboard host</span><small>${esc(bare(o))}</small>`;
        const out = document.createElement('p'); out.className = 'msg'; out.setAttribute('role', 'status');
        b.onclick = () => void tryOrigin(o, out);
        list.append(b, out);
      },
    });
    stop(sweepNote(found.length, checked, cands.length), found.length ? 'ok' : '');
  };

  // a permission already refused is shown without waiting for a tap
  if (isNative() && (await localNetworkAccess(false)).permanentlyDenied) await showAccess();
}

// back from the app's settings: drop the card if access was granted there
if (isNative()) void App.addListener('appStateChange', ({ isActive }) => { if (isActive && $('perm') && !$('perm')!.hidden) void showAccess(); });

void boot();
