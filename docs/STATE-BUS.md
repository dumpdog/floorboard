# Floorboard state bus

The wire protocol between the host, the panel and the media players, for people writing a panel, a host source or a player. Version 1.24 (the wire field `v` stays 1). Change it only by bumping `v` and noting the change at the bottom.

## Transport

A WebSocket on any path of the host; the panel uses `/ws` (`ws://<host>:8095/ws`, `wss://` behind TLS). The host keeps one model of the house (rooms, lights, fans, scenes, media rooms, thermostats, players) and
pushes it to every connected panel; panels send commands. Every message is JSON text, framed as below so that long messages and long commands share one format.

### Frames
    HP1|<msgId>|<part>|<parts>|<payload chunk>

- `msgId` increments per message, `part` is 1-based, payload chunks are at most 3500 characters. The payload is pure ASCII: characters above 0x7E are sent as `\uXXXX` escapes inside the JSON strings.
- The receiver concatenates the parts of one `msgId` and parses the JSON when `part == parts`. A gap or a new `msgId` before completion discards the partial message and the panel sends `{"cmd":"hello"}` to get a fresh snapshot.
- Commands from the panel are plain JSON; a command longer than 2500 characters (`floorplan.save`) is sent in the same `HP1|` frames and reassembled per client (v1.2). An incomplete or interleaved sequence is dropped.

### Messages (host -> panel)
- Snapshot (on `hello`, and again when the source reconnects):
  `{"v":1,"type":"snapshot","seq":N,"rooms":[...],"lights":[...],"fans":[...],"locks":[...],"covers":[...],"scenes":[...],"media":[...],"thermostats":[...],"cameras":[...],"alarms":[...],"sensors":[...],"weather":[...],"players":[...],"sources":[...],"floorplanRev":N,"panelDefaults":{"style":"glass"|"studio","theme":"dark"|"light","homeMode":"plan"|"rooms"},"hostState":{"configured":true|false,"adminEnabled":true|false,"isSamplePlan":true|false}}` (`covers` v1.19, `locks` v1.18, `fans` v1.17 and `sources` v1.16, always present, may be empty; `thermostats` v1.3; `cameras`, `alarms`, `sensors` v1.8 and `weather` v1.9, always present, may be empty; `floorplanRev` v1.2, omitted when the host has no floor plan store; `panelDefaults` v1.11 / `homeMode` v1.13, optional server-wide panel defaults; `hostState` v1.13, optional setup/configuration state)
- Delta: `{"v":1,"type":"delta","seq":N,"changes":[{"k":"light","id":53430,"prop":"level","value":0.3}, ...]}`
  `k` is one of `room`, `light`, `fan`, `scene`, `media`, `thermostat`, `camera`, `alarm`, `sensor`, `weather`, `player`. A delta with an unknown id means the panel should ask for `hello`. A property `_removed` (value `true`) deletes the entity.
  Player deltas (`k:"player"`) come from the media module, not the model, so they have **no `seq`**: `{"v":1,"type":"delta","changes":[{"k":"player",...}]}`. The panel applies a delta without `seq` immediately and leaves its model `seq` alone (v1.1).
- Browse result (players, v1.1: sent to every panel, the one with the matching `reqId` uses it): `{"v":1,"type":"browse","reqId":"...","player":"plexamp-1","path":"...","title":"...","items":[...],"total":N,"start":N}`
- Floor plan changed (v1.2): `{"v":1,"type":"floorplan","rev":N}` to every panel after a successful `floorplan.save` / `floorplan.svg.save`; also the reply to `floorplan.get` (only to the asker, carrying its `reqId`). `rev` starts at 1 on first seed and grows by 1 per save; it survives restarts (`rev.txt`). A panel that holds a different rev than the one in a snapshot or message reloads the plan.
- Panel defaults changed (v1.11 / v1.13): `{"v":1,"type":"panelDefaults","style":"glass"|"studio","theme":"dark"|"light","homeMode":"plan"|"rooms"}` broadcast to every connected panel when the server-wide panel defaults are updated live via the admin API (`homeMode` added in v1.13).
- Host state changed (v1.13): `{"v":1,"type":"hostState","configured":true|false,"adminEnabled":true|false,"isSamplePlan":true|false}` broadcast to every connected panel when the host reloads its source/credentials or changes floor plans, allowing panels to dismiss the first-run Welcome screen live.
- Group result (v1.22): `{"v":1,"type":"groupResult","reqId":"...","total":N,"ok":N,"failed":[{"k":"light","id":1,"name":"..."}]}`, only to the panel that sent `group.run`, when every device has answered. `total` counts the devices acted on (0 = nothing to do). The new states arrive as ordinary deltas.
- Error: `{"v":1,"type":"error","reqId":"...","message":"..."}`

