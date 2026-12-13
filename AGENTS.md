# AGENTS.md: building with Floorboard

This guide is for a coding agent, or a person working like one. It covers two jobs:

1. **Building a floor plan** for someone's home from a sketch, photo or measurements.
2. **Extending the app**: new device types, pages and sources.

Read [README.md](README.md) first (it indexes every document), then [docs/STATE-BUS.md](docs/STATE-BUS.md) (the contract between host and panel) and
[docs/FLOORPLAN.md](docs/FLOORPLAN.md) (the floor plan format). Build, test and release steps are in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md); what the panel does for a user is in [docs/PANEL.md](docs/PANEL.md). The iOS app shell and the panel talk through [docs/NATIVE-BRIDGE.md](docs/NATIVE-BRIDGE.md) (change both sides together).

Current state and next steps are in [docs/ROADMAP.md](docs/ROADMAP.md). Update it in the same change when you finish or add an item.

## Starting a session

1. Read [docs/ROADMAP.md](docs/ROADMAP.md): what works, what is unverified, what comes next. [CHANGELOG.md](CHANGELOG.md) has the history, `git log` the details.
2. `git pull`, and check `git status` and `gh pr list` for work in progress. Finished work goes to `main`; there are no long-lived branches.
3. Check that the tree is healthy before changing it: the commands under **Tests** below, set up as in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
4. Develop the panel without a home: `cd panel && npm run build && node tools/mock-home-host.mjs 8095`, then open `http://localhost:8095/`.
5. Layout, scrolling or bridge changes: also run [the Duo checks](docs/DEVELOPMENT.md#iphone-duo-checks).

Shipping: a push to `main` runs CI and publishes `ghcr.io/dumpdog/floorboard:latest`. Before updating an install, wait for the run of exactly your commit
(`gh run list --commit <sha>`) and compare the image label `org.opencontainers.image.revision` with it. `/status` shows the build number.
The phone apps load the panel from the server, so panel changes reach them without a new app build.

Facts about one particular home (addresses, names, its open tasks) do not belong in this public repository; keep them with the owner.

## Ground rules

- **Secrets**: never print, log, commit or paste them anywhere. That covers Home Assistant tokens, Plex tokens and passwords.
  - The host reads them only from files in `data/secrets/`.
  - Read a token from its file inside your script rather than echoing it.
- **Testing on a real home**: be gentle.
  - Prefer read-only calls (`get_states`, registry lists, `browse_media`).
  - When you must test control, toggle one light briefly and put it back.
  - Don't start audio or change volume without asking: people may be asleep.
  - Never arm or disarm an alarm without the owner watching.
- **Bus contract**: the panel and host change together.
  - Additive changes only: new optional fields, new message types and new commands.
  - Bump the version and log the change in `docs/STATE-BUS.md`.
- **Tests**: keep them green. Run `dotnet test Floorboard.sln`, then in `panel/` run `npx vitest run`, `npx svelte-check` and `npm run build`, in `app/` `npx vitest run`, and `swift test` in `app/ios/Core` when you touch it.
- **Matching by name**: the panel matches rooms and devices by name, case-insensitively. Rooms are Home Assistant **areas**. A device's
  name is the entity registry name if one is set, otherwise its `friendly_name`.

## Architecture in one screen

```
panel/ (Svelte 5)  <--WebSocket, same origin, frames "HP1|id|part|total|json"-->  src/Floorboard.Host (.NET 8)
                                                                                      |  PanelBus (snapshot + deltas + commands)
                                                                                      |  HomeModel (rooms, lights, scenes, media, thermostats)
                                                                                      |-- Source: Core/Ha/HaSource (Home Assistant WebSocket API)
                                                                                      |      or Sources.CrestronHome (optional)
                                                                                      |-- Players: Core/Media (HaMediaPlayer, PlexampPlayer)
                                                                                      |-- FloorplanStore (/data/floorplans, rev.txt)
                                                                                      \-- HTTP: /, /api/floorplans/*, /api/art/*, /api/camera/*, /status, /healthz, /admin, /api/admin/*
```

| You want to... | Look at |
|---|---|
| Change how HA entities map to the model | `src/Floorboard.Core/Ha/HaSource.cs` (states, registries, `call_service`) |
| Add a command | `src/Floorboard.Core/Bus/Commands.cs` → the source interface in `Interfaces.cs` → `HaSource` |
| Add an entity kind to the snapshot | `Model.cs` (`Entity`, `Props()`, `HomeModel`) and `Bus/PanelBus.cs` (snapshot) |
| Add a speaker type | `Core/Media/IPlayer.cs`, `HaMediaPlayer.cs`, `PlayersConfig.cs` |
| Add host HTTP routes | `src/Floorboard.Host/HostServer.cs` (table of routes: [docs/HOST.md](docs/HOST.md#routes)) |
| Change the admin page or its API | `panel/src/admin/` (page) and `src/Floorboard.Host/Admin/` (API), [docs/ADMIN.md](docs/ADMIN.md) |
| Change config keys | `src/Floorboard.Host/Config.cs`, then the table in [docs/HOST.md](docs/HOST.md#configjson) and `samples/config.example.json` |
| Panel state | `panel/src/lib/store.svelte.ts`, `model.ts`, `protocol.ts` |
| Panel pages | `panel/src/screens/*.svelte`, nav in `components/Sidebar.svelte`, routing in `lib/route.ts` |
| Floor plan rendering and editing | `panel/src/lib/floorplan/` and `screens/FloorPlan.svelte` |

Ids in the model are ints. `HaIds` hashes `entity_id`/`area_id` into stable positive ints, so ids survive restarts with no stored map.

### Adding a feature end to end (the usual recipe)

1. **Core model**: add a class or fields with `Props()`, and include them in the snapshot and in deltas.
2. **HA mapping**: in `HaSource.Apply`/state handling, map the domain (filter by registry, resolve the area through device → area).
3. **Commands**: add a bus command, an interface method and a `call_service` mapping. Validate the input in `Commands.cs`.
4. **Tests**: drive a fake HA connection with recorded JSON. Look at `tests/Floorboard.Core.Tests/Ha/HaTests.cs` and use invented entity ids.
5. **Bus doc**: update `docs/STATE-BUS.md` (version and change log).
6. **Panel**: add types in `protocol.ts`/`model.ts`, apply deltas in the store, and add the UI. Add vitest tests for any logic.
7. **Live check**: if you have a real HA, do a read-only check, then a single gentle control test.

## Mobile app (app/)

Two shells, neither with a copy of the panel. iPhone: a native Swift package in `app/ios`, described in [app/IOS.md](app/IOS.md), with its own tests (`swift test` in `app/ios/Core`). Android: a Capacitor shell: the bundled setup screen (`app/src`) finds the host (`/healthz` probe over the /24, or a typed address), saves it with Preferences and navigates the WebView to the host's panel. Rules:

- Keep app logic in shared TypeScript (`app/src/lib`, unit-tested with `npx vitest run` in `app/`); platform code is only the `LocalNetwork` plugin (Java in `android/`) and the manifest.
- Plain http is accepted only for local hosts (`url.ts`, and `HostAddress.swift` for iPhone: keep them equal); do not widen it, and do not put a real address in the repo (use documentation addresses in tests and docs).
- `app/src/tokens.css` copies the `:root` tokens from `panel/src/app.css`; a test fails if they drift, so update both.
- Build and run: [app/README.md](app/README.md). iPhone: [app/IOS.md](app/IOS.md); build with xtool (`app/ios/build.sh`), never handle the owner's Apple ID, and let them run `xtool setup`. Releases of the app use `floorboard-alpha-<version>` tags (never `v*`, which build Docker images): [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md#releasing-the-android-app). Never commit a keystore.

## Updating an existing install

If the owner asks you to "check for updates" or "update Floorboard", follow these steps:

1. **See what is running.** Open `GET http://<host>:8095/status`. Its first line is `Floorboard Host <version>+<branch>.<build>`, for example `0.1.0+main.6` (the part after `+` is the branch, or the tag for a release build, and the CI run number). A version with no `+...` part means a local build.
2. **See what is new.** Read the latest commits on `main` at github.com/dumpdog/floorboard (or run `git fetch && git log HEAD..origin/main --oneline` in a clone). Check the `docs/STATE-BUS.md` change log for anything that needs the owner to act. Tell the owner what changed before you update.
3. **Back up** the data folder (`config.json`, `players.json`, `floorplans/`, `secrets/`), for example by copying it to `<folder>.bak-YYYYMMDD`. Updates never change it, but a backup costs nothing.
4. **Update.** How depends on the install. Run `docker ps --format '{{.Names}} {{.Image}}'` to tell which one this is:
   - **Published image** (`ghcr.io/dumpdog/floorboard:latest`):
     - Docker Compose: `docker compose pull && docker compose up -d`.
     - Unraid: Docker tab > **Check for updates** > **Apply update**.
     - Plain `docker run`: `docker pull` the image, then recreate the container with the same `-p`, `-e` and `-v` flags (`docker inspect` shows them).
   - **Built from a git clone** (image `floorboard:latest` or similar, or `build: .` in compose): `git pull`, then `docker compose build && docker compose up -d`. On Unraid, run `deploy/deploy-unraid.ps1` again. Better still, switch to the published image so later updates are one step.
   - **Running from source** (`dotnet run`): `git pull`, then `cd panel && npm ci && npm run build`, then restart the host.
5. **Check the update.** `/healthz` should return OK, and `/status` should show the new version with the source `UP`. Open the panel and check that the floor plan and the lights work.
6. **Android app** (Floorboard Alpha): server updates reach it by themselves, because it loads the panel from the server. Only a new app release needs a new APK, which the owner downloads from GitHub Releases and installs over the old one.

Never edit `data/secrets/` during an update, and do not print secret files.

## Job 1: building a floor plan

The goal is an SVG of the home plus a `floorplan.json` that places devices. What works best is an iterative loop with the owner. Don't
try to get it perfect in one pass.

### Step 1: get a source drawing
Ask the owner for a sketch, photo or exported plan, ideally with a few known measurements. A hand drawing photographed top-down is
fine. Settle the orientation early ("which way up do you want it on the panel?"). Later, check the orientation with the owner before
fine detail.

### Step 2: describe the plan as data, then generate the SVG
Don't hand-edit SVG. Write a small generator script (Python is fine) that holds the plan as data and emits both files:

- **`ROOMS`**: `id`, polygon points, a label position, and the HA **area name** it links to. Room ids are `room-<slug>`.
- **`OUTER`**: the outer wall polyline, plus **`WALLS`**: interior wall segments. Draw walls as `<polyline>`/`<line>` in `<g id="walls">`, never as polygons: polygons are tappable and would swallow room taps.
- **`DOORS`**: hinge point, swing end, and which side. Bifolds and sliders are separate lists. Put them in `<g id="doors" class="swings">`.
- **`FIXTURES`**: counters, cabinets, fridge, tub and vanity. Use simple rectangles with class `fixture` in `<g id="fixtures">`.
- **Furniture**: keep it in the data but behind a flag. Owners often want it hidden at first.
- **Light markers** that aren't (yet) linked devices: pot, pendant, ceiling and lamp symbols. Pots in a grid sit square to the room.
- **`DEVICES`**: `kind`, name and x/y. These become `floorplan.json` `devices[]`. Names must equal the HA names.
- **`OPENINGS`**: every door and window as `{id, type, floorId, x, y, angle, length}` with the centre on the wall line (`angle` 0 = horizontal wall, 90 = vertical), `type` one of `door-exterior`, `door-interior`, `door-bifold`, `door-garage`, `window`. Take `x`, `y` and `length` from the gap you drew in `WALLS` (centre of the gap, its width), and keep the sizes in proportion to the plan (door about 60 units on a 1000 wide plan, garage door 150, windows 60 to 140). Link each to its sensor with `sensor` (the HA name) and, when you have it, `sensorEntity` (the entity id): list the door/window `binary_sensor.*` with their names and area from `get_states` and match them with the owner. Do not draw the same door twice (once in `#doors` and once as an opening): either keep the drawn door swing in `#doors` and omit the opening, or leave it out of the SVG. The owner can then fine-tune them in the admin page (Floor plan tab, Doors and windows) and sees them on the Security tab.

Work in the source drawing's pixel coordinates, and transform them once (offset and margin) into the SVG `viewBox`. That way new markups
from the owner map straight in. Emit numbered drafts (`draft1/`, `draft2/`...) so you can go back.

Rules that keep the panel happy:
- **Room shapes**: one closed `<polygon>`/`<rect>`/`<path>` per room, with no `transform` on room shapes (glows are redrawn from the shape's own
  attributes). Every room shape is a room, so no decorative polygons.
- **Outside areas**: a patio or yard is a room too. Class `room yard fit` keeps it in the fitted view.
- **Drawn layers**: fixtures, doors, icons, light spots and walls get `pointer-events: none` in the panel. Keep them in their groups.
- **Plain SVG**: no filters, masks, gradients, embedded bitmaps or webfonts. Keep it under about 200 KB.
- **viewBox**: `floors[].viewBox` must equal the SVG `viewBox`.
- **Several floors**: one SVG and one `floors[]` entry per storey, each with a `level` (0 = ground, -1 = basement, 1 = first floor up) and rooms/devices carrying that `floorId`. The panel then shows a level indicator and swipes between floors (docs/FLOORPLAN.md, Several floors). Test it with `node panel/tools/mock-floors-host.mjs` (fixture in `panel/tools/fixtures/three-floors`).

### Step 3: render, then markup rounds
Render each draft to a PNG with the panel's CSS (Playwright: load the SVG in a page with the panel styles, then take a screenshot). Give the
owner a **"plan for markup"** image, then ask them to draw on it in colours and tell you the legend. For example: red = doors, green = bifold doors, purple =
fridge, orange = kitchen cabinets, brown = tall cabinets, blue = desks, yellow dots = lights. Read their markup, update the data and render
again. Expect 3 to 6 rounds. Things that went wrong before and are worth checking each round:
- Labels overlapping walls or fixtures. Place labels by hand in a `LABELS` table rather than at the centroid.
- Room polygons overlapping in halls and around closets.
- Pot lights in rectangles should be square to the walls and evenly spaced.
- Minimal furniture icons can read as noise. Ask before adding them.

### Step 4: link devices
1. List the HA areas and entities with a read-only WebSocket script (`config/area_registry/list`, `config/device_registry/list`,
   `config/entity_registry/list`, `get_states`). Resolve each entity's area as the entity's `area_id`, or else its device's `area_id`.
2. Make the HA areas match the plan's rooms. With the owner's OK, you can move entities or devices between areas, or rename them, using
   `config/entity_registry/update` (`area_id`, `name`) or `config/device_registry/update`. An entity without a name of its own
   can't take an area of its own, so set the area on its device instead. **Back up** the old values to a JSON file before changing anything.
3. Watch for wall switches that HA exposes as `switch.*`, not `light.*`. The HA source maps them as on/off lights when the id or name
   contains "light" or "bulb". Indicator `*_led`, motion and camera switches are skipped. Use `ha.exclude` globs in `config.json` to hide junk entities.
4. Place each device at a sensible spot: the light's actual position, or a thermostat on the wall where it hangs.

### Step 5: install
Copy `apartment.svg` (any name) and `floorplan.json` into the host's `floorplansDir`, raise `rev.txt` by 1, and restart (or use
`floorplan.save` over the bus). Then open the panel and check:
- every room links to an area
- the "N unmatched" pill (shown in edit mode) is absent
- tapping a room opens its popup
- a lit light glows in the right room

The owner can then fine-tune device positions in the panel's edit mode and press Save.

## Job 2: the rest of the app

### Running it
```sh
dotnet run --project src/Floorboard.Host -- --data ./data        # needs data/config.json + data/secrets/ha-token
cd panel && npm run dev                                           # proxies WebSocket and /api to :8095
```
Use `GET /status` to see source health, model counts, bus clients and players.

### Media
- HA speakers (`kind: "ha"` in `players.json`, or `haAutoPlayers` by platform) cover Sonos, WiiM (`linkplay`) and anything else that
  is an HA `media_player`. See [docs/MEDIA-HA.md](docs/MEDIA-HA.md).
- Browse uses HA `media_player/browse_media`. Playing the Plex library on a speaker uses `plex://<serverId>/<ratingKey>`.
- Turntable streamers such as SpinSync show up as HA media players and work the same way.

### Security tab
The Security tab ([docs/SECURITY.md](docs/SECURITY.md)) shows alarm, cameras, a **floor plan** (doors and windows with live sensor state, only when a floor plan exists and the home has door/window sensors or openings), then the sensor list. Format and drawing rules: docs/FLOORPLAN.md (openings).
Cameras and the alarm come from Home Assistant:
- **Cameras**: `camera.*`, for example from UniFi Protect. Snapshots and MJPEG go through the host (`/api/camera/<id>/...`), which adds the HA token.
  The panel never sees HA URLs or tokens.
- **Alarm**: `alarm_control_panel.*`, for example Elk. It has a state (disarmed / armed_home / armed_away / armed_night / arming / pending /
  triggered), arm and disarm commands with the user's code typed on the panel keypad (passed to HA, never stored), plus zones from
  `binary_sensor.*` (door, window, motion) in the same areas.

### Weather
`weather.*` entities from Home Assistant become the bus entity `weather` (STATE-BUS v1.9): current values plus daily (7) and hourly (24) forecasts the host receives through `weather/subscribe_forecast`.
They need no area, and `ha.exclude` hides them like any other entity. The panel shows them on the phone Home screen and in a sidebar chip with a forecast popup (`panel/src/components/WeatherCard.svelte`, per-device options in `lib/weather.ts`).

### Style
- **Visual**: dark glass panels, rounded cards, and the tokens in `panel/src/app.css` (`--glow`, `--warm`, `--lightglow`). Design for 1280x800, touch first, with large hit areas.
- **Code**: Core is `netstandard2.0` (no newer C# library APIs), while the Host is .NET 8. Keep files focused, and keep comments for behaviour, not history.
