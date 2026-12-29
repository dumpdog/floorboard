import { afterEach, describe, expect, it, vi } from 'vitest';
import { loadHiddenApps, parseHiddenApps, resolveTvApp, saveHiddenApps, TV_LAUNCHERS, tvLaunchers, tvVolumeTarget } from './tv-apps';
import type { MediaRoom } from './protocol';

describe('resolveTvApp', () => {
  it('returns null when both appId and appName are empty or whitespace', () => {
    expect(resolveTvApp()).toBeNull();
    expect(resolveTvApp('', '')).toBeNull();
    expect(resolveTvApp('   ', '\t\n')).toBeNull();
    expect(resolveTvApp(undefined, '')).toBeNull();
  });

  it('resolves every supported TV / Shield app by package id or friendly name', () => {
    expect(resolveTvApp('com.plexapp.android', '')).toMatchObject({ key: 'plex', bg: '#1F1F23', fg: '#E5A00D' });
    expect(resolveTvApp('', 'Plex')).toMatchObject({ key: 'plex' });

    expect(resolveTvApp('com.plezy.tv', '')).toMatchObject({ key: 'plezy', bg: '#1D2230', fg: '#F2A93B' });
    expect(resolveTvApp('', 'Plezy')).toMatchObject({ key: 'plezy' });

    expect(resolveTvApp('org.jellyfin.androidtv', '')).toMatchObject({ key: 'jellyfin', bg: '#1C1732', fg: '#AA5CC3', accent: '#00A4DC' });
    expect(resolveTvApp('', 'Jellyfin')).toMatchObject({ key: 'jellyfin' });

    expect(resolveTvApp('com.netflix.ninja', 'Netflix')).toMatchObject({ key: 'netflix', bg: '#141414', fg: '#E50914' });
    expect(resolveTvApp('', 'NETFLIX')).toMatchObject({ key: 'netflix' });

    expect(resolveTvApp('com.google.android.youtube.tv', '')).toMatchObject({ key: 'youtube', bg: '#1A1A1D', fg: '#FF0033' });
    expect(resolveTvApp('', 'YouTube')).toMatchObject({ key: 'youtube' });

    expect(resolveTvApp('com.liskovsoft.smarttubetv.beta', '')).toMatchObject({ key: 'smarttube', bg: '#1D1B22', fg: '#F03E3E' });
    expect(resolveTvApp('com.teamsmart.videomanager.tv', '')).toMatchObject({ key: 'smarttube' });
    expect(resolveTvApp('', 'SmartTube')).toMatchObject({ key: 'smarttube' });

    expect(resolveTvApp('com.disney.disneyplus', '')).toMatchObject({ key: 'disney', bg: '#0D1B4C', fg: '#4DA3FF' });
    expect(resolveTvApp('', 'Disney+')).toMatchObject({ key: 'disney' });

    expect(resolveTvApp('com.amazon.amazonvideo.livingroom', '')).toMatchObject({ key: 'prime', bg: '#0F1E2E', fg: '#00A8E1' });
    expect(resolveTvApp('', 'Prime Video')).toMatchObject({ key: 'prime' });
    expect(resolveTvApp('', 'Prime')).toMatchObject({ key: 'prime' });

    expect(resolveTvApp('com.apple.atve.androidtv.appletv', '')).toMatchObject({ key: 'appletv', bg: '#18181B', fg: '#FFFFFF' });
    expect(resolveTvApp('', 'Apple TV')).toMatchObject({ key: 'appletv' });

    expect(resolveTvApp('com.spotify.tv.android', '')).toMatchObject({ key: 'spotify', bg: '#121C16', fg: '#1DB954' });
    expect(resolveTvApp('', 'Spotify')).toMatchObject({ key: 'spotify' });

    expect(resolveTvApp('tv.twitch.android.app', '')).toMatchObject({ key: 'twitch', bg: '#1D132B', fg: '#9146FF' });
    expect(resolveTvApp('', 'Twitch')).toMatchObject({ key: 'twitch' });

    expect(resolveTvApp('com.wbd.stream', '')).toMatchObject({ key: 'max', bg: '#0E1638', fg: '#6E8BFF' });
    expect(resolveTvApp('com.hbo.hbonow', '')).toMatchObject({ key: 'max' });
    expect(resolveTvApp('', 'Max')).toMatchObject({ key: 'max' });

    expect(resolveTvApp('org.xbmc.kodi', '')).toMatchObject({ key: 'kodi', bg: '#13222E', fg: '#17B2E7' });
    expect(resolveTvApp('', 'Kodi')).toMatchObject({ key: 'kodi' });

    expect(resolveTvApp('com.neilturner.aerialviews', '')).toMatchObject({ key: 'aerial', bg: '#17212B', fg: '#7CC4FA' });
    expect(resolveTvApp('', 'Aerial Views')).toMatchObject({ key: 'aerial' });
  });

  it('prefers SmartTube over YouTube when both terms appear', () => {
    expect(resolveTvApp('com.liskovsoft.smarttubetv', 'SmartTube YouTube')).toMatchObject({ key: 'smarttube' });
  });

  it('falls back to generic tv icon for Android TV launcher and unrecognized apps', () => {
    expect(resolveTvApp('com.google.android.tvlauncher', 'Android TV Home')).toMatchObject({
      key: 'tv',
      label: 'Android TV Home',
      bg: '#262A32',
      fg: '#E6E8EC',
    });
    expect(resolveTvApp('com.unknown.streambox', '')).toMatchObject({
      key: 'tv',
      label: 'TV',
      bg: '#262A32',
      fg: '#E6E8EC',
    });
  });

  it('does not false-match unrelated package ids containing max or prime substrings', () => {
    expect(resolveTvApp('com.cinema.imaxplayer', 'IMAX')).toMatchObject({ key: 'tv' });
    expect(resolveTvApp('com.example.primetime', 'Primetime')).toMatchObject({ key: 'tv' });
  });
});

