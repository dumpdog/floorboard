# Changelog

What changed in Floorboard, by area, for people who run or build on it. The state bus protocol has its own version history in [docs/STATE-BUS.md](docs/STATE-BUS.md#change-log); the Android app is released separately (Floorboard Alpha, GitHub pre-releases tagged `floorboard-alpha-<version>`). There is no `v*` release tag yet: the server is published continuously as `ghcr.io/dumpdog/floorboard:latest`, and `/status` shows which build is running.

## Unreleased

**Fold: every page keeps clear of it** (panel only)
- With an iPhone Duo bent like a book or a laptop, Devices, Security, Status and Climate are split over the two pages, and each page scrolls on its own: no button sits on the fold or scrolls across it. Flat displays, phones and tablets look the same as before.

**Active scenes** (STATE-BUS 1.27)
- A scene is highlighted while its lights and devices are as the scene sets them, and the highlight follows live. This works for scenes made in Home Assistant's scene editor and needs the token of an administrator; there is nothing to set up.
- Other scenes in the Scenes popup and the room controls show when they last ran, such as `2h ago`.

**Admin: restore backups, choose switches, links into Home Assistant**
- **Backups** (Admin and Floor plan tabs): restore the previous `config.json`, `players.json`, `floorplan.json` or plan SVG with one click. The two versions swap, so restoring again undoes it, and a damaged backup is refused before anything changes.
- **Switches** (Home Assistant tab): choose the switches and on/off helpers to show (`ha.switches`), with a warning on ones that look like they power network gear, cameras or a fridge, and choose which switches count as lights (`ha.lightSwitches`).
- **Open in HA** links next to entities lead to Home Assistant's entity settings.
- The Setup Wizard and **Test connection** also count locks, shades and covers, switches, and scripts and actions. Locks and covers can be excluded in the wizard.

**Camera detections, zoom and full screen; door locks on the plan** (STATE-BUS 1.26)
- Cameras show what their own sensors see: person, vehicle, animal, package and motion, as badges on the Security tab (active, or in the last 15 minutes) and as a list in the live view. They are found by Home Assistant device, with nothing to set up.
- The live view zooms to 2x and 3x (buttons or double-tap, drag to look around) and has a full screen button that also works in web views without the Fullscreen API.
- Several streams of one camera no longer share a name: `Yard (High)`, `Yard (Medium)`.
- A door on the floor plan can be linked to its lock (`lock` / `lockEntity`, or tap the door in the panel's edit mode). A badge shows locked, unlocked or jammed; a tap opens the lock popup and never unlocks by itself.

**Switches and outlets** (STATE-BUS 1.25)
- `switch.*` and `input_boolean.*` entities that match `ha.switches` appear in their room and on Devices with an on/off switch. Nothing appears until you choose it; config and diagnostic entities are never shown, and switches shown as lights stay lights.

**Full TV remote, your own app shortcuts and speaker sound settings** (STATE-BUS 1.24)
- The TV remote has power, mute, menu, info, volume, channel, rewind, fast forward and captions. Volume and mute go to the speaker that makes the room's sound when Floorboard knows it, else to the TV box.
- Choose the app shortcuts per TV with `tv.apps` in `players.json`. Hold a shortcut (or press Shift+F10) to hide it on one device; **Restore hidden apps** brings it back.
- A **Sound** button on Home Assistant speakers that have sound settings: bass, treble, balance, sub and surround levels, loudness, night sound, speech enhancement, subwoofer, surround and crossfade. They are matched by Home Assistant device, so entity names do not matter.

**Wall display mode** (panel only, per device, off by default)
- **Clock screensaver:** after 1 to 15 idle minutes a dark clock with the date, and optionally the weather and what is playing, covers the panel and drifts a little against burn-in. The first touch or key only wakes the screen. It never covers an alarm that is triggered, arming or in its entry delay, nor an open keypad, lock or shade / garage door popup.
- **Night dim:** a dark layer between two times you choose, lighter while the panel is in use and gone during an alarm. A browser cannot change the backlight itself.
- **Settings lock:** the Status page and floor plan editing can ask for the host's action PIN. A convenience guard for guests and children, not strong security.

**Device filters and more favourites** (panel only)
- The Devices page has filter chips with counts for the kinds of device the home has. The choice is remembered per device, and `#/devices?type=locks` links straight to one kind. Switches show there too, one tap to toggle.
- Favourites can now also be fans, switches, shades and garage doors, locks, thermostats, and whole-house actions (all lights off, all media off, lock all, open or close all shades). Chips show the live state; locks, covers and thermostats only open their controls, so a tap never unlocks or opens a door.

**Light colour, white temperature and effects** (STATE-BUS 1.23)
- Lights that support it get **White** (Kelvin slider and presets), **Colour** (hue, saturation and swatches) and **Effects** tabs in their popup, and a palette button on their card in room controls. The tabs are disabled while the light is off, so browsing them never switches it on.
- On the floor plan the icon or strip of such a light glows in its own colour; other lights and the room glow stay warm yellow.

**Quick actions and whole-house buttons** (STATE-BUS 1.21 and 1.22)
- Home Assistant scripts and buttons can sit next to the scenes. Choose them in Admin, Home Assistant, **Quick actions**; none show until you do. A script shows a spinner while it runs, and actions marked **Confirm** ask for a second tap everywhere they appear.
- Whole-house buttons at the top of the Rooms view and the Scenes popup: lights off, media off, lock all, open and close shades, with live counts. Garage doors, gates and doors never move with the shades, and there is no unlock-all. If a device fails, its name is shown.
- **Lights off** per floor in the Rooms view, and **All on** / **All off** in rooms with two or more lights.

**Complete climate** (STATE-BUS 1.20)
- Thermostats show what they really do (heating, cooling, idle, off) in words and colour, current humidity, and their own temperature range; the sidebar marks active ones with a flame or snowflake.
- Fan, preset and swing modes can be changed from the Climate page (slider button on the card) and the thermostat popup, for thermostats that have them.
- **Fix:** a setpoint outside the thermostat's own limits is now refused by the host.

**Shades, blinds, garage doors and gates** (STATE-BUS 1.19)
- Home Assistant `cover.*` entities appear in Room controls, on Devices and on the floor plan, with a popup for position, Open / Stop / Close and tilt. A room with two or more shades gets an "All shades" row.
- Garage doors, gates and doors are guarded: opening needs `security.allowOpenAccess`, a confirmation and the action PIN when one is set; closing needs a confirmation; Stop is always one tap.
- Floor plan: `shade` and `lock` devices are matched and drawn with their state, and an opening can name a `cover` / `coverEntity`.

**Door locks** (STATE-BUS 1.18)
- Home Assistant `lock.*` entities show on the Security tab, in room controls, on Devices, and as one line on the phone Home screen (for example "All locked" or "Front Door unlocked").
- The lock popup locks with one tap. Unlocking is off by default (`security.allowUnlock`), needs a one second hold or a two-step confirmation, and the action PIN when one is set. The panel waits for the lock to report its new state and says so when it does not.

**Floor plan polish, horizontal light cards, strip lighting, and media-off cleanup** (no bus change)
- **Horizontal light cards:** room and light popups now stack full-width horizontal cards (name, state, amber toggle switch, and a thick horizontal pill brightness slider for dimmable lights) instead of narrow vertical columns.
- **Borderless floor-plan icons & strip lights:** device markers on the floor plan drop their circular border to show clean bare icons; lights can now be switched in edit mode to a draggable **Strip line** (`icon: "strip"` with `x2`/`y2` or multi-corner `points` in `floorplan.json`).
- **Floor-plan temperatures & cleaner chrome:** Status / Settings -> **Floor plan** adds a **Temperature on floor plan** mode (**Off**, **In room name** [default], or **Icons**) and moves **Edit floor plan** into Settings; the plan-fit / floor button is hidden when there is only one floor.
- **Media power-off fix:** when all configured TV/box `appEntities` are off, `TvOverlay` now reports `stopped` / `tvIdle` instead of surfacing lingering Plex/Jellyfin playback on a speaker still on `TV` input; `MediaRoomCard` hides playback controls and timers while powered off, `mediaPower(false)` stops the linked player optimistically, and AV rooms return to **Watch / Listen** when quiet.

**Fan popup matches the light popup** (no bus change)
- The fan popup now has the form of the light popup: a tall speed slider (notched for fans with fixed speeds), state and round button, with the linked light beside it and presets, oscillation and direction below. Fixes the grey square-cornered box behind the controls in the Studio look, and gives the tall on/off switch of non-dimmable lights the same corners as the sliders there.

**Fans and combo fan+light devices** (STATE-BUS 1.17)
- Home Assistant `fan.*` entities are now first-class `fan` items (`snapshot.fans`, `fan.power`, `fan.speed`, `fan.preset`, `fan.oscillate`, `fan.direction`), appearing separately from their light across Room controls, Room focus, Rooms home cards, Devices, Status, and Admin.
- Fans on the same Home Assistant device as a `light.*` (such as Bond Bridge ceiling fans) automatically link `lightId`; `floorplan.json` accepts `kind: "fan"` (and optional `light` override) to draw a fan icon on the plan (spinning blades when on, warm glow when the linked light is on) that opens a combined Fan + Light popup when tapped.
- Lights now report `dimmable` (`false` for `onoff`-only lights and wall switches): `light.set` skips `brightness_pct` for non-dimmable lights, and Room controls show a clean switch pill instead of a dimmer slider.

**Accessibility, contrast, destructive-action safety, and Android 17 readiness** (no bus change)
- **Main panel:** modal popups now move, trap, and restore keyboard focus, mark the background `inert`, and close on browser Back; arrow keys on sliders no longer switch floors; keypad `Enter` no longer submits focused digit buttons; floor-plan rooms, devices, and security openings are keyboard-focusable with live state labels; **Discard edits** asks confirmation and failed plan loads offer **Retry**; Glass Light floor-plan walls/labels, the light-theme edit drawer, dial tracks, and Studio Light/Dark status & accent contrast now meet WCAG contrast; Media falls back to scrolling at 200% zoom (`960×540`) with `>=44 px` touch targets; alarm indicators use distinct shapes and screen-reader state names; `user-scalable=no` removed; dismissing `WelcomeSetup` shows a return bar to finish setup.
- **Admin & Setup Wizard:** generating a starter plan over a custom plan, reverting stored `floorplan.json`, and overwriting an existing SVG now ask confirmation; Step 6 reports true per-step status instead of claiming success when skipped; failed API calls render inline errors with **Retry** instead of empty/sample fallbacks; Doors & Windows editor supports keyboard selection, **Add at center**, numeric X/Y positioning, edge-safe mobile rotate handles, and cleans up its `keydown` listener; wizard steps live in `#/setup/1..6`; tabs are links; `<form>` Enter submission, dirty-state warnings, 401 edit preservation, inline Undo, focus/scroll preservation, sticky header, and full accessible field labels added.
- **Companion apps (Android & iOS):** Android 17 (`targetSdk 37`) declares and requests `ACCESS_LOCAL_NETWORK` with a dedicated recovery state; launcher buttons/inputs wrap cleanly at 2× font scale and follow system Light/Dark mode; Android syncs status-bar icon contrast with the panel theme, adds WebView error recovery, registers `floorboard://setup`, and restricts `allowNavigation` to local hosts; iOS follows system appearance until the panel sends a theme, uses high-contrast dynamic tint colors, cancels in-flight checks on Cancel, reports partial LAN discovery sweeps honestly, and exposes Security/Status tab states to VoiceOver.

**Power-off button on the Home now-playing card** (no bus change)
- A round power button in the top-right corner of the compact now-playing card switches off what plays: the TVs or amps that are on and play that player, the zones of a multi-room system, or, for an always-on speaker carrying TV audio, the TV in its room. An always-on speaker playing music or a line-in, or a standalone player, is stopped instead. The button is hidden when there is nothing to switch off. Logic: `playerPowerOff` in `panel/src/lib/model.ts`.

**Compact lights on the Home focus card** (no bus change)
- The room last controlled, on Home, shows its lights as small pills (name and on / off) instead of a slider and percentage per light. Tap toggles the light; hold (or right-click / the context-menu key) opens the dimmer popup. Up to six pills show, the rest behind "N more lights".

**TV rooms: Watch / Listen, Shield remote, foreground app wins** (STATE-BUS 1.15)
- A room with a TV and a speaker shows **Watch** and **Listen** buttons while nothing plays; Watch turns the TV on and shows its card, Listen the speaker.
- The TV card has a remote (D-pad, OK, Back, Home, play/pause, app shortcuts) for Android TV boxes through the Home Assistant remote entity (`player.tvKey`, `player.tvLaunch`, `hasRemote`).
- Fix: a paused Cast session (a podcast left paused) no longer hides the app really in front on the Shield. A screensaver or launcher counts as idle (`tvIdle`), not as now playing.

**Turntable on a Sonos Port is a source, not a speaker** (STATE-BUS 1.16)
- `players.json` entries with `kind: "sonosLineIn"` are no longer players and no longer show as a room media device. They appear at the top of every Sonos speaker's Media page as a source (turntable icon); choosing one plays the Port's line-in on that speaker (`x-rincon-stream:<RINCON uid>`, or join the Port group and select Line-in when the uid is unknown).
- A speaker playing it reads `Turntable` with the turntable icon, not `Line-in` or a raw stream uri. New command `player.playSource`, snapshot `sources`, `player.sourceId` / `sourceIcon`.
- Admin, Speakers: **Line-in source** checkbox on a Home Assistant entry. Mock host data and [MEDIA-HA.md](docs/MEDIA-HA.md#turntable-and-other-line-in-sources-sonoslinein) updated.

**Room controls: media first, no sideways scrolling on phones** (no bus change)
- A room now shows media first, then lights and scenes, then the thermostat. A wide popup has media on the left and the thermostat under the lights; the split tablet panel reads **Media and climate**.
- The media card has now playing, transport and volume at the top and sources / playlists below them. With several media devices the switcher sits under the card.
- A room opens on the TV when it is on and the speaker only plays its sound; a TV that is on wins over other devices that are on, and a paused speaker over a TV that is off.
- Phones only scroll up and down: room popups, pages and side panels no longer pan sideways, and long chip names wrap.

**AV rooms: TV and speaker tabs, Sonos grouping, step volume** (STATE-BUS 1.14)
- A room with several media devices shows `TV | Speaker` tabs with one card at a time (TV icon for `device_class: tv`), opening on the device that is playing.
- Home Assistant speakers that can group (Sonos, LinkPlay) have **Group**, Zones chips and the zones editor; no Control4 or shared source needed.
- Devices that only step their volume get **-** / **+** buttons (`media.volumeStep`); always-on speakers no longer show a power switch that snaps back.
- Home shows track, artist or TV app for Home Assistant rooms (`playerId`); transport during TV viewing goes to the streaming box or Plex / Jellyfin instead of the speaker.
- [MEDIA-HA.md](docs/MEDIA-HA.md#audio--video-rooms-tv--streaming-box--speaker): guide with Universal Media Player examples.

**Per-device iOS navigation mode on Status** (no bus change)
- Native iOS app users can now switch per device under **Status** -> **Appearance** -> **iOS navigation** (`fb_ios_nav`, `?iosnav=native|panel`) between **Native iOS** (default system tab bar and side strip) and **Studio rail** / **Panel navigation** (Floorboard's own navigation, including the Studio left icon rail and clock header, plus folded Book/Laptop support). Changing the option persists locally and reloads the page so UIKit hides or restores its bar overlays and safe-area insets cleanly while keeping `modal` and `theme` bridge updates active.

**Guided new-user setup wizard, live host reload, multi-floor starter plans, Rooms-first mode, and Welcome screen** (STATE-BUS 1.13)
- **Panel first-run Welcome screen**: unconfigured hosts now present a clean **Welcome to Floorboard** screen with a direct link to `/admin/#/setup` (or manual file instructions when admin is disabled) and a **Preview sample floor plan** option, automatically clearing live as soon as Home Assistant connects. The Status page also adds an **Open Admin & Setup** button when admin is enabled.
- **Guided 6-step Setup Wizard (`/admin/#/setup`)**: auto-launches on first admin sign-in (and re-runnable anytime from **Overview → Run Setup Wizard**): (1) Connect Home Assistant with Docker `localhost` warning and token guide; (2) HA floor & room discovery with click-to-exclude entity filtering; (3) Speakers & automatic same-room TV / Shield / Plex Now Playing linking; (4) 1-click single or multi-floor starter floor plan generator, multi-floor custom SVG upload with automatic room matching, or **Rooms view**; (5) live interactive **Studio** / **Glass** and **Dark** / **Light** preview cards plus alarm permissions; (6) active setup summary.
- **Live in-process reload**: saving Home Assistant settings, `ha.exclude`, secrets (`ha-token`, `plex-token`, `crestron`), `players.json`, or security permissions in `/admin` now reloads the host runtime live with zero container restart and pushes fresh snapshots to open panels.
- **Rooms-first mode (`panel.homeMode`) & `hostState` (`STATE-BUS 1.13`)**: new server-wide `panel.homeMode` (`"plan"` or `"rooms"`, configurable in `/admin` -> **Panel** and the Setup Wizard) lets tablets and foldables open straight to the Rooms view unless overridden locally, alongside additive `hostState` on snapshots and live `hostState` broadcasts.

**Studio iOS layout polish, Admin theme sync, and Studio header hour weight** (no bus change)
- Native iOS app in **Studio** (`.app.bars.native`, non-folded): places Media + Room controls on the left (with a left-pointing collapse chevron and top-left expand handle) and frames the floor plan on the right in a rounded Studio stage card, while preserving Book and Laptop folded page layouts.
- `/admin` theme sync: `GET /api/admin/session` now includes `panel: { style, theme }` so `/admin` (including setup and sign-in screens) matches the configured Glass/Studio and Dark/Light theme on load and updates live immediately when saving on `/admin` -> **Panel**, with tailored styling across all four theme combinations (including the Doors and windows floor plan editor).
- Studio header clock: hour weight now matches the adjacent page title (`600`, using `--font-head`) while minutes stay lighter (`400`).

**TV / Shield Now Playing app icons and Admin Speakers linking** (STATE-BUS 1.12)
- Now Playing surfaces (`NowPlayingCard`, `MediaPage`, `MediaRoomCard`, and Glass `Sidebar`) now display built-in square vector app icons for active TV / Android TV apps (Netflix, YouTube, SmartTube, Plex, Plezy, Jellyfin, Disney+, Prime Video, Apple TV, Spotify, Twitch, Max, Kodi, Aerial Views, plus a clean TV fallback) whenever a player reports `appId` / `appName` without `artUrl`, seamlessly switching to live movie/show poster art when `artUrl` is present.
- `/admin` -> **Speakers**: Home Assistant speaker rows now include a collapsible **TV / Shield now playing** section (with a `linked` badge when configured) to edit `tv.appEntities`, `tv.mediaEntities` (wildcard `*` supported), and optional `tv.sources`.

**Studio theme and server-wide default theme** (STATE-BUS 1.11)
- New matte architectural **Studio** style theme alongside classic **Glass** (`Status` > **Appearance**, `?style=studio|glass`, persisted in `fb_style`), with cool light-grey and lifted neutral charcoal-dark palettes, crisp corner radii, and clean light/dark floor plan styling (`studio.css`).
- Studio desktop/tablet shell: top header with bold-hour 24h time display on the top left beside the page title and circular Edit (Home floor plan only) and Settings icons on the top right; slim left icon navigation rail with **Favorites** at the top above **Home** (simple house icon), Devices, Media, Climate, and Security, plus a dynamic **Weather** icon at the bottom (pressing and holding any rail icon opens the labeled popout menu); and left Media + inline Room controls beside the floor plan on Home (tapping a room highlights it and updates the left column inline without opening a modal popup).
- Server-wide default panel style and color mode (`STATE-BUS v1.11` `panelDefaults` on `snapshot` and live `panelDefaults` broadcasts): configure defaults live from `/admin` -> **Panel** without restarting. Panels resolve `queryParam > localStorage override > serverDefault > fallback`, update live when following the server default, and offer **Use server default** on the Status page to clear per-device overrides.
- Phones and native iOS keep their own navigation while inheriting Studio colors, matte cards, and radii; `?theme=dark` is now supported alongside `?theme=light` as a page-load override.

**Admin floor plan layout and open-plan room strokes** (no bus change)
- Admin Floor plan > Floors rows now stack floor metadata and Delete above the Name, Level, and Short fields so long floor IDs or SVG paths never overlap inputs; long filenames and pills in other admin rows wrap cleanly, and the Doors and windows hint includes `bifold`.
- Floor plans with an explicit `#walls` layer no longer draw `.room` polygon strokes across open-plan boundaries in the panel or admin editor, while keeping `.room.yard`, `.room.sel`, and `#walls`-less fallback strokes.

**Bifold and interior doors** (no bus change)
- `floorplan.json` openings gain `door-bifold` ("Bifold door"): slim wall gap and V-shaped folded leaf (`flip` mirrors the fold side), supported in host validation, panel rendering, and the admin Doors and windows editor.
- `door-interior` now draws a slim filled wall gap (thinner than exterior doors and windows) instead of bare jamb lines so openings read clearly across solid interior walls.

**Panel after the first use on an iPhone Duo** (no bus change)
- Home: the focus is what is playing and then the room last controlled from this device, with its controls; the same two cards fill the side panel (setting Auto). The weather is one line at the end of the list.
- Scrolling: a vertical swipe that starts on a slider or a thermostat ring scrolls the page and changes nothing. Sliders react to a sideways drag or a tap, the thermostat ring only to its handles.
- Media on phones: one scroll area for the whole page, volume and zones directly under the buttons, a low strip instead of an empty square when there is no cover, no seek bar for sources without a length, no drop shadows between the panels.
- Climate on phones and in the app: small cards with the ring beside its buttons.
- Thermostats with several modes have the same two buttons as the others: Off, and one with the active or last used mode that opens the list.
- Repeatable browser checks for the Duo sizes and poses in `panel/tools/duo-check`, and the usbmuxd patch for installing from WSL in `app/ios/tools`.
- No scrollbars on touch screens. In the app, pages scroll to the edge of the screen instead of being cut off at the safe area.

**iPhone app**
- New native app in `app/ios` (Swift, built with xtool on Linux or WSL): finds and remembers the host, shows the panel with the system's tab bar and toolbar, and tells the panel where the fold of an iPhone Duo is. Replaces the prepared Capacitor iOS project. First run on an iPhone Duo 2026-12-09. See [app/IOS.md](app/IOS.md).

**iOS app shell / iPhone Duo** (no bus change; [docs/NATIVE-BRIDGE.md](docs/NATIVE-BRIDGE.md))
- Bridge to the iOS shell (`lib/native.svelte.ts`): tabs, toolbar, modal and theme messages (deduplicated, capped), tab, toolbar and layout events. With `nav` the panel draws no navigation of its own.
- Fold aware layouts: plan and side panel on the two pages, Media cover and library, Climate one card per page, popups on the second page; state survives fold and rotation without remounting.
- Safe areas: `--sa-t/-r/-b/-l` everywhere, all four edges, in every form factor and popup (left and right were ignored before).
- Form factor: an upright near-square display with a 600-700 px short side is `foldable-open` (was `tablet` with a 300 px sidebar).
- Duo sizes: Climate shows two cards per row at 951 px, Media art stays square without page scroll, hit targets are 44 px in the app, the level indicator no longer covers a narrow plan.
- Status page: **Change server** when the app offers it; the selected room is outlined on the plan.

Everything after the Floorboard Alpha 0.1.0 app release (commit `337d2e6`).

**Panel polish from iPad testing** (no bus change)
- Climate: every thermostat card is the same size (fixed-width grid columns, equal row heights, dial sized from the card with container query units); a lone card no longer stretches.
- Media page: the cover is always square and sized to leave room for the transport bar without scrolling; the now-playing column is `clamp(320px, 32vw, 520px)` wide and the library gets the rest. The no-art placeholder is square too.
- Bottom bar: the pages share the bar evenly when they fit (no empty tail); it scrolls only when they do not, and only then reserves room for Safari's floating buttons.
- Media library: sources and folders (Favorites, Plex, My media, Radio Browser, camera sources) get the panel's own line icons in a glass tile instead of brand thumbnails (`lib/media-icons.ts`); new `library` and `radio` icons.
- Installable web app: `manifest.webmanifest`, icons, Apple and Android meta tags (standalone display, translucent status bar); safe-area top inset in the sidebar layout. No service worker. See [docs/PANEL.md](docs/PANEL.md#install-on-the-home-screen).
- Mock home host: `FB_MOCK_THERMOS=1..5`, `FB_MOCK_ART=none|tall`, and a media browse top level with brand thumbnails.

**Panel layouts and fixes** (no bus change)
- Phone bottom bar is one scrollable row (snap, faded edges, active page scrolled into view); no more "More" menu.
- Devices page: tiles can no longer grow past their cell or overlap (long names clamp to two lines and break), the pressed look no longer sticks after a scroll.
- Sidebar: the now-playing and weather cards share one style and width with a fixed gap.
- Media page: clean cover art with title, artist and seek bar on a gradient at its foot; the transport buttons sit below the art.
- Tablet layouts **Top bar** and **Bottom bar** (Status page, `?layout=`): navigation bar, room controls in side panels, weather or music when no room is selected.
- Favourites (`fb_favourites`): scenes, lights, room all-off and media rooms as chips in the bars, the Scenes popup and the phone Home page.
- New mock host `panel/tools/mock-home-host.mjs` (full invented house with media, weather and thermostats).

**Floors** (floor plan format, no bus version change)
- `floorplan.json` floors may carry an optional `level` (-9 to 99, 0 = ground) and a short label, validated by the host.
- Panel: level indicator on the plan, swipe, Shift + wheel, Page Up / Page Down or arrow keys to change floor, the last floor is remembered, `#/home?floor=<id>` deep link, Rooms list grouped by floor.
- Admin page: **Floors** card (name, level, short label, delete) and **Add a floor** from an SVG.

**Doors and windows** (STATE-BUS 1.10)
- Security sensors carry `entityId` and `changed` (time of the last state change).
- `floorplan.json` gains optional `openings[]` (exterior, interior and garage doors, windows) linked to a sensor by name or entity id, validated by the host.
- Security tab shows the floor plan with live state: closed, open, open while armed, offline, no sensor. Motion tints rooms; sensors without an area show the plan room of their opening.
- Admin page: **Doors and windows** editor (add, drag, snap to walls, resize, rotate, flip, link a sensor) and the `GET /api/admin/security/sensors` route.

**Documentation and tooling**
- AGENTS.md: how to check for and apply updates for each install type.
- New: user guide ([docs/PANEL.md](docs/PANEL.md)), [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md), this changelog, a complete route, command-line and configuration reference in [docs/HOST.md](docs/HOST.md), and a documentation index in the README.
- Docs corrected: entities without an area are shown under "Unassigned" (only media players need an area), published image tags are `X.Y.Z` (no `v`), the media entity fields on the bus (`canVolume`, `canMute`), thermostat devices on the plan work.

## 0.1.0

First version. Host 0.1.0, STATE-BUS 1.0 to 1.9, app 0.1.0-alpha.

**Host** (.NET 8, one container, port 8095)
- Serves the built panel, the state bus over WebSocket (`/ws`), floor plans (`/api/floorplans/...`), album art (`/api/art/...`), camera pictures and streams (`/api/camera/...`), `/status` and `/healthz`.
- Home Assistant source: lights, light-like switches, scenes, thermostats, media players (with audio groups), cameras, alarm panels, door/window/motion and other security sensors, weather with forecasts. Rooms come from Home Assistant areas; `ha.exclude` hides entities; reconnects by itself.
- Media: Home Assistant speakers (Sonos, WiiM and others, with browse and search), native Plexamp player, Plex library browsing and search, the Plex library played on a Sonos speaker, Sonos Favorites, grouping and group volume.
- Security: alarm arm and disarm with a code that is never stored or logged, `security.allowArm` / `allowDisarm` switches, camera snapshot and MJPEG proxy that keeps the Home Assistant token on the host.
- Floor plans stored in the data folder with validation, backup of the previous file, revision counter and live reload of every panel; SVGs sanitised on upload.
- Admin page at `/admin` (password, sessions, rate limit, CSRF header): settings, write-only secrets, speakers, floor plans, logs, restart. Can be turned off.
- Optional Crestron Home source (`"source": "crestron"`).
- Docker image for amd64 and arm64 published to GitHub Container Registry by CI; Unraid template and deploy script; build id in `/status`.

**Panel** (Svelte 5)
- Floor plan with glowing rooms, lights, speakers, thermostats and scenes; pan and zoom; edit mode with save to the host.
- Pages: Home, Devices, Media, Climate, Security, Status. Room, light, thermostat, media, scenes, camera, keypad and weather popups.
- Layouts for tablets, phones (portrait and landscape) and unfolded foldables, with a Rooms / Plan switch on phones.
- Weather chip and card with hourly and daily forecast and per-device options.
- Media page: now playing, transport, seek, volume, zone grouping, library browsing, search, recently played covers.
- Dark and light themes, low-power mode.

**State bus**: 1.0 first version; 1.1 art route and player deltas; 1.2 floor plans on the host; 1.3 thermostats; 1.4 shuffle on play and cleaned names; 1.5 player search; 1.6 audio groups; 1.7 Home Assistant players; 1.8 security (cameras, alarms, sensors); 1.9 weather.

**Android app** (Floorboard Alpha 0.1.0-alpha)
- Finds the host by probing the local subnet, or takes a typed address; remembers it and loads the host's own panel.
- Plain http only for local addresses; keep-screen-on option; launcher shortcut "Server settings"; foldable friendly; debug build "Floorboard Alpha Debug".
- iOS project prepared, not built yet ([app/IOS.md](app/IOS.md)).
