<script lang="ts">
  // Three bars that dance while a track plays (transform only; still in low-power mode and for reduced motion).
  let { playing = true }: { playing?: boolean } = $props();
</script>
<span class="eq" class:playing aria-hidden="true"><i></i><i></i><i></i></span>
<style>
  .eq { display: inline-flex; align-items: flex-end; gap: 3px; width: 18px; height: 18px; flex: none; }
  i { flex: 1; height: 100%; background: var(--accent); border-radius: 2px; transform-origin: bottom; transform: scaleY(.45); }
  .playing i { animation: eq .9s ease-in-out infinite alternate; }
  .playing i:nth-child(2) { animation-delay: -.3s; animation-duration: .7s; }
  .playing i:nth-child(3) { animation-delay: -.6s; animation-duration: 1.1s; }
  @keyframes eq { from { transform: scaleY(.25); } to { transform: scaleY(1); } }
  @media (prefers-reduced-motion: reduce) { .playing i { animation: none; } }
</style>
