# Floorboard mobile app (Android)

The Android app: what it does, how it connects, how to build, sign and release it; for people who install it and for developers.
The iPhone app is a separate native one in `ios/`: [IOS.md](IOS.md).

A thin native shell (Capacitor 9). It does **not** bundle the panel. A small bundled setup screen finds your
Floorboard host on the LAN (or takes an address you type), remembers it, and then loads the host's own panel (`http://<host>:8095/`) in the
WebView. The panel UI and the protocol therefore always match the server version: updating the Docker container updates what the app shows,
and the native shell rarely needs a release.

```
app/
  src/                 setup screen (plain TypeScript + CSS tokens copied from panel/src/app.css)
    main.ts            screens: connecting, setup (search, address, settings)
    native.ts          Capacitor glue: native HTTP, Preferences, keep-awake, LocalNetwork plugin
    lib/               pure, unit-tested logic: url.ts, validate.ts, subnet.ts, storage.ts
  capacitor.config.ts  app id io.github.dumpdog.floorboard, plugins, navigation
  android/             Android project (MainActivity, LocalNetworkPlugin, shortcuts, theme, icon)
  ios/                 the iPhone app: a Swift package, nothing shared with the code above (see IOS.md)
```

## Behaviour

- **Launch**: reads the saved host, checks `GET /healthz` (must be `ok`) and `/status` (first line `Floorboard Host ...`), then opens the panel.
  If the host does not answer, the setup screen opens with the error and a **Retry saved host** button.
- **Setup**: **Search** probes `GET /healthz` on port 8095 across the device's /24 (48 requests at a time, about 4 s). An optional "other subnet"
  field covers VLANs. Or type an address: `10.0.0.5`, `floorboard.local`, `http://host:8095`, `https://panel.example.com`.
- **Back to setup from the panel**: Android launcher shortcut **Server settings** (long-press the app icon), also deep link `floorboard://setup`.
  The page the host serves can call `window.FloorboardApp.openSetup()` (Android) to offer a "Change server" item, which the panel's Status page does. The same Android-only JavaScript interface has `isDebug()` (true in the debug build) and `version()` (the app's `versionName`), which the setup screen uses for its title and footer.
