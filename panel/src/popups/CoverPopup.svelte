<script lang="ts">
  // A shade, blind, garage door or gate. Guarded covers (garage, gate, door) ask before they open (with the action PIN when the host wants one) or close; Stop is always one tap.
  import Icon from '../components/Icon.svelte';
  import ShadeSlider from '../components/ShadeSlider.svelte';
  import Slider from '../components/Slider.svelte';
  import { coverIcon, coverMove, coverStateText, isGuardedCover } from '../lib/covers';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  type Ask = { dir: 'opening' | 'closing'; position?: number };
  const c = $derived(store.data.covers.find((x) => x.id === id));
  const dis = $derived(!c?.online || !store.online);
  const guarded = $derived(!!c && isGuardedCover(c));
  const noOpen = $derived(guarded && !c?.canOpenAccess);
  let ask = $state<Ask | null>(null);
  let pin = $state('');
  let busy = $state(false);
  let error = $state('');
  const needPin = $derived(ask?.dir === 'opening' && !!c?.needsPin);
  $effect(() => { void id; reset(); });
  function reset() { ask = null; pin = ''; error = ''; }

  function request(a: Ask) { reset(); if (a.dir === 'opening' && noOpen) { error = 'Opening disabled in Admin'; return; } ask = a; }
  function open() { if (guarded) request({ dir: 'opening' }); else void store.openCover(id); }
  function close() { if (guarded) request({ dir: 'closing' }); else void store.closeCover(id); }
  function stop() { reset(); store.stopCover(id); }
  function moveTo(position: number) {
    if (!c) return;
    const dir = coverMove(c, position);
    if (guarded && dir !== 'none') request({ dir, position }); else void store.setCoverPosition(id, position);
  }
  async function confirm(e: SubmitEvent) {
    e.preventDefault();
    const a = ask; if (!a || busy || dis || (needPin && !pin)) return;
    const auth = { confirm: true, ...(needPin ? { pin } : {}) };
    pin = ''; busy = true; error = '';
    try {
      if (a.position !== undefined) await store.setCoverPosition(id, a.position, auth);
      else if (a.dir === 'opening') await store.openCover(id, auth);
      else await store.closeCover(id, auth);
      if (ask === a) reset();
    } catch (err) { error = err instanceof Error ? err.message : String(err); }
    finally { busy = false; }
  }
  const focusNow = (node: HTMLElement) => { node.focus({ preventScroll: true }); };
</script>
{#if c}
  <div class="cp" data-testid="cover-popup">
    <div class="st" role="status"><Icon name={coverIcon(c)} /><span>{coverStateText(c)}</span></div>
    {#if c.canPosition}<ShadeSlider value={c.position ?? (c.state === 'closed' ? 0 : 100)} label="{c.name} position" disabled={dis || busy} onchange={moveTo} />{/if}
    <div class="acts" role="group" aria-label={c.name}>
      <button class="btn" disabled={dis || busy || !c.canOpen || noOpen} aria-describedby={noOpen ? 'cover-noopen' : undefined} onclick={open}>Open</button>
      <button class="btn" disabled={dis || !c.canStop} onclick={stop}>Stop</button>
      <button class="btn" disabled={dis || busy || !c.canClose} onclick={close}>Close</button>
    </div>
    {#if noOpen}<div class="hint small" id="cover-noopen">Opening disabled in Admin</div>{/if}
    {#if ask}
      <form class="ask" data-testid="cover-confirm" onsubmit={confirm}>
        <span>{ask.dir === 'opening' ? 'Open' : 'Close'} {c.name}{ask.position !== undefined && ask.position > 0 ? ' to ' + ask.position + '%' : ''}? Make sure the way is clear.</span>
        {#if needPin}<input class="pin" type="password" inputmode="numeric" autocomplete="off" maxlength="32" placeholder="PIN" aria-label="Action PIN" bind:value={pin} disabled={busy} use:focusNow />{/if}
        <div class="acts">
          {#if needPin}<button type="button" class="btn" onclick={reset}>Cancel</button>{:else}<button type="button" class="btn" use:focusNow onclick={reset}>Cancel</button>{/if}
          <button type="submit" class="btn primary" disabled={dis || busy || (needPin && !pin)}>{busy ? 'Sending…' : ask.dir === 'opening' ? 'Confirm open' : 'Confirm close'}</button>
        </div>
      </form>
    {/if}
    {#if error}<div class="err" role="alert">{error}</div>{/if}
    {#if c.canTilt}
      <div class="tilt"><span class="small">Tilt {c.tilt === null ? '' : c.tilt + '%'}</span>
        <Slider value={(c.tilt ?? 0) / 100} label="{c.name} tilt" disabled={dis} onchange={(v, final) => { if (final) store.setCoverTilt(id, Math.round(v * 100)); }} /></div>
    {/if}
  </div>
{:else}<div class="empty">This cover is gone.</div>{/if}
<style>
  .cp { display: flex; flex-direction: column; align-items: center; gap: var(--s4); width: min(340px, 80vw); max-width: 100%; margin: 0 auto; }
  .st { display: flex; align-items: center; gap: var(--s2); font-size: 18px; font-weight: 500; }
  .acts { display: flex; gap: var(--s2); width: 100%; }
  .acts .btn { flex: 1 1 0; min-width: 0; min-height: 48px; }
  .ask { display: flex; flex-direction: column; gap: var(--s3); width: 100%; padding: var(--s4); border-radius: var(--r-card); background: var(--input); }
  .pin { min-height: 48px; padding: 0 14px; border: 0; border-radius: 12px; background: var(--input); box-shadow: inset 0 0 0 1px var(--hairline); color: inherit; font: inherit; font-size: 18px; }
  .err { color: var(--danger); text-align: center; }
  .tilt { display: flex; flex-direction: column; gap: var(--s2); width: 100%; }
</style>
