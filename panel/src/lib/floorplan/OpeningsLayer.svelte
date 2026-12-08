<script lang="ts">
  // The doors and windows of one floor, drawn in plan coordinates inside the plan's overlay <svg>. Colour comes from the linked sensor (openings.ts).
  // `security`: full colours, taps open a popover. `home`: subdued, a colour only while a door or window is open. No filters, no pulsing in low-power mode (CSS).
  import type { ModelData } from '../model';
  import { anyArmed, hitRect, matchSensor, openingClasses, openingShapes, openingState, openingTransform, type OpeningMode } from './openings';
  import type { Opening } from './types';
  import './openings.css';

  interface Props {
    /** every opening of the floor, with its index in floorplan.json openings[] */
    items: { index: number; o: Opening }[];
    data: ModelData;
    mode?: OpeningMode;
    interactive?: boolean;
    /** viewBox width / 1000 */
    unit?: number;
    selected?: number | null;
  }
  let { items, data, mode = 'home', interactive = false, unit = 1, selected = null }: Props = $props();
  const armed = $derived(anyArmed(data.alarms));
</script>

{#each items as it (it.index)}
  {@const st = openingState(it.o, matchSensor(it.o, data.sensors), armed)}
  {@const hr = hitRect(it.o, unit)}
  <g class="{openingClasses(st, mode, interactive)} type-{it.o.type}" class:picked={selected === it.index} data-opening={it.index} data-state={st} transform={openingTransform(it.o)}>
    <rect class="hit" x={hr.x} y={hr.y} width={hr.w} height={hr.h} />
    {#each openingShapes(it.o, unit) as s}
      {#if s.t === 'rect'}<rect class={s.c} x={s.x} y={s.y} width={s.w} height={s.h} />
      {:else if s.t === 'line'}<line class={s.c} x1={s.x1} y1={s.y1} x2={s.x2} y2={s.y2} />
      {:else}<path class={s.c} d={s.d} />{/if}
    {/each}
  </g>
{/each}
