<script lang="ts">
  // One shade, blind, garage door or gate as a device tile. A tap always opens the popup: nothing moves by a single tap on a tile.
  import Tile from './Tile.svelte';
  import { coverIcon, coverStateText, isCoverOpen } from '../lib/covers';
  import type { Cover } from '../lib/protocol';
  import { ui } from '../lib/ui.svelte';
  let { cover }: { cover: Cover } = $props();
</script>
<Tile icon={coverIcon(cover)} name={cover.name} state={coverStateText(cover)} on={isCoverOpen(cover)} dim={!cover.online} onclick={() => ui.open({ t: 'cover', id: cover.id })} />
