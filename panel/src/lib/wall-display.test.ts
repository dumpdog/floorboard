import { afterEach, describe, expect, it, vi } from 'vitest';
import { AWAKE_DIM_FACTOR, DRIFT_PX, WALL_KEY, burnInOffset, defaultWallPrefs, dimLevel, isInDimWindow, parseWallPrefs, saveWallPrefs, shouldBlockScreensaver } from './wall-display';

const at = (hhmm: string, s = 0) => { const [h, m] = hhmm.split(':').map(Number); return new Date(2026, 0, 15, h, m, s); };

describe('isInDimWindow', () => {
  it.each([['21:59', false], ['22:00', true], ['23:59', true], ['00:00', true], ['06:59', true], ['07:00', false], ['12:00', false]])('overnight 22:00-07:00 at %s: %s', (t, want) => {
    expect(isInDimWindow(at(t), '22:00', '07:00')).toBe(want);
  });
  it.each([['12:59', false], ['13:00', true], ['14:59', true], ['15:00', false], ['02:00', false]])('same day 13:00-15:00 at %s: %s', (t, want) => {
    expect(isInDimWindow(at(t), '13:00', '15:00')).toBe(want);
  });
  it('counts the whole last minute', () => { expect(isInDimWindow(at('06:59', 59), '22:00', '07:00')).toBe(true); });
  it('is never on for equal or invalid times', () => {
    expect(isInDimWindow(at('08:00'), '08:00', '08:00')).toBe(false);
    for (const bad of ['', '24:00', '7:00', '12:60', 'x']) { expect(isInDimWindow(at('23:00'), '22:00', bad)).toBe(false); expect(isInDimWindow(at('23:00'), bad, '07:00')).toBe(false); }
  });
});

describe('dimLevel', () => {
  const p = { ...defaultWallPrefs(), dimEnabled: true, dimOpacity: 0.6 };
  it('is full behind the screensaver and lighter while in use', () => {
    expect(dimLevel(p, at('23:00'), true)).toBe(0.6);
    expect(dimLevel(p, at('23:00'), false)).toBeCloseTo(0.6 * AWAKE_DIM_FACTOR);
  });
  it('is off outside the window and when switched off', () => {
    expect(dimLevel(p, at('12:00'), true)).toBe(0);
    expect(dimLevel({ ...p, dimEnabled: false }, at('23:00'), true)).toBe(0);
  });
});

describe('shouldBlockScreensaver', () => {
  it.each(['triggered', 'pending', 'arming', 'disarming'])('blocks while an alarm is %s', (state) => {
    expect(shouldBlockScreensaver([{ state: 'disarmed' }, { state }], null)).toBe(true);
  });
  it.each(['disarmed', 'armed_away', 'armed_home', 'armed_night', 'unavailable'])('does not block for %s', (state) => {
    expect(shouldBlockScreensaver([{ state }], null)).toBe(false);
  });
  it('blocks for the security popups only', () => {
    expect(shouldBlockScreensaver([], { t: 'keypad', alarmId: 1, action: 'disarm' })).toBe(true);
    expect(shouldBlockScreensaver([], { t: 'lock', id: 1 })).toBe(true);
    expect(shouldBlockScreensaver([], { t: 'cover', id: 1 })).toBe(true);
    expect(shouldBlockScreensaver([], { t: 'room', roomId: 1 })).toBe(false);
    expect(shouldBlockScreensaver([], null)).toBe(false);
  });
});

describe('burnInOffset', () => {
  const start = Math.floor(at('12:00').getTime() / 60_000), day = Array.from({ length: 1440 }, (_, i) => burnInOffset(start + i));
  it('stays in bounds, moves gently and is deterministic', () => {
    day.forEach((o, i) => {
      expect(Math.max(Math.abs(o.x), Math.abs(o.y))).toBeLessThanOrEqual(DRIFT_PX);
      if (i) expect(Math.hypot(o.x - day[i - 1].x, o.y - day[i - 1].y)).toBeLessThan(10);
    });
    expect(burnInOffset(start + 5)).toEqual(day[5]);
  });
  it('really visits many places', () => { expect(new Set(day.map((o) => o.x + ',' + o.y)).size).toBeGreaterThan(200); });
  it('is centred in low-power mode', () => { for (let m = 0; m < 50; m++) expect(burnInOffset(start + m, true)).toEqual({ x: 0, y: 0 }); });
});

describe('prefs', () => {
  const parse = (o: unknown) => parseWallPrefs(JSON.stringify(o));
  it('is off by default and survives junk', () => {
    expect(defaultWallPrefs()).toMatchObject({ enabled: false, dimEnabled: false, lockSettings: false, idleMinutes: 5 });
    for (const raw of [null, undefined, '', '{', 'null', '5', '[]']) expect(parseWallPrefs(raw)).toEqual(defaultWallPrefs());
    expect(parse({ enabled: 'yes', idleMinutes: '5', showWeather: 0, dimStart: '25:00', dimEnd: 7, dimOpacity: null, lockSettings: 1 })).toEqual(defaultWallPrefs());
  });
  it('keeps the values it knows', () => {
    const p = { enabled: true, idleMinutes: 10, showWeather: false, showMedia: false, dimEnabled: true, dimStart: '13:00', dimEnd: '15:30', dimOpacity: 0.4, lockSettings: true };
    expect(parse({ ...p, extra: 1 })).toEqual(p);
  });
  it('clamps the dim level and picks the nearest idle time', () => {
    expect(parse({ dimOpacity: 1 }).dimOpacity).toBe(0.85); expect(parse({ dimOpacity: 0 }).dimOpacity).toBe(0.2);
    expect(parse({ idleMinutes: 0 }).idleMinutes).toBe(1); expect(parse({ idleMinutes: 99 }).idleMinutes).toBe(15); expect(parse({ idleMinutes: 9 }).idleMinutes).toBe(10);
  });
  describe('saving', () => {
    afterEach(() => { vi.unstubAllGlobals(); });
    it('round trips', () => {
      const m = new Map<string, string>(); vi.stubGlobal('localStorage', { setItem: (k: string, v: string) => m.set(k, v) });
      const p = { ...defaultWallPrefs(), enabled: true, idleMinutes: 2 }; saveWallPrefs(p);
      expect(parseWallPrefs(m.get(WALL_KEY))).toEqual(p);
    });
    it('does not throw when storage is blocked', () => {
      vi.stubGlobal('localStorage', { setItem: () => { throw new Error('blocked'); } });
      expect(() => saveWallPrefs(defaultWallPrefs())).not.toThrow();
    });
  });
});
