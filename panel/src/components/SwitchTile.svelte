<script lang="ts">
  // A plain switch or outlet (STATE-BUS v1.25) as a row: icon, name, state and the switch itself.
  import Icon from './Icon.svelte';
  import Switch from './Switch.svelte';
  import { store } from '../lib/store.svelte';
  import type { SwitchEntity } from '../lib/protocol';
  let { sw }: { sw: SwitchEntity } = $props();
  const on = $derived(sw.online && sw.on);
</script>
<div class="sw glass-flat" class:on class:dim={!sw.online} data-testid="switch-tile">
  <span class="ic"><Icon name="plug" /></span>
  <span class="nm"><b title={sw.name}>{sw.name}</b><span class="st">{!sw.online ? 'Offline' : on ? 'On' : 'Off'}</span></span>
  <Switch checked={on} label={sw.name} disabled={!store.online || !sw.online} onchange={() => store.toggleSwitch(sw.id)} />
</div>
<style>
  .sw { min-width: 0; min-height: 60px; display: flex; align-items: center; gap: var(--s3); padding: 6px 10px 6px var(--s4); border-radius: 18px; color: var(--ink); }
  .dim { opacity: .6; }
  .ic { flex: none; line-height: 0; color: var(--muted); }
  .on .ic { color: var(--accent); }
  .nm { flex: 1; min-width: 0; display: flex; flex-direction: column; }
  .nm b { font-weight: 400; line-height: 1.25; overflow-wrap: anywhere; }
  .st { font-size: 14px; color: var(--muted); }
  .on .st { color: var(--ink); font-weight: 500; }
</style>