### Entities
- room `{id, name}`
- light `{id, name, roomId, level 0..1, on, online, dimmable, colorModes, kelvin, kelvinMin, kelvinMax, hs, effect, effects}`
  `dimmable` (v1.17) is false for on/off only lights: `switch.*` entities, and `light.*` entities whose `supported_color_modes` are all `onoff`. `light.set` on such a light turns it on (any level above 0) or off, without a brightness.
  v1.23 adds colour. `colorModes` holds `"ct"` (white temperature; HA `color_temp`) and/or `"hs"` (colour; HA `hs`, `rgb`, `rgbw`, `rgbww` or `xy`), and is empty for other lights and every `switch.*`. `kelvinMin` / `kelvinMax` are the light's range (2000 and 6500 when HA gives none or an impossible one), `null` without `"ct"`.
  `kelvin` (whole number), `hs` (`[hue 0..360, saturation 0..100]`, one decimal) and `effect` are what the light shows now: `null`, `null` and `""` while it is off. In white mode HA also reports an approximate `hs`, so a panel shows `kelvin` first. `effects` lists the names the light accepts. There are no mireds on the bus.
- fan (v1.17) `{id, name, roomId, on, percentage 0..100, percentageStep, canSpeed, presetMode, presetModes, oscillating true|false|null, direction "forward"|"reverse"|""|null, lightId, online}`
  From Home Assistant `fan.*`. `percentage` is 0 when the fan is off; `percentageStep` is the speed increment, rounded to 3 decimals (`33.333` for a 3-speed fan, 1 when unknown). `canSpeed` and the other features follow HA `supported_features`
  (SET_SPEED 1, OSCILLATE 2, DIRECTION 4, PRESET_MODE 8). `presetMode` is `""` and `presetModes` empty when there are none. `oscillating` and `direction` are `null` when the fan does not support them. `lightId` is the id of the `light` entity on the same Home Assistant device (the first by entity id), else `null`; names play no part. `online` is false only for `unavailable`.
- lock (v1.18) `{id, name, roomId, online, state "locked"|"unlocked"|"locking"|"unlocking"|"open"|"opening"|"jammed"|"unknown", canUnlock, needsPin, codeFormat ""|"number"|"text", battery 0..100|null, changedBy|null}`
  From Home Assistant `lock.*`. `online` is false only for `unavailable` (the state is then `unknown`). `canUnlock` is the host setting `security.allowUnlock`; `needsPin` is true when the host has an action PIN. `codeFormat` comes from the lock's `code_format` regex: `"number"` when it only allows digits, `"text"` for anything else, `""` when the lock has none.
  `battery` is the `battery_level` attribute, else the first battery sensor on the same Home Assistant device.
- cover (v1.19) `{id, name, roomId, online, deviceClass, state, position 0..100|null, tilt 0..100|null, canOpen, canClose, canStop, canPosition, canTilt, guarded, canOpenAccess, needsPin, entityId}`
  From Home Assistant `cover.*`: shades, blinds, curtains, garage doors, gates. `state` is `open`, `opening`, `closed`, `closing`, `stopped` or `unknown`. `position` and `tilt` are 0 (closed) to 100 (open), clamped and rounded, and `null` when the cover does not report them. The `can*` flags follow HA `supported_features` (OPEN 1, CLOSE 2, SET_POSITION 4, STOP 8, SET_TILT_POSITION 128).
  `guarded` is true for the device classes `garage`, `gate` and `door`. `canOpenAccess` is the host's `security.allowOpenAccess`; `needsPin` tells that the host has an action PIN. `entityId` lets a floor plan opening link to the cover.
- scene `{id, name, roomId, type, active, confirm, running}` (Home Assistant: `type` is `"scene"`, `"script"` or `"button"` since v1.21, `""` before, and `active` is always `false`)
  v1.21: `script.*`, `button.*` and `input_button.*` entities named in `ha.actions` are scenes too. `confirm` is true when `scene.recall` needs `confirm: true` (`ha.confirmActions`); `running` is true while a script runs.
- media (a room or zone with audio/video sources) `{id, roomId, name, power "on"|"off", sourceId, volume 0..1, muted, volumeControl "none"|"discrete"|"relative", canVolume, canVolumeStep, canMute, canPower, canGroup, deviceClass, playerId, groupId, sources:[{id, name, playerId?}]}`
  `volumeControl` is `"discrete"` when the room can set a level (`canVolume` true), `"relative"` (v1.14) when it can only step up and down (`canVolumeStep`, many TVs; `volume` then means nothing), else `"none"`. `canMute` says whether `media.mute` works; `media.volume` and `media.mute` are rejected with an `error` when the matching flag is false.
  v1.14, all additive: `canPower` is false for a device without turn on / turn off (always-on speakers such as Sonos; `power` then only follows its state, and the panel shows no switch); `canGroup` is true for Home Assistant speakers that report GROUPING (any two of them can be grouped with `media.join`, no shared source needed); `deviceClass` is Home Assistant's `device_class` (`"tv"`, `"speaker"`, ..., `""` unknown); the room's own `playerId` is the configured `ha` player on the same entity (`""` = none). The Crestron Home source sends `canPower` true, `canGroup` false and empty strings.
  A source's `playerId` links it to a native player below (e.g. the Plexamp source -> `plexamp-1`). `groupId` (v1.6) is `""` when the room is not in an audio group; rooms with the same non-empty `groupId` are one group
  (Home Assistant: `"g<leader id>"`; Crestron Home: `"s<source id>"`), so every delta stays self-contained and there is no separate groups list.
