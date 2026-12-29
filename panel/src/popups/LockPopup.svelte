<script lang="ts">
  // One door lock. The state shown is always the one Home Assistant reported; a request only adds "Locking…" / "Unlocking…" until that state changes, fails or times out.
  // The lock code and the action PIN live only in this component's inputs and in the one command that carries them: cleared when sent and when the popup closes.
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { lockBatteryLow, lockIcon, lockStateLabel, lockTone } from '../lib/locks';

  const HOLD_MS = 1000;
  let { id }: { id: number } = $props();
  const lock = $derived(store.data.locks.find((x) => x.id === id));
  const op = $derived(store.lockOps[id]);
  const pending = $derived(op?.phase === 'pending');
  const usable = $derived(!!lock?.online && store.online && !pending);
  const canLock = $derived(usable && lock?.state !== 'locked' && lock?.state !== 'locking');
  const alreadyOpen = $derived(!!lock && ['unlocked', 'unlocking', 'open', 'opening'].includes(lock.state));
  let code = $state(''), pin = $state('');
  const canUnlock = $derived(usable && !!lock?.canUnlock && !alreadyOpen && (!lock.needsPin || pin !== ''));

  let holding = $state(false), confirming = $state(false), hint = $state('');
  let timer: ReturnType<typeof setTimeout> | null = null;

  function release(): void { holding = false; if (timer) { clearTimeout(timer); timer = null; } }
  $effect(() => { if (!canUnlock) { release(); confirming = false; } });   // went offline, was unlocked elsewhere...: a hold or an open question ends
  $effect(() => { const lockId = id; return () => { release(); confirming = false; code = ''; pin = ''; hint = ''; store.clearLockError(lockId); }; });

  function down(e: PointerEvent): void {
    if (!canUnlock || !e.isPrimary || e.button !== 0) return;
    release(); hint = ''; holding = true;
    timer = setTimeout(() => { release(); unlock(); }, HOLD_MS);
  }
  function up(): void { if (holding) { release(); hint = 'Keep holding for a second to unlock.'; } }
  /** Enter, Space and screen readers press the button without a pointer: they get the two-step question. */
  function click(e: MouseEvent): void { if (e.detail === 0 && canUnlock) confirming = true; }

  function unlock(): void {
    if (!lock || !canUnlock) return;
    const c = code, p = pin;
    code = ''; pin = ''; hint = ''; confirming = false;
    store.unlockDoor(lock.id, c, lock.needsPin ? p : undefined);
  }
  function doLock(): void {
    if (!lock || !canLock) return;
    const c = code; code = ''; pin = ''; hint = ''; confirming = false;
    store.lockDoor(lock.id, c);
  }
  function onCode(e: Event): void {
    const el = e.currentTarget as HTMLInputElement;
    code = lock?.codeFormat === 'number' ? el.value.replace(/[^0-9]/g, '') : el.value;
    el.value = code;
  }
  const focus = (n: HTMLElement) => { n.focus({ preventScroll: true }); };
