import { describe, expect, it } from 'vitest';
import {
  COLOR_THEMES,
  DEFAULT_STYLE,
  DEFAULT_THEME,
  STYLE_KEY,
  STYLES,
  THEME_KEY,
  parseColorTheme,
  parseStyle,
  resolveColorTheme,
  resolveStyle,
} from './style';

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

  it('resolves style with precedence queryParam > stored > serverDefault > fallback', () => {
    expect(resolveStyle(null, null)).toBe(DEFAULT_STYLE);
    expect(resolveStyle(undefined, undefined, undefined)).toBe(DEFAULT_STYLE);
    // query param beats stored and serverDefault
    expect(resolveStyle('studio', 'glass', 'glass')).toBe('studio');
    expect(resolveStyle('glass', 'studio', 'studio')).toBe('glass');
    expect(resolveStyle('  STUDIO ', 'glass', 'glass')).toBe('studio');
    // stored beats serverDefault
    expect(resolveStyle(null, 'studio', 'glass')).toBe('studio');
    expect(resolveStyle(undefined, 'glass', 'studio')).toBe('glass');
    expect(resolveStyle(undefined, '  Studio ', 'glass')).toBe('studio');
    expect(resolveStyle('invalid', 'studio', 'glass')).toBe('studio');
    expect(resolveStyle('', 'studio', 'glass')).toBe('studio');
    // serverDefault beats fallback when query and stored are absent or invalid
    expect(resolveStyle(null, null, 'studio')).toBe('studio');
    expect(resolveStyle('bad', 'bad', '  STUDIO ')).toBe('studio');
    expect(resolveStyle(null, undefined, 'glass')).toBe('glass');
    // fallback when all three are absent or invalid
    expect(resolveStyle('invalid', 'also-invalid', 'nope')).toBe(DEFAULT_STYLE);
  });
});

describe('color theme', () => {
  it('exposes the expected defaults and constants', () => {
    expect(THEME_KEY).toBe('hp_theme');
    expect(COLOR_THEMES).toEqual(['dark', 'light']);
    expect(DEFAULT_THEME).toBe('dark');
  });

  it('parses valid color modes case-insensitively and rejects invalid values', () => {
    expect(parseColorTheme('dark')).toBe('dark');
    expect(parseColorTheme('light')).toBe('light');
    expect(parseColorTheme('  LIGHT \n')).toBe('light');
    expect(parseColorTheme('DaRk')).toBe('dark');
    expect(parseColorTheme('')).toBeNull();
    expect(parseColorTheme('studio')).toBeNull();
    expect(parseColorTheme(null)).toBeNull();
    expect(parseColorTheme(undefined)).toBeNull();
    expect(parseColorTheme(123)).toBeNull();
  });

  it('resolves color mode with precedence queryParam > stored > serverDefault > fallback', () => {
    expect(resolveColorTheme(null, null)).toBe(DEFAULT_THEME);
    expect(resolveColorTheme(undefined, undefined, undefined)).toBe(DEFAULT_THEME);
    // query param beats stored and serverDefault
    expect(resolveColorTheme('light', 'dark', 'dark')).toBe('light');
    expect(resolveColorTheme('dark', 'light', 'light')).toBe('dark');
    expect(resolveColorTheme(' LIGHT ', 'dark', 'dark')).toBe('light');
    // stored beats serverDefault
    expect(resolveColorTheme(null, 'light', 'dark')).toBe('light');
    expect(resolveColorTheme(null, 'dark', 'light')).toBe('dark');
    expect(resolveColorTheme('bad', 'light', 'dark')).toBe('light');
    // serverDefault beats fallback
    expect(resolveColorTheme(null, null, 'light')).toBe('light');
    expect(resolveColorTheme('bad', 'bad', ' LIGHT ')).toBe('light');
    expect(resolveColorTheme(null, undefined, 'dark')).toBe('dark');
    // fallback when all invalid
    expect(resolveColorTheme('x', 'y', 'z')).toBe(DEFAULT_THEME);
  });
});
