package io.github.dumpdog.floorboard;

import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.webkit.JavascriptInterface;
import android.webkit.WebView;
import android.graphics.Color;
import androidx.activity.EdgeToEdge;
import androidx.activity.OnBackPressedCallback;
import androidx.activity.SystemBarStyle;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        registerPlugin(LocalNetworkPlugin.class);
        super.onCreate(savedInstanceState);
        // light icons on transparent bars whatever the system theme: the panel is dark
        EdgeToEdge.enable(this, SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT));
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
}
