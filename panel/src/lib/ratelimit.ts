/** Send at most one value every `intervalMs`, always followed by the final value (trailing edge). */
export class RateLimited<T> {
  private last = -Infinity;
  private pending: { v: T } | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;

  constructor(
    private send: (v: T) => void,
    private intervalMs = 150,
    private now: () => number = () => Date.now(),
  ) {}

  push(v: T): void {
    const wait = this.last + this.intervalMs - this.now();
    if (wait <= 0 && this.timer === null) { this.fire(v); return; }
    this.pending = { v };
    if (this.timer === null) this.timer = setTimeout(() => this.flush(), Math.max(0, wait));
  }

  /** Send the held value now (call on pointer release). */
  flush(): void {
    if (this.timer !== null) { clearTimeout(this.timer); this.timer = null; }
    if (this.pending) { const v = this.pending.v; this.pending = null; this.fire(v); }
  }

  private fire(v: T): void { this.last = this.now(); this.send(v); }
}
