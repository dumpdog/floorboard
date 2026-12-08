<script lang="ts">
  // Touch slider: pointer events, fill uses a transform; the thumb sits on a zero width wrapper at left: X% so it never widens the page. Shows the local value while dragging and for a moment after release,
  // so deltas that arrive late do not make the thumb jump back.
  let { value, onchange, label, disabled = false }: { value: number; onchange: (v: number, final: boolean) => void; label: string; disabled?: boolean } = $props();

  let local = $state<number | null>(null);
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);

  function fromEvent(e: PointerEvent): number {
    const r = el.getBoundingClientRect();
    return Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
  }
  function down(e: PointerEvent) {
    if (disabled) return;
    if (hold) { clearTimeout(hold); hold = null; }
    el.setPointerCapture(e.pointerId);
    local = fromEvent(e); onchange(local, false);
  }
  function move(e: PointerEvent) {
    if (local === null || !el.hasPointerCapture(e.pointerId)) return;
    local = fromEvent(e); onchange(local, false);
  }
  function up(e: PointerEvent) {
    if (local === null) return;
    local = fromEvent(e); onchange(local, true);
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
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} onkeydown={key}>
  <div class="rail-bar"><div class="fill" style="transform: scaleX({shown})"></div></div>
  <div class="thumb-wrap" style="left: {shown * 100}%"><div class="thumb"></div></div>
</div>
