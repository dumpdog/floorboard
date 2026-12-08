// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { store } from './store.svelte';
import { headerKey, shuffleable } from './browse';
import type { Transport, TransportHandlers } from './transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
}

describe('player controls', () => {
  const t = new Fake();
  store.start(t);
  store.data.players.push({ id: 'p1', name: 'P', kind: 'player', online: true, state: 'playing', title: 'T', artist: '', album: '', artUrl: '', durationMs: 200000, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: true, canPrev: true, volume: 0.15 });

  it('seek sends the position in ms and updates the position at once', () => {
    store.playerSeek('p1', 0.25);
    const c = JSON.parse(t.sent[t.sent.length - 1]);
    expect(c).toMatchObject({ cmd: 'player.transport', player: 'p1', action: 'seek', positionMs: 50000 });
    expect(store.data.players[0].positionMs).toBe(50000);
  });
  it('seek ignores a player without a duration and clamps the fraction', () => {
    const n = t.sent.length;
    store.data.players[0].durationMs = 0; store.playerSeek('p1', 0.5); expect(t.sent.length).toBe(n);
    store.data.players[0].durationMs = 100000; store.playerSeek('p1', 3);
    expect(JSON.parse(t.sent[t.sent.length - 1]).positionMs).toBe(100000);
  });
  it('stop is a transport command', () => {
    store.playerTransport('p1', 'stop');
    expect(JSON.parse(t.sent[t.sent.length - 1])).toMatchObject({ cmd: 'player.transport', action: 'stop' });
  });
  it('player volume 0 (mute-like) is sent with the final value', () => {
    store.playerVolume('p1', 0, true);
    expect(JSON.parse(t.sent[t.sent.length - 1])).toMatchObject({ cmd: 'player.volume', player: 'p1', volume: 0 });
  });
  it('header keys and shuffleable items', () => {
    expect(headerKey('album/12')).toBe('album:12'); expect(headerKey('playlist/3')).toBe('playlist:3'); expect(headerKey('artist/9')).toBe('artist:9');
    expect(headerKey('albums')).toBe(''); expect(headerKey('queue')).toBe('');
    expect(shuffleable('album:1')).toBe(true); expect(shuffleable('track:1@album:2')).toBe(false); expect(shuffleable(undefined)).toBe(false);
  });
});
