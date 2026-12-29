// Shared helpers: starts the mock home (unless BASE is set), opens the panel as the iOS app would (insets, fold, native bars) and audits the geometry.
import { chromium } from 'playwright';
import { spawn } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const PORT = Number(process.env.FB_CHECK_PORT) || 18095;   // set it to run checks side by side
export const BASE = process.env.BASE || `http://localhost:${PORT}/`;
export const OUT = fileURLToPath(new URL('./shots/', import.meta.url));   // git-ignored
let browser, host;
process.on('exit', () => host?.kill());   // also when a check throws
let fails = 0;
export const ok = (c, m) => { if (!c) fails++; console.log(c ? 'ok  ' : 'FAIL', m); };
export async function launch(env = {}) {
  mkdirSync(OUT, { recursive: true });
  if (!process.env.BASE) {
    host = spawn(process.execPath, [fileURLToPath(new URL('../mock-home-host.mjs', import.meta.url)), String(PORT)], { env: { ...process.env, ...env }, stdio: 'ignore' });
    for (let i = 0; i < 50; i++) { try { await fetch(BASE); break; } catch { await new Promise((r) => setTimeout(r, 100)); } }
  }
  browser = await chromium.launch();
}
/** Ends the run: exit code 1 when a check failed. */
export async function close() { await browser?.close(); host?.kill(); console.log(fails ? `${fails} FAILED` : 'ALL OK'); process.exit(fails ? 1 : 0); }

/** opts: w,h, native (bool), sa {t,r,b,l}, fold {x,y,w,h,axis,active} */
export async function open(opts) {
  const { w, h, native = false, sa = {}, fold = null, hash = '#/home', query = '' } = opts;
  const ctx = await browser.newContext({ viewport: { width: w, height: h }, hasTouch: true, deviceScaleFactor: 1 });
  const page = await ctx.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  page.on('console', (m) => { if (m.type() === 'error' && !/favicon|404/.test(m.text())) errors.push(m.text()); });
  await page.addInitScript(({ native, sa, fold }) => {
    window.__msgs = [];
    window.__setup = 0;
    if (native) {
      window.FloorboardApp = { openSetup() { window.__setup++; }, isDebug() { return true; }, version() { return '1.2.3'; } };
      window.FloorboardNative = { platform: 'ios', bridge: 1, nav: true, layout: { fold } };
      window.webkit = { messageHandlers: { floorboard: { postMessage(m) { window.__msgs.push(JSON.parse(JSON.stringify(m))); } } } };
    }
    const apply = () => { for (const k of ['t', 'r', 'b', 'l']) if (sa[k] !== undefined) document.documentElement.style.setProperty('--sa-' + k, sa[k] + 'px'); };
    document.addEventListener('DOMContentLoaded', apply); if (document.documentElement) apply();
  }, { native, sa, fold });
  await page.goto(BASE + query + hash);
  await page.waitForSelector('.app');
  await page.waitForTimeout(1200);
  return { page, ctx, errors, opts };
}

export async function setFold(page, fold) {
  await page.evaluate((fold) => {
    window.FloorboardNative.layout = { fold };
    window.dispatchEvent(new CustomEvent('fb-native', { detail: { type: 'layout', layout: { fold } } }));
  }, fold);
  await page.waitForTimeout(500);
}
export const send = (page, detail) => page.evaluate((d) => window.dispatchEvent(new CustomEvent('fb-native', { detail: d })), detail);

/** Geometry audit: interactive elements (clipped to their scrolling ancestors) against insets and the fold; overflow; small targets. */
export async function audit(page, { sa = {}, fold = null, minTarget = 0, checkFold = true } = {}) {
  return page.evaluate(({ sa, fold, minTarget, checkFold }) => {
    const W = innerWidth, H = innerHeight;
    const ins = { t: sa.t || 0, r: sa.r || 0, b: sa.b || 0, l: sa.l || 0 };
    const out = { overflowX: [], inInset: [], onFold: [], small: [], count: 0 };
    if (document.documentElement.scrollWidth > W + 1) out.overflowX.push('document ' + document.documentElement.scrollWidth);
    const sel = 'button, a[href], input, select, textarea, [role=button], [role=tab], [role=slider], .slider';
    const visible = (el) => { const cs = getComputedStyle(el); return cs.visibility !== 'hidden' && cs.display !== 'none' && +cs.opacity > 0.05 && el.getClientRects().length > 0 && !el.closest('[aria-hidden=true]'); };
    for (const el of document.querySelectorAll(sel)) {
      if (!visible(el)) continue;
      const r0 = el.getBoundingClientRect();
      let r = { l: r0.left, t: r0.top, r: r0.right, b: r0.bottom };
      for (let p = el.parentElement; p; p = p.parentElement) {
        const cs = getComputedStyle(p);
        if (cs.overflowX !== 'visible' || cs.overflowY !== 'visible') { const pr = p.getBoundingClientRect(); r = { l: Math.max(r.l, pr.left), t: Math.max(r.t, pr.top), r: Math.min(r.r, pr.right), b: Math.min(r.b, pr.bottom) }; }
      }
      if (r.r - r.l < 1 || r.b - r.t < 1) continue;
      const name = (el.getAttribute('aria-label') || el.textContent || el.className || el.tagName).toString().trim().slice(0, 40).replace(/\s+/g, ' ');
      const tag = el.tagName.toLowerCase() + '.' + String(el.className?.baseVal ?? el.className).split(' ')[0] + ' "' + name + '" ' + Math.round(r.l) + ',' + Math.round(r.t) + ' ' + Math.round(r.r - r.l) + 'x' + Math.round(r.b - r.t);
      out.count++;
      if (r.r > W + 1) out.overflowX.push(tag);
      if (r.l < ins.l - 0.5 || r.r > W - ins.r + 0.5 || r.t < ins.t - 0.5 || r.b > H - ins.b + 0.5) out.inInset.push(tag);
      if (checkFold && fold && fold.active) {
        const f = { l: fold.x, t: fold.y, r: fold.x + fold.w, b: fold.y + fold.h };
        if (r.l < f.r - 0.5 && f.l < r.r - 0.5 && r.t < f.b - 0.5 && f.t < r.b - 0.5) out.onFold.push(tag);
      }
      if (minTarget && Math.min(r0.width, r0.height) < minTarget - 0.5 && !el.matches('.slider, [role=slider]')) out.small.push(tag);
    }
    return out;
  }, { sa, fold, minTarget, checkFold });
}

export async function selectRoom(page, index = 0) {
  const n = await page.evaluate(() => document.querySelectorAll('.plan .room, .plan rect.room, .plan polygon').length);
  for (let i = index; i < n; i++) {
    const box = await page.evaluate((i) => { const el = document.querySelectorAll('.plan .room, .plan rect.room, .plan polygon')[i]; const r = el.getBoundingClientRect(); return { x: r.x + r.width * 0.12, y: r.y + r.height * 0.8 }; }, i);
    await page.mouse.click(box.x, box.y); await page.waitForTimeout(500);
    if (await page.$('[data-testid=side-panel][data-slot^=room]')) return true;
  }
  return false;
}
export const snap = (page, name) => page.screenshot({ path: OUT + name + '.png' });
