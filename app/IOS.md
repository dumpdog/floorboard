# iOS app

How the iPhone app works, how to build it and how to put it on a phone, for developers and coding agents. No Mac is needed: it is a Swift package
built with [xtool](https://github.com/xtool-org/xtool) on Linux or in WSL on Windows.

State: it builds, its logic is tested and it runs on an iPhone Duo (iOS 27.3): system bars in the side strip and full screen, closed and open. The bent poses
have not been checked on a phone yet; see [What to check](#what-to-check-on-a-phone).

## What it is

A native shell of its own, separate from the Android (Capacitor) app. It finds your host, remembers it and shows the host's own panel in a web view, so
the panel always matches the server.

- **The bars are Apple's.** The panel tells the app which pages and buttons exist; the app shows them in a real tab bar and toolbar. UIKit then places them
  as in any other app: at the bottom and top on an iPhone, in the strip at the side on an iPhone Duo. Needs iOS 26; before that, and on an iPad, the panel
  draws its own navigation as in a browser.
- **The fold is known, not guessed.** On iOS 27.1 the app reads the system's reserved regions and passes the position of the fold to the panel, which keeps
  the two halves apart while the phone is bent. No device names or sizes are in the code.
- **What passes between app and panel** is in [docs/NATIVE-BRIDGE.md](../docs/NATIVE-BRIDGE.md). An older host without it still works, with the panel's own navigation.

| Path (in `app/ios/`) | What |
|---|---|
| `Sources/Floorboard/PanelViewController.swift` | web view, bars, safe area, fold |
| `Sources/Floorboard/Setup.swift` | setup, connecting and "not answering" screens (SwiftUI) |
| `Sources/Floorboard/RootViewController.swift`, `App.swift` | which screen shows; app start, quick action, `floorboard://setup` |
| `Core/` | logic without UIKit: addresses, discovery, host check, bridge messages. Tested with `swift test` on Linux, also in CI |
| `Info.plist`, `xtool.yml`, `Package.swift`, `build.sh` | app settings and build |

The address rules in `Core` are the same as the Android app's (`app/src/lib/url.ts`, `subnet.ts`): change both.

## Build

You need Linux or WSL with Swift, xtool and the iOS SDK set up by `xtool setup` (it takes the SDK from an `Xcode.xip` you download from Apple). iPhone Duo
support needs the **iOS 27.1 SDK** or newer. Keep the checkout in the Linux file system, not under `/mnt/c`.

```sh
cd app/ios
./build.sh                  # tests, then a debug build: "Floorboard Alpha Debug"
./build.sh release          # "Floorboard Alpha"
```

The app is written to `app/ios/xtool/Floorboard.app`.

**SDK version.** iOS looks at the SDK version recorded in the binary and gives apps from before 27.1 a smaller, compatibility layout on an iPhone Duo. Linking on
Linux records the deployment target (17.0) instead, so `Package.swift` states it, and `build.sh` fails if it is wrong. After installing a newer SDK change it in
`Package.swift` and in the `DT...` keys of `Info.plist`.

## Put it on your iPhone

Do these yourself; a coding agent must not handle your Apple ID.

1. **Once:** `xtool setup` in your own terminal, and sign in. A free Apple ID works.
2. **Once:** on the iPhone, Settings, Privacy & Security, **Developer Mode** on, and restart. The switch may appear only after a computer has tried to install an app.
3. Connect the iPhone by USB, unlock it and tap **Trust**.
4. **WSL only:** in PowerShell as administrator: `usbipd list`, then `usbipd bind --busid <ID>` (once) and `usbipd attach --wsl --busid <ID>` (each time you plug in).
   `idevice_id -l` in Linux must then show the phone.
5. `./build.sh release install`
6. **Once:** on the iPhone, Settings, General, **VPN & Device Management**, and trust your developer profile.
7. Open Floorboard and allow **Local Network** access when iOS asks; without it the app cannot reach the host.

With a free Apple ID the app stops opening after **7 days**; run step 5 again. Its settings stay.

### When the install fails

- **`Device busy (exported)`** from `usbipd attach`: Windows is using the phone. Run `Stop-Service "Apple Mobile Device Service"` as administrator and attach again.
- **Stuck at `[Connecting] 100%`** in WSL: `usbmuxd` ends each large packet with an empty USB packet, which gets lost between usbipd and WSL; the phone then rejects the upload
  (`journalctl -u usbmuxd` shows `message was too large`). Seen with usbmuxd 1.1.1. It needs a usbmuxd that never sends a packet whose size is a multiple of 512:
  [`ios/tools/usbmuxd-wsl.patch`](ios/tools/usbmuxd-wsl.patch), steps below.
- **`maximum number of installed apps`**: a free Apple ID allows three self-installed apps on a phone. Delete one.

#### Building the patched usbmuxd (WSL)

This replaces a system service, so let the owner decide. The distribution's own usbmuxd stays in place.

```sh
sudo apt install build-essential autoconf automake libtool pkg-config libusb-1.0-0-dev libplist-dev libimobiledevice-dev libimobiledevice-glue-dev
git clone https://github.com/libimobiledevice/usbmuxd && cd usbmuxd
git checkout 78a75a31a6c016782a7aeb82cc14b331a7adbc83
git apply <floorboard>/app/ios/tools/usbmuxd-wsl.patch
./autogen.sh && make
sudo install -m 755 src/usbmuxd /usr/local/sbin/usbmuxd-wsl
sudo mkdir -p /etc/systemd/system/usbmuxd.service.d
printf '[Service]\nExecStart=\nExecStart=/usr/local/sbin/usbmuxd-wsl --user usbmux --systemd\n' | sudo tee /etc/systemd/system/usbmuxd.service.d/wsl.conf
sudo systemctl daemon-reload && sudo systemctl restart usbmuxd
```

To undo: delete `wsl.conf`, then `sudo systemctl daemon-reload`.

## Using it

- **Search** asks every address of the phone's network for a Floorboard host on port 8095. Or type an address, or another subnet.
- **Plain http** is accepted for local addresses and names only (the same rules as on Android, see [README.md](README.md#cleartext-http-the-decision)); everything else needs https.
- **Change server:** the button on the panel's Status page, or press and hold the app icon.
- **Keep the screen on** is off by default (on Android it is on), because this is a phone first.
- Links to other sites open in Safari. The admin page opens in the app; swipe from the left edge to go back.

## What to check on a phone

There is no simulator on Linux. The panel side of most of this is covered by browser checks with simulated sizes, insets and folds
([`panel/tools/duo-check`](../docs/DEVELOPMENT.md#iphone-duo-checks)). On a real Duo so far: the bars and full screen, closed upright and open sideways, and scrolling. Still open:

1. Search finds the host on the first try, also while iOS asks for Local Network access.
2. Duo closed and sideways: tab bar and buttons in the side strip, nothing of the panel under them.
3. Duo open and upright, flat.
4. Bent like a book on Home, Media and with a popup open; bent like a laptop on Home and Media: nothing to tap on the fold.
5. Open, close and rotate with a room selected and with a popup open: both are still there.
6. Tabs, the Scenes and Status buttons, and taps just beside the bars reach the right thing.
7. An ordinary iPhone, upright and sideways.
8. Host off: "The host is not answering", Retry, and back by itself when you return to the app.

If the app is in a letterbox on the Duo, the SDK version is wrong (above). With a debug build, Safari on a Mac can inspect the web view.
