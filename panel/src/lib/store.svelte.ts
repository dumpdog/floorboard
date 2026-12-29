import { BusClient } from './bus-client';
import { BrowseController, type BrowseState } from './browse';
import type { ZoneOp } from './zones';
import { emptyModel, linkedPlayerId, lightsOnIds, sourceName, type ModelData } from './model';
import type { CommandInput, GroupAction, GroupResultMsg, GroupScope, HostState, Light, MediaRoom, Player, TvKey } from './protocol';
import { groupResultText, needsConfirm, scopeKey } from './actions';
import { RateLimited } from './ratelimit';
import { WsTransport } from './ws-transport';
import type { Transport } from './transport';

import { lockCommand, LockRequests, unlockCommand, type LockAction, type LockOp } from './locks';
import { armCommand, disarmCommand, SecurityRequests } from './security';
import { parseHash, type Route } from './route';
import { SaveTracker } from './floorplan/remote';
import { THEME_KEY, parseColorTheme, resolveColorTheme, type ColorTheme } from './style';
import { ui } from './ui.svelte';

const LAST_ROOM_KEY = 'fb_last_room';
function readLastRoom(): number | null {
  try { const n = Number.parseInt(localStorage.getItem(LAST_ROOM_KEY) ?? '', 10); return Number.isFinite(n) ? n : null; } catch { return null; }
}

class Store {
  data: ModelData = $state(emptyModel());
  online = $state(false);
  lastMessageAt = $state(0);
  messages = $state(0);
  notes = $state<string[]>([]);
  errors = $state<string[]>([]);
  route: Route = $state(parseHash(typeof location === 'undefined' ? '' : location.hash));
  /** Color mode: `?theme=` > local override (`hp_theme`) > host `panelDefaults` > fallback. */
  private storedTheme = $state<ColorTheme | null>(null);
  serverTheme = $state<ColorTheme | null>(null);
  private themeParam = $state<string | null>(null);
  get theme(): ColorTheme { return resolveColorTheme(this.themeParam, this.storedTheme, this.serverTheme); }
  get hasThemeOverride(): boolean { return this.storedTheme !== null; }
  get themeForced(): boolean { return parseColorTheme(this.themeParam) !== null; }
  transportLabel = $state('');
  /** ticks every second so progress bars and "ago" labels move */
  tick = $state(Date.now());

  /** Room whose lights, climate, scenes or media were last controlled from this device (Home shows it under the media). */
  lastRoom = $state<number | null>(readLastRoom());
  private used(x: { roomId: number } | undefined): void {
    if (!x || x.roomId === this.lastRoom) return;
    this.lastRoom = x.roomId;
    try { localStorage.setItem(LAST_ROOM_KEY, String(x.roomId)); } catch { /* storage may be blocked */ }
  }

  private bus: BusClient | null = null;
  private transport: Transport | null = null;
  private limiters = new Map<string, RateLimited<unknown>>();
  /** browse state per player id (Media page) */
  browse: Record<string, BrowseState> = $state({});   // must be $state: the Media page reads store.browse[id] and has to see the entry appear
  readonly browser = new BrowseController(this.browse, (c) => this.send(c));
  /** Idle cover grid of the Media page (recently played albums): its own state and request ids, so it never disturbs the library list. */
  recentStates: Record<string, BrowseState> = $state({});
  readonly recent = new BrowseController(this.recentStates, (c) => this.send(c), undefined, 'r');
  /** Floor plan revision on the host (null until it has said one). */
  floorplanRev = $state<number | null>(null);
  /** Host setup state (null when the host does not send hostState, e.g. older hosts or mocks). */
  hostState = $state<HostState | null>(null);
  readonly saves = new SaveTracker();
  /** Set by the floor plan store: called with every revision the host reports. */
  floorplanListener: ((rev: number) => void) | null = null;
  /** Save floorplan.json on the host (the host validates, writes atomically and broadcasts the new rev). Resolves with the new rev. */
  saveFloorplan(json: string): Promise<number> {
    const reqId = 'fp' + Date.now();
    const done = this.saves.begin(reqId, this.floorplanRev ?? 0);
    this.send({ cmd: 'floorplan.save', json, reqId });
    return done;
  }

