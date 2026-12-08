import { describe, expect, it } from 'vitest';
import { parseDoc, serializeDoc } from './edit';
import { roomLevel, shapeGeom } from './style';

const el = (tag: string, attrs: Record<string, string>) => ({ tagName: tag, getAttribute: (n: string) => attrs[n] ?? null });

describe('room glow', () => {
  it('level is the highest level among lights that are on, -1 when none', () => {
    expect(roomLevel([])).toBe(-1);
    expect(roomLevel([{ on: false, level: 0, online: true }, { on: true, level: 0.4, online: false }])).toBe(-1);
    expect(roomLevel([{ on: true, level: 0.2, online: true }, { on: true, level: 0.8, online: true }])).toBe(0.8);
  });
  it('reads polygon, rect and path outlines, nothing else', () => {
    expect(shapeGeom(el('polygon', { points: '0,0 1,1 2,0' }))).toEqual({ tag: 'polygon', attrs: { points: '0,0 1,1 2,0' } });
    expect(shapeGeom(el('RECT', { x: '1', y: '2', width: '30', height: '40' }))?.attrs).toEqual({ x: '1', y: '2', width: '30', height: '40' });
    expect(shapeGeom(el('path', { d: 'M0 0L5 5z' }))?.tag).toBe('path');
    expect(shapeGeom(el('g', {}))).toBeNull(); expect(shapeGeom(el('rect', { x: '1' }))).toBeNull(); expect(shapeGeom(el('polygon', {}))).toBeNull();
  });
});

describe('floor background image', () => {
  const base = { floors: [{ id: 'g', svg: 'floorplans/a.svg', viewBox: '0 0 1000 640' }], rooms: [], devices: [] };
  it('is kept when present and absent otherwise', () => {
    const withImg = parseDoc({ ...base, floors: [{ ...base.floors[0], image: 'floorplans/g.jpg' }] });
    expect(withImg.floors[0].image).toBe('floorplans/g.jpg');
    expect(parseDoc(JSON.parse(serializeDoc(withImg))).floors[0].image).toBe('floorplans/g.jpg');
    expect('image' in parseDoc(base).floors[0]).toBe(false);
  });
});
