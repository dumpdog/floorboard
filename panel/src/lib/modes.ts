/** Last heating or cooling mode of each thermostat on this device (localStorage `fb_modes`: `{"<thermostat id>":"cool"}`): what the mode button shows while the thermostat is off. */
export const MODES_KEY = 'fb_modes';

export function parseModes(raw: string | null | undefined): Record<string, string> {
  try {
    const o: unknown = JSON.parse(raw ?? '');
    if (typeof o !== 'object' || o === null || Array.isArray(o)) return {};
    return Object.fromEntries(Object.entries(o).filter((e): e is [string, string] => typeof e[1] === 'string'));
  } catch { return {}; }
}
function read(): Record<string, string> { try { return parseModes(localStorage.getItem(MODES_KEY)); } catch { return {}; } }

/** The remembered mode if the thermostat still has it, else heat, else its first mode. `modes` is without "off". */
export function lastMode(id: number, modes: string[]): string {
  const m = read()[String(id)];
  return m !== undefined && modes.includes(m) ? m : modes.includes('heat') ? 'heat' : modes[0] ?? '';
}
export function rememberMode(id: number, mode: string): void {
  if (!mode || mode === 'off') return;
  const all = read();
  if (all[String(id)] === mode) return;
  all[String(id)] = mode;
  try { localStorage.setItem(MODES_KEY, JSON.stringify(all)); } catch { /* storage may be blocked */ }
}