  readonly secReq = new SecurityRequests();
  private reqSeq = 0;
  /** Arm an alarm panel. Resolves when the alarm state changes or the host stays silent; rejects with the host's message (wrong code, unsupported mode). The code is sent once and not kept. */
  alarmArm(id: number, mode: string, code?: string): Promise<void> { return this.securityRequest(id, (reqId) => armCommand(id, mode, code, reqId)); }
  alarmDisarm(id: number, code?: string): Promise<void> { return this.securityRequest(id, (reqId) => disarmCommand(id, code, reqId)); }
  private securityRequest(alarmId: number, make: (reqId: string) => CommandInput): Promise<void> {
    if (!this.online) return Promise.reject(new Error('Not connected to the host'));
    const reqId = 'sec' + Date.now().toString(36) + (++this.reqSeq);
    const done = this.secReq.begin(reqId, alarmId);
    this.send(make(reqId));
    return done;
  }

  // ---- action PIN check (the lock of the settings, lib/wall.svelte.ts) ----
  /** The settings were opened with the action PIN. For this page load only; locks again when the screensaver starts, after 10 idle minutes or by hand. */
  settingsUnlocked = $state(false);
  private pinWaits = new Map<string, (error: string | null) => void>();
  /** Ask the host whether this is the action PIN. Rejects with the host's message (wrong PIN, too many attempts). The PIN is sent once and not kept. */
  verifyPin(pin: string): Promise<void> {
    if (!this.online) return Promise.reject(new Error('Not connected to the host'));
    const reqId = 'pin' + Date.now().toString(36) + (++this.reqSeq);
    return new Promise<void>((resolve, reject) => {
      const timer = setTimeout(() => this.pinDone(reqId, 'No answer from the host'), 10_000);
      this.pinWaits.set(reqId, (error) => { clearTimeout(timer); if (error === null) resolve(); else reject(new Error(error)); });
      this.send({ cmd: 'pin.verify', pin, reqId });
    });
  }
  /** False when the answer belongs to no waiting check. */
  private pinDone(reqId: string | undefined, error: string | null): boolean {
    const done = reqId === undefined ? undefined : this.pinWaits.get(reqId);
    if (!done) return false;
    this.pinWaits.delete(reqId!); done(error); return true;
  }

  // ---- locks (v1.18): no optimistic change, the lock's own state is the only truth ----
  /** The last request per lock id: pending, or failed with a message; absent when there is nothing to say. */
  lockOps: Record<number, LockOp> = $state({});
  readonly lockReq = new LockRequests((id, op) => { if (op) this.lockOps[id] = op; else delete this.lockOps[id]; });
  /** Both return the request id; the outcome shows up in `lockOps`. Code and PIN are sent once and not kept. */
  lockDoor(id: number, code?: string): string { return this.lockRequest(id, 'lock', (reqId) => lockCommand(id, code, reqId)); }
  unlockDoor(id: number, code?: string, pin?: string): string { return this.lockRequest(id, 'unlock', (reqId) => unlockCommand(id, code, pin, reqId)); }
  clearLockError(id: number): void { if (this.lockOps[id]?.phase === 'failed') delete this.lockOps[id]; }
  private lockRequest(id: number, action: LockAction, make: (reqId: string) => CommandInput): string {
    const reqId = 'lock' + Date.now().toString(36) + (++this.reqSeq);
    this.lockReq.begin(reqId, id, action, this.data.locks.find((l) => l.id === id)?.state ?? '');
    if (this.online) this.send(make(reqId)); else this.lockReq.onError('Not connected to the host', reqId);
    return reqId;
  }

