<script lang="ts">
  import Dial from '../components/Dial.svelte';
  import { store } from '../lib/store.svelte';
  const d = $derived(store.data);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
</script>
<div class="page-head"><h1>Climate</h1></div>
{#if d.thermostats.length === 0}
  <div class="card empty">No thermostats reported by the host.</div>
{:else}
  <div class="cards">
    {#each d.thermostats as t (t.id)}
      <section class="card" aria-label={t.name}>
        <div class="cw">
          <div class="hint small room">{roomName(t.roomId)}</div>
          <div class="dw"><Dial {t} uniform /></div>
        </div>
      </section>
    {/each}
  </div>
{/if}
<style>
  /* Every thermostat card is the same size: fixed-width columns (never stretched to fill a row), equal row heights, and a dial sized from the card width. */
  .cards { --cw: clamp(300px, 30vw, 360px); display: grid; grid-template-columns: repeat(auto-fill, minmax(min(var(--cw), 100%), var(--cw))); grid-auto-rows: 1fr; justify-content: start; gap: var(--s4); }
  @media (max-width: 700px) { .cards { --cw: min(100%, 360px); justify-content: center; } }
  .card { padding: var(--s4) var(--s4) var(--s5); align-items: stretch; background: rgba(255,255,255,.05); min-width: 0; }
  .cw { container-type: inline-size; width: 100%; height: 100%; display: flex; flex-direction: column; align-items: center; }
  .room { min-height: 1.3em; text-align: center; margin-top: var(--s3); font-size: 14px; }
  .dw { --dial-w: min(300px, 100cqi); flex: 1; width: 100%; min-height: 0; }
</style>
