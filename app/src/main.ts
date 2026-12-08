import './style.css';
import { App } from '@capacitor/app';
import { SplashScreen } from '@capacitor/splash-screen';
import { isNative, httpGet, kv, setKeepAwake, localInterfaces } from './native';
import { normaliseHostInput } from './lib/url';
import { checkHost } from './lib/validate';
import { planProbe, runProbe, parseSubnet } from './lib/subnet';
import { loadHost, saveHost, forgetHost, loadKeepAwake, saveKeepAwake } from './lib/storage';

// "Floorboard Alpha", plus "Debug" when the native debug build says so (window.FloorboardApp comes from MainActivity on Android)
const fbNative = (window as unknown as { FloorboardApp?: { isDebug?: () => boolean; version?: () => string } }).FloorboardApp;
const IS_DEBUG = !!fbNative?.isDebug?.();
const APP_NAME = 'Floorboard Alpha' + (IS_DEBUG ? ' Debug' : '');
const APP_VERSION = fbNative?.version?.() || '0.1.0-alpha';

const root = document.getElementById('app')!;
const MARK = `<svg viewBox="0 0 48 48" aria-hidden="true"><rect x="3" y="3" width="42" height="42" rx="10" fill="#2a3136" stroke="#03a9f4" stroke-width="2"/><path d="M12 12h14v10H12zM30 12h6v10h-6zM12 26h8v10h-8zM24 26h12v10H24z" fill="none" stroke="#f1f4f6" stroke-width="2" stroke-linejoin="round"/><circle cx="31" cy="31" r="2.4" fill="#ffd89a"/></svg>`;

const esc = (s: string) => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!));
const open = (origin: string) => window.location.replace(origin + '/');

function connecting(origin: string) {
  root.innerHTML = `<div class="center"><div class="spin"></div><div>Connecting to ${esc(origin.replace(/^https?:\/\//, ''))}</div></div>`;
}

async function boot() {
  const q = new URLSearchParams(location.search);
  let wantSetup = q.get('setup') === '1';
  if (isNative() && !wantSetup) {
    try { wantSetup = (await App.getLaunchUrl())?.url?.startsWith('floorboard://setup') ?? false; } catch { /* none */ }
  }
  void setKeepAwake(await loadKeepAwake(kv));
  const saved = await loadHost(kv);
  if (saved && !wantSetup) {
    connecting(saved);
    const r = await checkHost(saved, httpGet, 3000);
    await hideSplash();
    if (r.ok) { open(saved); return; }
    return setup(saved, `The saved host is not answering (${saved.replace(/^https?:\/\//, '')}). ${r.error}`);
  }
  await hideSplash();
  setup(saved, '');
}
const hideSplash = async () => { if (isNative()) try { await SplashScreen.hide(); } catch { /* ignore */ } };

async function setup(saved: string | null, notice: string) {
  const keep = await loadKeepAwake(kv);
  root.innerHTML = `<div class="wrap">
    <div class="brand">${MARK}<div><h1>${APP_NAME}</h1><p class="sub">Connect to your Floorboard host</p></div></div>
    ${notice ? `<div class="card"><p class="msg err" id="notice" role="alert">${esc(notice)}</p></div>` : ''}
    <section class="card"><h2>Find on this network</h2>
      <div class="row"><button id="scan" class="primary">Search</button><span class="msg" id="scanmsg">Looks for a host on port 8095.</span></div>
      <div class="row"><input id="subnet" type="text" inputmode="decimal" autocomplete="off" placeholder="Other subnet, e.g. 10.20.30.0/24" aria-label="Other subnet to search"/></div>
      <div class="bar" id="bar" hidden><i></i></div><div id="found"></div></section>
    <section class="card"><h2>Enter an address</h2>
      <div class="row"><input id="addr" type="text" inputmode="url" autocapitalize="off" autocomplete="off" spellcheck="false" placeholder="192.0.2.10 or https://panel.example.com" value="${esc(saved ?? '')}" aria-label="Host address"/><button id="go" class="primary">Connect</button></div>
      <p class="msg" id="addrmsg">A bare address uses http on port 8095. Plain http works on your local network only; use https elsewhere.</p>
      <div class="row">${saved ? '<button id="retry">Retry saved host</button><button id="forget">Forget</button>' : ''}</div></section>
    <section class="card"><h2>Settings</h2>
      <label class="toggle"><span>Keep screen on<br><span class="msg">For a tablet or foldable used as a wall panel</span></span><input id="keep" type="checkbox" ${keep ? 'checked' : ''}/></label></section>
    <p class="foot">${APP_NAME} ${APP_VERSION} &middot; the panel itself comes from your host</p></div>`;
  const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T | null;
  const addrmsg = $('addrmsg')!;
  const say = (el: HTMLElement, text: string, cls = '') => { el.textContent = text; el.className = 'msg ' + cls; };

  const tryOrigin = async (origin: string) => {
    say(addrmsg, 'Checking�');
    const r = await checkHost(origin, httpGet, 4000);
    if (!r.ok) { say(addrmsg, r.error, 'err'); return; }
    await saveHost(kv, origin); connecting(origin); open(origin);
  };
  $('go')!.onclick = () => {
    const n = normaliseHostInput(($<HTMLInputElement>('addr')!).value);
    if (!n.ok) { say(addrmsg, n.error, 'err'); return; }
    void tryOrigin(n.origin);
  };
  ($<HTMLInputElement>('addr')!).onkeydown = e => { if (e.key === 'Enter') $('go')!.click(); };
  if (saved) {
    $('retry')!.onclick = () => void tryOrigin(saved);
    $('forget')!.onclick = async () => { await forgetHost(kv); setup(null, ''); };
  }
  ($<HTMLInputElement>('keep')!).onchange = async e => { const on = (e.target as HTMLInputElement).checked; await saveKeepAwake(kv, on); await setKeepAwake(on); };

  const scanBtn = $<HTMLButtonElement>('scan')!, scanmsg = $('scanmsg')!, bar = $('bar')!, list = $('found')!;
  scanBtn.onclick = async () => {
    scanBtn.disabled = true; list.innerHTML = ''; bar.hidden = false; say(scanmsg, 'Searching�');
    const sub = ($<HTMLInputElement>('subnet')!).value.trim(), extra = sub ? parseSubnet(sub) : null;
    if (sub && !extra) { bar.hidden = true; scanBtn.disabled = false; say(scanmsg, 'Use a subnet like 10.20.30.0/24.', 'err'); return; }
    const cands = planProbe(extra ? [extra] : await localInterfaces());
    if (!cands.length) { bar.hidden = true; scanBtn.disabled = false; say(scanmsg, 'Could not read this device\'s network. Enter the address instead.', 'err'); return; }
    const fill = bar.firstElementChild as HTMLElement;
    const found = await runProbe(cands, async o => (await checkHost(o, httpGet, 900)).ok, {
      concurrency: 48, budgetMs: 4000,
      onProgress: (d, t) => { fill.style.width = `${Math.round(100 * d / t)}%`; },
      onFound: o => {
        const b = document.createElement('button'); b.className = 'host';
        b.innerHTML = `<span>Floorboard host</span><small>${esc(o.replace(/^http:\/\//, ''))}</small>`;
        b.onclick = () => void tryOrigin(o); list.appendChild(b);
      },
    });
    bar.hidden = true; scanBtn.disabled = false;
    say(scanmsg, found.length ? `Found ${found.length}. Tap one to connect.` : 'No host found. Enter its address below.', found.length ? 'ok' : '');
  };
}

void boot();


