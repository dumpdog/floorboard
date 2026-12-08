<script lang="ts">
  let { checked, onchange, label, disabled = false }: { checked: boolean; onchange: () => void; label: string; disabled?: boolean } = $props();
</script>
<button class="switch" role="switch" aria-checked={checked} aria-label={label} {disabled} onclick={onchange}>
  <span class="track"><span class="knob"></span></span>
</button>
