<script lang="ts">
  // The outcome of a group action, next to the buttons that started it: "Working...", "Lights off", "3 of 4 done. Failed: Lamp". The live region stays mounted so screen readers announce it.
  import { store } from '../lib/store.svelte';
  import { scopeKey } from '../lib/actions';
  import type { GroupScope } from '../lib/protocol';
  let { scope }: { scope: GroupScope } = $props();
  const g = $derived(store.group?.key === scopeKey(scope) ? store.group : null);
</script>
<div class="gn" class:shown={g !== null} class:bad={g?.bad} role="status" data-testid="group-note">{g?.text ?? ''}</div>
<style>
  .gn { position: absolute; width: 1px; height: 1px; overflow: hidden; font-size: 14px; color: var(--muted); overflow-wrap: anywhere; }
  .gn.shown { position: static; width: auto; height: auto; }
  .gn.bad { color: var(--danger); }
</style>
