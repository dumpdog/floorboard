<script lang="ts">
  import Icon from './Icon.svelte';
  import Dial from './Dial.svelte';
  import CoverTile from './CoverTile.svelte';
  import FanControl from './FanControl.svelte';
  import LockTile from './LockTile.svelte';
  import GroupNote from './GroupNote.svelte';
  import SwitchTile from './SwitchTile.svelte';
  import SceneChip from './SceneChip.svelte';
  import MediaRoomCard from './MediaRoomCard.svelte';
  import LightPill from '../popups/LightPill.svelte';
  import { store } from '../lib/store.svelte';
  import { isGuardedCover } from '../lib/covers';
  import { untrack } from 'svelte';
  import { avChoices, isAvRoom, preferredMedia, roomCovers, roomFans, roomInUse, roomLights, roomLocks, roomMedia, roomScenes, roomSwitches, roomThermostats, showAvChooser } from '../lib/model';
  // The controls of one room: media first, then light sliders and scenes, then the thermostat. Wide popups put media in a left column; the tablet side panels show one or both parts.
  let { roomId, part = 'all', stacked = false }: { roomId: number; part?: 'all' | 'left' | 'right'; stacked?: boolean } = $props();
  const d = $derived(store.data);
  const lights = $derived(roomLights(d, roomId));
  const live = $derived(lights.filter((l) => l.online));
  const lit = $derived(live.filter((l) => l.on).length);
  const all = (action: 'lightsOn' | 'lightsOff') => store.runGroup(action, { roomIds: [roomId] });
  const fans = $derived(roomFans(d, roomId));
  const switches = $derived(roomSwitches(d, roomId));
  const locks = $derived(roomLocks(d, roomId));
  const covers = $derived(roomCovers(d, roomId));
  const shades = $derived(covers.filter((c) => !isGuardedCover(c)));   // "All shades" never moves a garage door or gate
  const allShades = (open: boolean) => { for (const c of shades) if (c.online && (open ? c.canOpen : c.canClose)) void (open ? store.openCover(c.id) : store.closeCover(c.id)); };
  const scenes = $derived(roomScenes(d, roomId));
  const media = $derived(roomMedia(d, roomId));
  const thermos = $derived(roomThermostats(d, roomId));
  // Several media devices: one card at a time. The choice is made on entering the room (and when its devices change), not on every playback change; a tap overrides it.
  const mediaIds = $derived(media.map((m) => m.id).join());
  let msel = $derived.by(() => { const r = roomId; void mediaIds; return untrack(() => preferredMedia(d, r)); });
  // Audio+video room (a TV and a speaker) with nothing playing: Watch / Listen instead of a card. A pick (button or tab) shows that device until the room is left.
  let picked = $derived.by(() => { void roomId; return null as number | null; });
  const av = $derived(isAvRoom(d, roomId));
  const chooser = $derived(showAvChooser(d, roomId, picked));
  const choices = $derived(avChoices(d, roomId));
  // the room went quiet (everything switched off or stopped): back to Watch / Listen, not a switched off card. A TV that is on stays (its remote).
  const inUse = $derived(roomInUse(d, roomId));
  let wasInUse = false, wasRoom: number | null = null;
  $effect(() => {
    const u = inUse, r = roomId;
    if (wasRoom === r && wasInUse && !u) untrack(() => { const p = media.find((x) => x.id === picked); if (!(p?.deviceClass === 'tv' && p.power === 'on')) picked = null; });
    wasInUse = u; wasRoom = r;
  });
  let wasChooser = false;
  $effect(() => {   // playback started on its own: open on the device that plays
    const c = chooser;
    if (wasChooser && !c && untrack(() => picked) === null) msel = untrack(() => preferredMedia(d, roomId));
    wasChooser = c;
  });
  function watch() {
    const tv = choices.watch; if (!tv) return;
    picked = msel = tv.id;
    if (tv.power !== 'on' && tv.canPower !== false) store.mediaPower(tv.id, true);
  }
  function listen() { const sp = choices.listen; if (sp) picked = msel = sp.id; }
  const pick = (id: number) => { picked = msel = id; };
  const selectedMedia = $derived(media.find((m) => m.id === msel) ?? media[0]);
  let tsel = $state(0);
  const thermo = $derived(thermos[Math.min(tsel, thermos.length - 1)]);
  // Order of priority: media, then lights and scenes, then climate. In the split tablet layout climate sits under media on the left panel.
  const hasRight = $derived(lights.length > 0 || fans.length > 0 || switches.length > 0 || locks.length > 0 || covers.length > 0 || scenes.length > 0);
  const showLeft = $derived(part !== 'right' && (media.length > 0 || (part === 'left' && thermos.length > 0)));
  const showRight = $derived(part !== 'left' && (hasRight || (part === 'all' && thermos.length > 0)));
  const empty = $derived(!hasRight && media.length === 0 && thermos.length === 0);
