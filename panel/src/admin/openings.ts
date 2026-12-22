// Floor plan tab: "Doors and windows" editor. Shows the plan SVG of a floor with the openings drawn over it (the same drawing code as the panel),
// lets you place, move, rotate, resize, flip, link to a security sensor and delete them with pointer events (mouse and touch), and lists every
// opening with a warning for missing links and for door/window sensors that are not placed yet. Changes go into the floorplan.json text of the page
// (host.writeDoc) and are saved with the page's existing PUT (host.save). Live sensor state comes from GET security/sensors every few seconds.
import { api } from './api';
import { clear, field, focusKey, h, keepFocus, loadError, scrollBehavior, statusLine } from './dom';
import {
  addOpening, deleteOpening, linkSensor, openingRows, parseAngle, parseLength, sensorChoices, sensorWord, unplacedDoorSensors, updateOpening, wallSegments, type PlanDoc,
} from './logic';
import {
  angleFromHandle, clampLength, endpoints, hitRect, isDoor, matchSensor, moveTo, newOpening, normAngle, openingClasses, openingShapes, openingState,
  openingTransform, resizeFromEnd, rotateHandle, rotated, snapAngle, snapAngleSoft, snapToWall, TYPE_LABEL, unitOf, MAX_LENGTH, MIN_LENGTH, type Pt,
} from '../lib/floorplan/openings';
import { parseViewBox } from '../lib/floorplan/panzoom';
import type { Opening, OpeningType } from '../lib/floorplan/types';
import type { SecuritySensor } from '../lib/protocol';
import '../lib/floorplan/openings.css';

export interface EditorHost {
  readDoc(): PlanDoc | null;
  writeDoc(d: PlanDoc): void;
  save(): Promise<boolean>;
  loadSvg(file: string): Promise<string>;
  /** True while the page's floorplan.json (or floor fields) differ from the stored file. */
  dirty(): boolean;
}

const NS = 'http://www.w3.org/2000/svg';
const svgEl = (tag: string, attrs: Record<string, string | number> = {}): SVGElement => {
  const e = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, String(v));
  return e;
};
const ADD: [OpeningType, string][] = [['door-exterior', 'Exterior door'], ['door-interior', 'Interior door'], ['door-bifold', 'Bifold door'], ['door-garage', 'Garage door'], ['window', 'Window']];

