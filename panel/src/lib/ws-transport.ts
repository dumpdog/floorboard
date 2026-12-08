import type { Transport, TransportHandlers } from './transport';

/** WebSocket URL of the host: `?ws=ws://host:port/` when given, otherwise `/ws` on the page's own origin (the host accepts any path; in `npm run dev` the Vite proxy forwards `/ws` to the host). */
export function wsUrl(search = location.search, origin = location.origin): string {
  return new URLSearchParams(search).get('ws') ?? origin.replace(/^http/, 'ws').replace(/\/+$/, '') + '/ws';
}

/** The state bus over one WebSocket, reconnecting every 2 s. */
export class WsTransport implements Transport {
  readonly label = 'WebSocket';
  private ws: WebSocket | null = null;
  private h: TransportHandlers | null = null;
  private stopped = false;
  private retry: ReturnType<typeof setTimeout> | null = null;

  constructor(private url: string = wsUrl()) {}

  start(h: TransportHandlers): void { this.h = h; this.stopped = false; this.open(); }

  private open(): void {
    const ws = new WebSocket(this.url);
    this.ws = ws;
    ws.onopen = () => this.h?.onOnline(true);
    ws.onmessage = (e) => { if (typeof e.data === 'string') this.h?.onFrame(e.data); };
    ws.onclose = () => {
      this.h?.onOnline(false);
      if (!this.stopped) this.retry = setTimeout(() => this.open(), 2000);
    };
    ws.onerror = () => { try { ws.close(); } catch { /* ignore */ } };
  }

  send(json: string): void { if (this.ws && this.ws.readyState === WebSocket.OPEN) this.ws.send(json); }

  stop(): void {
    this.stopped = true;
    if (this.retry) clearTimeout(this.retry);
    try { this.ws?.close(); } catch { /* ignore */ }
  }
}
