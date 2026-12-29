<script lang="ts">
  // The doors and windows of one floor, drawn in plan coordinates inside the plan's overlay <svg>. Colour comes from the linked sensor (openings.ts).
  // `security`: full colours, taps open a popover. `home`: subdued, a colour only while a door or window is open. No filters, no pulsing in low-power mode (CSS).
  import type { ModelData } from '../model';
  import type { Cover } from '../protocol';
  import { anyArmed, hitRect, isDoorCover, matchSensor, openingClasses, openingShapes, openingState, openingStateWithCover, openingTransform, stateWord, TYPE_LABEL, type OpeningMode, type OpeningState } from './openings';
  import { coverClosedness, coverStateText } from '../covers';
  import { matchCover } from './match';
  import type { Opening } from './types';
  import './openings.css';

  interface Props {
    /** every opening of the floor, with its index in floorplan.json openings[] */
    items: { index: number; o: Opening }[];
    data: ModelData;
    mode?: OpeningMode;
    interactive?: boolean;
    /** openings with a live cover (garage door, gate, shade) take taps even when the others do not */
    coverTap?: boolean;
    /** viewBox width / 1000 */
    unit?: number;
    selected?: number | null;
  }
  let { items, data, mode = 'home', interactive = false, coverTap = false, unit = 1, selected = null }: Props = $props();
  /** Name and state for a screen reader. A garage door or gate has one state; a shade is said next to its window's. */
  function spoken(o: Opening, name: string, st: OpeningState, cover: Cover | undefined): string {
    const word = stateWord(st, o).toLowerCase();
    if (!cover) return name + ', ' + word;
    const text = coverStateText(cover).replace('…', '').toLowerCase();
    if (isDoorCover(o, cover)) return name + ', ' + (cover.state === 'closed' && st !== 'closed' ? word : text);
    return name + (st === 'unlinked' ? '' : ', ' + word) + ', ' + (name === cover.name ? '' : cover.name + ' ') + text;
  }
  const armed = $derived(anyArmed(data.alarms));
</script>

{#each items as it (it.index)}
  {@const sensor = matchSensor(it.o, data.sensors)}
  {@const cover = matchCover(it.o, data.covers)}
  {@const st = openingStateWithCover(it.o, openingState(it.o, sensor, armed), cover, armed)}
  {@const tap = interactive || (coverTap && !!cover)}
  {@const covered = cover && !isDoorCover(it.o, cover) ? coverClosedness(cover) : null}
  {@const hr = hitRect(it.o, unit)}
  {@const name = it.o.label || sensor?.name || it.o.sensor || cover?.name || TYPE_LABEL[it.o.type]}
  <!-- svelte-ignore a11y_no_noninteractive_tabindex (role="button" whenever it has a tabindex) -->
  <g class="{openingClasses(st, mode, tap)} type-{it.o.type}" class:picked={selected === it.index} data-opening={it.index} data-state={st} transform={openingTransform(it.o)}
    data-cover={cover?.id} tabindex={tap ? 0 : undefined} role={tap ? 'button' : undefined} aria-label={tap ? spoken(it.o, name, st, cover) : undefined}>
    <rect class="hit" x={hr.x} y={hr.y} width={hr.w} height={hr.h} />
    {#each openingShapes(it.o, unit) as s}
      {#if s.t === 'rect'}<rect class={s.c} x={s.x} y={s.y} width={s.w} height={s.h} />
      {:else if s.t === 'line'}<line class={s.c} x1={s.x1} y1={s.y1} x2={s.x2} y2={s.y2} />
      {:else}<path class={s.c} d={s.d} />{/if}
    {/each}
    <!-- a shade in front of the opening: a bar as long as the part it covers -->
    {#if covered !== null && covered > 0}<rect class="shadebar" x={-it.o.length / 2} y={-4 * unit} width={it.o.length * covered} height={8 * unit} />{/if}
  </g>
{/each}
