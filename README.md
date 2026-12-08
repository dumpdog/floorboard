# Floorboard

A wall-tablet control panel for Home Assistant, built around your floor plan.

Tap a room to see its lights, climate and music. Lit rooms glow on the plan. Music works with
Sonos, WiiM and any other Home Assistant `media_player`, plus Plexamp, including browsing your Plex
library and playing it on a speaker.

- **Floor plan first**: an SVG of your home, with lights, thermostats and speakers placed on it. Edit
  the positions on the panel itself.
- **Lights and switches**: dimmers, plain on/off lights, and smart plugs that drive lights.
- **Climate**: current temperature, setpoints and modes for every `climate` entity.
- **Media**: now playing, transport, volume, grouping, Sonos Favorites, and the Plex library on any speaker.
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

Unraid users: see the template and deploy script in [`deploy/`](deploy) and [docs/HOST.md](docs/HOST.md#unraid).

## Repository layout

| Path | What |
|---|---|
| `panel/` | The touch panel (Svelte 5, Vite, TypeScript) |
| `app/` | Mobile app shell (Capacitor, Android and iOS) |
| `src/Floorboard.Core` | Home model, state bus, Home Assistant source, media players, floor plan store (netstandard2.0) |
| `src/Floorboard.Host` | The .NET 8 host: HTTP, WebSocket, static panel, config |
| `src/Floorboard.Sources.CrestronHome` | Optional alternative data source |
| `tests/` | xUnit tests |
| `samples/` | Example config, players and floor plan |
| `deploy/` | Unraid template and deploy script |
| `docs/` | Protocol and setup documentation |

## Development

```sh
# host (needs the .NET 8 SDK)
dotnet test Floorboard.sln
dotnet run --project src/Floorboard.Host -- --data ./data

# panel (needs Node 22): proxies to the host on :8095
cd panel && npm install && npm run dev
```

## Mobile app

**Floorboard Alpha** for Android: download `floorboard-alpha-<version>.apk` from [Releases](https://github.com/dumpdog/floorboard/releases) and open it on the phone (allow installs from your browser or file manager). `floorboard-alpha-debug-<version>.apk` is the debug build, "Floorboard Alpha Debug": debuggable, with WebView remote debugging through `chrome://inspect`.

The app (iOS prepared) lives in [app/](app): a small Capacitor shell that finds your host on the LAN, remembers it and loads the host's own panel, so the UI always matches the server version. See [app/README.md](app/README.md) and [app/IOS.md](app/IOS.md).

## Documentation

- [docs/ADMIN.md](docs/ADMIN.md): the admin web page (`/admin`): set up and change Floorboard from a browser
- [docs/HOST.md](docs/HOST.md): configuration, data folder, Docker, Unraid, Home Assistant setup
- [docs/STATE-BUS.md](docs/STATE-BUS.md): the panel and host protocol
- [docs/FLOORPLAN.md](docs/FLOORPLAN.md): floor plan format and editing
- [docs/MEDIA-HA.md](docs/MEDIA-HA.md): Home Assistant speakers, Favorites, Plex on Sonos
- [docs/MEDIA-PLEXAMP.md](docs/MEDIA-PLEXAMP.md): native Plexamp player

## Security

The panel has no login. Run it on a trusted LAN only, or behind a reverse proxy with authentication.
Tokens are read only from files in `data/secrets/`, and are never logged or sent to the panel.

## License

[MIT](LICENSE)
