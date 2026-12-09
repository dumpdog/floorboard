<script lang="ts">
  import { untrack } from 'svelte';
  import Sidebar from './components/Sidebar.svelte';
  import BottomNav from './components/BottomNav.svelte';
  import PhoneBar from './components/PhoneBar.svelte';
  import EdgeButtons from './components/EdgeButtons.svelte';
  import TabletBar from './components/TabletBar.svelte';
  import SidePanel from './components/SidePanel.svelte';
  import Icon from './components/Icon.svelte';
  import PopupHost from './popups/PopupHost.svelte';
  import Devices from './screens/Devices.svelte';
  import MediaPage from './screens/MediaPage.svelte';
  import StatusPage from './screens/StatusPage.svelte';
  import Climate from './screens/Climate.svelte';
  import Security from './screens/Security.svelte';
  import FloorPlan from './screens/FloorPlan.svelte';
  import RoomsHome from './screens/RoomsHome.svelte';
  import { store } from './lib/store.svelte';
  import { ui } from './lib/ui.svelte';
  import { usesBottomNav } from './lib/formfactor';
  import { idlePanelContent, planSidePanels } from './lib/layout';
  import { activePlayer, roomMedia, roomThermostats, roomLights, roomScenes } from './lib/model';

  const route = $derived(store.route);
  const np = $derived(store.data.players.find((x) => x.online && x.state !== 'stopped' && x.artUrl) ?? store.data.players.find((x) => x.online && x.artUrl));
  const home = $derived(route.page === 'home' || route.page === 'room' || route.page === 'floorplan');
  const bn = $derived(usesBottomNav(ui.form));
  const plan = $derived(home && ui.homeView === 'plan');

  // Top bar / Bottom bar layouts: navigation in a bar, room controls and weather / media in side panels next to the plan.
  const bars = $derived(!bn && ui.barLayout);
  let rowW = $state(1200);
  const d = $derived(store.data);
  const roomId = $derived(ui.selectedRoom !== null && d.rooms.some((r) => r.id === ui.selectedRoom) ? ui.selectedRoom : null);
  const idle = $derived(idlePanelContent(ui.tablet.sidePanel, { weather: d.weather.length > 0, playing: d.players.some((p) => p.online && p.state === 'playing'), player: !!activePlayer(d.players) }));
  const panels = $derived(planSidePanels({
    width: rowW, roomSelected: roomId !== null, idle, collapsed: ui.panelCollapsed,
    roomHasLeft: roomId !== null && (roomThermostats(d, roomId).length > 0 || roomMedia(d, roomId).length > 0),
    roomHasRight: roomId !== null && (roomLights(d, roomId).length > 0 || roomScenes(d, roomId).length > 0),
  }));
  const panelAvailable = $derived(bars && plan && (roomId !== null || idle !== 'none'));

  // A #/room/<id> link opens that room's popup over the plan (or selects the room in the bar layouts); closing it goes back to #/home.
  ui.onclose = () => { if (store.route.page === 'room') store.go({ page: 'home' }); };
  $effect(() => {
    if (route.page !== 'room' || route.roomId === undefined) return;
    const id = route.roomId;
    if (untrack(() => ui.barLayout)) { untrack(() => ui.selectRoom(id)); store.go({ page: 'home' }); } else ui.open({ t: 'room', roomId: id });
  });
  // leaving a page with a popup open closes it
  $effect(() => { void route.page; if (route.page !== 'room') untrack(() => ui.close()); });
</script>

{#snippet pages()}
      {#if plan}<FloorPlan />
      {:else if home}<RoomsHome />
      {:else if route.page === 'devices'}<Devices />
      {:else if route.page === 'media'}<MediaPage />
      {:else if route.page === 'climate'}<Climate />
      {:else if route.page === 'security'}<Security />
      {:else}<StatusPage />{/if}
{/snippet}

<div class="app" class:bn class:bars>
  {#if route.page === 'media' && np}<div class="amb" style="background-image: url({store.artSrc(np.artUrl)})" aria-hidden="true"></div>{/if}
  {#if !bn && !bars}<Sidebar />{/if}
  <div class="main">
    {#if bn}<PhoneBar />{:else if bars}{#if ui.layout === 'top'}<TabletBar pos="top" />{/if}{:else}<EdgeButtons />{/if}
    {#if !store.online}
      <div class="banner">Waiting for the host. Controls are paused until it is back.</div>
    {/if}
    {#if bars}
      <div class="stage-row" bind:clientWidth={rowW}>
        {#if panelAvailable}<SidePanel slot={panels.left} {roomId} {idle} />{/if}
        <main class="content" class:bleed={plan} class:fit={route.page === 'media'}>
          {@render pages()}
        </main>
        {#if panelAvailable}<SidePanel slot={panels.right} {roomId} {idle} />{/if}
        {#if panelAvailable && ui.panelCollapsed}<button class="sp-handle" aria-label="Show the side panel" data-testid="panel-handle" onclick={() => (ui.panelCollapsed = false)}><Icon name="chevron" /></button>{/if}
      </div>
      {#if ui.layout === 'bottom'}<TabletBar pos="bottom" />{/if}
    {:else}
      <main class="content" class:bleed={plan} class:fit={route.page === 'media'}>
        {@render pages()}
      </main>
    {/if}
  </div>
  {#if bn}<BottomNav />{/if}
  <PopupHost />
</div>
