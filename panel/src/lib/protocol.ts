// Types of the Floorboard state bus (docs/STATE-BUS.md, v1).
import type { HomeMode } from './style';

export interface Room { id: number; name: string }
export interface Light { id: number; name: string; roomId: number; level: number; on: boolean; online: boolean;
  /** v1.17: false = on/off only (no dimmer). Absent on older hosts = dimmable. */
  dimmable?: boolean;
  /** v1.23: supported colour modes ("ct", "hs"), Kelvin value/bounds, HS pair [hue 0..360, sat 0..100], and effects. */
  colorModes?: string[];
  kelvin?: number | null; kelvinMin?: number | null; kelvinMax?: number | null;
  hs?: [number, number] | null;
  effect?: string; effects?: string[];
}
/** STATE-BUS v1.25: opt-in non-light switch, outlet, or input_boolean. */
export interface SwitchEntity { id: number; name: string; roomId: number; online: boolean; on: boolean; deviceClass: string }
/** STATE-BUS v1.17. */
export interface Fan {
  id: number;
  name: string;
  roomId: number;
  on: boolean;
  percentage: number;        // 0..100
  percentageStep: number;    // e.g. 33.333 for 3 speeds, 25 for 4 speeds, 1 for continuous
  canSpeed: boolean;
  presetMode: string;        // '' when none
  presetModes: string[];
  oscillating: boolean | null; // null = unsupported
  direction: string | null;    // null = unsupported, else 'forward' | 'reverse' | ''
  lightId: number | null;      // linked sibling light on the same HA device, or null
  online: boolean;
}
export interface Scene { id: number; name: string; roomId: number; type: string; active: boolean;
  /** STATE-BUS v1.21: true when recalling needs explicit confirmation; running is true while a script runs. */
  confirm?: boolean; running?: boolean;
  /** STATE-BUS v1.27: when the scene was last activated, epoch ms; 0 when unknown, absent on older hosts. */
  lastTriggered?: number;
}
/** STATE-BUS v1.18: Home Assistant lock.*. */
export type LockState = 'locked' | 'unlocked' | 'locking' | 'unlocking' | 'open' | 'opening' | 'jammed' | 'unknown';
export interface Lock {
  id: number; name: string; roomId: number; online: boolean; state: LockState | string;
  canUnlock: boolean; needsPin: boolean; codeFormat: '' | 'number' | 'text' | string;
  battery: number | null; changedBy: string | null;
  /** Home Assistant entity id (STATE-BUS v1.26); absent on older hosts. */
  entityId?: string;
}
/** STATE-BUS v1.19: Home Assistant cover.* (shades, blinds, curtains, garage doors, gates). */
export type CoverState = 'open' | 'opening' | 'closed' | 'closing' | 'stopped' | 'unknown';
export interface Cover {
  id: number; name: string; roomId: number; online: boolean; deviceClass: string;
  state: CoverState | string; position: number | null; tilt: number | null;
  canOpen: boolean; canClose: boolean; canStop: boolean; canPosition: boolean; canTilt: boolean;
  guarded: boolean; canOpenAccess: boolean; needsPin: boolean;
  /** Home Assistant entity id (cover.living_room_shade); floor plan openings can link to a cover by it. */
  entityId?: string;
}
export interface MediaSource { id: number; name: string; playerId?: string }
export interface MediaRoom {
  id: number; roomId: number; name: string; power: 'on' | 'off'; sourceId: number; volume: number; muted: boolean;
  volumeControl: 'none' | 'discrete' | 'relative'; canMute?: boolean; sources: MediaSource[];
  /** v1.6: rooms with the same non-empty groupId are one audio group. Home Assistant sends "g<leader id>", the Crestron source "s<sourceId>"; "" when the room is in no group. */
  groupId?: string;
  /** v1.14: all additive. canPower false = an always-on speaker; canGroup = speakers that group with each other; playerId = the configured player that is this same device ("" = none). */
  canVolumeStep?: boolean; canPower?: boolean; canGroup?: boolean; deviceClass?: string; playerId?: string;
}
/** STATE-BUS v1.3. Temperatures are in `units`. EITHER `setpoint` OR `setpointHeat` + `setpointCool` is set; the others are null. */
export interface Thermostat {
  id: number; name: string; roomId: number; currentTemp: number | null;
  setpoint: number | null; setpointHeat: number | null; setpointCool: number | null;
  mode: string; availableModes: string[]; units: 'F' | 'C'; step: number; online: boolean;
  /** STATE-BUS v1.20 additive telemetry & controls. */
  action?: string; humidity?: number | null;
  fanMode?: string; fanModes?: string[];
  presetMode?: string; presetModes?: string[];
  swingMode?: string; swingModes?: string[];
  minTemp?: number | null; maxTemp?: number | null;
}
/** STATE-BUS v1.24: custom TV app shortcut and speaker audio setting (EQ, night sound, speech enhancement, sub, surround). */
export interface TvAppDef { name: string; app: string }
export interface PlayerAudioSetting {
  key: string; label: string; type: 'bool' | 'number' | 'select';
  value: boolean | number | string;
  min?: number; max?: number; step?: number; options?: string[];
}
export interface Player {
  id: string; name: string; kind: string; online: boolean; state: 'playing' | 'paused' | 'stopped';
  title: string; artist: string; album: string; artUrl: string | null; durationMs: number; positionMs: number; positionAt: number;
  shuffle: boolean; repeat: 'off' | 'one' | 'all'; canNext: boolean; canPrev: boolean; volume: number | null;
  /** STATE-BUS v1.12: active TV / Android TV app package id and friendly name when a TV-linked speaker is playing an app. */
  appId?: string; appName?: string;
  /** STATE-BUS v1.15: an Android TV remote entity can take tvKey / tvLaunch; tvIdle: the TV is on a screensaver or the launcher (nothing watched). Absent on older hosts. */
  hasRemote?: boolean; tvIdle?: boolean;
  /** STATE-BUS v1.16: the line-in source this player is playing (its `title` is then the source's name); '' or absent = none. */
  sourceId?: string; sourceIcon?: string;
  /** STATE-BUS v1.24: custom TV app shortcuts and device-linked speaker audio settings. */
  tvApps?: TvAppDef[]; audio?: PlayerAudioSetting[];
}
/** STATE-BUS v1.16: a line-in source (a turntable on a Sonos Port) every Sonos player can play. Not a player. */
export interface SourceDef { id: string; name: string; kind: 'lineIn' | string; icon: string }
/** STATE-BUS v1.15 / v1.24 keys of `player.tvKey` (Android TV Remote). */
export type TvKey =
  | 'DPAD_UP' | 'DPAD_DOWN' | 'DPAD_LEFT' | 'DPAD_RIGHT' | 'DPAD_CENTER' | 'BACK' | 'HOME' | 'MEDIA_PLAY_PAUSE'
  | 'VOLUME_UP' | 'VOLUME_DOWN' | 'MUTE' | 'POWER' | 'MENU' | 'INFO' | 'CHANNEL_UP' | 'CHANNEL_DOWN' | 'CAPTIONS' | 'MEDIA_REWIND' | 'MEDIA_FAST_FORWARD';

