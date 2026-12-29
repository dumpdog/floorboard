<script lang="ts">
  // Whole-house actions with live counts. Only the buttons that would do something show, and the bar disappears when there are none.
  import GroupNote from './GroupNote.svelte';
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { houseActionable, houseStats } from '../lib/actions';
  import type { GroupAction } from '../lib/protocol';
  const s = $derived(houseStats(store.data));
  const noted = $derived(store.group?.key === 'all');
  const show = $derived(store.data.loaded && (houseActionable(s) || noted));
  const run = (action: GroupAction) => store.runGroup(action, { all: true });
</script>
{#snippet act(action: GroupAction, icon: string, label: string, count: string)}
  <button class="ha" data-testid="house-{action}" disabled={!store.online || store.group?.busy} aria-busy={noted && store.group?.busy && store.group.action === action} onclick={() => run(action)}>
    <Icon name={icon} size="sm" /><span class="tx"><span>{label}</span>{#if count}<span class="ct">{count}</span>{/if}</span>
  </button>
{/snippet}
{#if show}
  <div class="hb" data-testid="house-bar">
    <div class="row" role="group" aria-label="Whole house">
      {#if s.lightsOnCount > 0}{@render act('lightsOff', 'bulb', 'Lights off', s.lightsOnCount === 1 ? '1 light on' : s.lightsOnCount + ' lights on')}{/if}
      {#if s.mediaOnCount > 0}{@render act('mediaOff', 'speaker', 'Media off', s.mediaOnCount + ' playing')}{/if}
      {#if s.canLockAll}{@render act('lockAll', 'lock', 'Lock all', s.unlockedCount + ' unlocked')}{/if}
      {#if s.unguardedCoversCount > 0}
        {@render act('shadesOpen', 'shade', 'Open shades', '')}
        {@render act('shadesClose', 'shade', 'Close shades', '')}
      {/if}
    </div>
    <GroupNote scope={{ all: true }} />
  </div>
{/if}
<style>
  .hb { flex: none; display: flex; flex-direction: column; gap: var(--s2); }
  .row { display: flex; flex-wrap: wrap; gap: var(--s2); }
  .ha { display: inline-flex; align-items: center; gap: 10px; min-height: 48px; padding: 4px 16px 4px 14px; border: 0; border-radius: 24px; color: var(--ink); font: inherit; font-size: 15px; text-align: left; cursor: pointer; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring), background-color .15s; }
  .ha:active { background: var(--btn-press); transform: scale(.97); }
  .ha:disabled { opacity: .5; cursor: default; }
  .tx { display: flex; flex-direction: column; line-height: 1.2; white-space: nowrap; }
  .ct { font-size: 12px; color: var(--muted); font-variant-numeric: tabular-nums; }
</style>
