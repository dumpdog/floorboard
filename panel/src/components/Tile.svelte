<script lang="ts">
  // Device tile (reference 11): off = translucent grey, on = white with a blue icon. Tap = onclick, hold 0.45 s = onlong (if given).
  import Icon from './Icon.svelte';
  let { icon, name, state, on = false, dim = false, disabled = false, onclick, onlong }: { icon: string; name: string; state: string; on?: boolean; dim?: boolean; disabled?: boolean; onclick: () => void; onlong?: () => void } = $props();
  let timer: ReturnType<typeof setTimeout> | null = null; let long = false;
  function down() { long = false; if (onlong) timer = setTimeout(() => { timer = null; long = true; onlong?.(); }, 450); }
  function clear() { if (timer) { clearTimeout(timer); timer = null; } }
  function click() { if (long) { long = false; return; } onclick(); }
</script>
<button class="tile" class:on class:dim {disabled} aria-pressed={on} aria-label="{name}, {state}" onpointerdown={down} onpointerup={clear} onpointerleave={clear} onpointercancel={clear} onclick={click} oncontextmenu={(e) => e.preventDefault()}>
  <span class="t-icon"><Icon name={icon} /></span>
  <span><span class="t-name">{name}</span><span class="t-state">{state}</span></span>
</button>
