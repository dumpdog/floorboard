// Wall display: the wake tap never reaches the panel, an alarm ends the screensaver, night dim lets touches through, and the settings lock.
import { launch, close, open, ok, snap, audit } from './lib.mjs';
await launch({ FB_MOCK_PIN: '1' });
const prefs = (p) => (page) => page.evaluate((v) => localStorage.setItem('fb_wall_display', JSON.stringify(v)), p);
const start = async (o, p) => { const s = await open(o); s.page.setDefaultTimeout(5000); await prefs(p)(s.page); await s.page.reload(); await s.page.waitForSelector('.app'); await s.page.waitForTimeout(1200); return s; };
const up = (page) => page.locator('[data-testid=wall-screensaver]').count();
const tablet = { w: 1280, h: 800, hash: '#/status' };

{
  const s = await start(tablet, {}); const { page } = s;
  ok(await up(page) === 0 && await page.locator('[data-testid=night-dim]').count() === 0, 'off by default');
  await page.click('[data-testid=wall-preview]'); await page.waitForTimeout(500);
  ok(await up(page) === 1, 'preview shows the screensaver'); await snap(page, 'wall-clock');
  ok(await page.locator('[data-testid=wall-weather]').count() === 1 && await page.locator('[data-testid=wall-media]').count() === 1, 'weather and now playing');
  // what lies under the taps: count every event that gets past the shield
  await page.evaluate(() => { window.__leaks = []; for (const t of ['pointerdown', 'pointerup', 'mousedown', 'touchstart', 'click', 'keydown', 'keyup']) document.addEventListener(t, () => window.__leaks.push(t), true); });
  const leaks = () => page.evaluate(() => window.__leaks.splice(0).join());
  await page.locator('[data-testid=theme-light]').scrollIntoViewIfNeeded();
  const box = await page.locator('[data-testid=theme-light]').boundingBox(), x = box.x + box.width / 2, y = box.y + box.height / 2;
  const again = async () => { await page.evaluate(() => document.querySelector('[data-testid=wall-preview]').click()); await leaks(); await page.waitForTimeout(200); };
  for (const [name, act] of [
    ['touch', () => page.touchscreen.tap(x, y)],
    ['mouse', () => page.mouse.click(x, y)],
    ['slow mouse press', () => page.mouse.click(x, y, { delay: 900 })],
    ['key', () => page.keyboard.press('Enter')],
  ]) {
    if (await up(page) === 0) await again();
    await page.evaluate(() => document.querySelector('[data-testid=theme-light]').focus());
    await act(); await page.waitForTimeout(900);
    const l = await leaks();
    ok(await up(page) === 0 && l === '' && await page.evaluate(() => document.documentElement.dataset.theme) === 'dark', `${name} only wakes ${l}`);
  }
  await page.locator('[data-testid=theme-light]').tap(); await page.waitForTimeout(300);
  ok(await page.evaluate(() => document.documentElement.dataset.theme) === 'light', 'the next tap works again');
  ok(s.errors.length === 0, 'no page errors ' + s.errors.join(' | ')); await s.ctx.close();
}
{
  const s = await start({ ...tablet, w: 393, h: 852, sa: { t: 59, b: 34 } }, { dimEnabled: true, dimStart: '00:00', dimEnd: '23:59', dimOpacity: 0.6 }); const { page } = s;
  const level = async () => Number(await page.locator('[data-testid=night-dim]').evaluate((e) => getComputedStyle(e).opacity));
  await page.waitForTimeout(1500); ok(Math.abs(await level() - 0.36) < 0.01, 'dim is lighter while in use');
  await page.click('[data-testid=wall-preview]'); await page.waitForTimeout(1600);
  ok(await up(page) === 1 && Math.abs(await level() - 0.6) < 0.01, 'a touch passes the dim layer, full level behind the clock'); await snap(page, 'wall-clock-phone');
  await s.ctx.close();
}
{
  const s = await start(tablet, { lockSettings: true }); const { page } = s;
  const gate = () => page.locator('[data-testid=settings-gate]').count();
  ok(await gate() === 1 && await page.locator('[data-testid=wall-card]').count() === 0, 'settings are locked'); await snap(page, 'wall-gate');
  const a = await audit(page, { minTarget: 44 }); ok(a.small.length === 0 && a.overflowX.length === 0, 'gate geometry ' + a.small.join());
  for (const k of '0000') await page.click(`.gate .key:text-is("${k}")`);
  await page.click('.gate .go'); await page.waitForTimeout(400);
  ok(await page.textContent('[data-testid=settings-pin-error]') === 'wrong PIN' && await page.inputValue('[data-testid=settings-pin]') === '', 'wrong PIN is shown and the field is empty');
  await page.fill('[data-testid=settings-pin]', '1234'); await page.keyboard.press('Enter'); await page.waitForTimeout(400);
  ok(await gate() === 0, 'the right PIN opens them'); await page.locator('[data-testid=wall-card]').scrollIntoViewIfNeeded(); await snap(page, 'wall-card');
  await page.click('[data-testid=lock-settings-now]'); await page.waitForTimeout(200); ok(await gate() === 1, 'lock now');
  ok(!(await page.evaluate(() => JSON.stringify({ ...localStorage, ...sessionStorage }))).includes('1234'), 'the PIN is not stored');
  await s.ctx.close();
}
{
  // idle start and the alarm, with the page's clock moved forward
  const s = await open({ ...tablet, hash: '#/home' }); const { page } = s;
  await prefs({ enabled: true, idleMinutes: 1 })(page); await page.clock.install(); await page.reload(); await page.waitForSelector('.app');
  await page.clock.runFor(50_000); ok(await up(page) === 0, 'not before the idle time');
  await page.clock.runFor(15_000); ok(await up(page) === 1, 'starts after the idle time');
  const other = await s.ctx.newPage(); await other.goto(page.url());
  await other.evaluate(() => new Promise((r) => { const w = new WebSocket(location.origin.replace('http', 'ws') + '/ws'); w.onopen = () => { w.send(JSON.stringify({ cmd: 'alarm.arm', id: 700, mode: 'away', code: '1234' })); setTimeout(r, 300); }; }));
  await page.clock.runFor(1000); ok(await up(page) === 0, 'an alarm that is arming ends it at once');
  ok(s.errors.length === 0, 'no page errors ' + s.errors.join(' | ')); await s.ctx.close();
}
await close();
