<script lang="ts">
  import { onDestroy } from 'svelte';
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { navItems, type NavPage } from '../lib/nav';
  import { securityLevel } from '../lib/security';
  import { createRailHold } from '../lib/rail';

  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const items = $derived(navItems(d));
  const secLevel = $derived(securityLevel(d.alarms));

  let popoutOpen = $state(false);
  const hold = createRailHold({
    onChange: (open) => { popoutOpen = open; },
  });

  onDestroy(() => hold.destroy());

  function onDown(page: NavPage, e: PointerEvent) {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    hold.down(page, e.clientX, e.clientY, e.pointerId);
  }

  function onMove(e: PointerEvent) {
    hold.move(e.clientX, e.clientY, e.pointerId);
  }

  function onUp(e: PointerEvent) {
    hold.up(e.pointerId);
  }

  function onCancel(e: PointerEvent) {
    hold.cancel(e.pointerId);
  }

  function onClick(page: NavPage) {
    if (!hold.shouldHandleClick()) return;
    store.go({ page });
  }

  function pick(page: NavPage) {
    store.go({ page });
    hold.close();
  }

  function onKey(e: KeyboardEvent) {
    if (popoutOpen && e.key === 'Escape') {
      e.preventDefault();
      hold.close();
    }
  }
</script>

<svelte:window onkeydown={onKey} onpointerup={onUp} onpointercancel={onCancel} />

<nav class="st-rail" aria-label="Navigation">
  {#each items as it (it.page)}
    <button
      class="st-rail-btn"
      class:active={active === it.page}
      data-testid="rail-item-{it.page}"
      aria-label={it.label}
      aria-current={active === it.page ? 'page' : undefined}
      title="{it.label} (hold for labels)"
      onpointerdown={(e) => onDown(it.page, e)}
      onpointermove={onMove}
      onpointerup={onUp}
      onpointercancel={onCancel}
      oncontextmenu={(e) => e.preventDefault()}
      onclick={() => onClick(it.page)}
    >
      <Icon name={it.icon} size="sm" />
      {#if it.page === 'security' && secLevel !== 'none'}
        <i class="secdot {secLevel}" data-testid="security-dot" aria-label="Alarm {secLevel === 'triggered' ? 'triggered' : secLevel === 'armed' ? 'armed' : 'changing'}"></i>
      {/if}
    </button>
  {/each}

  {#if popoutOpen}
    <div
      class="st-popout-backdrop"
      aria-hidden="true"
      onpointerdown={(e) => { e.preventDefault(); hold.close(); }}
      onclick={() => hold.close()}
    ></div>
    <div class="st-popout" role="menu" data-testid="rail-popout" aria-label="Pages">
      {#each items as it (it.page)}
        <button
          class="st-popout-item"
          role="menuitem"
          class:active={active === it.page}
          data-testid="rail-popout-{it.page}"
          aria-current={active === it.page ? 'page' : undefined}
          onclick={() => pick(it.page)}
        >
          <Icon name={it.icon} size="sm" />
          <span>{it.label}</span>
          {#if it.page === 'security' && secLevel !== 'none'}
            <i class="secdot {secLevel}" data-testid="security-dot" aria-label="Alarm {secLevel === 'triggered' ? 'triggered' : secLevel === 'armed' ? 'armed' : 'changing'}"></i>
          {/if}
        </button>
      {/each}
    </div>
  {/if}
</nav>
