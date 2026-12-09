<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  const d = $derived(store.data);
  const groups = $derived(d.rooms.map((r) => ({ r, s: d.scenes.filter((x) => x.roomId === r.id) })).filter((g) => g.s.length > 0));
</script>
{#if groups.length === 0}<div class="empty">No scenes yet. Create one in Home Assistant (Settings > Automations &amp; scenes > Scenes) and it shows up here.</div>{/if}
<div class="sc">
  {#each groups as g (g.r.id)}
    <div class="grp"><h3>{g.r.name}</h3>
      <div class="seg">{#each g.s as s (s.id)}<button class="chip" class:active={s.active} disabled={!store.online} onclick={() => { store.recallScene(s.id); ui.close(); }}><Icon name="scene" size="sm" />{s.name}</button>{/each}</div>
    </div>
  {/each}
</div>
<style>
  .sc { display: flex; flex-direction: column; gap: var(--s4); min-width: 480px; }
  h3 { font-size: 14px; font-weight: 400; color: var(--muted); margin-bottom: var(--s2); }
</style>
