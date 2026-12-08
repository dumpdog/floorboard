import { describe, expect, it } from 'vitest';
import { addHaPlayer, addPlexamp, formatBytes, formatUptime, globToRegExp, healthLevel, isValidPattern, jsonProblem, matchesAny, movePlayer, parsePatterns, playerProblems, previewExcludes, removePlayer, safeSvgName, slugId, validatePassword, validateUrl } from './logic';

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
