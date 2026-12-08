<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import Dial from '../components/Dial.svelte';
  import MediaRoomCard from '../components/MediaRoomCard.svelte';
  import LightPill from './LightPill.svelte';
  import { store } from '../lib/store.svelte';
  import { roomLights, roomMedia, roomScenes, roomThermostats } from '../lib/model';
  let { roomId }: { roomId: number } = $props();
  const d = $derived(store.data);
  const lights = $derived(roomLights(d, roomId));
  const scenes = $derived(roomScenes(d, roomId));
  const media = $derived(roomMedia(d, roomId));
  const thermos = $derived(roomThermostats(d, roomId));
  let tsel = $state(0);
  const thermo = $derived(thermos[Math.min(tsel, thermos.length - 1)]);
  const left = $derived(thermos.length > 0 || media.length > 0);
  const empty = $derived(lights.length === 0 && scenes.length === 0 && !left);
</script>
<div class="rp" class:two={left && (lights.length > 0 || scenes.length > 0)}>
  {#if left}
    <div class="left">
      {#if thermos.length > 1}
        <div class="seg tsel" role="tablist" aria-label="Thermostat">{#each thermos as t, i (t.id)}<button class="chip" role="tab" aria-selected={thermo?.id === t.id} class:active={thermo?.id === t.id} onclick={() => (tsel = i)}>{t.name}</button>{/each}</div>
      {/if}
      {#if thermo}{#key thermo.id}<Dial t={thermo} compact />{/key}{/if}
      {#each media as m (m.id)}<MediaRoomCard {m} />{/each}
    </div>
  {/if}
  {#if lights.length > 0 || scenes.length > 0}
    <div class="right">
      {#if lights.length > 0}<div class="lights">{#each lights as l (l.id)}<LightPill {l} />{/each}</div>{/if}
      {#if scenes.length > 0}
        <div class="seg scenes">{#each scenes as s (s.id)}<button class="chip" class:active={s.active} disabled={!store.online} onclick={() => store.recallScene(s.id)}><Icon name="scene" size="sm" />{s.name}</button>{/each}</div>
      {/if}
    </div>
  {/if}
  {#if empty}<div class="empty">Nothing to control in this room yet.</div>{/if}
</div>
<style>
  .rp { display: flex; flex-wrap: wrap; gap: var(--s6); align-items: flex-start; justify-content: center; }
  .left { flex: 1 1 0; min-width: 300px; display: flex; flex-direction: column; gap: var(--s3); align-items: center; }
  .left :global(.mcard) { align-self: stretch; }
  .tsel { justify-content: center; }
  .right { flex: none; display: flex; flex-direction: column; gap: var(--s4); max-width: 520px; }
  .rp:not(.two) .left { min-width: 440px; }
  .lights { display: flex; gap: var(--s3); flex-wrap: wrap; justify-content: center; }
  .scenes { justify-content: center; }
</style>
