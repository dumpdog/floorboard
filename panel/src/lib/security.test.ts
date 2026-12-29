// @vitest-environment happy-dom
import { describe, expect, it, vi } from 'vitest';
import { applyDelta, applySnapshot, emptyModel } from './model';
import type { Alarm, Camera, SecuritySensor, Snapshot } from './protocol';
import {
  alarmLook, armCommand, clampZoom, detectionText, detectionViews, detectionWhen, disarmCommand, keypadAppend, keypadBackspace, maskCode, needsCode, orderedModes, sanitizeCode, securityLevel, SecurityRequests,
  sensorState, snapshotInterval, snapshotSrc, sortSensors, RECENT_DETECTION_MS, zoomTo,
} from './security';
import { store } from './store.svelte';
import type { Transport, TransportHandlers } from './transport';

const cam: Camera = { id: 1, name: 'Front', roomId: 1, online: true, state: 'idle', stream: true, snapshotUrl: '/api/camera/1/snapshot', streamUrl: '/api/camera/1/mjpeg' };
const alarm: Alarm = { id: 2, name: 'House', roomId: 1, online: true, state: 'disarmed', codeFormat: 'number', codeArmRequired: true, modes: ['night', 'away', 'home'], changedBy: null };
const sensor: SecuritySensor = { id: 3, name: 'Back Door', roomId: 1, online: true, class: 'door', on: false };
const snap = (extra: Partial<Snapshot> = {}): Snapshot => ({ v: 1, type: 'snapshot', seq: 5, rooms: [{ id: 1, name: 'Hall' }], lights: [], scenes: [], media: [], players: [], ...extra });

describe('security model', () => {
  it('a snapshot without the arrays (older host) gives empty lists', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(m.cameras).toEqual([]); expect(m.alarms).toEqual([]); expect(m.sensors).toEqual([]);
  });
  it('applies camera, alarm and sensor deltas', () => {
    const m = emptyModel(); applySnapshot(m, snap({ cameras: [{ ...cam }], alarms: [{ ...alarm }], sensors: [{ ...sensor }] }));
    const r = applyDelta(m, { v: 1, type: 'delta', seq: 6, changes: [
      { k: 'camera', id: 1, prop: 'online', value: false }, { k: 'alarm', id: 2, prop: 'state', value: 'armed_away' },
      { k: 'alarm', id: 2, prop: 'changedBy', value: 'Sam' }, { k: 'sensor', id: 3, prop: 'on', value: true },
    ] });
    expect(r).toBe('ok');
    expect(m.cameras[0].online).toBe(false); expect(m.alarms[0].state).toBe('armed_away'); expect(m.alarms[0].changedBy).toBe('Sam'); expect(m.sensors[0].on).toBe(true);
  });
  it('a delta for an unknown security id asks for a hello, a removal drops the entry', () => {
    const m = emptyModel(); applySnapshot(m, snap({ sensors: [{ ...sensor }] }));
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 6, changes: [{ k: 'sensor', id: 99, prop: 'on', value: true }] })).toBe('unknown');
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 7, changes: [{ k: 'sensor', id: 3, prop: '_removed', value: null }] })).toBe('ok');
    expect(m.sensors).toHaveLength(0);
  });
});

describe('alarm look and codes', () => {
  it('maps states to tones', () => {
    expect(alarmLook('disarmed').tone).toBe('ok'); expect(alarmLook('armed_home').tone).toBe('accent');
    expect(alarmLook('arming').tone).toBe('warn'); expect(alarmLook('triggered').tone).toBe('bad');
    expect(alarmLook('armed_away', false).label).toBe('Unavailable');
    expect(alarmLook('weird_state').label).toBe('weird state');
  });
  it('disarm is offered when armed, arming, pending or triggered', () => {
    for (const s of ['armed_away', 'arming', 'pending', 'triggered']) expect(alarmLook(s).canDisarm).toBe(true);
    for (const s of ['disarmed', 'unavailable']) expect(alarmLook(s).canDisarm).toBe(false);
  });
  it('needsCode follows codeFormat and codeArmRequired', () => {
    expect(needsCode({ codeFormat: 'number', codeArmRequired: true }, 'arm')).toBe(true);
    expect(needsCode({ codeFormat: 'number', codeArmRequired: false }, 'arm')).toBe(false);
    expect(needsCode({ codeFormat: 'number', codeArmRequired: false }, 'disarm')).toBe(true);
    expect(needsCode({ codeFormat: 'text', codeArmRequired: true }, 'disarm')).toBe(true);
    expect(needsCode({ codeFormat: null, codeArmRequired: true }, 'arm')).toBe(false);
    expect(needsCode({ codeFormat: null, codeArmRequired: true }, 'disarm')).toBe(false);
  });
  it('orders modes and levels the sidebar dot', () => {
    expect(orderedModes(['night', 'custom_bypass', 'away', 'home'])).toEqual(['away', 'home', 'night', 'custom_bypass']);
    expect(securityLevel([{ state: 'disarmed', online: true }])).toBe('none');
    expect(securityLevel([{ state: 'armed_home', online: true }])).toBe('armed');
    expect(securityLevel([{ state: 'armed_home', online: true }, { state: 'triggered', online: true }])).toBe('triggered');
    expect(securityLevel([{ state: 'arming', online: true }])).toBe('busy');
    expect(securityLevel([{ state: 'triggered', online: false }])).toBe('none');
  });
});

