# iOS build (needs a Mac)

How to build and run the Floorboard app on iOS (prepared, not yet compiled), for developers with a Mac. The app itself is described in [README.md](README.md).

The iOS platform was added on Windows with `npx cap add ios`. The project, Info.plist, app icon, splash and the app's own plugin
(`LocalNetworkPlugin.swift`, `FloorboardViewController.swift`, both registered in the Xcode project) are in `ios/`. Nothing has been compiled or run.
On Windows `cap add ios` stopped at the Swift Package symlink step (`EPERM`), so `ios/App/CapApp-SPM/Package.swift` does not yet list the plugins:
`npx cap sync ios` on the Mac regenerates it.

## Steps

1. Xcode 26 or newer (any release that supports iOS 16+ and Swift Package Manager; Capacitor 9 uses SPM, no CocoaPods needed). `xcode-select -s /Applications/Xcode.app/Contents/Developer`.
2. `cd app && npm ci && npm test && npm run build && npx cap sync ios`
3. Open `ios/App/App.xcodeproj`. Target **App**, Signing & Capabilities: choose your personal team and change the bundle id to a test one, for example
   `io.github.dumpdog.floorboard.test` (a free team cannot use the real id if it is taken). Automatic signing.
4. Simulator: pick a simulator (for example an iPhone 17 Pro) and run, or
   `xcodebuild -project ios/App/App.xcodeproj -scheme App -configuration Debug -destination 'platform=iOS Simulator,name=iPhone 17 Pro' build`
   then `xcrun simctl install booted <path to App.app>` and `xcrun simctl launch booted <bundle id>`.
5. Device: connect the phone, trust the Mac, enable Developer Mode on the phone, then run from Xcode, or
   `xcodebuild -project ios/App/App.xcodeproj -scheme App -configuration Release -destination 'generic/platform=iOS' DEVELOPMENT_TEAM=<team id> -allowProvisioningUpdates build`
   and `xcrun devicectl device install app --device <device id> <path to App.app>` (`xcrun devicectl list devices`). Unlock the phone to launch; the first run needs
   the developer profile trusted (Settings, General, VPN & Device Management).

## What the Info.plist already has

- `NSLocalNetworkUsageDescription`: iOS shows a "find devices on your local network" prompt the first time the app probes the subnet.
- `NSAppTransportSecurity` / `NSAllowsLocalNetworking`: plain http to IP addresses, `.local` and bare host names; everything else must be https.
  Bonjour services (`NSBonjourServices`) are not needed: discovery is a subnet probe, not mDNS.
- Orientations: all, so iPad and Fold-style layouts rotate. `UIRequiredDeviceCapabilities` is `arm64`.

## Known gaps to check on the Mac

- `LocalNetworkPlugin.swift` (Wi-Fi/Ethernet `en*` interfaces via `getifaddrs`) is unbuilt. If **Search** reports it cannot read the network, fix that file; manual entry works regardless.
- No home-screen quick action yet for "Server settings" (Android has a launcher shortcut). Add `UIApplicationShortcutItems` plus a handler that loads `capacitor://localhost/?setup=1` in the bridge web view,
  and a `WKScriptMessageHandler` named `FloorboardApp` if the panel should offer "Change server".
- Safe areas: the web view fills the screen (`contentInset: never`); the panel pads with `env(safe-area-inset-*)`, which WKWebView supports. Verify on a notched device.
- Keep-awake uses `@capacitor-community/keep-awake` (iOS idle timer).