/** STATE-BUS v1.8 (docs/SECURITY-CONTRACT.md). */
export type AlarmState = 'disarmed' | 'armed_home' | 'armed_away' | 'armed_night' | 'armed_vacation' | 'armed_custom_bypass' | 'arming' | 'pending' | 'disarming' | 'triggered' | 'unavailable';
export type AlarmMode = 'away' | 'home' | 'night' | 'vacation' | 'custom_bypass';
/** STATE-BUS v1.26: AI/motion detection sensor on a camera device. */
export interface CameraDetection { type: string; on: boolean; changed: number }
export interface Camera {
  id: number; name: string; roomId: number; online: boolean; state: string;
  stream: boolean; snapshotUrl: string; streamUrl: string;
  detections?: CameraDetection[];
}
export interface Alarm {
  id: number; name: string; roomId: number; online: boolean; state: AlarmState | string;
  codeFormat: 'number' | 'text' | null; codeArmRequired: boolean; modes: string[]; changedBy: string | null;
}
/** entityId and changed (epoch ms of the last state change, 0 = unknown) are STATE-BUS v1.10 and absent on older hosts. */
export interface SecuritySensor { id: number; name: string; roomId: number; online: boolean; class: string; on: boolean; entityId?: string; changed?: number }

/** STATE-BUS v1.9: Home Assistant weather.*; needs no room. Forecasts are whole arrays. */
export interface ForecastDay { time: string; condition: string; high: number | null; low: number | null; precipitation: number | null; precipitationProbability: number | null }
export interface ForecastHour { time: string; condition: string; temperature: number | null; precipitationProbability: number | null }
export interface Weather {
  id: number; name: string; condition: string; temperature: number | null; unit: string; humidity: number | null;
  windSpeed: number | null; windUnit: string; pressure: number | null; pressureUnit: string; daily: ForecastDay[]; hourly: ForecastHour[];
}

