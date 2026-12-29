<script lang="ts">
  import { fractionHorizontal } from '../lib/slider-math';
  // Touch slider: pointer events, fill uses a transform; the thumb sits on a zero width wrapper at left: X% so it never widens the page. Shows the local value while dragging and for a moment after release,
  // so deltas that arrive late do not make the thumb jump back.
  let { value, onchange, label, disabled = false, thick = false, step = 0.05, valueText }: { value: number; onchange: (v: number, final: boolean) => void; label: string; disabled?: boolean; thick?: boolean; /** Arrow key step, as a fraction. */ step?: number; /** What a screen reader says instead of the percentage. */ valueText?: string } = $props();

  let local = $state<number | null>(null);
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);
  /** A touch that has not shown its direction yet: sideways moves the slider, a tap sets it, up or down belongs to the page (touch-action: pan-y). */
  let pending: { x: number; y: number } | null = null;

  function fromEvent(e: PointerEvent): number {
    const r = el.getBoundingClientRect();
    const inset = thick ? r.height / 2 : 0;   // the thick pill keeps its thumb inside the track
    return fractionHorizontal(e.clientX, r.left + inset, r.width - 2 * inset);
  }
  function down(e: PointerEvent) {
    if (disabled) return;
    if (hold) { clearTimeout(hold); hold = null; }
    if (e.pointerType === 'touch') { pending = { x: e.clientX, y: e.clientY }; return; }
    el.setPointerCapture(e.pointerId);
    local = fromEvent(e); onchange(local, false);
  }
  function move(e: PointerEvent) {
    if (pending) {
      const dx = Math.abs(e.clientX - pending.x), dy = Math.abs(e.clientY - pending.y);
      if (dy > 8 && dy > dx) { pending = null; return; }
      if (dx < 6) return;
      pending = null; el.setPointerCapture(e.pointerId); local = fromEvent(e);
    }
    if (local === null || !el.hasPointerCapture(e.pointerId)) return;
    local = fromEvent(e); onchange(local, false);
  }
  function up(e: PointerEvent) {
    if (pending) { pending = null; local = fromEvent(e); }
    else if (local === null || !el.hasPointerCapture(e.pointerId)) return;
    else local = fromEvent(e);
    commit();
  }
  /** The system took the touch (a scroll, a call): nothing changes if the slider had not moved, else the last value counts. */
  function cancel() { if (pending) { pending = null; return; } if (local !== null && !hold) commit(); }
  function commit() {
    onchange(local!, true);
    hold = setTimeout(() => { local = null; hold = null; }, 1200);
  }
  function key(e: KeyboardEvent) {
    const by = e.key === 'ArrowRight' || e.key === 'ArrowUp' ? step : e.key === 'ArrowLeft' || e.key === 'ArrowDown' ? -step : 0;
    if (!by || disabled) return;
    e.preventDefault();
    const v = Math.min(1, Math.max(0, Math.round((shown + by) * 100) / 100));
    local = v; onchange(v, true);
    if (hold) clearTimeout(hold);
    hold = setTimeout(() => { local = null; hold = null; }, 1200);
  }
</script>

<div class="slider" class:thick class:zero={thick && shown <= 0} class:disabled bind:this={el} style={thick ? '--v: ' + shown : undefined} role="slider" tabindex={disabled ? -1 : 0} aria-label={label}
  aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.round(shown * 100)} aria-valuetext={valueText}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={cancel} onkeydown={key}>
  <div class="rail-bar"><div class="fill" style={thick ? undefined : 'transform: scaleX(' + shown + ')'}></div></div>
  <div class="thumb-wrap" style={thick ? undefined : 'left: ' + shown * 100 + '%'}><div class="thumb"></div></div>
</div>

<style>
  /* the thick warm pill of the light cards; the selectors outrank the Studio slider rules */
  .slider.thick { --h: 36px; flex: none; width: 100%; min-width: 0; margin: 0; height: var(--h); border-radius: var(--h); }
  .slider.thick .rail-bar { top: 0; height: 100%; margin: 0; border-radius: var(--h); background: var(--input); box-shadow: inset 0 0 0 1px var(--hairline); }
  .slider.thick .fill { right: auto; width: calc(var(--h) + (100% - var(--h)) * var(--v)); border-radius: var(--h); background: linear-gradient(90deg, #f0c07a, #e8a855); }
  .slider.thick.zero .fill { display: none; }
  .slider.thick .thumb-wrap { left: calc(var(--h) / 2 + (100% - var(--h)) * var(--v)); }
  .slider.thick .thumb { width: 30px; height: 30px; margin: -15px 0 0 -15px; background: radial-gradient(circle, #e8a855 0 3px, #fff 3.5px); box-shadow: 0 1px 4px rgba(0,0,0,.35); }
</style>
