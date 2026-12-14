<script lang="ts">
  // Group editor (a multi-room group editor): tick the zones that should play this player together, Apply joins and leaves them.
  // With groupable speakers (peer zones) the player's own speaker is fixed and the others join it.
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { groupMembers, otherSourceName, planGroup, zonesFor, zoneState } from '../lib/zones';

  let { player }: { player: string } = $props();
  const pl = $derived(store.data.players.find((x) => x.id === player));
  const zs = $derived(zonesFor(store.data.media, player));
  const peer = $derived(!!zs[0]?.peer);
  const own = $derived(peer ? zs[0].primaryId : undefined);
  let want = $state<Set<number>>(new Set());
  let seeded = false;
  $effect(() => { if (!seeded && zs.length > 0) { seeded = true; want = new Set(groupMembers(zs, player).map((z) => z.m.id)); } });
  const toggle = (id: number) => { const n = new Set(want); if (n.has(id)) n.delete(id); else n.add(id); want = n; };
  const allOn = $derived(zs.length > 0 && zs.every((z) => want.has(z.m.id)));
  const ops = $derived(planGroup(zs, player, want));
  const none = $derived(new Set<number>(own === undefined ? [] : [own]));
  const sub = (z: (typeof zs)[number]) => {
    const s = zoneState(z, player);
    if (z.peer) return z.m.id === z.primaryId ? 'Playing here' : s === 'in' ? 'Grouped' : s === 'off' ? 'Not grouped' : z.m.groupId ? 'In another group' : 'On: ' + otherSourceName(z);
    return s === 'in' ? 'Playing ' + (pl?.name ?? 'here') : s === 'other' ? 'On: ' + otherSourceName(z) : 'Off';
  };
  function apply() { store.applyZoneOps(ops); ui.close(); }
</script>
<div class="zp" data-testid="zones-popup">
  <div class="top">
    {#if peer}<div class="hint">Select speakers to group with <b>{pl?.name ?? 'this speaker'}</b>.</div>
    {:else}<div class="hint">Rooms playing <b>{pl?.name ?? 'the player'}</b> together share one volume: the player's.</div>{/if}
    <div class="quick"><button class="btn" onclick={() => (want = new Set(zs.map((z) => z.m.id)))} disabled={allOn}>{peer ? 'All speakers' : 'All rooms'}</button><button class="btn" onclick={() => (want = none)} disabled={want.size === none.size}>None</button></div>
  </div>
  <div class="list">
    {#each zs as z (z.m.id)}
      {@const on = want.has(z.m.id)}
      <button class="zrow" class:on role="checkbox" aria-checked={on} aria-label={z.m.name} disabled={!store.online || z.m.id === own} onclick={() => toggle(z.m.id)}>
        <span class="box">{#if on}<Icon name="check" size="sm" />{/if}</span>
        <span class="txt"><span class="t">{z.m.name}</span><span class="s">{sub(z)}</span></span>
        {#if zoneState(z, player) === 'other' && on}<span class="warn">{z.peer && z.m.groupId ? 'moves groups' : 'switches source'}</span>{/if}
      </button>
    {/each}
    {#if zs.length === 0}<div class="hint">No room has this player as a source.</div>{/if}
  </div>
  <div class="foot"><button class="btn" onclick={() => ui.close()}>Cancel</button><button class="btn primary" data-testid="zones-apply" disabled={ops.length === 0 || !store.online} onclick={apply}>{ops.length === 0 ? 'No changes' : 'Apply'}</button></div>
</div>
<style>
  .zp { display: flex; flex-direction: column; gap: var(--s3); width: min(520px, calc(100vw - 80px)); }
  .top { display: flex; align-items: center; justify-content: space-between; gap: var(--s3); flex-wrap: wrap; }
  .quick { display: flex; gap: var(--s2); }
  .list { display: flex; flex-direction: column; gap: 6px; }
  .zrow { display: flex; align-items: center; gap: var(--s3); min-height: 64px; padding: 0 var(--s4) 0 var(--s3); border: 0; border-radius: 22px; color: inherit; font: inherit; text-align: left; cursor: pointer; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring), background-color .15s; }
  .zrow:active { transform: scale(.98); }
  .zrow.on { box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 2px var(--accent); }
  .box { width: 30px; height: 30px; border-radius: 10px; flex: none; display: grid; place-items: center; border: 2px solid var(--muted); color: var(--on-accent); }
  .on .box { background: var(--accent); border-color: var(--accent); }
  .txt { display: flex; flex-direction: column; flex: 1; min-width: 0; }
  .t { font-size: 18px; } .s { font-size: 13px; color: var(--muted); }
  .warn { font-size: 12px; color: var(--muted); }
  .foot { display: flex; justify-content: flex-end; gap: var(--s3); padding-top: var(--s2); }
</style>
