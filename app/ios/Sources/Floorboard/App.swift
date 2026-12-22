import UIKit

@main
final class AppDelegate: UIResponder, UIApplicationDelegate {
    func application(_ application: UIApplication, configurationForConnecting session: UISceneSession, options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        let c = UISceneConfiguration(name: nil, sessionRole: session.role)
        c.delegateClass = SceneDelegate.self
        return c
    }
}

final class SceneDelegate: UIResponder, UIWindowSceneDelegate {
    var window: UIWindow?
    private let root = RootViewController()

    func scene(_ scene: UIScene, willConnectTo session: UISceneSession, options: UIScene.ConnectionOptions) {
        guard let scene = scene as? UIWindowScene else { return }
        let window = UIWindow(windowScene: scene)
        window.tintColor = .accent
        // the system's appearance until the panel has sent a theme
        window.overrideUserInterfaceStyle = Settings.theme
        window.rootViewController = root
        self.window = window
        window.makeKeyAndVisible()
        root.start(setup: options.shortcutItem != nil || options.urlContexts.contains { Self.isSetup($0.url) })
    }

    // Home screen quick action and floorboard://setup: the way back to the setup screen that does not need a working panel.
    func windowScene(_ windowScene: UIWindowScene, performActionFor item: UIApplicationShortcutItem, completionHandler: @escaping (Bool) -> Void) {
        root.openSetup()
        completionHandler(true)
    }
    func scene(_ scene: UIScene, openURLContexts contexts: Set<UIOpenURLContext>) {
        if contexts.contains(where: { Self.isSetup($0.url) }) { root.openSetup() }
    }
    func sceneDidBecomeActive(_ scene: UIScene) { root.becameActive() }

    private static func isSetup(_ u: URL) -> Bool { u.scheme == "floorboard" && u.host() == "setup" }
}

extension UIColor {
    /// The panel's accent and page colours (panel/src/app.css).
    static let accent = UIColor { t in
        t.userInterfaceStyle == .light ? UIColor(red: 0x02 / 255, green: 0x77 / 255, blue: 0xBD / 255, alpha: 1)
            : UIColor(red: 0x03 / 255, green: 0xA9 / 255, blue: 0xF4 / 255, alpha: 1)
    }
    /// Text on a filled accent button (--on-accent).
    static let onAccent = UIColor { t in
        t.userInterfaceStyle == .light ? .white : UIColor(red: 0x03 / 255, green: 0x14 / 255, blue: 0x1D / 255, alpha: 1)
    }
    static let page = UIColor { $0.userInterfaceStyle == .light ? UIColor(white: 0.93, alpha: 1) : UIColor(red: 0.07, green: 0.09, blue: 0.1, alpha: 1) }
}

@MainActor enum AppInfo {
    #if DEBUG
    static let debug = true
    #else
    static let debug = false
    #endif
    static let name = "Floorboard Alpha" + (debug ? " Debug" : "")
    static var version: String { (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0") + "-alpha" + (debug ? "-debug" : "") }
}
