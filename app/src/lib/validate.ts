// Checks that an address really is a Floorboard host: GET /healthz returns "ok", GET /status starts with "Floorboard Host".

export interface HttpResponse { status: number; text: string }
/** One GET with a total time budget. Rejects on network errors and timeouts. Implemented natively (no CORS) in http.ts. */
export type HttpGet = (url: string, timeoutMs: number) => Promise<HttpResponse>;

export type CheckResult = { ok: true; origin: string; statusLine: string } | { ok: false; origin: string; error: string };

export async function checkHost(origin: string, get: HttpGet, timeoutMs = 3000): Promise<CheckResult> {
  try {
    const h = await get(origin + '/healthz', timeoutMs);
    if (h.status !== 200 || h.text.trim() !== 'ok') return { ok: false, origin, error: 'Something answered, but it is not a Floorboard host.' };
  } catch {
    return { ok: false, origin, error: 'Could not reach the host. Check the address and that you are on the same network.' };
  }
  try {
    const s = await get(origin + '/status', timeoutMs);
    const first = s.text.split(/\r?\n/, 1)[0].trim();
    if (s.status !== 200 || !first.startsWith('Floorboard Host')) return { ok: false, origin, error: 'Something answered, but it is not a Floorboard host.' };
    return { ok: true, origin, statusLine: first };
  } catch {
    return { ok: false, origin, error: 'The host did not answer its status page.' };
  }
}
