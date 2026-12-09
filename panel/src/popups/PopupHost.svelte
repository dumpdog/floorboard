<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import RoomPopup from './RoomPopup.svelte';
  import LightPopup from './LightPopup.svelte';
  import ThermoPopup from './ThermoPopup.svelte';
  import MediaPopup from './MediaPopup.svelte';
  import ScenesPopup from './ScenesPopup.svelte';
  import AlbumsPopup from './AlbumsPopup.svelte';
  import ZonesPopup from './ZonesPopup.svelte';
  import KeypadPopup from './KeypadPopup.svelte';
  import CameraPopup from './CameraPopup.svelte';
  import WeatherCard from '../components/WeatherCard.svelte';
  import FavouritesEditor from '../components/FavouritesEditor.svelte';

  const p = $derived(ui.popup);
  const d = $derived(store.data);
  const title = $derived(
    !p ? '' : p.t === 'room' ? (d.rooms.find((r) => r.id === p.roomId)?.name ?? 'Room')
    : p.t === 'light' ? (d.lights.find((l) => l.id === p.id)?.name ?? 'Light')
    : p.t === 'thermostat' ? (d.thermostats.find((t) => t.id === p.id)?.name ?? 'Climate')
    : p.t === 'media' ? (d.media.find((m) => m.id === p.id)?.name ?? 'Media')
    : p.t === 'keypad' ? (d.alarms.find((a) => a.id === p.alarmId)?.name ?? 'Alarm')
    : p.t === 'camera' ? (d.cameras.find((c) => c.id === p.id)?.name ?? 'Camera')
    : p.t === 'weather' ? 'Weather'
    : p.t === 'favourites' ? 'Favourites'
    : p.t === 'scenes' ? 'Scenes and favourites' : p.t === 'zones' ? 'Audio zones' : 'Library');
  function key(e: KeyboardEvent) { if (e.key === 'Escape') ui.close(); }
</script>
<svelte:window onkeydown={key} />
{#if p}
  <div class="scrim" role="presentation" data-testid="scrim" onpointerdown={(e) => { if (e.target === e.currentTarget) ui.close(); }}>
    <div class="popup" role="dialog" aria-modal="true" aria-label={title}>
      <div class="popup-head"><button class="xbtn" aria-label="Close" onclick={() => ui.close()}><Icon name="close" /></button><h2>{title}</h2></div>
      {#if p.t === 'albums'}<AlbumsPopup player={p.player} />
      {:else}
        <div class="popup-body">
          {#if p.t === 'room'}<RoomPopup roomId={p.roomId} />
          {:else if p.t === 'light'}<LightPopup id={p.id} />
          {:else if p.t === 'thermostat'}<ThermoPopup id={p.id} />
          {:else if p.t === 'media'}<MediaPopup id={p.id} />
          {:else if p.t === 'keypad'}<KeypadPopup alarmId={p.alarmId} action={p.action} mode={p.mode} />
          {:else if p.t === 'camera'}<CameraPopup id={p.id} />
          {:else if p.t === 'weather'}<WeatherCard popup />
          {:else if p.t === 'favourites'}<FavouritesEditor />
          {:else if p.t === 'zones'}<ZonesPopup player={p.player} />
          {:else}<ScenesPopup />{/if}
        </div>
      {/if}
    </div>
  </div>
{/if}
