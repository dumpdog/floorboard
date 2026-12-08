# Floorboard Host

`src/Floorboard.Host` is one .NET 8 process (published as a Docker image) that serves, on one port (default 8095):

| Path | What |
|---|---|
| `/` and the app files | the built Svelte panel (`/app/www` in the image). `index.html` is never cached. |
| WebSocket upgrade on any path | the state bus (docs/STATE-BUS.md) |
| `/api/floorplans/<name>` | floor plans from the data folder |
| `/api/art/<player>/<hash>` | album art through the player hub |
| `GET /status` | plain text: version, uptime, source, source health, model counts, bus clients, players, floor plan rev |
| `GET /healthz` | `200 ok` |
| `/admin`, `/api/admin/*` | the admin web GUI and its JSON API (password protected, can be disabled): docs/ADMIN.md |

The host gets the state of the house from a **source**: Home Assistant (default) or, optionally, Crestron Home (see the last section). Media players (Home Assistant `media_player`s such as Sonos
or WiiM, and Plexamp) are configured separately in `players.json`: docs/MEDIA-HA.md, docs/MEDIA-PLEXAMP.md.

## Data folder

`/data` in the container (env `FLOORBOARD_DATA` or `--data <dir>`):

```
config.json            created with defaults on first start
players.json          optional, see samples/players.example.json
floorplans/            seeded from the embedded sample when floorplan.json is missing
secrets/ha-token       Home Assistant long-lived access token (one line)
secrets/plex-token     Plex token (one line), only for Plex library, browse and art
secrets/admin.json     salted password hash of the admin GUI (created by the first visit to /admin)
secrets/crestron.json  {"user":"...","password":"..."}  only for source "crestron"
```

Secrets are only read from files, kept in memory and never logged. Keep `secrets/` out of backups you share and out of version control (`.gitignore` and `.dockerignore` already do).

## config.json

```json
{ "port": 8095, "source": "ha",
  "ha": { "url": "http://homeassistant.local:8123", "tokenFile": "/data/secrets/ha-token", "exclude": ["climate.home_assistant_*"] },
  "security": { "allowArm": true, "allowDisarm": true },
  "crestron": { "host": "", "credentialsFile": "/data/secrets/crestron.json" },
  "playersFile": "/data/players.json", "floorplansDir": "/data/floorplans", "plexTokenFile": "/data/secrets/plex-token" }
```

| Key | Meaning |
|---|---|
| `port` | listen port (also `--port`) |
| `source` | `"ha"` or `"crestron"`. A missing token/credentials or an unknown value leaves the server running with an empty model and says why in `/status` |
| `ha.url` | Home Assistant base URL (`http://` or `https://`; the websocket is derived from it) |
| `ha.tokenFile` | file holding a long-lived access token |
| `ha.exclude` | entity id globs to leave out (`*` wildcard), e.g. `light.test_*`, `climate.home_assistant_*` |
| `security.allowArm`, `security.allowDisarm` | default `true`. When `false` the host refuses `alarm.arm` / `alarm.disarm` from the panel (see docs/SECURITY.md) |
| `crestron.host`, `crestron.credentialsFile` | only for source `crestron`; `host` is required then |
| `admin.enabled` | default `true`. `false` removes `/admin` and `/api/admin` (both answer 404). See docs/ADMIN.md |
| `playersFile`, `floorplansDir`, `plexTokenFile` | paths inside the data folder |

Other settings: `FLOORBOARD_WWW` (default `/app/www`) and `--www`, `TZ`. SIGTERM shuts down cleanly. A sample is in `samples/config.example.json`.
On Windows the host falls back to `http://localhost:<port>/` when the wildcard prefix needs admin (local testing:
`dotnet run --project src/Floorboard.Host -- --data C:\temp\hp --www panel\dist`).

## Home Assistant setup

