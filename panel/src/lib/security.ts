// Security tab logic (docs/SECURITY-CONTRACT.md): alarm state words, arm/disarm commands, keypad, camera refresh timing, sensor words.
// Pure functions, no DOM. The alarm code only ever lives in a keypad's local state and in the one command that carries it.
import type { Alarm, CommandInput, SecuritySensor } from './protocol';

export type Tone = 'ok' | 'accent' | 'warn' | 'bad' | 'muted';
export interface AlarmLook { label: string; tone: Tone; armed: boolean; busy: boolean; canDisarm: boolean }

const STATES: Record<string, AlarmLook> = {
  disarmed: { label: 'Disarmed', tone: 'ok', armed: false, busy: false, canDisarm: false },
  armed_home: { label: 'Armed home', tone: 'accent', armed: true, busy: false, canDisarm: true },
  armed_away: { label: 'Armed away', tone: 'accent', armed: true, busy: false, canDisarm: true },
  armed_night: { label: 'Armed night', tone: 'accent', armed: true, busy: false, canDisarm: true },
  armed_vacation: { label: 'Armed vacation', tone: 'accent', armed: true, busy: false, canDisarm: true },
  armed_custom_bypass: { label: 'Armed with bypass', tone: 'accent', armed: true, busy: false, canDisarm: true },
  arming: { label: 'Arming', tone: 'warn', armed: false, busy: true, canDisarm: true },
  pending: { label: 'Entry delay', tone: 'warn', armed: false, busy: true, canDisarm: true },
  disarming: { label: 'Disarming', tone: 'warn', armed: false, busy: true, canDisarm: false },
  triggered: { label: 'Alarm triggered', tone: 'bad', armed: false, busy: false, canDisarm: true },
  unavailable: { label: 'Unavailable', tone: 'muted', armed: false, busy: false, canDisarm: false },
};
export function alarmLook(state: string, online = true): AlarmLook {
  if (!online) return STATES.unavailable;
  return STATES[state] ?? { label: state ? state.replace(/_/g, ' ') : 'Unknown', tone: 'muted', armed: false, busy: false, canDisarm: false };
}

export const MODE_LABEL: Record<string, string> = { away: 'Away', home: 'Home', night: 'Night', vacation: 'Vacation', custom_bypass: 'Bypass' };
const MODE_ORDER = ['away', 'home', 'night', 'vacation', 'custom_bypass'];
export const modeLabel = (m: string): string => MODE_LABEL[m] ?? m.charAt(0).toUpperCase() + m.slice(1).replace(/_/g, ' ');
/** The alarm's modes in a fixed display order (unknown modes last). */
export function orderedModes(modes: string[] | undefined): string[] {
  const rank = (m: string) => { const i = MODE_ORDER.indexOf(m); return i < 0 ? MODE_ORDER.length : i; };
  return [...(modes ?? [])].sort((a, b) => rank(a) - rank(b));
}

/** Does this action need a code from the user? Disarm: whenever the panel has a code format. Arm: also needs codeArmRequired. */
export function needsCode(a: Pick<Alarm, 'codeFormat' | 'codeArmRequired'>, action: 'arm' | 'disarm'): boolean {
  if (a.codeFormat !== 'number' && a.codeFormat !== 'text') return false;
  return action === 'disarm' ? true : a.codeArmRequired !== false;
}

/** Commands. The code field is only present when a non-empty code is given. */
export function armCommand(id: number, mode: string, code?: string, reqId?: string): CommandInput {
  return { cmd: 'alarm.arm', id, mode, ...(code ? { code } : {}), ...(reqId ? { reqId } : {}) };
}
export function disarmCommand(id: number, code?: string, reqId?: string): CommandInput {
  return { cmd: 'alarm.disarm', id, ...(code ? { code } : {}), ...(reqId ? { reqId } : {}) };
}

/** Dot in the sidebar: red when any alarm is triggered, accent when any is armed, amber while arming/entry delay. */
export type SecurityLevel = 'triggered' | 'armed' | 'busy' | 'none';
export function securityLevel(alarms: Pick<Alarm, 'state' | 'online'>[]): SecurityLevel {
  const looks = alarms.filter((a) => a.online).map((a) => alarmLook(a.state));
  if (alarms.some((a) => a.online && a.state === 'triggered')) return 'triggered';
  if (looks.some((l) => l.armed)) return 'armed';
  if (looks.some((l) => l.busy)) return 'busy';
  return 'none';
}

// ---- keypad ----

