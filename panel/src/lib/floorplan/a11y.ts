// Accessible names of the plan's rooms and device markers: the name plus the live state (the picture alone says it by colour).
import { fanLight, fanStateText, fmtTemp, lightsOn, type ModelData } from '../model';
import { coverStateText } from '../covers';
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
    if (kind === 'fan') {
      const f = data.fans.find((x) => x.id === d.id);
      if (!f) return 'offline';
      const t = fanStateText(f);
      const word = t === 'Med' ? 'Medium' : t === 'Off' || t === 'On' || t === 'Offline' ? t.toLowerCase() : t;
      const l = fanLight(data, f, d.map.light, d.map.room);
      return 'fan ' + word + (l ? ', light ' + (!l.online ? 'offline' : l.on ? 'on' : 'off') : '');
    }
    if (kind === 'light') { const l = data.lights.find((x) => x.id === d.id); return !l || !l.online ? 'offline' : l.on ? (l.dimmable === false ? 'on' : 'on ' + Math.round(l.level * 100) + '%') : 'off'; }
    if (kind === 'media') { const m = data.media.find((x) => x.id === d.id); return !m ? 'offline' : m.power === 'on' ? 'on' : 'off'; }
    if (kind === 'thermostat') { const t = data.thermostats.find((x) => x.id === d.id); return !t || !t.online ? 'offline' : fmtTemp(t.currentTemp, t.units); }
    if (kind === 'scene') return data.scenes.find((x) => x.id === d.id)?.active ? 'scene, active' : 'scene';
    if (kind === 'shade') { const c = data.covers.find((x) => x.id === d.id); return c ? coverStateText(c).replace('…', '').toLowerCase() : 'offline'; }
    if (kind === 'lock') { const l = data.locks.find((x) => x.id === d.id); return !l || !l.online ? 'offline' : l.state === 'unknown' ? 'state unknown' : l.state; }
    return kind;
  };
  return name + ', ' + state();
}
