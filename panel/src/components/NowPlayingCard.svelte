<script lang="ts">
  // Compact now-playing card for the tablet side panel: cover, title and artist, seek bar, transport buttons. Tap the cover to open the Media page.
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import TvAppIcon from './TvAppIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { sourceIconName } from '../lib/media-icons';
  import { activePlayer, formatTime, interpolatePosition, playerPowerOff } from '../lib/model';
  import { groupMembers, zonesFor } from '../lib/zones';
  import type { Player } from '../lib/protocol';
  // compact (Home): cover beside the title and buttons, volume below. Without `player` it follows the active one.
  let { player, compact = false }: { player?: Player; compact?: boolean } = $props();
  const p = $derived(player ?? activePlayer(store.data.players));
  const where = $derived(p ? groupMembers(zonesFor(store.data.media, p.id), p.id).map((z) => z.m.name).join(', ') || p.name : '');
  const pos = $derived(p ? interpolatePosition(p, store.tick) : 0);
  const idle = $derived(!p || p.state === 'stopped');
  const offPlan = $derived(p ? playerPowerOff(store.data, p) : { rooms: [] as number[], stopPlayer: false });
  const canOff = $derived(offPlan.rooms.length > 0 || offPlan.stopPlayer);
  function powerOff() {
    if (!p) return;
    // read first: switching a room off stops the player on screen at once, which changes p and offPlan
    const id = p.id, { rooms, stopPlayer } = offPlan, stop = stopPlayer || (rooms.length > 0 && p.state === 'playing');
    for (const room of rooms) store.mediaPower(room, false);
    if (stop) store.playerTransport(id, 'stop');
  }
</script>
{#if p}
  <section class="npc card" class:compact data-testid="panel-now-playing" aria-label="Now playing">
    <button class="cover" aria-label="Open Media" onclick={() => store.go({ page: 'media' })}>
      {#if p.artUrl && !idle && p.online}<img src={store.artSrc(p.artUrl)} alt="" />{:else if !idle && p.online && (p.appId?.trim() || p.appName?.trim())}<TvAppIcon appId={p.appId} appName={p.appName} />{:else if !idle && p.online && p.sourceId}<Icon name={sourceIconName(p.sourceIcon)} size="lg" />{:else}<Icon name="media" size="lg" />{/if}
    </button>
    <div class="meta">
      <div class="mt">
        <div class="ttl" title={idle ? undefined : p.title || p.name}>{idle ? 'Nothing playing' : p.title || p.name}</div>
        <div class="sub" title={where}>{idle ? p.name : (compact ? [p.artist, where] : [p.artist, p.album]).filter(Boolean).join(' · ') || p.name}</div>
      </div>
      {#if canOff}
        <button class="rb pw" data-testid="npc-power-off" aria-label="Turn off {where || p.name}" title="Turn off" disabled={!store.online} onclick={powerOff}><Icon name="power" size="sm" /></button>
      {/if}
    </div>
    {#if !compact && p.durationMs > 0}
    <div class="seek">
      <Slider value={p.durationMs > 0 ? Math.min(1, pos / p.durationMs) : 0} label="Seek" disabled={!store.online || p.durationMs <= 0 || idle} onchange={(v, fin) => { if (fin) store.playerSeek(p.id, v); }} />
    </div>
    <div class="times"><span>{formatTime(pos)}</span><span>{p.durationMs > 0 ? formatTime(p.durationMs) : '--:--'}</span></div>
    {/if}
    <div class="tr">
      <button class="rb" aria-label="Previous" disabled={!p.canPrev || !store.online} onclick={() => store.playerTransport(p.id, 'prev')}><Icon name="prev" /></button>
      <button class="rb main" aria-label={p.state === 'playing' ? 'Pause' : 'Play'} disabled={!store.online} onclick={() => store.playerTransport(p.id, 'playPause')}><Icon name={p.state === 'playing' ? 'pause' : 'play'} /></button>
      <button class="rb" aria-label="Next" disabled={!p.canNext || !store.online} onclick={() => store.playerTransport(p.id, 'next')}><Icon name="next" /></button>
    </div>
    {#if compact && p.volume !== null && p.volume !== undefined}
      <div class="vol"><Icon name={p.volume === 0 ? 'mute' : 'speaker'} size="sm" /><Slider value={p.volume} label="{p.name} volume" disabled={!store.online} onchange={(v, fin) => store.playerVolume(p.id, v, fin)} /><span class="pct">{Math.round(p.volume * 100)}%</span></div>
    {/if}
  </section>
{/if}
<style>
  .npc { gap: var(--s2); }
  .cover { width: 100%; max-width: 300px; align-self: center; aspect-ratio: 1; border: 0; padding: 0; border-radius: 18px; overflow: hidden; display: grid; place-items: center; background: var(--glass-2); color: var(--muted); cursor: pointer; box-shadow: 0 10px 24px rgba(0,0,0,.3), inset 0 0 0 1px var(--glass-edge); }
  .cover img { width: 100%; height: 100%; object-fit: cover; }
  .meta { display: flex; align-items: flex-start; gap: 8px; min-width: 0; padding-top: 4px; }
  .mt { flex: 1; min-width: 0; }
  .ttl { font-size: 18px; font-weight: 500; line-height: 1.2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub { font-size: 14px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .seek { margin: -2px -10px 0; }
  .times { margin-top: -10px; }
  .tr { display: flex; justify-content: center; align-items: center; gap: 16px; }
  .rb { width: 52px; height: 52px; border: 0; border-radius: 50%; display: grid; place-items: center; background: var(--glass-2); color: var(--ink); cursor: pointer; padding: 0; transition: transform .2s var(--spring); }
  .rb:active { transform: scale(.92); background: var(--glass-3); }
  .rb.main { width: 62px; height: 62px; background: var(--ink); color: var(--canvas); }
  .rb:disabled { opacity: .4; }
  .rb { flex: none; }
  .pw { width: 44px; height: 44px; }
  .pw:hover, .pw:active { background: var(--danger-soft); color: var(--danger); }
  :global(html.lowpower) .pw { transition: none; }
  .compact { --cv: 112px; display: grid; grid-template-columns: var(--cv) minmax(0, 1fr); grid-template-rows: 1fr auto; gap: 8px var(--s4); padding: 14px; flex: none; }
  .compact .cover { grid-row: 1 / 3; width: var(--cv); }
  .compact .meta { align-self: start; padding: 0; }
  .compact .tr { justify-content: flex-start; gap: 8px; }
  .compact .rb { width: 44px; height: 44px; } .compact .rb.main { width: 52px; height: 52px; }
  .vol { grid-column: 1 / -1; display: flex; align-items: center; padding: 0 4px; }
  :global(.sp) .compact { --cv: 92px; column-gap: 12px; }
  :global(.sp) .compact .tr { gap: 4px; }
  @media (max-width: 800px) { :global(.sp:not(.fold)) .compact { --cv: 64px; } }
</style>
