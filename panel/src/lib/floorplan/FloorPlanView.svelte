<script lang="ts">
  // Renders one floor: inlined SVG + a light overlay of device icons, pan/zoom through ONE CSS transform on a wrapper.
  // No filters, blur or shadows. Room tint is written onto the plan shapes (fill + fill-opacity) from the live state.
  import { fanLight, roomLights, roomMedia, type ModelData } from '../model';
  import { chipWidth, lightGlow, mediaIndicator, roomLevel, shapeGeom, type ShapeGeom } from './style';
  import { fmtTemp } from '../model';
  import { clampView, contentToSvg, dist, HOME, mid, panBy, pinch, toContent, zoomAt, parseViewBox, type Pt, type View } from './panzoom';
  import { classifySwipe, swipeCandidate, swipeFollow, SWIPE, type Dir } from './floors';
  import { motionOk } from '../motion';
  import type { Floor, MatchedDevice, MatchedRoom, Opening } from './types';
  import OpeningsLayer from './OpeningsLayer.svelte';
  import { planDeviceLabel, planRoomLabel } from './a11y';
  import { openingBounds, unitOf, type OpeningMode } from './openings';

  interface Props {
    floor: Floor; svgText: string; data: ModelData;
    rooms: MatchedRoom[]; devices: MatchedDevice[];
    interactive?: boolean; editing?: boolean;
    selectedShape?: string | null; selectedDevice?: number | null;
    onroom?: (shapeId: string, room: MatchedRoom | undefined) => void;
    ondevice?: (index: number) => void;
    onlong?: (index: number) => void;
    onmove?: (index: number, x: number, y: number) => void;
    onempty?: () => void;
    /** a vertical swipe, Shift + wheel: ask for the floor above ('up') or below ('down') */
    onswipe?: (dir: Dir) => void;
    /** is there a floor in that direction (else the plan only rubber-bands) */
    canGo?: { up: boolean; down: boolean };
    /** doors and windows (all floors; the view draws the ones of its floor), docs/FLOORPLAN.md */
    openings?: Opening[];
    openingMode?: OpeningMode;
    /** a tap on a door or window (Security view only): the index in openings[] and the screen position of the tap */
    onopening?: (index: number, at: { x: number; y: number }) => void;
    /** rooms (ids) where a motion sensor is detecting something: tinted */
    motionRooms?: ReadonlySet<number>;
    /** the room whose controls a side panel shows: outlined in the accent colour */
    highlightRoom?: number | null;
  }
  let { floor, svgText, data, rooms, devices, interactive = true, editing = false, selectedShape = null, selectedDevice = null,
    onroom, ondevice, onlong, onmove, onempty, onswipe, canGo = { up: false, down: false }, openings = [], openingMode = 'home', onopening, motionRooms, highlightRoom = null }: Props = $props();

  let vp: HTMLDivElement;
  let planEl: HTMLDivElement;
  let overlayEl: SVGSVGElement;
  let vw = $state(1000), vh = $state(600);
  let view = $state<View>({ ...HOME });
  let badges = $state<{ key: string; x: number; y: number; playing: boolean }[]>([]);
  /** Outlines of the rooms whose lights are on, redrawn in the overlay as the glow (fill + soft wide stroke + crisp stroke). */
  let glows = $state<{ key: string; level: number; geom: ShapeGeom }[]>([]);
  /** Outlines of the rooms where a motion sensor detects something. */
  let motionGlows = $state<{ key: string; geom: ShapeGeom }[]>([]);
  let selGlows = $state<{ key: string; geom: ShapeGeom }[]>([]);
  let dragging = $state<{ index: number; x: number; y: number } | null>(null);
  /** vertical offset of the plan while a floor swipe follows the finger (px), and whether the finger is still down */
  let swipeDy = $state(0);
  let swiping = $state(false);
  let multi = false;   // a second finger joined this gesture: never a floor swipe

  /** Box that fits the building (walls / footprint) when the drawing has one, so a big yard does not shrink the plan. Device coordinates stay in the floor's own units. */
  let fit = $state<string | null>(null);
  const vbStr = $derived(fit ?? floor.viewBox);
  const vb = $derived(parseViewBox(vbStr));
  const counter = $derived(1 / Math.sqrt(view.s));   // icons grow slower than the plan so they stay tappable and tidy
  const floorRooms = $derived(rooms.filter((r) => (r.map.floorId ?? floor.id) === floor.id));
  const floorDevices = $derived(devices.filter((d) => d.map.floorId === floor.id));
  const floorOpenings = $derived(openings.map((o, index) => ({ index, o })).filter((x) => x.o.floorId === floor.id));
  /** Radius (in a marker's own units) of its invisible hit area: at least 44 px on screen, however small the plan is drawn. */
  const hitR = $derived(Math.max(22, 22.5 / (Math.min(vw / vb.w, vh / vb.h) * view.s * counter || 1)));
  const unit = $derived(unitOf(parseViewBox(floor.viewBox).w));

  export function reset(): void { view = { ...HOME }; }
  /** Small rubber-band bounce toward dir (nothing in that direction). Skipped when motion is off. */
  export function bounce(dir: Dir): void {
    if (!motionOk()) return;
    swiping = false; swipeDy = dir === 'up' ? -22 : 22;
    setTimeout(() => { swipeDy = 0; }, 130);
  }
  export function centerSvg(): Pt {
    return contentToSvg(toContent(view, vw / 2, vh / 2), vw, vh, vbStr);
  }

  // ---- paint the plan from state ----
  function shapeOf(r: MatchedRoom): Element | null {
    return r.map.svgId ? planEl?.querySelector('#' + CSS.escape(r.map.svgId)) ?? null : null;
  }
  $effect(() => {
    void svgText; void floor.id;
    const els = [...(planEl?.querySelectorAll('#walls, #footprint, .fit') ?? [])] as unknown as SVGGraphicsElement[];
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const e of els) { if (typeof e.getBBox !== 'function') continue; const b = e.getBBox(); if (b.width <= 0) continue; x0 = Math.min(x0, b.x); y0 = Math.min(y0, b.y); x1 = Math.max(x1, b.x + b.width); y1 = Math.max(y1, b.y + b.height); }
    if (!isFinite(x0)) { fit = null; return; }
    const full = parseViewBox(floor.viewBox), pad = 40;
    // devices outside the building (e.g. in the yard) still count
    for (const d of floorDevices) { x0 = Math.min(x0, d.map.x - 30); y0 = Math.min(y0, d.map.y - 30); x1 = Math.max(x1, d.map.x + 30); y1 = Math.max(y1, d.map.y + 30); }
    for (const { o } of floorOpenings) { const b = openingBounds({ ...o, type: 'window' }); x0 = Math.min(x0, b.x0); y0 = Math.min(y0, b.y0); x1 = Math.max(x1, b.x1); y1 = Math.max(y1, b.y1); }
    x0 = Math.max(full.x, x0 - pad); y0 = Math.max(full.y, y0 - pad); x1 = Math.min(full.x + full.w, x1 + pad); y1 = Math.min(full.y + full.h, y1 + pad);
    fit = [x0, y0, x1 - x0, y1 - y0].map((n) => Math.round(n)).join(' ');
  });
  $effect(() => {
    void svgText;
    const svg = planEl?.querySelector('svg');
    if (!svg) return;
    svg.setAttribute('viewBox', vbStr);
    svg.setAttribute('width', '100%'); svg.setAttribute('height', '100%');
    svg.setAttribute('preserveAspectRatio', 'xMidYMid meet');
  });
  $effect(() => {
    void svgText;
    const nb: typeof badges = [];
    const ng: typeof glows = [];
    const nm: typeof motionGlows = [];
    const ns: typeof selGlows = [];
    for (const r of floorRooms) {
      const el = shapeOf(r) as SVGGraphicsElement | null;
      const lights = r.roomId === null ? [] : roomLights(data, r.roomId);
      const lv = roomLevel(lights);
      if (el && lv >= 0) { const g = shapeGeom(el); if (g) ng.push({ key: String(r.index), level: lv, geom: g }); }
      if (el && highlightRoom !== null && r.roomId === highlightRoom) { const g = shapeGeom(el); if (g) ns.push({ key: String(r.index), geom: g }); }
      if (el && r.roomId !== null && motionRooms?.has(r.roomId)) { const g = shapeGeom(el); if (g) nm.push({ key: String(r.index), geom: g }); }
      if (!el) continue;
      const media = r.roomId === null ? [] : roomMedia(data, r.roomId);
      const on = media.filter((m) => m.power === 'on');
      if (on.length > 0 && typeof el.getBBox === 'function') {
        const b = el.getBBox();
        nb.push({ key: String(r.index), x: b.x + b.width - 26, y: b.y + 26, playing: on.some((m) => mediaIndicator(m, data.players) === 'playing') });
      }
    }
    badges = nb; glows = ng; motionGlows = nm; selGlows = ns;
  });
  $effect(() => {
    void svgText; void selectedShape; void editing;
    for (const el of planEl?.querySelectorAll('.sel') ?? []) el.classList.remove('sel');
    if (editing && selectedShape) planEl?.querySelector('#' + CSS.escape(selectedShape))?.classList.add('sel');
  });

  // ---- keyboard and screen readers: the room shapes of the drawing become buttons (polygons, devices and openings get theirs in the markup) ----
  const roomText = (r: MatchedRoom) => planRoomLabel(r.map.roomName ?? 'Room', r.roomId, data);
  $effect(() => {
    void svgText;
    if (!planEl) return;
    const want = new Map<Element, string>();
    if (interactive) {
      for (const r of floorRooms) { const el = shapeOf(r); if (el) want.set(el, roomText(r)); }
      if (editing) for (const el of planEl.querySelectorAll('.room[id]')) if (!want.has(el)) want.set(el, 'Shape ' + el.id + ', not assigned to a room');
    }
    // attributes are only removed from shapes that stopped being buttons, so live updates never drop the focus
    for (const el of planEl.querySelectorAll('[data-kb]')) if (!want.has(el)) for (const a of ['data-kb', 'tabindex', 'role', 'aria-label']) el.removeAttribute(a);
    for (const [el, name] of want) { el.setAttribute('data-kb', ''); el.setAttribute('tabindex', '0'); el.setAttribute('role', 'button'); el.setAttribute('aria-label', name); }
  });
  function key(e: KeyboardEvent) {
    const hold = e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey);
    if (!interactive || e.repeat || (!hold && e.key !== 'Enter' && e.key !== ' ')) return;
    const t = e.target as Element;
    const dev = devOf(t);
    if (dev !== null) { e.preventDefault(); if (hold || (e.shiftKey && !editing)) onlong?.(dev); else ondevice?.(dev); return; }
    if (hold) return;
    const oi = openOf(t);
    if (oi !== null) {
      if (!onopening) return;
      e.preventDefault();
      const b = t.getBoundingClientRect();
      onopening(oi, { x: b.x + b.width / 2, y: b.y + b.height / 2 });
      return;
    }
    const poly = t.getAttribute('data-poly');
    if (poly !== null) { e.preventDefault(); onroom?.('poly:' + poly, floorRooms.find((r) => r.index === Number(poly))); return; }
    if (t.hasAttribute('data-kb')) { e.preventDefault(); onroom?.(t.id, floorRooms.find((r) => r.map.svgId === t.id)); }
  }

  // ---- gestures ----
  const pts = new Map<number, Pt>();
  let pinchStart: { view: View; mid: Pt; dist: number } | null = null;
  let tap: { x: number; y: number; t: number; target: Element | null; dev: number | null; moved: boolean; long: boolean } | null = null;
  let longTimer: ReturnType<typeof setTimeout> | null = null;
  let lastTap = { x: -999, y: -999, t: 0 };
  let last: Pt = { x: 0, y: 0 };
  let lastWheelFloor = 0;

  const local = (e: PointerEvent): Pt => { const r = vp.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };
  const devOf = (t: EventTarget | null): number | null => {
    const el = (t as Element | null)?.closest?.('[data-dev]');
    return el ? Number(el.getAttribute('data-dev')) : null;
  };
  const openOf = (t: EventTarget | null): number | null => {
    const el = (t as Element | null)?.closest?.('[data-opening]');
    return el ? Number(el.getAttribute('data-opening')) : null;
  };
  function clearLong() { if (longTimer) { clearTimeout(longTimer); longTimer = null; } }

  function down(e: PointerEvent) {
    if (!interactive) return;
    vp.setPointerCapture(e.pointerId);
    const p = local(e); pts.set(e.pointerId, p); last = p;
    if (pts.size === 1) { multi = false; swiping = false; }
    if (pts.size === 2) {
      multi = true; swiping = false; swipeDy = 0;
      const [a, b] = [...pts.values()];
      pinchStart = { view: { ...view }, mid: mid(a, b), dist: dist(a, b) };
      clearLong(); dragging = null; if (tap) tap.moved = true;
      return;
    }
    const dev = devOf(e.target);
    tap = { x: p.x, y: p.y, t: Date.now(), target: e.target as Element, dev, moved: false, long: false };
    if (dev !== null) {
      if (editing) {
        const d = devices.find((x) => x.index === dev);
        if (d) dragging = { index: dev, x: d.map.x, y: d.map.y };
      } else {
        longTimer = setTimeout(() => { longTimer = null; if (tap && !tap.moved) { tap.long = true; onlong?.(dev); } }, 500);
      }
    }
  }
  function svgPoint(e: PointerEvent): Pt {
    const m = overlayEl.getScreenCTM();
    if (!m) return { x: 0, y: 0 };
    const q = new DOMPoint(e.clientX, e.clientY).matrixTransform(m.inverse());
    return { x: Math.min(vb.x + vb.w, Math.max(vb.x, q.x)), y: Math.min(vb.y + vb.h, Math.max(vb.y, q.y)) };
  }
  function move(e: PointerEvent) {
    if (!pts.has(e.pointerId)) return;
    const p = local(e); pts.set(e.pointerId, p);
    if (pinchStart && pts.size >= 2) {
      const [a, b] = [...pts.values()];
      view = pinch(pinchStart.view, pinchStart.mid, pinchStart.dist, mid(a, b), dist(a, b), vw, vh);
      return;
    }
    if (!tap) return;
    if (!tap.moved && Math.hypot(p.x - tap.x, p.y - tap.y) > 8) { tap.moved = true; clearLong(); }
    if (!tap.moved) return;
    if (dragging) { const q = svgPoint(e); dragging = { index: dragging.index, x: q.x, y: q.y }; return; }
    if (onswipe && !multi && tap.dev === null && view.s <= SWIPE.fitScale) {
      const s = { start: { x: tap.x, y: tap.y }, end: p, scale: view.s, touches: 1, onDevice: false };
      if (swiping || swipeCandidate(s)) {
        swiping = true;
        const dy = p.y - tap.y;
        swipeDy = swipeFollow(dy, dy < 0 ? canGo.up : canGo.down);
        return;
      }
    }
    view = panBy(view, p.x - last.x, p.y - last.y, vw, vh);
    last = p;
  }
  function up(e: PointerEvent) {
    if (!pts.has(e.pointerId)) return;
    pts.delete(e.pointerId);
    clearLong();
    if (pts.size < 2) pinchStart = null;
    if (pts.size > 0 || !tap) return;
    const t = tap; tap = null;
    const wasSwiping = swiping; swiping = false;
    if (dragging) { const d = dragging; dragging = null; if (t.moved) onmove?.(d.index, d.x, d.y); else ondevice?.(d.index); return; }
    if (t.moved && !multi && onswipe && e.type !== 'pointercancel') {
      const dir = classifySwipe({ start: { x: t.x, y: t.y }, end: local(e), ms: Date.now() - t.t, scale: view.s, touches: 1, onDevice: t.dev !== null });
      if (dir && canGo[dir]) { onswipe(dir); return; }   // keep the offset: this floor slides on from where the finger left it
    }
    if (wasSwiping) swipeDy = 0;
    if (t.moved || t.long || e.type === 'pointercancel') return;
    const now = Date.now();
    if (now - lastTap.t < 320 && Math.hypot(t.x - lastTap.x, t.y - lastTap.y) < 30) { lastTap.t = 0; reset(); onempty?.(); return; }
    lastTap = { x: t.x, y: t.y, t: now };
    if (t.dev !== null) { ondevice?.(t.dev); return; }
    const oi = onopening ? openOf(t.target) : null;
    if (oi !== null) { onopening?.(oi, { x: e.clientX, y: e.clientY }); return; }
    // room: nearest element with an id inside the plan
    let el: Element | null = t.target;
    while (el && el !== planEl && el !== vp) {
      if (el.id && el.tagName.toLowerCase() !== 'svg') {
        const id = el.id;
        const room = floorRooms.find((r) => r.map.svgId === id);
        if (room || editing) { onroom?.(id, room); return; }
      }
      const poly = el.getAttribute?.('data-poly');
      if (poly !== null && poly !== undefined) { const room = floorRooms.find((r) => r.index === Number(poly)); onroom?.('poly:' + poly, room); return; }
      el = el.parentElement;
    }
    onempty?.();
  }

  $effect(() => {
    if (!interactive || !vp) return;
    const h = (e: WheelEvent) => {
      e.preventDefault();
      if (e.shiftKey && onswipe) {   // Shift + wheel: change floor (browsers may report it as a horizontal wheel)
        const now = Date.now(), d = e.deltaY || e.deltaX;
        if (d === 0 || now - lastWheelFloor < 420) return;
        lastWheelFloor = now;
        const dir: Dir = d > 0 ? 'down' : 'up';
        if (canGo[dir]) onswipe(dir); else bounce(dir);
        return;
      }
      const r = vp.getBoundingClientRect();
      view = zoomAt(view, e.clientX - r.left, e.clientY - r.top, Math.exp(-e.deltaY * 0.0015), vw, vh);
    };
    vp.addEventListener('wheel', h, { passive: false });
    return () => vp.removeEventListener('wheel', h);
  });

  const polyBox = (pts: string) => pts.trim().split(/\s+/).map((p) => p.split(',').map(Number));
