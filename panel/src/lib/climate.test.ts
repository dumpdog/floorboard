import { describe, expect, it } from 'vitest';
import { climateActionLabel, climateActiveKind, climateExtras, climateStatus, fmtHumidity, stepSetpoint } from './model';
import { dialRange } from './dial';
import type { Thermostat } from './protocol';

const thermo = (o: Partial<Thermostat> = {}): Thermostat => ({
  id: 7, name: 'Studio', roomId: 1, currentTemp: 20, setpoint: 21, setpointHeat: null, setpointCool: null, mode: 'heat',
  availableModes: ['off', 'heat'], units: 'C', step: 0.5, online: true, ...o,
});
const pair = { setpoint: null, setpointHeat: 20, setpointCool: 24, mode: 'heat_cool' };

describe('climate extras (STATE-BUS v1.20)', () => {
  it('steps within the limits of the thermostat, and the usual ones without them', () => {
    expect(stepSetpoint(29.5, 1, 1, 'C', 7, 30)).toBe(30); expect(stepSetpoint(30, 1, 0.5, 'C', 7, 30)).toBe(30); expect(stepSetpoint(7, -1, 0.5, 'C', 7, 30)).toBe(7);
    expect(stepSetpoint(38, 1, 0.5, 'C', null, null)).toBe(38); expect(stepSetpoint(4, -1, 0.5, 'C')).toBe(4);
  });
  it('scales the dial to the limits when both are known', () => {
    expect(dialRange('C', 7, 35)).toEqual({ min: 7, max: 35 });
    for (const r of [dialRange('C'), dialRange('C', null, 35), dialRange('C', 30, 7)]) expect(r).toEqual({ min: 10, max: 32 });
  });
  it('labels the action, or the mode without one', () => {
    const labels = { heating: 'Heating', cooling: 'Cooling', drying: 'Drying', fan: 'Fan', preheating: 'Preheating', defrosting: 'Defrosting', idle: 'Idle', off: 'Off' };
    for (const [action, label] of Object.entries(labels)) expect(climateActionLabel(thermo({ action }))).toBe(label);
    expect(climateActionLabel(thermo())).toBe('Heat'); expect(climateActionLabel(thermo({ action: '', mode: 'heat_cool' }))).toBe('Heat cool');
    expect(climateActionLabel(thermo({ mode: 'off', action: 'heating' }))).toBe('Off');   // just switched off, action not updated yet
  });
  it('colours by what really happens', () => {
    const kinds = { heating: 'heating', preheating: 'heating', defrosting: 'heating', cooling: 'cooling', drying: 'cooling', idle: 'idle', fan: 'idle', off: 'off' };
    for (const [action, kind] of Object.entries(kinds)) expect(climateActiveKind(thermo({ action }))).toBe(kind);
    expect(climateActiveKind(thermo())).toBe('heating'); expect(climateActiveKind(thermo({ mode: 'cool' }))).toBe('cooling');
    expect(climateActiveKind(thermo({ mode: 'auto' }))).toBe('idle'); expect(climateActiveKind(thermo({ mode: '' }))).toBe('off');
    expect(climateActiveKind(thermo({ mode: 'off' }))).toBe('off'); expect(climateActiveKind(thermo({ action: 'heating', online: false }))).toBe('off');
  });
  it('writes the status line', () => {
    expect(climateStatus(thermo({ action: 'heating' }))).toBe('Heating to 21°'); expect(climateStatus(thermo({ action: 'idle' }))).toBe('Idle · 21°');
    expect(climateStatus(thermo({ ...pair, action: 'heating' }))).toBe('Heating to 20°'); expect(climateStatus(thermo({ ...pair, action: 'cooling' }))).toBe('Cooling to 24°');
    expect(climateStatus(thermo({ ...pair, action: 'idle' }))).toBe('Idle · 20–24°'); expect(climateStatus(thermo({ action: 'heating', setpoint: null }))).toBe('Heating');
    expect(climateStatus(thermo())).toBe('Heat · 21°'); expect(climateStatus(thermo({ mode: 'off' }))).toBe('Off'); expect(climateStatus(thermo({ mode: '' }))).toBe('Off');
    expect(climateStatus(thermo({ online: false }))).toBe('Offline');
  });
  it('formats humidity', () => {
    expect(fmtHumidity(41.6)).toBe('42%');
    for (const v of [null, undefined, 0, -1, NaN]) expect(fmtHumidity(v)).toBe('');
  });
  it('lists only the mode kinds a thermostat has', () => {
    expect(climateExtras(thermo())).toEqual([]); expect(climateExtras(thermo({ fanModes: [], presetModes: [], swingModes: [] }))).toEqual([]);
    expect(climateExtras(thermo({ fanModes: ['auto'], fanMode: 'auto', swingModes: ['off'] }))).toEqual([
      { kind: 'fan', label: 'Fan', mode: 'auto', modes: ['auto'] }, { kind: 'swing', label: 'Swing', mode: '', modes: ['off'] }]);
  });
});