  start(transport: Transport = new WsTransport()): void {
    this.transport = transport;
    this.transportLabel = transport.label;
    this.bus = new BusClient(transport, this.data, {
      online: (o) => { this.online = o; if (!o) { this.groupLost(); for (const id of [...this.pinWaits.keys()]) this.pinDone(id, 'Connection lost'); } },
      message: (msg) => { if (msg.type === 'delta') for (const c of msg.changes) if (c.k === 'alarm' && typeof c.id === 'number') this.secReq.onAlarmChange(c.id); else if (c.k === 'cover' && c.prop === 'state' && typeof c.id === 'number') this.coverReq.onAlarmChange(c.id); for (const id of this.lockReq.ids()) { const l = this.data.locks.find((x) => x.id === id); if (l) this.lockReq.onState(id, l.state); } this.lastMessageAt = Date.now(); this.messages = this.bus?.messages ?? 0; },
      floorplan: (rev) => { this.floorplanRev = rev; this.saves.onRev(rev); this.floorplanListener?.(rev); },
      panelDefaults: (d) => {
        if (d.style !== undefined) ui.setServerStyle(d.style);
        if (d.theme !== undefined) this.setServerTheme(d.theme);
        if (d.homeMode !== undefined) ui.setServerHomeMode(d.homeMode);
      },
      hostState: (h) => { this.hostState = h; },
      groupResult: (m) => this.onGroupResult(m),
      pinResult: (m) => { this.pinDone(m.reqId, m.ok ? null : 'wrong PIN'); },
      error: (m, reqId) => {
        if (this.secReq.onError(m, reqId)) return;   // arm/disarm failure: the keypad shows it inline
        if (this.lockReq.onError(m, reqId)) return;   // lock/unlock failure: the lock popup shows it
        if (this.coverReq.onError(m, reqId)) return;   // a refused garage door or gate: the popup shows it inline
        if (this.pinDone(reqId, m)) return;   // a refused PIN: the settings lock shows it
        if (this.saves.onError(m, reqId)) return;   // a rejected floor plan save: the editor shows it, the model is fine
        this.logError(m);
        if (this.onGroupError(m, reqId)) return;   // a refused group action: nothing was sent to a device
        if (!this.browser.onError(m, reqId) && !this.recent.onError(m, reqId)) this.bus?.hello(true);   // browse/play errors are shown on the Media page, they say nothing about the model
      },
      browse: (m) => { this.browser.onBrowse(m); this.recent.onBrowse(m); },
      note: (t) => { this.notes = [new Date().toLocaleTimeString() + ' ' + t, ...this.notes].slice(0, 8); },
    });
    this.bus.start();
    setInterval(() => { this.tick = Date.now(); }, 1000);
    if (typeof window !== 'undefined') window.addEventListener('hashchange', () => { this.route = parseHash(location.hash); });
    this.initTheme();
  }

  initTheme(): void {
    try {
      if (typeof location !== 'undefined') this.themeParam = new URLSearchParams(location.search).get('theme');
    } catch { /* ignore */ }
    try {
      this.storedTheme = parseColorTheme(localStorage.getItem(THEME_KEY));
    } catch { /* storage may be blocked */ }
    this.applyTheme();
  }

  go(r: Route): void { location.hash = r.page === 'room' ? '#/room/' + r.roomId : '#/' + r.page; }

  setTheme(t: ColorTheme): void {
    this.storedTheme = t;
    try { localStorage.setItem(THEME_KEY, t); } catch { /* storage may be blocked */ }
    this.applyTheme();
  }

  setServerTheme(t: string | null | undefined): void {
    this.serverTheme = parseColorTheme(t);
    this.applyTheme();
  }

  clearThemeOverride(): void {
    this.storedTheme = null;
    try { localStorage.removeItem(THEME_KEY); } catch { /* storage may be blocked */ }
    this.applyTheme();
  }

  private applyTheme(): void {
    if (typeof document !== 'undefined') document.documentElement.setAttribute('data-theme', this.theme);
  }

  refresh(): void { this.bus?.hello(true); }

  send(cmd: CommandInput): void { this.bus?.send(cmd); }

  /** Rate limited send (150 ms, trailing value always sent). Key identifies the control. */
  sendLimited(key: string, cmd: CommandInput): void {
    let rl = this.limiters.get(key) as RateLimited<CommandInput> | undefined;
    if (!rl) { rl = new RateLimited<CommandInput>((c) => this.send(c), 150); this.limiters.set(key, rl as RateLimited<unknown>); }
    rl.push(cmd);
  }
  flush(key: string): void { this.limiters.get(key)?.flush(); }

  // ---- commands with optimistic local update (a host error triggers hello, which restores the truth) ----

