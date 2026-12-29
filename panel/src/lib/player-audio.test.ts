import { describe, expect, it, vi } from 'vitest';
import { formatAudioValue, fromFraction, hasSound, keyStep, optionLabel, toFraction } from './player-audio';
import type { Player, PlayerAudioSetting } from './protocol';
import { store } from './store.svelte';

const bass: PlayerAudioSetting = { key: 'bass', label: 'Bass', type: 'number', value: 2, min: -10, max: 10, step: 1 };

describe('sound settings', () => {
  it('shows the button only with settings', () => {
    expect(hasSound(undefined)).toBe(false); expect(hasSound({})).toBe(false); expect(hasSound({ audio: [] })).toBe(false); expect(hasSound({ audio: [bass] })).toBe(true);
  });
  it('maps values to slider positions and back in whole steps', () => {
    expect(toFraction(bass, 0)).toBe(0.5); expect(toFraction(bass, 99)).toBe(1);
    for (let v = -10; v <= 10; v++) expect(fromFraction(bass, toFraction(bass, v))).toBe(v);
    expect(fromFraction(bass, 0.52)).toBe(0); expect(fromFraction({ min: 0, max: 1, step: 0.1 }, 0.3)).toBe(0.3);
    expect(fromFraction({ min: 0, max: 10, step: 4 }, 1)).toBeLessThanOrEqual(10);
    expect(toFraction({ min: 3, max: 3 }, 3)).toBe(0);
  });
  it('moves at least one step per arrow key', () => {
    for (const r of [bass, { min: 0, max: 5, step: 1 }, { min: -15, max: 15, step: 1 }]) expect(fromFraction(r, keyStep(r))).toBeGreaterThan(r.min!);
    expect(keyStep({ min: -100, max: 100, step: 1 })).toBe(0.05);
  });
  it('formats values and options', () => {
    expect(formatAudioValue(bass)).toBe('+2'); expect(formatAudioValue({ ...bass, value: -3 })).toBe('\u22123'); expect(formatAudioValue({ ...bass, value: 0 })).toBe('0');
    expect(formatAudioValue({ ...bass, min: 0, value: 4 })).toBe('4');
    expect(optionLabel('very_high')).toBe('Very high');
  });
});

describe('store.setPlayerAudio', () => {
  it('is optimistic, rate limits a drag and always sends the last value', () => {
    vi.useFakeTimers();
    store.data.players = [{ id: 'spk', audio: [{ ...bass }] } as unknown as Player];
    const sent: unknown[] = []; const spy = vi.spyOn(store, 'send').mockImplementation((c) => { sent.push('value' in c ? c.value : c); });
    store.setPlayerAudio('spk', 'bass', 3, false); store.setPlayerAudio('spk', 'bass', 3, false); store.setPlayerAudio('spk', 'bass', 4, false); store.setPlayerAudio('spk', 'bass', 5, false);
    expect(store.data.players[0].audio![0].value).toBe(5); expect(sent).toEqual([3]);
    store.setPlayerAudio('spk', 'bass', 5, true); expect(sent).toEqual([3, 5]);
    vi.advanceTimersByTime(1000); store.setPlayerAudio('spk', 'nope', 1); store.setPlayerAudio('nope', 'bass', 1);
    expect(sent).toEqual([3, 5]);
    spy.mockRestore(); vi.useRealTimers();
  });
});
