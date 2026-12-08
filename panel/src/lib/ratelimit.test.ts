import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RateLimited } from './ratelimit';

describe('RateLimited', () => {
  beforeEach(() => { vi.useFakeTimers(); vi.setSystemTime(0); });
  afterEach(() => { vi.useRealTimers(); });

  it('sends the first value at once, then at most every 150 ms, and always the final value', () => {
    const sent: number[] = []; const r = new RateLimited<number>((v) => sent.push(v), 150);
    r.push(1); expect(sent).toEqual([1]);
    for (let t = 10; t <= 140; t += 10) { vi.advanceTimersByTime(10); r.push(t); }   // 14 pushes inside 150 ms
    expect(sent).toEqual([1]);
    vi.advanceTimersByTime(20); expect(sent).toEqual([1, 140]);
    r.push(999); vi.advanceTimersByTime(10); expect(sent).toEqual([1, 140]);   // still inside the window
    r.flush(); expect(sent).toEqual([1, 140, 999]);
  });

  it('flush with nothing pending sends nothing', () => {
    const sent: number[] = []; const r = new RateLimited<number>((v) => sent.push(v)); r.push(1); r.flush(); expect(sent).toEqual([1]);
  });

  it('a long drag sends about one value per 150 ms', () => {
    const sent: number[] = []; const r = new RateLimited<number>((v) => sent.push(v), 150);
    let last = 0;
    for (let t = 0; t < 1500; t += 16) { r.push(t); last = t; vi.advanceTimersByTime(16); }
    vi.advanceTimersByTime(200); r.flush();
    expect(sent.length).toBeLessThanOrEqual(12); expect(sent.length).toBeGreaterThanOrEqual(8); expect(sent[sent.length - 1]).toBe(last);
  });
});
