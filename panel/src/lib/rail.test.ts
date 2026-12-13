import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RAIL_HOLD_MS, RAIL_MOVE_TOL, createRailHold } from './rail';

describe('rail press-and-hold controller', () => {
  beforeEach(() => { vi.useFakeTimers(); });
  afterEach(() => { vi.useRealTimers(); });

  it('treats a short tap (< RAIL_HOLD_MS) as a normal click and keeps popout closed', () => {
    const events: Array<[boolean, string | null]> = [];
    const rail = createRailHold({ onChange: (open, id) => events.push([open, id]) });

    rail.down('home', 20, 40, 1);
    vi.advanceTimersByTime(RAIL_HOLD_MS - 1);
    expect(rail.isOpen()).toBe(false);

    rail.up(1);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(false);
    expect(rail.activeId()).toBeNull();
    expect(rail.shouldHandleClick()).toBe(true);
    expect(events).toEqual([]);
  });

  it('opens popout on hold (>= RAIL_HOLD_MS), keeps it open on up, and suppresses only the trailing click', () => {
    const events: Array<[boolean, string | null]> = [];
    const rail = createRailHold({ onChange: (open, id) => events.push([open, id]) });

    rail.down('devices', 20, 80, 1);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(true);
    expect(rail.activeId()).toBe('devices');
    expect(events).toEqual([[true, 'devices']]);

    // moving after open does not close the popout
    rail.move(120, 200, 1);
    rail.up(1);
    expect(rail.isOpen()).toBe(true);

    // trailing synthetic click on the rail button is swallowed once
    expect(rail.shouldHandleClick()).toBe(false);
    // subsequent normal tap is handled normally
    expect(rail.shouldHandleClick()).toBe(true);
    rail.down('media', 20, 120, 2);
    vi.advanceTimersByTime(50);
    rail.up(2);
    expect(rail.shouldHandleClick()).toBe(true);
  });

  it('cancels hold when pointer drags farther than RAIL_MOVE_TOL before RAIL_HOLD_MS', () => {
    const rail = createRailHold();

    // movement within tolerance (<= RAIL_MOVE_TOL) does not cancel
    rail.down('media', 10, 10, 1);
    rail.move(10 + RAIL_MOVE_TOL, 10, 1);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(true);

    rail.close();
    expect(rail.isOpen()).toBe(false);

    // movement past tolerance (> RAIL_MOVE_TOL) cancels hold
    rail.down('security', 10, 10, 2);
    vi.advanceTimersByTime(100);
    rail.move(10 + RAIL_MOVE_TOL + 1, 10, 2);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(false);

    rail.up(2);
    expect(rail.shouldHandleClick()).toBe(true);
  });

  it('ignores move/up/cancel events from unrelated pointers', () => {
    const rail = createRailHold();

    rail.down('home', 10, 10, 1);
    rail.move(500, 500, 2);
    rail.up(2);
    rail.cancel(2);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(true);
  });

  it('cancels a pending hold cleanly on cancel() before timeout', () => {
    const rail = createRailHold();

    rail.down('climate', 15, 25, 1);
    vi.advanceTimersByTime(RAIL_HOLD_MS / 2);
    rail.cancel(1);
    vi.advanceTimersByTime(RAIL_HOLD_MS);

    expect(rail.isOpen()).toBe(false);
    expect(rail.shouldHandleClick()).toBe(true);
  });

  it('closes an open popout on close() and cleans up pending timers on destroy()', () => {
    const events: Array<[boolean, string | null]> = [];
    const rail = createRailHold({ onChange: (open, id) => events.push([open, id]) });

    rail.down('home', 0, 0, 1);
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(true);

    rail.close();
    expect(rail.isOpen()).toBe(false);
    expect(rail.activeId()).toBeNull();
    // closing when already closed is a no-op
    rail.close();
    expect(events).toEqual([[true, 'home'], [false, null]]);

    // destroy cancels a pending hold timer without firing onChange
    rail.down('media', 0, 0, 2);
    vi.advanceTimersByTime(RAIL_HOLD_MS / 2);
    rail.destroy();
    vi.advanceTimersByTime(RAIL_HOLD_MS);
    expect(rail.isOpen()).toBe(false);
    expect(events).toEqual([[true, 'home'], [false, null]]);
  });

  it('supports custom injected timers (including handle 0)', () => {
    const cleared: unknown[] = [];
    let pending: (() => void) | null = null;
    const rail = createRailHold({
      setTimer: (fn) => { pending = fn; return 0; },
      clearTimer: (h) => { cleared.push(h); pending = null; },
    });

    rail.down('home', 0, 0, 1);
    rail.cancel(1);
    expect(cleared).toEqual([0]);
    expect(pending).toBeNull();
  });
});
