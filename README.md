# Floorboard

A wall-tablet control panel for Home Assistant, built around your floor plan.

Tap a room to see its lights, climate and music. Lit rooms glow on the plan. Music works with
Sonos, WiiM and any other Home Assistant `media_player`, plus Plexamp, including browsing your Plex
library and playing it on a speaker.

- **Floor plan first**: an SVG of your home, one per floor, with lights, thermostats, speakers and scenes placed on it. Lit rooms glow. Move things around in the panel's own edit mode.
- **Lights and switches**: dimmers, plain on/off lights, and smart plugs that drive lights.
- **Climate**: current temperature, setpoints and modes for every `climate` entity.
- **Media**: now playing, transport, volume, grouping, Sonos Favorites, and the Plex library on any speaker.
- **Security**: alarm keypad with arm and disarm, camera snapshots and live view, door and window sensors drawn on the floor plan with live state.
- **Weather**: current conditions with hourly and daily forecast from any Home Assistant `weather` entity.
- **Phones, tablets, foldables**: the layout follows the screen (tablets: sidebar, top bar or bottom bar with side panels and favourites); an Android app finds your host on the network.
- **Admin page**: set up the connection, speakers, floor plans, doors and windows from a browser, with a password.
- **One container**: a small .NET 8 host serves the panel and talks to Home Assistant over its
  WebSocket API. Any tablet or browser on your network can open it, with no app to install.

```
Tablet / browser --HTTP + WebSocket--> Floorboard host (Docker) --WebSocket API--> Home Assistant --> lights, climate, Sonos...
                                                               \--> Plexamp (optional)
```

## Quick start (Docker)

1. In Home Assistant, create a long-lived access token (your profile, **Security** tab).
2. Prepare a data folder:
   ```sh
   mkdir -p data/secrets
   cp samples/config.example.json data/config.json      # set ha.url
   cp samples/players.example.json data/players.json    # optional: your speakers
   printf '%s' 'YOUR_TOKEN' > data/secrets/ha-token && chmod 600 data/secrets/ha-token
   ```
3. Start it:
   ```sh
   docker compose up -d
   ```
   Update later with `docker compose pull && docker compose up -d`. Your `data/` folder is kept. If you built from a clone, or want an AI assistant to do it, see "Updating an existing install" in [AGENTS.md](AGENTS.md).
4. Open `http://<docker-host>:8095/`.

Rooms come from Home Assistant **areas**, and devices are matched by entity name. The first start
uses a sample floor plan: see [docs/FLOORPLAN.md](docs/FLOORPLAN.md) to draw your own.

After the first start open `http://<host>:8095/admin`, set the admin password and finish the setup in the browser (Home Assistant address and token, speakers, floor plan): see [docs/ADMIN.md](docs/ADMIN.md).

Unraid users: see the template and deploy script in [`deploy/`](deploy) and [docs/HOST.md](docs/HOST.md#unraid). Using the panel: [docs/PANEL.md](docs/PANEL.md).

## Repository layout

| Path | What |
|---|---|
| `panel/` | The touch panel (Svelte 5, Vite, TypeScript) |
| `app/` | Mobile app shells: Android (Capacitor) and iPhone (Swift, `app/ios`) |
| `src/Floorboard.Core` | Home model, state bus, Home Assistant source, media players, floor plan store (netstandard2.0) |
| `src/Floorboard.Host` | The .NET 8 host: HTTP, WebSocket, static panel, config |
| `src/Floorboard.Sources.CrestronHome` | Optional alternative data source (Crestron Home) |
| `tests/` | xUnit tests |
| `samples/` | Example config, players and floor plan |
| `deploy/` | Unraid template and deploy script |
| `docs/` | Documentation (index below) |

## Development

```sh
# host (needs the .NET 8 SDK)
dotnet test Floorboard.sln
dotnet run --project src/Floorboard.Host -- --data ./data

# panel (needs Node 22): proxies to the host on :8095
cd panel && npm install && npm run dev
```

Tests, mock hosts, CI and how releases are made: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## Mobile app

**Floorboard Alpha** for Android: download `floorboard-alpha-<version>.apk` from [Releases](https://github.com/dumpdog/floorboard/releases) and open it on the phone (allow installs from your browser or file manager). `floorboard-alpha-debug-<version>.apk` is the debug build, "Floorboard Alpha Debug": debuggable, with WebView remote debugging through `chrome://inspect`.

**iPhone**, including iPhone Duo: you build it yourself and install it with your Apple ID; no Mac needed. Steps in [app/IOS.md](app/IOS.md). It builds, but has not been tried on a phone yet.

Both live in [app/](app): small native shells that find your host on the LAN, remember it and load the host's own panel, so the UI always matches the server version. Android details: [app/README.md](app/README.md).

## Documentation

| Document | What it covers |
|---|---|
| [docs/PANEL.md](docs/PANEL.md) | using the panel: pages, gestures, floors, weather, media, layouts, addresses and stored settings |
| [docs/HOST.md](docs/HOST.md) | running the host: routes, configuration, command line, data folder, Home Assistant mapping, Docker, Unraid, the Crestron source |
| [docs/ADMIN.md](docs/ADMIN.md) | the admin web page (`/admin`): tabs, restart rules, security model, JSON API |
| [docs/FLOORPLAN.md](docs/FLOORPLAN.md) | floor plan format, doors and windows, floors, editing, drawing your own SVG |
| [docs/SECURITY.md](docs/SECURITY.md) | the Security tab: Home Assistant setup, what shows up, safety notes |
| [docs/MEDIA-HA.md](docs/MEDIA-HA.md) | Home Assistant speakers, `players.json`, Favorites, Plex on Sonos |
| [docs/MEDIA-PLEXAMP.md](docs/MEDIA-PLEXAMP.md) | the native Plexamp player and Plex library module |
| [docs/STATE-BUS.md](docs/STATE-BUS.md) | the wire protocol between host and panel, with its change log |
| [docs/SECURITY-CONTRACT.md](docs/SECURITY-CONTRACT.md) | the original bus draft for cameras, alarms and sensors (v1.8) |
| [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) | building, running, testing, mock hosts, CI, image tags, releasing the app |
| [docs/NATIVE-BRIDGE.md](docs/NATIVE-BRIDGE.md) | the messages between the iOS app shell (real tab bar and toolbar, iPhone Duo fold) and the panel |
| [AGENTS.md](AGENTS.md) | guide for coding agents: building a floor plan, extending the app, updating an install |
| [app/README.md](app/README.md) | the Android app: behaviour, building, signing |
| [app/IOS.md](app/IOS.md) | the iPhone app: how it works, building without a Mac, installing |
| [panel/README.md](panel/README.md) | the panel project: structure and scripts |
| [docs/ROADMAP.md](docs/ROADMAP.md) | where the project is and what is next |
| [CHANGELOG.md](CHANGELOG.md) | what changed, by area |
| [samples/](samples) | example `config.json`, `players.json` and the sample floor plan |
| [deploy/](deploy) | Unraid template and deploy script ([HOST.md](docs/HOST.md#unraid)) |

## Security

The panel has no login. Run it on a trusted LAN only, or behind a reverse proxy with authentication.
Tokens are read only from files in `data/secrets/`, and are never logged or sent to the panel.

## License

[MIT](LICENSE)
