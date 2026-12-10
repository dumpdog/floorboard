<script lang="ts">
  // Touch slider: pointer events, fill uses a transform; the thumb sits on a zero width wrapper at left: X% so it never widens the page. Shows the local value while dragging and for a moment after release,
  // so deltas that arrive late do not make the thumb jump back.
  let { value, onchange, label, disabled = false }: { value: number; onchange: (v: number, final: boolean) => void; label: string; disabled?: boolean } = $props();

  let local = $state<number | null>(null);
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);
  /** A touch that has not shown its direction yet: sideways moves the slider, a tap sets it, up or down belongs to the page (touch-action: pan-y). */
  let pending: { x: number; y: number } | null = null;

  function fromEvent(e: PointerEvent): number {
    const r = el.getBoundingClientRect();
    return Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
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
    const step = e.key === 'ArrowRight' || e.key === 'ArrowUp' ? 0.05 : e.key === 'ArrowLeft' || e.key === 'ArrowDown' ? -0.05 : 0;
    if (!step || disabled) return;
    e.preventDefault();
    const v = Math.min(1, Math.max(0, Math.round((shown + step) * 100) / 100));
    local = v; onchange(v, true);
    if (hold) clearTimeout(hold);
    hold = setTimeout(() => { local = null; hold = null; }, 1200);
  }
</script>

<div class="slider" class:disabled bind:this={el} role="slider" tabindex={disabled ? -1 : 0} aria-label={label}
  aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.round(shown * 100)}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={cancel} onkeydown={key}>
  <div class="rail-bar"><div class="fill" style="transform: scaleX({shown})"></div></div>
  <div class="thumb-wrap" style="left: {shown * 100}%"><div class="thumb"></div></div>
</div>
