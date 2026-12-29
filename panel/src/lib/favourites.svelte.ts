import { FAVOURITES_KEY, addFavourite, isFavourite, mediaRoomPlayerId, moveFavourite, parseFavourites, removeFavourite, serialiseFavourites, toggleFavourite, type Favourite } from './favourites';
import { store } from './store.svelte';
import { ui } from './ui.svelte';

/** The favourite quick actions of this device (localStorage `fb_favourites`). */
class Favourites {
  list = $state<Favourite[]>([]);
  constructor() { try { this.list = parseFavourites(localStorage.getItem(FAVOURITES_KEY)); } catch { /* storage may be blocked */ } }
  private set(next: Favourite[]): void {
    this.list = next;
    try { localStorage.setItem(FAVOURITES_KEY, serialiseFavourites(next)); } catch { /* ignore */ }
  }
  has(f: Favourite): boolean { return isFavourite(this.list, f); }
  add(f: Favourite): void { this.set(addFavourite(this.list, f)); }
  remove(f: Favourite): void { this.set(removeFavourite(this.list, f)); }
  toggle(f: Favourite): void { this.set(toggleFavourite(this.list, f)); }
  move(f: Favourite, dir: -1 | 1): void { this.set(moveFavourite(this.list, f, dir)); }

  /**
   * Runs the action: scene recall, light / fan / switch toggle, all lights of a room off, a whole-house action, play/pause of a media room's player
   * (the room's power when it has none). Locks, covers and thermostats only open their popup: a tap here never unlocks a door or moves a motor.
   */
  run(f: Favourite): void {
    const d = store.data;
    if (f.k === 'lock' || f.k === 'cover' || f.k === 'thermostat') { ui.open({ t: f.k, id: f.id }); return; }
    if (f.k === 'fan' && d.fans.some((x) => x.id === f.id && !x.online)) { ui.open({ t: 'fan', id: f.id }); return; }
    if (!store.online) return;
    if (f.k === 'scene') store.tapScene(f.id);
    else if (f.k === 'light') store.toggleLight(f.id);
    else if (f.k === 'fan') store.toggleFan(f.id);
    else if (f.k === 'switch') store.toggleSwitch(f.id);
    else if (f.k === 'roomoff') store.roomLightsOff(f.id);
    else if (f.k === 'house') store.runGroup(f.action, { all: true });
    else {
      const pid = mediaRoomPlayerId(d, f.id), room = d.media.find((m) => m.id === f.id);
      if (pid && room?.power === 'on') store.playerTransport(pid, 'playPause');
      else if (room) store.mediaPower(room.id, room.power !== 'on');
    }
  }
}
export const favourites = new Favourites();
