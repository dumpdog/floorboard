<script lang="ts">
  // Device tile (reference 11): off = translucent grey, on = white with a blue icon. Tap = onclick, hold 0.45 s = onlong (if given).
  import Icon from './Icon.svelte';
  let { icon, name, state: stateText, on = false, dim = false, disabled = false, fav = false, toggle = false, onclick, onlong }: { icon: string; name: string; state: string; on?: boolean; dim?: boolean; disabled?: boolean; fav?: boolean; toggle?: boolean; onclick: () => void; onlong?: () => void } = $props();
  let timer: ReturnType<typeof setTimeout> | null = null; let long = false;
  // The pressed look is a class that every end of a touch removes (up, leave, cancel). A CSS :active can stay stuck on iOS after a scroll.
  let pressed = $state(false);
  function down() { long = false; pressed = true; if (onlong) timer = setTimeout(() => { timer = null; long = true; onlong?.(); }, 450); }
  function clear() { pressed = false; if (timer) { clearTimeout(timer); timer = null; } }
  function click() { if (long) { long = false; return; } onclick(); }
  /** The keyboard way to the hold action. */
  function key(e: KeyboardEvent) {
    if (!onlong || (e.key !== 'ContextMenu' && !(e.key === 'F10' && e.shiftKey))) return;
    e.preventDefault(); onlong();
  }
</script>
<button class="tile" class:on class:dim class:pressed {disabled} aria-pressed={toggle ? on : undefined} aria-label="{name}, {stateText}{fav ? ', favourite' : ''}" aria-keyshortcuts={onlong ? 'Shift+F10' : undefined} title={name} onkeydown={key} onpointerdown={down} onpointerup={clear} onpointerleave={clear} onpointercancel={clear} onclick={click} oncontextmenu={(e) => e.preventDefault()}>
  <span class="t-icon"><Icon name={icon} />{#if fav}<span class="t-fav" aria-hidden="true"><Icon name="heart" size="sm" /></span>{/if}</span>
  <span class="t-text"><span class="t-name">{name}</span><span class="t-state">{stateText}</span></span>
</button>
