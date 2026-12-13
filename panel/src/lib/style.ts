/** Visual themes for the panel: the original frosted glass look or the Studio theme. */
export type StyleTheme = 'glass' | 'studio';

/** localStorage key for the chosen style theme. */
export const STYLE_KEY = 'fb_style';
export const STYLES: readonly StyleTheme[] = ['glass', 'studio'];
export const DEFAULT_STYLE: StyleTheme = 'glass';

/** Parses a style name case-insensitively after trimming whitespace; returns null for anything else. */
export const parseStyle = (v: unknown): StyleTheme | null => {
  if (typeof v !== 'string') return null;
  const s = v.trim().toLowerCase();
  return s === 'glass' || s === 'studio' ? s : null;
};

/** Effective style theme: the query parameter wins over the stored preference, falling back to DEFAULT_STYLE. */
export const resolveStyle = (param: string | null | undefined, stored: string | null | undefined): StyleTheme =>
  parseStyle(param) ?? parseStyle(stored) ?? DEFAULT_STYLE;