1. In Home Assistant open your profile (bottom left) > Security > Long-lived access tokens > Create token. Save it as `secrets/ha-token` in the data folder (one line, no quotes).
2. Set `ha.url` in `config.json` to the address the host can reach (for Docker on the same machine use the LAN address, not `localhost`).
3. **Rooms are Home Assistant areas.** Assign every light, scene, media player and climate entity to an area (directly or through its device). Entities without an area are not shown.
4. What is shown: `light.*` (and `switch.*` entities that act as lights), `scene.*`, `media_player.*` as media rooms, `climate.*` as thermostats. Hidden and disabled entities are skipped.
   Names come from the entity registry name, else the friendly name. Floor plan rooms and devices link to these names (docs/FLOORPLAN.md).
   The Security tab adds `camera.*`, `alarm_control_panel.*` and `binary_sensor.*` with a security device class (door, window, motion, smoke...); see docs/SECURITY.md.
5. Use `ha.exclude` for entities you do not want on the panel.
6. Media players: add them in `players.json` (`kind: "ha"`) or let `haAutoPlayers` pick all Sonos / LinkPlay players, see docs/MEDIA-HA.md.

## Docker

Build and run from the repository root (the build context is this folder; the panel is built inside the image):

```
docker build -t floorboard .
docker run -d --name floorboard --restart unless-stopped -p 8095:8095 -e TZ=Europe/London -v ./data:/data floorboard
```

`docker-compose.yml` in the repository root does the same. The image is `node 22` (panel build), `dotnet/sdk:8.0` (publish), `dotnet/runtime:8.0` (run). The `HEALTHCHECK` runs
`dotnet Floorboard.Host.dll healthcheck`, because the runtime image has no curl. Open `http://<host>:8095/` in a browser on the panel device.

## Unraid

**Recommended: the published image.** Every push to `main` builds and publishes `ghcr.io/dumpdog/floorboard:latest` (amd64 and arm64; releases also get
`vX.Y.Z` tags) after the tests pass. Install the template `deploy/unraid/my-Floorboard.xml` (copy it to
`/boot/config/plugins/dockerMan/templates-user/`, then Docker > Add Container > Template "Floorboard"). Unraid's **Check for updates** then shows when a
new image is out, and **Apply update** pulls it and recreates the container. Everything in `/data` (config, secrets, floor plans, players) is kept.
`/status` shows the build (`Floorboard Host 0.1.0+main.42`), so you can see which one is running.

**For unreleased changes:** `deploy/deploy-unraid.ps1` builds the image on the Unraid server over SSH and (re)starts the container:

```
powershell -File deploy\deploy-unraid.ps1 -Ssh root@unraid.local -Url http://unraid.local:8095 [-Tz Europe/London] [-AppData /mnt/user/appdata/floorboard] [-SkipTests]
```

`-Ssh` and `-Url` are required. It touches only the `floorboard` image, the `Floorboard` container, `<AppData>/build` (rewritten each time) and the Docker template
`/boot/config/plugins/dockerMan/templates-user/my-Floorboard.xml` (backed up first; the template source is `deploy/unraid/my-Floorboard.xml`). The build context is an allow-list, and the script
refuses to ship if a secret-looking path ends up in it. If you publish the image to a registry instead, put its name in the template's `Repository`.

## Logs and checks

```
docker logs --tail 100 floorboard
curl http://<host>:8095/status
curl http://<host>:8095/healthz
```

## Optional source: Crestron Home

Instead of Home Assistant the host can read a Crestron Home system. The code is isolated in `src/Floorboard.Sources.CrestronHome` (nothing in `Floorboard.Core` depends on it);
`src/Floorboard.Host/CrestronWiring.cs` connects it. Set `"source": "crestron"`, `crestron.host` to the controller's address and put the setup user's login in
`secrets/crestron.json` (`{"user":"...","password":"..."}`). Rooms, lights, scenes and media rooms come from the controller's REST API, light changes arrive over its
event socket, and thermostats are read from driver tiles that use the standard thermostat control. Media room sources can be linked to players: add `"crestronSourceId": <id>`
to a player in `players.json`, or name the player like the source and it is matched by name. Home Assistant may still be used for media players at the same time (`ha.url` and the token).
