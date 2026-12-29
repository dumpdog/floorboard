import type { MediaRoom, Player } from './protocol';

export type TvAppKey =
  | 'plex'
  | 'plezy'
  | 'jellyfin'
  | 'netflix'
  | 'youtube'
  | 'smarttube'
  | 'disney'
  | 'prime'
  | 'appletv'
  | 'spotify'
  | 'twitch'
  | 'max'
  | 'kodi'
  | 'aerial'
  | 'tv';

export interface TvAppMeta {
  key: TvAppKey;
  label: string;
  bg: string;
  fg: string;
  accent?: string;
}

const APPS: Record<TvAppKey, TvAppMeta> = {
  plex: { key: 'plex', label: 'Plex', bg: '#1F1F23', fg: '#E5A00D' },
  plezy: { key: 'plezy', label: 'Plezy', bg: '#1D2230', fg: '#F2A93B', accent: '#6E8BFF' },
  jellyfin: { key: 'jellyfin', label: 'Jellyfin', bg: '#1C1732', fg: '#AA5CC3', accent: '#00A4DC' },
  netflix: { key: 'netflix', label: 'Netflix', bg: '#141414', fg: '#E50914' },
  youtube: { key: 'youtube', label: 'YouTube', bg: '#1A1A1D', fg: '#FF0033', accent: '#FFFFFF' },
  smarttube: { key: 'smarttube', label: 'SmartTube', bg: '#1D1B22', fg: '#F03E3E', accent: '#FFFFFF' },
  disney: { key: 'disney', label: 'Disney+', bg: '#0D1B4C', fg: '#4DA3FF', accent: '#FFFFFF' },
  prime: { key: 'prime', label: 'Prime Video', bg: '#0F1E2E', fg: '#00A8E1', accent: '#FFFFFF' },
  appletv: { key: 'appletv', label: 'Apple TV', bg: '#18181B', fg: '#FFFFFF' },
  spotify: { key: 'spotify', label: 'Spotify', bg: '#121C16', fg: '#1DB954' },
  twitch: { key: 'twitch', label: 'Twitch', bg: '#1D132B', fg: '#9146FF', accent: '#FFFFFF' },
  max: { key: 'max', label: 'Max', bg: '#0E1638', fg: '#6E8BFF', accent: '#FFFFFF' },
  kodi: { key: 'kodi', label: 'Kodi', bg: '#13222E', fg: '#17B2E7', accent: '#FFFFFF' },
  aerial: { key: 'aerial', label: 'Aerial Views', bg: '#17212B', fg: '#7CC4FA', accent: '#E6F4FF' },
  tv: { key: 'tv', label: 'TV', bg: '#262A32', fg: '#E6E8EC' },
};

const MATCHERS: { key: TvAppKey; test: (s: string) => boolean }[] = [
  { key: 'smarttube', test: (s) => s.includes('smarttube') || s.includes('teamsmart') || s.includes('liskovsoft') },
  { key: 'plezy', test: (s) => s.includes('plezy') },
  { key: 'plex', test: (s) => s.includes('com.plexapp') || s.includes('plex') },
  { key: 'jellyfin', test: (s) => s.includes('jellyfin') || s.includes('org.jellyfin') },
  { key: 'netflix', test: (s) => s.includes('netflix') },
  { key: 'youtube', test: (s) => s.includes('youtube') },
  { key: 'disney', test: (s) => s.includes('disney') },
  { key: 'prime', test: (s) => s.includes('amazonvideo') || s.includes('prime video') || /(?:^|[._\s-])prime(?:$|[._\s-])/.test(s) },
  { key: 'appletv', test: (s) => s.includes('appletv') || s.includes('apple tv') },
  { key: 'spotify', test: (s) => s.includes('spotify') },
  { key: 'twitch', test: (s) => s.includes('twitch') },
  { key: 'max', test: (s) => s.includes('wbd.stream') || s.includes('hbo') || /(?:^|[._\s-])max(?:$|[._\s-])/.test(s) },
  { key: 'kodi', test: (s) => s.includes('kodi') || s.includes('xbmc') },
  { key: 'aerial', test: (s) => s.includes('aerialviews') || s.includes('aerial') },
];