</script>
{#if lock}
  <div class="lockpop {lockTone(lock)}" data-testid="lock-popup">
    <div class="now">
      <span class="shape" class:open={lockTone(lock) === 'warn'} class:jam={lockTone(lock) === 'bad'}><Icon name={lockIcon(lock)} size="lg" /></span>
      <span class="state" role="status" data-testid="lock-state">{lockStateLabel(lock)}</span>
      <span class="facts">
        {#if lock.battery !== null && lock.battery !== undefined}<span class="pill" class:warn={lockBatteryLow(lock)} data-testid="lock-battery">{lockBatteryLow(lock) ? 'Low battery' : 'Battery'} {lock.battery} %</span>{/if}
        {#if lock.changedBy}<span class="hint small">Last changed by {lock.changedBy}</span>{/if}
      </span>
    </div>

    <div class="msg" aria-live="polite">
      {#if pending}<span data-testid="lock-pending">{op?.action === 'lock' ? 'Locking…' : 'Unlocking…'} Waiting for the lock.</span>
      {:else if op?.phase === 'failed'}<span class="err" role="alert" data-testid="lock-error">{op.error}</span>
      {:else if hint}<span class="hint">{hint}</span>{/if}
    </div>

    {#if lock.codeFormat}
      <label class="field"><span>Lock code</span>
        <input type="password" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="32" inputmode={lock.codeFormat === 'number' ? 'numeric' : 'text'} value={code} oninput={onCode} disabled={!usable} data-testid="lock-code" />
      </label>
    {/if}
    {#if lock.canUnlock && lock.needsPin && !alreadyOpen}
      <label class="field"><span>Action PIN (to unlock)</span>
        <input type="password" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="32" bind:value={pin} disabled={!usable} data-testid="lock-pin" />
      </label>
    {/if}

    <button class="btn primary big wide" disabled={!canLock} onclick={doLock} data-testid="lock-lock"><Icon name="lock" />Lock</button>

    {#if !lock.canUnlock}
      <p class="hint small note" data-testid="unlock-disabled">Unlocking from the panel is disabled in Admin.</p>
    {:else if confirming}
      <div class="ask" role="group" aria-label="Unlock {lock.name}?">
        <button class="btn big grow danger" disabled={!canUnlock} use:focus onclick={unlock} data-testid="unlock-confirm"><Icon name="unlock" />Confirm unlock</button>
        <button class="btn big" onclick={() => (confirming = false)}>Cancel</button>
      </div>
    {:else}
      <button class="btn big wide hold" class:holding style="--hold: {HOLD_MS}ms" disabled={!canUnlock} data-testid="unlock-hold" aria-label="Unlock {lock.name}, press and hold"
        onpointerdown={down} onpointerup={up} onpointerleave={up} onpointercancel={up} onclick={click} oncontextmenu={(e) => e.preventDefault()}>
        <span class="fill" aria-hidden="true"></span><span class="lbl"><Icon name="unlock" />Hold to unlock</span>
      </button>
      <button class="chip" disabled={!canUnlock} onclick={() => { hint = ''; confirming = true; }} data-testid="unlock-ask">Unlock…</button>
    {/if}
  </div>
{:else}<div class="empty">This lock is gone.</div>{/if}
<style>
  .lockpop { width: 340px; max-width: 100%; margin: 0 auto; display: flex; flex-direction: column; align-items: center; gap: var(--s3); --tone: var(--muted); }
  .ok { --tone: var(--ok); } .lockpop.warn { --tone: var(--warn); } .bad { --tone: var(--danger); }
  .now { display: flex; flex-direction: column; align-items: center; gap: var(--s2); }
  /* solid ring = locked, dashed = not locked, square = jammed: readable without colour */
  .shape { width: 96px; height: 96px; border-radius: 50%; display: grid; place-items: center; color: var(--tone); border: 3px solid var(--tone); }
  .shape.open { border-style: dashed; }
  .shape.jam { border-radius: 20px; background: var(--danger-soft); }
  .state { font-size: 30px; font-weight: 300; color: var(--tone); line-height: 1.1; }
  .facts { display: flex; flex-wrap: wrap; gap: var(--s2); align-items: center; justify-content: center; min-height: 24px; }
  .msg { min-height: 24px; text-align: center; font-size: var(--fs-small); }
  .err { color: var(--danger); }
  .field { width: 100%; display: flex; flex-direction: column; gap: 4px; font-size: var(--fs-small); color: var(--muted); }
  .field input { width: 100%; min-height: 52px; border: 0; border-radius: 16px; padding: 0 16px; background: var(--sunken); color: var(--ink); font: inherit; font-size: 20px; letter-spacing: 2px; user-select: text; -webkit-user-select: text; }
  .wide { width: 100%; }
  .grow { flex: 1; }
  .ask { width: 100%; display: flex; gap: var(--s2); }
  .danger { color: var(--warn); box-shadow: inset 0 0 0 2px var(--warn); }
  .danger:disabled { color: var(--disabled-fg); box-shadow: none; }
  .hold { position: relative; overflow: hidden; touch-action: none; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none; }
  .hold:active { transform: none; }
  .lbl { position: relative; display: inline-flex; align-items: center; gap: var(--s2); }
  /* the fill is progress, not decoration: it also runs in low-power and reduced-motion mode */
  .fill { position: absolute; inset: 0; background: var(--warn-soft); box-shadow: inset 0 0 0 2px var(--warn); transform: scaleX(0); transform-origin: left; }
  .holding .fill { transform: scaleX(1); transition: transform var(--hold) linear !important; }
  .note { margin: 0; text-align: center; }
</style>
