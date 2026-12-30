# Floorboard Host

Reference for running and configuring the host process: configuration, data folder, command line, routes, Home Assistant mapping, Docker and Unraid. For people who install and operate Floorboard.

`src/Floorboard.Host` is one .NET 8 process (published as a Docker image) that serves everything on one port (default 8095). It gets the state of the house from a **source**: Home Assistant (default) or, optionally, Crestron Home (last section). Media players (Home Assistant `media_player`s such as Sonos or WiiM, and Plexamp) and line-in sources (`kind: "sonosLineIn"`, a turntable on a Sonos Port) are configured separately in `players.json`: [MEDIA-HA.md](MEDIA-HA.md), [MEDIA-PLEXAMP.md](MEDIA-PLEXAMP.md).

## Routes

| Method and path | Auth | What |
|---|---|---|
| WebSocket upgrade on any path (the panel uses `/ws`) | none | the state bus: [STATE-BUS.md](STATE-BUS.md) |
| `GET /`, any file of the built panel | none | static files from the www folder (`/app/www` in the image). `index.html` is `no-cache, no-store`, other files `public, max-age=3600`. A path without a file extension that matches no file returns `index.html`; a missing file with an extension is 404; a path containing `..` is 400 |
| `GET /healthz` | none | plain text `ok` |
| `GET /status` | none | plain text, see [Status](#status) |
| `GET /api/floorplans/floorplan`, `GET /api/floorplans/<name>` | none | `floorplan.json` and the SVGs of the floor plan folder, no file extension in the URL: [FLOORPLAN.md](FLOORPLAN.md#where-the-plan-lives) |
| `GET /api/camera/<id>/snapshot`, `GET /api/camera/<id>/mjpeg` | none | camera picture and live stream through the host (404 unknown, 502 Home Assistant failed, 503 more than 4 streams): [SECURITY.md](SECURITY.md) |
| `GET /api/art/<player>/<hash>` | none | cover art through the player hub (`public, max-age=86400`, 404 when unknown) |
| `GET /admin` (redirects to `/admin/`), `/admin/...` | page: none; API: session | the admin web page |
| `/api/admin/*` | session cookie and `X-Floorboard-Admin: 1` | the admin JSON API: [ADMIN.md](ADMIN.md). `/admin` and `/api/admin` answer 404 when `admin.enabled` is `false` |

Any other method than GET or HEAD on a non-admin path is answered with 405. The host has no TLS: use a reverse proxy for https.

## Command line and environment

| Setting | Meaning |
|---|---|
| `--data <dir>`, env `FLOORBOARD_DATA` | data folder (default `/data`; the image sets `FLOORBOARD_DATA=/data`) |
| `--www <dir>`, env `FLOORBOARD_WWW` | folder with the built panel (default `/app/www`; the image sets it) |
| `--port <n>` | listen port, overrides `port` in `config.json` (there is no environment variable for the port) |
| `healthcheck` (first argument) | prints nothing, exits 0 when `http://127.0.0.1:<port>/healthz` answers `ok`, else 1. The image `HEALTHCHECK` runs it because the runtime image has no curl |
| env `FLOORBOARD_BUILD` | build id appended to the version in `/status` (`0.1.0+main.42`). Set by the image build from CI; empty for a local build |
| env `TZ` | time zone for log lines (the image defaults to `UTC`) |
| env `DOTNET_EnableDiagnostics` | set to `0` by the image; nothing to change |
| env named by `tokenEnv` in `players.json` | the Plex token for that player, see [MEDIA-PLEXAMP.md](MEDIA-PLEXAMP.md) |

Exit codes: `0` after SIGTERM or Ctrl+C (clean shutdown), `2` when `config.json` cannot be read, `75` after **Restart** in the admin page.

On Windows the host falls back to `http://localhost:<port>/` when the wildcard prefix needs administrator rights (local testing: `dotnet run --project src/Floorboard.Host -- --data C:\temp\fb --www panel\dist`).

## Data folder

`/data` in the container (see above):

```
config.json            created with defaults on first start
players.json           optional, see samples/players.example.json
floorplans/            seeded from the embedded sample when floorplan.json is missing
  floorplan.json       the plan (floorplan.json.bak is the previous version)
  <name>.svg           one SVG per floor
  rev.txt              revision number, grows by 1 per save
secrets/ha-token       Home Assistant long-lived access token (one line)
secrets/plex-token     Plex token (one line), only for the Plex library, browse and art
secrets/admin.json     salted password hash of the admin page (created by the first visit to /admin)
secrets/crestron.json  {"user":"...","password":"..."}  only for source "crestron"
```

The admin page keeps the previous `config.json` and `players.json` as `.bak` files when it saves, and can restore them ([ADMIN.md](ADMIN.md#backups)). Secrets are only read from files, kept in memory and never logged. Keep `secrets/` out of backups you share and out of version control (`.gitignore` and `.dockerignore` already do).

## config.json

```json
{ "port": 8095, "source": "ha",
  "ha": { "url": "http://homeassistant.local:8123", "tokenFile": "/data/secrets/ha-token", "exclude": ["climate.home_assistant_*"] },
  "security": { "allowArm": true, "allowDisarm": true },
  "admin": { "enabled": true, "setupCompleted": false },
  "panel": { "style": "glass", "theme": "dark", "homeMode": "plan" },
  "crestron": { "host": "", "credentialsFile": "/data/secrets/crestron.json" },
  "playersFile": "/data/players.json", "floorplansDir": "/data/floorplans", "plexTokenFile": "/data/secrets/plex-token" }
```

A missing file is created with the defaults on first start; missing keys keep their defaults. A sample is in `samples/config.example.json`. Changes saved through `/admin` (Home Assistant settings, `ha.exclude`, secrets, speakers, alarm permissions, and `panel.*` defaults) reload live in-process with no container restart required; manually editing `port`, `admin.enabled`, or file paths in `config.json` still requires a restart.

| Key | Default | Meaning |
|---|---|---|
| `port` | `8095` | listen port (also `--port`) |
| `source` | `"ha"` | `"ha"` or `"crestron"` (any case). A missing token or credentials, or an unknown value, leaves the server running with an empty model and says why in `/status` |
| `ha.url` | `http://homeassistant.local:8123` | Home Assistant base URL (`http://` or `https://`; the WebSocket address is derived from it) |
| `ha.tokenFile` | `<data>/secrets/ha-token` | file holding a long-lived access token |
| `ha.exclude` | `[]` | entity id patterns to leave out, `*` is a wildcard, case-insensitive: `light.test_*`, `camera.*_low`. Applies to every entity the host maps (lights, climate, cameras, sensors, weather...) |
| `ha.actions` | `[]` | patterns of the `script.*`, `button.*` and `input_button.*` entities to show as quick actions next to the scenes. Without it none show. Config and diagnostic entities never do |
| `ha.switches` | `[]` | patterns of the `switch.*` and `input_boolean.*` entities to show as switches: `switch.*_outlet`. Without it none show. Config and diagnostic entities never do, and a switch that is shown as a light stays a light |
| `ha.lightSwitches` | absent | exact ids of the `switch.*` entities to show as on/off lights. Absent: those whose id or name contains "light" or "bulb". An empty list: none |
| `ha.confirmActions` | `[]` | patterns of scenes, scripts and buttons that ask for a second tap |
| `ha.switches` | `[]` | patterns of the `switch.*` and `input_boolean.*` entities to show as switches. Without it none show |
| `ha.lightSwitches` | not set | exact ids (no wildcards) of the `switch.*` entities to show as lights. Not set: those with "light" or "bulb" in their id or name. `[]`: none |
| `security.allowArm`, `security.allowDisarm` | `true` | when `false` the host refuses `alarm.arm` / `alarm.disarm` from the panel ([SECURITY.md](SECURITY.md)) |
| `security.allowUnlock` | `false` | when `true` the panel may unlock doors (`lock.unlock`), after a confirmation and the action PIN when one is set. Locking is always allowed |
| `admin.enabled` | `true` | `false` removes `/admin` and `/api/admin` ([ADMIN.md](ADMIN.md)) |
| `admin.setupCompleted` | `false` | set to `true` when finishing the guided Setup Wizard (`POST /api/admin/setup/complete`); suppresses automatic launch of `#/setup` on subsequent admin visits |
| `panel.style` | `"glass"` | default visual style for panels: `"glass"` or `"studio"` (case-insensitive; unknown values keep `"glass"`). Applies live when changed in `/admin` |
| `panel.theme` | `"dark"` | default color mode for panels: `"dark"` or `"light"` (case-insensitive; unknown values keep `"dark"`). Applies live when changed in `/admin` |
| `panel.homeMode` | `"plan"` | default home view for panels: `"plan"` (floor plan on tablets/foldables) or `"rooms"` (Rooms list across tablets, foldables, and phones unless locally overridden). Applies live when changed in `/admin` |
| `crestron.host`, `crestron.credentialsFile` | `""`, `<data>/secrets/crestron.json` | only for source `crestron`; `host` is required then |
| `playersFile`, `floorplansDir`, `plexTokenFile` | `<data>/players.json`, `<data>/floorplans`, `<data>/secrets/plex-token` | file locations. The admin page shows them but does not change them |

Home Assistant is also used for Home Assistant speakers (`kind: "ha"` in `players.json`) when the token file exists, even with source `crestron`.

### TV app shortcuts (`players.json`)
A `kind: "ha"` player with a `tv` block may list the app shortcuts of its remote:

```json
"tv": { "appEntities": ["remote.living_room_shield"],
        "apps": [ { "name": "YouTube", "app": "com.google.android.youtube.tv" }, { "name": "Radio", "app": "com.example.radio" } ] }
```

`app` is an Android package id, or an `http(s)://`, `market://`, `plex://` or `vnd.youtube://` link. Without `apps` the panel shows its own list (YouTube, Netflix, Plex, Jellyfin, Disney+, Prime Video); `"apps": []` shows none. The admin page keeps the list when it saves and accepts up to 32 entries with names of up to 40 characters. The other keys of `tv` are in [MEDIA-HA.md](MEDIA-HA.md).

## Status

`GET /status` is plain text for people and scripts:

```
Floorboard Host 0.1.0+main.42 (core 0.6.0) uptime 1.02:03:04
source: ha
source health: HA UP, http://homeassistant.local:8123
model: rooms 8, lights 31, scenes 4, media rooms 5, thermostats 2, cameras 3, alarms 1, sensors 14, seq 120
state bus: clients 2, messages 340, frames 351, commands 12 (0 rejected), ws#1@192.0.2.20:51000 (web, hellos 1)
players: 2 configured (plexamp-1, sonos-living), art served 18
floorplans: rev 3, files floorplan.json,ground.svg, saves 2, rejected 0
```

The first line is `Floorboard Host <version>[+<build>]`. The build is `<branch or tag>.<CI run number>` (for example `main.42`, or `v1.0.0.57` for a release tag) and is missing in a local build. Apps and update checks use this line ([AGENTS.md](../AGENTS.md#updating-an-existing-install)).

## Home Assistant setup

1. In Home Assistant open your profile (bottom left), Security, Long-lived access tokens, Create token. Save it as `secrets/ha-token` in the data folder (one line, no quotes), or paste it in the admin page.
2. Set `ha.url` in `config.json` to the address the host can reach (for Docker on the same machine use the LAN address, not `localhost`).
3. **Rooms are Home Assistant areas.** Give every light, fan, scene, media player and climate entity an area (directly or through its device). See the mapping rules below.
4. Use `ha.exclude` for entities you do not want on the panel.
5. Media players: add them in `players.json` (`kind: "ha"`) or let `haAutoPlayers` pick all Sonos / LinkPlay players, see [MEDIA-HA.md](MEDIA-HA.md).

### How Home Assistant is mapped

The host reads states and the area, device and entity registries over the WebSocket API, keeps them up to date from `state_changed` and registry events (a registry change triggers a full re-read after 2 s), and reconnects with a back-off from 1 s up to 30 s.

| Home Assistant | Floorboard | Rule |
|---|---|---|
| `light.*` | light | level = `brightness` / 255, 1 when on without brightness; `dimmable` is `false` when `supported_color_modes` is only `["onoff"]` |
| `switch.*` | light (on/off only) | only when the entity id or friendly name contains `light` or `bulb` (`dimmable: false`). Never when the id ends in `_led`, the name ends in ` led`, or the id or name contains `motion` or `cam` |
| `fan.*` | fan | power, speed (`percentage` / `percentage_step`), optional preset modes, oscillation and direction; auto-links `lightId` to a mapped `light.*` on the same Home Assistant device |
| `lock.*` | lock | state, lock and (only with `security.allowUnlock`) unlock, code format, who changed it, battery from `battery_level` or a battery sensor on the same device |
| `cover.*` | cover | open, close, stop, position and tilt as the entity supports them. Garage doors, gates and doors (device class) ask for confirmation, and open only when `security.allowOpenAccess` is on |
| `scene.*` | scene | recalled with `scene.turn_on`. Shown as active while its devices are as the scene sets them, for scenes made in the scene editor: see below |
| `script.*`, `button.*`, `input_button.*` | scene | only those matched by `ha.actions`; started with `script.turn_on`, pressed with `button.press` / `input_button.press`. A running script shows a spinner |
| `switch.*`, `input_boolean.*` | switch | only those matched by `ha.switches`; a light-like `switch.*` is a light instead |
| `climate.*` | thermostat | a heat/cool pair when `target_temp_low` and `target_temp_high` exist, else one setpoint. Units come from the Home Assistant unit system; step from `target_temp_step`, else 1 (F) or 0.5 (C). Also `hvac_action`, `current_humidity` (0 % counts as unknown), fan / preset / swing modes (names without a letter or digit are dropped) and `min_temp` / `max_temp` |
| `media_player.*` | media room | **skipped when it has no area.** Volume needs VOLUME_SET, mute needs VOLUME_MUTE, sources need SELECT_SOURCE and a `source_list`; `group_members` with two or more members form an audio group |
| `camera.*` | camera | the name loses a trailing stream channel such as "High resolution channel" (UniFi Protect) |
| `alarm_control_panel.*` | alarm | [SECURITY-CONTRACT.md](SECURITY-CONTRACT.md) |
| `binary_sensor.*` with a security device class | sensor | door, window, garage_door, opening, motion, occupancy, presence, smoke, gas, carbon_monoxide, moisture, tamper, vibration, safety, sound. Class from the state's `device_class`, else the registry |
| `weather.*` | weather | no area needed; daily (7) and hourly (24) forecast ([STATE-BUS.md](STATE-BUS.md)) |
| everything else | not shown | |

- Entities that are disabled or hidden in the entity registry, or that match `ha.exclude`, are skipped.
- **Names**: the entity registry name if one is set, else the friendly name, else the entity id. Floor plan rooms and devices link to these names ([FLOORPLAN.md](FLOORPLAN.md)).
- **Rooms**: the area of the entity, else the area of its device. Only areas that hold at least one mapped entity become rooms. Lights, scenes, thermostats, cameras, alarms and sensors without an area are put in a room called **Unassigned**.
- **Active scenes**: Home Assistant does not say whether a scene is active, so the host reads what each scene sets (`GET /api/config/scene/config/<id>`) and compares it with the current states ([tolerances](STATE-BUS.md)). This needs a token of an **administrator**; without one the log says so once and no scene shows as active. Scenes written in YAML without an `id` or made by an integration are never active; they still show when they last ran. The contents are read on connect and after a registry change, so after editing an existing scene it can take a reconnect (or a host restart) until the new contents count.
- Ids are hashes of the entity or area id, so they survive restarts.

## Docker

Build and run from the repository root (the build context is the repository; the panel is built inside the image):

```
docker build -t floorboard .
docker run -d --name floorboard --restart unless-stopped -p 8095:8095 -e TZ=Europe/London -v ./data:/data floorboard
```

`docker-compose.yml` in the repository root runs the published image (and has a commented `build: .` line for a local build). The image is `node:22` (panel build), `dotnet/sdk:8.0` (publish), `dotnet/runtime:8.0` (run), for amd64 and arm64. Open `http://<host>:8095/` in a browser on the panel device. Update with `docker compose pull && docker compose up -d`; the `data/` folder is kept. How releases and image tags are built: [DEVELOPMENT.md](DEVELOPMENT.md#ci-and-releases).

## Unraid

**Recommended: the published image.** Every push to `main` builds and publishes `ghcr.io/dumpdog/floorboard:latest` (amd64 and arm64) after the tests pass. Install the template `deploy/unraid/my-Floorboard.xml` (copy it to `/boot/config/plugins/dockerMan/templates-user/`, then Docker, Add Container, Template "Floorboard"). It has three settings: the port (8095), the data path (`/mnt/user/appdata/floorboard` mapped to `/data`) and `TZ`. Unraid's **Check for updates** then shows when a new image is out, and **Apply update** pulls it and recreates the container. Everything in `/data` (config, secrets, floor plans, players) is kept. `/status` shows the build (`Floorboard Host 0.1.0+main.42`), so you can see which one is running.

**For unreleased changes:** `deploy/deploy-unraid.ps1` builds the image on the Unraid server over SSH and (re)starts the container:

```
powershell -File deploy\deploy-unraid.ps1 -Ssh root@unraid.local -Url http://unraid.local:8095 [-Tz Europe/London] [-AppData /mnt/user/appdata/floorboard] [-SkipTests]
```

| Parameter | Meaning |
|---|---|
| `-Ssh` (required) | SSH target, for example `root@unraid.local` |
| `-Url` (required) | address of the panel, used for the final health check |
| `-Tz` | time zone, default `UTC` |
| `-AppData` | data folder on the server, default `/mnt/user/appdata/floorboard` |
| `-SkipTests` | skip `dotnet test` and `npx vitest run` before building |

It touches only the `floorboard` image, the `Floorboard` container, `<AppData>/build` (rewritten each time) and the Docker template `/boot/config/plugins/dockerMan/templates-user/my-Floorboard.xml` (backed up first; the template source is `deploy/unraid/my-Floorboard.xml`). The build context is an allow-list, and the script refuses to ship if a secret-looking path ends up in it.

## Logs and checks

```
docker logs --tail 100 floorboard
curl http://<host>:8095/status
curl http://<host>:8095/healthz
```

The admin page shows the same log (Logs tab). Known secret values are replaced by `<secret>` before a line is printed.

## Optional source: Crestron Home

Instead of Home Assistant the host can read a Crestron Home system. This is a secondary feature, kept in its own project (`src/Floorboard.Sources.CrestronHome`, nothing in `Floorboard.Core` depends on it; `src/Floorboard.Host/CrestronWiring.cs` connects it). Set `"source": "crestron"`, `crestron.host` to the controller's address and put the setup user's login in `secrets/crestron.json` (`{"user":"...","password":"..."}`), or enter them in the admin page (Home Assistant tab). Rooms, lights, scenes and media rooms come from the controller's REST API, light changes arrive over its event socket, and thermostats are read from driver tiles that use the standard thermostat control. There are no cameras, alarms, sensors or weather with this source: the Security tab is empty and the camera routes answer 404.

Media room sources can be linked to players: add `"crestronSourceId": <id>` to a player in `players.json`, or let the host match the first source whose name contains the player's name (for Plexamp players also the word "plexamp"). Home Assistant may still be used for media players at the same time (`ha.url` and the token).
