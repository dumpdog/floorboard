// URL handling for the Floorboard host address the user types or discovery finds. Pure functions, no platform APIs.

export const DEFAULT_PORT = 8095;

const IPV4 = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/;

export function parseIPv4(s: string): number[] | null {
  const m = IPV4.exec(s);
  if (!m) return null;
  const o = m.slice(1).map(Number);
  return o.every(n => n >= 0 && n <= 255) ? o : null;
}

/** True for hosts that are on the local network by name or address: private/loopback/link-local IPs, .local/.lan names, bare names. */
export function isLocalHost(host: string): boolean {
  const h = host.toLowerCase().replace(/^\[|\]$/g, '');
  const v4 = parseIPv4(h);
  if (v4) {
    const [a, b] = v4;
    return a === 10 || a === 127 || (a === 172 && b >= 16 && b <= 31) || (a === 192 && b === 168) || (a === 169 && b === 254);
  }
  if (h.includes(':')) return h === '::1' || /^f[cd]/.test(h) || /^fe[89ab]/.test(h);   // IPv6 loopback, ULA, link-local
  if (!h.includes('.')) return true;                                                      // single label: "floorboard", "localhost"
  return /\.(local|lan|home|internal|localdomain)$/.test(h) || h.endsWith('.home.arpa');
}

export type NormaliseResult = { ok: true; origin: string; host: string } | { ok: false; error: string };

/**
 * Turns user input ("192.0.2.5", "floorboard.local:8095", "http://host/", "https://panel.example.com") into an origin with no
 * trailing path. A bare host gets http and port 8095. Plain http is only accepted for local hosts; anything else must be https.
 */
export function normaliseHostInput(input: string): NormaliseResult {
  let s = input.trim();
  if (!s) return { ok: false, error: 'Enter the address of your Floorboard host.' };
  const hasScheme = /^[a-z][a-z0-9+.-]*:\/\//i.test(s);
  if (hasScheme && !/^https?:\/\//i.test(s)) return { ok: false, error: 'Use an http:// or https:// address.' };
  if (!hasScheme) s = 'http://' + s;
  let u: URL;
  try { u = new URL(s); } catch { return { ok: false, error: 'That is not a valid address.' }; }
  if (!u.hostname) return { ok: false, error: 'That is not a valid address.' };
  if (u.username || u.password) return { ok: false, error: 'Do not put a user name or password in the address.' };
  const https = u.protocol === 'https:';
  if (!https && !isLocalHost(u.hostname)) return { ok: false, error: 'Plain http is only allowed for hosts on your local network. Use https for anything else.' };
  const explicitPort = u.port !== '';
  // a bare local host means the default Floorboard port; an explicit https URL keeps its own default (443)
  const port = explicitPort ? u.port : (hasScheme && https ? '' : String(DEFAULT_PORT));
  const hostPart = u.hostname.includes(':') && !u.hostname.startsWith('[') ? `[${u.hostname}]` : u.hostname;
  const origin = `${u.protocol}//${hostPart}${port ? ':' + port : ''}`;
  return { ok: true, origin, host: hostPart + (port ? ':' + port : '') };
}
