<script lang="ts">
  // Thermostat mode buttons. Off and one mode: two plain buttons. More modes: Off and one button that shows the active mode (while off: the last one used) and opens the choices,
  // so every thermostat has the same two buttons whatever it can do.
  import Icon from './Icon.svelte';
  import { tick } from 'svelte';
  import { store } from '../lib/store.svelte';
  import { modeLabel } from '../lib/model';
  import { lastMode, rememberMode } from '../lib/modes';
  import type { Thermostat } from '../lib/protocol';
  let { t }: { t: Thermostat } = $props();
  const off = $derived(!t.online || !store.online);
  const others = $derived(t.availableModes.filter((m) => m !== 'off'));
  const menu = $derived(others.length > 1);
  const running = $derived(others.includes(t.mode));
  const shown = $derived(running ? t.mode : lastMode(t.id, others));
  $effect(() => { if (running) rememberMode(t.id, t.mode); });

  const W = 190, ITEM = 48;
  let btn = $state<HTMLButtonElement>();
  let list = $state<HTMLDivElement>();
  let at = $state<{ x: number; y: number } | null>(null);
  const height = $derived(others.length * ITEM + 12);
  async function open() {
    const r = btn!.getBoundingClientRect();
    // below the button, above it where the screen ends; the CSS clamp keeps it inside the safe area
    at = { x: r.right - W, y: r.bottom + 6 + height > window.innerHeight - 90 ? r.top - 6 - height : r.bottom + 6 };
    await tick();
    (list?.querySelector<HTMLElement>('[aria-checked=true]') ?? list?.querySelector<HTMLElement>('button'))?.focus({ preventScroll: true });
  }
  function close() { at = null; btn?.focus({ preventScroll: true }); }
  function pick(m: string) { rememberMode(t.id, m); store.setThermostatMode(t.id, m); close(); }
  function key(e: KeyboardEvent) {
    if (e.key === 'Escape' || e.key === 'Tab') { e.preventDefault(); e.stopPropagation(); close(); return; }
    const d = e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0;
    if (!d || !list) return;
    e.preventDefault();
    const items = [...list.querySelectorAll<HTMLElement>('button')];
    items[(items.indexOf(document.activeElement as HTMLElement) + d + items.length) % items.length]?.focus();
  }
  /** Out of the card: cards, popups and side panels clip their content. */
  function portal(node: HTMLElement) { document.body.appendChild(node); return { destroy() { node.remove(); } }; }
</script>
<svelte:window onresize={() => (at = null)} />

<div class="seg modes" role="group" aria-label="{t.name} mode">
  {#if menu}
    {#if t.availableModes.includes('off')}<button class="chip" class:active={t.mode === 'off'} disabled={off} onclick={() => store.setThermostatMode(t.id, 'off')}>{modeLabel('off')}</button>{/if}
    <button class="chip pick" class:active={running} bind:this={btn} disabled={off} aria-haspopup="menu" aria-expanded={at !== null} aria-label="{t.name} mode, {modeLabel(shown)}. Choose" onclick={open}>{modeLabel(shown)}<Icon name="chevron" size="sm" /></button>
  {:else}
    {#each t.availableModes as m (m)}<button class="chip" class:active={t.mode === m} disabled={off} onclick={() => store.setThermostatMode(t.id, m)}>{modeLabel(m)}</button>{/each}
  {/if}
</div>

{#if at}
  <div class="layer" use:portal>
    <button class="back" tabindex="-1" aria-label="Close" onclick={close}></button>
    <div class="menu" role="menu" tabindex="-1" aria-label="{t.name} mode" data-testid="mode-menu" bind:this={list} onkeydown={key}
      style="width: {W}px; --x: {at.x}px; --y: {at.y}px; --w: {W}px; --h: {height}px">
      {#each others as m (m)}
        <button role="menuitemradio" aria-checked={t.mode === m} disabled={off} onclick={() => pick(m)}><span>{modeLabel(m)}</span>{#if t.mode === m}<Icon name="check" size="sm" />{/if}</button>
      {/each}
    </div>
  </div>
{/if}

<style>
  .modes { justify-content: center; }
  .pick { display: inline-flex; align-items: center; gap: 4px; white-space: nowrap; }
  .pick :global(.icon) { flex: none; width: 15px; height: 15px; margin-right: -4px; transform: rotate(90deg); opacity: .75; }
  .layer { position: fixed; inset: 0; z-index: 90; }
  .back { position: absolute; inset: 0; width: 100%; border: 0; padding: 0; background: none; touch-action: none; }
  .menu { position: absolute; padding: 6px; border-radius: 22px; outline: none; background: var(--glass-sheen), linear-gradient(var(--popup), var(--popup)), var(--canvas); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge), 0 14px 36px rgba(0,0,0,.4); animation: menu-in .18s var(--spring);
    left: clamp(calc(var(--sa-l) + 8px), var(--x), calc(100vw - var(--sa-r) - var(--w) - 8px)); top: clamp(calc(var(--sa-t) + 8px), var(--y), calc(100vh - var(--sa-b) - var(--h) - 8px)); }
  .menu button { width: 100%; height: 48px; display: flex; align-items: center; justify-content: space-between; padding: 0 14px; border: 0; border-radius: 16px; background: none; color: var(--ink); font: inherit; font-size: 17px; text-align: left; cursor: pointer; }
  .menu button:active { background: var(--btn-press); }
  .menu button[aria-checked="true"] { color: var(--accent); }
  .menu button:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; }
  @keyframes menu-in { from { opacity: 0; transform: scale(.94); } }
  @media (prefers-reduced-motion: reduce) { .menu { animation: none; } }
</style>
