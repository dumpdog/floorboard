import { describe, expect, it } from 'vitest';
import { DEFAULT_STYLE, STYLE_KEY, STYLES, parseStyle, resolveStyle } from './style';

describe('style theme', () => {
  it('exposes the expected defaults and constants', () => {
    expect(STYLE_KEY).toBe('fb_style');
    expect(STYLES).toEqual(['glass', 'studio']);
    expect(DEFAULT_STYLE).toBe('glass');
  });

  it('parses valid style names case-insensitively and trims whitespace', () => {
    expect(parseStyle('glass')).toBe('glass');
    expect(parseStyle('studio')).toBe('studio');
    expect(parseStyle('GLASS')).toBe('glass');
    expect(parseStyle('Studio')).toBe('studio');
    expect(parseStyle('  studio \t\n')).toBe('studio');
    expect(parseStyle('\t GlAsS  ')).toBe('glass');
  });

  it('rejects empty, unknown, and non-string values', () => {
    expect(parseStyle('')).toBeNull();
    expect(parseStyle('   ')).toBeNull();
    expect(parseStyle('dark')).toBeNull();
    expect(parseStyle('studio2')).toBeNull();
    expect(parseStyle(null)).toBeNull();
    expect(parseStyle(undefined)).toBeNull();
    expect(parseStyle(42)).toBeNull();
    expect(parseStyle({})).toBeNull();
  });

  it('prefers a valid query param over stored value and falls back to the default', () => {
    expect(resolveStyle(null, null)).toBe(DEFAULT_STYLE);
    expect(resolveStyle(undefined, undefined)).toBe(DEFAULT_STYLE);
    expect(resolveStyle('studio', 'glass')).toBe('studio');
    expect(resolveStyle('glass', 'studio')).toBe('glass');
    expect(resolveStyle('  STUDIO ', 'glass')).toBe('studio');
    expect(resolveStyle(null, 'studio')).toBe('studio');
    expect(resolveStyle(undefined, '  Studio ')).toBe('studio');
    expect(resolveStyle('invalid', 'studio')).toBe('studio');
    expect(resolveStyle('', 'studio')).toBe('studio');
    expect(resolveStyle('invalid', 'also-invalid')).toBe(DEFAULT_STYLE);
  });
});
