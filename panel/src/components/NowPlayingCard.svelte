<script lang="ts">
  // Compact now-playing card for the tablet side panel: cover, title and artist, seek bar, transport buttons. Tap the cover to open the Media page.
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import { store } from '../lib/store.svelte';
  import { activePlayer, formatTime, interpolatePosition } from '../lib/model';
  const p = $derived(activePlayer(store.data.players));
  const pos = $derived(p ? interpolatePosition(p, store.tick) : 0);
  const idle = $derived(!p || p.state === 'stopped');
</script>
{#if p}
  <section class="npc card" data-testid="panel-now-playing" aria-label="Now playing">
    <button class="cover" aria-label="Open Media" onclick={() => store.go({ page: 'media' })}>
      {#if p.artUrl && !idle}<img src={store.artSrc(p.artUrl)} alt="" />{:else}<Icon name="media" size="lg" />{/if}
    </button>
    <div class="meta">
      <div class="ttl">{idle ? 'Nothing playing' : p.title || p.name}</div>
      <div class="sub">{idle ? p.name : [p.artist, p.album].filter(Boolean).join(' · ') || p.name}</div>
    </div>
    <div class="seek">
      <Slider value={p.durationMs > 0 ? Math.min(1, pos / p.durationMs) : 0} label="Seek" disabled={!store.online || p.durationMs <= 0 || idle} onchange={(v, fin) => { if (fin) store.playerSeek(p.id, v); }} />
    </div>
    <div class="times"><span>{formatTime(pos)}</span><span>{p.durationMs > 0 ? formatTime(p.durationMs) : '--:--'}</span></div>
    <div class="tr">
      <button class="rb" aria-label="Previous" disabled={!p.canPrev || !store.online} onclick={() => store.playerTransport(p.id, 'prev')}><Icon name="prev" /></button>
      <button class="rb main" aria-label={p.state === 'playing' ? 'Pause' : 'Play'} disabled={!store.online} onclick={() => store.playerTransport(p.id, 'playPause')}><Icon name={p.state === 'playing' ? 'pause' : 'play'} /></button>
      <button class="rb" aria-label="Next" disabled={!p.canNext || !store.online} onclick={() => store.playerTransport(p.id, 'next')}><Icon name="next" /></button>
    </div>
  </section>
{/if}
<style>
  .npc { gap: var(--s2); }
  .cover { width: 100%; max-width: 300px; align-self: center; aspect-ratio: 1; border: 0; padding: 0; border-radius: 18px; overflow: hidden; display: grid; place-items: center; background: var(--glass-2); color: var(--muted); cursor: pointer; box-shadow: 0 10px 24px rgba(0,0,0,.3), inset 0 0 0 1px var(--glass-edge); }
  .cover img { width: 100%; height: 100%; object-fit: cover; }
  .meta { min-width: 0; padding-top: 4px; }
  .ttl { font-size: 18px; font-weight: 500; line-height: 1.2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub { font-size: 14px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .seek { margin: -2px -10px 0; }
  .times { margin-top: -10px; }
  .tr { display: flex; justify-content: center; align-items: center; gap: 16px; }
  .rb { width: 52px; height: 52px; border: 0; border-radius: 50%; display: grid; place-items: center; background: var(--glass-2); color: var(--ink); cursor: pointer; padding: 0; transition: transform .2s var(--spring); }
  .rb:active { transform: scale(.92); background: var(--glass-3); }
  .rb.main { width: 62px; height: 62px; background: var(--ink); color: var(--canvas); }
  .rb:disabled { opacity: .4; }
</style>
