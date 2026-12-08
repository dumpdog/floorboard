// Frame layer: HP1|msgId|part|parts|chunk. Mirror of Floorboard.Core.Bus.FrameAssembler.

export class FrameAssembler {
  private id = -1;
  private parts = 0;
  private next = 0;
  private buf: string[] | null = null;
  /** True when a gap or an interrupted message was seen; the caller sends hello and calls clearNeedHello(). */
  needHello = false;

  clearNeedHello(): void { this.needHello = false; }

  /** Returns the complete JSON text when the last part arrives, otherwise null. */
  push(frame: string): string | null {
    if (typeof frame !== 'string' || !frame.startsWith('HP1|')) return null;
    const p = splitN(frame, 5);
    if (p.length !== 5) return null;
    const id = Number(p[1]), part = Number(p[2]), parts = Number(p[3]);
    if (!Number.isInteger(id) || !Number.isInteger(part) || !Number.isInteger(parts) || parts < 1) return null;
    if (this.buf && id !== this.id) { this.buf = null; this.needHello = true; }
    if (!this.buf) {
      if (part !== 1) { this.needHello = true; return null; }
      this.id = id; this.parts = parts; this.next = 1; this.buf = [];
    }
    if (part !== this.next) { this.buf = null; this.needHello = true; return null; }
    this.buf.push(p[4]); this.next++;
    if (part === this.parts) { const s = this.buf.join(''); this.buf = null; return s; }
    return null;
  }
}

function splitN(s: string, n: number): string[] {
  const out: string[] = [];
  let pos = 0;
  for (let i = 0; i < n - 1; i++) {
    const j = s.indexOf('|', pos);
    if (j < 0) { out.push(s.slice(pos)); return out; }
    out.push(s.slice(pos, j)); pos = j + 1;
  }
  out.push(s.slice(pos));
  return out;
}

/** Uplink counterpart of the host's Frames.Encode: split a long command into HP1 frames (panel -> host), never splitting a surrogate pair. */
export function encodeFrames(msgId: number, text: string, chunk = 2500): string[] {
  const pieces: string[] = []; let pos = 0;
  do {
    let len = Math.min(chunk, text.length - pos);
    if (len > 0 && pos + len < text.length) { const c = text.charCodeAt(pos + len - 1); if (c >= 0xd800 && c <= 0xdbff) len--; }
    pieces.push(text.slice(pos, pos + len)); pos += len;
  } while (pos < text.length);
  return pieces.map((s, i) => `HP1|${msgId}|${i + 1}|${pieces.length}|${s}`);
}
