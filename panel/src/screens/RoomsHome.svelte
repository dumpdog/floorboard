<script lang="ts">
  // Home as a list of rooms (phones): what is playing, the room last controlled, favourites, then one card per room with the lights that are on, the temperature and what is playing; the weather is one line at the end.
  import Icon from '../components/Icon.svelte';
  import WeatherIcon from '../components/WeatherIcon.svelte';
  import NowPlayingCard from '../components/NowPlayingCard.svelte';
  import RoomFocus from '../components/RoomFocus.svelte';
  import FavouritesRow from '../components/FavouritesRow.svelte';
  import GroupNote from '../components/GroupNote.svelte';
  import HouseBar from '../components/HouseBar.svelte';
  import { onMount, untrack } from 'svelte';
  import { store } from '../lib/store.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import { matchAll } from '../lib/floorplan/match';
  import { groupRoomsByFloor } from '../lib/floorplan/floors';
  import { ui } from '../lib/ui.svelte';
  import { activePlayers, fanStateText, focusRoom, fmtTemp, lightsOn, roomFans, roomLocks, roomMedia, roomNowPlaying, roomScenes, roomThermostats } from '../lib/model';

  import { lockIcon, lockSummary, locksTone, lockTone } from '../lib/locks';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, fmtDeg, fmtWeatherTemp, iconAt, pickWeather } from '../lib/weather';

  const d = $derived(store.data);
  const rooms = $derived(d.rooms.map((r) => {
    const l = lightsOn(d, r.id), t = roomThermostats(d, r.id).filter((x) => x.currentTemp !== null);
    const fans = roomFans(d, r.id), fansOn = fans.filter((x) => x.online && x.on);
    const fanSummary = fansOn.length === 0 ? '' : fansOn.length === 1 ? fanStateText(fansOn[0]) : fansOn.length + ' fans on';
    return { r, ...l, fanSummary, thermo: t[0], np: roomNowPlaying(d, r.id), media: roomMedia(d, r.id).length, n: l.total + fans.length + roomLocks(d, r.id).length + roomThermostats(d, r.id).length + roomMedia(d, r.id).length + roomScenes(d, r.id).length };
  }).filter((x) => x.n > 0));
  // with more than one floor the cards sit under floor headings (highest level first, rooms that are not on the plan under Other)
  const groups = $derived(groupRoomsByFloor(rooms, floorplan.doc, floorplan.doc ? matchAll(floorplan.doc, d).rooms : []));
  // The focus room changes when Home opens or a popup closes, not while a finger is on the page: the cards below must not move under it.
  let focus = $state<number | null>(null);
  $effect(() => { if (d.loaded && ui.popup === null) focus = untrack(() => focusRoom(store.data, store.lastRoom)); });
  const w = $derived(pickWeather(d.weather, weatherOptions.prefs));
  const locksWorst = $derived(locksTone(d.locks));
  const worstLock = $derived(d.locks.find((l) => lockTone(l) === locksWorst));   // its icon stands for the line
  onMount(() => { void floorplan.load(); });
</script>

