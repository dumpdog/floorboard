import Capacitor

/// The bridge view controller with the app's own plugin registered (Capacitor does not auto-discover plugins inside the app target).
class FloorboardViewController: CAPBridgeViewController {
    override func capacitorDidLoad() {
        bridge?.registerPluginInstance(LocalNetworkPlugin())
    }
}