describe('app shortcuts', () => {
  afterEach(() => vi.unstubAllGlobals());
  it('uses the host list when there is one, even an empty one', () => {
    expect(tvLaunchers(undefined)).toBe(TV_LAUNCHERS); expect(tvLaunchers({})).toBe(TV_LAUNCHERS);
    expect(tvLaunchers({ tvApps: [] })).toEqual([]);
    expect(tvLaunchers({ tvApps: [{ name: 'Radio', app: 'com.example.radio' }, { name: 'Radio again', app: 'com.example.radio' }] })).toEqual([{ label: 'Radio', app: 'com.example.radio' }]);
  });
  it('remembers hidden apps per player and survives bad data', () => {
    const kept = new Map<string, string>();
    vi.stubGlobal('localStorage', { getItem: (k: string) => kept.get(k) ?? null, setItem: (k: string, v: string) => void kept.set(k, v), removeItem: (k: string) => void kept.delete(k) });
    saveHiddenApps('a', ['com.example.radio']);
    expect(loadHiddenApps('a')).toEqual(['com.example.radio']); expect(loadHiddenApps('b')).toEqual([]);
    expect(localStorage.getItem('fb_hidden_tv_apps:a')).toBe('["com.example.radio"]');
    saveHiddenApps('a', []); expect(localStorage.getItem('fb_hidden_tv_apps:a')).toBeNull();
    expect(parseHiddenApps('{oops')).toEqual([]); expect(parseHiddenApps('{"a":1}')).toEqual([]); expect(parseHiddenApps('["x",2,"x"]')).toEqual(['x']);
  });
});

describe('tvVolumeTarget', () => {
  const room = (o: Partial<MediaRoom>) => ({ id: 7, playerId: 'tv', volume: 0.5, muted: false, canMute: true, volumeControl: 'discrete', sources: [], ...o }) as MediaRoom;
  it('goes to the room of the player', () => {
    expect(tvVolumeTarget([room({ canVolumeStep: true })], 'tv', 'up')).toEqual({ to: 'step', id: 7, dir: 'up' });
    expect(tvVolumeTarget([room({ volumeControl: 'relative' })], 'tv', 'down')).toEqual({ to: 'step', id: 7, dir: 'down' });
    expect(tvVolumeTarget([room({})], 'tv', 'up')).toEqual({ to: 'level', id: 7, volume: 0.53 });
    expect(tvVolumeTarget([room({ volume: 0.01 })], 'tv', 'down')).toEqual({ to: 'level', id: 7, volume: 0 });
    expect(tvVolumeTarget([room({ muted: true })], 'tv', 'mute')).toEqual({ to: 'mute', id: 7, muted: false });
  });
  it('falls back to the keys of the TV box', () => {
    expect(tvVolumeTarget([], 'tv', 'up')).toEqual({ to: 'key', key: 'VOLUME_UP' });
    expect(tvVolumeTarget([room({ playerId: 'other' })], 'tv', 'down')).toEqual({ to: 'key', key: 'VOLUME_DOWN' });
    expect(tvVolumeTarget([room({ volumeControl: 'none' })], 'tv', 'mute')).toEqual({ to: 'key', key: 'MUTE' });
    expect(tvVolumeTarget([room({ canMute: false })], 'tv', 'mute')).toEqual({ to: 'key', key: 'MUTE' });
  });
});
