<script lang="ts">
  // Vertical level indicator: one round button per floor, highest level at the top, the current one highlighted. Tap jumps to a floor,
  // a long press (0.7 s) toggles edit mode (what long-pressing the old floor tabs did). A small dot marks a floor with a light on.
  import type { IndicatorItem } from './floors';

  interface Props { items: IndicatorItem[]; onpick: (id: string) => void; onlong?: () => void }
  let { items, onpick, onlong }: Props = $props();

  let timer: ReturnType<typeof setTimeout> | null = null;
  let long = false;
  function down() { long = false; timer = setTimeout(() => { long = true; onlong?.(); }, 700); }
  function up() { if (timer) clearTimeout(timer); timer = null; }
  function pick(id: string) { if (long) { long = false; return; } onpick(id); }
</script>

<div class="ind" role="group" aria-label="Floors" data-testid="floor-indicator"
  onpointerdown={down} onpointerup={up} onpointerleave={up} onpointercancel={up}>
  {#each items as it (it.id)}
    <button class="lv" class:cur={it.current} aria-current={it.current ? "true" : undefined} aria-label={it.name + (it.lit ? ', lights on' : '')}
      data-floor={it.id} onclick={() => pick(it.id)}>
      <span class="t">{it.short}</span>{#if it.lit}<span class="dot" aria-hidden="true"></span>{/if}
    </button>
  {/each}
</div>

<style>
  .ind { display: flex; flex-direction: column; gap: 4px; padding: 4px; border-radius: 28px; touch-action: none; user-select: none; -webkit-user-select: none;
    background: var(--glass-sheen), rgba(18,22,26,.72); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .lv { position: relative; width: 44px; height: 44px; padding: 0; border: 0; border-radius: 22px; display: grid; place-items: center; cursor: pointer;
    background: none; color: var(--muted); font: inherit; font-size: 16px; font-weight: 500; transition: background .2s, color .2s; }
  .lv.cur { color: var(--ink); font-weight: 700; background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .t { line-height: 1; letter-spacing: -.02em; }
  .dot { position: absolute; top: 7px; right: 7px; width: 7px; height: 7px; border-radius: 50%; background: var(--lightglow); box-shadow: 0 0 6px var(--lightglow); }
  :global(html.lowpower) .lv { transition: none; }
  :global(html[data-theme="light"]:not([data-style="studio"])) .ind { background: var(--glass-sheen), rgba(255,255,255,.9); }
  :global(html[data-theme="light"]:not([data-style="studio"])) .lv.cur { background: #dde3e8; box-shadow: inset 0 0 0 1px rgba(0,0,0,.16); }
</style>
