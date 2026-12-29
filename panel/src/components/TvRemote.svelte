<script lang="ts">
  // The remote of an Android TV box (Shield): power row, D-pad between the volume and channel rockers, transport row and app shortcuts.
  // Keys go to the player's remote entity on the host (STATE-BUS 1.15, 1.24); volume goes to whatever makes the room's sound when the host knows it.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { longpress } from '../lib/longpress';
  import { loadHiddenApps, saveHiddenApps, tvLaunchers, tvVolumeTarget, type TvVolumeAction } from '../lib/tv-apps';
  import type { TvKey } from '../lib/protocol';

  let { playerId, disabled = false }: { playerId: string; disabled?: boolean } = $props();
  const off = $derived(disabled || !store.online);
  const key = (k: TvKey) => store.tvKey(playerId, k);

  const muteTo = $derived(tvVolumeTarget(store.data.media, playerId, 'mute'));
  const muted = $derived(muteTo.to === 'mute' && !muteTo.muted);
  function volume(a: TvVolumeAction) {
    const t = tvVolumeTarget(store.data.media, playerId, a);
    if (t.to === 'step') store.mediaVolumeStep(t.id, t.dir);
    else if (t.to === 'level') store.mediaVolume(t.id, t.volume, true);
    else if (t.to === 'mute') store.mediaMute(t.id, t.muted);
    else key(t.key);
  }

  const apps = $derived(tvLaunchers(store.data.players.find((p) => p.id === playerId)));
  let hidden = $state<string[]>([]);
  $effect(() => { hidden = loadHiddenApps(playerId); });
  const shown = $derived(apps.filter((a) => !hidden.includes(a.app)));
  function hide(app: string) { hidden = [...hidden, app]; saveHiddenApps(playerId, hidden); }
  function restore() { hidden = []; saveHiddenApps(playerId, hidden); }
  function appKey(e: KeyboardEvent, app: string) { if (e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) { e.preventDefault(); hide(app); } }
</script>

{#snippet k(cls: string, label: string, icon: string, act: () => void)}
  <button class="k {cls}" aria-label={label} title={label} disabled={off} onclick={act}><Icon name={icon} /></button>
{/snippet}

<div class="remote" data-testid="tv-remote">
  <div class="keys" role="group" aria-label="TV">
    {@render k('', 'Power', 'power', () => key('POWER'))}
    <button class="k" class:lit={muted} aria-label={muted ? 'Unmute' : 'Mute'} title={muted ? 'Unmute' : 'Mute'} disabled={off} onclick={() => volume('mute')}><Icon name="mute" /></button>
    {@render k('', 'Menu', 'menu', () => key('MENU'))}
    {@render k('', 'Info', 'info', () => key('INFO'))}
  </div>
  <div class="deck">
    <div class="rocker" role="group" aria-label="Volume">
      {@render k('', 'Volume up', 'plus', () => volume('up'))}<span class="rl" aria-hidden="true">Vol</span>{@render k('', 'Volume down', 'minus', () => volume('down'))}
    </div>
    <div class="pad" role="group" aria-label="Navigation">
      {@render k('up', 'Up', 'chevron', () => key('DPAD_UP'))}
      {@render k('left', 'Left', 'chevron', () => key('DPAD_LEFT'))}
      <button class="k ok" aria-label="OK" disabled={off} onclick={() => key('DPAD_CENTER')}>OK</button>
      {@render k('right', 'Right', 'chevron', () => key('DPAD_RIGHT'))}
      {@render k('down', 'Down', 'chevron', () => key('DPAD_DOWN'))}
    </div>
    <div class="rocker ch" role="group" aria-label="Channel">
      {@render k('up', 'Channel up', 'chevron', () => key('CHANNEL_UP'))}<span class="rl" aria-hidden="true">Ch</span>{@render k('down', 'Channel down', 'chevron', () => key('CHANNEL_DOWN'))}
    </div>
  </div>
  <div class="keys" role="group" aria-label="Playback">
    {@render k('', 'Back', 'back', () => key('BACK'))}
    {@render k('', 'Home', 'home', () => key('HOME'))}
    {@render k('', 'Rewind', 'rewind', () => key('MEDIA_REWIND'))}
    <button class="k pp" aria-label="Play or pause" title="Play or pause" disabled={off} onclick={() => key('MEDIA_PLAY_PAUSE')}><Icon name="play" size="sm" /><Icon name="pause" size="sm" /></button>
    {@render k('', 'Fast forward', 'fastForward', () => key('MEDIA_FAST_FORWARD'))}
    {@render k('', 'Captions', 'captions', () => key('CAPTIONS'))}
  </div>
  {#if apps.length > 0}
    <div class="apps seg" role="group" aria-label="Apps" data-testid="tv-apps">
      {#each shown as a (a.app)}<button class="chip" title="Hold to hide" aria-keyshortcuts="Shift+F10" disabled={off} use:longpress={() => hide(a.app)} onkeydown={(e) => appKey(e, a.app)} onclick={() => store.tvLaunch(playerId, a.app)}>{a.label}</button>{/each}
      {#if shown.length < apps.length}<button class="restore" data-testid="tv-apps-restore" onclick={restore}>Restore hidden apps</button>{/if}
    </div>
  {/if}
</div>

<style>
  .remote { --k: 52px; display: flex; flex-direction: column; align-items: center; gap: var(--s3); min-width: 0; container-type: inline-size; width: 100%; }
  .deck { display: flex; align-items: center; justify-content: center; gap: clamp(8px, 5cqw, 28px); max-width: 100%; }
  .pad { display: grid; grid-template-columns: repeat(3, var(--k)); grid-template-rows: repeat(3, var(--k)); gap: 6px; }
  .rocker { display: flex; flex-direction: column; align-items: center; justify-content: space-between; gap: 6px; border-radius: var(--r-item); background: var(--input); }
  .rocker .k { background: none; }
  .rl { font-size: 13px; color: var(--muted); }
  .k { border: 0; border-radius: var(--r-item); background: var(--input); color: var(--ink); cursor: pointer; display: grid; place-items: center; width: var(--k); height: var(--k); padding: 0; flex: none; font: inherit; font-weight: 500; transition: transform .2s var(--spring), background-color .15s; }
  .k:active, .rocker .k:active { background: var(--btn-press); transform: scale(.94); }
  .k:disabled { background: var(--disabled-bg); color: var(--disabled-fg); cursor: default; }
  .k.lit { background: var(--accent-soft); box-shadow: inset 0 0 0 2px var(--accent); }
  .pad .up { grid-area: 1 / 2; } .pad .left { grid-area: 2 / 1; } .pad .right { grid-area: 2 / 3; } .pad .down { grid-area: 3 / 2; }
  .ok { grid-area: 2 / 2; border-radius: 50%; background: var(--accent-soft); box-shadow: inset 0 0 0 2px var(--accent); }
  .up :global(.icon) { transform: rotate(-90deg); } .down :global(.icon) { transform: rotate(90deg); } .left :global(.icon) { transform: rotate(180deg); }
  .keys { display: flex; flex-wrap: wrap; justify-content: center; gap: 6px; max-width: 100%; }
  .pp { display: flex; align-items: center; justify-content: center; gap: 0; }
  .apps { justify-content: center; max-width: 100%; }
  .restore { min-height: 44px; padding: 0 12px; border: 0; background: none; color: var(--accent); font: inherit; font-size: 14px; cursor: pointer; text-decoration: underline; }
  @container (max-width: 330px) { .deck, .keys { --k: 44px; } }
</style>
