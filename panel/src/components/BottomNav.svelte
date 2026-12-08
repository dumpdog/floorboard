<script lang="ts">
  // Bottom navigation bar for phones and foldables: icon + label, >= 48 px targets, safe-area padding. "More" appears only past five pages.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { securityLevel } from '../lib/security';
  import { bottomItems, navItems } from '../lib/nav';

  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const split = $derived(bottomItems(navItems(d)));
  const secLevel = $derived(securityLevel(d.alarms));
  let more = $state(false);
  const moreActive = $derived(split.more.some((i) => i.page === active));
  function go(page: string) { more = false; store.go({ page: page as 'home' }); }
</script>
<nav class="bnav glass" aria-label="Pages">
  {#each split.shown as it (it.page)}
    <button class="bi" class:active={active === it.page} aria-current={active === it.page ? 'page' : undefined} onclick={() => go(it.page)}>
      <span class="ic"><Icon name={it.icon} />{#if it.page === 'security' && secLevel !== 'none'}<i class="secdot {secLevel}" data-testid="security-dot" aria-label="Alarm {secLevel === 'triggered' ? 'triggered' : secLevel === 'armed' ? 'armed' : 'changing'}"></i>{/if}</span>
      <span class="bl">{it.label}</span>
    </button>
  {/each}
  {#if split.more.length > 0}
    <button class="bi" class:active={moreActive} aria-expanded={more} aria-haspopup="menu" onclick={() => (more = !more)}><span class="ic"><Icon name="list" /></span><span class="bl">More</span></button>
    {#if more}
      <div class="morelist glass" role="menu">
        {#each split.more as it (it.page)}<button class="mi" role="menuitem" onclick={() => go(it.page)}><Icon name={it.icon} />{it.label}</button>{/each}
      </div>
    {/if}
  {/if}
</nav>
<style>
  .bnav { position: absolute; left: 8px; right: 8px; bottom: calc(env(safe-area-inset-bottom, 0px) + 8px); z-index: 30; display: flex; gap: 2px; padding: 4px; border-radius: 30px; }
  .bi { position: relative; flex: 1 1 0; min-width: 0; min-height: 56px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px; border: 0; border-radius: 26px; background: none; color: var(--muted); cursor: pointer; padding: 0 2px; transition: transform .22s var(--spring), background-color .2s; }
  .bi:active { background: var(--glass-2); transform: scale(.96); }
  .bi.active { color: var(--ink); background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge), 0 6px 16px rgba(0,0,0,.18); }
  .bi.active .ic { color: var(--accent-hover); }
  .ic { position: relative; display: grid; place-items: center; }
  .bl { font-size: 12px; line-height: 1.1; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .bi.active .bl { font-weight: 600; }
  .secdot { position: absolute; top: -2px; right: -5px; }
  .morelist { position: absolute; right: 4px; bottom: calc(100% + 8px); display: flex; flex-direction: column; padding: 6px; border-radius: 22px; min-width: 180px; }
  .mi { display: flex; align-items: center; gap: 12px; min-height: 48px; padding: 0 16px; border: 0; border-radius: 18px; background: none; color: var(--ink); font-size: 16px; cursor: pointer; }
  .mi:active { background: var(--glass-2); }
  @media (orientation: landscape) and (max-height: 520px) { .bi { min-height: 48px; flex-direction: row; gap: 8px; justify-content: center; } .bl { font-size: 14px; } .bnav { bottom: calc(env(safe-area-inset-bottom, 0px) + 4px); } }
</style>
