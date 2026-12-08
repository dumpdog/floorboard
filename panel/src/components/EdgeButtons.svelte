<script lang="ts">
  // The round buttons down the top right edge (reference 01): Scenes popup, Status page.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  const status = $derived(store.route.page === 'status');
</script>
<div class="edge" role="toolbar" aria-label="Quick actions">
  <button class="round" aria-label="Scenes" onclick={() => ui.open({ t: 'scenes' })}><Icon name="scene" /></button>
  <button class="round" class:on={status} aria-label="Status" aria-current={status ? 'page' : undefined} onclick={() => store.go(status ? { page: 'home' } : { page: 'status' })}>
    <Icon name="status" />{#if !store.online}<span class="badge">!</span>{/if}</button>
</div>
