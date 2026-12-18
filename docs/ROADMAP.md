# Status and roadmap

Where Floorboard is and what comes next, for owners, contributors and coding agents picking up the work. What already changed is in the [changelog](../CHANGELOG.md).

Last updated: 2026-12-10. Nothing is half done: everything that exists is on `main`.

## Where it is

Alpha, in daily development. The server is published continuously as `ghcr.io/dumpdog/floorboard:latest`; there is no versioned server release yet.

| Area | State |
|---|---|
| Server, Home Assistant source, Docker and Unraid | Working on a real home |
| Floor plan, rooms, lights, climate, weather | Working on a real home |
| Media: Home Assistant speakers, Plexamp | Working. Speaker grouping and Plex on Sonos still need a live test |
| Phone and tablet layouts, favourites | Built. Home, Media and Climate reworked after use on an iPhone Duo; iPad checks in progress |
| Several floors | Built, tested on an invented three-floor house only |
| Security tab: alarm, cameras, sensors | Shows live data. Arming and disarming not yet tested on a real alarm |
| Doors and windows on the plan | Built, tested on an invented house only |
| Admin page | Working. The floors and the doors and windows editors have not been saved against a real server yet |
| Home-screen install (web app) | Built, not checked on a real iPhone or iPad |
| Android app (Floorboard Alpha 0.1.0) | Pre-release APK, tested on emulators only |
| iPhone app, with iPhone Duo support | In use on an iPhone Duo. Bars, full screen and scrolling confirmed, open and closed; bent poses not yet checked. Each owner builds and installs it, see below |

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
10. AV rooms (STATE-BUS 1.14) on a real TV: step volume, transport to the streaming box, and the Universal Media Player examples in [MEDIA-HA.md](MEDIA-HA.md#audio--video-rooms-tv--streaming-box--speaker).
11. TV rooms (STATE-BUS 1.15) on a real Shield: the remote keys and app shortcuts (one gentle key press), a paused Cast session while the screensaver is in front, and the Watch / Listen chooser in an audio+video room. Verified only against the mock host and fake Home Assistant tests.

## Next: to build

1. **Active scenes.** Home Assistant does not report whether a scene is active. Read the contents of scenes made in its scene editor, compare them with the current lights (with a small brightness tolerance) and mark matching scenes. Scenes whose contents are not readable can only show when they were last used.
2. **Fold, remaining pages.** Bent like a book, some buttons on Devices, Security and Status sit on the fold (Home, Media, Climate and popups avoid it). Bent like a laptop, Climate, Devices, Security and Status scroll across it. Listed as `KNOWN` in `panel/tools/duo-check/layout.mjs`.
3. **New Android build**, with the next change to the app itself. The 0.1.0 APK works with every server update, because it loads the panel from the server; it only lacks a fix for a broken character after "Checking" and "Searching" on its setup screen.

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
