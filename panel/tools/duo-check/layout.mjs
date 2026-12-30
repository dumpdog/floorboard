// Every page at the sizes and poses of an iPhone Duo and an ordinary iPhone: nothing outside the screen, under the system's bars or on the fold; hit targets of 44 px.
// The sizes are test data only; the panel and the app must not contain them.
import { launch, close, open, ok, audit, snap, selectRoom, send } from './lib.mjs';
await launch();
const book = { x: 455.5, y: 0, w: 40, h: 669, axis: 'vertical', active: true };
const laptop = { x: 0, y: 455.5, w: 669, h: 40, axis: 'horizontal', active: true };
// Pages that still put controls on the fold (docs/ROADMAP.md, "to build"). Remove a line here when its page is fixed.
const KNOWN = [];
const cases = [
  ['closed', { w: 466, h: 678, sa: { t: 28, r: 99, b: 34 } }],
  ['closed-sideways', { w: 678, h: 466, sa: { r: 85 } }],
  ['open-sideways', { w: 951, h: 669, sa: { t: 28, r: 96, b: 20 } }],
  ['open-upright', { w: 669, h: 951, sa: { t: 60, b: 80 } }],
  ['book', { w: 951, h: 669, sa: { r: 85 }, fold: book }],
  ['book-left', { w: 951, h: 669, sa: { l: 85 }, fold: book }],
  ['laptop', { w: 669, h: 951, sa: { t: 60, b: 80 }, fold: laptop }],
  ['iphone', { w: 393, h: 852, sa: { t: 59, b: 90 } }],
];
const only = process.argv.slice(2);   // names of cases to run (default all); with FB_CHECK_PORT the parts can run side by side
for (const [name, o] of cases.filter(([n]) => only.length === 0 || only.includes(n))) {
  const s = await open({ ...o, native: true });
  const check = async (what) => {
    await s.page.waitForTimeout(600); await snap(s.page, `${name}-${what}`);
    // the bottom inset is not checked: pages scroll under the tab bar on purpose
    const a = await audit(s.page, { sa: { ...o.sa, b: 0 }, fold: o.fold, minTarget: 44, checkFold: !KNOWN.includes(`${name.split('-')[0]} ${what}`) });
    const bad = [...a.overflowX, ...a.inInset, ...a.onFold, ...a.small];
    ok(bad.length === 0, `${name} ${what} (${a.count} controls) ${bad.slice(0, 4).join(' | ')}`);
    if (!o.fold) return;
    // the same with the page scrolled: nothing may cross the fold on the way (the first position is checked above)
    for (const part of [0.5, 1]) {
      const moved = await s.page.evaluate((part) => [...document.querySelectorAll('.content, .fpane')].filter((el) => { el.scrollTop = part * (el.scrollHeight - el.clientHeight); return el.scrollTop > 0; }).length, part);
      if (!moved) return;
      await s.page.waitForTimeout(150);
      const b = await audit(s.page, { sa: { ...o.sa, b: 0 }, fold: o.fold, checkFold: !KNOWN.includes(`${name.split('-')[0]} ${what}`) });
      if (part === 1) await snap(s.page, `${name}-${what}-end`);
      ok(b.onFold.length === 0, `${name} ${what} scrolled ${part * 100} % ${b.onFold.slice(0, 4).join(' | ')}`);
    }
  };
  for (const page of ['home', 'devices', 'media', 'climate', 'security', 'status']) { await s.page.evaluate((h) => { location.hash = h; }, '#/' + page); await check(page); }
  if (o.fold) {
    await s.page.evaluate(() => { location.hash = '#/home'; }); await s.page.waitForTimeout(600);
    ok(await selectRoom(s.page, 0), `${name} room selected`); await check('home-room');
    await send(s.page, { type: 'toolbar', id: 'scenes' }); await check('home-popup');
  }
  ok(s.errors.length === 0, `${name} no page errors ${s.errors.join(' | ')}`);
  await s.ctx.close();
}
await close();
