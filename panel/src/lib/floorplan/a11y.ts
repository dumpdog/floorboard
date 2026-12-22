// Accessible names of the plan's rooms and device markers: the name plus the live state (the picture alone says it by colour).
import { fmtTemp, lightsOn, type ModelData } from '../model';
import type { MatchedDevice } from './types';

export function planRoomLabel(name: string, roomId: number | null, data: ModelData): string {
  if (roomId === null) return name + ', not found';
  const { on, total } = lightsOn(data, roomId);
  return total === 0 ? name : `${name}, ${on} of ${total} lights on`;
}

export function planDeviceLabel(d: Pick<MatchedDevice, 'id' | 'map'>, data: ModelData): string {
  const { kind, name } = d.map;
  if (d.id === null) return name + ', not found';
  const state = () => {
    if (kind === 'light') { const l = data.lights.find((x) => x.id === d.id); return !l || !l.online ? 'offline' : l.on ? 'on ' + Math.round(l.level * 100) + '%' : 'off'; }
    if (kind === 'media') { const m = data.media.find((x) => x.id === d.id); return !m ? 'offline' : m.power === 'on' ? 'on' : 'off'; }
    if (kind === 'thermostat') { const t = data.thermostats.find((x) => x.id === d.id); return !t || !t.online ? 'offline' : fmtTemp(t.currentTemp, t.units); }
    if (kind === 'scene') return data.scenes.find((x) => x.id === d.id)?.active ? 'scene, active' : 'scene';
    return kind;
  };
  return name + ', ' + state();
}
