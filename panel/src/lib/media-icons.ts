import type { BrowseItem } from './protocol';

/** Icon for a browse row, or null to use the row's own thumbnail (or the fallback icon when it has none). */
type Rule = [RegExp, string];
const BY_TITLE: Rule[] = [
  [/^(my )?favou?rites?$|^starred$|^liked( songs)?$/, 'heart'],
  [/\bplex\b|\blibrary\b|\bsonos\b.*\blibrary\b/, 'library'],
  [/^my media$|^media source$|^local media$|^media$|^media browser$|^photos?$|^pictures$/, 'albums'],
  [/radio|tunein|tune in|podcast|iheart|shoutcast/, 'radio'],
  [/unifi|protect|camera|doorbell|nvr|frigate|surveillance/, 'camera'],
  [/spotify|apple music|deezer|tidal|qobuz|amazon music|youtube music|soundcloud|napster|pandora|music assistant|music/, 'media'],
  [/^playlists?$/, 'list'],
  [/^artists?$/, 'user'],
  [/^albums?$/, 'albums'],
];

/**
 * Sources and folders (the top level of Home Assistant's media browser: Favorites, Plex, My media, Radio Browser, camera sources...) arrive with
 * brand thumbnails that clash with the panel, so they get one of its own line icons. Content with real cover art (albums, artists, playlists,
 * tracks, stations) returns null and keeps its picture. Actions return null as well.
 */
/** Icon names the panel can draw for a line-in source (STATE-BUS v1.16); anything else falls back to the generic music icon. */
const SOURCE_ICONS = ['turntable'];
export const sourceIconName = (icon: string | undefined): string => (icon && SOURCE_ICONS.includes(icon) ? icon : 'media');

export function mediaIcon(it: Pick<BrowseItem, 'title' | 'kind' | 'artUrl' | 'icon'>): string | null {
  if (it.kind === 'source') return sourceIconName(it.icon);
  if (it.kind !== 'folder') return null;
  const t = it.title.trim().toLowerCase();
  for (const [re, icon] of BY_TITLE) if (re.test(t)) return icon;
  return 'folder';
}
