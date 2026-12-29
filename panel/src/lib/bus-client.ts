import { encodeFrames, FrameAssembler } from './frames';
import { applyDelta, applySnapshot, type ModelData } from './model';
import type { CommandInput, GroupResultMsg, HostState, Message, PanelDefaults, PinResultMsg } from './protocol';
import type { Transport } from './transport';

export interface BusEvents {
  /** Host online flag changed. */
  online?(online: boolean): void;
  /** A message was applied (for "last message" timestamps). */
  message?(m: Message): void;
  error?(message: string, reqId?: string): void;
  note?(text: string): void;
  browse?(m: Extract<Message, { type: 'browse' }>): void;
  /** The host's floor plan revision (from a snapshot or a `floorplan` message). */
  floorplan?(rev: number): void;
  /** The host's default style, color mode, and home view mode (from a snapshot or a `panelDefaults` message). */
  panelDefaults?(d: PanelDefaults): void;
  /** The host's setup/configuration state (from a snapshot or a `hostState` message, STATE-BUS v1.13). */
  hostState?(h: HostState): void;
  /** Result of a `group.run` command (STATE-BUS v1.22). */
  groupResult?(m: GroupResultMsg): void;
  /** Result of a `pin.verify` command. */
  pinResult?(m: PinResultMsg): void;
}

/** Commands longer than this go out as HP1 frames (a serial join is not meant for 100 KB strings). */
export const UPLINK_CHUNK = 2500;

/** Glue between a transport and the model: reassembles frames, applies snapshot/deltas, asks for hello on gaps. */
export class BusClient {
  private asm = new FrameAssembler();
  private lastHello = -Infinity;
  online = false;
  helloCount = 0;
  messages = 0;

  constructor(
    private transport: Transport,
    private model: ModelData,
    private ev: BusEvents = {},
    private now: () => number = () => Date.now(),
  ) {}

  start(): void {
    this.transport.start({
      onFrame: (f) => this.onFrame(f),
      onOnline: (o) => {
        this.online = o;
        this.ev.online?.(o);
        if (o) this.hello(true);
      },
      onNote: (t) => this.ev.note?.(t),
    });
  }

  stop(): void { this.transport.stop(); }

  private upId = 0;
  send(cmd: CommandInput): void {
    const text = JSON.stringify(cmd);
    if (text.length <= UPLINK_CHUNK) { this.transport.send(text); return; }
    this.upId++;
    for (const f of encodeFrames(this.upId, text, UPLINK_CHUNK)) this.transport.send(f);
  }

  /** Ask for a snapshot. Throttled to once a second unless forced. */
  hello(force = false): void {
    const t = this.now();
    if (!force && t - this.lastHello < 1000) return;
    this.lastHello = t; this.helloCount++;
    this.send({ cmd: 'hello', client: 'web' });
  }

  onFrame(frame: string): void {
    const json = this.asm.push(frame);
    if (this.asm.needHello) { this.asm.clearNeedHello(); this.hello(); }
    if (json === null) return;
    let m: Message;
    try { m = JSON.parse(json) as Message; } catch { this.ev.note?.('bad JSON from host'); return; }
    this.messages++;
    switch (m.type) {
      case 'snapshot':
        applySnapshot(this.model, m);
        if (typeof m.floorplanRev === 'number') this.ev.floorplan?.(m.floorplanRev);
        if (m.panelDefaults && typeof m.panelDefaults === 'object') this.ev.panelDefaults?.(m.panelDefaults);
        if (m.hostState && typeof m.hostState === 'object') {
          const hs: HostState = {
            configured: !!m.hostState.configured,
            adminEnabled: !!m.hostState.adminEnabled,
            isSamplePlan: !!m.hostState.isSamplePlan,
          };
          if (typeof m.hostState.hasActionPin === 'boolean') hs.hasActionPin = m.hostState.hasActionPin;
          this.ev.hostState?.(hs);
        }
        break;
      case 'floorplan': if (typeof m.rev === 'number') this.ev.floorplan?.(m.rev); break;
      case 'panelDefaults': {
        const pd: PanelDefaults = { style: m.style, theme: m.theme };
        if (m.homeMode !== undefined) pd.homeMode = m.homeMode;
        this.ev.panelDefaults?.(pd);
        break;
      }
      case 'hostState': {
        const hs: HostState = {
          configured: !!m.configured,
          adminEnabled: !!m.adminEnabled,
          isSamplePlan: !!m.isSamplePlan,
        };
        if (typeof m.hasActionPin === 'boolean') hs.hasActionPin = m.hasActionPin;
        this.ev.hostState?.(hs);
        break;
      }
      case 'delta': {
        const r = applyDelta(this.model, m);
        if (r === 'gap' || r === 'unknown' || r === 'notloaded') this.hello();
        break;
      }
      case 'error': this.ev.error?.(m.message, m.reqId); break;
      case 'browse': this.ev.browse?.(m); break;
      case 'groupResult': this.ev.groupResult?.(m); break;
      case 'pinResult': this.ev.pinResult?.(m); break;
    }
    this.ev.message?.(m);
  }
}
