import FloorboardCore
import UIKit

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
    /// The panel's last theme, so the app starts in the right colours. Nil until the panel has sent one.
    static var dark: Bool? {
        get { store.object(forKey: "dark") as? Bool }
        set { store.set(newValue, forKey: "dark") }
    }
    /// `.unspecified` follows the system.
    static var theme: UIUserInterfaceStyle { dark.map { $0 ? .dark : .light } ?? .unspecified }
}
