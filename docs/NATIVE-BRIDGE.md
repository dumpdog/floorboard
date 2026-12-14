# Native shell bridge (v1), iOS app <-> panel

Before any page script runs, the app defines (main frame only):

    window.FloorboardApp = { openSetup(): void, isDebug(): boolean, version(): string }      // same surface as the Android app
    window.FloorboardNative = { platform: 'ios', bridge: 1, nav: boolean, layout: Layout }    // nav: the app can draw the bars itself

    type Rect = { x: number; y: number; w: number; h: number }        // CSS px, relative to the web view (= viewport)
    type Layout = { fold: null | (Rect & { axis: 'vertical' | 'horizontal'; active: boolean }) }
    // axis 'vertical': the fold runs top to bottom (book). 'horizontal': left to right (laptop).
    // active false = the display is flat. Only active folds change the layout. NEVER test for an empty rect.

Absent `FloorboardNative` (browser, Android app, older app) or `nav: false`: the panel behaves exactly as today.

## Panel -> app: window.webkit.messageHandlers.floorboard.postMessage(msg)

    { type: 'tabs', items: [{ id, title, icon, badge?: 'armed' | 'triggered' | 'changing' }], selected: id | null }
        id = page ('home','devices','media','climate','security'); icon = the panel's icon name. Send on start and on every change (dedupe).
        selected null = a page without a tab (status). The app shows its tab bar only after the first 'tabs'.
    { type: 'toolbar', title: string, items: [{ id: 'scenes' | 'status', title, icon, on?: boolean, badge?: boolean }] }
    { type: 'modal', open: boolean }      // a popup is open: the app hides its bars, the safe area does not change
    { type: 'theme', dark: boolean }

## App -> panel: window event 'fb-native', CustomEvent.detail

    { type: 'select', id }                // tab tapped, also when already selected (then: scroll to top)
    { type: 'toolbar', id }               // toolbar button tapped
    { type: 'layout', layout: Layout }    // also already stored in window.FloorboardNative.layout

The bars' footprint (bottom bar, top row, or the side strip on an iPhone Duo, which is on ONE side only) arrives as normal
`env(safe-area-inset-*)`. Insets are asymmetric: read each edge on its own.

## Panel behaviour in the app (panel v0.3+)

- `nav: true`: by default (`Native iOS`), the panel draws no Sidebar, bottom nav, tablet bar, round buttons or page title; the Rooms | Plan switch of Home stays. The clock is the app's.
- Per-device **iOS navigation** choice on **Status** -> **Appearance** (stored in `fb_ios_nav`, `?iosnav=native|panel` overrides for one page load): switching to **Panel navigation** (labelled **Studio rail** in Studio) stops sending `tabs` and `toolbar` and reloads the page so UIKit hides its bar overlays and resets extra safe-area insets cleanly while the panel draws its own navigation (the Studio left icon rail and clock header in Studio, or Glass's own bars/bottom nav). `modal`, `theme`, and active fold layout updates continue to work in both modes.
- Tablet form (iPhone Duo inner landscape, iPad) uses the plan + side panel arrangement whatever the stored tablet layout is (the layout choice is hidden on the Status page).
- Limits the app enforces: at most 6 tab and 6 toolbar items, titles up to 60 characters, 'tabs' without items is ignored. Send `tabs`, `toolbar` and `theme` again after every page load (the panel keeps its dedupe state in memory only).
- Fold, only when `fold.active` (and `nav`): vertical = plan (or now playing) on the left page and the side panel (or library) on the right page, the fold rect is empty; horizontal = plan above, panel below. Popups sit entirely on the right page / below the fold. Climate puts one card per page of a vertical fold. Scrolling lists may cross the fold.
- Safe areas: `--sa-t/-r/-b/-l` (`env(safe-area-inset-*)`) are the only way the panel reads insets; content stays inside all four, backgrounds and scrims bleed.
- State (route, selected room, open popup, scroll, media browse path) survives fold changes and rotation; pages are not remounted.
- Code: `panel/src/lib/native.svelte.ts`, pure parts and fold maths in `native-core.ts` (tested).
