<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import FavouritesRow from '../components/FavouritesRow.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { longpress } from '../lib/longpress';
  const d = $derived(store.data);
  const groups = $derived(d.rooms.map((r) => ({ r, s: d.scenes.filter((x) => x.roomId === r.id) })).filter((g) => g.s.length > 0));
</script>

<div class="sc">
  <div class="grp fav-grp" data-testid="scenes-favourites"><h3>Favourites</h3>
    <FavouritesRow wrap />
    <div class="seg"><button class="chip" onclick={() => ui.open({ t: 'favourites' })}><Icon name="sliders" size="sm" />{favourites.list.length > 0 ? 'Edit favourites' : 'Choose favourites'}</button></div>
  </div>
  {#if groups.length === 0}<div class="empty">No scenes yet. Create one in Home Assistant (Settings > Automations &amp; scenes > Scenes) and it shows up here.</div>{:else}<div class="hint small">Hold a scene (or press Shift+F10) to add or remove it as a favourite.</div>{/if}
  {#each groups as g (g.r.id)}
    <div class="grp"><h3>{g.r.name}</h3>
      <div class="seg">{#each g.s as s (s.id)}<button class="chip" class:active={s.active} disabled={!store.online} use:longpress={() => favourites.toggle({ k: 'scene', id: s.id })} onkeydown={(e) => { if (e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey)) { e.preventDefault(); favourites.toggle({ k: 'scene', id: s.id }); } }} onclick={() => { store.recallScene(s.id); ui.close(); }}><Icon name={favourites.has({ k: 'scene', id: s.id }) ? 'heart' : 'scene'} size="sm" />{s.name}</button>{/each}</div>
    </div>
  {/each}
</div>
<style>
  .sc { display: flex; flex-direction: column; gap: var(--s4); min-width: min(480px, 100%); }
  .fav-grp { display: flex; flex-direction: column; gap: var(--s2); }
  .fav-grp h3 { margin-bottom: 0; }
  h3 { font-size: 14px; font-weight: 400; color: var(--muted); margin-bottom: var(--s2); }
</style>
