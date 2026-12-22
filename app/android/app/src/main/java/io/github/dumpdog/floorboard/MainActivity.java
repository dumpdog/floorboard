package io.github.dumpdog.floorboard;

import android.content.Context;
import android.content.Intent;
import android.content.res.Configuration;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import androidx.activity.EdgeToEdge;
import androidx.activity.OnBackPressedCallback;
import androidx.activity.SystemBarStyle;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsControllerCompat;
import com.getcapacitor.BridgeActivity;
import com.getcapacitor.BridgeWebViewClient;
import java.util.regex.Pattern;

public class MainActivity extends BridgeActivity {
    /** The theme last sent by the page on screen; null until one has spoken. */
    private Boolean lightTheme;
    /** Set while the setup screen is being loaded after a failed panel load, to drop the broken page from history. */
    private boolean forgetHistory;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        registerPlugin(LocalNetworkPlugin.class);
        super.onCreate(savedInstanceState);
        // transparent bars; the icons start with the system theme and then follow the page (FloorboardAndroid.setTheme)
        EdgeToEdge.enable(this, SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT), SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT));
        if (getBridge() == null) return;
        getBridge().setWebViewClient(new PanelClient());
        // Back walks the panel's history; at the root the app exits
        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override public void handleOnBackPressed() {
                WebView wv = getBridge().getWebView();
                if (wv.canGoBack()) { wv.goBack(); return; }
                finish();
            }
        });
        // Lets the host's own panel offer "Change server": window.FloorboardApp.openSetup()
        getBridge().getWebView().addJavascriptInterface(new Object() {
            @JavascriptInterface public void openSetup() { runOnUiThread(MainActivity.this::showSetup); }
            /** true for the debug build (WebView remote debugging on, debuggable): the app shows "Debug" in its name. */
            @JavascriptInterface public boolean isDebug() { return (getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE) != 0; }
            @JavascriptInterface public String version() {
                try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (Exception e) { return ""; }
            }
        }, "FloorboardApp");
        // Status and navigation bar icons follow the page's theme: window.FloorboardAndroid.setTheme('light' | 'dark')
        getBridge().getWebView().addJavascriptInterface(new Object() {
            @JavascriptInterface public void setTheme(String theme) {
                runOnUiThread(() -> { lightTheme = "light".equals(theme); applyBars(); });
            }
        }, "FloorboardAndroid");
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        // Capacitor's SystemBars restores its configured style here
        applyBars();
    }

    private void applyBars() {
        if (lightTheme == null) return;
        WindowInsetsControllerCompat bars = WindowCompat.getInsetsController(getWindow(), getWindow().getDecorView());
        bars.setAppearanceLightStatusBars(lightTheme);
        bars.setAppearanceLightNavigationBars(lightTheme);
        // older WebViews are padded away from the bars, so the strip behind them must match (the page colours of app.css)
        getWindow().getDecorView().setBackgroundColor(Color.parseColor(lightTheme ? "#E6EAEE" : "#1B2024"));
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        // The "Server settings" launcher shortcut (floorboard://setup) while the panel is showing
        Uri d = intent == null ? null : intent.getData();
        if (d != null && "floorboard".equals(d.getScheme()) && "setup".equals(d.getHost())) showSetup();
    }

    private void showSetup() {
        WebView wv = getBridge().getWebView();
        wv.loadUrl(getBridge().getLocalUrl() + "/?setup=1");
    }

    private void showSetupError(WebView view, String reason) {
        forgetHistory = true;
        String url = getBridge().getLocalUrl() + "/?setup=1&error=" + Uri.encode(reason);
        view.post(() -> view.loadUrl(url));
    }

    /**
     * Which pages open in the WebView: the bundled setup screen, the chosen host and other hosts on the local network.
     * Other links go to the browser (as on iOS), and a panel that fails to load leads back to the setup screen.
     */
    private class PanelClient extends BridgeWebViewClient {
        PanelClient() { super(getBridge()); }

        @Override
        public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            Uri url = request.getUrl();
            String path = url.getPath();
            // Capacitor's proxy routes serve data at the app origin: never navigable
            if (path != null && path.startsWith("/_capacitor_")) return true;
            boolean web = "http".equalsIgnoreCase(url.getScheme()) || "https".equalsIgnoreCase(url.getScheme());
            if (isApp(url)) return super.shouldOverrideUrlLoading(view, request);
            // frames of the page are the host's business
            if (!request.isForMainFrame()) return !web && super.shouldOverrideUrlLoading(view, request);
            if (web && (sameOrigin(url, savedHost()) || isLocalHost(url.getHost()))) return false;
            if (web && request.hasGesture()) {
                try { startActivity(new Intent(Intent.ACTION_VIEW, url)); } catch (android.content.ActivityNotFoundException ignored) { }
            } else if (request.isRedirect()) {
                showSetupError(view, "The host redirected to another site (" + url.getHost() + ").");
            }
            return true;
        }

        @Override
        public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
            super.onReceivedError(view, request, error);
            if (request.isForMainFrame() && !isApp(request.getUrl())) showSetupError(view, String.valueOf(error.getDescription()));
        }

        @Override
        public void onReceivedHttpError(WebView view, WebResourceRequest request, WebResourceResponse response) {
            super.onReceivedHttpError(view, request, response);
            if (request.isForMainFrame() && !isApp(request.getUrl()) && response.getStatusCode() >= 500)
                showSetupError(view, "The host answered with an error (" + response.getStatusCode() + ").");
        }

        @Override
        public void onPageFinished(WebView view, String url) {
            super.onPageFinished(view, url);
            if (forgetHistory && url.contains("error=") && isApp(Uri.parse(url))) {
                forgetHistory = false;
                view.clearHistory();
            }
        }
    }

    private boolean isApp(Uri url) {
        return sameOrigin(url, getBridge().getLocalUrl());
    }

    /** The host the setup screen stored (Capacitor Preferences). */
    private String savedHost() {
        return getSharedPreferences("CapacitorStorage", Context.MODE_PRIVATE).getString("host", null);
    }

    private static boolean sameOrigin(Uri url, String origin) {
        if (url == null || origin == null) return false;
        Uri o = Uri.parse(origin);
        return url.getScheme() != null && url.getScheme().equalsIgnoreCase(o.getScheme())
            && url.getHost() != null && url.getHost().equalsIgnoreCase(o.getHost()) && port(url) == port(o);
    }

    private static int port(Uri u) {
        if (u.getPort() != -1) return u.getPort();
        return "https".equalsIgnoreCase(u.getScheme()) ? 443 : 80;
    }

    private static final Pattern IPV4 = Pattern.compile("(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3})");

    /** The same rules as isLocalHost in app/src/lib/url.ts. */
    static boolean isLocalHost(String host) {
        if (host == null || host.isEmpty()) return false;
        String h = host.toLowerCase(java.util.Locale.ROOT).replace("[", "").replace("]", "");
        java.util.regex.Matcher m = IPV4.matcher(h);
        if (m.matches()) {
            int a = Integer.parseInt(m.group(1)), b = Integer.parseInt(m.group(2));
            return a == 10 || a == 127 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168) || (a == 169 && b == 254);
        }
        if (h.contains(":")) return h.equals("::1") || h.matches("(f[cd]|fe[89ab]).*");
        if (!h.contains(".")) return true;
        return h.matches(".*\\.(local|lan|home|internal|localdomain)") || h.endsWith(".home.arpa");
    }
}
