<script lang="ts">
  import { untrack } from 'svelte';
  import Sidebar from './components/Sidebar.svelte';
  import EdgeButtons from './components/EdgeButtons.svelte';
  import PopupHost from './popups/PopupHost.svelte';
  import Devices from './screens/Devices.svelte';
  import MediaPage from './screens/MediaPage.svelte';
  import StatusPage from './screens/StatusPage.svelte';
  import Climate from './screens/Climate.svelte';
  import Security from './screens/Security.svelte';
  import FloorPlan from './screens/FloorPlan.svelte';
  import { store } from './lib/store.svelte';
  import { ui } from './lib/ui.svelte';

  const route = $derived(store.route);
  const np = $derived(store.data.players.find((x) => x.online && x.state !== 'stopped' && x.artUrl) ?? store.data.players.find((x) => x.online && x.artUrl));
  const plan = $derived(route.page === 'home' || route.page === 'room' || route.page === 'floorplan');

  // A #/room/<id> link opens that room's popup over the plan; closing it goes back to #/home.
  ui.onclose = () => { if (store.route.page === 'room') store.go({ page: 'home' }); };
  $effect(() => { if (route.page === 'room' && route.roomId !== undefined) ui.open({ t: 'room', roomId: route.roomId }); });
  // leaving a page with a popup open closes it
  $effect(() => { void route.page; if (route.page !== 'room') untrack(() => ui.close()); });
</script>

<div class="app">
  {#if route.page === 'media' && np}<div class="amb" style="background-image: url({store.artSrc(np.artUrl)})" aria-hidden="true"></div>{/if}
  <Sidebar />
  <div class="main">
    <EdgeButtons />
    {#if !store.online}
      <div class="banner">Waiting for the host. Controls are paused until it is back.</div>
    {/if}
    <main class="content" class:bleed={plan} class:fit={route.page === 'media'}>
      {#if plan}<FloorPlan />
      {:else if route.page === 'devices'}<Devices />
      {:else if route.page === 'media'}<MediaPage />
      {:else if route.page === 'climate'}<Climate />
      {:else if route.page === 'security'}<Security />
      {:else}<StatusPage />{/if}
    </main>
  </div>
  <PopupHost />
</div>