  setLight(id: number, level: number, final = false): void {
    const l = this.data.lights.find((x) => x.id === id); if (!l) return;
    this.used(l); l.level = level; l.on = level > 0;
    this.sendLimited('light' + id, { cmd: 'light.set', id, level });
    if (final) this.flush('light' + id);
  }
  toggleLight(id: number): void {
    const l = this.data.lights.find((x) => x.id === id); if (!l) return;
    this.used(l);
    const on = !l.on; l.on = on; if (!on) l.level = 0; else if (l.level === 0) l.level = 1;
    this.send({ cmd: on ? 'light.on' : 'light.off', id });
  }
  /** Switch off every light that is on in a room (the quick "all off" of the Rooms view). */
  roomLightsOff(roomId: number): void { this.used({ roomId }); for (const id of lightsOnIds(this.data, roomId)) { this.send({ cmd: 'light.off', id }); const l = this.data.lights.find((x) => x.id === id); if (l) { l.on = false; l.level = 0; } } }
  // ---- light color (v1.23): one limiter per light, so a newer white, colour or effect replaces one that still waits ----
  // Home Assistant switches a light on when its colour is set, so nothing is sent for a light that is off.
  setLightKelvin(id: number, kelvin: number, final = false): void { this.lightColor(id, { kelvin }, (l) => { l.kelvin = kelvin; l.hs = null; }, final); }
  /** hs: [hue 0..360, saturation 0..100] */
  setLightHs(id: number, hs: [number, number], final = false): void { this.lightColor(id, { hs }, (l) => { l.hs = hs; l.kelvin = null; }, final); }
  setLightEffect(id: number, effect: string): void { this.lightColor(id, { effect }, (l) => { l.effect = effect; }, true); }
  private lightColor(id: number, value: { kelvin: number } | { hs: [number, number] } | { effect: string }, apply: (l: Light) => void, final: boolean): void {
    const l = this.data.lights.find((x) => x.id === id); if (!l || !l.on) return;
    this.used(l); apply(l);
    this.sendLimited('lightcolor' + id, { cmd: 'light.color', id, ...value });
    if (final) this.flush('lightcolor' + id);
  }
  // ---- fans (v1.17) ----
  private fan(id: number) { const f = this.data.fans.find((x) => x.id === id); if (f) this.used(f); return f; }
  fanPower(id: number, on: boolean): void { const f = this.fan(id); if (!f) return; f.on = on; this.send({ cmd: 'fan.power', id, on }); }
  toggleFan(id: number): void { const f = this.data.fans.find((x) => x.id === id); if (f) this.fanPower(id, !f.on); }
  /** 0..100; rate limited like setLight, the final value is always sent. */
  setFanSpeed(id: number, percentage: number, final = false): void {
    const f = this.fan(id); if (!f) return;
    f.percentage = percentage; f.on = percentage > 0;
    this.sendLimited('fan' + id, { cmd: 'fan.speed', id, percentage });
    if (final) this.flush('fan' + id);
  }
  setFanPreset(id: number, presetMode: string): void { const f = this.fan(id); if (!f) return; f.presetMode = presetMode; this.send({ cmd: 'fan.preset', id, presetMode }); }
  setFanOscillate(id: number, oscillating: boolean): void { const f = this.fan(id); if (!f) return; f.oscillating = oscillating; this.send({ cmd: 'fan.oscillate', id, oscillating }); }
  setFanDirection(id: number, direction: 'forward' | 'reverse'): void { const f = this.fan(id); if (!f) return; f.direction = direction; this.send({ cmd: 'fan.direction', id, direction }); }
  // ---- switches (v1.25) ----
  toggleSwitch(id: number): void {
    const s = this.data.switches.find((x) => x.id === id); if (!s) return;
    this.used(s); s.on = !s.on;
    this.send({ cmd: s.on ? 'switch.on' : 'switch.off', id });
  }
  // ---- covers (v1.19): nothing is optimistic, the state and position shown are what the cover reports ----
  private readonly coverReq = new SecurityRequests();
  /** A guarded cover's command (it carries `confirm`) rejects with the host's message (wrong PIN, opening disabled); a plain one resolves at once. The PIN is sent once and not kept. */
  private coverSend(id: number, cmd: CommandInput, auth?: { confirm?: boolean; pin?: string }): Promise<void> {
    this.used(this.data.covers.find((x) => x.id === id));
    if (!auth?.confirm) { this.send(cmd); return Promise.resolve(); }
    if (!this.online) return Promise.reject(new Error('Not connected to the host'));
    const reqId = 'cov' + Date.now().toString(36) + (++this.reqSeq);
    const done = this.coverReq.begin(reqId, id);
    this.send({ ...cmd, ...auth, reqId } as CommandInput);
    return done;
  }
  openCover(id: number, auth?: { confirm?: boolean; pin?: string }): Promise<void> { return this.coverSend(id, { cmd: 'cover.open', id }, auth); }
  closeCover(id: number, auth?: { confirm?: boolean }): Promise<void> { return this.coverSend(id, { cmd: 'cover.close', id }, auth); }
  stopCover(id: number): void { void this.coverSend(id, { cmd: 'cover.stop', id }); }
  /** 0 (closed) to 100 (open). Call it on release, not during a drag: every call moves a motor. */
  setCoverPosition(id: number, position: number, auth?: { confirm?: boolean; pin?: string }): Promise<void> { return this.coverSend(id, { cmd: 'cover.position', id, position }, auth); }
  setCoverTilt(id: number, tilt: number): void { void this.coverSend(id, { cmd: 'cover.tilt', id, tilt }); }
  /** Setpoint press: optimistic local value, rate limited, final value always sent. The driver may clamp or move the other setpoint (deadband): the next delta shows the truth. */
  setThermostatSetpoint(id: number, which: 'single' | 'heat' | 'cool', value: number, final = true): void {
    const t = this.data.thermostats.find((x) => x.id === id); if (!t) return;
    this.used(t);
    if (which === 'heat') t.setpointHeat = value; else if (which === 'cool') t.setpointCool = value; else t.setpoint = value;
    this.sendLimited('climate' + id + which, { cmd: 'climate.setpoint', id, which, value });
    if (final) this.flush('climate' + id + which);
  }
  setThermostatMode(id: number, mode: string): void {
    const t = this.data.thermostats.find((x) => x.id === id); if (t) t.mode = mode;
    this.used(t);
    this.send({ cmd: 'climate.mode', id, mode });
  }
  setClimateFanMode(id: number, mode: string): void {
    const t = this.data.thermostats.find((x) => x.id === id); if (!t) return;
    t.fanMode = mode; this.used(t); this.send({ cmd: 'climate.fanMode', id, mode });
  }
  setClimatePreset(id: number, mode: string): void {
    const t = this.data.thermostats.find((x) => x.id === id); if (!t) return;
    t.presetMode = mode; this.used(t); this.send({ cmd: 'climate.preset', id, mode });
  }
  setClimateSwing(id: number, mode: string): void {
    const t = this.data.thermostats.find((x) => x.id === id); if (!t) return;
    t.swingMode = mode; this.used(t); this.send({ cmd: 'climate.swing', id, mode });
  }
  private logError(m: string): void { this.errors = [new Date().toLocaleTimeString() + ' ' + m, ...this.errors].slice(0, 8); }

