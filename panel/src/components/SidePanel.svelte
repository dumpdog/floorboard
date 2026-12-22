<script lang="ts">
  // Side panel of the "Top bar" and "Bottom bar" tablet layouts. A selected room shows its controls (no popup); with no room it shows what is playing and the room last controlled (or the weather / media, when chosen in Status).
  import Icon from './Icon.svelte';
  import RoomControls from './RoomControls.svelte';
  import WeatherCard from './WeatherCard.svelte';
  import NowPlayingCard from './NowPlayingCard.svelte';
  import { store } from '../lib/store.svelte';
  import RoomFocus from './RoomFocus.svelte';
  import { activePlayers, focusRoom } from '../lib/model';
  import { ui } from '../lib/ui.svelte';
  import type { PanelContent, SideSlot } from '../lib/layout';
  let { slot, roomId, idle, fold = false }: { slot: SideSlot; roomId: number | null; idle: PanelContent; fold?: boolean } = $props();
  const room = $derived(roomId === null ? undefined : store.data.rooms.find((r) => r.id === roomId));
  const focus = $derived(focusRoom(store.data, store.lastRoom));
  const left = $derived(slot === 'room-left');
</script>
{#if slot !== 'none'}
  <aside class="sp" class:fold class:left class:idle={slot === 'idle'} aria-label={room ? room.name + ' controls' : 'Home overview'} data-testid="side-panel" data-slot={slot}>
    {#if slot === 'idle'}
      {#if !fold}<div class="tools"><button class="mini" aria-label="Hide the side panel" onclick={() => (ui.panelCollapsed = true)}><Icon name="chevron" size="sm" /></button></div>{/if}
      {#if idle === 'none'}<div class="card hintcard"><div class="card-title">Home</div><div class="hint">Tap a room on the plan to see its controls here.</div></div>{/if}
      {#if idle === 'home'}
        {#each activePlayers(store.data.players) as p (p.id)}<NowPlayingCard player={p} compact />{/each}
        {#if focus !== null}<RoomFocus roomId={focus} last={focus === store.lastRoom} onopen={() => ui.selectRoom(focus)} />{/if}
      {/if}
      {#if idle === 'weather' || idle === 'both'}<WeatherCard />{/if}
      {#if idle === 'media' || idle === 'both'}<NowPlayingCard />{/if}
    {:else}
      <div class="glass panel">
        <div class="ph">
          {#if slot !== 'room-left'}<h2>{room?.name ?? 'Room'}</h2>{:else}<h2>Media and climate</h2>{/if}
          {#if !fold}<button class="mini" aria-label="Hide the side panel" onclick={() => (ui.panelCollapsed = true)}><Icon name="chevron" size="sm" /></button>{/if}
          {#if slot !== 'room-left'}<button class="mini" aria-label="Close room" onclick={() => ui.selectRoom(null)}><Icon name="close" size="sm" /></button>{/if}
        </div>
        <div class="pb">{#if roomId !== null}<RoomControls {roomId} part={slot === 'room-left' ? 'left' : slot === 'room-right' ? 'right' : 'all'} stacked />{/if}</div>
      </div>
    {/if}
  </aside>
{/if}
<style>
  .sp { flex: none; width: var(--panel-w, 330px); display: flex; flex-direction: column; gap: var(--s3); min-height: 0; margin: 12px 12px 12px 0; overflow-x: hidden; overflow-y: auto; touch-action: pan-y; overscroll-behavior: contain; scrollbar-width: none; animation: sp-in .28s var(--spring); }
  .sp.left { margin: 12px 0 12px 12px; }
  /* with a fold the panel is the whole second page: it fills the track the app grid gives it */
  .sp.fold { width: auto; min-width: 0; margin: 12px; }
  .sp::-webkit-scrollbar { display: none; }
  .tools { display: flex; justify-content: flex-end; margin-bottom: -6px; }
  .panel { border-radius: 28px; display: flex; flex-direction: column; min-height: 0; flex: 1; overflow: hidden; }
  .ph { flex: none; display: flex; align-items: center; gap: 6px; min-height: 56px; padding: 0 10px 0 20px; border-bottom: 1px solid var(--hairline); }
  .ph h2 { flex: 1; min-width: 0; font-size: 18px; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .pb { flex: 1; min-height: 0; overflow-x: hidden; overflow-y: auto; touch-action: pan-y; overscroll-behavior: contain; padding: var(--s4); scrollbar-width: none; }
  .pb::-webkit-scrollbar { display: none; }
  .mini { flex: none; width: 40px; height: 40px; border: 0; border-radius: 50%; display: grid; place-items: center; padding: 0; cursor: pointer; color: var(--ink); background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .mini:active { background: var(--glass-sheen), var(--glass-3); }
  .sp.left .mini :global(.icon) { transform: scaleX(-1); }
  @keyframes sp-in { from { opacity: 0; transform: translateX(14px); } }
  .sp.left { animation-name: sp-in-l; }
  @keyframes sp-in-l { from { opacity: 0; transform: translateX(-14px); } }
  @media (prefers-reduced-motion: reduce) { .sp { animation: none; } }
</style>
