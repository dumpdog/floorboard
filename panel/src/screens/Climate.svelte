<script lang="ts">
  import Dial from '../components/Dial.svelte';
  import ClimateMore from '../components/ClimateMore.svelte';
  import Icon from '../components/Icon.svelte';
  import { climateExtras } from '../lib/model';
  import { store } from '../lib/store.svelte';
  import { native, foldBox } from '../lib/native.svelte';
  import { ui } from '../lib/ui.svelte';
  const d = $derived(store.data);
  /** Small cards (ring beside its buttons) everywhere except on a wall tablet. */
  const small = $derived(native.nav || ui.form !== 'tablet');
  /** The thermostat whose fan, preset and swing modes are shown; one at a time, so only its card grows. */
  let open = $state<number | null>(null);
  /** With a fold the cards are split over its two pages: side by side in turns, or the first half above and the rest below. */
  const pages = $derived.by(() => {
    const all = d.thermostats, half = Math.ceil(all.length / 2);
    if (native.axis === 'vertical') return [all.filter((_, i) => i % 2 === 0), all.filter((_, i) => i % 2 === 1)];
    return native.axis ? [all.slice(0, half), all.slice(half)] : [all];
  });
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
</script>
<div class="page-head"><h1>Climate</h1></div>
{#if d.thermostats.length === 0}
  <div class="card empty">No thermostats reported by the host.</div>
{:else}
  <div class="fold2" use:foldBox={{ fold: native.fold }}>
  {#each pages as list, i (i)}
  <div class="fpane">
  <div class="cards" class:small class:expanded={list.some((t) => t.id === open && climateExtras(t).length > 0)}>
    {#each list as t (t.id)}
      {@const extras = climateExtras(t).length > 0}
      <section class="card" class:extras aria-label={t.name}>
        {#if extras}<button class="mbtn" aria-label="{t.name} more controls" title="More" aria-expanded={open === t.id} aria-controls="more-{t.id}" onclick={() => (open = open === t.id ? null : t.id)}><Icon name="sliders" /></button>{/if}
        <div class="cw">
          <div class="hint small room">{roomName(t.roomId) || (small ? t.name : '')}</div>
          <div class="dw"><Dial {t} uniform={!small} {small} /></div>
          {#if extras && open === t.id}<ClimateMore {t} id="more-{t.id}" />{/if}
        </div>
      </section>
    {/each}
  </div>
  </div>
  {/each}
  </div>
{/if}
<style>
  /* Every thermostat card is the same size: fixed-width columns (never stretched to fill a row), equal row heights, and a dial sized from the card width. */
  .cards { --cw: clamp(240px, 28vw, 360px); display: grid; grid-template-columns: repeat(auto-fill, minmax(min(var(--cw), 100%), var(--cw))); grid-auto-rows: 1fr; justify-content: start; gap: var(--s4); }
  :global(html[data-fold="vertical"]) .cards { grid-template-columns: minmax(0, 1fr); justify-content: stretch; }
  @media (max-width: 700px) { .cards { --cw: min(100%, 360px); justify-content: center; } }
  .cards.small { --cw: 320px; grid-template-columns: repeat(auto-fill, minmax(min(var(--cw), 100%), 1fr)); grid-auto-rows: auto; justify-content: stretch; gap: var(--s3); }
  .cards.small .card { padding: 12px var(--s4) 14px; }
  .cards.small .cw { align-items: stretch; gap: 4px; }
  .cards.small .room { margin-top: 0; text-align: left; font-size: 16px; font-weight: 500; color: var(--ink); }
  .card { padding: var(--s4) var(--s4) 20px; align-items: stretch; background: rgba(255,255,255,.05); min-width: 0; }
  /* The More button sits in the corner, outside the flow: a card with extra modes is as tall as one without until it is opened. */
  .card { position: relative; }
  .extras .room { padding: 0 40px; }
  .cards.small .extras .room { padding: 0 40px 0 0; min-height: 36px; }   /* clears the button: the raise button is right below it */
  .cards.expanded { grid-auto-rows: auto; align-items: start; }
  .mbtn { position: absolute; top: 4px; right: 4px; z-index: 2; width: 44px; height: 44px; display: grid; place-items: center; padding: 0; border: 0; border-radius: 50%; background: none; color: var(--muted); cursor: pointer; }
  .mbtn:active { background: var(--btn-press); }
  .mbtn[aria-expanded="true"] { color: var(--accent); background: var(--accent-soft); }
  .mbtn:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; }
  .cw { container-type: inline-size; width: 100%; height: 100%; display: flex; flex-direction: column; align-items: center; }
  .room { min-height: 1.3em; text-align: center; margin-top: var(--s3); font-size: 14px; }
  .dw { --dial-w: min(300px, 100cqi); flex: 1; width: 100%; min-height: 0; }
</style>
