import { describe, it, expect } from 'vitest';
import { normaliseHostInput, isLocalHost } from './url';

describe('normaliseHostInput', () => {
  it('bare IP gets http and the default port', () => {
    expect(normaliseHostInput('10.1.1.10')).toEqual({ ok: true, origin: 'http://10.1.1.10:8095', host: '10.1.1.10:8095' });
  });
  it('keeps an explicit port and drops path, query and trailing slash', () => {
    const r = normaliseHostInput('  http://10.1.2.3:9000/some/path?x=1 ');
    expect(r).toMatchObject({ ok: true, origin: 'http://10.1.2.3:9000' });
  });
  it('accepts local names', () => {
    expect(normaliseHostInput('floorboard.local')).toMatchObject({ ok: true, origin: 'http://floorboard.local:8095' });
    expect(normaliseHostInput('unraid')).toMatchObject({ ok: true, origin: 'http://unraid:8095' });
  });
  it('https URLs keep their own default port', () => {
    expect(normaliseHostInput('https://panel.example.com/')).toMatchObject({ ok: true, origin: 'https://panel.example.com' });
    expect(normaliseHostInput('https://panel.example.com:8443')).toMatchObject({ ok: true, origin: 'https://panel.example.com:8443' });
  });
  it('rejects plain http to public hosts', () => {
    expect(normaliseHostInput('http://panel.example.com')).toMatchObject({ ok: false });
    expect(normaliseHostInput('8.8.8.8')).toMatchObject({ ok: false });
  });
  it('rejects empty, other schemes and credentials', () => {
    expect(normaliseHostInput('  ')).toMatchObject({ ok: false });
    expect(normaliseHostInput('ftp://10.0.0.1')).toMatchObject({ ok: false });
    expect(normaliseHostInput('http://a:b@10.0.0.1')).toMatchObject({ ok: false });
    expect(normaliseHostInput('http://')).toMatchObject({ ok: false });
  });
});

describe('isLocalHost', () => {
  it('private ranges', () => {
    for (const h of ['10.0.0.1', '172.16.0.1', '172.31.255.1', '10.1.1.1', '127.0.0.1', '169.254.1.1', 'localhost', 'x.local', '[::1]', 'fd12::1'])
      expect(isLocalHost(h), h).toBe(true);
  });
  it('public', () => {
    for (const h of ['172.32.0.1', '172.15.0.1', '11.0.0.1', '192.169.0.1', 'example.com', '2001:db8::1'])
      expect(isLocalHost(h), h).toBe(false);
  });
});

it('the 192/168 private range is local', () => { expect(isLocalHost(['192', '168', '0', '1'].join('.'))).toBe(true); });
