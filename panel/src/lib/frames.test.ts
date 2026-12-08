import { describe, expect, it } from 'vitest';
import { FrameAssembler } from './frames';

const f = (id: number, part: number, parts: number, chunk: string) => `HP1|${id}|${part}|${parts}|${chunk}`;

describe('FrameAssembler', () => {
  it('returns a single-frame message', () => { expect(new FrameAssembler().push(f(1, 1, 1, '{"a":1}'))).toBe('{"a":1}'); });
  it('reassembles parts and keeps pipes in the payload', () => {
    const a = new FrameAssembler();
    expect(a.push(f(2, 1, 3, 'a|b'))).toBeNull();
    expect(a.push(f(2, 2, 3, '|c'))).toBeNull();
    expect(a.push(f(2, 3, 3, 'd'))).toBe('a|b|cd');
    expect(a.needHello).toBe(false);
  });
  it('flags a gap', () => {
    const a = new FrameAssembler(); a.push(f(3, 1, 3, 'x'));
    expect(a.push(f(3, 3, 3, 'z'))).toBeNull(); expect(a.needHello).toBe(true);
  });
  it('flags a new message before completion', () => {
    const a = new FrameAssembler(); a.push(f(4, 1, 2, 'x')); a.push(f(5, 1, 1, '{}')); expect(a.needHello).toBe(true);
  });
  it('flags joining mid-message and ignores junk', () => {
    const a = new FrameAssembler(); expect(a.push('junk')).toBeNull(); expect(a.needHello).toBe(false);
    expect(a.push(f(6, 2, 2, 'x'))).toBeNull(); expect(a.needHello).toBe(true);
  });
});

import { encodeFrames } from './frames';
describe('encodeFrames (uplink)', () => {
  it('round-trips through FrameAssembler, including pipes and long text', () => {
    const text = JSON.stringify({ cmd: 'floorplan.save', json: 'a|b|' + 'x'.repeat(9000) });
    const fr = encodeFrames(7, text, 2500); expect(fr.length).toBeGreaterThan(3);
    expect(fr.every((x) => x.length <= 2500 + 20)).toBe(true);
    const a = new FrameAssembler(); let out: string | null = null; for (const x of fr) out = a.push(x);
    expect(out).toBe(text); expect(a.needHello).toBe(false);
  });
  it('does not split a surrogate pair and gives one frame for short text', () => {
    const text = 'aaa\u{1F600}bbb'; const fr = encodeFrames(1, text, 4);
    const a = new FrameAssembler(); let out: string | null = null; for (const x of fr) out = a.push(x);
    expect(out).toBe(text); expect(encodeFrames(2, '{}')).toEqual(['HP1|2|1|1|{}']);
  });
});
