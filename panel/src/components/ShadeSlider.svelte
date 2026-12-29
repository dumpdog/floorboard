<script lang="ts">
  // Vertical shade: the fabric hangs from the top and its lower edge follows the finger. 100 = open (nothing covered), 0 = closed.
  // onchange fires once, on release (or when an arrow key is let go), never during a drag; a cancelled touch changes nothing.
  import { fractionVertical } from '../lib/slider-math';
  let { value, label, disabled = false, onchange }: { value: number; label: string; disabled?: boolean; onchange: (position: number) => void } = $props();
  let local = $state<number | null>(null);
  let dragging = false, keying = false;
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);
  const from = (e: PointerEvent) => { const r = el.getBoundingClientRect(); return Math.round(fractionVertical(e.clientY, r.top, r.height) * 100); };
  function unhold() { if (hold) { clearTimeout(hold); hold = null; } }
  function commit() { const v = local; if (v === null) return; onchange(v); unhold(); hold = setTimeout(() => { local = null; hold = null; }, 1200); }
  function down(e: PointerEvent) { if (disabled || dragging) return; unhold(); el.setPointerCapture(e.pointerId); dragging = true; local = from(e); }
  function move(e: PointerEvent) { if (dragging && el.hasPointerCapture(e.pointerId)) local = from(e); }
  function up(e: PointerEvent) { if (!dragging || !el.hasPointerCapture(e.pointerId)) return; dragging = false; if (disabled) { local = null; return; } local = from(e); commit(); }
  function cancel() { if (dragging) { dragging = false; local = null; } }
  function key(e: KeyboardEvent) {
    const next = { ArrowUp: shown + 5, ArrowRight: shown + 5, ArrowDown: shown - 5, ArrowLeft: shown - 5, Home: 0, End: 100 }[e.key];
    if (next === undefined || disabled || dragging) return;
    e.preventDefault(); unhold(); keying = true; local = Math.min(100, Math.max(0, next));
  }
  function keyDone() { if (keying) { keying = false; commit(); } }
  $effect(() => unhold);
</script>
<div class="shade" class:disabled bind:this={el} data-testid="shade-slider" role="slider" tabindex={disabled ? -1 : 0} aria-label={label} aria-orientation="vertical" aria-disabled={disabled}
  aria-valuemin="0" aria-valuemax="100" aria-valuenow={shown} aria-valuetext={shown <= 0 ? 'Closed' : shown >= 100 ? 'Open' : shown + '% open'}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={cancel} onkeydown={key} onkeyup={keyDone} onblur={keyDone}>
  <div class="fabric" style="transform: scaleY({1 - shown / 100})"></div>
  <div class="edge" style="top: calc({100 - shown}% - {(100 - shown) * 0.1}px)"></div>
  <span class="pos">{shown}%</span>
</div>
<style>
  .shade { position: relative; width: 150px; height: 220px; border-radius: 14px; overflow: hidden; background: var(--input); box-shadow: inset 0 0 0 1px var(--glass-edge); touch-action: none; cursor: pointer; }
  .shade.disabled { opacity: .45; pointer-events: none; }
  .fabric { position: absolute; inset: 0; transform-origin: top center; background: repeating-linear-gradient(180deg, #e6e2d8 0 18px, #d3cec1 18px 20px); }
  .edge { position: absolute; left: 0; right: 0; height: 10px; background: var(--accent); }
  .pos { position: absolute; left: 50%; bottom: 10px; transform: translateX(-50%); padding: 3px 10px; border-radius: 12px; background: rgba(14,17,19,.78); color: #fff; font-size: 14px; font-variant-numeric: tabular-nums; pointer-events: none; }
</style>