- **Keep screen on** (setup screen, default on): for wall-panel use on tablets and foldables.
- **Back** walks the panel's history; at the root the app exits.
- **Foldables**: no orientation lock, `resizeableActivity`, and `configChanges` for size, density and orientation, so folding or rotating does not
  reload the WebView (the panel's own `formfactor.ts` switches layout).
- **Edge to edge**: transparent bars with light icons. Capacitor `SystemBars` (`insetsHandling: css`) passes the insets through to the page on
  WebView 140+ (the panel's `env(safe-area-inset-*)` works unchanged); on older WebViews it falls back to native margins.

## Cleartext http: the decision

Floorboard hosts speak plain http on the LAN, and Android cannot express "private ranges only" in `network_security_config` (no CIDR, no wildcard
for IPs). So the manifest permits cleartext (`<base-config cleartextTrafficPermitted="true">`, written by Capacitor from `server.cleartext`),
and the app enforces the rule in code instead: `normaliseHostInput` accepts `http://` only for private, loopback and link-local addresses,
names ending in `.local`, `.lan`, `.home`, `.internal`, `.localdomain` or `.home.arpa`, and bare host names (private means the RFC 1918 ranges, loopback, and IPv4 or IPv6 link-local; IPv6 unique-local counts too); any other host must be `https://` (for example a reverse proxy with a certificate).
The check runs on entry and again on every stored value. The app only ever navigates to the address the user chose. The panel has no login: keep
the host on a trusted LAN or behind an authenticating proxy (see the root README).
The iPhone app has the same rules in Swift (`ios/Core`) and, in its `Info.plist`, App Transport Security exceptions for the private ranges and local names.

## Prerequisites

Node 22 (24 works), JDK 21 (`JAVA_HOME`), Android SDK with platform 36 or 37 and build-tools (`ANDROID_HOME` / `ANDROID_SDK_ROOT`). No NDK: the app has no
native C++ plugins, so there is nothing ABI-specific and no long-path trouble beyond Gradle itself.

## Build and run (Android)

```sh
cd app
npm ci
npm test                      # vitest: URL handling, host validation, subnet planner, storage, token sync
npm run build                 # typecheck + vite build into dist/
npx cap sync android          # copies dist/ and the plugin list into android/
cd android
./gradlew assembleDebug       # Windows: gradlew.bat assembleDebug  -> app/build/outputs/apk/debug/app-debug.apk (about 4 MB)
./gradlew assembleRelease     # minified, about 0.9 MB -> app/build/outputs/apk/release/app-release.apk
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

`npm run android:debug` and `npm run android:release` do sync and build in one go (they call `gradlew.bat`, so Windows only). Other scripts: `npm run sync` (build and `cap sync`), `npm run check` (type check), `npm run dev` (below).

**Names and versions.** The release build is "Floorboard Alpha" (`app-release.apk`), the debug build "Floorboard Alpha Debug" (debuggable, WebView remote debugging through `chrome://inspect`, version name with a `-debug` suffix). Both use the package name `io.github.dumpdog.floorboard`, so one replaces the other. The version (`0.1.0-alpha`) is set in `package.json` and in `android/app/build.gradle` (`versionName`, `versionCode`).

Dev loop: `npm run dev` serves the setup screen in a desktop browser (native plugins are skipped; manual address entry works if the host allows
cross-origin requests, otherwise use the emulator). For a fast edit-run cycle rebuild with `npm run build && npx cap sync android` and reinstall.

**Release signing.** Without a keystore the release APK is signed with the local debug key (fine for installing on your own devices). For your own
key: create one outside the repo (`keytool -genkeypair -v -keystore floorboard.jks -alias floorboard -keyalg RSA -keysize 2048 -validity 10000`),
then create `app/android/keystore.properties` (git-ignored) with `storeFile`, `storePassword`, `keyAlias`, `keyPassword`. Never commit a
keystore or passwords.

**Releasing.** Alpha builds are published by hand as GitHub pre-releases tagged `floorboard-alpha-<version>` (not `v*`, which builds Docker images), with `floorboard-alpha-<version>.apk`, `floorboard-alpha-debug-<version>.apk` and `SHA256SUMS.txt`: steps in [docs/DEVELOPMENT.md](../docs/DEVELOPMENT.md#releasing-the-android-app). CI runs the unit tests and the web build, but does not build the APK.

## Emulator notes

`avdmanager create avd -n floorboard-pixel -k "system-images;android-36;google_apis;x86_64" -d pixel_6_pro`. From the emulator the PC is
`10.0.2.2`; the emulator's own network is `10.0.2.x`, so **Search** cannot see your LAN: type the host address, or type your LAN subnet in
"Other subnet". For a foldable use the `7.6in Foldable` device and `adb emu fold` / `adb emu unfold`.

## Troubleshooting (Windows)

- `JAVA_HOME is not set`: point it at JDK 21. `SDK location not found`: set `ANDROID_HOME`/`ANDROID_SDK_ROOT` or create `android/local.properties` with `sdk.dir=...` (git-ignored).
- Keep the checkout path short (for example `C:\dev\fb`). Native C++ builds hit the 260-character path limit; this app has none, but other tooling can.
- Java source files must be UTF-8 **without BOM**; PowerShell 5 `Set-Content -Encoding utf8` writes a BOM and `javac` then fails with "class, interface, enum, or record expected".
- White or blank screen after `cap sync`: run `npm run build` first; `cap sync` copies `dist/`.
- "Could not reach the host": same network? Host listening on 8095 (`curl http://<host>:8095/healthz` returns `ok`)? Android 16 may ask for the nearby/local network permission on newer builds: allow it.
- Panel shows a dark band under the status or gesture bar: the device's WebView is older than 140 and Capacitor applies native margins. Update Android System WebView.