# Using the panel

A user guide to the Floorboard panel: pages, gestures, per-device settings, layouts, links and what the browser stores. For people who use or install the panel on a wall tablet, a phone or a desktop browser. Setting up the host is in [HOST.md](HOST.md).

The panel is a web page served by the host (`http://<host>:8095/`), also shown inside the Android app ([app/README.md](../app/README.md)). It has no login ([SECURITY.md](SECURITY.md)). The panel looks and works the same everywhere except for the layout, which follows the screen size.

## Layouts (form factors)

The layout is chosen from the window size in CSS pixels (`panel/src/lib/formfactor.ts`) and changes live when you rotate or resize.

| Layout | When | Navigation | Home shows |
|---|---|---|---|
| `tablet` | everything else, including desktop windows; designed for 1280x800 | sidebar on the left | the floor plan (no switch) |
| `phone` | short side under 600 px, portrait | bottom bar | Rooms list, with a Rooms / Plan switch |
| `phone-landscape` | short side under 500 px, landscape | bottom bar | Rooms list, with a Rooms / Plan switch |
| `foldable-open` | both sides at least 600 px, short side under 900 px, aspect ratio at most 1.35; upright with a short side of 600 to 700 px also up to the shape of an open iPhone Duo | bottom bar | floor plan, with a Rooms / Plan switch |

`?form=phone`, `?form=phone-landscape`, `?form=foldable-open` or `?form=tablet` in the page address forces a layout (for testing). The bottom bar of phones and foldables is a normal tab bar: the pages share the bar evenly when they fit. Only when they do not (more pages, a very narrow window) does it scroll sideways (snap, faded edges, the current page scrolled into view); then, in Safari on iPhone and iPad, it leaves room at the right end so the last page can scroll out from under Safari's floating buttons. The tablet has its own choice of [tablet layouts](#tablet-layouts).

## Tablet layouts

Only the `tablet` layout has a choice (set it on the **Status** page, card **Tablet layout**; kept per device):

| Layout | Navigation | Home |
|---|---|---|
| **Sidebar** (default) | sidebar on the left with clock, now playing and weather (one card style, same width as the pages) | plan; a tapped room opens the room popup |
| **Top bar** | a glass bar along the top: clock, pages, favourites, Scenes and Status buttons | plan between two side panels |
| **Bottom bar** | the same bar along the bottom (in Safari on iPad it leaves room for Safari's floating buttons) | plan between two side panels |

**Side panels (Top bar and Bottom bar).** Tap a room on the plan: its controls show in the panels instead of a popup. On a wide screen (1180 px or more) the media and the thermostat below it sit in a panel on the left and the light sliders and scenes on the right; on a narrower one everything is in one right panel. Tap the room again, or the cross, to deselect. The chevron button hides the panel (a round button brings it back); the plan stays the main view. With **no room selected** the right panel shows the weather and / or the active music, set under **Side panel when no room is selected**: Auto (what is playing and the room last controlled), Weather, Media, Both, Nothing. Other pages (Devices, Media, Climate, Security) use the full width. The links `#/room/<id>` select the room.

`?layout=sidebar`, `?layout=top` or `?layout=bottom` forces a layout for one page load (it beats the stored choice). Phones and foldables ignore it; foldables keep their own bottom bar.

## Style themes (Glass and Studio)

Switch between **Glass** and **Studio**, and **Dark** or **Light** color mode, under **Status** -> **Appearance** (per-device overrides are stored in `fb_style` and `hp_theme`). Devices without a local override automatically follow the server-wide default set in `/admin` -> **Panel** and update live when the host broadcasts a change; devices with a local override show a **Use server default** button on the Status page to clear both overrides and follow the host again. `?style=studio|glass` and `?theme=dark|light` override both local and server settings for that page load.

- **Studio** replaces translucent glass and ambient gradients with matte architectural surfaces (cool light grey or charcoal dark), crisp rounded-rectangle corners, and restrained indigo/amber accents.
- On tablets and desktop browsers, Studio uses its own shell: a top header with a bold-hour 24h time display on the top left beside the page title and a circular **Settings** quick-action icon on the top right; a slim left icon navigation rail with **Favorites** at the top above **Home** (simple house icon), **Devices**, **Media**, **Climate**, and **Security**, plus a dynamic **Weather** condition button at the bottom — **pressing and holding any rail icon** (~0.4 s) opens a labeled popout menu; and on Home, a left column for **Media** and **Room controls** beside the floor plan on the right. Tapping a room on the floor plan updates the left column inline instead of opening a modal popup.
- Phones and the native iOS app keep their own bottom or native navigation while adopting Studio's matte light and charcoal dark colors, radii, and controls; in non-folded landscape on the native iOS app, Studio also places Media and Room controls on the left beside the framed floor plan on the right. Inside the native iOS app, **Status** -> **Appearance** -> **iOS navigation** lets you switch per device between **Native iOS** (system tab bar and side strip) and **Studio rail** / **Panel navigation** (Floorboard's own navigation, reloading the page on change).
- The `/admin` web page follows the configured `panel.style` and `panel.theme` live.

