import Foundation
import FloorboardCore

/// What the app remembers on the phone. Nothing here is secret.
@MainActor enum Settings {
    private static let store = UserDefaults.standard

    /// The chosen host. A stored value that no longer passes the rules is dropped.
    static var host: String? {
        get { store.string(forKey: "host").flatMap { try? HostAddress.normalise($0).get() } }
        set { store.set(newValue, forKey: "host") }
    }
    static var keepAwake: Bool {
        get { store.bool(forKey: "keepAwake") }
        set { store.set(newValue, forKey: "keepAwake") }
    }
    /// The panel's last theme, so the app starts in the right colours.
    static var dark: Bool {
        get { store.object(forKey: "dark") as? Bool ?? true }
        set { store.set(newValue, forKey: "dark") }
    }
}
