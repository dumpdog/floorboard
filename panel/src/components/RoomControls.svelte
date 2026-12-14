<script lang="ts">
  import Icon from './Icon.svelte';
  import Dial from './Dial.svelte';
  import MediaRoomCard from './MediaRoomCard.svelte';
  import LightPill from '../popups/LightPill.svelte';
  import { store } from '../lib/store.svelte';
  import { untrack } from 'svelte';
  import { preferredMedia, roomLights, roomMedia, roomScenes, roomThermostats } from '../lib/model';
  // The controls of one room: thermostat dial and media on the left part, light sliders and scenes on the right part. The room popup shows both; the tablet side panels show one or both.
  let { roomId, part = 'all', stacked = false }: { roomId: number; part?: 'all' | 'left' | 'right'; stacked?: boolean } = $props();
  const d = $derived(store.data);
  const lights = $derived(roomLights(d, roomId));
  const scenes = $derived(roomScenes(d, roomId));
  const media = $derived(roomMedia(d, roomId));
  const thermos = $derived(roomThermostats(d, roomId));
  // Several media devices: one card at a time. The choice is made on entering the room (and when its devices change), not on every playback change; a tap overrides it.
  const mediaIds = $derived(media.map((m) => m.id).join());
  let msel = $derived.by(() => { const r = roomId; void mediaIds; return untrack(() => preferredMedia(d, r)); });
  const selectedMedia = $derived(media.find((m) => m.id === msel) ?? media[0]);
  let tsel = $state(0);
  const thermo = $derived(thermos[Math.min(tsel, thermos.length - 1)]);
  const left = $derived(thermos.length > 0 || media.length > 0);
  const right = $derived(lights.length > 0 || scenes.length > 0);
  const empty = $derived(!right && !left);
</script>
<div class="rp" class:two={left && right} class:stacked>
  {#if left && part !== 'right'}
    <div class="left">
      {#if thermos.length > 1}
        <div class="seg tsel" role="tablist" aria-label="Thermostat">{#each thermos as t, i (t.id)}<button class="chip" role="tab" aria-selected={thermo?.id === t.id} class:active={thermo?.id === t.id} onclick={() => (tsel = i)}>{t.name}</button>{/each}</div>
      {/if}
      {#if thermo}{#key thermo.id}<Dial t={thermo} compact />{/key}{/if}
      {#if media.length > 1}
        <div class="seg msel" role="tablist" aria-label="Media device">{#each media as m (m.id)}<button class="chip" role="tab" aria-selected={selectedMedia.id === m.id} class:active={selectedMedia.id === m.id} onclick={() => (msel = m.id)}><Icon name={m.deviceClass === 'tv' ? 'tv' : 'speaker'} size="sm" />{m.name}</button>{/each}</div>
      {/if}
      {#if selectedMedia}{#key selectedMedia.id}<MediaRoomCard m={selectedMedia} />{/key}{/if}
    </div>
  {/if}
  {#if right && part !== 'left'}
    <div class="right">
      {#if lights.length > 0}<div class="lights">{#each lights as l (l.id)}<LightPill {l} />{/each}</div>{/if}
      {#if scenes.length > 0}
        <div class="seg scenes">{#each scenes as s (s.id)}<button class="chip" class:active={s.active} disabled={!store.online} onclick={() => store.recallScene(s.id)}><Icon name="scene" size="sm" />{s.name}</button>{/each}</div>
      {/if}
    </div>
  {/if}
  {#if empty && part !== 'left'}<div class="empty">Nothing to control in this room yet.</div>{/if}
</div>
<style>
  .rp { display: flex; flex-wrap: wrap; gap: var(--s6); align-items: flex-start; justify-content: center; }
  .left { flex: 1 1 0; min-width: 300px; display: flex; flex-direction: column; gap: var(--s3); align-items: center; }
  .left :global(.mcard) { align-self: stretch; }
  .tsel, .msel { justify-content: center; }
  .right { flex: none; display: flex; flex-direction: column; gap: var(--s4); max-width: 520px; }
  .rp:not(.two) .left { min-width: 440px; }
  .lights { display: flex; gap: var(--s3); flex-wrap: wrap; justify-content: center; }
  .scenes { justify-content: center; }
  /* in a narrow side panel everything is one column */
  .rp.stacked { flex-direction: column; flex-wrap: nowrap; align-items: stretch; gap: var(--s4); }
  .rp.stacked .left, .rp.stacked .right { min-width: 0; max-width: none; width: 100%; flex: none; }
  .rp.stacked .lights { justify-content: flex-start; }
  .rp.stacked .scenes { justify-content: flex-start; }
</style>
