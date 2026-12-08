<script lang="ts">
  // Vertical pill slider (reference 02): the fill grows from the bottom. Same hold-the-local-value trick as Slider.svelte.
  import { fractionVertical } from '../lib/slider-math';
  let { value, onchange, label, disabled = false, warm = false, text = '' }: { value: number; onchange: (v: number, final: boolean) => void; label: string; disabled?: boolean; warm?: boolean; text?: string } = $props();
  let local = $state<number | null>(null);
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);
  const from = (e: PointerEvent) => { const r = el.getBoundingClientRect(); return fractionVertical(e.clientY, r.top, r.height); };
  function down(e: PointerEvent) { if (disabled) return; if (hold) { clearTimeout(hold); hold = null; } el.setPointerCapture(e.pointerId); local = from(e); onchange(local, false); }
  function move(e: PointerEvent) { if (local === null || !el.hasPointerCapture(e.pointerId)) return; local = from(e); onchange(local, false); }
  function up(e: PointerEvent) { if (local === null) return; local = from(e); onchange(local, true); hold = setTimeout(() => { local = null; hold = null; }, 1200); }
  function key(e: KeyboardEvent) {
    const step = e.key === 'ArrowUp' || e.key === 'ArrowRight' ? 0.05 : e.key === 'ArrowDown' || e.key === 'ArrowLeft' ? -0.05 : 0;
    if (!step || disabled) return; e.preventDefault();
    const v = Math.min(1, Math.max(0, Math.round((shown + step) * 100) / 100)); local = v; onchange(v, true);
    if (hold) clearTimeout(hold); hold = setTimeout(() => { local = null; hold = null; }, 1200);
  }
</script>
<div class="vslider" class:disabled class:warm bind:this={el} role="slider" tabindex={disabled ? -1 : 0} aria-label={label} aria-orientation="vertical"
  aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.round(shown * 100)}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} onkeydown={key}>
  <div class="vfill" style="transform: scaleY({shown})"></div>
  {#if text}<span class="vlabel">{text}</span>{/if}
</div>