</script>
{#snippet climate()}
  <div class="climate">
    {#if thermos.length > 1}
      <div class="seg tsel" role="group" aria-label="Thermostat">{#each thermos as t, i (t.id)}<button class="chip" aria-pressed={thermo?.id === t.id} class:active={thermo?.id === t.id} onclick={() => (tsel = i)}>{t.name}</button>{/each}</div>
    {/if}
    {#if thermo}{#key thermo.id}<Dial t={thermo} compact />{/key}{/if}
  </div>
{/snippet}
<div class="rp" class:two={showLeft && showRight} class:stacked>
  {#if showLeft}
    <div class="left">
      {#if chooser}
        <div class="choose" data-testid="av-chooser" role="group" aria-label="Watch or listen">
          <button class="big" data-testid="choose-watch" disabled={!store.online || !choices.watch} onclick={watch}><Icon name="tv" /><span class="bt">Watch</span><span class="bh">{choices.watch?.name ?? 'TV'}</span></button>
          <button class="big" data-testid="choose-listen" disabled={!store.online || !choices.listen} onclick={listen}><Icon name="speaker" /><span class="bt">Listen</span><span class="bh">{choices.listen?.name ?? 'Speaker'}</span></button>
        </div>
      {:else if selectedMedia}{#key selectedMedia.id}<MediaRoomCard m={selectedMedia} />{/key}{/if}
      {#if media.length > 1}
        <div class="seg msel" role="group" aria-label="Media device">
          {#if av && !chooser && !roomInUse(d, roomId)}<button class="chip" data-testid="av-back" aria-label="Back to Watch or Listen" onclick={() => (picked = null)}><Icon name="back" size="sm" />Watch / Listen</button>{/if}
          {#each media as m (m.id)}<button class="chip" aria-pressed={!chooser && selectedMedia.id === m.id} class:active={!chooser && selectedMedia.id === m.id} onclick={() => pick(m.id)}><Icon name={m.deviceClass === 'tv' ? 'tv' : 'speaker'} size="sm" />{m.name}</button>{/each}</div>
      {/if}
      {#if part === 'left' && thermos.length > 0}{@render climate()}{/if}
    </div>
  {/if}
  {#if showRight}
    <div class="right">
      {#if lights.length > 1}
        <div class="allrow" role="group" aria-label="All lights" data-testid="room-all-lights">
          <span class="alln">{lit > 0 ? lit + ' of ' + lights.length + ' on' : 'Lights off'}</span>
          <button class="chip" disabled={!store.online || store.group?.busy || lit === live.length} onclick={() => all('lightsOn')}>All on</button>
          <button class="chip" disabled={!store.online || store.group?.busy || lit === 0} onclick={() => all('lightsOff')}>All off</button>
        </div>
        <GroupNote scope={{ roomIds: [roomId] }} />
      {/if}
      {#if lights.length > 0}<div class="lights">{#each lights as l (l.id)}<LightPill {l} />{/each}</div>{/if}
      {#if fans.length > 0}<div class="fans">{#each fans as f (f.id)}<FanControl fan={f} />{/each}</div>{/if}
      {#if switches.length > 0}<div class="switches" role="group" aria-label="Switches" data-testid="room-switches">{#each switches as w (w.id)}<SwitchTile sw={w} />{/each}</div>{/if}
      {#if locks.length > 0}<div class="locks">{#each locks as l (l.id)}<LockTile lock={l} />{/each}</div>{/if}
      {#if covers.length > 0}
        <div class="covers">
          {#if shades.length >= 2}
            <div class="allsh" role="group" aria-label="All shades" data-testid="all-shades"><span>All shades</span>
              <button class="chip" disabled={!store.online} onclick={() => allShades(true)}>Open</button>
              <button class="chip" disabled={!store.online} onclick={() => allShades(false)}>Close</button></div>
          {/if}
          <div class="ctiles">{#each covers as c (c.id)}<CoverTile cover={c} />{/each}</div>
        </div>
      {/if}
      {#if scenes.length > 0}
        <div class="seg scenes">{#each scenes as s (s.id)}<SceneChip {s} />{/each}</div>
      {/if}
      {#if part === 'all' && thermos.length > 0}{@render climate()}{/if}
    </div>
  {/if}
  {#if empty && part !== 'left'}<div class="empty">Nothing to control in this room yet.</div>{/if}
</div>
<style>
  .rp { display: flex; flex-wrap: wrap; gap: var(--s6); align-items: flex-start; justify-content: center; min-width: 0; max-width: 100%; }
  .left { flex: 1 1 0; min-width: min(300px, 100%); max-width: 100%; display: flex; flex-direction: column; gap: var(--s3); align-items: center; }
  .left :global(.mcard) { align-self: stretch; }
  .choose { align-self: stretch; display: grid; grid-template-columns: 1fr 1fr; gap: var(--s3); }
  .big { min-height: 132px; min-width: 0; border: 0; border-radius: var(--r-card); background: var(--info-soft); box-shadow: inset 0 0 0 1px var(--glass-edge); color: var(--ink); cursor: pointer; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: var(--s2); padding: var(--s4); transition: transform .2s var(--spring), background-color .15s; }
  .big:active { background: var(--btn-press); transform: scale(.97); }
  .big:disabled { color: var(--disabled-fg); cursor: default; }
  .big :global(.icon) { width: 34px; height: 34px; }
  .bt { font-size: 20px; font-weight: 500; }
  .bh { color: var(--muted); font-size: 14px; max-width: 100%; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .tsel, .msel { justify-content: center; max-width: 100%; }
  .right { flex: 1 1 0; min-width: min(320px, 100%); display: flex; flex-direction: column; gap: var(--s4); max-width: min(520px, 100%); }
  .rp.two .right { flex-basis: auto; width: 380px; }   /* a popup shrinks to its content: keep room for the light cards beside the media */
  .climate { display: flex; flex-direction: column; gap: var(--s3); align-items: center; min-width: 0; }
  .rp:not(.two) .left, .rp:not(.two) .right { min-width: min(440px, 100%); }
  .lights { display: flex; flex-direction: column; gap: var(--s2); align-items: stretch; width: 100%; }
  .allrow { display: flex; align-items: center; gap: var(--s2); }
  .alln { flex: 1; min-width: 0; color: var(--muted); font-size: 14px; }
  .fans { display: flex; flex-direction: column; gap: var(--s3); min-width: min(300px, 100%); }
  .locks, .switches { display: flex; flex-direction: column; gap: var(--s2); width: 100%; }
  .covers { display: flex; flex-direction: column; gap: var(--s2); }
  .allsh { display: flex; align-items: center; gap: var(--s2); min-height: 44px; }
  .allsh span { flex: 1; min-width: 0; font-size: 15px; }
  .ctiles { display: flex; flex-wrap: wrap; gap: 8px; }
  .scenes { justify-content: center; }
  /* narrow screens: the columns go under each other and never wider than the screen */
  @media (max-width: 680px) {
    .rp .left, .rp .right, .rp:not(.two) .left, .rp:not(.two) .right { flex: 1 1 100%; min-width: 0; width: 100%; max-width: 100%; }
  }
  /* in a narrow side panel everything is one column */
  .rp.stacked { flex-direction: column; flex-wrap: nowrap; align-items: stretch; gap: var(--s4); }
  .rp.stacked .left, .rp.stacked .right { min-width: 0; max-width: 100%; width: 100%; flex: none; }
  .rp.stacked .scenes { justify-content: flex-start; }
  /* the phone popup is one column too, but has the whole width: centred */
  :global(.popup) .rp.stacked .scenes { justify-content: center; }
</style>
