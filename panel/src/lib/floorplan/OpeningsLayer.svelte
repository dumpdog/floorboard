<script lang="ts">
  // The doors and windows of one floor, drawn in plan coordinates inside the plan's overlay <svg>. Colour comes from the linked sensor (openings.ts).
  // `security`: full colours, taps open a popover. `home`: subdued, a colour only while a door or window is open. No filters, no pulsing in low-power mode (CSS).
  import type { ModelData } from '../model';
  import type { Cover, Lock } from '../protocol';
  import { anyArmed, hitRect, isDoorCover, matchSensor, openingClasses, openingShapes, openingState, openingStateWithCover, openingTransform, stateWord, TYPE_LABEL, type OpeningMode, type OpeningState } from './openings';
  import { coverClosedness, coverStateText } from '../covers';
  import { lockStateLabel } from '../locks';
  import { matchCover, matchLock } from './match';
  import { lockLook } from './style';
  import type { Opening } from './types';
  import './openings.css';

  interface Props {
    /** every opening of the floor, with its index in floorplan.json openings[] */
    items: { index: number; o: Opening }[];
    data: ModelData;
    mode?: OpeningMode;
    interactive?: boolean;
    /** openings with a live cover (garage door, gate, shade) or door lock take taps even when the others do not */
    linkTap?: boolean;
    /** viewBox width / 1000 */
    unit?: number;
    /** plan units per screen pixel: keeps touch areas at 44 px and lock badges readable on a small plan */
    px?: number;
    selected?: number | null;
  }
  let { items, data, mode = 'home', interactive = false, linkTap = false, unit = 1, px = 0, selected = null }: Props = $props();
  /** Name and state for a screen reader. A garage door or gate has one state; a shade is said next to its window's. */
  function spoken(o: Opening, name: string, st: OpeningState, cover: Cover | undefined, lock: Lock | undefined): string {
    if (lock) {
      const text = lockStateLabel(lock).replace('…', '').toLowerCase();
      const base = st === 'unlinked' && !cover ? name : spoken(o, name, st, cover, undefined);
      return base + ', ' + (text.includes('lock') ? text : 'lock ' + text);
    }
    const word = stateWord(st, o).toLowerCase();
    if (!cover) return name + ', ' + word;
    const text = coverStateText(cover).replace('…', '').toLowerCase();
    if (isDoorCover(o, cover)) return name + ', ' + (cover.state === 'closed' && st !== 'closed' ? word : text);
    return name + (st === 'unlinked' ? '' : ', ' + word) + ', ' + (name === cover.name ? '' : cover.name + ' ') + text;
  }
  /** The touch area, grown around its centre to 45 px on screen for an opening that takes taps. */
  function touchRect(o: Opening, tap: boolean) {
    const r = hitRect(o, unit), w = Math.max(r.w, tap ? 45 * px : 0), h = Math.max(r.h, tap ? 45 * px : 0);
    return { x: r.x - (w - r.w) / 2, y: r.y - (h - r.h) / 2, w, h };
  }
  /** The badge is 26 units wide, and at least 18 px on screen. */
  const badge = $derived(Math.max(unit, (18 / 26) * px));
  const armed = $derived(anyArmed(data.alarms));
</script>

{#each items as it (it.index)}
  {@const sensor = matchSensor(it.o, data.sensors)}
  {@const cover = matchCover(it.o, data.covers)}
  {@const st = openingStateWithCover(it.o, openingState(it.o, sensor, armed), cover, armed)}
  {@const lock = matchLock(it.o, data.locks)}
  {@const tap = interactive || (linkTap && !!(cover || lock))}
  {@const covered = cover && !isDoorCover(it.o, cover) ? coverClosedness(cover) : null}
  {@const hr = touchRect(it.o, tap)}
  {@const name = it.o.label || sensor?.name || it.o.sensor || cover?.name || lock?.name || TYPE_LABEL[it.o.type]}
  <!-- svelte-ignore a11y_no_noninteractive_tabindex (role="button" whenever it has a tabindex) -->
  <g class="{openingClasses(st, mode, tap)} type-{it.o.type}{lock ? ' has-lock' : ''}" class:picked={selected === it.index} data-opening={it.index} data-state={st} transform={openingTransform(it.o)}
    data-cover={cover?.id} data-lock-id={lock?.id} tabindex={tap ? 0 : undefined} role={tap ? 'button' : undefined} aria-label={tap ? spoken(it.o, name, st, cover, lock) : undefined}>
    <rect class="hit" x={hr.x} y={hr.y} width={hr.w} height={hr.h} />
    {#each openingShapes(it.o, unit) as s}
      {#if s.t === 'rect'}<rect class={s.c} x={s.x} y={s.y} width={s.w} height={s.h} />
      {:else if s.t === 'line'}<line class={s.c} x1={s.x1} y1={s.y1} x2={s.x2} y2={s.y2} />
      {:else}<path class={s.c} d={s.d} />{/if}
    {/each}
    <!-- a shade in front of the opening: a bar as long as the part it covers -->
    {#if covered !== null && covered > 0}<rect class="shadebar" x={-it.o.length / 2} y={-4 * unit} width={it.o.length * covered} height={8 * unit} />{/if}
    <!-- the door's lock, upright beside the wall opposite the swing. The shape says the state, not only the colour: closed shackle, shackle swung open, warning triangle, question mark -->
    {#if lock}
      {@const look = lockLook(lock)}
      <g class="lockbadge lk-{look}" data-lock={look} transform="translate(0 {(it.o.flip ? 1 : -1) * (9 * unit + 13 * badge)}) rotate({-it.o.angle}) scale({badge})">
        <circle r="13" />
        <g transform="scale(.75) translate(-12 -12.5)">
          {#if look === 'jammed'}<path d="M12 3l10 18H2L12 3zM12 10v5M12 18h.01" />
          {:else}
            <path d="M6 11h12v9H6z" />
            <path d={look === 'unlocked' ? 'M15 11V7a4 4 0 018 0v2' : 'M8 11V8a4 4 0 018 0v3'} />
            {#if look === 'locked'}<path d="M12 14.5v2.5" />{:else if look === 'unknown'}<path d="M10.8 14.2a1.3 1.3 0 112 1.1c-.5.3-.8.6-.8 1M12 18.2h.01" />{/if}
          {/if}
        </g>
      </g>
    {/if}
  </g>
{/each}
