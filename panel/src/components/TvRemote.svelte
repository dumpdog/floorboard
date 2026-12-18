<script lang="ts">
  // The remote of an Android TV box (Shield): D-pad, Back, Home, Play/Pause and app shortcuts. Keys go to the player's remote entity on the host (STATE-BUS 1.15).
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { TV_LAUNCHERS } from '../lib/tv-apps';
  import type { TvKey } from '../lib/protocol';

  let { playerId, disabled = false }: { playerId: string; disabled?: boolean } = $props();
  const off = $derived(disabled || !store.online);
  const key = (k: TvKey) => store.tvKey(playerId, k);
</script>

<div class="remote" data-testid="tv-remote">
  <div class="pad" role="group" aria-label="Navigation">
    <button class="k up" aria-label="Up" disabled={off} onclick={() => key('DPAD_UP')}><span class="ch up"><Icon name="chevron" /></span></button>
    <button class="k left" aria-label="Left" disabled={off} onclick={() => key('DPAD_LEFT')}><span class="ch left"><Icon name="chevron" /></span></button>
    <button class="k ok" aria-label="OK" disabled={off} onclick={() => key('DPAD_CENTER')}>OK</button>
    <button class="k right" aria-label="Right" disabled={off} onclick={() => key('DPAD_RIGHT')}><span class="ch right"><Icon name="chevron" /></span></button>
    <button class="k down" aria-label="Down" disabled={off} onclick={() => key('DPAD_DOWN')}><span class="ch down"><Icon name="chevron" /></span></button>
  </div>
  <div class="keys">
    <button class="btn" aria-label="Back" disabled={off} onclick={() => key('BACK')}><Icon name="back" />Back</button>
    <button class="btn" aria-label="Home" disabled={off} onclick={() => key('HOME')}><Icon name="home" />Home</button>
    <button class="btn" aria-label="Play or pause" disabled={off} onclick={() => key('MEDIA_PLAY_PAUSE')}><Icon name="play" /><Icon name="pause" /></button>
  </div>
  <div class="apps seg" role="group" aria-label="Apps">
    {#each TV_LAUNCHERS as a (a.app)}<button class="chip" disabled={off} onclick={() => store.tvLaunch(playerId, a.app)}>{a.label}</button>{/each}
  </div>
</div>

<style>
  .remote { display: flex; flex-direction: column; align-items: center; gap: var(--s3); min-width: 0; }
  .pad { display: grid; grid-template-columns: repeat(3, 60px); grid-template-rows: repeat(3, 60px); gap: var(--s2); }
  .k { border: 0; border-radius: var(--r-item); background: var(--input); color: var(--ink); cursor: pointer; display: grid; place-items: center; min-width: 48px; min-height: 48px; font-weight: 500; transition: transform .2s var(--spring), background-color .15s; }
  .k:active { background: var(--btn-press); transform: scale(.94); }
  .k:disabled { background: var(--disabled-bg); color: var(--disabled-fg); cursor: default; }
  .up { grid-area: 1 / 2; } .left { grid-area: 2 / 1; } .ok { grid-area: 2 / 2; border-radius: 50%; background: var(--accent-soft); box-shadow: inset 0 0 0 2px var(--accent); } .right { grid-area: 2 / 3; } .down { grid-area: 3 / 2; }
  .ch { display: grid; }
  .ch.up { transform: rotate(-90deg); } .ch.down { transform: rotate(90deg); } .ch.left { transform: rotate(180deg); }
  .keys { display: flex; flex-wrap: wrap; justify-content: center; gap: var(--s2); }
  .keys .btn { min-width: var(--touch); }
  .apps { justify-content: center; max-width: 100%; }
</style>