- thermostat (v1.3) `{id, name, roomId, currentTemp, setpoint, setpointHeat, setpointCool, mode, availableModes, units "F"|"C", step, online}`
  Temperatures are in `units`; `step` is the setpoint increment (F 1, C 0.5). A thermostat has EITHER one `setpoint` (heat or cool only, or a single target) OR a
  `setpointHeat`/`setpointCool` pair; the unused ones are `null`. `mode` and `availableModes` are lower case (`off`, `heat`, `cool`, `auto`, `heat_cool`, ...); `currentTemp` is null when unknown.
  The source keeps its own limits and the heat/cool deadband, so the value shown after a command can differ from the one sent.
  v1.20 adds `action` (what the equipment does now: `heating`, `cooling`, `drying`, `fan`, `preheating`, `defrosting`, `idle`, `off`; `""` when not reported), `humidity` (percent, or null), `fanMode`/`fanModes`, `presetMode`/`presetModes`,
  `swingMode`/`swingModes` (`""` and `[]` when the thermostat has none) and `minTemp`/`maxTemp` (setpoint limits, both or neither, else null).
- camera (v1.8) `{id, name, roomId, online, state "idle"|"recording"|"streaming"|"unavailable", stream, snapshotUrl, streamUrl}`
  From Home Assistant `camera.*` (e.g. UniFi Protect). `stream` is true when the entity supports streaming; `online` is false only for `unavailable`.
  `snapshotUrl` / `streamUrl` are host routes (`/api/camera/<id>/snapshot`, `/api/camera/<id>/mjpeg`), relative to the host origin; see Camera routes below.
- alarm (v1.8) `{id, name, roomId, online, state, codeFormat "number"|"text"|null, codeArmRequired, modes, changedBy}`
  From Home Assistant `alarm_control_panel.*` (e.g. Elk). `state` is one of `disarmed`, `armed_home`, `armed_away`, `armed_night`, `armed_vacation`,
  `armed_custom_bypass`, `arming`, `pending`, `disarming`, `triggered`, `unavailable` (HA `unknown` is reported as `unavailable`). `modes` lists what the panel can arm, in the order
  `away`, `home`, `night`, `vacation`, `custom_bypass`, from the HA `supported_features` bits (ARM_HOME 1, ARM_AWAY 2, ARM_NIGHT 4, ARM_CUSTOM_BYPASS 16, ARM_VACATION 32; TRIGGER 8 is ignored).
  `codeFormat` is HA's `code_format` (`null` = no code needed), `codeArmRequired` is HA's `code_arm_required` (default true), `changedBy` is HA's `changed_by` or `null`.
  The code typed by the user is never part of any message from the host.
- sensor (v1.8) `{id, name, roomId, online, class, on, entityId, changed}` (`entityId`, `changed` v1.10)
  From `binary_sensor.*` whose device class (state attribute `device_class`, else the entity registry `device_class` / `original_device_class`) is one of `door`, `window`, `garage_door`,
  `opening`, `motion`, `occupancy`, `presence`, `smoke`, `gas`, `carbon_monoxide`, `moisture`, `tamper`, `vibration`, `safety`, `sound`. `on` is true when HA says `on` (open, motion, alarm). `entityId` (v1.10) is the Home Assistant entity id (`binary_sensor.front_door`, `""` from a source without ids); floor plan openings may link to it (`sensorEntity`). `changed` (v1.10) is when the state last changed, epoch milliseconds from HA `last_changed` (0 = unknown). Both are additive: older panels ignore them, and a panel on an older host links by name.
