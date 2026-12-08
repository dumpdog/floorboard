import { WEATHER_KEY, defaultPrefs, parsePrefs, type WeatherPrefs, type WeatherShow } from './weather';

/** Weather options of this device (localStorage `fb_weather`). */
class WeatherOptions {
  prefs = $state<WeatherPrefs>(defaultPrefs());
  constructor() { try { this.prefs = parsePrefs(localStorage.getItem(WEATHER_KEY)); } catch { /* storage may be blocked */ } }
  private save(): void { try { localStorage.setItem(WEATHER_KEY, JSON.stringify(this.prefs)); } catch { /* ignore */ } }
  setEntity(name: string): void { this.prefs = { ...this.prefs, entity: name }; this.save(); }
  setShow(show: WeatherShow): void { this.prefs = { ...this.prefs, show }; this.save(); }
}
export const weatherOptions = new WeatherOptions();
