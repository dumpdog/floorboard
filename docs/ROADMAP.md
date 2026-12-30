# Status and roadmap

Where Floorboard is and what comes next, for owners, contributors and coding agents picking up the work. What already changed is in the [changelog](../CHANGELOG.md).

Last updated: 2026-12-29. Nothing is half done: everything that exists is on `main`.

## Where it is

Alpha, in daily development. The server is published continuously as `ghcr.io/dumpdog/floorboard:latest`; there is no versioned server release yet.

| Area | State |
|---|---|
| Server, Home Assistant source, Docker and Unraid | Working on a real home with zero-restart live reload (`HostRuntime` + `PanelBus.SwapRuntime`) |
| Floor plan, rooms, lights, fans, climate, weather | Working on a real home; Glass and Studio themes (Light and Dark), borderless floor-plan icons, draggable strip lighting (`icon: "strip"`), configurable floor-plan temperatures (`Off` / `In room name` / `Icons`), thermostat action, humidity and fan/preset/swing modes (STATE-BUS 1.20, not yet checked on a real thermostat), horizontal light cards, keyboard-focusable rooms/devices/openings, edit mode in Settings, fans (`fan.*`, STATE-BUS 1.17) with combo fan+light floor-plan markers |
| Media: Home Assistant speakers, TV rooms, Plexamp | Working: media-first room layout, TV/speaker tabs, Watch/Listen chooser, Shield remote, Sonos peer grouping, Sonos Port line-in (`sonosLineIn`), Home now-playing power-off button |
| Wall display: clock screensaver, night dim, settings lock | Built and tested in Chromium on the mock host (`duo-check/wall.mjs`). Not yet tried on a real wall tablet |
| Phone, tablet, foldable layouts, favourites | Built and verified (`duo-check` layout/bridge/touch, mobile vertical-only scroll, modal focus trapping, browser Back closes popups, per-device iOS nav mode on Status) |
| Devices filters, favourites for every device kind and whole-house actions | Built and tested on the mock host |
| Switches and outlets (`ha.switches`, STATE-BUS 1.25) | Built and tested on the mock host and scripted Home Assistant sessions. Not yet tried on a real home |
| Several floors | Built and verified end-to-end against a 2-floor Home Assistant test server (HA floor registry discovery + multi-floor starter SVG generator) |
| Security tab: alarm, cameras, sensors | Shows live data, distinct non-colour-only alarm shapes & VoiceOver/screen-reader state names. Arming and disarming not yet tested on a real alarm |
| Door locks (`lock.*`, STATE-BUS 1.18) | Built and tested on the mock host: Security, room, Devices and phone Home; hold or two-step unlock, off by default. Not yet tested on a real lock |
| Camera detections, zoom and full screen; door locks on the plan (STATE-BUS 1.26) | Built and tested on the mock host and scripted Home Assistant sessions. Not yet tried on a real camera or lock |
| Active scenes and when a scene last ran (STATE-BUS 1.27) | Built and tested on the mock host and scripted Home Assistant sessions. Not yet tried on a real home |
| Doors and windows on the plan | Built with interior/exterior/bifold/garage/window types, keyboard placement (**Add at center** + X/Y fields), and live sensor states; tested on mock and real servers |
| Admin page & 6-step Setup Wizard | Working (`/admin/#/setup/1..6`, live theme sync, overwrite/revert confirmations, honest error + Retry states, dirty-state warnings, 401 edit preservation, `<form>` submit). Restoring `.bak` backups, the Switches card and links into Home Assistant are built and tested, not yet tried on a real home |
| Home-screen install (web app) | Built (`user-scalable=no` removed for browser zoom), not checked on a real iPhone or iPad |
| Android app (Floorboard Alpha) | Pre-release APK (0.1.0); source updated for Android 17 (`targetSdk 37` `ACCESS_LOCAL_NETWORK`), 2x font-scale reflow, DayNight light/dark theme, status-bar theme sync, WebView error recovery, and `floorboard://setup` deep link — needs a new APK release & real device check |
| iPhone app, with iPhone Duo support | In use on an iPhone Duo; source updated for system Light/Dark startup, dynamic WCAG tint colors, cancellable host checks, partial LAN sweep reporting, and VoiceOver tab state announcements — needs reinstall and bent-pose check |

## Next: check on real devices