export type Kind = 'room' | 'light' | 'fan' | 'lock' | 'cover' | 'switch' | 'scene' | 'media' | 'thermostat' | 'player' | 'camera' | 'alarm' | 'sensor' | 'weather';
export interface Change { k: Kind | string; id: number | string; prop: string; value: unknown }

/** STATE-BUS v1.11 / v1.13: server-wide default panel style, color mode, and home view mode. */
export interface PanelDefaults { style?: string; theme?: string; homeMode?: HomeMode }
/** STATE-BUS v1.13+: whether the host has a configured source, admin enabled, sample plan active, and optional Action PIN set. */
export interface HostState { configured: boolean; adminEnabled: boolean; isSamplePlan: boolean; hasActionPin?: boolean }

export interface Snapshot { v: 1; type: 'snapshot'; seq: number; rooms: Room[]; lights: Light[]; scenes: Scene[]; media: MediaRoom[]; thermostats?: Thermostat[]; players: Player[]; fans?: Fan[]; locks?: Lock[]; covers?: Cover[]; switches?: SwitchEntity[]; sources?: SourceDef[]; cameras?: Camera[]; alarms?: Alarm[]; sensors?: SecuritySensor[]; weather?: Weather[]; floorplanRev?: number; panelDefaults?: PanelDefaults; hostState?: HostState }
/** seq is absent on player deltas (STATE-BUS v1.1): they are applied at once and do not move the model seq. */
export interface Delta { v: 1; type: 'delta'; seq?: number; changes: Change[] }
export interface BusError { v: 1; type: 'error'; reqId?: string; message: string }
export interface BrowseItem { title: string; subtitle: string; artUrl: string; kind: 'folder' | 'artist' | 'album' | 'playlist' | 'track' | 'action' | 'source'; path?: string; itemKey?: string; icon?: string }
export interface Browse { v: 1; type: 'browse'; reqId: string; player: string; path: string; title: string; items: BrowseItem[]; total: number; start: number }
/** Floor plan changed on the host (STATE-BUS v1.2): reload floorplan.json and the SVGs. */
export interface FloorplanMsg { v: 1; type: 'floorplan'; rev: number; reqId?: string }
/** Server-wide default panel style, color mode, or home view mode changed on the host (STATE-BUS v1.11 / v1.13). */
export interface PanelDefaultsMsg { v: 1; type: 'panelDefaults'; style?: string; theme?: string; homeMode?: HomeMode }
/** Host setup/configuration state changed on the host (STATE-BUS v1.13+). */
export interface HostStateMsg { v: 1; type: 'hostState'; configured: boolean; adminEnabled: boolean; isSamplePlan: boolean; hasActionPin?: boolean }
/** STATE-BUS v1.22: whole-house / floor / room group action result, sent to the requester only. */
export type GroupAction = 'lightsOff' | 'lightsOn' | 'lightsLevel' | 'shadesOpen' | 'shadesClose' | 'mediaOff' | 'lockAll';
export type GroupScope = { all: true } | { roomIds: number[] };
export interface GroupFailedItem { k: string; id: number; name: string }
export interface GroupResultMsg { v: 1; type: 'groupResult'; reqId?: string; total: number; ok: number; failed: GroupFailedItem[] }
/** Host PIN verification reply for settings lock. */
export interface PinResultMsg { v: 1; type: 'pinResult'; reqId?: string; ok: boolean }
export type Message = Snapshot | Delta | BusError | Browse | FloorplanMsg | PanelDefaultsMsg | HostStateMsg | GroupResultMsg | PinResultMsg;

