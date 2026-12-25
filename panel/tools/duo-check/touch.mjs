// Real touches: a swipe that starts on a slider, a light pill or a dial scrolls and changes nothing; taps, holds and dial handles still work. Also the last used room and the mode menu.
// Changes lights and setpoints: never point BASE at a real home.
import { launch, close, open, ok } from './lib.mjs';
if (process.env.BASE) { console.error('touch.mjs changes lights and setpoints; it runs only against its own mock home.'); process.exit(2); }
await launch({ FB_MOCK_THERMOS: '5' });
const sa = { t: 28, r: 99, b: 34 };
async function swipe(p, x, y, dx, dy) {
  const c = await p.context().newCDPSession(p);
  await c.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] });
  for (let i = 1; i <= 12; i++) { await c.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x + dx * i / 12, y: y + dy * i / 12 }] }); await p.waitForTimeout(16); }
  await c.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }); await p.waitForTimeout(500);
}
const center = (p, sel) => p.evaluate((s) => { const r = document.querySelector(s).getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; }, sel);
const go = (hash) => open({ w: 466, h: 678, sa, native: true, hash });
const values = (p) => p.evaluate(() => [...document.querySelectorAll('[role=slider]')].filter((e) => e.getAttribute('aria-label') !== 'Seek').map((e) => e.getAttribute('aria-valuenow')).concat([...document.querySelectorAll('[aria-label$=setpoint]')].map((e) => e.textContent)).join());

for (const [hash, scroller, sel] of [['#/home', '.content', '[data-testid=room-focus] .lp'], ['#/media', '.mp', '.side2 .slider'], ['#/media', '.mp', '.stage'], ['#/media', '.mp', '.blist'], ['#/climate', '.content', '.ring svg'], ['#/climate', '.content', '.card']]) {
  const s = await go(hash), p = s.page; const [x, y] = await center(p, sel); const before = await values(p);
  await swipe(p, x, Math.min(y, 600), 4, -250);
  const top = await p.evaluate((q) => document.querySelector(q).scrollTop, scroller);
  ok(top > 100 && before === await values(p), `${hash} swipe on ${sel} scrolls (${Math.round(top)} px) and changes nothing`); await s.ctx.close();
}
{ const s = await go('#/home'), p = s.page; const sel = '[data-testid=room-focus] .lp'; const [x, y] = await center(p, sel);
  const st = () => p.evaluate((q) => document.querySelector(q).getAttribute('aria-pressed'), sel);
  const a = await st(); await p.touchscreen.tap(x, y); await p.waitForTimeout(300); const b = await st();
  ok(a !== b, `tapping a light pill toggles it (${a}, ${b})`);
  const c = await p.context().newCDPSession(p);
  await c.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] }); await p.waitForTimeout(700); await c.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }); await p.waitForTimeout(400);
  ok(await st() === b && await p.locator('[role=dialog] [role=slider]').count() > 0, 'holding a light pill opens the dimmer and does not toggle'); await s.ctx.close(); }
{ const s = await go('#/climate'), p = s.page; const [x, y] = await center(p, '[data-testid=dial-handle]'); const a = await values(p);
  await swipe(p, x, y, 45, 25); ok(a !== await values(p), 'dragging the handle changes the setpoint');
  const pick = p.locator('.pick').first();
  await pick.click(); const m = await p.locator('[data-testid=mode-menu]').boundingBox();
  ok(m.x >= 0 && m.y >= sa.t && m.x + m.width <= 466 - sa.r && m.y + m.height <= 678 - sa.b, 'mode menu inside the safe area');
  await p.keyboard.press('Escape'); ok(await p.locator('[data-testid=mode-menu]').count() === 0, 'Escape closes the mode menu');
  await pick.click(); await p.getByRole('menuitemradio', { name: 'Cool' }).click(); await p.waitForTimeout(300);
  ok((await pick.textContent()) === 'Cool' && await pick.evaluate((e) => e.classList.contains('active')), 'chosen mode is shown and active');
  await p.locator('.modes').first().getByText('Off').click(); await p.waitForTimeout(300);
  ok((await pick.textContent()) === 'Cool' && !(await pick.evaluate((e) => e.classList.contains('active'))), 'off: the button keeps the last mode'); await s.ctx.close(); }
{ const s = await go('#/home'), p = s.page; const focus = () => p.textContent('[data-testid=room-focus] .nm');
  await p.locator('[data-testid=room-card] .open', { hasText: 'Kitchen' }).first().click(); await p.waitForTimeout(500);
  await p.locator('[role=dialog] [data-testid=light-card] .switch').first().click(); await p.keyboard.press('Escape'); await p.waitForTimeout(700);
  ok(await focus() === 'Kitchen', 'Home shows the room last controlled'); await p.reload(); await p.waitForTimeout(1200); ok(await focus() === 'Kitchen', 'also after a reload'); await s.ctx.close(); }
await close();
