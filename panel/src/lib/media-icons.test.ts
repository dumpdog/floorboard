import { describe, expect, it } from 'vitest';
import { mediaIcon, sourceIconName } from './media-icons';
import type { BrowseItem } from './protocol';

const f = (title: string, extra: Partial<BrowseItem> = {}): BrowseItem => ({ title, subtitle: '', artUrl: '/api/art/x/abc', kind: 'folder', ...extra });

describe('mediaIcon', () => {
  it('maps known sources to line icons even though they carry brand thumbnails', () => {
    expect(mediaIcon(f('Favorites'))).toBe('heart');
    expect(mediaIcon(f('Plex'))).toBe('library');
    expect(mediaIcon(f('Plex library'))).toBe('library');
    expect(mediaIcon(f('My media'))).toBe('albums');
    expect(mediaIcon(f('Radio Browser'))).toBe('radio');
    expect(mediaIcon(f('TuneIn'))).toBe('radio');
    expect(mediaIcon(f('UniFi Protect'))).toBe('camera');
    expect(mediaIcon(f('Spotify'))).toBe('media');
    expect(mediaIcon(f('Apple Music'))).toBe('media');
    expect(mediaIcon(f('Playlists'))).toBe('list');
  });
  it('gives every other folder a folder icon', () => {
    expect(mediaIcon(f('Garage recordings'))).toBe('folder');
    expect(mediaIcon(f('', { artUrl: '' }))).toBe('folder');
  });
  it('keeps real artwork for content', () => {
    for (const kind of ['album', 'artist', 'playlist', 'track'] as const) expect(mediaIcon(f('Favorites', { kind }))).toBeNull();
  });
  it('leaves actions alone', () => { expect(mediaIcon(f('Shuffle all', { kind: 'action' }))).toBeNull(); });
});

describe('line-in sources', () => {
  it('shows a source row with its own icon, never its thumbnail', () => {
    expect(mediaIcon(f('Turntable', { kind: 'source', icon: 'turntable', artUrl: '' }))).toBe('turntable');
    expect(mediaIcon(f('Tape deck', { kind: 'source', icon: 'cassette' }))).toBe('media');
    expect(sourceIconName(undefined)).toBe('media');
    expect(sourceIconName('turntable')).toBe('turntable');
  });
});