</script>

<!-- svelte-ignore a11y_no_noninteractive_element_interactions (pointer gestures pan and zoom; keys act on the focused buttons inside) -->
<div class="viewport" role="group" aria-label="Floor plan" onkeydown={key} class:inert={!interactive} bind:this={vp} bind:clientWidth={vw} bind:clientHeight={vh}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up}>
  <div class="drift" class:settle={!swiping} style="transform: translateY({swipeDy}px); opacity: {1 - Math.min(Math.abs(swipeDy), 90) / 260}">
  <div class="wrap" class:hasbg={!!floor.image} style="transform: translate({view.x}px, {view.y}px) scale({view.s})">
    {#if floor.image}
      <svg class="bgimg" viewBox={vbStr} preserveAspectRatio="xMidYMid meet" aria-hidden="true"><image href={floor.image} x={vb.x} y={vb.y} width={vb.w} height={vb.h} preserveAspectRatio="none" /></svg>
    {/if}
    <div class="plan" bind:this={planEl}>{@html svgText}</div>
    <svg class="overlay" bind:this={overlayEl} viewBox={vbStr} preserveAspectRatio="xMidYMid meet" aria-hidden="false">
      <defs><radialGradient id="hpglow"><stop offset="0" stop-color="#ffe7a3" stop-opacity=".3" /><stop offset="1" stop-color="#ffe7a3" stop-opacity="0" /></radialGradient></defs>
      {#each floorRooms as r (r.index)}
        {#if r.map.polygon}
          {@const lv = r.roomId === null ? -1 : roomLevel(roomLights(data, r.roomId))}
          <!-- svelte-ignore a11y_no_noninteractive_tabindex (role="button" whenever it has a tabindex) -->
          <polygon class="poly" class:lit={lv >= 0} data-poly={r.index} tabindex={interactive ? 0 : undefined} role={interactive ? 'button' : undefined} aria-label={interactive ? roomText(r) : undefined} points={r.map.polygon} style="--lv: {Math.max(0, lv)}"
            class:sel={editing && selectedShape === 'poly:' + r.index} />
        {/if}
      {/each}
      {#each glows as g (g.key)}
        <svelte:element this={g.geom.tag} class="glow-soft" style="--lv: {g.level}" {...g.geom.attrs} />
        <svelte:element this={g.geom.tag} class="glow-edge" style="--lv: {g.level}" {...g.geom.attrs} />
      {/each}
      {#each selGlows as g (g.key)}
        <svelte:element this={g.geom.tag} class="room-sel" data-testid="room-selected" {...g.geom.attrs} />
      {/each}
      {#each motionGlows as g (g.key)}
        <svelte:element this={g.geom.tag} class="glow-motion" {...g.geom.attrs} />
      {/each}
      <OpeningsLayer items={floorOpenings} {data} mode={openingMode} interactive={!!onopening} {unit} />
      {#each badges as b (b.key)}
        <g class="badge" transform="translate({b.x} {b.y}) scale({counter})">
          <circle r="14" class="badge-bg" />
          <g transform="translate(-9 -9) scale(0.75)" class="ic"><path d="M4 9v6h4l5 4V5L8 9H4zM17 9a4 4 0 010 6" /></g>
          {#if b.playing}<circle cx="12" cy="-12" r="5" class="playing" />{/if}
        </g>
      {/each}
      {#each floorDevices as d (d.index)}
        {@const pos = dragging?.index === d.index ? dragging : d.map}
        {@const k = d.map.kind}
        {@const light = k === 'light' && d.id !== null ? data.lights.find((l) => l.id === d.id) : undefined}
        {@const glow = lightGlow(light)}
        {@const fan = k === 'fan' && d.id !== null ? data.fans.find((f) => f.id === d.id) : undefined}
        {@const fglow = lightGlow(fan ? fanLight(data, fan, d.map.light, d.map.room) : undefined)}
        {@const fanOn = !!fan?.online && fan.on}
        {@const med = k === 'media' && d.id !== null ? data.media.find((m) => m.id === d.id) : undefined}
        {@const mi = mediaIndicator(med, data.players)}
        {@const th = k === 'thermostat' && d.id !== null ? data.thermostats.find((t) => t.id === d.id) : undefined}
        {@const scene = k === 'scene' && d.id !== null ? data.scenes.find((s) => s.id === d.id) : undefined}
        <!-- svelte-ignore a11y_no_noninteractive_tabindex (role="button" whenever it has a tabindex) -->
        <g class="dev" class:missing={d.id === null} class:picked={editing && selectedDevice === d.index} data-dev={d.index}
          tabindex={interactive ? 0 : undefined} role={interactive ? 'button' : undefined} aria-label={interactive ? planDeviceLabel(d, data) : undefined}
          transform="translate({pos.x} {pos.y}) scale({counter})">
          {#if interactive}<circle class="hit" r={hitR} />{/if}
          {#if k === 'scene'}
            {@const w = chipWidth(d.map.name)}
            <rect class="chip" class:active={scene?.active} x={-w / 2} y="-18" width={w} height="36" rx="18" />
            <text class="chip-t" y="6" text-anchor="middle">{d.map.name}</text>
          {:else}
            {#if k === 'light'}<circle class="glow" r="44" style="opacity: {glow}" />{/if}
            {#if fglow > 0}<circle class="glow" r="44" style="opacity: {fglow}" />{/if}
            <circle class="bg" class:lit={glow > 0 || fglow > 0} class:on={(mi !== 'off' && k === 'media') || fanOn} r="22" />
            {#if k === 'light'}
              <g class="ic" class:lit={glow > 0} transform="translate(-12 -12)"><path d="M9 18h6M10 21h4M12 3a6 6 0 00-4 10.5c.7.7 1 1.5 1 2.5h6c0-1 .3-1.8 1-2.5A6 6 0 0012 3z" /></g>
            {:else if k === 'fan'}
              <g class="ic fan-ic" class:lit={fglow > 0 && !fanOn} class:on={fanOn} transform="translate(-12 -12)">
                <g class="blades" class:spin={fanOn}>
                  <circle class="pivot" cx="12" cy="12" r="10" />
                  <path d="M11 10.2C9 8 9 3 12 3s3 5 1 7.2M14.06 12.03C16.96 11.4 21.29 13.9 19.79 16.5S13.96 16.6 13.06 13.77M9.94 12.03C7.04 11.4 2.71 13.9 4.21 16.5S10.04 16.6 10.94 13.77" />
                </g>
                <circle cx="12" cy="12" r="2" />
              </g>
            {:else if k === 'media'}
              <g class="ic" class:on={mi !== 'off'} transform="translate(-12 -12)"><path d="M4 9v6h4l5 4V5L8 9H4zM17 9a4 4 0 010 6M19.5 6.5a8 8 0 010 11" /></g>
              {#if mi === 'playing'}<circle class="playing" cx="15" cy="-15" r="6" />{/if}
            {:else if k === 'lock'}
              <g class="ic" transform="translate(-12 -12)"><path d="M6 11h12v9H6zM8 11V8a4 4 0 018 0v3" /></g>
            {:else if k === 'thermostat'}
              <g class="ic" transform="translate(-12 -12)"><path d="M10 14V5a2 2 0 014 0v9a4 4 0 11-4 0z" /></g>
              {#if th}
                {@const tw = Math.max(44, fmtTemp(th.currentTemp, th.units).length * 9 + 14)}
                <rect class="tbadge" class:offline={!th.online} x={-tw / 2} y="18" width={tw} height="24" rx="12" />
                <text class="tbadge-t" y="35" text-anchor="middle">{fmtTemp(th.currentTemp, th.units)}</text>
              {/if}
            {:else}
              <g class="ic" transform="translate(-12 -12)"><path d="M4 4h16M6 4v10h12V4M12 14v6M10 20h4" /></g>
            {/if}
          {/if}
        </g>
      {/each}
    </svg>
  </div>
  </div>
</div>

<style>
  .viewport { position: relative; flex: 1; min-height: 0; overflow: hidden; touch-action: none;
    --fp-wall: #dcd9d0; --fp-room: rgba(255,255,255,.035); --fp-line: rgba(255,255,255,.12); --fp-yard: rgba(0,0,0,.16); --fp-foot: rgba(8,10,12,.42);
    --fp-fixture: rgba(255,255,255,.05); --fp-fixture-line: rgba(255,255,255,.14); --fp-swing: rgba(255,255,255,.22); --fp-door: #20262a; --fp-label: rgba(255,255,255,.45);
    --fp-poly: rgba(255,255,255,.055); --fp-poly-line: rgba(255,255,255,.16); --fp-mark: rgba(14,17,19,.9); --fp-mark-line: rgba(255,255,255,.14); --fp-chip-line: rgba(255,255,255,.16);
    --fp-ic: rgba(255,255,255,.6); --fp-mark-ink: #fff; --fp-halo: #0e1113; --fp-off-line: rgba(255,255,255,.2); --fp-glow: var(--lightglow); }
  :global(html[data-theme="light"]) .viewport {
    --fp-wall: #3a4046; --fp-room: rgba(255,255,255,.6); --fp-line: rgba(0,0,0,.18); --fp-yard: rgba(0,0,0,.05); --fp-foot: rgba(255,255,255,.4);
    --fp-fixture: rgba(0,0,0,.05); --fp-fixture-line: rgba(0,0,0,.18); --fp-swing: rgba(0,0,0,.24); --fp-door: #e6eaee; --fp-label: #49525a;
    --fp-poly: rgba(255,255,255,.5); --fp-poly-line: rgba(0,0,0,.2); --fp-mark: #fff; --fp-mark-line: rgba(0,0,0,.24); --fp-chip-line: rgba(0,0,0,.24);
    --fp-ic: #49525a; --fp-mark-ink: #1b2024; --fp-halo: #fff; --fp-off-line: rgba(0,0,0,.2); --fp-glow: #b97d0a; }
  .viewport.inert { pointer-events: none; }
  .drift { position: absolute; inset: 0; will-change: transform; }
  .drift.settle { transition: transform .18s ease-out, opacity .18s ease-out; }
  :global(html.lowpower) .drift.settle { transition: none; }
  .wrap { position: absolute; inset: 0; transform-origin: 0 0; will-change: transform; }
  .plan, .overlay, .bgimg { position: absolute; inset: 0; width: 100%; height: 100%; }
  .overlay, .bgimg { pointer-events: none; }
  .plan :global(svg) { display: block; width: 100%; height: 100%; }
  .plan :global(.room), .plan :global(rect), .plan :global(polygon), .plan :global(path) { pointer-events: all; }
  /* the shipped line plan, restyled: dim floors, light walls (reference 01) */
  .plan :global(.room) { fill: var(--fp-room); stroke: var(--fp-line); stroke-width: 3; }
  .plan :global(:where(svg:has(#walls)) .room) { stroke: none; }
  .plan :global(.room.yard) { fill: var(--fp-yard); stroke: var(--fp-line); }
  .plan :global(.foot) { fill: var(--fp-foot); }
  .plan :global(#walls) { stroke: var(--fp-wall); stroke-width: 10; }
  .plan :global(.doors), .plan :global(.labels), .plan :global(text), .plan :global(line) { pointer-events: none; }
  /* drawn layers (fixtures, door swings, icons, light markers) never take taps; the rooms under them do */
  .plan :global(#fixtures *), .plan :global(#doors *), .plan :global(#icons *), .plan :global(#light-spots *), .plan :global(#walls *) { pointer-events: none; }
  .plan :global(.fixture) { fill: var(--fp-fixture); stroke: var(--fp-fixture-line); }
  .plan :global(.swings) { stroke: var(--fp-swing); }
  .plan :global(.doors) { stroke: var(--fp-door); stroke-width: 14; }
  .plan :global(.labels) { fill: var(--fp-label); font-family: var(--font); font-size: 22px; }
  .plan :global(.sel) { stroke: var(--accent); stroke-width: 8; }
  /* with a background picture the drawing only carries the hit areas */
  .hasbg .plan :global(.room), .hasbg .plan :global(.foot) { fill: transparent; stroke: transparent; }
  .hasbg .plan :global(#walls), .hasbg .plan :global(#doors), .hasbg .plan :global(.labels), .hasbg .plan :global(#outside) { display: none; }
  .poly { pointer-events: all; fill: var(--fp-poly); stroke: var(--fp-poly-line); stroke-width: 3; }
  .hasbg .poly { fill: transparent; stroke: transparent; }
  .poly.lit { fill: rgba(255,231,163,.10); stroke: var(--fp-glow); stroke-opacity: .55; stroke-width: 3; }
  .poly.sel { stroke: var(--accent); }
  /* room glow: filled outline + a wide soft stroke + a crisp edge; no filters */
  .glow-soft, .glow-edge { pointer-events: none; stroke-linejoin: round; }
  .glow-soft { fill: var(--fp-glow); fill-opacity: calc(.06 + .08 * var(--lv)); stroke: var(--fp-glow); stroke-width: 22; stroke-opacity: calc(.04 + .06 * var(--lv)); }
  .room-sel { pointer-events: none; fill: var(--accent-soft); stroke: var(--accent); stroke-width: 6; stroke-linejoin: round; }
  .glow-motion { pointer-events: none; fill: var(--glow); fill-opacity: .14; stroke: var(--glow); stroke-width: 3; stroke-opacity: .6; stroke-linejoin: round; }
  .glow-edge { fill: none; stroke: var(--fp-glow); stroke-width: 3; stroke-opacity: .55; }
  .dev { pointer-events: all; cursor: pointer; }
  .dev.missing { opacity: .4; }
  .dev .hit { fill: transparent; }
  .glow { fill: url(#hpglow); }
  .bg { fill: var(--fp-mark); stroke: var(--fp-mark-line); stroke-width: 2; }
  .bg.lit { stroke: var(--fp-glow); stroke-opacity: .7; stroke-width: 2.5; }
  .bg.on { stroke: var(--accent); }
  .picked .bg, .picked .chip { stroke: var(--accent); stroke-width: 4; }
  .ic { fill: none; stroke: var(--fp-ic); stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; pointer-events: none; }
  .ic.lit { stroke: var(--fp-glow); }
  .ic.on { stroke: var(--glow); }
  .fan-ic .pivot { stroke: none; }
  .blades.spin { transform-box: fill-box; transform-origin: center; animation: fan-spin 2.4s linear infinite; }
  @keyframes fan-spin { to { transform: rotate(360deg); } }
  :global(html.lowpower) .blades.spin { animation: none; }
  @media (prefers-reduced-motion: reduce) { .blades.spin { animation: none; } }
  .playing { fill: var(--ok); stroke: var(--fp-halo); stroke-width: 2; }
  .chip { fill: var(--fp-mark); stroke: var(--fp-chip-line); stroke-width: 2; }
  .chip.active { stroke: var(--glow); }
  .chip-t { fill: var(--fp-mark-ink); font-size: 16px; font-family: var(--font); pointer-events: none; }
  .tbadge { fill: var(--fp-mark); stroke: var(--glow); stroke-width: 1.5; pointer-events: none; }
  .tbadge.offline { stroke: var(--fp-off-line); opacity: .6; }
  .tbadge-t { fill: var(--fp-mark-ink); font-size: 14px; font-family: var(--font); font-variant-numeric: tabular-nums; pointer-events: none; }
  .badge { pointer-events: none; }
  .badge-bg { fill: var(--fp-mark); stroke: var(--glow); stroke-width: 1.5; }
  .badge .ic { stroke: var(--glow); }
  /* keyboard focus on the plan: a thick accent ring on the shape itself */
  .plan :global([data-kb]:focus-visible), .poly:focus-visible { outline: none; stroke: var(--accent) !important; stroke-width: 9 !important; }
  .dev:focus-visible { outline: 3px solid var(--accent); outline-offset: 2px; }
  .dev:focus-visible .bg, .dev:focus-visible .chip { stroke: var(--accent); stroke-width: 5; stroke-opacity: 1; }
</style>
