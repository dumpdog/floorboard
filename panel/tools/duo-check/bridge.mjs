// Messages between panel and app (docs/NATIVE-BRIDGE.md), and state that must survive folding and rotating.
import { launch, close, open, ok, selectRoom, setFold, send } from './lib.mjs';
await launch();
const book = { x:455.5, y:0, w:40, h:669, axis:'vertical', active:true };
const flat = { ...book, active:false };
const msgs = (p) => p.evaluate(() => window.__msgs);
const hash = (p) => p.evaluate(() => location.hash);
// ---- messages and events
{ const s = await open({ w:951, h:669, sa:{r:85}, fold: flat, native:true }); const p = s.page;
  let m = await msgs(p);
  const last = (t) => [...m].reverse().find((x) => x.type === t);
  ok(m[0].type === 'tabs' || m[0].type === 'toolbar', 'first messages are tabs/toolbar: ' + m.map((x) => x.type).join(','));
  ok(JSON.stringify(last('tabs').items.map((i) => i.id)) === '["home","devices","media","climate","security"]' && last('tabs').selected === 'home', 'tabs ids and selected home');
  ok(last('tabs').items.every((i) => i.title && i.icon), 'tabs have title and icon');
  ok(JSON.stringify(last('toolbar')) === JSON.stringify({ type:'toolbar', title:'Home', items:[{id:'scenes',title:'Scenes',icon:'scene'},{id:'status',title:'Status',icon:'status',on:false}] }), 'toolbar contents ' + JSON.stringify(last('toolbar')));
  ok(last('modal').open === false && last('theme').dark === true, 'modal false, theme dark');
  const n0 = m.length;
  await send(p, { type:'select', id:'media' }); await p.waitForTimeout(500);
  ok((await hash(p)) === '#/media', 'select media navigates');
  m = await msgs(p); ok(last('tabs').selected === 'media' && last('toolbar').title === 'Media', 'tabs selected media, toolbar title Media');
  await send(p, { type:'select', id:'devices' }); await p.waitForTimeout(500);
  await p.evaluate(() => { document.querySelector('.content').style.overflowY = 'scroll'; const c = document.querySelector('.content'); const f = document.createElement('div'); f.style.cssText = 'height:2000px;flex:none'; c.appendChild(f); c.scrollTop = 400; });
  const before = await p.evaluate(() => document.querySelector('.content').scrollTop);
  await send(p, { type:'select', id:'devices' }); await p.waitForTimeout(900);
  const after = await p.evaluate(() => document.querySelector('.content').scrollTop);
  ok(before > 100 && after === 0, `same page scrolls to top (${before} -> ${after})`);
  await send(p, { type:'toolbar', id:'scenes' }); await p.waitForTimeout(400);
  m = await msgs(p); ok(last('modal').open === true, 'scenes opens popup, modal true');
  await send(p, { type:'select', id:'home' }); await p.waitForTimeout(500);
  m = await msgs(p); ok(last('modal').open === false && (await hash(p)) === '#/home', 'select closes popup and goes home');
  await send(p, { type:'toolbar', id:'status' }); await p.waitForTimeout(400);
  m = await msgs(p); ok((await hash(p)) === '#/status' && last('tabs').selected === null && last('toolbar').items[1].on === true, 'status toolbar: page status, tabs selected null, status on');
  ok(!(await p.$('button.round, .pbar h1')), 'no panel nav buttons rendered');
  ok(!(await p.$('aside[aria-label=Navigation], .bnav, .tbar')), 'no sidebar, bottom nav or tablet bar');
  ok(!(await p.$('[data-testid=layout-card] [aria-label="Tablet layout"]')), 'tablet layout choice hidden in the app');
  ok(!!(await p.$('[data-testid=layout-card] [aria-label="Side panel when no room is selected"]')), 'side panel choice kept');
  await p.click('[data-testid=change-server]');
  ok((await p.evaluate(() => window.__setup)) === 1, 'Change server calls openSetup');
  ok(((await p.textContent('[data-testid=app-card]')) || '').includes('1.2.3'), 'version shown');
  const counts = {}; for (const x of await msgs(p)) { const k = JSON.stringify(x); counts[k] = (counts[k] || 0) + 1; }
  ok(Object.values(counts).every((c) => c <= 3), 'messages are deduped: no message repeated more than a few times ' + Math.max(...Object.values(counts)));
  ok(s.errors.length === 0, 'no page errors ' + s.errors); await s.ctx.close(); }
// ---- browser (no native): Change server absent, nav as today
{ const s = await open({ w:1280, h:800, native:false, hash:'#/status' });
  ok(!(await s.page.$('[data-testid=change-server]')), 'browser: no Change server');
  ok(!!(await s.page.$('aside[aria-label=Navigation]')), 'browser: sidebar present');
  ok(!!(await s.page.$('[aria-label="Tablet layout"]')), 'browser: layout choice present'); await s.ctx.close(); }
// ---- state across fold and resize
{ const s = await open({ w:951, h:669, fold: book, native:true }); const p = s.page;
  ok(await selectRoom(p, 0), 'room selected in book pose');
  const roomTitle = await p.textContent('[data-testid=side-panel] h2');
  await send(p, { type:'toolbar', id:'scenes' }); await p.waitForTimeout(400);
  await p.evaluate(() => { document.querySelector('.stage-row').__tag = 1; document.querySelector('.content').__tag = 1; });
  const st = async () => ({ hash: await hash(p), pop: !!(await p.$('[role=dialog]')), room: await p.textContent('[data-testid=side-panel] h2').catch(() => null), tag: await p.evaluate(() => document.querySelector('.content')?.__tag) });
  const a = await st();
  await setFold(p, flat); const b = await st();
  ok(JSON.stringify(a) === JSON.stringify(b) && b.pop && b.room === roomTitle, 'fold inactive keeps route, room, popup, nodes ' + JSON.stringify(b));
  await p.setViewportSize({ width:466, height:678 }); await p.waitForTimeout(500);
  const c = await st(); ok(c.pop && c.hash === '#/home' && c.tag === 1, 'resize to 466x678 keeps popup, route, nodes ' + JSON.stringify(c));
  await p.setViewportSize({ width:951, height:669 }); await p.waitForTimeout(500);
  const d = await st(); ok(d.pop && d.room === roomTitle && d.tag === 1, 'back to 951x669 keeps room ' + JSON.stringify(d));
  await setFold(p, book); const e = await st(); ok(e.pop && e.room === roomTitle && e.tag === 1, 'fold active again ' + JSON.stringify(e));
  await send(p, { type:'select', id:'media' }); await p.waitForTimeout(600);
  await p.fill('input[type=text]', 'abc'); await p.evaluate(() => { document.querySelector('.mp').__tag = 7; });
  await setFold(p, flat); await p.setViewportSize({ width:669, height:951 }); await p.waitForTimeout(500);
  ok(await p.evaluate(() => document.querySelector('.mp').__tag === 7 && document.querySelector('input[type=text]').value === 'abc'), 'media page not remounted by fold/rotation (search text kept)');
  
  ok(s.errors.length === 0, 'no page errors ' + s.errors); await s.ctx.close(); }
await close();
