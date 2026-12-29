<script lang="ts">
  // A door lock: icon, name, state and battery. A tap always opens the lock popup; nothing is locked or unlocked from here.
  // `grid` is the square form for the Devices grid, otherwise it is a row.
  import Icon from './Icon.svelte';
  import { ui } from '../lib/ui.svelte';
  import { lockBatteryLow, lockIcon, lockStateLabel, lockTone } from '../lib/locks';
  import type { Lock } from '../lib/protocol';
  let { lock, sub = '', grid = false }: { lock: Lock; sub?: string; grid?: boolean } = $props();
  const label = $derived(lockStateLabel(lock));
  const low = $derived(lockBatteryLow(lock));
  const battery = $derived(lock.battery === null || lock.battery === undefined ? '' : lock.battery + ' %');
  const aria = $derived(`${lock.name}, ${label}${battery ? ', battery ' + battery + (low ? ', low' : '') : ''}`);
  const open = () => ui.open({ t: 'lock', id: lock.id });
</script>
{#if grid}
  <button class="tile lk {lockTone(lock)}" class:dim={!lock.online} data-testid="lock-tile" aria-label={aria} aria-haspopup="dialog" title={lock.name} onclick={open}>
    <span class="t-icon"><Icon name={lockIcon(lock)} />{#if battery}<span class="gbat" class:low>{battery}</span>{/if}</span>
    <span class="t-text"><span class="t-name">{lock.name}</span><span class="t-state st">{label}</span></span>
  </button>
{:else}
  <button class="row glass-flat lk {lockTone(lock)}" class:dim={!lock.online} data-testid="lock-tile" aria-label={aria} aria-haspopup="dialog" onclick={open}>
    <span class="ic"><Icon name={lockIcon(lock)} /></span>
    <span class="nm"><b>{lock.name}</b>{#if sub}<span class="hint small">{sub}</span>{/if}</span>
    <span class="rt"><span class="st">{label}</span>{#if battery}<span class="small bat" class:low>{low ? 'Low battery ' : 'Battery '}{battery}</span>{/if}</span>
  </button>
{/if}
<style>
  .lk { --tone: var(--muted); }
  .lk.ok { --tone: var(--ok); } .lk.warn { --tone: var(--warn); } .lk.bad { --tone: var(--danger); }
  .st, .ic, .tile .t-icon { color: var(--tone); }
  .tile .st { opacity: 1; font-weight: 500; }
  .tile { color: var(--ink); }
  .tile .t-icon { display: flex; justify-content: space-between; align-items: flex-start; width: 100%; }
  .gbat { font-size: 12px; color: var(--muted); }
  .row { width: 100%; min-width: 0; min-height: 60px; display: flex; align-items: center; gap: var(--s3); padding: 6px var(--s4); border: 0; border-radius: 18px; color: var(--ink); font: inherit; text-align: left; cursor: pointer; transition: transform .2s var(--spring); }
  .row:active { transform: scale(.98); }
  .row.bad { background: var(--danger-soft); }
  .row.dim { opacity: .6; }
  .ic { flex: none; line-height: 0; }
  .nm { flex: 1; min-width: 0; display: flex; flex-direction: column; }
  .nm b { font-weight: 400; line-height: 1.25; overflow-wrap: anywhere; }
  .rt { flex: none; display: flex; flex-direction: column; align-items: flex-end; font-weight: 500; white-space: nowrap; }
  .bat { color: var(--muted); font-weight: 400; }
  .bat.low, .gbat.low { color: var(--warn); font-weight: 500; }
  @media (prefers-reduced-motion: reduce) { .row { transition: none; } }
</style>
