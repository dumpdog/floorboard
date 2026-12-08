/** The link between the panel and the host. One implementation: a WebSocket (see ws-transport.ts); tests use fakes. */
export interface TransportHandlers {
  /** One frame (a string of the state bus, see docs/STATE-BUS.md). */
  onFrame(frame: string): void;
  /** True while the link to the host is usable (the socket is open). */
  onOnline(online: boolean): void;
  onNote?(text: string): void;
}

export interface Transport {
  /** Short label for the status page. */
  readonly label: string;
  start(h: TransportHandlers): void;
  /** Send one command JSON. */
  send(json: string): void;
  stop(): void;
}
