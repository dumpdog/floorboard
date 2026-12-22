<script lang="ts">
  // Code entry for arming and disarming. The code lives only in this component's `code` and in the one command that carries it:
  // it is cleared the moment it is sent, on close, and never goes into a URL, storage or a log.
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { alarmLook, keypadAppend, keypadBackspace, maskCode, modeLabel, sanitizeCode } from '../lib/security';

  let { alarmId, action, mode }: { alarmId: number; action: 'arm' | 'disarm'; mode?: string } = $props();
  const alarm = $derived(store.data.alarms.find((a) => a.id === alarmId));
  const numeric = $derived(alarm?.codeFormat !== 'text');
  let code = $state('');
  let busy = $state(false);
  let error = $state('');
  let shake = $state(false);
  const what = $derived(action === 'disarm' ? 'Disarm' : 'Arm ' + modeLabel(mode ?? ''));

  $effect(() => () => { code = ''; });   // wiped when the popup goes away

  async function submit(): Promise<void> {
    const a = alarm;
    if (!a || busy || code === '') return;
    const sent = sanitizeCode(code, a.codeFormat);
    code = ''; busy = true; error = '';
    try {
      if (action === 'disarm') await store.alarmDisarm(a.id, sent); else await store.alarmArm(a.id, mode ?? 'away', sent);
      ui.close();
    } catch (e) {
      error = e instanceof Error ? e.message : String(e);
      shake = true; setTimeout(() => { shake = false; }, 400);
    } finally { busy = false; }
  }
  function digit(d: string): void { if (!busy) { code = keypadAppend(code, d); error = ''; } }
  function back(): void { if (!busy) code = keypadBackspace(code); }
  function onText(e: Event): void { code = (e.currentTarget as HTMLInputElement).value; error = ''; }
  function onKey(e: KeyboardEvent): void {
    if (e.key === 'Enter') {
      if ((e.target as HTMLElement | null)?.closest('button')) return;   // Enter on a focused key presses that key
      e.preventDefault(); void submit();
    }
    else if (numeric && /^[0-9]$/.test(e.key)) digit(e.key);
    else if (numeric && e.key === 'Backspace') back();
  }
</script>
<svelte:window onkeydown={onKey} />
<div class="kp" data-testid="keypad">
  <div class="what"><span>{what}</span>{#if alarm}<span class="hint small">{alarm.name} · {alarmLook(alarm.state).label}</span>{/if}</div>
  {#if numeric}
    <div class="dots" class:shake aria-label="Code, {code.length} digits entered" role="status">{#if code}{maskCode(code)}{:else}<span class="hint">Enter code</span>{/if}</div>
  {:else}
    <input class="txt" class:shake type="password" autocomplete="off" autocapitalize="off" spellcheck="false" aria-label="Code" placeholder="Enter code" value={code} oninput={onText} disabled={busy} />
  {/if}
  <div class="err" role="alert" aria-live="assertive">{error}</div>
  {#if numeric}
    <div class="keys">
      {#each ['1', '2', '3', '4', '5', '6', '7', '8', '9'] as k (k)}<button class="key" disabled={busy} onclick={() => digit(k)}>{k}</button>{/each}
      <button class="key sub" aria-label="Delete" disabled={busy || code === ''} onclick={back}><Icon name="backspace" /></button>
      <button class="key" disabled={busy} onclick={() => digit('0')}>0</button>
      <button class="key go" aria-label={what} disabled={busy || code === ''} onclick={submit}><Icon name="check" /></button>
    </div>
  {:else}
    <button class="btn primary big wide" disabled={busy || code === ''} onclick={submit}>{what}</button>
  {/if}
  {#if busy}<div class="hint small">Sending...</div>{/if}
</div>
<style>
  .kp { width: 340px; max-width: 100%; margin: 0 auto; display: flex; flex-direction: column; gap: var(--s3); align-items: stretch; }
  .what { display: flex; flex-direction: column; align-items: center; font-size: 22px; font-weight: 400; }
  .dots, .txt { min-height: 64px; border-radius: 20px; background: var(--sunken); display: grid; place-items: center; font-size: 34px; letter-spacing: 8px; color: var(--ink); text-align: center; border: 0; font-family: inherit; user-select: text; -webkit-user-select: text; }
  .dots .hint { font-size: 18px; letter-spacing: 0; }
  .txt { font-size: 24px; letter-spacing: 2px; padding: 0 16px; }
  .txt::placeholder { color: var(--muted); letter-spacing: 0; }
  .err { min-height: 22px; text-align: center; color: var(--danger); font-size: var(--fs-small); }
  .keys { display: grid; grid-template-columns: repeat(3, 1fr); gap: 12px; justify-items: center; }
  .key { width: 88px; height: 72px; border-radius: 36px; border: 0; cursor: pointer; font-size: 30px; font-weight: 300; display: grid; place-items: center; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring), background-color .15s; }
  .key:active { background: var(--glass-3); transform: scale(.94); }
  .key.go { background: var(--accent); color: var(--on-accent); }
  .key.sub { color: var(--muted); }
  .key:disabled { opacity: .45; }
  .wide { width: 100%; }
  .shake { animation: shake .4s; }
  @keyframes shake { 20%, 60% { transform: translateX(-8px); } 40%, 80% { transform: translateX(8px); } }
  @media (prefers-reduced-motion: reduce) { .shake { animation: none; } .key { transition: none; } }
</style>
