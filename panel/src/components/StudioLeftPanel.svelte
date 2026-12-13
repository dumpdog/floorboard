<script lang="ts">
  import Icon from './Icon.svelte';
  import NowPlayingCard from './NowPlayingCard.svelte';
  import RoomControls from './RoomControls.svelte';
  import RoomFocus from './RoomFocus.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { activePlayer, activePlayers, focusRoom } from '../lib/model';

  let { roomId }: { roomId: number | null } = $props();

  const d = $derived(store.data);
  const players = $derived.by(() => {
    const active = activePlayers(d.players);
    if (active.length > 0) return active;
    const fallback = activePlayer(d.players);
    return fallback ? [fallback] : [];
  });
  const room = $derived(roomId === null ? undefined : d.rooms.find((r) => r.id === roomId));
  const focus = $derived(focusRoom(d, store.lastRoom));
</script>

<aside class="st-left" data-testid="studio-left-panel" aria-label="Media and room controls">
  {#each players as p (p.id)}
    <NowPlayingCard player={p} compact />
  {/each}

  {#if roomId !== null && room}
    <section class="card st-room-card" data-testid="studio-room-card" aria-label="{room.name} controls">
      <div class="st-room-head">
        <h2>{room.name}</h2>
        <button class="st-room-close" aria-label="Close room" onclick={() => ui.selectRoom(null)}>
          <Icon name="close" size="sm" />
        </button>
      </div>
      <RoomControls {roomId} part="all" stacked />
    </section>
  {:else if focus !== null}
    <RoomFocus roomId={focus} last={focus === store.lastRoom} onopen={() => ui.selectRoom(focus)} />
  {:else}
    <div class="card">
      <div class="hint">Tap a room on the floor plan to control its lights and climate.</div>
    </div>
  {/if}
</aside>

<style>
  .st-room-card { flex: none; gap: 12px; }
  .st-room-head { display: flex; align-items: center; gap: 8px; padding-bottom: 10px; border-bottom: 1px solid var(--hairline); }
  .st-room-head h2 { flex: 1; min-width: 0; font-size: 18px; font-weight: 600; letter-spacing: -0.02em; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .st-room-close { flex: none; width: 44px; height: 44px; border-radius: 50%; border: 1px solid var(--st-elev-edge); background: var(--glass-2); color: var(--ink); display: grid; place-items: center; padding: 0; cursor: pointer; box-shadow: var(--st-icon-shadow); transition: background-color .15s, transform .18s var(--spring); }
  .st-room-close:hover { background: var(--st-icon-hover); }
  .st-room-close:active { background: var(--glass-3); transform: scale(.93); }
</style>
