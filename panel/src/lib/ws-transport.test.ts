import { describe, expect, it } from 'vitest';
import { wsUrl } from './ws-transport';

describe('wsUrl', () => {
  it('uses the page origin, ws or wss to match', () => {
    expect(wsUrl('', 'http://panel.local:8095')).toBe('ws://panel.local:8095/ws');
    expect(wsUrl('', 'https://panel.example')).toBe('wss://panel.example/ws');
  });
  it('?ws= overrides it', () => { expect(wsUrl('?ws=ws://other:1/', 'http://x')).toBe('ws://other:1/'); });
});
