<script lang="ts">
  import { untrack } from 'svelte';
  import { fade } from 'svelte/transition';
  import Sidebar from './components/Sidebar.svelte';
  import BottomNav from './components/BottomNav.svelte';
  import PhoneBar from './components/PhoneBar.svelte';
  import EdgeButtons from './components/EdgeButtons.svelte';
  import TabletBar from './components/TabletBar.svelte';
  import SidePanel from './components/SidePanel.svelte';
  import StudioHeader from './components/StudioHeader.svelte';
  import StudioRail from './components/StudioRail.svelte';
  import StudioLeftPanel from './components/StudioLeftPanel.svelte';
  import Icon from './components/Icon.svelte';
  import PopupHost from './popups/PopupHost.svelte';
  import Devices from './screens/Devices.svelte';
  import MediaPage from './screens/MediaPage.svelte';
  import StatusPage from './screens/StatusPage.svelte';
  import Climate from './screens/Climate.svelte';
  import Security from './screens/Security.svelte';
  import FloorPlan from './screens/FloorPlan.svelte';
  import RoomsHome from './screens/RoomsHome.svelte';
  import FavouritesRow from './components/FavouritesRow.svelte';
  import WelcomeSetup from './components/WelcomeSetup.svelte';
  import WallScreensaver from './components/WallScreensaver.svelte';
  import { store } from './lib/store.svelte';
  import { ui } from './lib/ui.svelte';
  import { favourites } from './lib/favourites.svelte';
  import { wall } from './lib/wall.svelte';
  import { dimLevel, shouldBlockScreensaver } from './lib/wall-display';
  import { floorplan } from './lib/floorplan/floorplan.svelte';
  import { native, foldBox } from './lib/native.svelte';
  import { usesBottomNav } from './lib/formfactor';
  import { idlePanelContent, planSidePanels } from './lib/layout';
  import { activePlayer, focusRoom, roomMedia, roomThermostats, roomLights, roomScenes, roomFans, roomLocks, roomCovers } from './lib/model';

  const route = $derived(store.route);
  let dismissedSamplePreview = $state(false);
  const showWelcome = $derived(store.online && store.hostState !== null && !store.hostState.configured && !dismissedSamplePreview);
  const unconfigured = $derived(store.online && store.hostState !== null && !store.hostState.configured);
  let hideSampleBar = $state(false);
  const np = $derived(store.data.players.find((x) => x.online && x.state !== 'stopped' && x.artUrl) ?? store.data.players.find((x) => x.online && x.artUrl));
  const home = $derived(route.page === 'home' || route.page === 'room' || route.page === 'floorplan');
  const nav = $derived(native.nav);
  const fold = $derived(native.fold);
  const foldAxis = $derived(native.axis);
  const formBn = $derived(usesBottomNav(ui.form));
  /** Phone-style shell (header, content padding). Not with a fold in native bar mode: there the plan and a side panel fill the two pages. */
  const bn = $derived(formBn && !(nav && foldAxis));
  const plan = $derived(home && ui.homeView === 'plan');

  // Top bar / Bottom bar layouts: navigation in a bar, room controls and weather / media in side panels next to the plan.
  // In the app the tablet form and every active fold get the same arrangement without a bar (the app draws the tabs).
  const bars = $derived(nav ? (!formBn || foldAxis !== null) : (!bn && ui.barLayout));
  let rowW = $state(1200);
  const d = $derived(store.data);
  const roomId = $derived(ui.selectedRoom !== null && d.rooms.some((r) => r.id === ui.selectedRoom) ? ui.selectedRoom : null);
  const idle = $derived(idlePanelContent(ui.tablet.sidePanel, { weather: d.weather.length > 0, playing: d.players.some((p) => p.online && p.state === 'playing'), player: !!activePlayer(d.players), room: focusRoom(d, store.lastRoom) !== null }));
  const panels = $derived(planSidePanels({
    width: foldAxis ? 0 : rowW, roomSelected: roomId !== null, idle, collapsed: ui.panelCollapsed && foldAxis === null,
    roomHasLeft: roomId !== null && (roomThermostats(d, roomId).length > 0 || roomMedia(d, roomId).length > 0),
    roomHasRight: roomId !== null && (roomLights(d, roomId).length > 0 || roomFans(d, roomId).length > 0 || roomLocks(d, roomId).length > 0 || roomCovers(d, roomId).length > 0 || roomScenes(d, roomId).length > 0),
  }));
  // with a fold the second page always has something: the room, the weather or media, or a hint
  const panelAvailable = $derived(bars && plan && (foldAxis !== null || roomId !== null || idle !== 'none'));
  const folded = $derived(panelAvailable && foldAxis !== null);
  /** a slim favourites row over the plan where the tablet bar (which held them) is gone */
  const rightSlot = $derived(folded && panels.right === 'none' ? 'idle' as const : panels.right);
  const favRow = $derived(nav && bars && plan && !formBn && favourites.list.length > 0);

  // A #/room/<id> link opens that room's popup over the plan (or selects the room in the bar layouts / Studio shell); closing it goes back to #/home.
  ui.onclose = () => { if (store.route.page === 'room') store.go({ page: 'home' }); };
  $effect(() => {
    if (route.page !== 'room' || route.roomId === undefined) return;
    const id = route.roomId;
    if (untrack(() => ui.inlineRoom)) { untrack(() => ui.selectRoom(id)); store.go({ page: 'home' }); } else ui.open({ t: 'room', roomId: id });
  });
  // leaving a page with a popup open closes it
  $effect(() => { void route.page; if (route.page !== 'room') untrack(() => ui.close()); });

  // An open popup gets its own history entry (same URL), so Back closes it instead of leaving the page. A #/room/<id> link already has its hash.
  let pushed = false;
  const popupOpen = $derived(ui.popup !== null);
  $effect(() => {
    if (popupOpen) {
      if (!location.hash.startsWith('#/room/')) { if (!history.state?.fbPopup) history.pushState({ fbPopup: true }, ''); pushed = true; }
    } else if (pushed) { pushed = false; if (history.state?.fbPopup) history.back(); }
  });
  function onpopstate(e: PopStateEvent) {
    if (e.state?.fbPopup) { if (ui.popup === null) history.back(); }   // a left-over entry of a popup that is already closed
    else if (pushed) { pushed = false; ui.close(); }
  }

  // Wall display (per device, off by default): the idle timer, the clock screensaver and the night dim.
  const watching = $derived(wall.watching);
  $effect(() => {
    if (!watching) return;
    wall.noteInput();
    const note = () => wall.noteInput(), types = ['pointerdown', 'keydown', 'wheel', 'touchstart'], opts = { capture: true, passive: true };
    for (const t of types) window.addEventListener(t, note, opts);
    return () => { for (const t of types) window.removeEventListener(t, note, opts); };
  });
  $effect(() => { if (watching) { const t = store.tick; untrack(() => wall.step(t)); } });
  const asleep = $derived(wall.active && !wall.blocked);
  $effect(() => { if (wall.active && wall.blocked) untrack(() => wall.wake()); });
  // the iOS app's own tab bar and toolbar never reach the page as touches, only as a new page or popup
  $effect(() => { void store.route; void ui.popup; untrack(() => wall.wake()); });
  // the draft of an open floor plan edit is kept in the browser, so locking loses nothing
  $effect(() => { if (wall.locked && floorplan.editing) floorplan.editing = false; });
  const dim = $derived(shouldBlockScreensaver(store.data.alarms, null) ? 0 : dimLevel(wall.prefs, new Date(store.tick), asleep));

  // Glass pages without a visible title still get one heading for screen readers (the Studio header and the phone bar have their own).
  const PAGE_NAMES: Record<string, string> = { home: 'Home', room: 'Home', floorplan: 'Home', devices: 'Devices', media: 'Media', climate: 'Climate', security: 'Security', status: 'Status' };
  const needsH1 = $derived(home || (route.page === 'media' && !(bn && !nav)) || (bn && !!nav));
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

