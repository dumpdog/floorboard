import { store } from './store.svelte';
import { ui } from './ui.svelte';
import { RELOCK_MS, WALL_KEY, defaultWallPrefs, parseWallPrefs, saveWallPrefs, shouldBlockScreensaver, type WallDisplayPrefs } from './wall-display';

/** Wall display state of this device. App.svelte feeds it input events and the clock. */
class Wall {
  prefs = $state<WallDisplayPrefs>(defaultWallPrefs());
  /** The screensaver is up. */
  active = $state(false);
  private lastInput = Date.now();
  /** Last moment the screensaver was held back: the idle time starts again after it. */
  private lastBlocked = 0;

  constructor() { try { this.prefs = parseWallPrefs(localStorage.getItem(WALL_KEY)); } catch { /* storage may be blocked */ } }

  /** `keep` false changes the value without storing it (a slider being dragged). */
  set(patch: Partial<WallDisplayPrefs>, keep = true): void {
    // whoever switches the lock on is in the settings already: they stay open until the next lock
    if (patch.lockSettings && !this.prefs.lockSettings) store.settingsUnlocked = true;
    this.prefs = { ...this.prefs, ...patch };
    if (keep) saveWallPrefs(this.prefs);
  }

  get blocked(): boolean { return shouldBlockScreensaver(store.data.alarms, ui.popup); }
  /** Input has to be watched: for the screensaver, or to lock the settings again. */
  get watching(): boolean { return this.prefs.enabled || store.settingsUnlocked; }
  /** Settings ask for the action PIN. Without a PIN on the host there is nothing to check against, so they stay open. */
  get locked(): boolean { return this.prefs.lockSettings && store.hostState?.hasActionPin === true && !store.settingsUnlocked; }

  noteInput(): void { this.lastInput = Date.now(); }
  /** Start the screensaver (idle, or the preview button). Locks the settings. */
  show(): void {
    if (this.blocked) return;
    this.active = true;
    store.settingsUnlocked = false;
  }
  wake(): void { this.active = false; this.noteInput(); }

  /** Called about once a second while `watching`. */
  step(now: number): void {
    if (this.blocked) this.lastBlocked = now;
    if (store.settingsUnlocked && now - this.lastInput >= RELOCK_MS) store.settingsUnlocked = false;
    if (this.prefs.enabled && !this.active && now - Math.max(this.lastInput, this.lastBlocked) >= this.prefs.idleMinutes * 60_000) this.show();
  }
}

export const wall = new Wall();
