import type { CapacitorConfig } from '@capacitor/cli';

// The app is a thin native shell: the bundled setup screen (dist/) finds the host, then navigates the WebView to the host's own panel.
const config: CapacitorConfig = {
  appId: 'io.github.dumpdog.floorboard',
  appName: 'Floorboard Alpha',
  webDir: 'dist',
  backgroundColor: '#1b2024',
  server: {
    // http scheme for the bundled page, so it can talk to plain-http hosts on the LAN without mixed-content blocks
    androidScheme: 'http',
    cleartext: true,
    // the panel is served by the user's own host, whose address is only known at run time
    allowNavigation: ['*'],
  },
  plugins: {
    // native HTTP for fetch(): no CORS, and per-request connect timeouts for the subnet probe
    CapacitorHttp: { enabled: true },
    // no native margins: the panel draws edge to edge and pads itself with the injected --safe-area-inset-* variables
    SystemBars: { insetsHandling: 'css', style: 'DARK' },
    SplashScreen: { launchShowDuration: 0, launchAutoHide: false, backgroundColor: '#1b2024' },
  },
  ios: { contentInset: 'never', backgroundColor: '#1b2024' },
};
export default config;



