# Development

How to build, run, test and release Floorboard: repository layout, dev servers, mock hosts, tests, CI, image tags and Android app releases. For people changing the code. Conventions for coding agents are in [AGENTS.md](../AGENTS.md).

## Repository layout

| Path | What |
|---|---|
| `src/Floorboard.Core` | home model, state bus, Home Assistant source (`Ha/`), media players (`Media/`), floor plan store (`Floorplan/`), thermostat. `netstandard2.0`: no newer C# library APIs |
| `src/Floorboard.Host` | the .NET 8 host: HTTP and WebSocket server (`HostServer.cs`), config (`Config.cs`), wiring, the admin API (`Admin/`) |
| `src/Floorboard.Sources.CrestronHome` | optional Crestron Home source (`"source": "crestron"`), see [HOST.md](HOST.md#optional-source-crestron-home) |
| `panel/` | the touch panel (Svelte 5, Vite, TypeScript): `src/` (panel), `src/admin/` and `admin/` (admin page, a second Vite entry), `tools/` (mock hosts, fixtures), `public/floorplans/` (fallback plan) |
| `app/` | Android app (Capacitor): [app/README.md](../app/README.md), and the iPhone app (Swift, `app/ios`): [app/IOS.md](../app/IOS.md) |
| `tests/` | xUnit tests: `Floorboard.Core.Tests`, `Floorboard.Host.Tests`, `Floorboard.Sources.CrestronHome.Tests` (JSON fixtures are in the test folders) |
| `samples/` | example `config.json`, `players.json` and the sample floor plan (`samples/floorplans/`, embedded in `Floorboard.Core` and copied to `panel/public/floorplans/`) |
| `deploy/` | Unraid template and `deploy-unraid.ps1` |
| `docs/` | documentation, index in [README.md](../README.md#documentation) |
| `Dockerfile`, `docker-compose.yml`, `.github/workflows/docker.yml` | image, compose file, CI |

## Requirements

.NET 8 SDK, Node 22 (the panel and the app). For the Android app also JDK 21 and the Android SDK ([app/README.md](../app/README.md#prerequisites)).

## Run it

```sh
# host: needs data/config.json (created on first start) and data/secrets/ha-token for a real Home Assistant
dotnet run --project src/Floorboard.Host -- --data ./data --www panel/dist

# panel dev server on http://localhost:5173/, forwards /ws and /api to the host on :8095
cd panel && npm install && npm run dev
```

The host serves the built panel from `--www` (build it with `npm run build` in `panel/`); the dev server serves the source with hot reload and the admin page at `/admin/`. To point the dev server at another host:

| Setting | Effect |
|---|---|
| `VITE_HOST_URL=http://192.0.2.10:8095 npm run dev` (or `panel/.env.local`) | proxy target for `/api` and `/ws` (default `http://localhost:8095`) |
| `?ws=ws://192.0.2.10:8095/` in the page address | state bus address, bypassing the proxy |

In a dev build, `window.__hp` (store), `window.__ui` and `window.__fp` (floor plan) are available in the browser console. Other page options (`?form=`, `?layout=`, `?theme=`, `?lowpower=`) are in [PANEL.md](PANEL.md#addresses-and-settings-kept-in-the-browser).

## Scripts and tests

| Where | Command | What |
|---|---|---|
| repository root | `dotnet test Floorboard.sln` | all three xUnit projects |
| `panel/` | `npm test` (`npx vitest run`) | panel and admin logic tests (`src/**/*.test.ts`) |
| `panel/` | `npm run check` (`npx svelte-check`) | type check of Svelte and TypeScript |
| `panel/` | `npm run build` | production build into `panel/dist` (panel and `admin/`) |
| `panel/` | `npm run dev` | dev server with the host proxy |
| `app/` | `npm test` | URL handling, host validation, subnet planner, storage, design tokens |
| `app/` | `npm run build` | type check and build of the setup screen into `app/dist` |
| `app/` | `npm run android:debug`, `npm run android:release` | sync and build the APK (these call `gradlew.bat`, so Windows only; elsewhere use `npx cap sync android` and `./gradlew`) |

`app/src/tokens.test.ts` fails when the colour tokens in `app/src/tokens.css` drift from `panel/src/app.css`; update both. Before a change goes in, run the host tests, then `npx vitest run`, `npx svelte-check` and `npm run build` in `panel/`, and `npx vitest run` in `app/` (this is what CI runs).

## Mock hosts

Small Node scripts in `panel/tools/` (no dependencies, Node 22) serve invented data over the same bus so the panel can be developed without Home Assistant. They serve the built panel from `panel/dist`, so run `npm run build` first, or run them on port 8095 and use `npm run dev`.

| Script | Usage | What it serves |
|---|---|---|
| `mock-security-host.mjs` | `node tools/mock-security-host.mjs [port] [fixtureDir] [armed]` | rooms, placeholder cameras (`/api/camera/<id>/snapshot`, `/mjpeg`), one alarm (`alarm.arm` / `alarm.disarm` accept the code `1234`), door, window, motion, smoke and leak sensors. With a fixture folder it also serves a floor plan with doors and windows, a small stand-in for the admin API (no login) so the admin Floor plan editor can be tried, and `POST /mock/toggle/<sensor id>` to open or close a sensor live. `armed` starts the alarm armed away |
| `mock-floors-host.mjs` | `node tools/mock-floors-host.mjs [port] [fixtureDir]` | three floors (default fixture `three-floors`) with rooms and lights; handles `light.*` and `floorplan.save` (kept in memory) |
| `mock-home-host.mjs` | `node tools/mock-home-host.mjs [port] [fixtureDir]` | the three-floors house plus many lights (some with very long names), scenes, media rooms, two thermostats, a playing player with generated cover art, weather, an alarm, two cameras with detections and a moving live picture, and doors linked to locks; for layout work |
| `ws-probe.mjs` | `node tools/ws-probe.mjs [ws://host:8095/] ['{"cmd":"light.on","id":1}' ...]` | not a server: connects to a real or mock bus, sends `hello` and the commands, prints the messages for a few seconds |

Fixtures (`panel/tools/fixtures/`): `openings` (a plan with doors and windows plus `mock.json` with rooms and sensors, for the security mock) and `three-floors` (basement, ground floor, upstairs). A fixture folder holds `floorplan.json` and its SVGs.

## iPhone Duo checks

`panel/tools/duo-check/` opens the built panel in Chromium the way the iPhone app does (screen sizes, insets, fold and native bars are simulated) against the mock home. There is no iOS simulator on Linux or Windows, so run these after any change to layout, scrolling or the bridge. They are not part of CI.

```sh
cd panel && npm run build
cd tools/duo-check && npm install && npm run setup   # once: Playwright and its Chromium
npm test                                             # layout, bridge, touch and wall; about 4 minutes
```

| Script | Checks |
|---|---|
| `layout.mjs` | every page in eight sizes and poses: nothing off screen, under the bars or on the fold; 44 px hit targets. Screenshots in `shots/` (git-ignored) |
| `bridge.mjs` | messages to and from the app; room, popup and search text survive folding and rotating |
| `touch.mjs` | swipes over sliders and dials scroll without changing anything; drags, taps, the mode menu and the last used room work. It changes values, so it only runs against its own mock |
| `wall.mjs` | wall display: the wake tap does not reach the panel, an alarm ends the screensaver, night dim, the settings lock. Needs its own mock |

Each run starts its mock on port 18095; set `FB_CHECK_PORT` to run several side by side. `node layout.mjs book laptop` runs only those cases.

`BASE=http://<host>:8095/ node layout.mjs` looks at a real server; it only opens pages. Chromium is not WebKit: a pass here does not replace a look at the phone.

## Host tests

The test projects use fake sockets and recorded JSON (`tests/.../fixtures`), so no Home Assistant, Plex or network is needed. Look at `tests/Floorboard.Core.Tests/Ha/HaTests.cs` for how a fake Home Assistant connection is driven, `tests/Floorboard.Host.Tests` for the HTTP and admin API tests. Use invented entity ids and documentation addresses (`192.0.2.x`, `example.com`) in tests and docs.

## CI and releases

Workflow `.github/workflows/docker.yml` ("test and publish image"):

| Trigger | `test` job | `image` job |
|---|---|---|
| pull request | runs | not run |
| push to `main` | runs | runs after `test` passes |
| push of a tag `v*` | runs | runs after `test` passes |

`test`: `dotnet test Floorboard.sln`, then in `panel/`: `npm ci`, `npx vitest run`, `npx svelte-check`, `npm run build`, then in `app/`: `npm ci`, `npx vitest run`, `npm run build`, and `swift test` in `app/ios/Core`. Neither app is built in CI.

`image` builds the `Dockerfile` for `linux/amd64` and `linux/arm64` and pushes to `ghcr.io/dumpdog/floorboard` with these tags:

| Tag | When |
|---|---|
| `latest` | pushes to `main` |
| `sha-<short commit>` | every push |
| `<major>.<minor>.<patch>` and `<major>.<minor>` | pushes of a `v<major>.<minor>.<patch>` tag (the `v` is dropped) |

The build argument `FLOORBOARD_BUILD=<branch or tag>.<run number>` becomes the environment variable of the same name in the image and the suffix of the version in `/status` (`0.1.0+main.42`). A local `docker build` leaves it empty.

**Releasing the server image.** There is no separate release job: every push to `main` is a new `latest`. To publish a numbered version, tag the commit and push the tag: `git tag v0.2.0 && git push origin v0.2.0`. Note that `v*` tags drive the Docker semver tags, so never use a `v...` tag for anything else (the app uses its own tag names, below).

**Version numbers.** They are independent: the host version is `<Version>` in `src/Floorboard.Host/Floorboard.Host.csproj` (0.1.0, shown in `/status`), the core library has its own in `src/Floorboard.Core/Floorboard.Core.csproj`, the panel's `package.json` has one that is not shown anywhere, and the app's version is in `app/package.json` and `app/android/app/build.gradle` (`versionName`, `versionCode`). The bus protocol has its own version in [STATE-BUS.md](STATE-BUS.md). User-visible changes are summarised in [CHANGELOG.md](../CHANGELOG.md).

### Releasing the Android app

The app is released by hand as a GitHub **pre-release** while it is alpha. Its tag is `floorboard-alpha-<version>` (for example `floorboard-alpha-0.1.0`), not `v...`, because `v*` tags build Docker images.

1. Set the version in `app/package.json` and `app/package-lock.json` (`0.1.0-alpha`), and in `app/android/app/build.gradle` (`versionName`, and raise `versionCode`). The setup screen reads the version from the app.
2. `cd app && npm ci && npm test && npm run build && npx cap sync android`.
3. Build both APKs (`./gradlew assembleRelease assembleDebug` in `app/android`). Signing: put `keystore.properties` (`storeFile`, `storePassword`, `keyAlias`, `keyPassword`) in `app/android/` for a real key; the file is git-ignored and must never be committed. Without it the release APK is signed with the debug key. Changing the key later needs an uninstall first.
4. Copy the APKs to `floorboard-alpha-<version>.apk` (release) and `floorboard-alpha-debug-<version>.apk` (debug build, named "Floorboard Alpha Debug"), and write `SHA256SUMS.txt` for both.
5. `gh release create floorboard-alpha-<version> --prerelease --title "Floorboard Alpha <version> (Android)" <files>` with release notes: what the files are, how to install, known limitations.

The release and debug builds share the package name `io.github.dumpdog.floorboard`, so installing one replaces the other. Server updates reach the app by themselves, because it loads the panel from the server; only changes to the native shell need a new APK. The iPhone app is not released anywhere: each owner builds and installs it ([app/IOS.md](../app/IOS.md)). Its version is in `app/ios/Info.plist`.

## Where to change things

The map from "I want to..." to files is in [AGENTS.md](../AGENTS.md#architecture-in-one-screen). The bus contract changes only additively and every change is logged in [STATE-BUS.md](STATE-BUS.md#change-log).
