<script lang="ts">
  import RoomControls from '../components/RoomControls.svelte';
  import { ui } from '../lib/ui.svelte';
  let { roomId }: { roomId: number } = $props();
</script>
<RoomControls {roomId} stacked={ui.form === 'phone' || ui.form === 'phone-landscape'} />
