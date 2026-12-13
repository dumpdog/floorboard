<script lang="ts">
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';

  let { isPlan }: { isPlan: boolean } = $props();

  const TITLES: Record<string, string> = {
    home: 'Home',
    room: 'Home',
    floorplan: 'Home',
    devices: 'Devices',
    media: 'Media',
    climate: 'Climate',
    security: 'Security',
    status: 'Status',
  };

  const title = $derived(TITLES[store.route.page] ?? 'Home');
  const now = $derived(new Date(store.tick));
  const hh = $derived(String(now.getHours()).padStart(2, '0'));
  const mm = $derived(String(now.getMinutes()).padStart(2, '0'));
  const status = $derived(store.route.page === 'status');

  function toggleEdit() {
    floorplan.editing = !floorplan.editing;
    ui.close();
  }
</script>

<header class="st-head" data-testid="studio-header">
  <div class="st-time" aria-label="Time" data-testid="studio-time">
    <span class="st-hr">{hh}</span><span class="st-colon">:</span><span class="st-min">{mm}</span>
  </div>
  <span class="st-head-sep" aria-hidden="true"></span>
  <h1 class="st-title">{title}</h1>
  <div class="st-actions" role="toolbar" aria-label="Quick actions">
    {#if isPlan}
      <button class="st-icon-btn" class:on={floorplan.editing} data-testid="studio-edit" aria-pressed={floorplan.editing} aria-label={floorplan.editing ? 'Done editing' : 'Edit floor plan'} title={floorplan.editing ? 'Done editing' : 'Edit floor plan'} onclick={toggleEdit}>
        <Icon name="edit" size="sm" />
      </button>
    {/if}
    <button class="st-icon-btn" class:on={status} data-testid="studio-settings" aria-current={status ? 'page' : undefined} aria-label="Settings and status" title="Settings and status" onclick={() => store.go(status ? { page: 'home' } : { page: 'status' })}>
      <Icon name="settings" size="sm" />{#if !store.online}<span class="badge">!</span>{/if}
    </button>
  </div>
</header>
