<script lang="ts">
  import MediaRoomCard from '../components/MediaRoomCard.svelte';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  const m = $derived(store.data.media.find((x) => x.id === id));
</script>
{#if m}<div class="one"><MediaRoomCard {m} /></div>{:else}<div class="empty">This media room is gone.</div>{/if}
<style>.one { min-width: 440px; }</style>
