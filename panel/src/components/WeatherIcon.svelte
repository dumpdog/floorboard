<script lang="ts">
  // Weather condition icons in the app's 24 unit line style (currentColor). `dot` layers are drawn heavier (snow, hail).
  type Layer = { d: string; dot?: boolean; tone?: 'sun' | 'rain' };
  const SUN = 'M12 8a4 4 0 100 8 4 4 0 000-8zM12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4';
  const SUN_SMALL = 'M8.5 5.5a3 3 0 100 6 3 3 0 000-6zM8.5 1.5v1M2.5 8.5h1M3.9 3.9l.7.7M13.1 3.9l-.7.7';
  const MOON = 'M20 14.5A8 8 0 019.5 4a8 8 0 1010.5 10.5z';
  const CLOUD = 'M7 19h10.5a4 4 0 00.6-7.96A6 6 0 006.4 9.9 4.6 4.6 0 007 19z';
  const CLOUD_UP = 'M7 16h10.5a4 4 0 00.6-7.96A6 6 0 006.4 6.9 4.6 4.6 0 007 16z';
  const CLOUD_LOW = 'M9.5 20h8a3.5 3.5 0 00.5-6.96A5 5 0 009.7 12.6 3.8 3.8 0 009.5 20z';
  const BOLT = 'M12.8 15.5L10 19h3.2l-1.4 3.5';
  const layers: Record<string, Layer[]> = {
    sunny: [{ d: SUN, tone: 'sun' }],
    'clear-night': [{ d: MOON }],
    partlycloudy: [{ d: SUN_SMALL, tone: 'sun' }, { d: CLOUD_LOW }],
    cloudy: [{ d: CLOUD }],
    rainy: [{ d: CLOUD_UP }, { d: 'M8 19l-1 3M12 19l-1 3M16 19l-1 3', tone: 'rain' }],
    pouring: [{ d: CLOUD_UP }, { d: 'M8.5 17.5l-1.5 4.5M12.5 17.5L11 22M16.5 17.5L15 22', tone: 'rain' }],
    snowy: [{ d: CLOUD_UP }, { d: 'M8 19.5h.01M12 21.5h.01M16 19.5h.01M10 23h.01M14 23h.01', dot: true }],
    'snowy-rainy': [{ d: CLOUD_UP }, { d: 'M8 19l-1 3M12 19l-1 3', tone: 'rain' }, { d: 'M16 19.5h.01M15 22.5h.01', dot: true }],
    hail: [{ d: CLOUD_UP }, { d: 'M8 19.5h.01M12 21.5h.01M16 19.5h.01', dot: true, tone: 'rain' }],
    lightning: [{ d: CLOUD_UP }, { d: BOLT, tone: 'sun' }],
    'lightning-rainy': [{ d: CLOUD_UP }, { d: BOLT, tone: 'sun' }, { d: 'M7.5 18.5l-.8 2.5M17 18.5l-.8 2.5', tone: 'rain' }],
    fog: [{ d: CLOUD_UP }, { d: 'M4 19h16M7 22h10' }],
    windy: [{ d: 'M3 8h10a2.5 2.5 0 10-2.5-2.5M3 12h15a3 3 0 11-3 3M3 16h7' }],
    'windy-variant': [{ d: CLOUD_UP }, { d: 'M4 19.5h9a2 2 0 10-2-2M4 22h5' }],
    exceptional: [{ d: 'M12 4l9 16H3L12 4zM12 10v4M12 17.5h.01' }],
    unknown: [{ d: CLOUD }],
  };
  let { name, size = '' }: { name: string; size?: string } = $props();
  const ls = $derived(layers[name] ?? layers.unknown);
</script>
<svg class="icon wx {size}" viewBox="0 0 24 24" aria-hidden="true">{#each ls as l, i (i)}<path d={l.d} class:dot={l.dot} class:sun={l.tone === 'sun'} class:rain={l.tone === 'rain'} />{/each}</svg>
<style>
  .wx :global(path.dot) { stroke-width: 3; }
  .wx :global(path.sun) { stroke: var(--warm); }
  .wx :global(path.rain) { stroke: var(--glow); }
</style>
