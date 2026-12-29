<script lang="ts">
  import { tick } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import RoomPopup from './RoomPopup.svelte';
  import LightPopup from './LightPopup.svelte';
  import ThermoPopup from './ThermoPopup.svelte';
  import FanPopup from './FanPopup.svelte';
  import LockPopup from './LockPopup.svelte';
  import CoverPopup from './CoverPopup.svelte';
  import MediaPopup from './MediaPopup.svelte';
  import ScenesPopup from './ScenesPopup.svelte';
  import AlbumsPopup from './AlbumsPopup.svelte';
  import ZonesPopup from './ZonesPopup.svelte';
  import PlayerAudioSheet from '../components/PlayerAudioSheet.svelte';
  import KeypadPopup from './KeypadPopup.svelte';
  import CameraPopup from './CameraPopup.svelte';
  import WeatherCard from '../components/WeatherCard.svelte';
  import FavouritesEditor from '../components/FavouritesEditor.svelte';

  const p = $derived(ui.popup);
  const d = $derived(store.data);
  const title = $derived(
    !p ? '' : p.t === 'room' ? (d.rooms.find((r) => r.id === p.roomId)?.name ?? 'Room')
    : p.t === 'light' ? (d.lights.find((l) => l.id === p.id)?.name ?? 'Light')
    : p.t === 'fan' ? (d.fans.find((f) => f.id === p.id)?.name ?? 'Fan')
    : p.t === 'lock' ? (d.locks.find((l) => l.id === p.id)?.name ?? 'Lock')
    : p.t === 'cover' ? (d.covers.find((c) => c.id === p.id)?.name ?? 'Shade')
    : p.t === 'thermostat' ? (d.thermostats.find((t) => t.id === p.id)?.name ?? 'Climate')
    : p.t === 'media' ? (d.media.find((m) => m.id === p.id)?.name ?? 'Media')
    : p.t === 'keypad' ? (d.alarms.find((a) => a.id === p.alarmId)?.name ?? 'Alarm')
    : p.t === 'camera' ? (d.cameras.find((c) => c.id === p.id)?.name ?? 'Camera')
    : p.t === 'sound' ? 'Sound · ' + (d.players.find((x) => x.id === p.player)?.name ?? 'Speaker')
    : p.t === 'weather' ? 'Weather'
    : p.t === 'favourites' ? 'Favourites'
    : p.t === 'scenes' ? 'Scenes and actions' : p.t === 'zones' ? 'Audio zones' : 'Library');

  // Modal behaviour: focus moves into the dialog, the rest of the shell is inert, Tab stays inside, and focus returns to the opener on close.
  let scrim = $state<HTMLDivElement>();
  let box = $state<HTMLDivElement>();
  const isOpen = $derived(ui.popup !== null);
  $effect(() => {
    if (!isOpen || !scrim) return;
    const node = scrim, parent = node.parentElement!;
    const opener = document.activeElement as HTMLElement | null;
    const inerted = new Set<Element>();
    const apply = () => { for (const c of parent.children) if (c !== node && !c.hasAttribute('inert')) { c.setAttribute('inert', ''); inerted.add(c); } };
    apply();
    const mo = new MutationObserver(apply);
    mo.observe(parent, { childList: true });
    return () => {
      mo.disconnect();
      for (const c of inerted) c.removeAttribute('inert');
      if (opener && opener !== document.body && opener.isConnected) opener.focus({ preventScroll: true });
    };
  });
  // on open, and when one popup replaces another and took the focused button with it
  $effect(() => {
    if (!ui.popup) return;
    void tick().then(() => { if (box && !box.contains(document.activeElement) && !document.activeElement?.closest('.layer')) box.focus({ preventScroll: true }); });
  });
  function key(e: KeyboardEvent) {
    if (e.key === 'Escape') { ui.close(); return; }
    if (e.key !== 'Tab' || !box || document.activeElement?.closest('.layer')) return;   // the mode menu handles its own Tab
    const f = [...box.querySelectorAll<HTMLElement>('a[href], button, input, select, textarea, [tabindex]')].filter((x) => x.tabIndex >= 0 && !x.matches(':disabled') && x.getClientRects().length > 0);
    const i = f.indexOf(document.activeElement as HTMLElement);
    if (e.shiftKey ? i <= 0 : i === -1 || i === f.length - 1) { e.preventDefault(); f[e.shiftKey ? f.length - 1 : 0]?.focus(); }
  }
</script>
<svelte:window onkeydown={key} />
{#if p}
  <div class="scrim" role="presentation" data-testid="scrim" bind:this={scrim} onpointerdown={(e) => { if (e.target === e.currentTarget) ui.close(); }}>
    <div class="popup" role="dialog" aria-modal="true" aria-label={title} tabindex="-1" bind:this={box}>
      <div class="popup-head"><button class="xbtn" aria-label="Close" onclick={() => ui.close()}><Icon name="close" /></button><h2>{title}</h2></div>
      {#if p.t === 'albums'}<AlbumsPopup player={p.player} />
      {:else}
        <div class="popup-body">
          {#if p.t === 'room'}<RoomPopup roomId={p.roomId} />
          {:else if p.t === 'light'}<LightPopup id={p.id} />
          {:else if p.t === 'fan'}<FanPopup id={p.id} lightId={p.lightId} />
          {:else if p.t === 'lock'}<LockPopup id={p.id} />
          {:else if p.t === 'cover'}<CoverPopup id={p.id} />
          {:else if p.t === 'thermostat'}<ThermoPopup id={p.id} />
          {:else if p.t === 'media'}<MediaPopup id={p.id} />
          {:else if p.t === 'keypad'}<KeypadPopup alarmId={p.alarmId} action={p.action} mode={p.mode} />
          {:else if p.t === 'camera'}<CameraPopup id={p.id} />
          {:else if p.t === 'weather'}<WeatherCard popup />
          {:else if p.t === 'favourites'}<FavouritesEditor />
          {:else if p.t === 'sound'}<PlayerAudioSheet player={p.player} />
          {:else if p.t === 'zones'}<ZonesPopup player={p.player} />
          {:else}<ScenesPopup />{/if}
        </div>
      {/if}
    </div>
  </div>
{/if}
