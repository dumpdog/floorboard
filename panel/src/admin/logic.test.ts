import { describe, expect, it } from 'vitest';
import type { Opening } from '../lib/floorplan/types';
import type { SecuritySensor } from '../lib/protocol';
import {
  actionCandidates, patternCover,
  backupDetail, extraCounts, haAreasUrl, haEntitySettingsUrl, isFloorplanBackup, isLightByName, isRiskySwitch, restoreQuestion, setLightOverride, switchCandidates, switchWarning, toggleListed, treatedAsLight,
  addFloor, addHaPlayer, addPlexamp, arePatternListsEqual, buildWizardPlayersPayload, defaultShortLabelForLevel, deleteFloor, floorContents, floorId,
  groupAreasByFloor, hasPlayerTv, initialSpeakerSelections, isLineInSource, setPlayerSource, isLocalhostUrl, parseLevel, parseTvEntities, resolveAdminTheme, setPlayerTv,
  shouldAutoEnterSetup, svgViewBox, toggleEntityExclude, updateFloor, type DiscoveredSpeaker, type PlanDoc, formatBytes, formatUptime, globToRegExp,
  healthLevel, isValidPattern, jsonProblem, matchesAny, movePlayer, parsePatterns, playerProblems, previewExcludes, removePlayer, safeSvgName, slugId,
  validatePassword, validateUrl, addOpening, deleteOpening, linkSensor, openingRows, parseAngle, parseLength, sensorChoices, sensorWord,
  unplacedDoorSensors, updateOpening, wallSegments, compileMatcher, wizardStepFromHash,
} from './logic';

describe('exclude patterns', () => {
  it('matches like the host: case-insensitive, * wildcard, whole id', () => {
    expect(matchesAny(['light.*_test'], 'light.Kitchen_TEST')).toBe(true);
    expect(matchesAny(['light.*_test'], 'light.kitchen')).toBe(false);
    expect(matchesAny(['light.kitchen'], 'light.kitchen2')).toBe(false);
    expect(matchesAny(['climate.home_assistant_*'], 'climate.home_assistant_x')).toBe(true);
    expect(matchesAny([], 'light.a')).toBe(false);
    expect(matchesAny(['', '  '], 'light.a')).toBe(false);
  });
  it('treats regex characters literally', () => {
    expect(globToRegExp('light.a+b').test('light.a+b')).toBe(true);
    expect(globToRegExp('light.a+b').test('light.aab')).toBe(false);
    expect(globToRegExp('light.k.tchen').test('light.kxtchen')).toBe(false);
  });
  it('compiles a list once into a reusable matcher', () => {
    const m = compileMatcher(['light.*_test', ' ', 'switch.Pump']);
    expect(m('light.a_TEST')).toBe(true);
    expect(m('switch.pump')).toBe(true);
    expect(m('switch.pump2')).toBe(false);
    expect(compileMatcher([])('light.a')).toBe(false);
  });
  it('validates patterns', () => {
    expect(isValidPattern('light.*')).toBe(true);
    expect(isValidPattern('nodot')).toBe(false);
    expect(isValidPattern('light kitchen')).toBe(false);
    expect(isValidPattern('')).toBe(false);
  });
  it('parses the textarea: lines and commas, trims, dedupes, reports bad lines', () => {
    const r = parsePatterns('light.a_*\n  Light.A_*  \nswitch.x, scene.y\n\nbad pattern\nnodot');
    expect(r.patterns).toEqual(['light.a_*', 'switch.x', 'scene.y']);
    expect(r.errors).toHaveLength(2);
  });
});

describe('exclude preview', () => {
  const ents = [
    { entityId: 'light.kitchen', name: 'Kitchen', domain: 'light', area: 'Kitchen' },
    { entityId: 'light.old_test', name: 'Old', domain: 'light', area: '' },
    { entityId: 'switch.pump', name: 'Pump', domain: 'switch', area: '' },
    { entityId: 'light.off', name: 'Off', domain: 'light', area: '', disabled: true },
  ];
  it('splits into excluded and kept, ignoring disabled entities', () => {
    const p = previewExcludes(ents, ['light.*_test']);
    expect(p.excluded.map(e => e.entityId)).toEqual(['light.old_test']);
    expect(p.kept.map(e => e.entityId)).toEqual(['light.kitchen', 'switch.pump']);
  });
  it('filters by domain', () => {
    const p = previewExcludes(ents, ['switch.*'], 'light');
    expect(p.excluded).toHaveLength(0); expect(p.kept.map(e => e.entityId)).toEqual(['light.kitchen', 'light.old_test']);
  });
  it('no patterns excludes nothing', () => { expect(previewExcludes(ents, []).excluded).toHaveLength(0); });
});

