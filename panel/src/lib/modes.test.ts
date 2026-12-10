// @vitest-environment happy-dom
import { beforeEach, describe, expect, it } from 'vitest';
import { lastMode, parseModes, rememberMode } from './modes';

describe('last thermostat mode', () => {
  beforeEach(() => localStorage.clear());
  it('starts with heat, else the first mode', () => {
    expect(lastMode(1, ['cool', 'heat'])).toBe('heat');
    expect(lastMode(1, ['cool', 'dry'])).toBe('cool');
    expect(lastMode(1, [])).toBe('');
  });
  it('remembers per thermostat, never off, and drops a mode the thermostat no longer has', () => {
    rememberMode(1, 'cool'); rememberMode(1, 'off'); rememberMode(2, 'dry');
    expect(lastMode(1, ['heat', 'cool'])).toBe('cool');
    expect(lastMode(2, ['heat', 'dry'])).toBe('dry');
    expect(lastMode(2, ['heat', 'cool'])).toBe('heat');
  });
  it('reads damaged storage as empty', () => { expect(parseModes('nope')).toEqual({}); expect(parseModes('[1]')).toEqual({}); expect(parseModes('{"1":2,"2":"dry"}')).toEqual({ 2: 'dry' }); });
});
