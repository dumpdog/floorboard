<script lang="ts">
  // Clock screensaver. While it is mounted every tap, click, wheel and key is swallowed before the panel sees it. The first one wakes the screen:
  // the picture goes at once, but the shield stays until that gesture is over, because the browser aims the click of a tap at whatever is there when the finger lifts.
  import { onMount } from 'svelte';
  import WeatherIcon from './WeatherIcon.svelte';
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, fmtWeatherTemp, iconAt, pickWeather } from '../lib/weather';
  import { burnInOffset, type WallDisplayPrefs } from '../lib/wall-display';

  let { prefs, onwake }: { prefs: WallDisplayPrefs; onwake: () => void } = $props();

  const minute = $derived(Math.floor(store.tick / 60_000));
  const now = $derived(new Date(minute * 60_000));
  const time = $derived(String(now.getHours()).padStart(2, '0') + ':' + String(now.getMinutes()).padStart(2, '0'));
  const date = $derived(now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' }));
  const off = $derived(burnInOffset(minute, ui.lowPower));
  // without the host the weather and the music would be old news
  const w = $derived(prefs.showWeather && store.online ? pickWeather(store.data.weather, weatherOptions.prefs) : undefined);
  const np = $derived(prefs.showMedia && store.online ? store.data.players.find((p) => p.online && p.state === 'playing' && !p.tvIdle && p.title) : undefined);

  let waking = $state(false);

  const WAKE = ['pointerdown', 'touchstart', 'mousedown', 'click', 'wheel', 'keydown'];
  const SWALLOW = [...WAKE, 'pointerup', 'pointercancel', 'touchend', 'touchcancel', 'mouseup', 'dblclick', 'auxclick', 'contextmenu', 'keypress', 'keyup'];
  onMount(() => {
    (document.activeElement as HTMLElement | null)?.closest<HTMLElement>('input, textarea, select')?.blur();   // puts an on-screen keyboard away
    const down = new Set<number>();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const done = (ms: number) => { clearTimeout(timer); if (waking && down.size === 0) timer = setTimeout(onwake, ms); };
    const swallow = (e: Event) => {
      if (e.cancelable) e.preventDefault();
      e.stopImmediatePropagation();
      if (e.type === 'pointerdown') down.add((e as PointerEvent).pointerId);
      else if (e.type === 'pointerup' || e.type === 'pointercancel') down.delete((e as PointerEvent).pointerId);
      // a key that was already held when the screensaver came up only repeats
      if (WAKE.includes(e.type) && !(e as KeyboardEvent).repeat) waking = true;
      done(e.type === 'keydown' ? 700 : 350);   // longer than the delay before a held key repeats
    };
    const blur = () => { down.clear(); done(350); };
    for (const t of SWALLOW) window.addEventListener(t, swallow, { capture: true, passive: false });
    window.addEventListener('blur', blur);
    return () => {
      clearTimeout(timer);
      for (const t of SWALLOW) window.removeEventListener(t, swallow, { capture: true });
      window.removeEventListener('blur', blur);
    };
  });
</script>

<div class="ws" class:waking role="dialog" aria-label="Screensaver. Touch the screen or press a key to wake it" tabindex="-1" data-testid="wall-screensaver">
  <div class="in" style="transform: translate({off.x}px, {off.y}px)">
    <div class="time" data-testid="wall-time">{time}</div>
    <div class="date">{date}</div>
    {#if w}
      <div class="line" data-testid="wall-weather"><WeatherIcon name={iconAt(w.condition, null, now.getHours())} size="lg" /><span>{fmtWeatherTemp(w.temperature, w.unit)}</span><span class="sub">{conditionLabel(w.condition)}</span></div>
    {/if}
    {#if np}
      <div class="line np" data-testid="wall-media"><Icon name="media" /><span class="tx">{np.title}{#if np.artist}<span class="sub">{" · " + np.artist}</span>{/if}</span></div>
    {/if}
  </div>
</div>

<style>
  /* the same dark display in both color modes: it hangs in a dark room */
  .ws { --warm: #d8bb8a; --glow: #7fb6c9; position: fixed; inset: 0; z-index: 200; display: grid; place-items: center; overflow: hidden; background: #0b0d0f; color: #d5dadd; cursor: none; touch-action: none; user-select: none; -webkit-user-select: none; outline: 0;
    padding: calc(var(--sa-t) + 32px) calc(var(--sa-r) + 32px) calc(var(--sa-b) + 32px) calc(var(--sa-l) + 32px); }
  .ws.waking { opacity: 0; }
  .in { max-width: 100%; min-width: 0; display: flex; flex-direction: column; align-items: center; text-align: center; transition: transform 3s ease-in-out; }
  .time { font-size: min(25vw, 38vh); line-height: 1; font-weight: 300; font-variant-numeric: tabular-nums; }
  .date { margin-top: 12px; font-size: clamp(18px, 3.4vmin, 32px); color: #98a2a9; }
  .line { max-width: 100%; margin-top: 28px; display: flex; align-items: center; gap: 12px; font-size: clamp(18px, 3vmin, 26px); }
  .np { margin-top: 16px; }
  .tx { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .sub { color: #98a2a9; }
</style>