/** Launch shortcuts of the TV remote: label and Android package id (the host turns a package into a launch link). */
export const TV_LAUNCHERS: TvLauncher[] = [
  { label: 'YouTube', app: 'com.google.android.youtube.tv' },
  { label: 'Netflix', app: 'com.netflix.ninja' },
  { label: 'Plex', app: 'com.plexapp.android' },
  { label: 'Jellyfin', app: 'org.jellyfin.androidtv' },
  { label: 'Disney+', app: 'com.disney.disneyplus' },
  { label: 'Prime Video', app: 'com.amazon.amazonvideo.livingroom' },
];

export interface TvLauncher { label: string; app: string }

/** The app shortcuts of a player's remote: the host's `tvApps` when it sends them (an empty list means none), else the built-in ones. One button per app. */
export function tvLaunchers(p: Pick<Player, 'tvApps'> | undefined): TvLauncher[] {
  if (!Array.isArray(p?.tvApps)) return TV_LAUNCHERS;
  const seen = new Set<string>();
  return p.tvApps.filter((a) => !!a.name && !!a.app && !seen.has(a.app) && !!seen.add(a.app)).map((a) => ({ label: a.name, app: a.app }));
}

// Shortcuts hidden on this device, per player.
const hiddenKey = (playerId: string) => 'fb_hidden_tv_apps:' + playerId;
export function parseHiddenApps(raw: string | null | undefined): string[] {
  try { const v: unknown = JSON.parse(raw ?? '[]'); return Array.isArray(v) ? [...new Set(v.filter((x): x is string => typeof x === 'string'))] : []; } catch { return []; }
}
export function loadHiddenApps(playerId: string): string[] {
  try { return parseHiddenApps(localStorage.getItem(hiddenKey(playerId))); } catch { return []; }
}
export function saveHiddenApps(playerId: string, apps: string[]): void {
  try { if (apps.length > 0) localStorage.setItem(hiddenKey(playerId), JSON.stringify(apps)); else localStorage.removeItem(hiddenKey(playerId)); } catch { /* storage may be blocked */ }
}

export type TvVolumeAction = 'up' | 'down' | 'mute';
export type TvVolumeTarget =
  | { to: 'step'; id: number; dir: 'up' | 'down' }
  | { to: 'level'; id: number; volume: number }
  | { to: 'mute'; id: number; muted: boolean }
  | { to: 'key'; key: 'VOLUME_UP' | 'VOLUME_DOWN' | 'MUTE' };
const LEVEL_STEP = 0.03;

/** Where a volume button of the remote goes: the media room of this player (whatever makes its sound), else the TV box itself. */
export function tvVolumeTarget(media: MediaRoom[], playerId: string, action: TvVolumeAction): TvVolumeTarget {
  const m = media.find((r) => r.playerId === playerId && (r.canVolumeStep || r.volumeControl === 'discrete' || r.volumeControl === 'relative'));
  if (!m || (action === 'mute' && !m.canMute)) return { to: 'key', key: action === 'up' ? 'VOLUME_UP' : action === 'down' ? 'VOLUME_DOWN' : 'MUTE' };
  if (action === 'mute') return { to: 'mute', id: m.id, muted: !m.muted };
  if (m.canVolumeStep || m.volumeControl === 'relative') return { to: 'step', id: m.id, dir: action };
  return { to: 'level', id: m.id, volume: Math.min(1, Math.max(0, Math.round((m.volume + (action === 'up' ? LEVEL_STEP : -LEVEL_STEP)) * 100) / 100)) };
}

export const TV_APP_FALLBACK: TvAppMeta = APPS.tv;

/** Resolve a TV / Android TV package id or app name to its badge metadata, or null when both are empty. */
export function resolveTvApp(appId?: string, appName?: string): TvAppMeta | null {
  const id = (appId ?? '').trim();
  const name = (appName ?? '').trim();
  if (!id && !name) return null;

  const idLow = id.toLowerCase();
  const nameLow = name.toLowerCase();
  for (const m of MATCHERS) {
    if ((idLow && m.test(idLow)) || (nameLow && m.test(nameLow))) return APPS[m.key];
  }
  return { ...APPS.tv, label: name || APPS.tv.label };
}
