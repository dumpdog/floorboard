import { describe, it, expect } from 'vitest';
import { checkHost, type HttpGet } from './validate';

const make = (routes: Record<string, { status: number; text: string } | 'fail'>): HttpGet => async url => {
  const r = routes[url.replace(/^https?:\/\/[^/]+/, '')];
  if (!r || r === 'fail') throw new Error('network');
  return r;
};

describe('checkHost', () => {
  it('accepts a real host', async () => {
    const get = make({ '/healthz': { status: 200, text: 'ok\n' }, '/status': { status: 200, text: 'Floorboard Host 0.3.0\nrooms 12' } });
    expect(await checkHost('http://h:8095', get)).toEqual({ ok: true, origin: 'http://h:8095', statusLine: 'Floorboard Host 0.3.0' });
  });
  it('rejects something that answers /healthz but is not Floorboard', async () => {
    const get = make({ '/healthz': { status: 200, text: 'ok' }, '/status': { status: 200, text: 'nginx' } });
    expect(await checkHost('http://h', get)).toMatchObject({ ok: false });
  });
  it('rejects other healthz bodies and statuses', async () => {
    expect(await checkHost('http://h', make({ '/healthz': { status: 200, text: 'fine' } }))).toMatchObject({ ok: false });
    expect(await checkHost('http://h', make({ '/healthz': { status: 404, text: 'ok' } }))).toMatchObject({ ok: false });
  });
  it('reports an unreachable host', async () => {
    const r = await checkHost('http://h', make({ '/healthz': 'fail' }));
    expect(r).toMatchObject({ ok: false }); expect((r as { error: string }).error).toMatch(/reach/);
  });
  it('reports a missing status page', async () => {
    expect(await checkHost('http://h', make({ '/healthz': { status: 200, text: 'ok' }, '/status': 'fail' }))).toMatchObject({ ok: false });
  });
});