1. iPhone Safari: Devices tiles no longer show doubled copies while scrolling, and bottom bar labels do not overlap. Neither bug could be reproduced in Chromium, so the fix is a best guess until this passes.
2. iPad: thermostat card and cover art sizes, also with the browser's tab sidebar open.
3. Home-screen install on iPhone and iPad: icon, and the clock and status bar clear of the page.
4. Admin page on a real server: add a floor, place doors and windows, link sensors, save.
5. iPhone app on a real iPhone Duo: the list in [app/IOS.md](../app/IOS.md#what-to-check-on-a-phone).
6. Android app on a real Pixel and Galaxy, and a real fold and unfold.
7. Arm and disarm a real alarm, with the owner present.
8. Turntable as a line-in source on a real Sonos Port (STATE-BUS 1.16): choose it on another speaker (uid lookup, stream uri) and on the Port's own entity, and check the now-playing reads `Turntable`.
9. Speaker grouping and Plex on Sonos, including grouping Home Assistant speakers from the panel.
10. AV rooms (STATE-BUS 1.14) on a real TV: step volume, transport to the streaming box, Home now-playing power-off button, and the Universal Media Player examples in [MEDIA-HA.md](MEDIA-HA.md#audio--video-rooms-tv--streaming-box--speaker).
11. TV rooms (STATE-BUS 1.15) on a real Shield: the remote keys and app shortcuts (one gentle key press), a paused Cast session while the screensaver is in front, and the Watch / Listen chooser in an audio+video room.
12. Companion app updates on real phones (commit `aaabbae`): Android 17 `ACCESS_LOCAL_NETWORK` permission prompt/denial recovery, DayNight system theme & status-bar contrast, WebView error recovery, `floorboard://setup` deep link, and 2x font scale; iOS dynamic tint contrast, system Light/Dark startup, Cancel mid-check, and VoiceOver on Security/Status tabs.
13. Covers (STATE-BUS 1.19) on a real shade and, with the owner watching, a real garage door: position and tilt direction, stop while moving, confirm and PIN. Tested on the mock server only.
14. Group actions (STATE-BUS 1.22) and scripts / buttons (1.21) on a real home: one room's **All off** first; only seen on the mock host so far.
15. Light colour (STATE-BUS 1.23) on real lights: white temperature, colour and an effect on one light, and the tint on the plan. Only seen on the mock host so far.
16. TV remote, volume routing and speaker sound settings (STATE-BUS 1.24) on a real Shield and Sonos: the new keys (mute, captions, channel), one small bass change and back, and that Sonos app changes show up in the Sound popup. Tested on the mock host and scripted Home Assistant sessions only.
17. Camera detections (STATE-BUS 1.26) on real UniFi Protect cameras: the types found, the names of several streams of one camera, and full screen inside the iPhone and Android apps.
18. Active scenes (STATE-BUS 1.27) on a real home: with an administrator token, that a scene made in the scene editor lights up after it ran and goes out when one of its lights changes, and that real lights land within the tolerances.
19. Real-device performance profiling (wall tablets, iPhone Duo, Android WebView) — never profiled on hardware yet; watch Glass backdrop-filter stack and floor-plan SVG glow filters.

## Next: to build

1. **Fold, remaining pages.** Bent like a book, some buttons on Devices, Security and Status sit on the fold (Home, Media, Climate and popups avoid it). Bent like a laptop, Climate, Devices, Security and Status scroll across it. Listed as `KNOWN` in `panel/tools/duo-check/layout.mjs`.
2. **New Android APK release (`floorboard-alpha-0.1.1+`)**, shipping the Android 17 `ACCESS_LOCAL_NETWORK` permission flow, 2x font-scale reflow, DayNight light/dark theme, status-bar theme sync, WebView error recovery, and `allowNavigation` tightening.

## Ideas, not decided

- Motion sensors as markers on the plan (rooms are tinted by Home Assistant area today).
- "Update available" notice on the admin page. The server would have to contact GitHub, so it needs an off switch.
- A server-wide default tablet layout; it is set per device today.
- Alarm notifications on the phone.
- One version number. The panel, server, core and app each have their own.
- A first versioned server release (`v*` tag).

## Needs the owner

- A release signing key for the Android app, before a Play Store release. Moving to it means uninstalling the alpha once.
- `xtool setup` with an Apple ID, and an iPhone on USB, to install the iPhone app: [app/IOS.md](../app/IOS.md#put-it-on-your-iphone). With a free Apple ID it must be reinstalled every 7 days.

## Keeping this file current

Update it in the same change that finishes or adds an item: move finished work to the changelog, correct the table and change the date.
