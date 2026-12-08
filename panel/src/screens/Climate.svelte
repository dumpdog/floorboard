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
        <div class="hint small">{roomName(t.roomId)}</div>
        <Dial {t} />
      </section>
    {/each}
  </div>
{/if}
<style>
  .cards { display: flex; gap: var(--s4); flex-wrap: wrap; align-items: flex-start; }
  .card { padding: var(--s4) var(--s6) var(--s6); align-items: center; background: rgba(255,255,255,.05); }
</style>
