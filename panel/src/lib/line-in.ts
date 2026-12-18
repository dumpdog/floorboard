import type { MediaRoom, Player, SourceDef } from './protocol';

/**
 * Line-in sources (STATE-BUS v1.16, a turntable on a Sonos Port) offered on a room's speaker card: only for a Home Assistant player that is
 * not a TV (no remote, device class not "tv"). The host refuses the ones its entity cannot play (not Sonos), with an error.
 */
export function lineInChoices(sources: SourceDef[] | undefined, room: Pick<MediaRoom, 'deviceClass'>, player: Pick<Player, 'kind' | 'hasRemote'> | undefined): SourceDef[] {
  if (!player || player.kind !== 'ha' || player.hasRemote || room.deviceClass === 'tv') return [];
  return (sources ?? []).filter((s) => s.kind === 'lineIn');
}

/** True while the player plays this source. */
export const lineInActive = (player: Pick<Player, 'sourceId' | 'state'> | undefined, s: Pick<SourceDef, 'id'>): boolean => !!player && !!player.sourceId && player.sourceId === s.id && player.state !== 'stopped';