{#snippet sampleBar()}
  {#if unconfigured && dismissedSamplePreview && !hideSampleBar}
    <div class="banner sample" data-testid="sample-bar">
      <span class="grow">Sample preview.</span>
      {#if store.hostState?.adminEnabled}<a class="btn" href="/admin/#/setup">Finish setup</a>
      {:else}<button class="btn" onclick={() => (dismissedSamplePreview = false)}>Finish setup</button>{/if}
      <button class="xbtn" aria-label="Dismiss the sample preview notice" onclick={() => (hideSampleBar = true)}><Icon name="close" size="sm" /></button>
    </div>
  {/if}
{/snippet}

<svelte:window {onpopstate} />

{#if showWelcome}
  <WelcomeSetup
    adminEnabled={store.hostState?.adminEnabled ?? false}
    onPreviewSample={() => { dismissedSamplePreview = true; }}
  />
{:else if ui.studioShell}
  <div class="app studio-shell" class:native={nav}>
    <StudioHeader />
    {#if !store.online}
      <div class="banner" role="status">Waiting for the host. Controls are paused until it is back.</div>
    {/if}
    {@render sampleBar()}
    <div class="st-body">
      <StudioRail />
      <div class="st-stage" class:folded={plan && foldAxis !== null} use:foldBox={{ fold: plan && foldAxis !== null ? fold : null }}>
        {#if plan}<StudioLeftPanel {roomId} />{/if}
        <div class="st-main" class:is-plan={plan}>
          <main class="content" class:bleed={plan} class:fit={route.page === 'media'}>
            {@render pages()}
          </main>
        </div>
      </div>
    </div>
    <PopupHost />
  </div>
{:else}
  <div class="app" class:bn class:bars class:native={nav} class:foldv={foldAxis === 'vertical'} class:foldh={foldAxis === 'horizontal'}>
    {#if route.page === 'media' && np}<div class="amb" style="background-image: url({store.artSrc(np.artUrl)})" aria-hidden="true"></div>{/if}
    {#if !nav && !bn && !bars}<Sidebar />{/if}
    <div class="main">
      {#if nav}{#if formBn && home}<PhoneBar switchOnly />{/if}
      {:else if bn}<PhoneBar />{:else if bars}{#if ui.layout === 'top'}<TabletBar pos="top" />{/if}{:else}<EdgeButtons />{/if}
      {#if !store.online}
        <div class="banner" role="status">Waiting for the host. Controls are paused until it is back.</div>
      {/if}
      {@render sampleBar()}
      <!-- one structure for every layout, so rotating or folding never remounts the page -->
      <div class="stage-row" class:folded data-testid="stage" bind:clientWidth={rowW} use:foldBox={{ fold: folded ? fold : null }}>
        {#if panelAvailable && !folded}<SidePanel slot={panels.left} {roomId} {idle} />{/if}
        <main class="content" class:bleed={plan} class:fit={route.page === 'media'} class:hasfav={favRow} class:pull={nav && !plan && foldAxis !== 'horizontal'} class:pullt={!(formBn && home) && store.online}>
          {#if needsH1}<h1 class="sr-only">{PAGE_NAMES[route.page] ?? 'Home'}</h1>{/if}
          {#if favRow}<div class="favrow"><FavouritesRow /></div>{/if}
          {@render pages()}
        </main>
        {#if panelAvailable}<SidePanel slot={rightSlot} {roomId} {idle} fold={folded} />{/if}
        {#if panelAvailable && ui.panelCollapsed && !folded}<button class="sp-handle" aria-label="Show the side panel" data-testid="panel-handle" onclick={() => (ui.panelCollapsed = false)}><Icon name="chevron" /></button>{/if}
      </div>
      {#if bars && !nav && ui.layout === 'bottom'}<TabletBar pos="bottom" />{/if}
    </div>
    {#if bn && !nav}<BottomNav />{/if}
    <PopupHost />
  </div>
{/if}

{#if asleep}<WallScreensaver prefs={wall.prefs} onwake={() => wall.wake()} />{/if}
{#if dim > 0}<div class="night-dim" style="opacity: {dim}" aria-hidden="true" data-testid="night-dim" transition:fade={{ duration: ui.lowPower ? 0 : 1200 }}></div>{/if}

<style>
  /* above everything, the screensaver too; never takes a touch */
  .night-dim { position: fixed; inset: 0; z-index: 210; background: #000; pointer-events: none; transition: opacity 1.2s ease; }
</style>