  // ---- actions: scenes, scripts and buttons (v1.21), group actions (v1.22) ----
  recallScene(id: number, confirm?: boolean, pin?: string): void {
    this.used(this.data.scenes.find((x) => x.id === id));
    this.send({ cmd: 'scene.recall', id, ...(confirm === undefined ? {} : { confirm }), ...(pin === undefined ? {} : { pin }) });
  }
  /** The action that waits for a second tap (it asks for confirmation). */
  armedScene = $state<number | null>(null);
  private armedAt = 0;
  private armedTimer: ReturnType<typeof setTimeout> | undefined;
  /** A tap on a scene or action, from any page. One that needs confirmation is only armed by the first tap and runs on a second one within 5 s. Returns true when it ran. */
  tapScene(id: number): boolean {
    const s = this.data.scenes.find((x) => x.id === id); if (!s) return false;
    if (!needsConfirm(s)) { this.recallScene(id); return true; }
    if (this.armedScene !== id) {
      this.armedScene = id; this.armedAt = Date.now();
      clearTimeout(this.armedTimer); this.armedTimer = setTimeout(() => { this.armedScene = null; }, 5000);
      return false;
    }
    if (Date.now() - this.armedAt < 350) return false;   // a double tap is not a confirmation
    clearTimeout(this.armedTimer); this.armedScene = null;
    this.recallScene(id, true); return true;
  }

