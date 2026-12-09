<script lang="ts">
  // Manage the favourite quick actions: the current list (reorder, remove) and everything that can be added (scenes, lights, room "all off", media rooms).
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { MAX_FAVOURITES, resolveFavourites, type Favourite } from '../lib/favourites';
  import { roomLights } from '../lib/model';
  const d = $derived(store.data);
  const cur = $derived(resolveFavourites(favourites.list, d));
  const full = $derived(favourites.list.length >= MAX_FAVOURITES);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
  type Group = { title: string; icon: string; items: { fav: Favourite; label: string }[] };
  const groups = $derived<Group[]>([
    { title: 'Scenes', icon: 'scene', items: d.scenes.map((s) => ({ fav: { k: 'scene' as const, id: s.id }, label: s.name })) },
    { title: 'Lights (tap toggles)', icon: 'bulb', items: d.lights.map((l) => ({ fav: { k: 'light' as const, id: l.id }, label: l.name })) },
    { title: 'All lights off in a room', icon: 'power', items: d.rooms.filter((r) => roomLights(d, r.id).length > 0).map((r) => ({ fav: { k: 'roomoff' as const, id: r.id }, label: r.name })) },
    { title: 'Media rooms (play / pause)', icon: 'speaker', items: d.media.map((m) => ({ fav: { k: 'media' as const, id: m.id }, label: m.name + (roomName(m.roomId) && !m.name.includes(roomName(m.roomId)) ? ' · ' + roomName(m.roomId) : '') })) },
  ].filter((g) => g.items.length > 0));
</script>
<div class="fe" data-testid="favourites-editor">
  <div class="cur">
    <div class="oh">Your favourites <span class="hint small">{favourites.list.length} of {MAX_FAVOURITES}</span></div>
    {#if cur.length === 0}<div class="hint small">None yet. Tap items below to add them; they show in the top or bottom bar of the tablet layouts and on the phone Home page.</div>{/if}
    {#each cur as f, i (f.fav.k + ':' + f.fav.id)}
      <div class="row">
        <Icon name={f.icon} size="sm" /><span class="nm">{f.label}</span>
        <button class="mb" aria-label="Move {f.label} earlier" disabled={i === 0} onclick={() => favourites.move(f.fav, -1)}><Icon name="chevron" size="sm" /></button>
        <button class="mb dn" aria-label="Move {f.label} later" disabled={i === cur.length - 1} onclick={() => favourites.move(f.fav, 1)}><Icon name="chevron" size="sm" /></button>
        <button class="mb" aria-label="Remove {f.label}" onclick={() => favourites.remove(f.fav)}><Icon name="close" size="sm" /></button>
      </div>
    {/each}
  </div>
  {#each groups as g (g.title)}
    <div class="grp">
      <div class="oh">{g.title}</div>
      <div class="seg">
        {#each g.items as it (it.fav.k + ':' + it.fav.id)}
          {@const on = favourites.has(it.fav)}
          <button class="chip" class:active={on} aria-pressed={on} disabled={!on && full} onclick={() => favourites.toggle(it.fav)}><Icon name={on ? 'check' : g.icon} size="sm" />{it.label}</button>
        {/each}
      </div>
    </div>
  {/each}
</div>
<style>
  .fe { display: flex; flex-direction: column; gap: var(--s4); min-width: 0; }
  .oh { font-size: 14px; color: var(--muted); margin-bottom: var(--s2); display: flex; gap: var(--s3); align-items: baseline; }
  .cur { display: flex; flex-direction: column; gap: 6px; }
  .row { display: flex; align-items: center; gap: var(--s2); min-height: 48px; padding: 0 6px 0 14px; border-radius: 24px; background: var(--glass-sheen), var(--glass-1); box-shadow: inset 0 0 0 1px var(--glass-edge); }
  .nm { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .mb { width: 40px; height: 40px; border: 0; border-radius: 50%; background: none; color: var(--ink); display: grid; place-items: center; cursor: pointer; padding: 0; }
  .mb:active { background: var(--btn-press); }
  .mb:disabled { opacity: .3; }
  .mb:nth-of-type(1) :global(.icon) { transform: rotate(-90deg); }
  .mb.dn :global(.icon) { transform: rotate(90deg); }
</style>