## Favourites

Quick actions you pin:

| Favourite | A tap |
|---|---|
| Scene, script or button | runs it (twice if it asks to confirm) |
| Light, fan, switch | toggles it; a fan that is offline opens its popup |
| A room's **all lights off** | switches off the lights of that room |
| Media room | play / pause of its player, else its power |
| Shade, garage door or gate; thermostat | opens its controls; the chip shows the position, or the temperature and what it is doing |
| Lock | opens the lock popup and never unlocks by itself; the chip shows locked, unlocked or jammed |
| **Whole house** | all lights off, all media off, lock all doors, open or close all shades (never garage doors, gates or doors). The chip shows the outcome, with the name of a device that failed |

They show as chips in the top or bottom bar, in the Scenes popup (the round star button, titled "Scenes and favourites", with an **Edit favourites** button) and on the phone Home page under the weather card. Add them from the favourites list (Status page, or Edit favourites), by holding a scene (Devices page, Scenes popup) or from the light's slider popup (hold a light on Devices). The list offers only kinds the home has, and has up and down buttons to reorder; at most 12. A favourite whose item no longer exists is hidden and stays in the list. The star button keeps opening the Scenes popup, so scenes stay reachable on every layout.

## Pages

| Page | Address | What it shows |
|---|---|---|
| Home | `#/home` | the floor plan, or on phones the Rooms list; see below |
| Devices | `#/devices` | filter chips with counts (**All**, Lights, Shades, Climate, Media, Locks, Fans, Switches, Actions; only what the home has, and none when it has a single kind), then a tile grid per room: lights (tap to toggle, hold or `Shift+F10` for the level), fans (tap to open fan + linked light controls), door locks (tap to open), shades, garage doors and gates (tap to open), thermostats and media rooms (tap to open), switches (a row each, with an on/off switch), scenes and actions (tap to recall). The last filter is kept on this device; a link such as `#/devices?type=locks` (`all`, `lights`, `shades`, `climate`, `media`, `locks`, `fans`, `switches`, `actions`) wins over it, and a kind the home does not have shows everything |
| Media | `#/media` | players, now playing, the music library: see [Media](#media) |
| Climate | `#/climate` | one thermostat dial per thermostat. In the navigation only when the host reports a thermostat |
| Security | `#/security` | alarm, door locks, cameras, the floor plan with doors and windows, sensors: [SECURITY.md](SECURITY.md) |
| Status | `#/status` | opened with the round Status button in the top right corner (not in the navigation) |

Other addresses: `#/room/<id>` opens that room's popup over Home (closing it returns to `#/home`); `#/home?floor=<id>` opens the plan on that floor; the old `#/floorplan` still works and means Home.

The top right corner has two round buttons: **Scenes** (whole-house buttons, your favourites, then every scene, script and button: the ones without a room under **House**, the others by room; tap one to run it, twice if it asks to confirm; a scene is highlighted while its lights and devices are as it sets them, and otherwise shows when it last ran, such as `2h ago`, for up to 30 days) and **Status**. A red badge on Status means the host is not reachable; a banner then says that controls are paused until it is back.

The sidebar (tablet) also shows the time and date, a Now playing button when something is playing or paused, the weather chip and the current temperature of up to four thermostats. The Security item marks armed, arming and triggered states with distinct shapes as well as colour and announces the state to screen readers. Modal popups move and trap keyboard focus, restore it on close, and close on Escape or browser Back.

## Home: floor plan

The plan is drawn from your SVG; a room whose lights are on glows warm yellow (the icon or strip of a light that reports a colour or white temperature takes that colour), a speaker badge marks a room with music playing. Format and drawing: [FLOORPLAN.md](FLOORPLAN.md).

| Gesture | Effect |
|---|---|
| tap a room | opens the room popup: media card, horizontal light cards, fan controls, scene chips, thermostat dial |
| tap a light icon or strip | toggles it |
| hold a light icon or strip (0.5 s) | opens its popup: level, and white temperature, colour and effects when the light has them |
| tap a fan icon | opens the fan popup (speed, power, optional presets/oscillate/direction, plus the linked light's controls when the device has one) |
| tap a shade, garage door or gate (its icon, or a door or window linked to it) | opens its popup: position, Open / Stop / Close, tilt. Garage doors and gates ask first, with the action PIN when one is set; Stop never asks |
| tap a lock icon, or a door linked to a lock (the badge beside it shows the state) | opens the lock popup; nothing locks or unlocks from the plan itself |
| tap a media or thermostat icon | opens its popup |
| tap a scene icon | recalls the scene |
| drag, pinch, mouse wheel | pan and zoom (1x to 6x) |
| double-tap | back to the fitted view (also the **Fit the plan** button when there are several floors) |
| swipe up or down (with several floors) | one floor up or down |

**Several floors.** A level indicator (a vertical pill on the right edge) has one button per floor, the highest at the top; a small dot marks a floor with a light on. Tap a floor to jump to it; the floor name shows beside the pill for a moment. The **Fit the plan** button is hidden when there is only one floor (double-tap still resets zoom). A swipe only counts when the plan is at its fitted zoom, one finger is down, it starts off a device and is mostly vertical (longer than 60 px, or a quick flick). On a desktop use Shift + mouse wheel, Page Up / Page Down or the arrow keys. At the top and bottom floor the plan only bounces. The last floor you looked at is remembered per device and plan. Low-power mode and the browser's reduced-motion setting turn the slide and the bounce off.

**Floor plan display and edit mode.** Under **Status** (Settings) -> **Floor plan**, choose how temperatures appear on the plan (**Off**, **In room name** (default), or **Icons**), and press **Edit floor plan** to move devices, switch lights between **Icon** and draggable **Strip line** (straight or multi-corner), link room shapes to rooms, link a door to its lock (tap the door) and add devices; **Save to host** stores the plan for every panel. Details: [FLOORPLAN.md](FLOORPLAN.md#edit-mode). Pills at the top show **N unmatched** (names that do not match the home), **Unsaved draft**, **Newer plan on the host** and **Sample plan (host not reachable)**.

## Home: Rooms list

On phones, and on a foldable when you pick **Rooms**, Home is a list: the whole-house buttons (lights off, media off, lock all, open and close shades; only those with something to do, with live counts), what is playing (with its buttons and volume), the room you last controlled from this device (its lights as compact pills: tap toggles, hold for the dimmer popup; then the setpoint and scenes), your favourites, then one card per room with how many lights are on, the temperature, and what is playing. Tap a card for the room popup; the power button on a card turns all its lights off. With several floors the cards sit under floor headings (highest level first, rooms that are not on the plan under "Other"), each with a **Lights off** button while a light is on there. The **Rooms | Plan** switch in the header changes the view; the choice is remembered for that layout. The tablet layout has no switch and always shows the plan.

## Weather

Weather comes from Home Assistant `weather` entities. It shows as a chip in the tablet sidebar (or as a card in the side panel of the bar layouts) (tap it for the forecast popup) and as one line at the end of the Rooms list (tap it for the forecast). The gear button on the card opens the options of this device:

| Option | Values |
|---|---|
| Weather source | which `weather` entity to show; only offered when there is more than one. Default: the first |
| Show | Hourly and daily (default), Hourly, Daily, Current only |

The card shows the temperature, condition, humidity, wind and pressure, then the next 24 hours and up to 7 days.

## Media

The Media page lists the players the host knows ([MEDIA-HA.md](MEDIA-HA.md), [MEDIA-PLEXAMP.md](MEDIA-PLEXAMP.md)); chips at the bottom switch player when there is more than one.

- **Now playing**: square cover art (as wide as its column, never taller than the page leaves room for; live movie/show posters when Plex, Plezy or Jellyfin plays, crisp built-in TV/Android TV app icons for Netflix, YouTube, SmartTube, Plex, Plezy, Jellyfin, Disney+, Prime Video, Apple TV, Spotify, Twitch, Max, Kodi, Aerial Views and generic TV apps when no cover art is sent, and a placeholder note icon otherwise), title, artist and album, a seek bar, and stop, previous, play/pause, next and repeat buttons. With nothing playing the art area shows the recently played albums (or recently added when there is no history); tap one to play it, the shuffle button plays it shuffled.
- **Volume**: the player's own volume slider (only for players that report one). On a room's media card, a device that can only step its volume (many TVs) has **-** and **+** buttons instead.
- **Power off** (Home now-playing card, top-right): a round power button turns off the TV or amp that is on and plays this player (or every source based zone playing it); for an always-on speaker carrying TV audio it turns off the TV in the same room; for an always-on speaker playing music or a line-in, or a standalone player, it sends stop. It is hidden when nothing is on or playing.
- **Room controls order**: media first, then lights, fans, switches, locks, shades and scenes, then the thermostat. A wide popup puts media in a left column and the thermostat under the lights on the right. A media card shows now playing, the transport buttons, volume and grouping, with the sources or playlists below them.
- **Light colour**: a light with white temperature, colour or effects has a palette button on its card, with a dot in the current colour; it opens the light's popup. Under the level slider are the tabs the light supports: **White** (a temperature slider in Kelvin and presets from Candle to Cool, only those the light can make), **Colour** (hue, saturation and swatches) and **Effects**. They are disabled while the light is off, because setting a colour would switch it on.
- **Watch / Listen** (a room with a TV and a speaker): when nothing plays (no player playing or paused on media, the TV off or on a screensaver / the launcher) the room shows two big buttons instead of a card. **Watch** switches the TV on and shows its card with the Shield remote; **Listen** shows the speaker card. The `Watch / Listen` chip next to the device tabs goes back while nothing plays. Once something plays the room opens on that device. Used in the room popup, the tablet side panels and the Studio left panel; Home only shows now-playing text and opens the room.
- **TV remote**: for a TV player with a remote (`hasRemote`) the card shows a remote while nothing rich plays; the **Remote** button toggles it. It has power, mute, menu and info, a D-pad between volume and channel, then Back, Home, rewind, play/pause, fast forward and captions. Volume and mute go to the media room linked to the TV when it has volume control, else to the TV box. App shortcuts come from `tv.apps` in `players.json`, else from a built-in list; hold one (or press Shift+F10) to hide it on this device, **Restore hidden apps** brings them back.
- **Sound** (Home Assistant speakers that have sound settings): a button on the Media page next to the volume and on the speaker's room card. It opens sliders (bass, treble, levels), choices (speech enhancement) and switches (loudness, night sound, subwoofer...). See [MEDIA-HA.md](MEDIA-HA.md#speaker-sound-settings).
- **Line-in sources** (a turntable on a Sonos Port, `kind: "sonosLineIn"` in players.json): listed at the top of a Sonos speaker's Media page with a turntable icon; playing one shows `Turntable` and the icon in the now-playing card. It is not a speaker and has no room card.
- **Rooms with several media devices** (TV, speaker, turntable): the room popup and side panels show one card at a time with `TV | Speaker` tabs under it, opening on the device that is playing (not a speaker that only carries the sound of a TV that is on), else one that is switched on (a TV first), else one that is paused. Always-on speakers have no power switch.
- **Zones (grouping)**: when rooms have this player as a source, one chip per room shows Playing, Off or what else it plays; tap a chip to add the room to the group or take it out, the small power button switches the room, **All rooms** adds every room and **Group** opens an editor with Apply. Rooms in a group share the player's volume. With Home Assistant speakers that can group (Sonos, LinkPlay) the chips are the other speakers instead: tap one to join it to this speaker or to take it out, **All speakers** joins every one. Always-on speakers have no power button, and each keeps its own volume.
- **Library**: browse playlists, artists, albums, recently added or played, songs, favorites and the queue (for Plexamp, and for Home Assistant speakers through their own browse and the Plex library). Back and Library home move through the levels, **Show N more** pages long lists, and the albums button opens a cover grid with a tab per library section. Sources and folders (Favorites, Plex, My media, Radio Browser, camera sources, plain folders) show the panel's own line icon in a glass tile instead of the brand thumbnail of the source; albums, artists, playlists, tracks and stations keep their cover art. Rows have play and, for playlists, albums and artists, shuffle.
- **Search**: type at least 2 characters (the search runs after a short pause, Enter searches at once); results are grouped into Artists, Albums, Tracks and Playlists. The cross at the right clears the search.
- Playing the Plex library on a Sonos speaker works from the same list: [MEDIA-HA.md](MEDIA-HA.md#plex-library-on-a-sonos).

An offline player shows a notice and returns by itself when the host reaches it again.

## Climate and thermostats

Every thermostat is the same size card (a grid that never stretches a lone card), whatever its mode count or setpoints, with the dial sized from the card. A dial per thermostat: drag a handle on the ring or use the minus and plus buttons; a heat/cool pair has two handles. The mode chips are the modes the thermostat supports. The host keeps its own limits and deadband, so the value after a press can differ from the one you sent. A thermostat with more than one mode besides Off has two buttons: Off, and one with the active mode (while off: the last one used), which opens the list of modes.

The ring covers the thermostat's own temperature range and its colour shows what the equipment does right now: amber while heating, blue while cooling, grey when idle or off, with the same in words ("Heating to 21°", "Idle · 21°") and the humidity when reported. A thermostat that does not report its action shows its mode instead. If it has fan, preset or swing modes, the slider button in the corner of its card opens them; the thermostat popup always shows them. The sidebar marks a heating thermostat with a flame and a cooling one with a snowflake.

## In the app / iPhone Duo

The iOS app shows the panel in a web view and draws the real tab bar and toolbar itself ([NATIVE-BRIDGE.md](NATIVE-BRIDGE.md)). By default (**Native iOS**) the panel has no navigation of its own: Home keeps its Rooms | Plan switch, the weather and now playing are in the side panel next to the plan (tablet form and folds), favourites sit in a slim row on the plan, and the Status page shows **Change server** (any app that defines `FloorboardApp.openSetup`, Android too). Under **Status** -> **Appearance** -> **iOS navigation** (kept per device in `fb_ios_nav`, or forced with `?iosnav=native|panel`), you can also switch to **Studio rail** / **Panel navigation** to hide the system bars and use Floorboard's own navigation (including the full Studio left icon rail and clock header on landscape / tablet-sized views).

- An upright 669x951 inner display counts as `foldable-open`; landscape 951x669 is `tablet` and shows the plan with the side panel of the selected room (or what is playing and the room last controlled).
- With the fold active (book pose): the plan on the left page, the side panel on the right page, Media has the cover on the left and the library and volume on the right, Climate one column of cards per page, Devices the first rooms (with the filters) on the left and the rest on the right, Security the alarm and locks on the left and cameras, floor plan and sensors on the right, Status the connection, appearance and layout on the left and wall display, favourites and errors on the right, popups on the right page. Laptop pose: the same, above and below the fold. On Devices, Climate, Security and Status each page scrolls on its own, so nothing crosses the fold.
- The room shown in the side panel is outlined on the plan.
- All four safe-area edges are respected (`--sa-t/-r/-b/-l`), also with the side strip on the left or right.

## Install on the home screen

Run the panel full screen, without the browser's toolbars (they take space and float buttons over the page), by installing it as a web app. The host serves `manifest.webmanifest` and the icons; nothing is cached by a service worker, so the host stays the source of truth and an update shows at the next open.

- **iPhone and iPad (Safari)**: open the panel, tap **Share**, then **Add to Home Screen**, then **Add**. Open it from the new icon.
- **Android (Chrome)**: menu (three dots), then **Install app** (or **Add to Home screen**).
- The installed panel needs the host reachable over the same address; if the address changes, install it again.
- The **Android app** ([app/README.md](../app/README.md)) is the alternative: it also runs full screen and can be set as a wall panel. The page does its own sizing with CSS container queries and viewport units, so an app shell does not make the layout easier; installing only removes the browser chrome.

## Status page

Connection (host online, transport, message counter, a model summary and **Refresh from host**), Appearance (Style: **Glass** or **Studio**, **Dark** or **Light** color mode, **Use server default** when overriding host defaults, **iOS navigation** inside the native iOS app to switch per device between **Native iOS** and **Studio rail** / **Panel navigation**, and **Low-power mode**: Automatic, Always on, Always off), [Wall display](#wall-display) and recent errors.

**Low-power mode** removes the blur behind popups and all animation (floor slides, bounces, pulsing sensors) and refreshes camera pictures every 10 s instead of 2 s. Automatic follows the browser's reduced-motion setting.

## Wall display

For a tablet that is always on. Everything is on the Status page under **Wall display**, kept per device and off by default.

- **Clock screensaver**: after 1, 2, 5, 10 or 15 minutes without a touch or key, a dark full-screen clock with the date, and if you like the current weather and what is playing. The clock moves a little every minute against burn-in (not in low-power mode). **Preview screensaver** shows it at once.
  - The first touch, click or key only wakes the screen; it never reaches the button underneath.
  - It does not start, and goes away at once, while an alarm is triggered, arming, disarming or in its entry delay, and while a keypad, lock, or shade / garage door popup is open.
- **Night dim**: a dark layer over the panel between two times (22:00 to 07:00 at first; the end may be on the next day; equal times mean never). Full level behind the screensaver, 60% of it while you use the panel, none while an alarm needs attention. It works without the screensaver too. A browser cannot change the screen's backlight, so lower that on the tablet itself if you can.
- **Settings lock**: the Status page and floor plan editing ask for the host's action PIN (set in Admin). Wrong tries count towards the host's limit. They lock again when the screensaver starts (the preview too), after 10 minutes without a touch, on a reload, or with **Lock settings now**; an unfinished floor plan edit stays as a draft. Without an action PIN on the host the lock does nothing. It keeps guests and children out, but it is not strong security: clearing the browser's data removes it, and the Admin page has its own sign-in.

## Addresses and settings kept in the browser

| Address option | Effect |
|---|---|
| `?form=...` | force a layout (above) |
| `?layout=sidebar` / `top` / `bottom` | force the tablet layout for this page load |
| `?style=studio` / `glass` | force the visual style theme for this page load (beats local and server defaults) |
| `?theme=light` / `dark` | force the light or dark color mode for this page load (beats local and server defaults) |
| `?iosnav=native` / `panel` | force native iOS bars or panel navigation for this page load inside the iOS app (beats `fb_ios_nav`) |
| `?lowpower=on`, `off`, `auto` | set low-power mode for this page load (overrides the stored choice) |
| `?ws=ws://host:port/` | connect to another host's state bus (development) |

| `localStorage` key | Holds |
|---|---|
| `hp_theme` | per-device color mode override: `dark` or `light` (absent = follow server default) |
| `fb_style` | per-device visual style override: `glass` or `studio` (absent = follow server default) |
| `fb_ios_nav` | per-device iOS app navigation mode: `native` (default) or `panel` |
| `hp_lowpower` | `auto`, `on` or `off` |
| `fb_home_view` | the Rooms or Plan choice per layout, for example `{"phone":"plan"}` |
| `fb_tablet` | tablet layout and side panel choice: `{"layout":"top","sidePanel":"auto"}` |
| `fb_favourites` | favourite quick actions in order: `[{"k":"scene","id":12},{"k":"house","action":"lightsOff"}]` (`k`: `scene`, `light`, `roomoff`, `media`, `fan`, `cover`, `lock`, `thermostat`, `switch` with an `id`; `house` with an `action`: `lightsOff`, `mediaOff`, `lockAll`, `shadesOpen`, `shadesClose`). Items of an unknown kind are skipped, the rest is kept |
| `fb_devices_filter` | the last filter picked on the Devices page, for example `locks` |
| `fb_weather` | weather options: `{"entity":"<name>","show":"both"}` |
| `fb_wall_display` | wall display options: screensaver, night dim and settings lock (never the PIN) |
| `fb_hidden_tv_apps:<playerId>` | app shortcuts hidden on the remote of that TV: `["com.netflix.ninja"]` |
| `fb_last_room` | id of the room last controlled from this device (Home shows it under the media) |
| `fb_modes` | last mode used per thermostat, shown on its mode button while it is off |
| `hp_floorplan` | the unsaved floor plan draft from edit mode |
| `hp_floor` | the last floor viewed, per plan |

Everything else (the model, the plan) comes from the host on each start; clearing the browser data only resets these choices.
