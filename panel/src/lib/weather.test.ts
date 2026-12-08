import { describe, expect, it } from 'vitest';
import { conditionIcon, conditionLabel, dayLabel, defaultPrefs, fmtDeg, fmtWeatherTemp, hourLabel, iconAt, parsePrefs, pickWeather, popText, upcomingHours, KNOWN_CONDITIONS } from './weather';
import type { Weather } from './protocol';

const w = (name: string): Weather => ({ id: 1, name, condition: 'rainy', temperature: 7.1, unit: '°C', humidity: 94, windSpeed: 5.4, windUnit: 'km/h', pressure: 1003, pressureUnit: 'hPa', daily: [], hourly: [] });

describe('weather options', () => {
  it('has safe defaults and ignores garbage', () => {
    expect(parsePrefs(null)).toEqual(defaultPrefs());
    expect(parsePrefs('{nope')).toEqual(defaultPrefs());
    expect(parsePrefs('{"entity":"Cabin","show":"sideways"}')).toEqual({ entity: 'Cabin', show: 'both' });
    expect(parsePrefs('{"entity":"Home","show":"daily"}')).toEqual({ entity: 'Home', show: 'daily' });
  });
  it('picks the chosen entity, else the first', () => {
    const list = [w('Home'), w('Cabin')];
    expect(pickWeather(list, { entity: 'Cabin', show: 'both' })?.name).toBe('Cabin');
    expect(pickWeather(list, { entity: 'Gone', show: 'both' })?.name).toBe('Home');
    expect(pickWeather([], defaultPrefs())).toBeUndefined();
  });
});

describe('conditions', () => {
  it('labels every HA condition and falls back for unknown ones', () => {
    for (const c of KNOWN_CONDITIONS) expect(conditionLabel(c).length).toBeGreaterThan(0);
    expect(conditionLabel('partlycloudy')).toBe('Partly cloudy');
    expect(conditionLabel('unavailable')).toBe('No data');
    expect(conditionLabel('volcanic-ash')).toBe('Volcanic ash');
    expect(conditionIcon('pouring')).toBe('pouring');
    expect(conditionIcon('volcanic-ash')).toBe('unknown');
  });
  it('shows a moon for a sunny reading at night', () => {
    expect(iconAt('sunny', null, 23)).toBe('clear-night');
    expect(iconAt('sunny', null, 12)).toBe('sunny');
    expect(iconAt('rainy', null, 23)).toBe('rainy');
  });
});

describe('formatting', () => {
  it('uses the unit HA gave', () => {
    expect(fmtWeatherTemp(7.14, '°C', 1)).toBe('7.1°C');
    expect(fmtWeatherTemp(70.4, '°F')).toBe('70°F');
    expect(fmtWeatherTemp(7, 'C')).toBe('7°C');
    expect(fmtWeatherTemp(null, '°C')).toBe('--');
    expect(fmtDeg(6.6)).toBe('7°');
    expect(fmtDeg(null)).toBe('--');
  });
  it('hides tiny rain chances', () => { expect(popText(2)).toBe(''); expect(popText(40)).toBe('40%'); expect(popText(null)).toBe(''); });
  it('labels days and hours in local time', () => {
    const now = new Date(2026, 11, 8, 10, 0);
    expect(dayLabel(new Date(2026, 11, 8, 0, 0).toISOString(), now)).toBe('Today');
    expect(dayLabel(new Date(2026, 11, 9, 0, 0).toISOString(), now)).toBe('Tomorrow');
    expect(dayLabel(new Date(2026, 11, 12, 0, 0).toISOString(), now)).not.toMatch(/Today|Tomorrow/);
    expect(hourLabel(new Date(2026, 11, 8, 7, 0).toISOString())).toBe('07:00');
  });
  it('starts the hourly strip at the current hour', () => {
    const now = new Date(2026, 11, 8, 10, 30);
    const h = [8, 9, 10, 11, 12].map((hr) => ({ time: new Date(2026, 11, 8, hr, 0).toISOString(), condition: 'rainy', temperature: hr, precipitationProbability: null }));
    expect(upcomingHours(h, now).map((x) => x.temperature)).toEqual([10, 11, 12]);
    expect(upcomingHours(h, now, 2).length).toBe(2);
  });
});
