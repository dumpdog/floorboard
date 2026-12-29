<script lang="ts">
  // Live view: the host's MJPEG stream in an <img>. The src is removed on close so the connection ends (the host allows a few streams).
  // Zoom (1x to 3x, drag to look around) and full screen: the Fullscreen API, or the whole viewport where a web view does not have or allow it.
  import { onMount } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { clampZoom, detectionViews, zoomTo, ZOOM_LEVELS, type Zoom } from '../lib/security';
  let { id }: { id: number } = $props();
  const cam = $derived(store.data.cameras.find((c) => c.id === id));
  const live = $derived(!!cam?.online);
  let el: HTMLImageElement | undefined = $state();
  let failed = $state(false);
  let started = $state(false);
  $effect(() => {
    const img = el; const url = live ? cam!.streamUrl : '';
    if (!img || !url) return;
    failed = false; started = false;
    img.src = url;
    return () => { img.removeAttribute('src'); img.src = ''; };
  });

  // ---- detections ----
  let now = $state(Date.now());
  onMount(() => { const t = setInterval(() => { now = Date.now(); }, 10000); return () => clearInterval(t); });
  const seen = $derived(detectionViews(cam?.detections, now));

  // ---- zoom ----
  let box: HTMLDivElement | undefined = $state();
  let bw = $state(0), bh = $state(0);
  let view = $state<Zoom>({ z: 1, x: 0, y: 0 });
  const shown = $derived(clampZoom(view, bw, bh));   // the box changes size with full screen
  $effect(() => { void id; view = { z: 1, x: 0, y: 0 }; });
  const setZoom = (z: number, at?: { x: number; y: number }) => { view = zoomTo(shown, z, bw, bh, at); };
  let drag: { id: number; x: number; y: number; moved: boolean } | null = null;
  let dragging = $state(false);
  let lastTap = { t: 0, x: 0, y: 0 };
  function down(e: PointerEvent) {
    if (!live || drag || e.button !== 0) return;
    drag = { id: e.pointerId, x: e.clientX, y: e.clientY, moved: false };
    box?.setPointerCapture(e.pointerId);
  }
  function move(e: PointerEvent) {
    if (drag?.id !== e.pointerId) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moved && Math.hypot(dx, dy) < 6) return;
    drag = { ...drag, x: e.clientX, y: e.clientY, moved: true };
    if (shown.z > 1) { dragging = true; view = clampZoom({ ...shown, x: shown.x + dx, y: shown.y + dy }, bw, bh); }
  }
  function up(e: PointerEvent) {
    if (drag?.id !== e.pointerId) return;
    const tap = !drag.moved && e.type === 'pointerup'; drag = null; dragging = false;
    if (!tap) return;
    if (e.timeStamp - lastTap.t < 350 && Math.hypot(e.clientX - lastTap.x, e.clientY - lastTap.y) < 30) {
      lastTap.t = 0;
      const r = box!.getBoundingClientRect();
      setZoom(shown.z > 1 ? 1 : 2, { x: e.clientX - r.left - r.width / 2, y: e.clientY - r.top - r.height / 2 });
    } else lastTap = { t: e.timeStamp, x: e.clientX, y: e.clientY };
  }

  // ---- full screen ----
  let root: HTMLDivElement | undefined = $state();
  let full = $state(false);
  async function toggleFull() {
    if (full) { leave(); return; }
    full = true;   // fills the viewport at once; the API then also hides the browser around it
    try { await root?.requestFullscreen?.(); } catch { /* not allowed here: the viewport it is */ }
    if (!full && root && document.fullscreenElement === root) void document.exitFullscreen().catch(() => {});   // left again before it was granted
  }
  function leave() {
    full = false;
    if (root && document.fullscreenElement === root) void document.exitFullscreen().catch(() => {});
  }
  onMount(() => {
    const node = root;
    const change = () => { if (!document.fullscreenElement) full = false; };
    document.addEventListener('fullscreenchange', change);
    return () => { document.removeEventListener('fullscreenchange', change); if (node && document.fullscreenElement === node) void document.exitFullscreen().catch(() => {}); };
  });
  const PAN: Record<string, [number, number]> = { ArrowLeft: [1, 0], ArrowRight: [-1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] };
  /** Runs before the popup's own keys: in full screen Escape only leaves full screen, and Tab stays on the buttons that can be seen. */
  function key(e: KeyboardEvent) {
    if (full && e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); leave(); return; }
    if (full && e.key === 'Tab' && root) {
      const f = [...root.querySelectorAll<HTMLElement>('button:not(:disabled)')], i = f.indexOf(document.activeElement as HTMLElement);
      e.preventDefault(); e.stopImmediatePropagation();
      f[(i + (e.shiftKey ? -1 : 1) + f.length) % f.length]?.focus();
      return;
    }
    const p = PAN[e.key];
    if (p && shown.z > 1) { e.preventDefault(); view = clampZoom({ ...shown, x: shown.x + p[0] * 60, y: shown.y + p[1] * 60 }, bw, bh); }
  }