describe('form validation', () => {
  it('urls', () => {
    expect(validateUrl('http://ha.local:8123')).toBeNull();
    expect(validateUrl('https://ha.example.com/')).toBeNull();
    expect(validateUrl('')).not.toBeNull();
    expect(validateUrl('ha.local:8123')).not.toBeNull();
    expect(validateUrl('ftp://ha.local')).not.toBeNull();
    expect(validateUrl('http://u:p@ha.local')).not.toBeNull();
    expect(validateUrl('http://ha.local/?x=1')).not.toBeNull();
  });
  it('passwords', () => {
    expect(validatePassword('1234567')).toMatch(/at least 8/);
    expect(validatePassword('12345678')).toBeNull();
    expect(validatePassword('12345678', '12345679')).toMatch(/differ/);
    expect(validatePassword('12345678', '12345678')).toBeNull();
  });
});

describe('speakers', () => {
  it('adds an HA player once, with a unique id', () => {
    let p = addHaPlayer([], { entityId: 'media_player.living_room', name: 'Living Room' });
    expect(p).toEqual([{ id: 'living_room', name: 'Living Room', kind: 'ha', entityId: 'media_player.living_room' }]);
    expect(addHaPlayer(p, { entityId: 'media_player.living_room', name: 'x' })).toBe(p);
    p = addHaPlayer(p, { entityId: 'media_player.living-room', name: 'Other' });
    expect(p.map(x => x.id)).toEqual(['living_room', 'living-room']);
    expect(slugId('media_player.a', ['a'])).toBe('a-2');
  });
  it('turns a Home Assistant player into a line-in source and back', () => {
    const ha = { id: 'turntable', name: 'Turntable', kind: 'ha', entityId: 'media_player.example_port', tv: { appEntities: ['media_player.x'] } };
    const src = setPlayerSource(ha, true);
    expect(src).toEqual({ id: 'turntable', name: 'Turntable', kind: 'sonosLineIn', entityId: 'media_player.example_port', icon: 'turntable' });
    expect(isLineInSource(src)).toBe(true);
    expect(setPlayerSource(src, true)).toBe(src);
    expect(setPlayerSource(src, false)).toEqual({ id: 'turntable', name: 'Turntable', kind: 'ha', entityId: 'media_player.example_port' });
    const plex = { id: 'p', kind: 'plexamp', url: 'http://x' };
    expect(setPlayerSource(plex, true)).toBe(plex);
  });
  it('adds plexamp with the token reference only', () => {
    const p = addPlexamp([], { name: 'Plexamp', url: 'http://pi:32500/', plexUrl: 'http://plex:32400/', library: 'Music' });
    expect(p[0]).toMatchObject({ kind: 'plexamp', url: 'http://pi:32500', plexUrl: 'http://plex:32400', library: 'Music', tokenRef: 'plex' });
    expect(JSON.stringify(p)).not.toMatch(/token"/);
  });
  it('moves and removes', () => {
    const a = [{ id: 'a' }, { id: 'b' }, { id: 'c' }];
    expect(movePlayer(a, 0, 1).map(x => x.id)).toEqual(['b', 'a', 'c']);
    expect(movePlayer(a, 0, -1)).toBe(a);
    expect(movePlayer(a, 2, 1)).toBe(a);
    expect(removePlayer(a, 1).map(x => x.id)).toEqual(['a', 'c']);
  });
  it('reports problems', () => {
    expect(playerProblems([{ id: 'a', kind: 'ha' }, { id: 'A', kind: 'ha' }])).toHaveLength(1);
    expect(playerProblems([{ id: 'p', kind: 'plexamp', url: 'nonsense' }])).toHaveLength(1);
    expect(playerProblems([{ id: 'p', kind: 'plexamp', url: 'http://pi:32500' }, { id: 'h', kind: 'ha' }])).toHaveLength(0);
    expect(playerProblems([{ id: 'bad id', kind: 'ha' }])).toHaveLength(1);
    expect(playerProblems([{ id: 'h', kind: 'ha', tv: { appEntities: ['media_player.shield'], mediaEntities: ['media_player.plex_*shield*'] } }])).toHaveLength(0);
    expect(playerProblems([{ id: 'h', kind: 'ha', tv: { appEntities: ['not an entity'] } }])).toHaveLength(1);
  });
  it('parses TV entity and source lists separated by commas or newlines and dedupes case-insensitively', () => {
    expect(parseTvEntities('media_player.living_room_shield, remote.living_room_shield\nMEDIA_PLAYER.living_room_shield\n , ')).toEqual([
      'media_player.living_room_shield',
      'remote.living_room_shield',
    ]);
    expect(parseTvEntities('TV, HDMI 1\nNVIDIA Shield')).toEqual(['TV', 'HDMI 1', 'NVIDIA Shield']);
    expect(parseTvEntities('   ')).toEqual([]);
  });
  it('sets and clears optional tv config cleanly while preserving when', () => {
    const base = { id: 'living_room', name: 'Living Room', kind: 'ha', entityId: 'media_player.living_room' };
    expect(hasPlayerTv(base)).toBe(false);
    const linked = setPlayerTv(base, {
      appEntities: 'media_player.living_room_shield, remote.living_room_shield',
      mediaEntities: 'media_player.plex_*living_room_shield*\nmedia_player.*jellyfin*living_room*',
      sources: 'TV, HDMI 1',
    });
    expect(hasPlayerTv(linked)).toBe(true);
    expect(linked.tv).toEqual({
      appEntities: ['media_player.living_room_shield', 'remote.living_room_shield'],
      mediaEntities: ['media_player.plex_*living_room_shield*', 'media_player.*jellyfin*living_room*'],
      sources: ['TV', 'HDMI 1'],
    });
    const withWhen = setPlayerTv({ ...linked, tv: { ...linked.tv, when: 'always' } }, {
      appEntities: 'media_player.shield',
      mediaEntities: '',
      sources: '',
    });
    expect(withWhen.tv).toEqual({ appEntities: ['media_player.shield'], when: 'always' });
    const apps = [{ name: 'Radio', app: 'com.example.radio' }];
    expect(setPlayerTv({ ...linked, tv: { ...linked.tv, apps } }, { appEntities: 'media_player.shield' }).tv?.apps).toEqual(apps);
    const cleared = setPlayerTv(withWhen, { appEntities: ' , ', mediaEntities: '\n', sources: 'TV' });
    expect(hasPlayerTv(cleared)).toBe(false);
    expect('tv' in cleared).toBe(false);
  });
});

describe('floor plan helpers', () => {
  it('locates a JSON error', () => {
    expect(jsonProblem('{"a":1}')).toBeNull();
    const p = jsonProblem('{\n  "a": 1,\n  "b": }\n');
    expect(p).not.toBeNull(); expect(p!.line).toBeGreaterThanOrEqual(1);
  });
  it('makes safe svg names', () => {
    expect(safeSvgName('Ground Floor.svg')).toBe('Ground-Floor.svg');
    expect(safeSvgName('../../evil.SVG')).toBe('evil.svg');
    expect(safeSvgName('.svg')).toBe('');
  });
});

describe('display helpers', () => {
  it('formats', () => {
    expect(formatBytes(512)).toBe('512 B'); expect(formatBytes(2048)).toBe('2.0 KB'); expect(formatBytes(3 * 1048576)).toBe('3.0 MB');
    expect(formatUptime(59)).toBe('59s'); expect(formatUptime(3700)).toBe('1h 1m'); expect(formatUptime(90000)).toBe('1d 1h');
  });
  it('rates health lines', () => {
    expect(healthLevel('HA UP, http://x')).toBe('ok');
    expect(healthLevel('HA DOWN (timeout)')).toBe('bad');
    expect(healthLevel('EMPTY (no token)')).toBe('bad');
    expect(healthLevel('something else')).toBe('warn');
  });
});

describe('floors of floorplan.json', () => {
  const doc = (): PlanDoc => ({
    version: 1,
    floors: [{ id: 'ground', name: 'Ground', svg: 'floorplans/g.svg', viewBox: '0 0 10 10' }, { id: 'up', name: 'Up', svg: 'floorplans/u.svg', viewBox: '0 0 10 10', level: 1 }],
    rooms: [{ svgId: 'a', roomName: 'A' }, { floorId: 'up', svgId: 'b', roomName: 'B' }],
    devices: [{ kind: 'light', name: 'L1', x: 1, y: 2, floorId: 'ground' }, { kind: 'light', name: 'L2', x: 1, y: 2, floorId: 'up' }, { kind: 'light', name: 'L3', x: 1, y: 2 }],
  });
  it('reads the viewBox from the SVG, else from width and height', () => {
    expect(svgViewBox('<svg xmlns="x" viewBox="0 0 1000 640" width="1" height="1"><g/></svg>')).toBe('0 0 1000 640');
    expect(svgViewBox("<?xml version='1.0'?><svg viewBox='10,20,300.5,200'>")).toBe('10 20 300.5 200');
    expect(svgViewBox('<svg width="800px" height="600"></svg>')).toBe('0 0 800 600');
    expect(svgViewBox('<svg width="100%" height="50%"></svg>')).toBeNull();
    expect(svgViewBox('<svg viewBox="0 0 0 10"></svg>')).toBeNull();
    expect(svgViewBox('not an svg')).toBeNull();
  });
  it('parses the level field', () => {
    expect(parseLevel('')).toBeUndefined(); expect(parseLevel(' 2 ')).toBe(2); expect(parseLevel('-1')).toBe(-1); expect(parseLevel('0')).toBe(0);
    expect(parseLevel('1.5')).toBeNull(); expect(parseLevel('abc')).toBeNull(); expect(parseLevel('100')).toBeNull(); expect(parseLevel('-10')).toBeNull();
  });
  it('makes unique floor ids from the name', () => {
    expect(floorId('Upstairs', [])).toBe('upstairs'); expect(floorId('Ground floor!', ['ground-floor'])).toBe('ground-floor-2'); expect(floorId('###', [])).toBe('floor');
  });
  it('adds a floor with level and a short label cut to 3 characters', () => {
    const d = addFloor(doc(), { id: 'base', name: 'Basement', svg: 'base.svg', viewBox: '0 0 5 5', level: -1, short: 'Bsmt' });
    expect(d.floors?.[2]).toEqual({ id: 'base', name: 'Basement', svg: 'floorplans/base.svg', viewBox: '0 0 5 5', level: -1, short: 'Bsm' });
    expect(addFloor(doc(), { id: 'x', name: 'X', svg: 'x.svg', viewBox: '0 0 1 1' }).floors?.[2]).not.toHaveProperty('level');
  });
  it('renames and changes level; an empty level or short removes the field', () => {
    let d = updateFloor(doc(), 'up', { name: ' Upper ', level: 2, short: '2F' });
    expect(d.floors?.[1]).toMatchObject({ name: 'Upper', level: 2, short: '2F' });
    d = updateFloor(d, 'up', { level: undefined, short: '' });
    expect(d.floors?.[1]).not.toHaveProperty('level'); expect(d.floors?.[1]).not.toHaveProperty('short');
    expect(updateFloor(doc(), 'up', { name: '  ' }).floors?.[1].name).toBe('Up');
  });
  it('deletes a floor with its rooms and devices; no floorId means the first floor', () => {
    const d = deleteFloor(doc(), 'up');
    expect(d.floors?.map((f) => f.id)).toEqual(['ground']); expect(d.rooms).toHaveLength(1); expect(d.devices?.map((x) => x.name)).toEqual(['L1', 'L3']);
    const g = deleteFloor(doc(), 'ground');
    expect(g.floors?.map((f) => f.id)).toEqual(['up']); expect(g.rooms?.map((r) => r.svgId)).toEqual(['b']); expect(g.devices?.map((x) => x.name)).toEqual(['L2']);
    expect(floorContents(doc(), 'ground')).toEqual({ rooms: 1, devices: 2, openings: 0 });
  });
  it('never deletes the last floor or an unknown one', () => {
    const one = deleteFloor(doc(), 'up'); expect(deleteFloor(one, 'ground')).toBe(one); const d = doc(); expect(deleteFloor(d, 'zz')).toBe(d);
  });
});
describe('openings in the Floor plan tab', () => {
  const sen = (id: number, name: string, p: Partial<SecuritySensor> = {}): SecuritySensor => ({ id, name, roomId: 1, online: true, class: 'door', on: false, entityId: 'binary_sensor.' + name.toLowerCase().replace(/\W+/g, '_'), ...p });
  const sensors = [sen(1, 'Front Door'), sen(2, 'Back Door', { on: true }), sen(3, 'Hall Window', { class: 'window', online: false }), sen(4, 'Hall Motion', { class: 'motion' }), sen(5, 'Zed Window', { class: 'window' })];
  const base = (): PlanDoc => ({ version: 1, floors: [{ id: 'g', name: 'Ground', svg: 'floorplans/g.svg' }, { id: 'u', name: 'Up', svg: 'floorplans/u.svg' }], rooms: [], devices: [] });
  const o = (id: string, p: Partial<Opening> = {}): Opening => ({ id, type: 'window', floorId: 'g', x: 1, y: 2, angle: 0, length: 80, ...p });

  it('add, update and delete; the openings key disappears with the last one', () => {
    let d = addOpening(base(), o('o1')); expect(d.openings).toHaveLength(1);
    d = updateOpening(d, 'o1', { x: 10, label: 'Bay' }); expect(d.openings![0]).toMatchObject({ x: 10, label: 'Bay' });
    d = updateOpening(d, 'o1', { label: '' }); expect('label' in d.openings![0]).toBe(false);
    d = deleteOpening(d, 'o1'); expect('openings' in d).toBe(false);
  });
  it('update keeps the length inside the type limits', () => {
    const d = addOpening(base(), o('o1'));
    expect(updateOpening(d, 'o1', { length: 5 }).openings![0].length).toBe(24); expect(updateOpening(d, 'o1', { length: 9999 }).openings![0].length).toBe(400);
    expect(updateOpening(d, 'o1', { length: 9999 }, 2).openings![0].length).toBe(800);
  });
  it('update with false removes flip', () => { const d = addOpening(base(), o('o1', { type: 'door-exterior', flip: true })); expect('flip' in updateOpening(d, 'o1', { flip: false }).openings![0]).toBe(false); });
  it('linking writes the name and the entity id, unlinking clears both', () => {
    let d = linkSensor(addOpening(base(), o('o1')), 'o1', sensors[0]);
    expect(d.openings![0]).toMatchObject({ sensor: 'Front Door', sensorEntity: 'binary_sensor.front_door' });
    d = linkSensor(d, 'o1', { name: 'Old Host Sensor', entityId: undefined }); expect(d.openings![0].sensor).toBe('Old Host Sensor'); expect('sensorEntity' in d.openings![0]).toBe(false);
    d = linkSensor(d, 'o1', null); expect('sensor' in d.openings![0]).toBe(false);
  });
  it('the drop-down lists the current sensor first, then free sensors, then taken ones; motion sensors are left out', () => {
    let d = addOpening(addOpening(addOpening(base(), o('o1')), o('o2')), o('o3'));
    d = linkSensor(d, 'o1', sensors[2]); d = linkSensor(d, 'o2', sensors[0]);
    const c = sensorChoices(d, 'o1', sensors);
    expect(c.map(x => x.sensor.name)).toEqual(['Hall Window', 'Back Door', 'Zed Window', 'Front Door']);
    expect(c.map(x => x.group)).toEqual(['current', 'free', 'free', 'taken']);
    expect(c[0].label).toBe('Hall Window - offline'); expect(c[1].label).toBe('Back Door - OPEN'); expect(c[3].label).toContain('used by Window');
    expect(sensorChoices(d, 'o3', sensors).every(x => x.group !== 'current')).toBe(true);
  });
  it('sensor words', () => { expect(sensorWord(sensors[0])).toBe('closed'); expect(sensorWord(sensors[1])).toBe('OPEN'); expect(sensorWord(sensors[2])).toBe('offline'); expect(sensorWord(sen(9, 'm', { class: 'motion', on: true }))).toBe('active'); });
  it('rows warn about openings with no sensor and sensors that are not on the bus', () => {
    let d = addOpening(addOpening(addOpening(addOpening(base(), o('o1')), o('o2', { floorId: 'u', sensor: 'Gone' })), o('o3', { type: 'door-garage', label: 'Big' })), o('o4', { type: 'door-bifold', length: 60 }));
    d = linkSensor(d, 'o3', sensors[1]);
    const r = openingRows(d, sensors);
    expect(r.map(x => x.warn)).toEqual(['no sensor', 'sensor not found', '', 'no sensor']); expect(r[1].floor).toBe('Up'); expect(r[2]).toMatchObject({ type: 'Garage door', label: 'Big', sensor: 'Back Door', state: 'OPEN' });
    expect(r[3]).toMatchObject({ type: 'Bifold door', label: '', warn: 'no sensor' });
    expect(openingRows(d, null).map(x => x.warn)).toEqual(['no sensor', '', '', 'no sensor']);   // no sensor list: nothing to compare with
  });
  it('unplaced door and window sensors', () => {
    const d = linkSensor(addOpening(base(), o('o1')), 'o1', sensors[0]);
    expect(unplacedDoorSensors(d, sensors).map(s => s.name)).toEqual(['Back Door', 'Hall Window', 'Zed Window']);
  });
  it('typed lengths and angles', () => {
    expect(parseLength('90', 'window')).toBe(90); expect(parseLength('10', 'window')).toBeNull(); expect(parseLength('500', 'window')).toBeNull(); expect(parseLength('abc', 'window')).toBeNull(); expect(parseLength('150', 'door-garage')).toBe(150); expect(parseLength('50', 'window', 2)).toBe(50);
    expect(parseLength('60', 'door-bifold')).toBe(60); expect(parseLength('29', 'door-bifold')).toBeNull(); expect(parseLength('161', 'door-bifold')).toBeNull();
    expect(parseAngle('-15')).toBe(-15); expect(parseAngle('7.5')).toBe(7.5); expect(parseAngle('x')).toBeNull();
  });
  it('wall segments from polylines', () => {
    expect(wallSegments(['0,0 10,0 10,5', 'bad', '1,1'])).toEqual([[{ x: 0, y: 0 }, { x: 10, y: 0 }], [{ x: 10, y: 0 }, { x: 10, y: 5 }]]);
  });
  it('deleting a floor takes its openings along', () => {
    const d = addOpening(addOpening(base(), o('o1')), o('o2', { floorId: 'u' }));
    expect(deleteFloor(d, 'u').openings!.map(x => x.id)).toEqual(['o1']); expect(floorContents(d, 'u').openings).toBe(1);
  });
});

describe('admin theme resolution', () => {
  it('resolves valid style and theme case-insensitively and falls back to defaults', () => {
    expect(resolveAdminTheme()).toEqual({ style: 'glass', theme: 'dark' });
    expect(resolveAdminTheme(null)).toEqual({ style: 'glass', theme: 'dark' });
    expect(resolveAdminTheme({})).toEqual({ style: 'glass', theme: 'dark' });
    expect(resolveAdminTheme({ style: 'studio', theme: 'light' })).toEqual({ style: 'studio', theme: 'light' });
    expect(resolveAdminTheme({ style: ' Studio ', theme: ' LIGHT ' })).toEqual({ style: 'studio', theme: 'light' });
    expect(resolveAdminTheme({ style: 'studio', theme: 'dark' })).toEqual({ style: 'studio', theme: 'dark' });
    expect(resolveAdminTheme({ style: 'glass', theme: 'light' })).toEqual({ style: 'glass', theme: 'light' });
    expect(resolveAdminTheme({ style: 'unknown', theme: 123 })).toEqual({ style: 'glass', theme: 'dark' });
  });
});

describe('setup wizard helpers', () => {
  it('auto-enters #/setup only when authenticated, setupNeeded is true, and hash is empty or overview', () => {
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: true }, '')).toBe(true);
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: true }, '#/')).toBe(true);
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: true }, '#/overview')).toBe(true);
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: true }, '#/floorplan')).toBe(false);
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: true }, '#/setup')).toBe(false);
    expect(shouldAutoEnterSetup({ state: 'authenticated', setupNeeded: false }, '')).toBe(false);
    expect(shouldAutoEnterSetup({ state: 'login', setupNeeded: true }, '')).toBe(false);
    expect(shouldAutoEnterSetup(null, '')).toBe(false);
  });

  it('reads the wizard step from the hash and clamps it', () => {
    expect(wizardStepFromHash('#/setup')).toBe(0);
    expect(wizardStepFromHash('#/setup/1')).toBe(0);
    expect(wizardStepFromHash('#/setup/4')).toBe(3);
    expect(wizardStepFromHash('#/setup/6')).toBe(5);
    expect(wizardStepFromHash('#/setup/99')).toBe(5);
    expect(wizardStepFromHash('#/setup/0')).toBe(0);
    expect(wizardStepFromHash('#/setup/x')).toBe(0);
    expect(wizardStepFromHash('')).toBe(0);
  });

  it('detects localhost and loopback addresses for Docker warning', () => {
    expect(isLocalhostUrl('http://localhost:8123')).toBe(true);
    expect(isLocalhostUrl('https://LOCALHOST:8123')).toBe(true);
    expect(isLocalhostUrl('http://127.0.0.1:8123')).toBe(true);
    expect(isLocalhostUrl('http://127.0.1.1:8123')).toBe(true);
    expect(isLocalhostUrl('http://[::1]:8123')).toBe(true);
    expect(isLocalhostUrl('http://0.0.0.0:8123')).toBe(true);
    expect(isLocalhostUrl('http://homeassistant.local:8123')).toBe(false);
    expect(isLocalhostUrl('http://192.168.1.50:8123')).toBe(false);
    expect(isLocalhostUrl('not a url')).toBe(false);
    expect(isLocalhostUrl('')).toBe(false);
  });

  it('toggles single entity excludes and detects wildcard coverage', () => {
    let r = toggleEntityExclude([], 'light.test_bulb', true);
    expect(r).toEqual({ patterns: ['light.test_bulb'], coveredByWildcard: false });
    // adding again is idempotent
    expect(toggleEntityExclude(r.patterns, 'light.test_bulb', true).patterns).toEqual(['light.test_bulb']);
    // removing exact entry
    r = toggleEntityExclude(r.patterns, 'LIGHT.TEST_BULB', false);
    expect(r).toEqual({ patterns: [], coveredByWildcard: false });
    // un-excluding an entity still matched by a wildcard glob reports coveredByWildcard
    r = toggleEntityExclude(['light.*_test', 'light.lamp_test'], 'light.lamp_test', false);
    expect(r.patterns).toEqual(['light.*_test']);
    expect(r.coveredByWildcard).toBe(true);
    // excluding an entity already covered by wildcard does not duplicate
    expect(toggleEntityExclude(['light.*_test'], 'light.lamp_test', true).patterns).toEqual(['light.*_test']);
  });

  it('compares exclude pattern lists case-insensitively regardless of order', () => {
    expect(arePatternListsEqual(['light.a', 'switch.b'], ['SWITCH.B', 'light.a'])).toBe(true);
    expect(arePatternListsEqual(['light.a'], ['light.b'])).toBe(false);
    expect(arePatternListsEqual([], [''])).toBe(true);
  });

  it('groups areas by floor level and computes default short labels', () => {
    const floors = [
      { id: 'upper', name: 'Upper Floor', level: 1 },
      { id: 'ground', name: 'Ground Floor', level: 0 },
      { id: 'basement', name: 'Basement', level: -1 },
    ];
    const mkArea = (id: string, name: string, floorId: string) => ({
      id, name, floorId, lights: 1, thermostats: 0, media: 0, scenes: 0, cameras: 0, sensors: 0,
    });
    const groups = groupAreasByFloor(floors, [
      mkArea('bed', 'Bedroom', 'upper'),
      mkArea('kit', 'Kitchen', 'ground'),
      mkArea('liv', 'Living Room', 'ground'),
      mkArea('gar', 'Garage', ''),
    ]);
    expect(groups.map(g => g.floor?.id ?? null)).toEqual(['basement', 'ground', 'upper', null]);
    expect(groups[1].areas.map(a => a.name)).toEqual(['Kitchen', 'Living Room']);
    expect(groups[3].areas.map(a => a.name)).toEqual(['Garage']);

    expect(defaultShortLabelForLevel(0)).toBe('G');
    expect(defaultShortLabelForLevel(-1)).toBe('B');
    expect(defaultShortLabelForLevel(-2)).toBe('B2');
    expect(defaultShortLabelForLevel(2)).toBe('2');
    expect(defaultShortLabelForLevel(undefined)).toBe('');
  });

  it('initializes speaker selections and builds players.json payloads with TV Now Playing links', () => {
    const discovered: DiscoveredSpeaker[] = [
      {
        entityId: 'media_player.living_room_sonos',
        name: 'Living Room Sonos',
        area: 'Living Room',
        platform: 'sonos',
        state: 'idle',
        kind: 'speaker',
        configured: false,
        suggestedTv: {
          appEntities: ['media_player.living_room_shield'],
          mediaEntities: ['media_player.plex_living_room'],
        },
      },
      {
        entityId: 'media_player.kitchen_sonos',
        name: 'Kitchen Sonos',
        area: 'Kitchen',
        platform: 'sonos',
        state: 'idle',
        kind: 'speaker',
        configured: false,
      },
      {
        entityId: 'media_player.living_room_shield',
        name: 'Living Room Shield',
        area: 'Living Room',
        platform: 'androidtv_remote',
        state: 'idle',
        kind: 'tv',
        configured: false,
      },
    ];

    // None configured yet -> all speakers pre-checked, TV link pre-checked where suggested
    const fresh = initialSpeakerSelections(discovered, []);
    expect(fresh).toHaveLength(2);
    expect(fresh.map(s => [s.entityId, s.included, s.linkTv])).toEqual([
      ['media_player.living_room_sonos', true, true],
      ['media_player.kitchen_sonos', true, false],
    ]);

    // Build payload with Plexamp preserved + autoAdd enabled
    const existing = [{ id: 'plexamp', name: 'Plexamp', kind: 'plexamp', url: 'http://plexamp.local:32500' }];
    const payload = buildWizardPlayersPayload(existing, fresh, true, null);
    expect(payload.players).toHaveLength(3);
    expect(payload.players[0].id).toBe('plexamp');
    expect(payload.players[1]).toMatchObject({
      kind: 'ha',
      entityId: 'media_player.living_room_sonos',
      tv: {
        appEntities: ['media_player.living_room_shield'],
        mediaEntities: ['media_player.plex_living_room'],
      },
    });
    expect('tv' in payload.players[2]).toBe(false);
    expect(payload.haAutoPlayers).toEqual({ platforms: ['sonos', 'linkplay'], exclude: [] });

    // Re-running when one speaker is already configured pre-checks only configured speakers
    const configuredDisc = discovered.map(d => d.entityId === 'media_player.kitchen_sonos' ? { ...d, configured: true } : d);
    const rerun = initialSpeakerSelections(configuredDisc, [payload.players[2]]);
    expect(rerun.map(s => [s.entityId, s.included])).toEqual([
      ['media_player.living_room_sonos', false],
      ['media_player.kitchen_sonos', true],
    ]);

    // Unchecking TV link clears tv config, and autoAdd=false omits haAutoPlayers
    const unlinked = fresh.map(s => ({ ...s, linkTv: false, included: s.entityId === 'media_player.living_room_sonos' }));
    const payload2 = buildWizardPlayersPayload(payload.players, unlinked, false, payload.haAutoPlayers || null);
    expect(payload2.players.map(p => p.id)).toEqual(['plexamp', 'living_room_sonos']);
    expect('tv' in payload2.players[1]).toBe(false);
    expect('haAutoPlayers' in payload2).toBe(false);
  });
});
describe('quick actions', () => {
  it('offers scripts and buttons the panel can show', () => {
    const row = (entityId: string, x = {}) => ({ entityId, name: entityId, domain: entityId.split('.')[0], area: '', ...x });
    const r = actionCandidates([row('script.b'), row('button.a'), row('input_button.c'), row('light.d'), row('button.restart', { category: 'config' }), row('button.ping', { category: 'diagnostic' }),
      row('script.x', { disabled: true }), row('script.y', { hidden: true }), row('script.z', { excluded: true })]);
    expect(r.map(e => e.entityId)).toEqual(['button.a', 'input_button.c', 'script.b']);
  });
  it('tells a named entity from one covered by a wildcard', () => {
    expect(patternCover(['script.Night'], 'script.night')).toBe('exact');
    expect(patternCover(['script.*'], 'script.night')).toBe('wildcard');
    expect(patternCover(['script.*', 'script.night'], 'script.night')).toBe('wildcard');
    expect(patternCover(['button.*'], 'script.night')).toBe('');
  });
});

