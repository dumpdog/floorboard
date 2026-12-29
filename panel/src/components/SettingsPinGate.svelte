<script lang="ts">
  // Asks for the host's action PIN before the settings show. Like the alarm keypad, the PIN lives only in this component and in the one command
  // that carries it, and it is cleared the moment it is sent. A PIN can hold letters, so there is a text field next to the digits.
  import { onMount } from 'svelte';
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { keypadAppend, keypadBackspace } from '../lib/security';

  const PIN_MAX = 32;   // the host's limit
  let pin = $state('');
  let busy = $state(false);
  let error = $state('');
  let field: HTMLInputElement;
  let alive = true;
  onMount(() => {
    if (matchMedia('(pointer: fine)').matches) field.focus({ preventScroll: true });   // not on touch screens: the on-screen keyboard would cover the keys
    return () => { alive = false; pin = ''; };
  });

  async function submit(e?: Event): Promise<void> {
    e?.preventDefault();
    if (busy || pin === '') return;
    const sent = pin;
    pin = ''; busy = true; error = '';
    try {
      await store.verifyPin(sent);
      if (alive) store.settingsUnlocked = true;   // an answer after the page was left unlocks nothing
    } catch (x) { error = x instanceof Error ? x.message : String(x); }
    finally { busy = false; }
  }
  function digit(d: string): void { pin = keypadAppend(pin, d, PIN_MAX); error = ''; }
</script>

<form class="card gate" data-testid="settings-gate" onsubmit={submit}>
  <div class="card-title"><Icon name="lock" />Settings are locked</div>
  <div class="hint small">Enter the action PIN to open them.</div>
  <input type="password" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength={PIN_MAX} aria-label="Action PIN" placeholder="Action PIN" data-testid="settings-pin" disabled={busy} bind:this={field} bind:value={pin} oninput={() => (error = '')} />
  <div class="err" role="alert" data-testid="settings-pin-error">{error}</div>
  <div class="keys">
    {#each ['1', '2', '3', '4', '5', '6', '7', '8', '9'] as k (k)}<button type="button" class="key" disabled={busy} onclick={() => digit(k)}>{k}</button>{/each}
    <button type="button" class="key sub" aria-label="Delete" disabled={busy || pin === ''} onclick={() => (pin = keypadBackspace(pin))}><Icon name="backspace" /></button>
    <button type="button" class="key" disabled={busy} onclick={() => digit('0')}>0</button>
    <button type="submit" class="key go" aria-label="Unlock settings" disabled={busy || pin === ''}><Icon name="check" /></button>
  </div>
</form>

<style>
  .gate { width: 372px; max-width: 100%; margin: 0 auto; }
  input { width: 100%; min-height: 56px; border: 0; border-radius: 16px; padding: 0 16px; background: var(--sunken); color: var(--ink); font: inherit; font-size: 22px; text-align: center; user-select: text; -webkit-user-select: text; }
  input::placeholder { color: var(--muted); }
  .err { min-height: 22px; text-align: center; color: var(--danger); font-size: var(--fs-small); }
  .keys { display: grid; grid-template-columns: repeat(3, 1fr); gap: 12px; justify-items: center; }
  .key { width: 88px; max-width: 100%; height: 64px; border-radius: 32px; border: 0; cursor: pointer; font-size: 28px; font-weight: 300; display: grid; place-items: center; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .key:active { background: var(--glass-3); }
  .key.go { background: var(--accent); color: var(--on-accent); }
  .key.sub { color: var(--muted); }
  .key:disabled { opacity: .45; }
</style>
