/** Press-and-hold duration (ms) before the navigation icon rail opens its labeled popout. */
export const RAIL_HOLD_MS = 380;
/** Pointer movement tolerance (CSS px) before a pending rail hold is cancelled. */
export const RAIL_MOVE_TOL = 10;

export interface RailHoldOptions {
  holdMs?: number;
  moveTol?: number;
  onChange?: (open: boolean, activeId: string | null) => void;
  setTimer?: (fn: () => void, ms: number) => unknown;
  clearTimer?: (handle: unknown) => void;
}

export interface RailHold {
  down(id: string, x: number, y: number, pointerId?: number): void;
  move(x: number, y: number, pointerId?: number): void;
  up(pointerId?: number): void;
  cancel(pointerId?: number): void;
  shouldHandleClick(): boolean;
  close(): void;
  isOpen(): boolean;
  activeId(): string | null;
  destroy(): void;
}

/** Pure press-and-hold popout controller for the left navigation icon rail. */
export function createRailHold(opts: RailHoldOptions = {}): RailHold {
  const holdMs = opts.holdMs ?? RAIL_HOLD_MS;
  const moveTol = opts.moveTol ?? RAIL_MOVE_TOL;
  const setTimer = opts.setTimer ?? ((fn, ms) => setTimeout(fn, ms));
  const clearTimer = opts.clearTimer ?? ((h) => clearTimeout(h as ReturnType<typeof setTimeout>));

  let open = false;
  let heldId: string | null = null;
  let pendingId: string | null = null;
  let activePointer: number | null = null;
  let startX = 0;
  let startY = 0;
  let timer: unknown = null;
  let hasTimer = false;
  let heldThisPress = false;
  let suppressNextClick = false;

  const stopTimer = () => {
    if (!hasTimer) return;
    clearTimer(timer);
    timer = null;
    hasTimer = false;
  };

  const matchesPointer = (pointerId?: number) =>
    pointerId === undefined || activePointer === null || pointerId === activePointer;

  const resetPress = () => {
    stopTimer();
    activePointer = null;
    pendingId = null;
    heldThisPress = false;
  };

  return {
    down(id, x, y, pointerId) {
      resetPress();
      suppressNextClick = false;
      if (open) return;
      activePointer = pointerId ?? null;
      pendingId = id;
      startX = x;
      startY = y;
      hasTimer = true;
      const handle = setTimer(() => {
        timer = null;
        hasTimer = false;
        heldThisPress = true;
        suppressNextClick = true;
        open = true;
        heldId = pendingId;
        opts.onChange?.(true, heldId);
      }, holdMs);
      if (hasTimer) timer = handle;
    },

    move(x, y, pointerId) {
      if (!hasTimer || open || !matchesPointer(pointerId)) return;
      if (Math.hypot(x - startX, y - startY) > moveTol) resetPress();
    },

    up(pointerId) {
      if (!matchesPointer(pointerId)) return;
      const fired = heldThisPress;
      resetPress();
      if (fired) suppressNextClick = true;
    },

    cancel(pointerId) {
      if (!matchesPointer(pointerId)) return;
      resetPress();
    },

    shouldHandleClick() {
      if (!suppressNextClick) return true;
      suppressNextClick = false;
      return false;
    },

    close() {
      resetPress();
      suppressNextClick = false;
      if (!open) return;
      open = false;
      heldId = null;
      opts.onChange?.(false, null);
    },

    isOpen() { return open; },

    activeId() { return heldId; },

    destroy() {
      resetPress();
      suppressNextClick = false;
      open = false;
      heldId = null;
    },
  };
}