describe('switches', () => {
  const row = (entityId: string, name = entityId, x = {}) => ({ entityId, name, domain: entityId.split('.')[0], area: '', ...x });
  it('offers switches and helpers, not configuration or diagnostic ones', () => {
    const r = switchCandidates([row('switch.b'), row('input_boolean.a'), row('light.c'), row('switch.led', 'LED', { category: 'config' }), row('switch.diag', 'Diag', { category: 'diagnostic' }),
      row('switch.x', 'x', { disabled: true }), row('switch.y', 'y', { hidden: true }), row('switch.z', 'z', { excluded: true })]);
    expect(r.map(e => e.entityId)).toEqual(['input_boolean.a', 'switch.b']);
  });
  it('warns about switches that may power something that must stay on', () => {
    for (const [id, name] of [['switch.front_camera', ''], ['switch.cam2', ''], ['switch.plug_3', 'Router'], ['switch.modem', ''], ['switch.network_rack', ''], ['switch.unifi_ap', ''],
      ['switch.office_switch', ''], ['switch.ups_outlet_1', ''], ['switch.homeserver', ''], ['switch.plug_4', 'NAS'], ['switch.hue_bridge', ''], ['switch.zigbee_hub', ''], ['switch.fridge', ''], ['switch.plug_5', 'Garage Freezer']])
      expect(isRiskySwitch(id, name), id + ' ' + name).toBe(true);
    for (const [id, name] of [['switch.coffee_maker', 'Coffee maker'], ['switch.desk_lamp', 'Desk lamp'], ['switch.fan', 'Fan'], ['switch.upstairs_heater', 'Upstairs heater'], ['switch.cups', ''], ['input_boolean.guest_mode', 'Guest mode']])
      expect(isRiskySwitch(id, name), id).toBe(false);
    expect(switchWarning('switch.router', 'Router')).toBe('May power network or camera gear');
    expect(switchWarning('switch.fridge', 'Fridge')).toBe('May power a fridge or freezer');
  });
  it('follows the name rule of the host until the owner lists the lights', () => {
    expect(isLightByName('switch.porch_light', 'Porch')).toBe(true);
    expect(isLightByName('switch.plug', 'Bulb outlet')).toBe(true);
    expect(isLightByName('switch.light_led', 'Light')).toBe(false);
    expect(isLightByName('switch.motion_light', 'Light')).toBe(false);
    expect(treatedAsLight(null, row('switch.porch_light'))).toBe(true);
    expect(treatedAsLight(null, row('input_boolean.porch_light'))).toBe(false);
    expect(treatedAsLight([], row('switch.porch_light'))).toBe(false);
    expect(treatedAsLight(['Switch.Pump'], row('switch.pump'))).toBe(true);
    expect(treatedAsLight(['switch.*'], row('switch.pump'))).toBe(false);   // the host compares whole ids here
  });
  it('starts the own list from the name rule and toggles exact ids', () => {
    const all = [row('switch.porch_light'), row('switch.pump'), row('input_boolean.light_scene')];
    const own = setLightOverride(true, all);
    expect(own).toEqual(['switch.porch_light']);
    expect(setLightOverride(false, all)).toBeNull();
    expect(toggleListed(own!, 'switch.pump', true)).toEqual(['switch.porch_light', 'switch.pump']);
    expect(toggleListed(['Switch.Pump', 'switch.a'], 'switch.pump', false)).toEqual(['switch.a']);
    expect(toggleListed(['switch.pump'], 'switch.pump', true)).toEqual(['switch.pump']);
  });
});
describe('links into Home Assistant', () => {
  it('builds entity and area links on http(s) addresses', () => {
    expect(haEntitySettingsUrl('http://ha.example:8123/', 'light.kitchen')).toBe('http://ha.example:8123/config/entities?search=light.kitchen');
    expect(haEntitySettingsUrl('https://ha.example', 'light.a&b c')).toBe('https://ha.example/config/entities?search=light.a%26b%20c');
    expect(haAreasUrl('https://ha.example/')).toBe('https://ha.example/config/areas/dashboard');
  });
  it('gives no link for anything else', () => {
    for (const u of ['', null, undefined, 'javascript:alert(1)', 'data:text/html,x', 'ftp://ha.example', 'ha.example:8123', 'http://user:pw@ha.example']) {
      expect(haEntitySettingsUrl(u, 'light.kitchen')).toBeNull();
      expect(haAreasUrl(u)).toBeNull();
    }
    expect(haEntitySettingsUrl('http://ha.example', '')).toBeNull();
    expect(haEntitySettingsUrl('http://ha.example', null)).toBeNull();
  });
});
describe('backups and counts', () => {
  const b = (id: string, x = {}) => ({ id, name: id.replace('floorplans/', ''), size: 2048, modifiedUtc: '2026-05-01T12:00:00.0000000Z', ...x });
  it('describes a backup', () => {
    const iso = (d: Date) => d.toISOString();
    expect(backupDetail(b('config.json'), iso)).toBe('Settings  -  2.0 KB  -  version of 2026-05-01T12:00:00.000Z');
    expect(backupDetail(b('floorplans/ground.svg', { modifiedUtc: 'nonsense' }), iso)).toBe('Floor drawing  -  2.0 KB');
    expect(['config.json', 'players.json', 'floorplan.json', 'floorplans/ground.svg'].map(id => isFloorplanBackup({ id }))).toEqual([false, false, true, true]);
    expect(restoreQuestion('config.json')).toBe('Restore config.json from its previous backup? The current file will become the new backup so you can undo.');
  });
  it('lists only the counts above zero', () => {
    expect(extraCounts({ locks: 1, covers: 2, switches: 0 })).toEqual([[1, 'lock'], [2, 'shades & covers']]);
    expect(extraCounts({ switches: 1, scripts: 3 })).toEqual([[1, 'switch'], [3, 'scripts & actions']]);
    expect(extraCounts({})).toEqual([]);
  });
});