describe('keypad logic', () => {
  it('assembles digits, ignores non-digits, caps the length and backspaces', () => {
    let c = ''; for (const k of ['1', '2', 'x', '3']) c = keypadAppend(c, k);
    expect(c).toBe('123'); expect(keypadBackspace(c)).toBe('12'); expect(keypadBackspace('')).toBe('');
    expect(keypadAppend('1'.repeat(12), '5')).toHaveLength(12);
    expect(maskCode('1234')).toBe('••••'); expect(maskCode('1234')).not.toContain('1');
  });
  it('sanitizes by codeFormat', () => {
    expect(sanitizeCode('12a4', 'number')).toBe('124'); expect(sanitizeCode('Ab 1', 'text')).toBe('Ab 1');
  });
});

describe('commands', () => {
  it('include the code only when given', () => {
    expect(armCommand(2, 'away')).toEqual({ cmd: 'alarm.arm', id: 2, mode: 'away' });
    expect(armCommand(2, 'away', '', 'r1')).toEqual({ cmd: 'alarm.arm', id: 2, mode: 'away', reqId: 'r1' });
    expect(armCommand(2, 'home', '1234', 'r1')).toEqual({ cmd: 'alarm.arm', id: 2, mode: 'home', code: '1234', reqId: 'r1' });
    expect(disarmCommand(2)).toEqual({ cmd: 'alarm.disarm', id: 2 });
    expect(disarmCommand(2, '1234', 'r2')).toEqual({ cmd: 'alarm.disarm', id: 2, code: '1234', reqId: 'r2' });
  });
});

describe('snapshot refresh scheduler', () => {
  it('2 s when visible, 10 s in low power, none when hidden or off screen', () => {
    expect(snapshotInterval({ screenActive: true, pageVisible: true, lowPower: false })).toBe(2000);
    expect(snapshotInterval({ screenActive: true, pageVisible: true, lowPower: true })).toBe(10000);
    expect(snapshotInterval({ screenActive: true, pageVisible: false, lowPower: false })).toBeNull();
    expect(snapshotInterval({ screenActive: false, pageVisible: true, lowPower: false })).toBeNull();
  });
  it('adds the cache buster', () => {
    expect(snapshotSrc('/api/camera/1/snapshot', 42)).toBe('/api/camera/1/snapshot?t=42');
    expect(snapshotSrc('/x?a=1', 42)).toBe('/x?a=1&t=42');
  });
});

describe('sensors', () => {
  it('uses state words per class', () => {
    expect(sensorState({ class: 'door', on: true, online: true })).toBe('Open'); expect(sensorState({ class: 'door', on: false, online: true })).toBe('Closed');
    expect(sensorState({ class: 'motion', on: true, online: true })).toBe('Motion'); expect(sensorState({ class: 'motion', on: false, online: true })).toBe('Clear');
    expect(sensorState({ class: 'smoke', on: true, online: true })).toBe('Smoke'); expect(sensorState({ class: 'smoke', on: false, online: true })).toBe('OK');
    expect(sensorState({ class: 'door', on: true, online: false })).toBe('Offline');
  });
  it('sorts active first, offline last', () => {
    const mk = (id: number, name: string, on: boolean, online = true): SecuritySensor => ({ id, name, roomId: 1, online, class: 'door', on });
    const out = sortSensors([mk(1, 'B', false), mk(2, 'A', false, false), mk(3, 'C', true), mk(4, 'A', false)], () => 'Hall');
    expect(out.map((s) => s.id)).toEqual([3, 4, 1, 2]);
  });
});

