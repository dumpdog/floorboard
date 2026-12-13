import { describe, expect, it } from 'vitest';
import { resolveTvApp } from './tv-apps';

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
