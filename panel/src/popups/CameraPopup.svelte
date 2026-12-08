<script lang="ts">
  // Live view: the host's MJPEG stream in an <img>. The src is removed on close so the connection ends (the host allows a few streams).
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  const cam = $derived(store.data.cameras.find((c) => c.id === id));
  let el: HTMLImageElement | undefined = $state();
  let failed = $state(false);
  let started = $state(false);
  $effect(() => {
    const img = el; const url = cam?.online ? cam.streamUrl : '';
    if (!img || !url) return;
    failed = false; started = false;
    img.src = url;
    return () => { img.removeAttribute('src'); img.src = ''; };
  });
</script>
<div class="live" data-testid="camera-live">
  {#if !cam || !cam.online}
    <div class="ph"><Icon name="camera" size="lg" /><span>Camera offline</span></div>
  {:else}
    <img bind:this={el} alt="Live view of {cam.name}" class:hidden={failed} onload={() => { started = true; }} onerror={() => { failed = true; }} />
    {#if failed}<div class="ph"><Icon name="camera" size="lg" /><span>Live view unavailable</span></div>
    {:else if !started}<div class="ph over"><span class="hint">Connecting...</span></div>{/if}
  {/if}
</div>
<style>
  .live { position: relative; width: min(960px, calc(100vw - 96px)); aspect-ratio: 16 / 9; max-height: calc(100dvh - 150px); margin: 0 auto; background: #000; border-radius: 16px; overflow: hidden; display: grid; place-items: center; }
  img { width: 100%; height: 100%; object-fit: contain; display: block; }
  img.hidden { display: none; }
  .ph { display: flex; flex-direction: column; align-items: center; gap: 8px; color: var(--muted); }
  .ph.over { position: absolute; inset: 0; justify-content: center; }
</style>
