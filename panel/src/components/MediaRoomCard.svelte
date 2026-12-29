<script lang="ts">
  // One media device of a room: power (unless it is always on), the mini now-playing card and transport, volume (its own slider or up/down steps, else the linked player's), grouping, then source / playlist chips.
  // Used in the room popup and the media-room popup.
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import Switch from './Switch.svelte';
  import TvAppIcon from './TvAppIcon.svelte';
  import TvRemote from './TvRemote.svelte';
  import { store } from '../lib/store.svelte';
  import { sourceIconName } from '../lib/media-icons';
  import { lineInActive, lineInChoices } from '../lib/line-in';
  import { formatTime, interpolatePosition, linkedPlayerId, tvRemoteAuto } from '../lib/model';
  import { hasSound } from '../lib/player-audio';
  import { ui } from '../lib/ui.svelte';
  import { groupMembers, zonesFor } from '../lib/zones';
  import type { MediaRoom } from '../lib/protocol';

  let { m }: { m: MediaRoom } = $props();
  const d = $derived(store.data);
  const playerId = $derived(linkedPlayerId(m));
  const awake = $derived(m.power === 'on' || m.canPower === false);   // an always-on speaker is never "off"
  const lp = $derived(playerId ? d.players.find((p) => p.id === playerId) : undefined);
  // the Shield remote: open by itself while nothing rich plays (idle, an app menu), a tap on Remote overrides it
  let remoteForce = $state<boolean | null>(null);
  const showRemote = $derived(!!lp?.hasRemote && awake && (remoteForce ?? tvRemoteAuto(lp)));
  const lineIns = $derived(lineInChoices(d.sources, m, lp));   // a turntable on a Sonos Port: a source this speaker can play (v1.16)
  const pos = $derived(lp ? interpolatePosition(lp, store.tick) : 0);
  const linked = $derived((m.canGroup && m.playerId) || m.sources.find((s) => s.playerId)?.playerId || '');   // the player this room can be grouped on, even while it is off
  const zs = $derived(linked ? zonesFor(d.media, linked) : []);
  const peer = $derived(!!zs[0]?.peer);
  const showGroup = $derived(!!linked && (!m.canGroup || zs.length > 1));   // a lone groupable speaker has nothing to group with
  const playsHere = $derived(peer || (awake && playerId === linked));
  const grp = $derived(playsHere ? groupMembers(zs, linked).filter((z) => z.m.id !== m.id).map((z) => z.m.name) : []);
  // mute-like for a player (it has none of its own): remember the level before 0 and bring it back on unmute
  const before = new Map<string, number>();
  function muteToggle(id: string, vol: number) {
    if (vol > 0) { before.set(id, vol); store.playerVolume(id, 0, true); }
    else store.playerVolume(id, before.get(id) ?? 0.15, true);
  }
</script>

