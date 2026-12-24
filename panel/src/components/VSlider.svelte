<script lang="ts">
  // Vertical pill slider (reference 02): the fill grows from the bottom. Same hold-the-local-value trick as Slider.svelte.
  // `steps` > 0 makes it a stepped slider with a notch between the steps; `valueText` is then what a screen reader says instead of the percentage.
  import { fractionVertical, snapFraction } from '../lib/slider-math';
  let { value, onchange, label, disabled = false, warm = false, accent = false, steps = 0, valueText, text = '' }: { value: number; onchange: (v: number, final: boolean) => void; label: string; disabled?: boolean; warm?: boolean; accent?: boolean; steps?: number; valueText?: string; text?: string } = $props();
  let local = $state<number | null>(null);
  let el: HTMLDivElement;
  let hold: ReturnType<typeof setTimeout> | null = null;
  const shown = $derived(local ?? value);
  const from = (e: PointerEvent) => { const r = el.getBoundingClientRect(); return snapFraction(fractionVertical(e.clientY, r.top, r.height), steps); };
  function down(e: PointerEvent) { if (disabled) return; if (hold) { clearTimeout(hold); hold = null; } el.setPointerCapture(e.pointerId); local = from(e); onchange(local, false); }
  function move(e: PointerEvent) { if (local === null || !el.hasPointerCapture(e.pointerId)) return; const v = from(e); if (steps > 0 && v === local) return; local = v; onchange(v, false); }
  function up(e: PointerEvent) { if (local === null) return; local = from(e); onchange(local, true); hold = setTimeout(() => { local = null; hold = null; }, 1200); }
  function key(e: KeyboardEvent) {
    const by = steps > 0 ? 1 / steps : 0.05;
    const step = e.key === 'ArrowUp' || e.key === 'ArrowRight' ? by : e.key === 'ArrowDown' || e.key === 'ArrowLeft' ? -by : 0;
    if (!step || disabled) return; e.preventDefault();
    const v = Math.min(1, Math.max(0, steps > 0 ? Math.round((shown + step) * steps) / steps : Math.round((shown + step) * 100) / 100)); local = v; onchange(v, true);
    if (hold) clearTimeout(hold); hold = setTimeout(() => { local = null; hold = null; }, 1200);
  }
</script>
<div class="vslider" class:disabled class:warm class:accent bind:this={el} role="slider" tabindex={disabled ? -1 : 0} aria-label={label} aria-orientation="vertical"
  aria-valuemin="0" aria-valuemax="100" aria-valuenow={Math.round(shown * 100)} aria-valuetext={valueText}
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} onkeydown={key}>
  <div class="vfill" style="transform: scaleY({shown})"></div>
  {#each { length: Math.max(0, steps - 1) } as _, i (i)}<span class="vnotch" style="bottom: {((i + 1) * 100) / steps}%"></span>{/each}
  {#if text}<span class="vlabel">{text}</span>{/if}
</div>