export function openingsEditor(host: EditorHost): { el: HTMLElement; refresh(): Promise<void>; syncDirty(): void; destroy(): void } {
  // ---- state ----
  let doc: PlanDoc | null = null;
  let floorId = '';
  let selected: string | null = null;
  let placing: OpeningType | null = null;
  let sensors: SecuritySensor[] | null = null;
  const armed = false;   // the admin has no alarm state, so an open door shows amber here
  let svgText = '';
  let svgFor = '';
  let walls: [Pt, Pt][] = [];
  type Drag = { kind: 'move'; id: string; dx: number; dy: number } | { kind: 'a' | 'b'; id: string; ox: number; oy: number } | { kind: 'rot'; id: string; turn: number };
  let drag: Drag | null = null;
  let moved = false;

  // ---- elements ----
  const msg = h('p', { class: 'hint small' });
  const floorSel = h('select', {});
  const snapAng = h('input', { type: 'checkbox', checked: true, id: 'opn-snap-angle' });
  const snapWall = h('input', { type: 'checkbox', checked: true, id: 'opn-snap-wall' });
  const toolbar = h('div', { class: 'row wrap opn-tools', role: 'toolbar', 'aria-label': 'Add to the plan' });
  const stage = h('div', { class: 'opn-stage', 'data-testid': 'opening-stage', tabindex: '0', role: 'group', 'aria-label': 'Floor plan. Arrow keys move the selected door or window, Shift moves further, Delete removes it.' });
  const planEl = h('div', { class: 'plan' });
  const ovl = svgEl('svg', { class: 'ovl', preserveAspectRatio: 'xMidYMid meet' }) as SVGSVGElement;
  stage.append(planEl, ovl);
  const props = h('div', { class: 'opn-props stack' });
  const listEl = h('div', { class: 'stack' });
  const warnEl = h('div', { class: 'stack' });
  const st = statusLine();
  const dirtyPill = h('span', { class: 'pill warn tight', hidden: true, role: 'status' }, 'Draft: click Save to apply');
  const undoEl = h('div', { class: 'undo row wrap', hidden: true, role: 'status' });
  const loadErr = h('div', {});
  const sensorErr = h('div', {});

  const addBtns = new Map<OpeningType, HTMLButtonElement>();
  for (const [t, label] of ADD) {
    const b = h('button', { class: 'btn', type: 'button', 'data-add': t, 'aria-pressed': 'false', onclick: () => { placing = placing === t ? null : t; syncTools(); } }, '+ ' + label);
    addBtns.set(t, b); toolbar.append(b);
  }
  const centreBtn = h('button', { class: 'btn', type: 'button', disabled: true, 'data-testid': 'opening-add-center', onclick: () => { const b = vb(); place(b.x + b.w / 2, b.y + b.h / 2); focusKey(props, 'x'); } }, 'Add at center');
  toolbar.append(centreBtn);
  toolbar.append(h('label', { class: 'check' }, snapAng, 'Snap angle to 90'), h('label', { class: 'check' }, snapWall, 'Snap to walls'));
  function syncTools() {
    for (const [t, b] of addBtns) { b.setAttribute('aria-pressed', String(placing === t)); b.classList.toggle('primary', placing === t); }
    stage.classList.toggle('placing', !!placing);
    centreBtn.disabled = !placing;
    msg.textContent = placing ? 'Click or tap on the plan where the ' + TYPE_LABEL[placing].toLowerCase() + ' goes, or use Add at center.' : 'Pick a door or window above, then click the plan or use Add at center. Drag to move, drag the round ends to resize, drag the third handle to rotate. You can also type the position below.';
  }

  // ---- helpers ----
  const floors = () => doc?.floors ?? [];
  const floor = () => floors().find(f => f.id === floorId) ?? floors()[0];
  const vb = () => parseViewBox(floor()?.viewBox ?? '0 0 1000 640');
  const unit = () => unitOf(vb().w);
  const ops = () => (doc?.openings ?? []).filter(o => (o.floorId || floors()[0]?.id) === floor()?.id);
  const sel = () => (doc?.openings ?? []).find(o => o.id === selected);
  const pxScale = (): number => { const m = ovl.getScreenCTM(); return m && m.a > 0 ? 1 / m.a : 1; };   // SVG units per screen pixel
  function toSvg(e: PointerEvent): Pt {
    const m = ovl.getScreenCTM(); if (!m) return { x: 0, y: 0 };
    const q = new DOMPoint(e.clientX, e.clientY).matrixTransform(m.inverse());
    const b = vb(); return { x: Math.min(b.x + b.w, Math.max(b.x, q.x)), y: Math.min(b.y + b.h, Math.max(b.y, q.y)) };
  }
  function commit(): void { if (!doc) return; host.writeDoc(doc); st.set(''); }
  const syncDirty = () => { dirtyPill.hidden = !host.dirty(); };
  const redraw = () => { render(); renderProps(); renderLists(); };
  function place(x: number, y: number): void {
    if (!doc || !placing || !floor()) return;
    const o = newOpening(placing, floor()!.id, x, y, (doc.openings ?? []).map(k => k.id), unit());
    doc = addOpening(doc, o); selected = o.id; placing = null; undoEl.hidden = true; syncTools(); commit(); redraw();
  }
  function remove(id: string): void {
    if (!doc) return;
    const rows = openingRows(doc, sensors).map(r => r.id), at = rows.indexOf(id), gone = (doc.openings ?? []).find(o => o.id === id);
    if (!gone) return;
    doc = deleteOpening(doc, id); selected = null; commit(); redraw();
    clear(undoEl); undoEl.hidden = false;
    undoEl.append(h('span', { class: 'grow' }, `Removed ${gone.label || TYPE_LABEL[gone.type].toLowerCase()}. Draft: click Save to apply.`),
      h('button', { class: 'btn', type: 'button', onclick: () => { if (!doc) return; doc = addOpening(doc, gone); selected = gone.id; undoEl.hidden = true; commit(); redraw(); focusKey(listEl, 'row-' + gone.id); } }, 'Undo'));
    const next = rows[at + 1] ?? rows[at - 1];
    if (!next || !focusKey(listEl, 'row-' + next)) addBtns.get('door-exterior')?.focus();
  }

  // ---- drawing ----
  function drawOpening(o: Opening): SVGElement {
    const s = matchSensor(o, sensors ?? []), state = openingState(o, sensors ? s : undefined, armed);
    const g = svgEl('g', { class: openingClasses(sensors ? state : (o.sensor || o.sensorEntity ? 'closed' : 'unlinked'), 'security', true) + ' type-' + o.type + (o.id === selected ? ' picked' : ''), 'data-opening': o.id, transform: openingTransform(o) });
    // at least 44 screen pixels each way
    const hr = hitRect(o, unit()), min = 44 * pxScale(), w = Math.max(hr.w, min), ht = Math.max(hr.h, min);
    g.append(svgEl('rect', { class: 'hit', x: hr.x - (w - hr.w) / 2, y: hr.y - (ht - hr.h) / 2, width: w, height: ht }));
    for (const sh of openingShapes(o, unit())) {
      if (sh.t === 'rect') g.append(svgEl('rect', { class: sh.c, x: sh.x, y: sh.y, width: sh.w, height: sh.h }));
      else if (sh.t === 'line') g.append(svgEl('line', { class: sh.c, x1: sh.x1, y1: sh.y1, x2: sh.x2, y2: sh.y2 }));
      else g.append(svgEl('path', { class: sh.c, d: sh.d }));
    }
    return g;
  }
  /** Where the three handles are drawn: far enough apart to hit by finger, and always inside the plan. */
  function handlePoints(o: Opening): { a: Pt; b: Pt; rot: Pt; flipped: boolean } {
    const px = pxScale(), box = vb(), m = 13 * px;
    const inside = (p: Pt) => p.x >= box.x + m && p.x <= box.x + box.w - m && p.y >= box.y + m && p.y <= box.y + box.h - m;
    const clamp = (p: Pt): Pt => ({ x: Math.min(box.x + box.w - m, Math.max(box.x + m, p.x)), y: Math.min(box.y + box.h - m, Math.max(box.y + m, p.y)) });
    const spread = (p: Pt): Pt => { const dx = p.x - o.x, dy = p.y - o.y, d = Math.hypot(dx, dy) || 1, k = Math.max(d, 40 * px) / d; return clamp({ x: o.x + dx * k, y: o.y + dy * k }); };
    const [a, b] = endpoints(o), far = Math.max(o.length * 0.5, 14 * px) + 30 * px;
    const up = rotateHandle(o, -far), flipped = !inside(up);
    return { a: spread(a), b: spread(b), rot: clamp(flipped ? rotateHandle(o, far) : up), flipped };
  }
  function drawHandles(o: Opening): SVGElement {
    const px = pxScale(), g = svgEl('g', { class: 'hnds' });
    const { a, b, rot } = handlePoints(o), base = rotateHandle(o, 0);
    g.append(svgEl('line', { class: 'stem', x1: base.x, y1: base.y, x2: rot.x, y2: rot.y, 'stroke-width': 1.5 * px }));
    for (const [k, p] of [['a', a], ['b', b], ['rot', rot]] as [string, Pt][]) {
      g.append(svgEl('circle', { class: 'hnd-hit', 'data-h': k, cx: p.x, cy: p.y, r: 22 * px }));
      g.append(svgEl('circle', { class: 'hnd ' + k, 'data-h': k, cx: p.x, cy: p.y, r: 11 * px, 'stroke-width': 2 * px }));
    }
    return g;
  }
  function render(): void {
    const f = floor(); if (!f) return;
    const b = vb(); ovl.setAttribute('viewBox', `${b.x} ${b.y} ${b.w} ${b.h}`);
    stage.style.aspectRatio = `${b.w} / ${b.h}`;
    clear(ovl);
    for (const o of ops()) ovl.append(drawOpening(o));
    const so = sel(); if (so && (so.floorId || floors()[0].id) === f.id) ovl.append(drawHandles(so));
  }

  // ---- side panel of the selected opening ----
  let sensorSel: HTMLSelectElement | HTMLInputElement | null = null;
  function renderProps(): void { keepFocus(props, drawProps); }
  function drawProps(): void {
    clear(props);
    const o = sel();
    if (!o || !doc) { props.append(h('p', { class: 'hint small' }, 'Select a door or window on the plan to edit it.')); sensorSel = null; return; }
    const id = o.id, u = unit();
    const apply = (patch: Partial<Opening>) => { if (!doc) return; doc = updateOpening(doc, id, patch, u); commit(); redraw(); };
    const bounds = vb();
    const coord = (axis: 'x' | 'y') => {
      const input = h('input', { type: 'text', inputmode: 'decimal', value: String(Math.round((sel()?.[axis] ?? 0) * 10) / 10), 'data-k': axis, 'data-testid': 'opening-' + axis, onchange: () => {
        const v = Number(input.value), cur = sel();
        if (!input.value.trim() || !Number.isFinite(v) || !cur) { renderProps(); st.set('Position must be a number.', 'bad'); return; }
        const n = moveTo(cur, axis === 'x' ? v : cur.x, axis === 'y' ? v : cur.y, bounds);
        apply({ x: n.x, y: n.y });
      } });
      return input;
    };
    const type = h('select', { 'data-k': 'type', onchange: () => { if (doc) { const t = type.value as OpeningType; doc = updateOpening(doc, id, { type: t, length: clampLength(t, sel()?.length ?? 60, u) }, u); commit(); redraw(); } } }, ...ADD.map(([t, l]) => h('option', { value: t, selected: t === o.type }, l)));
    const len = h('input', { type: 'text', inputmode: 'decimal', value: String(o.length), 'data-k': 'length', 'data-testid': 'opening-length', onchange: () => { const v = parseLength(len.value, o.type, u); if (v === null) { len.value = String(o.length); st.set(`Length must be ${Math.round(MIN_LENGTH[o.type] * u)} to ${Math.round(MAX_LENGTH[o.type] * u)}.`, 'bad'); } else apply({ length: v }); } });
    const ang = h('input', { type: 'text', inputmode: 'decimal', value: String(o.angle), 'data-k': 'angle', 'data-testid': 'opening-angle', onchange: () => { const v = parseAngle(ang.value); if (v === null) ang.value = String(o.angle); else apply({ angle: normAngle(v) }); } });
    const label = h('input', { type: 'text', value: o.label ?? '', maxlength: '80', placeholder: 'optional', 'data-k': 'label', onchange: () => apply({ label: label.value.trim() }) });
    const turn = (deg: number, text: string) => h('button', { class: 'btn', type: 'button', 'data-k': 'turn' + text, 'aria-label': `Rotate ${text} degrees`, onclick: () => { const cur = sel(); if (cur) apply({ angle: rotated(cur, deg).angle }); } }, text);
    const flip = isDoor(o.type) && o.type !== 'door-garage' ? h('button', { class: 'btn', type: 'button', 'data-testid': 'opening-flip', 'data-k': 'flip', onclick: () => apply({ flip: !o.flip }) }, 'Flip swing side') : null;
    // sensor: a drop-down of door/window sensors with their live state, unlinked first; a text box when the host cannot list them
    let sensorField: HTMLElement;
    if (sensors) {
      const sel2 = h('select', { 'data-testid': 'opening-sensor', 'data-k': 'sensor', onchange: () => {
        if (!doc) return; const v = sel2.value;
        doc = linkSensor(doc, id, v === '' ? null : sensors!.find(s => String(s.id) === v) ?? null); commit(); redraw();
      } });
      const choices = sensorChoices(doc, id, sensors), cur = matchSensor(o, sensors);
      sel2.append(h('option', { value: '' }, '(no sensor)'));
      if (!cur && (o.sensor || o.sensorEntity)) sel2.append(h('option', { value: '__gone', selected: true }, (o.sensor || o.sensorEntity) + ' (not found)'));
      const grp = (title: string, g: string) => { const items = choices.filter(c => c.group === g); if (items.length === 0) return; sel2.append(h('optgroup', { label: title }, ...items.map(c => h('option', { value: String(c.sensor.id), selected: c.sensor === cur, 'data-sensor': String(c.sensor.id) }, c.label)))); };
      grp('Linked', 'current'); grp('Not placed yet (open the door to see which one changes)', 'free'); grp('Used by another opening', 'taken');
      sensorSel = sel2; sensorField = field('Sensor', sel2, 'Live state is shown next to each name. Sensors not placed yet come first.');
    } else {
      const t = h('input', { type: 'text', value: o.sensor ?? '', placeholder: 'Sensor name as the panel shows it', 'data-k': 'sensor', onchange: () => apply({ sensor: t.value.trim() }) });
      sensorSel = t; sensorField = field('Sensor name', t, 'The host could not list its sensors, so type the name exactly as the Security tab shows it.');
    }
    props.append(
      h('div', { class: 'card-title small' }, TYPE_LABEL[o.type] + ' ' + o.id),
      field('Type', type), field('Length', len, `Width of the opening along the wall (${Math.round(MIN_LENGTH[o.type] * u)} to ${Math.round(MAX_LENGTH[o.type] * u)}). You can also drag its round ends on the plan.`),
      h('div', { class: 'floor-fields' }, field('X position', coord('x')), field('Y position', coord('y'))),
      field('Angle', ang, 'Degrees along the wall: 0 = horizontal, 90 = vertical.'),
      h('div', { class: 'row wrap' }, turn(-90, '-90'), turn(-15, '-15'), turn(15, '+15'), turn(90, '+90'), flip),
      sensorField, field('Label', label),
      h('div', { class: 'row wrap' }, h('button', { class: 'btn danger', type: 'button', 'data-testid': 'opening-delete', 'aria-label': 'Delete ' + (o.label || TYPE_LABEL[o.type].toLowerCase()), onclick: () => remove(id) }, 'Delete')),
    );
  }

  // ---- lists ----
  function renderLists(): void { keepFocus(listEl, drawLists); }
  function drawLists(): void {
    syncDirty();
    clear(listEl); clear(warnEl);
    if (!doc) return;
    const rows = openingRows(doc, sensors);
    if (rows.length === 0) listEl.append(h('p', { class: 'hint small' }, 'No doors or windows yet.'));
    for (const r of rows) {
      const row = h('button', { class: 'player opn-row' + (r.id === selected ? ' on' : ''), type: 'button', 'aria-pressed': String(r.id === selected), 'data-testid': 'opening-row', 'data-k': 'row-' + r.id, onclick: () => select(r.id, true) },
        h('span', { class: 'grow' }, h('span', { class: 'row wrap item-head' }, h('span', {}, r.label ? `${r.label} (${r.type})` : r.type), h('span', { class: 'pill tight' }, r.floor)),
          h('span', { class: 'small muted opn-sub' }, r.sensor ? r.sensor + (r.state ? ' - ' + r.state : '') : 'no sensor linked')),
        r.warn ? h('span', { class: 'pill warn' }, r.warn) : null);
      listEl.append(row);
    }
    if (!sensors) return;
    const free = unplacedDoorSensors(doc, sensors);
    warnEl.append(h('div', { class: 'row wrap' }, h('b', {}, 'Door and window sensors not placed yet'), free.length ? h('span', { class: 'pill warn', 'data-testid': 'unplaced-badge' }, String(free.length)) : h('span', { class: 'pill ok' }, 'all placed')));
    for (const s of free) warnEl.append(h('div', { class: 'ent' }, h('div', { class: 'grow' }, h('div', {}, s.name), h('div', { class: 'small muted' }, ((s as SecuritySensor & { room?: string }).room || 'Unassigned') + ' - ' + (s.entityId || s.class))), h('span', { class: 'pill' + (s.on && s.online ? ' warn' : '') }, sensorWord(s))));
  }

  function select(id: string | null, scroll = false): void {
    selected = id;
    const o = sel();
    if (o && o.floorId && o.floorId !== floorId) { void switchFloor(o.floorId); return; }
    redraw();
    if (scroll) stage.scrollIntoView({ block: 'nearest', behavior: scrollBehavior() });
  }

  // ---- pointer events (mouse, touch and pen) ----
  ovl.addEventListener('pointerdown', (e: PointerEvent) => {
    if (!doc || !floor() || e.button > 0) return;
    const p = toSvg(e), target = e.target as Element;
    const handle = target.closest?.('[data-h]')?.getAttribute('data-h');
    const hit = target.closest?.('[data-opening]')?.getAttribute('data-opening');
    moved = false;
    const current = sel();
    if (handle && current) {
      const pts = handlePoints(current), ends = endpoints(current);
      if (handle === 'rot') drag = { kind: 'rot', id: current.id, turn: pts.flipped ? 0 : 180 };
      else { const end = ends[handle === 'a' ? 0 : 1], drawn = handle === 'a' ? pts.a : pts.b; drag = { kind: handle as 'a' | 'b', id: current.id, ox: end.x - drawn.x, oy: end.y - drawn.y }; }
    }
    else if (hit) {
      const o = (doc.openings ?? []).find(x => x.id === hit); if (!o) return;
      if (selected !== hit) { selected = hit; renderProps(); renderLists(); }
      drag = { kind: 'move', id: hit, dx: o.x - p.x, dy: o.y - p.y };
    } else if (placing) {
      place(p.x, p.y);
      return;
    } else { select(null); return; }
    ovl.setPointerCapture(e.pointerId); e.preventDefault(); render();
  });
  ovl.addEventListener('pointermove', (e: PointerEvent) => {
    if (!drag || !doc) return;
    const o = (doc.openings ?? []).find(x => x.id === drag!.id); if (!o) return;
    const p = toSvg(e); moved = true;
    let next: Opening = o;
    if (drag.kind === 'move') {
      next = moveTo(o, p.x + drag.dx, p.y + drag.dy, vb());
      if (snapWall.checked) { const s = snapToWall(next, walls, 18 * pxScale()); if (s) next = { ...next, ...s }; }
    } else if (drag.kind === 'rot') {
      const a = normAngle(angleFromHandle(o, p) + drag.turn);
      next = { ...o, angle: snapAng.checked ? snapAngle(a) : snapAngleSoft(a, 90, 5) };
    } else next = { ...o, ...resizeFromEnd(o, drag.kind, { x: p.x + drag.ox, y: p.y + drag.oy }, unit()) };
    doc = { ...doc, openings: (doc.openings ?? []).map(x => (x.id === o.id ? next : x)) };
    render();
  });
  const end = () => { if (!drag) return; drag = null; if (moved) { commit(); renderProps(); renderLists(); } render(); };
  ovl.addEventListener('pointerup', end); ovl.addEventListener('pointercancel', end);
  stage.addEventListener('keydown', (e) => {
    const step: Record<string, [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
    const d = step[e.key], o = sel();
    if (!d || !o || !doc) return;
    e.preventDefault();
    const by = (e.shiftKey ? 20 : 2) * unit(), n = moveTo(o, o.x + d[0] * by, o.y + d[1] * by, vb());
    doc = updateOpening(doc, o.id, { x: n.x, y: n.y }, unit()); commit(); redraw();
  });
  const onDelete = (e: KeyboardEvent) => {
    if (!stage.isConnected || !selected || e.key !== 'Delete' || /^(INPUT|TEXTAREA|SELECT)$/.test((e.target as HTMLElement)?.tagName ?? '')) return;
    remove(selected);
  };
  window.addEventListener('keydown', onDelete);

  // ---- loading ----
  async function loadPlan(): Promise<void> {
    const f = floor(); if (!f) return;
    const file = f.svg.slice(f.svg.lastIndexOf('/') + 1);
    if (svgFor !== file) {
      try { svgText = await host.loadSvg(file); svgFor = file; clear(loadErr); }
      catch (e) {
        svgText = ''; svgFor = ''; clear(loadErr);
        loadErr.append(loadError(`The SVG of this floor could not be loaded: ${(e as Error).message}`, () => { void loadPlan().then(render); }));
      }
    }
    planEl.innerHTML = svgText.replace(/<\?xml[^>]*\?>/g, '').replace(/<!DOCTYPE[^>]*>/gi, '').replace(/<script[\s\S]*?<\/script>/gi, '');
    const s = planEl.querySelector('svg');
    if (s) { s.setAttribute('viewBox', f.viewBox ?? '0 0 1000 640'); s.setAttribute('width', '100%'); s.setAttribute('height', '100%'); s.setAttribute('preserveAspectRatio', 'xMidYMid meet'); }
    const pts: string[] = [];
    for (const e of planEl.querySelectorAll('#walls polyline, #walls polygon')) pts.push(e.getAttribute('points') ?? '');
    for (const e of planEl.querySelectorAll('#walls line')) pts.push(`${e.getAttribute('x1')},${e.getAttribute('y1')} ${e.getAttribute('x2')},${e.getAttribute('y2')}`);
    walls = wallSegments(pts);
  }
  async function switchFloor(id: string): Promise<void> { floorId = id; floorSel.value = id; await loadPlan(); redraw(); }
  floorSel.addEventListener('change', () => { selected = null; void switchFloor(floorSel.value); });

  async function pollSensors(): Promise<void> {
    try {
      const r = await api('GET', 'security/sensors');
      const prev = JSON.stringify(sensors);
      sensors = (r.sensors as SecuritySensor[]) ?? [];
      clear(sensorErr);
      if (JSON.stringify(sensors) !== prev) { render(); renderLists(); if (prev === 'null') renderProps(); updateOptionStates(); }
    } catch (e) {
      if (sensors !== null || sensorErr.firstChild) return;
      sensorErr.append(loadError(`Could not list the sensors: ${(e as Error).message}`, () => { clear(sensorErr); void pollSensors(); }));
      renderProps();
    }
  }
  /** keep the open drop-down stable: only the words in the option texts change while it is open */
  function updateOptionStates(): void {
    if (!doc || !selected || !(sensorSel instanceof HTMLSelectElement)) return;
    const choices = sensorChoices(doc, selected, sensors ?? []);
    for (const c of choices) { const opt = sensorSel.querySelector(`option[data-sensor="${c.sensor.id}"]`); if (opt && opt.textContent !== c.label) opt.textContent = c.label; }
  }
  let timer: ReturnType<typeof setInterval> | null = null;
  function startPolling(): void {
    if (timer) return;
    timer = setInterval(() => { if (stage.isConnected && document.visibilityState !== 'hidden') void pollSensors(); }, 2500);
  }

  async function refresh(): Promise<void> {
    doc = host.readDoc();
    clear(floorSel);
    if (!doc) { msg.textContent = 'floorplan.json below is not valid yet. Fix it there first.'; clear(ovl); clear(props); clear(listEl); clear(warnEl); syncDirty(); return; }
    for (const f of floors()) floorSel.append(h('option', { value: f.id }, f.name ?? f.id));
    if (!floors().some(f => f.id === floorId)) floorId = (floors().find(f => f.level === 0) ?? floors()[0])?.id ?? '';
    floorSel.value = floorId; syncTools();
    await loadPlan();
    redraw();
    void pollSensors(); startPolling();
  }

  const saveBtn = h('button', { class: 'btn primary', type: 'button', 'data-testid': 'opening-save', onclick: async () => {
    saveBtn.disabled = true; try { if (await host.save()) { undoEl.hidden = true; syncDirty(); st.set('Saved. Open panels reload the plan now.', 'ok'); } else st.set('Not saved: see the message under floorplan.json below.', 'bad'); } finally { saveBtn.disabled = false; }
  } }, 'Save doors and windows');

  const el = h('div', { class: 'stack' },
    h('div', { class: 'row wrap' }, field('Floor', floorSel), dirtyPill), msg, toolbar, loadErr, stage, undoEl, sensorErr,
    h('div', { class: 'opn-cols' }, h('div', { class: 'stack' }, h('h3', { class: 'card-title small' }, 'Selected'), props), h('div', { class: 'stack' }, h('h3', { class: 'card-title small' }, 'Doors and windows'), listEl, warnEl)),
    h('div', { class: 'row wrap' }, saveBtn, st.el));
  const destroy = () => { if (timer) clearInterval(timer); timer = null; window.removeEventListener('keydown', onDelete); };
  return { el, refresh, syncDirty, destroy };
}
