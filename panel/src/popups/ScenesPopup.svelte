<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import FavouritesRow from '../components/FavouritesRow.svelte';
  import HouseBar from '../components/HouseBar.svelte';
  import SceneChip from '../components/SceneChip.svelte';
  import { groupActions } from '../lib/actions';
  import { favourites } from '../lib/favourites.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  const groups = $derived(groupActions(store.data));
</script>

<div class="sc">
  <HouseBar />
  <div class="grp fav-grp" data-testid="scenes-favourites"><h3>Favourites</h3>
    <FavouritesRow wrap />
    <div class="seg"><button class="chip" onclick={() => ui.open({ t: 'favourites' })}><Icon name="sliders" size="sm" />{favourites.list.length > 0 ? 'Edit favourites' : 'Choose favourites'}</button></div>
  </div>
  {#if groups.length === 0}<div class="empty">No scenes yet. Create one in Home Assistant (Settings > Automations &amp; scenes > Scenes) and it shows up here. Scripts and buttons are chosen on the admin page, under Home Assistant.</div>{:else}<div class="hint small">Hold a scene or action (or press Shift+F10) to add or remove it as a favourite.</div>{/if}
  {#each groups as g (g.key)}
    <div class="grp" data-testid="scene-group"><h3>{g.name}</h3>
      <div class="seg">{#each g.items as s (s.id)}<SceneChip {s} pin onrun={() => ui.close()} />{/each}</div>
    </div>
  {/each}
</div>
<style>
  .sc { display: flex; flex-direction: column; gap: var(--s4); min-width: min(480px, 100%); }
  .fav-grp { display: flex; flex-direction: column; gap: var(--s2); }
  .fav-grp h3 { margin-bottom: 0; }
  h3 { font-size: 14px; font-weight: 400; color: var(--muted); margin-bottom: var(--s2); }
</style>