- weather (v1.9) `{id, name, condition, temperature, unit, humidity, windSpeed, windUnit, pressure, pressureUnit, daily:[...], hourly:[...]}`
  From Home Assistant `weather.*` (e.g. Met.no); no `roomId`, no area needed; `ha.exclude` applies. `condition` is the HA state (`sunny`, `clear-night`, `partlycloudy`, `cloudy`, `rainy`, `pouring`, `snowy`,
  `snowy-rainy`, `fog`, `hail`, `lightning`, `lightning-rainy`, `windy`, `windy-variant`, `exceptional`, or `unavailable`/`unknown`). `unit` is the temperature unit exactly as HA reports it (`"°C"`, `"°F"`;
  the HA unit system when the entity has none); `windUnit` / `pressureUnit` likewise (`"km/h"`, `"hPa"`...). Any of `temperature`, `humidity`, `windSpeed`, `pressure` may be `null`; values are rounded to 0.1.
  `daily` (at most 7) items `{time (ISO string from HA), condition, high, low, precipitation, precipitationProbability}`; `hourly` (at most 24) items `{time, condition, temperature, precipitationProbability}`; fields HA does not give are `null`.
  The host subscribes to `weather/subscribe_forecast` (daily and hourly, when the entity's `supported_features` has bit 1 / 2) and keeps the latest forecast; `daily` and `hourly` travel as whole-array props,
  the current values as normal deltas. An entity without forecast support has empty arrays.
- player (a native media player the host controls directly) `{id, name, kind "plexamp"|"ha" (v1.7), online, state "playing"|"paused"|"stopped",
  title, artist, album, artUrl, appId (v1.12), appName (v1.12), durationMs, positionMs, positionAt (host epoch ms when positionMs was read), shuffle, repeat
  "off"|"one"|"all", canNext, canPrev, volume 0..1|null, sourceId (v1.16), sourceIcon (v1.16)}`
  The panel interpolates the progress bar from `positionMs` + (now - `positionAt`) while playing; the host only sends a
  position delta on seek, track change or every 10 s.
  `appId` and `appName` (v1.12) carry the active TV companion app package/id (e.g. `"com.netflix.ninja"`, `"org.jellyfin.androidtv"`) and clean display name (e.g. `"Netflix"`, `"Jellyfin"`) when a TV companion overlay is active; both are `""` otherwise.
  Companion transport (v1.14): while a TV overlay is active on an `ha` player, `player.transport` (`play`, `pause`, `playPause`, `stop`, `next`, `prev`, `seek`) goes to the companion `media_player.*` that is playing (Shield, Plex, Jellyfin, ...), and `canNext` / `canPrev` describe that companion. Volume and mute stay on the player's own entity; so does transport when no companion can take it.
  v1.15: `hasRemote` and `tvIdle` (both false unless an `ha` player has a TV companion, see Commands `player.tvKey` / `player.tvLaunch`).
  v1.24: `tvApps` `[{name, app}]`, the app shortcuts of the TV remote from `tv.apps` in players.json. Absent = the panel uses its own list; an empty array = no shortcuts.
  v1.24: `audio` `[{key, label, type "bool"|"number"|"select", value, min?, max?, step?, options?}]`, the sound settings of an `ha` speaker. Absent when there are none; a delta carries the whole array (`[]` when the last one went away).
  `min` / `max` / `step` come with `number`, `options` with `select`. Keys: `bass`, `treble`, `balance`, `sub_gain`, `surround_level`, `music_surround_level`, `speech_enhancement`, `speech_enhancement_level`, `loudness`, `night_sound`, `subwoofer_enabled`, `surround_enabled`, `crossfade`; a panel shows whatever it gets by `type` and `label`.
  The host finds them as the `number` / `switch` / `select` entities with the same `device_id` as the speaker in the HA entity registry (never by name) and offers only this list. A soundbar with both a speech switch and a speech level has both `speech_enhancement` and `speech_enhancement_level`.
  `sourceId` and `sourceIcon` (v1.16) are `""` unless the player is playing a line-in source (below); then `title` is the source's name (`"Turntable"`), `artist`, `album` and `artUrl` are `""`, there is no duration, and `canNext` / `canPrev` are false.
  `artUrl` is a host-served URL (never a Plex URL with a token): `/api/art/<playerId>/<hash>`, relative to the host origin. `hash` is 20 lowercase hex.
  `Cache-Control: public, max-age=86400`, 404 for anything unknown, no login. A panel that is not served from the host (dev mode, a locally loaded project) must prefix the host origin; the URL itself never contains a host.

### Commands (panel -> host), one JSON per send
| cmd | fields |
|---|---|
| `hello` | `{client:"<free string naming the panel type, e.g. \"web\">"}`; shown in `/status`, no other meaning |
| `alarm.arm` | v1.8. `id, mode "away"|"home"|"night"|"vacation"|"custom_bypass" (must be in the alarm's modes), code?` -> HA `alarm_control_panel.alarm_arm_<mode>` with `code` when given. Rejected when `security.allowArm` is false |
| `alarm.disarm` | v1.8. `id, code?` -> HA `alarm_control_panel.alarm_disarm`. Rejected when `security.allowDisarm` is false |
| `light.set` | `id, level 0..1` |
| `light.on` / `light.off` | `id` |
| `light.color` | `id` and exactly one of `kelvin` (within `kelvinMin`..`kelvinMax`, needs `"ct"`), `hs [0..360, 0..100]` (needs `"hs"`) or `effect` (one of `effects`) (v1.23) -> HA `light.turn_on` with `color_temp_kelvin`, `hs_color` or `effect`. HA switches the light on when it is off |
| `fan.power` | `id, on` (v1.17) -> HA `fan.turn_on` / `fan.turn_off` |
| `fan.speed` | `id, percentage 0..100` (v1.17), rounded to a whole number. 0 turns the fan off; above 0 needs `canSpeed` -> HA `fan.set_percentage` |
| `fan.preset` | `id, presetMode` (v1.17, one of the fan's `presetModes`) -> HA `fan.set_preset_mode` |
| `fan.oscillate` | `id, oscillating` (v1.17, only when `oscillating` is not null) -> HA `fan.oscillate` |
| `cover.open` | `id` (v1.19, needs `canOpen`) -> HA `cover.open_cover`. A guarded cover also needs `security.allowOpenAccess`, `confirm: true` and, when the host has an action PIN, `pin` |
| `cover.close` | `id` (v1.19, needs `canClose`) -> HA `cover.close_cover`. A guarded cover also needs `confirm: true` |
| `cover.stop` | `id` (v1.19, needs `canStop`) -> HA `cover.stop_cover`. Never needs confirmation or a PIN |
| `cover.position` | `id, position 0..100` (v1.19, needs `canPosition`) -> HA `cover.set_cover_position`. On a guarded cover, opening further follows the rules of `cover.open` and closing further those of `cover.close`; an unknown position counts as closed. Send it on release, not during a drag |
| `cover.tilt` | `id, tilt 0..100` (v1.19, needs `canTilt`) -> HA `cover.set_cover_tilt_position` |
| `fan.direction` | `id, direction "forward"|"reverse"` (v1.17, only when `direction` is not null) -> HA `fan.set_direction` |
| `lock.lock` | v1.18. `id, code?` -> HA `lock.lock`, with `code` when given |
| `lock.unlock` | v1.18. `id, confirm: true, code?, pin?` -> HA `lock.unlock`, with `code` when given. Rejected when `security.allowUnlock` is false, without `confirm: true`, or when an action PIN is set and `pin` is missing or wrong. `pin` stays on the host; neither `pin` nor `code` is logged or echoed. A panel must not show the new state before the `lock` delta arrives |
| `scene.recall` | `id, confirm?, pin?`. `confirm: true` is required for a scene with `confirm` (v1.21) and for `type` `"Unlock"`; the latter also needs `security.allowUnlock` and the action PIN when one is set. HA: `scene.turn_on`, `script.turn_on`, `button.press`, `input_button.press` |
| `group.run` | `action, scope, level?, confirm?` (v1.22), answered with `groupResult`. `scope` is `{"all":true}` or `{"roomIds":[...]}` (not empty). `action`: `lightsOff`, `lightsOn` (the whole house needs `confirm: true`), `lightsLevel` (`level` 0..1; whole house above 0 needs `confirm: true`), `shadesOpen` / `shadesClose` (never garage doors, gates or doors), `mediaOff` (rooms that are on, one call per audio group), `lockAll` (locks that are not locked or locking). There is no unlock-all. Offline devices are skipped |
| `media.power` | `id, on` |
| `media.source` | `id, sourceId` |
| `media.volume` | `id, volume 0..1` |
| `media.mute` | `id, muted` |
| `media.volumeStep` | `id, dir "up"|"down"` (v1.14). One volume step (Home Assistant `media_player.volume_up` / `volume_down`). Accepted when the room has `canVolume` or `canVolumeStep`. |
| `media.join` | `id, targetId` (v1.6). Joins media room `id` to the audio group of room `targetId`. Only for sources that have audio groups (Home Assistant `group_members`, or a source that maps inputs to players); otherwise an `error`. |
| `media.leave` | `id` (v1.6). Leaves the group. |
| `media.groupVolume` | `groupId, volume 0..1` (v1.6). Volume of a whole group. |
| `climate.setpoint` | `id, value` (number, in the thermostat's units), `which "heat"|"cool"` (required for a heat/cool pair; omit or `"single"` for a single setpoint) (v1.3) |
| `climate.mode` | `id, mode` (one of the thermostat's `availableModes`) (v1.3) |
| `climate.fanMode` / `climate.preset` / `climate.swing` | `id, mode` (one of the thermostat's `fanModes` / `presetModes` / `swingModes`) (v1.20). HA `climate.set_fan_mode` / `set_preset_mode` / `set_swing_mode`; an `error` for a source without them. |
| `player.transport` | `player, action "play"|"pause"|"playPause"|"stop"|"next"|"prev"|"seek"`, `positionMs` for seek (the panel sends it on release of the seek bar) |
| `player.tvKey` | v1.15. `player, key` (`DPAD_UP|DPAD_DOWN|DPAD_LEFT|DPAD_RIGHT|DPAD_CENTER|BACK|HOME|MEDIA_PLAY_PAUSE`, and since v1.24 `VOLUME_UP|VOLUME_DOWN|MUTE|POWER|MENU|INFO|CHANNEL_UP|CHANNEL_DOWN|CAPTIONS|MEDIA_REWIND|MEDIA_FAST_FORWARD`). `MUTE` mutes the sound (sent to Android as `VOLUME_MUTE`). Sent to the `remote.*` entity of the player's `tv.appEntities` (HA `remote.send_command`). `error` for another key or when the player has no remote. |
| `player.tvLaunch` | v1.15. `player, app` (package id such as `com.netflix.ninja`, or an https / market link). HA `remote.turn_on` with `activity`. |
| `player.audio` | v1.24. `player, key, value` (one of the player's `audio` settings; a boolean, a number within `min`..`max`, or one of `options`). HA `switch.turn_on` / `turn_off`, `number.set_value`, `select.select_option`. `error` for an unknown key or a bad value. |
| `player.mode` | `player, shuffle?, repeat?` |
| `player.browse` | `player, reqId, path ("" = root), start, count` |
| `player.search` | `player, reqId, query (1..100 chars, trimmed), count? (per section, default 12, max 50)` (v1.5). Free-text search in the player's music library (Plex `/hubs/search`). Answered with a `browse` message (`path` = `"search:<query>"`, `title` = `"Search: <query>"`, `start` 0, `total` = number of items) whose items are ordered by section: artists, albums, tracks, playlists (told apart by `kind`; artist/album/playlist items carry `path` and `itemKey`, tracks only `itemKey`). Art URLs go through the usual art route, the Plex token never leaves the host. An empty query or a missing token answers an `error` with the `reqId`. |
| | v1.7, kind `ha`: searches the linked Plex library (same result shape) when the player has one, else HA `media_player/search_media` when the entity supports it, else an `error` ("Search is not supported by <name>"). |
| `player.play` | `player, reqId, itemKey, shuffle?` (play a browse item: playlist, album, artist, station; `shuffle:true` starts the queue shuffled, v1.4. Plexamp ignores `player.mode shuffle` during playback, so shuffle is a play-time choice) |
| | v1.7, kind `ha` players (Home Assistant media_player, e.g. Sonos): `itemKey` is either an item of that player's own browse (opaque, `<kind>:~<token>`) or any Plexamp library item key (`album:ID`, `artist:ID`, `playlist:ID`, `track:ID`, `track:ID@album:ID`), which the host plays on that player as `media_player.play_media` with `media_content_type "music"` and `media_content_id "plex://<plexServerId>/<ratingKey>"` (a `track:ID@...` plays that one track). The panel browses the Plex library on the HA player itself (its browse root has a "Plex library" folder in the Plexamp path scheme) and plays on it. `queue:` keys are refused. |
| `player.playSource` | `player, sourceId` (v1.16). Plays a line-in source from `snapshot.sources` on a player of kind `ha` (Sonos only). `sourceId` must be a known source and `player` a known player, else an `error`; a source is never a player. |
| `player.volume` | `player, volume 0..1` (the player's own volume; only for players that report one, v1.1) |
| `floorplan.get` | `reqId?` (answer: the `floorplan` message with the current `rev`) |
| `floorplan.save` | `json` (the whole floorplan.json as a string), `reqId`. Validated (<= 256 KB, `version` 1, floors/rooms/devices/openings shape, known `kind`s, numeric x/y, `svg` must be `floorplans/<name>.svg`, optional floor `level` a whole number from -9 to 99 and `short` 1 to 3 characters), written atomically (temp file, then replace; the previous file stays as `floorplan.json.bak`), then the `floorplan` message goes to every panel. A rejected save answers an `error` with the `reqId` to the sender only and changes nothing. |
| `floorplan.svg.save` | `name` (`[A-Za-z0-9_-]{1,48}.svg`, not `floorplan.svg`), `svg` (<= 512 KB). Sanitised with an allow-list (no script, foreignObject, image, a, animate, style elements; no `on*` attributes; hrefs and `url()` only to `#fragment`; no DOCTYPE/entities; foreign namespaces dropped), written atomically, then the `floorplan` message. |

Every command may carry `reqId`; the host answers failures with an `error` message carrying it. Success shows up as deltas.

Validation the host applies before it talks to the source (a violation is an `error`): `id` is a whole number naming a known entity of the right kind; `level` and `volume` are numbers from 0 to 1; `fan.*` commands need a source with fans (Home Assistant) and follow the rules in the command table; `climate.setpoint` `value` is a number from the thermostat's `minTemp` to its `maxTemp` (-50 to 150 when it reports none) and `which` is `single`, `heat` or `cool`; `climate.mode` is one of the thermostat's `availableModes`; an alarm `code` is a string or number of at most 32 characters; `media.source` needs a `sourceId` the room has; `media.join`, `media.leave` and `media.groupVolume` need a source with audio groups (Home Assistant). A command that is not valid JSON, or has no `cmd`, is rejected.

### Floor plan files (v1.2)
The floor plan folder (config `floorplansDir`) holds `floorplan.json`, the SVGs and `rev.txt`. It is seeded from the sample embedded in the host when `floorplan.json` is missing. Route (anonymous, GET only):
`/api/floorplans/<name>` with **no file extension in the URL**: `floorplan` is floorplan.json (`application/json`), any other name of 1 to 48 letters, digits, `_` or `-` (starting with a letter or digit) is `<name>.svg`
(`image/svg+xml`); everything else is 404. `?rev=N` busts caches.

### Camera routes (v1.8)
- `GET /api/camera/<id>/snapshot`: one image (HA `/api/camera_proxy/<entity_id>`, the host adds the bearer token). `Cache-Control: no-store`.
- `GET /api/camera/<id>/mjpeg`: passthrough of HA `/api/camera_proxy_stream/<entity_id>` (`multipart/x-mixed-replace`), until the client disconnects or the host stops. At most 4 streams at a time, then 503. `Cache-Control: no-store`.
- 404 for an unknown id, a non-camera id, or a source without cameras (Crestron); 502 when Home Assistant cannot deliver. No login, like the rest of the host: see docs/SECURITY.md.
- Alarm failures (wrong code, unsupported mode, `allowArm`/`allowDisarm` false, Home Assistant down) come back as `error` with the `reqId` of the command and Home Assistant's own message. The code is never logged, stored, echoed or broadcast.

## Change log
- v1: first version.
- v1.1: art route `/api/art/<playerId>/<hash>`; player deltas carry no `seq` and do not advance the panel seq; browse/error messages from players are broadcast; media `sources[].playerId`.
- v1.2: floor plans persisted on the host. New messages `floorplan` and snapshot field `floorplanRev`; new commands `floorplan.get`, `floorplan.save`, `floorplan.svg.save`; uplink framing for long commands; floor plan route (no extension in the URL).
- v1.3: thermostats. Snapshot field `thermostats`, delta kind `thermostat`, commands `climate.setpoint` and `climate.mode`.
- v1.4: `player.play` carries `shuffle`. All display names and titles are cleaned by the host: invisible/format characters (soft hyphen, U+200B-U+200F, U+202A-E, U+2060, BOM) and control characters removed, trimmed.
- v1.5: `player.search` (see the command table).
- v1.6: audio groups. Media rooms carry `groupId`; new commands `media.join`, `media.leave`, `media.groupVolume`.
- v1.7: Home Assistant media players. Player `kind` may be `"ha"` (additive; panels ignore the kind). State comes from HA state_changed (no polling), art through the usual art route (HA url, token and Plex thumbnail tokens never reach the panel). `player.browse` on an HA player: paths are opaque (`""` = what HA offers for that entity, `c:<token>` = an HA node, `plex-library` and the Plexamp paths = the linked Plex library); browse items carry `itemKey` of the form `<kind>:~<token>` (kind album/artist/playlist/track/item). `player.play` and `player.search` extended for kind `ha` (see the command table). players.json gains `kind:"ha"` entries and an object form with `haAutoPlayers` (docs/MEDIA-HA.md).
- v1.8: Security tab. Snapshot fields `cameras`, `alarms`, `sensors`; delta kinds `camera`, `alarm`, `sensor`; commands `alarm.arm` and `alarm.disarm`; host routes `/api/camera/<id>/snapshot` and `/mjpeg`; host config `security.allowArm` / `security.allowDisarm`. Details: docs/SECURITY-CONTRACT.md.
- v1.9: weather. Snapshot field `weather` (always present, may be empty), delta kind `weather`; no new commands. Panel layouts for phones and foldables are panel-only changes.
- v1.10: security sensors carry `entityId` and `changed` (additive props, also sent as deltas). `floorplan.json` gains optional `openings[]` (doors and windows, see docs/FLOORPLAN.md); `floorplan.save` validates it. No new commands.
- Later (no wire change): `hello.client` is a free string.
- Later (document format only, no wire change): `floorplan.json` floors may carry optional `level` (integer -9 to 99, 0 = ground) and `short` (1 to 3 characters); `floorplan.save` validates them. The panel links `#/home?floor=<id>` to a floor. See docs/FLOORPLAN.md.
- v1.11: server-wide panel defaults. Optional snapshot field `panelDefaults` (`{"style":"glass"|"studio","theme":"dark"|"light"}`) and broadcast message `{"v":1,"type":"panelDefaults","style":"...","theme":"..."}` when updated live via the admin API. Additive; older panels ignore both. No new commands.
- v1.12: TV companion now-playing fields on `player`: `appId` and `appName` (both `""` when no TV companion app/media overlay is active; sent in snapshots and `player` deltas). Additive; older panels ignore both. No new commands.
- v1.13: first-run host state and Rooms-first default. Optional snapshot field `hostState` (`{"configured":bool,"adminEnabled":bool,"isSamplePlan":bool}`) and broadcast message `{"v":1,"type":"hostState",...}`; optional `homeMode` (`"plan"` or `"rooms"`) on `panelDefaults` (in `snapshot` and `panelDefaults` broadcasts). Additive; older panels ignore both. No new commands.
- v1.14: AV rooms. Additive `media` props `deviceClass`, `canPower`, `canGroup`, `canVolumeStep`, `playerId`; `volumeControl` may now be `"relative"`; new command `media.volumeStep`; companion transport routing for TV overlays. Older panels ignore the new props; on a `relative` room they show a slider that the host rejects.
- v1.15: Shield remote and idle TV. Additive `player` props `hasRemote` (an Android TV `remote.*` entity in the player's `tv.appEntities` is reachable) and `tvIdle` (the TV's foreground app is a screensaver or the launcher: nothing is watched; `state` is then `stopped`). New commands `player.tvKey` (`player`, `key` one of `DPAD_UP`, `DPAD_DOWN`, `DPAD_LEFT`, `DPAD_RIGHT`, `DPAD_CENTER`, `BACK`, `HOME`, `MEDIA_PLAY_PAUSE` -> HA `remote.send_command`) and `player.tvLaunch` (`player`, `app` a package id, turned into `market://launch?id=<package>`, or an http(s) / market / plex link -> HA `remote.turn_on` with `activity`). Anything else answers an `error`. A paused Cast session no longer overrides the foreground app when the Shield reports a different one. Older panels ignore the new props.
- v1.16: line-in sources. Additive: snapshot `sources` `[{id, name, kind "lineIn", icon}]` (a Sonos Port or Connect with a turntable on its line-in, declared in players.json with `kind: "sonosLineIn"`; it is NOT in `players` and has no media room); `player` props `sourceId`, `sourceIcon`; command `player.playSource {player, sourceId}`; browse items may have `kind: "source"` (with `icon` and `itemKey: "source:<id>"`, playable with `player.play`) at the top of a Sonos player's root. The host plays a source on speaker S as `media_player.play_media` `{media_content_type: "music", media_content_id: "x-rincon-stream:<RINCON uid of the Port>"}` (uid = `unique_id` of the Port's entity in the registry), else joins S to the Port and selects "Line-in" on the Port. Older panels ignore all of it.
- v1.17: fans. Additive: snapshot field `fans` (always present, may be empty), delta kind `fan`; `light` prop `dimmable`; commands `fan.power`, `fan.speed`, `fan.preset`, `fan.oscillate`, `fan.direction`. `floorplan.json` devices may have `kind` `fan` and an optional `light` (docs/FLOORPLAN.md). Older panels ignore the new data.
- v1.18: door locks. Additive: snapshot field `locks` (always present, may be empty), delta kind `lock`; commands `lock.lock` and `lock.unlock`; host config `security.allowUnlock` (default false) and an optional action PIN. Older panels ignore the new data.
- v1.19: covers. Additive: snapshot field `covers` (always present, may be empty), delta kind `cover`; commands `cover.open`, `cover.close`, `cover.stop`, `cover.position`, `cover.tilt`. `floorplan.json` openings may name a `cover` / `coverEntity`, and `shade` and `lock` devices are matched (docs/FLOORPLAN.md). Older panels ignore the new data.
- v1.20: complete climate. Additive `thermostat` props `action`, `humidity`, `fanMode`, `fanModes`, `presetMode`, `presetModes`, `swingMode`, `swingModes`, `minTemp`, `maxTemp`; commands `climate.fanMode`, `climate.preset`, `climate.swing`; `climate.setpoint` is now limited to `minTemp`..`maxTemp` when known. Older panels ignore the new props.
- v1.21: scripts and buttons as quick actions. Additive `scene` props `confirm` and `running`; `type` of Home Assistant scenes is now `"scene"`, with `"script"` and `"button"` for the entities chosen in `ha.actions`; `scene.recall` takes `confirm` and `pin`. Older panels show the actions as scenes, and get an `error` for the ones that need confirmation.
- v1.22: group actions. New command `group.run` and message `groupResult` (whole house or a list of rooms). Works with every source; shades and locks need a source that has them, else `error`.
- v1.23: light colour. Additive `light` props `colorModes`, `kelvin`, `kelvinMin`, `kelvinMax`, `hs`, `effect`, `effects`; new command `light.color`. Older panels ignore the new props; a source without colour answers `light.color` with an `error`.
- v1.24: full TV remote, app shortcuts and speaker sound settings. Additive `player` props `tvApps` and `audio`; new command `player.audio`; eleven more keys for `player.tvKey`. Older panels ignore the new props; an older host answers the new keys with an `error`.
