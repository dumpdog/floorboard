<script lang="ts">
  // On/off devices next to a VSlider: the same footprint, a tall two-position switch. `warm` for lights, else the accent colour.
  import Icon from '../components/Icon.svelte';
  let { on, label, disabled = false, warm = false, onclick }: { on: boolean; label: string; disabled?: boolean; warm?: boolean; onclick: () => void } = $props();
</script>
<button class="onoff" class:on class:warm role="switch" aria-checked={on} aria-label={label} {disabled} {onclick}><span class="knob"><Icon name="power" /></span></button>
<style>
  .onoff { width: 76px; height: 220px; flex: none; padding: 8px; border: 0; border-radius: 38px; display: flex; flex-direction: column; justify-content: flex-end; cursor: pointer; color: var(--ink); background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .onoff.on { justify-content: flex-start; background: var(--accent); }
  .onoff.on.warm { background: linear-gradient(180deg, #fff1d6, var(--warm)); }
  .knob { width: 60px; height: 100px; border-radius: 30px; display: grid; place-items: center; background: var(--glass-3); }
  .onoff.on .knob { background: #fff; color: #1b2024; }
  .onoff:disabled { opacity: .45; cursor: default; }
</style>
