<script lang="ts">
  // One media room: power, source chips, volume (the room's own, or the linked player's when the room has none) and the mini now-playing card.
  // Used in the room popup and the media-room popup.
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import Switch from './Switch.svelte';
  import TvAppIcon from './TvAppIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { formatTime, interpolatePosition } from '../lib/model';
  import { ui } from '../lib/ui.svelte';
  import { groupMembers, zonesFor } from '../lib/zones';
  import type { MediaRoom } from '../lib/protocol';

  let { m }: { m: MediaRoom } = $props();
  const d = $derived(store.data);
  const playerId = $derived(m.sources.find((s) => s.id === m.sourceId)?.playerId ?? '');
  const lp = $derived(playerId ? d.players.find((p) => p.id === playerId) : undefined);
  const pos = $derived(lp ? interpolatePosition(lp, store.tick) : 0);
  const linked = $derived(m.sources.find((s) => s.playerId)?.playerId ?? '');   // the player this room can be grouped on, even while it is off
  const grp = $derived(linked && m.power === 'on' && playerId === linked ? groupMembers(zonesFor(d.media, linked), linked).filter((z) => z.m.id !== m.id).map((z) => z.m.name) : []);
  // mute-like for a player (it has none of its own): remember the level before 0 and bring it back on unmute
  const before = new Map<string, number>();
  function muteToggle(id: string, vol: number) {
    if (vol > 0) { before.set(id, vol); store.playerVolume(id, 0, true); }
    else store.playerVolume(id, before.get(id) ?? 0.15, true);
  }
</script>

<section class="mcard">
  <div class="head"><Icon name="speaker" /><span class="nm">{m.name}</span>
    <Switch checked={m.power === 'on'} label="{m.name} power" disabled={!store.online} onchange={() => store.mediaPower(m.id, m.power !== 'on')} /></div>
  {#if linked}
    <div class="grp" data-testid="room-group">
      <Icon name="users" size="sm" /><span class="gt">{m.power !== 'on' || playerId !== linked ? 'Not playing here' : grp.length ? 'Grouped with ' + grp.join(', ') : 'Playing alone'}</span>
      <button class="btn" onclick={() => ui.open({ t: 'zones', player: linked })}>Group</button>
    </div>
  {/if}
  <div class="seg" role="group" aria-label="Source">
    {#each m.sources as s (s.id)}<button class="chip" class:active={m.sourceId === s.id} disabled={!store.online} onclick={() => store.mediaSource(m.id, s.id)}>{s.name}</button>{/each}
    {#if m.sources.length === 0}<span class="hint">No sources.</span>{/if}
  </div>
  {#if m.volumeControl !== 'none'}
    <div class="row vol">
      <button class="btn icon-only" aria-label={m.muted ? 'Unmute' : 'Mute'} class:selected={m.muted} disabled={m.power !== 'on' || !store.online} onclick={() => store.mediaMute(m.id, !m.muted)}><Icon name={m.muted ? 'mute' : 'speaker'} /></button>
      <Slider value={m.volume} label="{m.name} volume" disabled={m.power !== 'on' || !store.online} onchange={(v, fin) => store.mediaVolume(m.id, v, fin)} />
      <span class="pct">{Math.round(m.volume * 100)}%</span>
    </div>
  {:else if lp && lp.volume !== null && lp.volume !== undefined}
    <div class="row vol" data-testid="player-volume">
      <button class="btn icon-only" aria-label={lp.volume === 0 ? 'Unmute' : 'Mute'} class:selected={lp.volume === 0} disabled={m.power !== 'on' || !lp.online || !store.online} onclick={() => muteToggle(lp.id, lp.volume ?? 0)}><Icon name={lp.volume === 0 ? 'mute' : 'speaker'} /></button>
      <Slider value={lp.volume ?? 0} label="{lp.name} volume" disabled={m.power !== 'on' || !lp.online || !store.online} onchange={(v, fin) => store.playerVolume(lp.id, v, fin)} />
      <span class="pct">{Math.round((lp.volume ?? 0) * 100)}%</span>
    </div>
  {:else}
    <div class="hint small">This room has no volume control in the home system.</div>
  {/if}
  {#if lp}
    <div class="mini" data-testid="mini-player">
      <div class="art">{#if lp.online && lp.state !== 'stopped' && lp.artUrl}<img src={store.artSrc(lp.artUrl)} alt="" />{:else if lp.online && lp.state !== 'stopped' && (lp.appId?.trim() || lp.appName?.trim())}<TvAppIcon appId={lp.appId} appName={lp.appName} />{:else}<Icon name="media" />{/if}</div>
      <div class="txt">
        {#if lp.online}
          <div class="title">{lp.title || 'Nothing playing'}</div>
          <div class="hint small ell">{[lp.artist, lp.album].filter(Boolean).join(' · ') || lp.name}</div>
          <div class="seek" data-testid="mini-seek"><Slider value={lp.durationMs > 0 ? Math.min(1, pos / lp.durationMs) : 0} label="Seek" disabled={!store.online || lp.durationMs <= 0 || lp.state === 'stopped'} onchange={(v, fin) => { if (fin) store.playerSeek(lp.id, v); }} /></div>
          <div class="times small"><span>{formatTime(pos)}</span><span>{lp.durationMs > 0 ? formatTime(lp.durationMs) : '--:--'}</span></div>
        {:else}
          <div class="title">{lp.name} offline</div>
          <div class="hint small">The player is not reachable. Controls are paused.</div>
        {/if}
      </div>
    </div>
    <div class="ctl">
      <button class="btn icon-only" aria-label="Previous" disabled={!lp.online || !lp.canPrev || !store.online} onclick={() => store.playerTransport(lp.id, 'prev')}><Icon name="prev" /></button>
      <button class="btn icon-only primary" aria-label={lp.state === 'playing' ? 'Pause' : 'Play'} disabled={!lp.online || !store.online} onclick={() => store.playerTransport(lp.id, 'playPause')}><Icon name={lp.state === 'playing' ? 'pause' : 'play'} /></button>
      <button class="btn icon-only" aria-label="Stop" disabled={!lp.online || lp.state === 'stopped' || !store.online} onclick={() => store.playerTransport(lp.id, 'stop')}><Icon name="stop" /></button>
      <button class="btn icon-only" aria-label="Next" disabled={!lp.online || !lp.canNext || !store.online} onclick={() => store.playerTransport(lp.id, 'next')}><Icon name="next" /></button>
      <span class="grow"></span>
      <button class="btn" onclick={() => store.go({ page: 'media' })}>Open Media</button>
    </div>
  {/if}
</section>

<style>
  .mcard { display: flex; flex-direction: column; gap: var(--s3); background: rgba(255,255,255,.05); border-radius: var(--r-card); padding: var(--s3) var(--s4); }
  .head { display: flex; align-items: center; gap: var(--s3); }
  .nm { flex: 1; min-width: 0; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .grp { display: flex; align-items: center; gap: var(--s2); color: var(--muted); font-size: 14px; }
  .gt { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .vol { border-top: 0; min-height: 52px; }
  .mini { display: flex; gap: var(--s3); align-items: center; }
  .art { width: 76px; height: 76px; flex: none; border-radius: var(--r-item); background: var(--input); display: grid; place-items: center; overflow: hidden; color: var(--muted); }
  .art img { width: 100%; height: 100%; object-fit: cover; }
  .txt { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
  .title { font-weight: 500; font-size: 17px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .ell { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .seek { margin: 0 -18px; }
  .ctl { display: flex; align-items: center; gap: var(--s2); }
</style>
