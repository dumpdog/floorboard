import { describe, expect, it } from 'vitest';
import { rowOverflows, scrollEdges } from './nav';

describe('nav row fit', () => {
  it('does not scroll when the items fit, ignoring sub-pixel rounding', () => {
    expect(rowOverflows(374, 374)).toBe(false);
    expect(rowOverflows(374, 375)).toBe(false);
  });
  it('scrolls when the items are wider than the bar', () => {
    expect(rowOverflows(300, 360)).toBe(true);
    expect(scrollEdges(0, 300, 360)).toEqual({ start: false, end: true });
  });
});