export type Command =
  | { cmd: 'hello'; client: string }
  | { cmd: 'light.set'; id: number; level: number }
  | { cmd: 'light.on' | 'light.off'; id: number }
  | { cmd: 'light.color'; id: number; kelvin?: number; hs?: [number, number]; effect?: string }
  | { cmd: 'switch.on' | 'switch.off'; id: number }
  | { cmd: 'pin.verify'; pin?: string }
  | { cmd: 'fan.power'; id: number; on: boolean }
  | { cmd: 'fan.speed'; id: number; percentage: number }
  | { cmd: 'fan.preset'; id: number; presetMode: string }
  | { cmd: 'fan.oscillate'; id: number; oscillating: boolean }
  | { cmd: 'fan.direction'; id: number; direction: 'forward' | 'reverse' }
  | { cmd: 'lock.lock'; id: number; code?: string }
  | { cmd: 'lock.unlock'; id: number; confirm: true; code?: string; pin?: string }
  | { cmd: 'cover.open'; id: number; confirm?: boolean; pin?: string; reqId?: string }
  | { cmd: 'cover.close'; id: number; confirm?: boolean; reqId?: string }
  | { cmd: 'cover.stop'; id: number }
  | { cmd: 'cover.position'; id: number; position: number; confirm?: boolean; pin?: string; reqId?: string }
  | { cmd: 'cover.tilt'; id: number; tilt: number }
  | { cmd: 'scene.recall'; id: number; confirm?: boolean; pin?: string }
  | { cmd: 'group.run'; action: GroupAction; scope: GroupScope; level?: number; confirm?: boolean }
  | { cmd: 'media.power'; id: number; on: boolean }
  | { cmd: 'media.source'; id: number; sourceId: number }
  | { cmd: 'media.join'; id: number; targetId: number }
  | { cmd: 'media.leave'; id: number }
  | { cmd: 'media.groupVolume'; groupId: string; volume: number }
  | { cmd: 'media.volume'; id: number; volume: number }
  | { cmd: 'media.mute'; id: number; muted: boolean }
  | { cmd: 'media.volumeStep'; id: number; dir: 'up' | 'down' }
  | { cmd: 'climate.setpoint'; id: number; value: number; which?: 'single' | 'heat' | 'cool' }
  | { cmd: 'climate.mode'; id: number; mode: string }
  | { cmd: 'climate.fanMode'; id: number; mode: string }
  | { cmd: 'climate.preset'; id: number; mode: string }
  | { cmd: 'climate.swing'; id: number; mode: string }
  | { cmd: 'player.transport'; player: string; action: 'play' | 'pause' | 'playPause' | 'stop' | 'next' | 'prev' | 'seek'; positionMs?: number }
  | { cmd: 'player.mode'; player: string; shuffle?: boolean; repeat?: 'off' | 'one' | 'all' }
  | { cmd: 'player.browse'; player: string; reqId: string; path: string; start: number; count: number }
  | { cmd: 'player.search'; player: string; reqId: string; query: string; count?: number }
  | { cmd: 'player.play'; player: string; reqId: string; itemKey: string; shuffle?: boolean }
  | { cmd: 'player.volume'; player: string; volume: number }
  | { cmd: 'player.playSource'; player: string; sourceId: string }
  | { cmd: 'player.tvKey'; player: string; key: TvKey }
  | { cmd: 'player.tvLaunch'; player: string; app: string }
  | { cmd: 'player.audio'; player: string; key: string; value: boolean | number | string }
  | { cmd: 'alarm.arm'; id: number; mode: string; code?: string }
  | { cmd: 'alarm.disarm'; id: number; code?: string }
  | { cmd: 'floorplan.get' }
  | { cmd: 'floorplan.save'; json: string }
  | { cmd: 'floorplan.svg.save'; name: string; svg: string };

export type CommandInput = Command & { reqId?: string };
