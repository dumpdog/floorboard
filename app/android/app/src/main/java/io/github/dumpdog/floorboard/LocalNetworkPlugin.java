package io.github.dumpdog.floorboard;

import android.content.Intent;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import androidx.core.app.ActivityCompat;
import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;
import java.net.Inet4Address;

/** The device's IPv4 addresses on Wi-Fi or Ethernet (VPN and cellular excluded), so the setup screen can sweep the right subnet. */
@CapacitorPlugin(name = "LocalNetwork", permissions = { @Permission(alias = "localNetwork", strings = { LocalNetworkPlugin.PERMISSION }) })
public class LocalNetworkPlugin extends Plugin {
    /** Android 17: apps targeting SDK 37 cannot reach the LAN (WebView included) without it. A literal, so older compile SDKs do not matter. */
    static final String PERMISSION = "android.permission.ACCESS_LOCAL_NETWORK";
    private static final int ANDROID_17 = 37;

    @PluginMethod
    public void checkLocalNetworkPermission(PluginCall call) {
        boolean granted = Build.VERSION.SDK_INT < ANDROID_17 || getPermissionState("localNetwork") == PermissionState.GRANTED;
        // DENIED is Capacitor's record of "don't ask again"
        resolveAccess(call, granted, !granted && getPermissionState("localNetwork") == PermissionState.DENIED);
    }

    @PluginMethod
    public void requestLocalNetworkPermission(PluginCall call) {
        if (Build.VERSION.SDK_INT < ANDROID_17 || getPermissionState("localNetwork") == PermissionState.GRANTED) {
            resolveAccess(call, true, false);
            return;
        }
        requestPermissionForAlias("localNetwork", call, "localNetworkResult");
    }

    @PermissionCallback
    private void localNetworkResult(PluginCall call) {
        boolean granted = getPermissionState("localNetwork") == PermissionState.GRANTED;
        // no rationale after a refusal means the system will not ask again
        resolveAccess(call, granted, !granted && !ActivityCompat.shouldShowRequestPermissionRationale(getActivity(), PERMISSION));
    }

    @PluginMethod
    public void openAppSettings(PluginCall call) {
        Intent i = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", getContext().getPackageName(), null));
        i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        getContext().startActivity(i);
        call.resolve();
    }

    private void resolveAccess(PluginCall call, boolean granted, boolean permanentlyDenied) {
        JSObject ret = new JSObject();
        ret.put("granted", granted);
        ret.put("permanentlyDenied", permanentlyDenied);
        call.resolve(ret);
    }

    @PluginMethod
    public void getInterfaces(PluginCall call) {
        JSArray list = new JSArray();
        ConnectivityManager cm = getContext().getSystemService(ConnectivityManager.class);
        if (cm != null) {
            for (Network n : cm.getAllNetworks()) {
                NetworkCapabilities c = cm.getNetworkCapabilities(n);
                if (c == null || c.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue;
                if (!c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) continue;
                LinkProperties lp = cm.getLinkProperties(n);
                if (lp == null) continue;
                for (LinkAddress a : lp.getLinkAddresses()) {
                    if (!(a.getAddress() instanceof Inet4Address)) continue;
                    JSObject o = new JSObject();
                    o.put("ip", a.getAddress().getHostAddress());
                    o.put("prefix", a.getPrefixLength());
                    list.put(o);
                }
            }
        }
        JSObject ret = new JSObject();
        ret.put("interfaces", list);
        call.resolve(ret);
    }
}
