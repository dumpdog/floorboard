import { describe, expect, it } from 'vitest';
import { lineInActive, lineInChoices } from './line-in';
import type { SourceDef } from './protocol';

const src: SourceDef[] = [{ id: 'turntable', name: 'Turntable', kind: 'lineIn', icon: 'turntable' }, { id: 'x', name: 'Other', kind: 'other', icon: '' }];

describe('line-in choices on a room card', () => {
  it('offers the line-in sources on a speaker with a Home Assistant player', () => {
    expect(lineInChoices(src, { deviceClass: 'speaker' }, { kind: 'ha' }).map((s) => s.id)).toEqual(['turntable']);
    expect(lineInChoices(src, { deviceClass: '' }, { kind: 'ha', hasRemote: false })).toHaveLength(1);
  });
  it('offers nothing on a TV, a remote-controlled player, a Plexamp player, no player or no sources', () => {
    expect(lineInChoices(src, { deviceClass: 'tv' }, { kind: 'ha' })).toEqual([]);
    expect(lineInChoices(src, { deviceClass: 'speaker' }, { kind: 'ha', hasRemote: true })).toEqual([]);
    expect(lineInChoices(src, { deviceClass: 'speaker' }, { kind: 'plexamp' })).toEqual([]);
    expect(lineInChoices(src, { deviceClass: 'speaker' }, undefined)).toEqual([]);
    expect(lineInChoices(undefined, { deviceClass: 'speaker' }, { kind: 'ha' })).toEqual([]);
  });
  it('marks the source the player is playing', () => {
    expect(lineInActive({ sourceId: 'turntable', state: 'playing' }, src[0])).toBe(true);
    expect(lineInActive({ sourceId: 'turntable', state: 'paused' }, src[0])).toBe(true);
    expect(lineInActive({ sourceId: 'turntable', state: 'stopped' }, src[0])).toBe(false);
    expect(lineInActive({ sourceId: '', state: 'playing' }, src[0])).toBe(false);
    expect(lineInActive(undefined, src[0])).toBe(false);
  });
});