<section class="mcard">
  <div class="head"><Icon name={m.deviceClass === 'tv' ? 'tv' : 'speaker'} /><span class="nm">{m.name}</span>
    {#if m.canPower !== false}<Switch checked={m.power === 'on'} label="{m.name} power" disabled={!store.online} onchange={() => store.mediaPower(m.id, m.power !== 'on')} />{/if}</div>
  {#if lp && awake}
    <div class="mini" data-testid="mini-player">
      <div class="art">{#if lp.online && lp.state !== 'stopped' && lp.artUrl}<img src={store.artSrc(lp.artUrl)} alt="" />{:else if lp.online && lp.state !== 'stopped' && (lp.appId?.trim() || lp.appName?.trim())}<TvAppIcon appId={lp.appId} appName={lp.appName} />{:else if lp.online && lp.state !== 'stopped' && lp.sourceId}<Icon name={sourceIconName(lp.sourceIcon)} />{:else}<Icon name="media" />{/if}</div>
      <div class="txt">
        {#if lp.online}
          <div class="title">{lp.title || lp.appName || 'Nothing playing'}</div>
          <div class="hint small ell">{[lp.artist, lp.album].filter(Boolean).join(' · ') || lp.name}</div>
          {#if !lp.sourceId}
          <div class="seek" data-testid="mini-seek"><Slider value={lp.durationMs > 0 ? Math.min(1, pos / lp.durationMs) : 0} label="Seek" disabled={!store.online || lp.durationMs <= 0 || lp.state === 'stopped'} onchange={(v, fin) => { if (fin) store.playerSeek(lp.id, v); }} /></div>
          <div class="times small"><span>{formatTime(pos)}</span><span>{lp.durationMs > 0 ? formatTime(lp.durationMs) : '--:--'}</span></div>
          {/if}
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
      {#if lp.hasRemote}<button class="btn" class:selected={showRemote} aria-pressed={showRemote} data-testid="remote-toggle" disabled={!awake} onclick={() => (remoteForce = !showRemote)}><Icon name="tv" size="sm" />Remote</button>{/if}
      {#if hasSound(lp)}<button class="btn" data-testid="sound-open" disabled={!lp.online} onclick={() => ui.open({ t: 'sound', player: lp.id })}><Icon name="sliders" size="sm" />Sound</button>{/if}
      <button class="btn open" onclick={() => store.go({ page: 'media' })}>Open Media</button>
    </div>
  {/if}
  {#if showRemote && lp}<TvRemote playerId={lp.id} disabled={!lp.online} />{/if}
  {#if m.volumeControl === 'discrete'}
    <div class="row vol">
      <button class="btn icon-only" aria-label={m.muted ? 'Unmute' : 'Mute'} class:selected={m.muted} disabled={!awake || !store.online} onclick={() => store.mediaMute(m.id, !m.muted)}><Icon name={m.muted ? 'mute' : 'speaker'} /></button>
      <Slider value={m.volume} label="{m.name} volume" disabled={!awake || !store.online} onchange={(v, fin) => store.mediaVolume(m.id, v, fin)} />
      <span class="pct">{Math.round(m.volume * 100)}%</span>
    </div>
  {:else if m.volumeControl === 'relative'}
    <div class="row vol steps" data-testid="relative-volume">
      {#if m.canMute}<button class="btn icon-only" aria-label={m.muted ? 'Unmute' : 'Mute'} class:selected={m.muted} disabled={!awake || !store.online} onclick={() => store.mediaMute(m.id, !m.muted)}><Icon name={m.muted ? 'mute' : 'speaker'} /></button>{/if}
      <button class="btn step" data-testid="vol-down" aria-label="Volume down" disabled={!awake || !store.online} onclick={() => store.mediaVolumeStep(m.id, 'down')}><Icon name="minus" /></button>
      <button class="btn step" data-testid="vol-up" aria-label="Volume up" disabled={!awake || !store.online} onclick={() => store.mediaVolumeStep(m.id, 'up')}><Icon name="plus" /></button>
    </div>
  {:else if lp && lp.volume !== null && lp.volume !== undefined}
    <div class="row vol" data-testid="player-volume">
      <button class="btn icon-only" aria-label={lp.volume === 0 ? 'Unmute' : 'Mute'} class:selected={lp.volume === 0} disabled={!awake || !lp.online || !store.online} onclick={() => muteToggle(lp.id, lp.volume ?? 0)}><Icon name={lp.volume === 0 ? 'mute' : 'speaker'} /></button>
      <Slider value={lp.volume ?? 0} label="{lp.name} volume" disabled={!awake || !lp.online || !store.online} onchange={(v, fin) => store.playerVolume(lp.id, v, fin)} />
      <span class="pct">{Math.round((lp.volume ?? 0) * 100)}%</span>
    </div>
  {:else}
    <div class="hint small">This room has no volume control in the home system.</div>
  {/if}
  {#if showGroup}
    <div class="grp" data-testid="room-group">
      <Icon name="users" size="sm" /><span class="gt">{!playsHere ? 'Not playing here' : grp.length ? 'Grouped with ' + grp.join(', ') : peer ? 'Not grouped' : 'Playing alone'}</span>
      <button class="btn" onclick={() => ui.open({ t: 'zones', player: linked })}>Group</button>
    </div>
  {/if}
  {#if lp && lineIns.length > 0}
    <div class="seg" role="group" aria-label="Line-in sources" data-testid="line-in-sources">
      {#each lineIns as s (s.id)}<button class="chip" class:active={lineInActive(lp, s)} aria-pressed={lineInActive(lp, s)} data-testid="line-in-{s.id}" disabled={!lp.online || !store.online} onclick={() => store.playerSource(lp.id, s.id)}><Icon name={sourceIconName(s.icon)} size="sm" /> {s.name}</button>{/each}
    </div>
  {/if}
  {#if m.sources.length > 0 || !lp}
    <div class="seg" class:alt={m.deviceClass !== 'tv' && m.sources.length > 1} role="group" aria-label="Source">
      {#each m.sources as s (s.id)}<button class="chip" class:active={m.sourceId === s.id} aria-pressed={m.sourceId === s.id} disabled={!store.online} onclick={() => store.mediaSource(m.id, s.id)}>{s.name}</button>{/each}
      {#if m.sources.length === 0}<span class="hint">No sources.</span>{/if}
    </div>
  {/if}
</section>

<style>
  .mcard { min-width: 0; width: 100%; max-width: 100%; display: flex; flex-direction: column; gap: var(--s3); background: var(--info-soft); border-radius: var(--r-card); padding: var(--s3) var(--s4); }
  .head { display: flex; align-items: center; gap: var(--s3); }
  .nm { flex: 1; min-width: 0; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .grp { display: flex; align-items: center; gap: var(--s2); color: var(--muted); font-size: 14px; }
  .gt { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .vol { border-top: 0; min-height: 52px; min-width: 0; }
  .vol :global(.slider) { min-width: 0; }
  /* alternate playlists of a speaker, set apart from the transport and volume */
  .alt { border-top: 1px solid var(--hairline); padding-top: var(--s3); }
  .step { flex: 1; min-width: var(--touch); }
  .mini { display: flex; gap: var(--s3); align-items: center; }
  .art { width: 76px; height: 76px; flex: none; border-radius: var(--r-item); background: var(--input); display: grid; place-items: center; overflow: hidden; color: var(--muted); }
  .art img { width: 100%; height: 100%; object-fit: cover; }
  .txt { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
  .title { font-weight: 500; font-size: 17px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .ell { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .seek :global(.slider) { margin: 0; min-width: 0; }
  .ctl { display: flex; flex-wrap: wrap; align-items: center; gap: var(--s2); }
  .open { margin-left: auto; }
</style>