<div class="rh">
  <HouseBar />
  {#each activePlayers(d.players) as p (p.id)}<NowPlayingCard player={p} compact />{/each}
  {#if focus !== null}{@const id = focus}<RoomFocus roomId={id} last={id === store.lastRoom} onopen={() => ui.open({ t: 'room', roomId: id })} />{/if}
  {#if worstLock}
    <button class="wl lks {locksWorst}" data-testid="lock-line" onclick={() => store.go({ page: 'security' })}>
      <Icon name={lockIcon(worstLock)} size="sm" /><span class="sr-only">Locks: </span><span class="lt">{lockSummary(d.locks)}</span><Icon name="chevron" size="sm" />
    </button>
  {/if}
  <FavouritesRow wrap />
  {#if !d.loaded}
    <div class="card empty">Loading the house from the host...</div>
  {:else if rooms.length === 0}
    <div class="card empty">Nothing in the home system yet.</div>
  {:else}
    {#each groups as g (g.id)}
    {#if g.name}
      {@const scope = { roomIds: g.items.map((x) => x.r.id) }}
      <div class="fr">
        <h2 class="fh" data-testid="floor-heading">{g.name}</h2>
        {#if g.items.some((x) => x.on > 0)}
          <button class="chip foff" data-testid="floor-off" aria-label="Lights off, {g.name}" disabled={!store.online || store.group?.busy} onclick={() => store.runGroup('lightsOff', scope)}><Icon name="bulb" size="sm" />Lights off</button>
        {/if}
      </div>
      <GroupNote {scope} />
    {/if}
    <div class="rooms" data-testid="rooms">
      {#each g.items as x (x.r.id)}
        <div class="rc" class:lit={x.on > 0} data-testid="room-card">
          <button class="open" onclick={() => ui.open({ t: 'room', roomId: x.r.id })}>
            <span class="nm" title={x.r.name}>{x.r.name}</span>
            <span class="meta">
              {#if x.total > 0}<span class="m" class:on={x.on > 0}><Icon name="bulb" size="sm" />{x.on > 0 ? x.on + ' of ' + x.total + ' on' : 'Lights off'}</span>{/if}
              {#if x.fanSummary}<span class="m"><Icon name="fan" size="sm" /><span class="sr-only">Fan </span>{x.fanSummary}</span>{/if}
              {#if x.media > 0 && !x.np}<span class="m"><Icon name="speaker" size="sm" />Media off</span>{/if}
              {#if x.thermo}<span class="m"><Icon name="thermo" size="sm" />{fmtTemp(x.thermo.currentTemp, x.thermo.units)}</span>{/if}
            </span>
            {#if x.np}<span class="np"><Icon name="media" size="sm" /><span class="npt">{x.np.title}{#if x.np.subtitle && x.np.subtitle !== x.np.title}<i> · {x.np.subtitle}</i>{/if}</span></span>{/if}
            <span class="sr-only">Open room</span>
          </button>
          {#if x.on > 0}
            <button class="off" aria-label="Turn off all lights in {x.r.name}" disabled={!store.online} onclick={() => store.roomLightsOff(x.r.id)}><Icon name="power" size="sm" /></button>
          {/if}
        </div>
      {/each}
    </div>
    {/each}
  {/if}
  {#if w}
    <button class="wl" data-testid="weather-line" onclick={() => ui.open({ t: 'weather' })}>
      <span class="sr-only">Weather</span><WeatherIcon name={iconAt(w.condition, null, new Date(store.tick).getHours())} size="sm" /><b>{fmtWeatherTemp(w.temperature, w.unit, 0)}</b><span>{conditionLabel(w.condition)}</span>
      {#if w.daily[0]}<span class="hl">{fmtDeg(w.daily[0].high)} / {fmtDeg(w.daily[0].low)}</span>{/if}
    </button>
  {/if}
</div>

<style>
  .wl { flex: none; min-height: 48px; display: flex; align-items: center; gap: 10px; padding: 0 16px; border: 0; border-radius: 24px; background: var(--glass-1); color: var(--ink); font: inherit; font-size: 15px; cursor: pointer; }
  .wl b { font-weight: 500; } .wl span { color: var(--muted); } .wl .hl { margin-left: auto; }
  .wl.lks { color: var(--muted); text-align: left; } .wl .lt { color: var(--ink); min-width: 0; margin-right: auto; }
  .wl.lks.ok { color: var(--ok); } .wl.lks.warn { color: var(--warn); } .wl.lks.bad { color: var(--danger); background: var(--danger-soft); }
  .rh { display: flex; flex-direction: column; gap: var(--s4); }
  .fr { display: flex; align-items: center; justify-content: space-between; gap: var(--s3); min-height: 44px; margin: 0 4px calc(var(--s3) * -1 + 4px); }
  .foff { flex: none; font-size: 14px; padding: 0 14px; }
  .fh { margin: 0; font-size: 14px; font-weight: 600; letter-spacing: .02em; color: var(--muted); }
  .rooms { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 170px), 1fr)); gap: var(--s3); }
  .rc { position: relative; border-radius: 24px; background: var(--glass-sheen), var(--glass-1); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .rc.lit { background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge), 0 0 22px -6px var(--lightglow); }
  .open { width: 100%; min-height: 108px; display: flex; flex-direction: column; align-items: flex-start; gap: 6px; padding: 14px 52px 12px 16px; border: 0; border-radius: 24px; background: none; color: var(--ink); text-align: left; cursor: pointer; transition: transform .2s var(--spring); }
  .open:active { transform: scale(.97); }
  .nm { font-size: 18px; font-weight: 500; line-height: 1.2; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .meta { display: flex; flex-wrap: wrap; gap: 4px 12px; color: var(--muted); font-size: 14px; }
  .m { display: inline-flex; align-items: center; gap: 5px; white-space: nowrap; }
  .m.on { color: var(--lightglow); }
  .np { display: flex; align-items: center; gap: 6px; max-width: 100%; color: var(--ink); font-size: 13px; margin-top: auto; }
  .np :global(.icon) { color: var(--accent-hover); }
  .npt { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .npt i { font-style: normal; color: var(--muted); }
  .off { position: absolute; top: 4px; right: 4px; width: 48px; height: 48px; border-radius: 50%; border: 0; display: grid; place-items: center; padding: 0; cursor: pointer; color: var(--ink); background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .off:active { transform: scale(.92); }
  .off:disabled { opacity: .4; }
</style>
