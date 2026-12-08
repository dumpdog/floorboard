/** JSON client of /api/admin. Every call carries the custom header the host requires on writes (a cross-site form cannot set it). */
export class ApiError extends Error {
  constructor(public status: number, message: string, public errors: string[] = []) { super(message); }
}

type Listener = (v: boolean) => void;
const restartListeners: Listener[] = [];
export const onRestartNeeded = (f: Listener) => { restartListeners.push(f); };
export const onSignedOut: { fn: () => void } = { fn: () => {} };

export async function api<T = any>(method: string, route: string, body?: unknown, raw?: string): Promise<T> {
  const init: RequestInit = { method, credentials: 'same-origin', headers: { 'X-Floorboard-Admin': '1' } };
  if (raw !== undefined) { init.body = raw; (init.headers as Record<string, string>)['Content-Type'] = 'application/octet-stream'; }
  else if (body !== undefined) { init.body = JSON.stringify(body); (init.headers as Record<string, string>)['Content-Type'] = 'application/json'; }
  let res: Response;
  try { res = await fetch('/api/admin/' + route, init); } catch { throw new ApiError(0, 'Cannot reach the host (is it restarting?)'); }
  const text = await res.text(); let j: any = null;
  try { j = text ? JSON.parse(text) : null; } catch { /* not json (downloads) */ }
  if (!res.ok) {
    if (res.status === 401 && route !== 'login') onSignedOut.fn();
    throw new ApiError(res.status, (j && j.error) || `Request failed (${res.status})`, (j && j.errors) || []);
  }
  if (j && j.restartNeeded === true) restartListeners.forEach(f => f(true));
  return (j === null ? text : j) as T;
}

/** A stored file as text (floor plan json or svg). */
export async function getText(route: string): Promise<string> {
  const res = await fetch('/api/admin/' + route, { credentials: 'same-origin', headers: { 'X-Floorboard-Admin': '1' } });
  if (res.status === 401) onSignedOut.fn();
  if (!res.ok) throw new ApiError(res.status, `Request failed (${res.status})`);
  return res.text();
}
