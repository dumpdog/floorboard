/** Visual themes for the panel: the original frosted glass look or the Studio theme. */
export type StyleTheme = 'glass' | 'studio';

/** Color modes for the panel. */
export type ColorTheme = 'dark' | 'light';

/** localStorage keys for per-device overrides. */
export const STYLE_KEY = 'fb_style';
export const THEME_KEY = 'hp_theme';
export const STYLES: readonly StyleTheme[] = ['glass', 'studio'];
export const COLOR_THEMES: readonly ColorTheme[] = ['dark', 'light'];
export const DEFAULT_STYLE: StyleTheme = 'glass';
export const DEFAULT_THEME: ColorTheme = 'dark';

/** Parses a style name case-insensitively after trimming whitespace; returns null for anything else. */
export const parseStyle = (v: unknown): StyleTheme | null => {
  if (typeof v !== 'string') return null;
  const s = v.trim().toLowerCase();
  return s === 'glass' || s === 'studio' ? s : null;
};

/** Parses a color mode case-insensitively after trimming whitespace; returns null for anything else. */
export const parseColorTheme = (v: unknown): ColorTheme | null => {
  if (typeof v !== 'string') return null;
  const s = v.trim().toLowerCase();
  return s === 'dark' || s === 'light' ? s : null;
};

/** Effective style theme: query param > localStorage override > server default > fallback. */
export const resolveStyle = (
  param: string | null | undefined,
  stored: string | null | undefined,
  serverDefault?: string | null | undefined,
): StyleTheme =>
  parseStyle(param) ?? parseStyle(stored) ?? parseStyle(serverDefault) ?? DEFAULT_STYLE;

/** Effective color mode: query param > localStorage override > server default > fallback. */
export const resolveColorTheme = (
  param: string | null | undefined,
  stored: string | null | undefined,
  serverDefault?: string | null | undefined,
): ColorTheme =>
  parseColorTheme(param) ?? parseColorTheme(stored) ?? parseColorTheme(serverDefault) ?? DEFAULT_THEME;
