<script lang="ts">
  import Dial from '../components/Dial.svelte';
  import { store } from '../lib/store.svelte';
  import { native, foldBox } from '../lib/native.svelte';
  import { ui } from '../lib/ui.svelte';
  const d = $derived(store.data);
  /** Small cards (ring beside its buttons) everywhere except on a wall tablet. */
  const small = $derived(native.nav || ui.form !== 'tablet');
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
</script>
<div class="page-head"><h1>Climate</h1></div>
<!-- a vertical fold: one card per page with the fold as the gap between them, so no card has its controls on the fold -->
{#if d.thermostats.length === 0}
  <div class="card empty">No thermostats reported by the host.</div>
{:else}
  <div class="cards" class:small use:foldBox={{ fold: native.axis === 'vertical' ? native.fold : null }}>
    {#each d.thermostats as t (t.id)}
      <section class="card" aria-label={t.name}>
        <div class="cw">
          <div class="hint small room">{roomName(t.roomId) || (small ? t.name : '')}</div>
          <div class="dw"><Dial {t} uniform={!small} {small} /></div>
        </div>
      </section>
    {/each}
  </div>
{/if}
<style>
  /* Every thermostat card is the same size: fixed-width columns (never stretched to fill a row), equal row heights, and a dial sized from the card width. */
  .cards { --cw: clamp(240px, 28vw, 360px); display: grid; grid-template-columns: repeat(auto-fill, minmax(min(var(--cw), 100%), var(--cw))); grid-auto-rows: 1fr; justify-content: start; gap: var(--s4); }
  :global(html[data-fold="vertical"]) .cards { grid-template-columns: var(--f1) var(--fg) minmax(0, 1fr); justify-content: stretch; }
  :global(html[data-fold="vertical"]) .cards > .card:nth-child(odd) { grid-column: 1; }
  :global(html[data-fold="vertical"]) .cards > .card:nth-child(even) { grid-column: 3; }
  @media (max-width: 700px) { .cards { --cw: min(100%, 360px); justify-content: center; } }
  .cards.small { --cw: 320px; grid-template-columns: repeat(auto-fill, minmax(min(var(--cw), 100%), 1fr)); grid-auto-rows: auto; justify-content: stretch; gap: var(--s3); }
  .cards.small .card { padding: 12px var(--s4) 14px; }
  .cards.small .cw { align-items: stretch; gap: 4px; }
  .cards.small .room { margin-top: 0; text-align: left; font-size: 16px; font-weight: 500; color: var(--ink); }
  .card { padding: var(--s4) var(--s4) 20px; align-items: stretch; background: rgba(255,255,255,.05); min-width: 0; }
  .cw { container-type: inline-size; width: 100%; height: 100%; display: flex; flex-direction: column; align-items: center; }
  .room { min-height: 1.3em; text-align: center; margin-top: var(--s3); font-size: 14px; }
  .dw { --dial-w: min(300px, 100cqi); flex: 1; width: 100%; min-height: 0; }
</style>