describe('SecurityRequests', () => {
  it('rejects with the host message for its reqId and ignores others', async () => {
    const r = new SecurityRequests(); const p = r.begin('a', 2);
    expect(r.onError('other', 'zzz')).toBe(false); expect(r.onError('no reqId')).toBe(false);
    expect(r.onError('Invalid code', 'a')).toBe(true);
    await expect(p).rejects.toThrow('Invalid code');
  });
  it('resolves on a state change of that alarm, or after the settle time', async () => {
    const r = new SecurityRequests(); const p = r.begin('a', 2); r.onAlarmChange(2); await expect(p).resolves.toBeUndefined();
    vi.useFakeTimers(); const q = r.begin('b', 2, 100); vi.advanceTimersByTime(150); await expect(q).resolves.toBeUndefined(); vi.useRealTimers();
  });
});

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
}
describe('store arm and disarm', () => {
  const t = new Fake(); store.start(t); t.h.onOnline(true);
  let fid = 0;
  const reply = (o: object) => t.h.onFrame('HP1|' + ++fid + '|1|1|' + JSON.stringify(o));
  const last = () => JSON.parse(t.sent[t.sent.length - 1]);
  it('sends the code with a reqId and rejects with the host error without asking for a hello', async () => {
    const hellos = t.sent.length;
    const p = store.alarmDisarm(2, '9999');
    const c = last(); expect(c).toMatchObject({ cmd: 'alarm.disarm', id: 2, code: '9999' }); expect(typeof c.reqId).toBe('string');
    reply({ v: 1, type: 'error', reqId: c.reqId, message: 'Invalid code' });
    await expect(p).rejects.toThrow('Invalid code');
    expect(t.sent.length).toBe(hellos + 1);   // no hello after a security error
    expect(store.errors.join(' ')).not.toContain('9999');
  });
  it('arm without a code sends none; offline rejects', async () => {
    const p = store.alarmArm(2, 'home'); const c = last(); expect(c.code).toBeUndefined(); expect(c.mode).toBe('home');
    reply({ v: 1, type: 'error', reqId: c.reqId, message: 'nope' }); await expect(p).rejects.toThrow('nope');
    t.h.onOnline(false); await expect(store.alarmArm(2, 'away')).rejects.toThrow('Not connected');
  });
});

describe('camera detections', () => {
  const now = 1_800_000_000_000, min = 60000, d = (type: string, on: boolean, ago: number | null) => ({ type, on, changed: ago === null ? 0 : now - ago * min });
  it('says when', () => {
    expect(detectionWhen(d('person', true, 30), now)).toBe('Active'); expect(detectionWhen(d('person', false, 0.5), now)).toBe('just now');
    expect(detectionWhen(d('person', false, 2.9), now)).toBe('2m ago'); expect(detectionWhen(d('person', false, 60), now)).toBe('1h ago'); expect(detectionWhen(d('person', false, 3000), now)).toBe('2d ago');
    expect(detectionWhen(d('person', false, null), now)).toBe(''); expect(detectionWhen(d('person', false, -5), now)).toBe('just now');   // the host's clock is ahead
  });
  it('shows active first, then the recent ones, and leaves out unknown types and times', () => {
    const list = [d('person', false, 20), d('vehicle', false, 4), d('animal', false, null), d('motion', true, 90), d('toString', true, 1), d('smoke', true, 1)];
    expect(detectionViews(list, now, RECENT_DETECTION_MS).map((v) => v.type)).toEqual(['motion', 'vehicle']);
    expect(detectionViews(list, now).map((v) => v.type)).toEqual(['motion', 'person', 'vehicle']);
    expect(detectionViews([d('package', false, 15)], now, RECENT_DETECTION_MS)).toHaveLength(1); expect(detectionViews([d('package', false, 15.1)], now, RECENT_DETECTION_MS)).toHaveLength(0);
    expect(detectionViews(undefined, now)).toEqual([]);
    expect(detectionText(detectionViews(list, now, RECENT_DETECTION_MS))).toBe('Motion active, Vehicle 4m ago');
  });
});

describe('camera zoom', () => {
  it('keeps the picture over the whole box', () => {
    expect(clampZoom({ z: 2, x: 999, y: -999 }, 400, 200)).toEqual({ z: 2, x: 200, y: -100 }); expect(clampZoom({ z: 1, x: 50, y: 50 }, 400, 200)).toEqual({ z: 1, x: 0, y: 0 });
  });
  it('zooms around a point and centres again at 1x', () => {
    const v = zoomTo({ z: 1, x: 0, y: 0 }, 2, 400, 200, { x: 100, y: 50 }); expect(v).toEqual({ z: 2, x: -100, y: -50 });
    expect(zoomTo(v, 1, 400, 200)).toEqual({ z: 1, x: 0, y: 0 });
  });
});