</script>
<svelte:window onkeydowncapture={key} />
<div class="cam" class:full bind:this={root} data-testid="camera-view">
  <!-- svelte-ignore a11y_no_static_element_interactions (pointer shortcuts; the zoom buttons and arrow keys do the same) -->
  <div class="live" class:zoomed={shown.z > 1} class:dragging data-testid="camera-live" bind:this={box} bind:clientWidth={bw} bind:clientHeight={bh}
    onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up}>
    {#if !cam || !live}
      <div class="ph"><Icon name="camera" size="lg" /><span>Camera offline</span></div>
    {:else}
      <img bind:this={el} alt="Live view of {cam.name}" draggable="false" class:hidden={failed} style="transform: translate({shown.x}px, {shown.y}px) scale({shown.z})" onload={() => { started = true; }} onerror={() => { failed = true; }} />
      {#if failed}<div class="ph"><Icon name="camera" size="lg" /><span>Live view unavailable</span></div>
      {:else if !started}<div class="ph over"><span>Connecting...</span></div>{/if}
    {/if}
  </div>
  <div class="bar">
    <div class="zoom" role="group" aria-label="Zoom">
      {#each ZOOM_LEVELS as z (z)}<button class="cb" aria-pressed={shown.z === z} aria-label="Zoom {z}x" disabled={!live} onclick={() => setZoom(z)}>{z}x</button>{/each}
    </div>
    {#if seen.length > 0}
      <ul class="dets" aria-label="Detections" data-testid="camera-detections">
        {#each seen as v (v.type)}<li class="det" class:on={v.on}><Icon name={v.icon} size="sm" />{v.label}<span class="dw">{v.when}</span></li>{/each}
      </ul>
    {/if}
    <button class="cb fs" data-testid="camera-full" aria-label={full ? 'Exit full screen' : 'Full screen'} title={full ? 'Exit full screen' : 'Full screen'} onclick={toggleFull}><Icon name={full ? 'minimize' : 'maximize'} /></button>
  </div>
</div>
<style>
  .cam { width: min(960px, calc(100vw - 96px)); max-width: 100%; margin: 0 auto; display: flex; flex-direction: column; gap: 10px; color: var(--ink); }
  .live { position: relative; width: 100%; aspect-ratio: 16 / 9; max-height: calc(100dvh - 220px); background: #000; border-radius: 16px; overflow: hidden; display: grid; grid-template: minmax(0, 1fr) / minmax(0, 1fr); place-items: center; touch-action: manipulation; user-select: none; -webkit-user-select: none; }
  .live.zoomed { touch-action: none; cursor: grab; }
  .live.dragging { cursor: grabbing; }
  img { width: 100%; height: 100%; object-fit: contain; display: block; transition: transform .15s ease-out; -webkit-user-drag: none; }
  .dragging img { transition: none; }
  img.hidden { display: none; }
  .ph { display: flex; flex-direction: column; align-items: center; gap: 8px; color: #b9c0c7; }
  .ph.over { position: absolute; inset: 0; justify-content: center; }
  .bar { flex: none; display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
  .zoom { display: flex; gap: 4px; }
  .cb { min-width: 48px; height: 44px; padding: 0 10px; border: 0; border-radius: 14px; display: grid; place-items: center; background: var(--input); color: inherit; font: inherit; font-size: 15px; cursor: pointer; }
  .cb[aria-pressed="true"] { box-shadow: inset 0 0 0 2px var(--accent); font-weight: 600; }
  .cb:disabled { opacity: .45; cursor: default; }
  .fs { margin-left: auto; }
  .dets { flex: 0 1 auto; min-width: 0; display: flex; flex-wrap: wrap; gap: 6px; margin: 0; padding: 0; list-style: none; }
  .det { display: inline-flex; align-items: center; gap: 6px; min-height: 32px; padding: 0 12px; border-radius: 16px; background: var(--info-soft); font-size: 14px; }
  .det.on { background: #ffc44d; color: #1b1400; font-weight: 600; }
  .dw { font-weight: 400; opacity: .85; }
  /* on a phone the detections get their own line above the buttons */
  @media (max-width: 640px) { .cam { width: 100%; } .dets { order: -1; flex-basis: 100%; } }
  .cam.full { position: fixed; inset: 0; z-index: 60; width: auto; max-width: none; margin: 0; gap: 0; background: #000; color: #fff; }
  .full .live { flex: 1; min-height: 0; max-height: none; aspect-ratio: auto; border-radius: 0; }
  .full .bar { padding: 10px calc(var(--sa-r, 0px) + 16px) calc(var(--sa-b, 0px) + 10px) calc(var(--sa-l, 0px) + 16px); }
  .full .cb, .full .det:not(.on) { background: rgba(255,255,255,.16); }
  @media (prefers-reduced-motion: reduce) { img { transition: none; } }
  :global(html.lowpower) img { transition: none; }
</style>