  /** The running or last group action, shown next to its buttons (`key` = scopeKey). Finished ones go away by themselves. */
  group = $state<{ key: string; action: GroupAction; busy: boolean; text: string; bad: boolean } | null>(null);
  private groupReq: string | null = null;
  private groupTimer: ReturnType<typeof setTimeout> | undefined;
  /** One action on every matching device of the house or of some rooms. The devices report back through deltas, the outcome lands in `group`. */
  runGroup(action: GroupAction, scope: GroupScope, opts: { level?: number; confirm?: boolean } = {}): void {
    if (!this.online || this.group?.busy) return;
    const reqId = 'grp' + Date.now().toString(36) + (++this.reqSeq);
    this.groupReq = reqId;
    this.group = { key: scopeKey(scope), action, busy: true, text: 'Working...', bad: false };
    clearTimeout(this.groupTimer);
    this.groupTimer = setTimeout(() => this.endGroup('No answer from the host', true), 60_000);
    this.send({ cmd: 'group.run', action, scope, reqId, ...opts });
  }
  private endGroup(text: string, bad: boolean): void {
    this.groupReq = null; clearTimeout(this.groupTimer);
    if (!this.group) return;
    this.group = { ...this.group, busy: false, text, bad };
    this.groupTimer = setTimeout(() => { this.group = null; }, bad ? 10_000 : 4000);
  }
  private onGroupResult(m: GroupResultMsg): void {
    if (!this.group || this.groupReq === null || m.reqId !== this.groupReq) return;
    const text = groupResultText(this.group.action, m), bad = m.failed.length > 0;
    if (bad) this.logError(text);
    this.endGroup(text, bad);
  }
  private onGroupError(message: string, reqId?: string): boolean {
    if (this.groupReq === null || reqId !== this.groupReq) return false;
    this.endGroup(message, true); return true;
  }
  private groupLost(): void { if (this.group?.busy) this.endGroup('Connection lost', true); }
  mediaPower(id: number, on: boolean): void {
    const m = this.data.media.find((x) => x.id === id);
    if (m) { m.power = on ? 'on' : 'off'; if (!on) this.stopPlayersOf(m); }
    this.used(m); this.send({ cmd: 'media.power', id, on });
  }
  /** Optimistic: a device that was switched off shows nothing playing (and no running timer) before the host says so. */
  private stopPlayersOf(m: MediaRoom): void {
    const player = (r: MediaRoom) => { const pid = linkedPlayerId(r); return pid ? this.data.players.find((p) => p.id === pid) : undefined; };
    const own = player(m);
    // a player that other rooms still play (multi-room zones) goes on
    if (own && !this.data.media.some((r) => r.id !== m.id && r.power === 'on' && r.canPower !== false && linkedPlayerId(r) === own.id)) this.stopped(own);
    // the speaker that carries the TV's sound, unless another TV of the room is still on
    if (m.deviceClass !== 'tv' || this.data.media.some((r) => r.id !== m.id && r.roomId === m.roomId && r.deviceClass === 'tv' && r.power === 'on')) return;
    for (const r of this.data.media) {
      if (r.id === m.id || r.roomId !== m.roomId) continue;
      const sp = player(r);
      if (sp && (sourceName(r).toLowerCase() === 'tv' || !!(sp.appId?.trim() || sp.appName?.trim()))) this.stopped(sp);
    }
  }
  private stopped(p: Player): void { p.state = 'stopped'; p.positionMs = 0; p.positionAt = Date.now(); }
  mediaSource(id: number, sourceId: number): void { const m = this.data.media.find((x) => x.id === id); if (m) m.sourceId = sourceId; this.send({ cmd: 'media.source', id, sourceId }); }
  /** Join room `id` to the group of room `targetId` (host: same source, room powered on). */
  mediaJoin(id: number, targetId: number): void {
    const m = this.data.media.find((x) => x.id === id), t = this.data.media.find((x) => x.id === targetId);
    if (m && t) { m.power = 'on'; m.sourceId = t.sourceId; m.groupId = t.groupId; }
    this.send({ cmd: 'media.join', id, targetId });
  }
  /** A groupable speaker (canGroup) only leaves the group; a Crestron room that leaves is switched off. */
  mediaLeave(id: number): void { const m = this.data.media.find((x) => x.id === id); if (m) { if (!m.canGroup) m.power = 'off'; m.groupId = ''; } this.send({ cmd: 'media.leave', id }); }
  /** Apply a planned group change (see lib/zones.ts planGroup). */
  applyZoneOps(ops: ZoneOp[]): void {
    for (const o of ops) {
      if (o.op === 'leave') this.mediaLeave(o.id);
      else if (o.targetId !== undefined) this.mediaJoin(o.id, o.targetId);
      else if (o.sourceId !== undefined) this.mediaSource(o.id, o.sourceId);
    }
  }
  mediaVolume(id: number, volume: number, final = false): void {
    const m = this.data.media.find((x) => x.id === id); if (m) m.volume = volume;
    this.used(m);
    this.sendLimited('vol' + id, { cmd: 'media.volume', id, volume });
    if (final) this.flush('vol' + id);
  }
  mediaMute(id: number, muted: boolean): void { const m = this.data.media.find((x) => x.id === id); if (m) m.muted = muted; this.used(m); this.send({ cmd: 'media.mute', id, muted }); }
  /** Relative volume (volumeControl "relative"): the level is not known, so nothing changes optimistically. */
  mediaVolumeStep(id: number, dir: 'up' | 'down'): void { this.used(this.data.media.find((x) => x.id === id)); this.send({ cmd: 'media.volumeStep', id, dir }); }
  playerTransport(player: string, action: 'play' | 'pause' | 'playPause' | 'stop' | 'next' | 'prev' | 'seek', positionMs?: number): void {
    const p = action === 'stop' ? this.data.players.find((x) => x.id === player) : undefined;
    if (p) this.stopped(p);
    this.send({ cmd: 'player.transport', player, action, ...(positionMs === undefined ? {} : { positionMs }) });
  }
  /** v1.15: a key on the player's Android TV remote. */
  tvKey(player: string, key: TvKey): void { this.send({ cmd: 'player.tvKey', player, key }); }
  /** v1.15: open an app (package id or link) on the player's Android TV. */
  tvLaunch(player: string, app: string): void { this.send({ cmd: 'player.tvLaunch', player, app }); }
  // ---- player audio (v1.24): the speaker's sound settings ----
  /** Optimistic; the next `audio` delta shows the truth. Sliders pass final=false while they move (rate limited) and true on release. */
  setPlayerAudio(player: string, key: string, value: boolean | number | string, final = true): void {
    const s = this.data.players.find((x) => x.id === player)?.audio?.find((x) => x.key === key); if (!s) return;
    const lim = 'audio' + player + ':' + key;
    if (s.value !== value) { s.value = value; this.sendLimited(lim, { cmd: 'player.audio', player, key, value }); }   // a drag reports the same step many times
    if (final) this.flush(lim);
  }
  /** Seek to a fraction (0..1) of the current track: optimistic position, then the transport command. */
  playerSeek(player: string, fraction: number): void {
    const p = this.data.players.find((x) => x.id === player); if (!p || p.durationMs <= 0) return;
    const positionMs = Math.round(Math.min(1, Math.max(0, fraction)) * p.durationMs);
    p.positionMs = positionMs; p.positionAt = Date.now();
    this.send({ cmd: 'player.transport', player, action: 'seek', positionMs });
  }
  playerVolume(player: string, volume: number, final = false): void {
    const p = this.data.players.find((x) => x.id === player); if (p) p.volume = volume;
    this.sendLimited('pvol' + player, { cmd: 'player.volume', player, volume });
    if (final) this.flush('pvol' + player);
  }
  /** Art URLs from the host are paths on the page's own origin (/api/art/...); absolute and data: URLs pass through. */
  artSrc(url: string | null | undefined): string { return url ?? ''; }
  /** Plays a line-in source (a turntable on a Sonos Port) on a Sonos player. */
  playerSource(player: string, sourceId: string): void { this.send({ cmd: 'player.playSource', player, sourceId }); }
  playerMode(player: string, mode: { shuffle?: boolean; repeat?: 'off' | 'one' | 'all' }): void { this.send({ cmd: 'player.mode', player, ...mode }); }
}

export const store = new Store();
