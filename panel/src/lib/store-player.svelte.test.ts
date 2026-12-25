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

describe('media grouping and relative volume', () => {
  const t = new Fake();
  const dev = (id: number, canGroup: boolean) => ({ id, roomId: id, name: 'R' + id, power: 'on' as const, sourceId: 0, volume: 0, muted: false, volumeControl: 'relative' as const, sources: [], canGroup, groupId: 'g1' });
  const last = () => JSON.parse(t.sent[t.sent.length - 1]);

  it('volume step is a command', () => {
    store.start(t); store.data.media = [dev(1, true), dev(2, false)];
    store.mediaVolumeStep(1, 'up');
    expect(last()).toMatchObject({ cmd: 'media.volumeStep', id: 1, dir: 'up' });
  });
  it('a groupable speaker that leaves stays on, another room is switched off', () => {
    store.mediaLeave(1); store.mediaLeave(2);
    expect(store.data.media.map((m) => [m.power, m.groupId])).toEqual([['on', ''], ['off', '']]);
  });
  it('a join without a source is media.join', () => {
    store.applyZoneOps([{ op: 'join', id: 1, targetId: 2 }]);
    expect(last()).toMatchObject({ cmd: 'media.join', id: 1, targetId: 2 });
  });
});

describe('switching media off', () => {
  const t = new Fake();
  const room = (id: number, extra: object) => ({ id, roomId: 1, name: 'M' + id, power: 'on' as const, sourceId: 0, volume: 0, muted: false, volumeControl: 'none' as const, sources: [] as { id: number; name: string }[], ...extra });
  const player = (id: string, extra: object = {}) => ({ id, name: id, kind: 'ha', online: true, state: 'playing' as const, title: 'T', artist: '', album: '', artUrl: '', durationMs: 9000, positionMs: 4000, positionAt: 0, shuffle: false, repeat: 'off' as const, canNext: true, canPrev: true, volume: null, ...extra });
  const states = () => store.data.players.map((p) => [p.state, p.positionMs]);
  const tv = room(1, { deviceClass: 'tv', playerId: 'tv' });
  const speaker = room(2, { deviceClass: 'speaker', canPower: false, playerId: 'spk', sourceId: 5, sources: [{ id: 5, name: 'TV' }] });

  it('stops the TV and the speaker that carries its sound', () => {
    store.start(t);
    store.data.media = [{ ...tv }, { ...speaker }]; store.data.players = [player('tv'), player('spk')];
    store.mediaPower(1, false);
    expect(states()).toEqual([['stopped', 0], ['stopped', 0]]);
  });
  it('leaves a speaker that plays music, and a player other rooms still play', () => {
    store.data.media = [{ ...tv }, { ...speaker, sourceId: 0 }]; store.data.players = [player('tv'), player('spk')];
    store.mediaPower(1, false);
    expect(states()).toEqual([['stopped', 0], ['playing', 4000]]);
    store.data.media = [room(3, { playerId: 'z' }), room(4, { roomId: 2, playerId: 'z' })]; store.data.players = [player('z')];
    store.mediaPower(3, false);
    expect(states()).toEqual([['playing', 4000]]);
    store.mediaPower(4, false);
    expect(states()).toEqual([['stopped', 0]]);
  });
  it('a stop shows at once', () => {
    store.data.players = [player('p9')];
    store.playerTransport('p9', 'stop');
    expect(states()).toEqual([['stopped', 0]]);
  });
});
