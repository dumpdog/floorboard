import { describe, expect, it } from 'vitest';
import { defaultHomeView, parseHomeMode, parseHomeViews, resolveHomeView, storeHomeView } from './homeview';

describe('homeview with serverHomeMode (STATE-BUS v1.13)', () => {
  it('parses homeMode case-insensitively and rejects unknown values', () => {
    expect(parseHomeMode('plan')).toBe('plan');
    expect(parseHomeMode('rooms')).toBe('rooms');
    expect(parseHomeMode('  ROOMS ')).toBe('rooms');
    expect(parseHomeMode('Plan')).toBe('plan');
    expect(parseHomeMode('')).toBeNull();
    expect(parseHomeMode('grid')).toBeNull();
    expect(parseHomeMode(null)).toBeNull();
    expect(parseHomeMode(undefined)).toBeNull();
  });

  it('defaults to rooms on tablets and foldables when serverHomeMode is rooms and no local override exists', () => {
    expect(resolveHomeView('tablet', {}, 'rooms')).toBe('rooms');
    expect(resolveHomeView('foldable-open', {}, 'rooms')).toBe('rooms');
    expect(resolveHomeView('phone', {}, 'rooms')).toBe('rooms');
    expect(resolveHomeView('phone-landscape', {}, 'rooms')).toBe('rooms');
  });

  it('respects explicit local overrides even when serverHomeMode is rooms', () => {
    const raw = storeHomeView(storeHomeView(null, 'tablet', 'plan'), 'phone', 'plan');
    const stored = parseHomeViews(raw);
    expect(resolveHomeView('tablet', stored, 'rooms')).toBe('plan');
    expect(resolveHomeView('phone', stored, 'rooms')).toBe('plan');
    expect(resolveHomeView('foldable-open', stored, 'rooms')).toBe('rooms');
  });

  it('keeps backward compatibility when serverHomeMode is plan, null, or undefined', () => {
    expect(resolveHomeView('tablet', {}, 'plan')).toBe('plan');
    expect(resolveHomeView('tablet', { tablet: 'rooms' }, 'plan')).toBe('plan');
    expect(resolveHomeView('tablet', { tablet: 'rooms' }, null)).toBe('plan');
    expect(resolveHomeView('tablet', { tablet: 'rooms' })).toBe('plan');
    expect(resolveHomeView('foldable-open', {}, 'plan')).toBe(defaultHomeView('foldable-open'));
    expect(resolveHomeView('phone', {}, 'plan')).toBe(defaultHomeView('phone'));
    expect(resolveHomeView('phone', { phone: 'plan' }, 'plan')).toBe('plan');
  });
});