export const CODE_MAX = 12;
export const keypadAppend = (code: string, digit: string, max = CODE_MAX): string => (/^[0-9]$/.test(digit) && code.length < max ? code + digit : code);
export const keypadBackspace = (code: string): string => code.slice(0, -1);
/** Digits-only for number panels (a pasted or typed non-digit is dropped); text panels keep the text as is. */
export const sanitizeCode = (code: string, format: 'number' | 'text' | null): string => (format === 'number' ? code.replace(/[^0-9]/g, '').slice(0, CODE_MAX) : code);
export const maskCode = (code: string): string => '•'.repeat(code.length);

/** Tracks arm/disarm requests in flight. The host answers a failure with an error carrying the reqId; success is a state change on that alarm
 *  (resolves early) or silence for `settleMs` (resolves). The code is never stored here, only the reqId and alarm id. */
export class SecurityRequests {
  private pending = new Map<string, { alarmId: number; resolve(): void; reject(e: Error): void; timer: ReturnType<typeof setTimeout> }>();

  begin(reqId: string, alarmId: number, settleMs = 3000): Promise<void> {
    return new Promise<void>((resolve, reject) => {
      const timer = setTimeout(() => { this.pending.delete(reqId); resolve(); }, settleMs);
      this.pending.set(reqId, { alarmId, resolve, reject, timer });
    });
  }
  /** True when the error belonged to one of our requests (it is then not a model problem). */
  onError(message: string, reqId?: string): boolean {
    if (!reqId) return false;
    const p = this.pending.get(reqId); if (!p) return false;
    clearTimeout(p.timer); this.pending.delete(reqId); p.reject(new Error(message));
    return true;
  }
  onAlarmChange(alarmId: number): void {
    for (const [reqId, p] of [...this.pending]) if (p.alarmId === alarmId) { clearTimeout(p.timer); this.pending.delete(reqId); p.resolve(); }
  }
}

// ---- camera refresh ----

export const SNAPSHOT_MS = 2000;
export const SNAPSHOT_LOWPOWER_MS = 10000;
/** Milliseconds between snapshot refreshes, or null for none: only while the Security screen is shown and the page is visible. */
export function snapshotInterval(o: { screenActive: boolean; pageVisible: boolean; lowPower: boolean }): number | null {
  if (!o.screenActive || !o.pageVisible) return null;
  return o.lowPower ? SNAPSHOT_LOWPOWER_MS : SNAPSHOT_MS;
}
/** Snapshot URL with a cache buster (the host sends no-store, but a panel browser may still cache). */
export function snapshotSrc(url: string, t: number): string { return url + (url.includes('?') ? '&' : '?') + 't=' + t; }

// ---- sensors ----

const SENSOR_ICON: Record<string, string> = {
  door: 'door', garage_door: 'door', opening: 'door', window: 'window', motion: 'motion', occupancy: 'motion', presence: 'motion',
  smoke: 'flame', gas: 'flame', carbon_monoxide: 'flame', moisture: 'drop', tamper: 'alert', vibration: 'alert', safety: 'alert', sound: 'alert',
};
export const sensorIcon = (cls: string): string => SENSOR_ICON[cls] ?? 'shield';
const WORDS: Record<string, [string, string]> = {
  door: ['Open', 'Closed'], garage_door: ['Open', 'Closed'], opening: ['Open', 'Closed'], window: ['Open', 'Closed'],
  motion: ['Motion', 'Clear'], occupancy: ['Occupied', 'Clear'], presence: ['Present', 'Clear'],
  smoke: ['Smoke', 'OK'], gas: ['Gas', 'OK'], carbon_monoxide: ['CO alarm', 'OK'], moisture: ['Wet', 'Dry'],
  tamper: ['Tampered', 'OK'], vibration: ['Vibration', 'OK'], safety: ['Unsafe', 'OK'], sound: ['Sound', 'Quiet'],
};
export function sensorState(s: Pick<SecuritySensor, 'class' | 'on' | 'online'>): string {
  if (!s.online) return 'Offline';
  const w = WORDS[s.class] ?? ['Alarm', 'OK'];
  return s.on ? w[0] : w[1];
}
/** Sensors that are alarming/open/active are urgent; smoke, gas, CO and water are loud, doors and motion are just "active". */
export const sensorLoud = (s: Pick<SecuritySensor, 'class'>): boolean => ['smoke', 'gas', 'carbon_monoxide', 'moisture', 'tamper'].includes(s.class);
/** Active first, then online, then by room name and sensor name. */
export function sortSensors(sensors: SecuritySensor[], roomName: (id: number) => string): SecuritySensor[] {
  const rank = (s: SecuritySensor) => (s.online && s.on ? 0 : s.online ? 1 : 2);
  return [...sensors].sort((a, b) => rank(a) - rank(b) || roomName(a.roomId).localeCompare(roomName(b.roomId)) || a.name.localeCompare(b.name));
}
