// Finding the host on the LAN by probing GET /healthz across the device's subnet.
import { DEFAULT_PORT, parseIPv4 } from './url';

export interface Iface { ip: string; prefix: number }

/** Addresses to probe for one interface: the /24 around the device (or the real subnet if smaller), without network, broadcast and self. */
export function subnetHosts(ip: string, prefix: number): string[] {
  const o = parseIPv4(ip);
  if (!o || prefix < 8 || prefix > 30) return [];
  const eff = Math.max(prefix, 24);                                  // never sweep more than 254 hosts per interface
  const n = ((o[0] << 24) | (o[1] << 16) | (o[2] << 8) | o[3]) >>> 0;
  const mask = (0xffffffff << (32 - eff)) >>> 0;
  const net = (n & mask) >>> 0, bcast = (net | ~mask) >>> 0;
  const out: string[] = [];
  for (let a = net + 1; a < bcast; a++) {
    if (a === n) continue;
    out.push(`${a >>> 24}.${(a >>> 16) & 255}.${(a >>> 8) & 255}.${a & 255}`);
  }
  // nearest addresses first: hosts are often assigned close to the device's own DHCP address
  return out.sort((x, y) => Math.abs(ipNum(x) - n) - Math.abs(ipNum(y) - n));
}
const ipNum = (s: string) => { const o = parseIPv4(s)!; return ((o[0] << 24) | (o[1] << 16) | (o[2] << 8) | o[3]) >>> 0; };

/** Candidate origins for all private interfaces, de-duplicated. Skips loopback and non-private addresses. */
export function planProbe(ifaces: Iface[], port = DEFAULT_PORT): string[] {
  const seen = new Set<string>();
  for (const f of ifaces) {
    const o = parseIPv4(f.ip);
    if (!o || o[0] === 127 || o[0] === 169) continue;
    const priv = o[0] === 10 || (o[0] === 172 && o[1] >= 16 && o[1] <= 31) || (o[0] === 192 && o[1] === 168);
    if (!priv) continue;
    for (const h of subnetHosts(f.ip, f.prefix)) seen.add(`http://${h}:${port}`);
  }
  return [...seen];
}

export interface ProbeOptions { concurrency?: number; budgetMs?: number; signal?: { aborted: boolean }; onFound?: (origin: string) => void; onProgress?: (done: number, total: number) => void; now?: () => number }

/**
 * Runs `probe` over the candidates with bounded concurrency, stopping when the budget is spent or the signal aborts.
 * `probe` resolves true when the candidate is a Floorboard host. Returns the hosts found.
 */
export async function runProbe(candidates: string[], probe: (origin: string) => Promise<boolean>, opts: ProbeOptions = {}): Promise<string[]> {
  const { concurrency = 48, budgetMs = 3000, signal, onFound, onProgress, now = Date.now } = opts;
  const start = now(), found: string[] = [];
  let next = 0, done = 0;
  const worker = async () => {
    while (next < candidates.length && !signal?.aborted && now() - start < budgetMs) {
      const origin = candidates[next++];
      let hit = false;
      try { hit = await probe(origin); } catch { hit = false; }
      done++; onProgress?.(done, candidates.length);
      if (hit) { found.push(origin); onFound?.(origin); }
    }
  };
  await Promise.all(Array.from({ length: Math.min(concurrency, candidates.length) }, worker));
  return found;
}

/** "10.20.30.0/24", "10.20.30.0" or "10.20.30" -> the interface to sweep (network address, prefix). Null if not understood. */
export function parseSubnet(input: string): Iface | null {
  const m = /^\s*(\d{1,3}(?:\.\d{1,3}){2,3})(?:\/(\d{1,2}))?\s*$/.exec(input);
  if (!m) return null;
  const parts = m[1].split('.');
  while (parts.length < 4) parts.push('0');
  const o = parseIPv4(parts.join('.'));
  if (!o) return null;
  const prefix = m[2] === undefined ? 24 : Number(m[2]);
  if (prefix < 8 || prefix > 30) return null;
  return { ip: o.join('.'), prefix };
}

/** What to say after a sweep. The time budget can end it early, and then "no host" would claim more than was checked. */
export function sweepNote(found: number, checked: number, total: number): string {
  const partial = checked < total, of = `Checked ${checked} of ${total} addresses`;
  if (found) return `Found ${found}. ${partial ? `${of}. ` : ''}Tap one to connect.`;
  return partial ? `${of} — no host found. Enter its address below.` : 'No host found. Enter its address below.';
}
