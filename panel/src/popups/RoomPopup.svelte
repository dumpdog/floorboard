<script lang="ts">
  import RoomControls from '../components/RoomControls.svelte';
  let { roomId }: { roomId: number } = $props();
</script>
<RoomControls {roomId} />
