/** Svelte action: calls `fn` after the pointer has been held on the node for `ms` (default 500) without moving much, and swallows the click that follows. */
export function longpress(node: HTMLElement, fn: () => void, ms = 500): { destroy(): void } {
  let timer: ReturnType<typeof setTimeout> | null = null, fired = false, x = 0, y = 0;
  const clear = () => { if (timer) { clearTimeout(timer); timer = null; } };
  const down = (e: PointerEvent) => { fired = false; x = e.clientX; y = e.clientY; clear(); timer = setTimeout(() => { timer = null; fired = true; fn(); }, ms); };
  const move = (e: PointerEvent) => { if (timer && Math.hypot(e.clientX - x, e.clientY - y) > 10) clear(); };
  const click = (e: Event) => { if (fired) { fired = false; e.stopImmediatePropagation(); e.preventDefault(); } };
  const menu = (e: Event) => e.preventDefault();
  node.addEventListener('pointerdown', down); node.addEventListener('pointermove', move); node.addEventListener('pointerup', clear); node.addEventListener('pointerleave', clear); node.addEventListener('pointercancel', clear);
  node.addEventListener('click', click, true); node.addEventListener('contextmenu', menu);
  return { destroy() { clear(); node.removeEventListener('pointerdown', down); node.removeEventListener('pointermove', move); node.removeEventListener('pointerup', clear); node.removeEventListener('pointerleave', clear); node.removeEventListener('pointercancel', clear); node.removeEventListener('click', click, true); node.removeEventListener('contextmenu', menu); } };
}
