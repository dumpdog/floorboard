import Foundation

/// Messages from the panel (docs/NATIVE-BRIDGE.md). Anything that does not fit is ignored.
public enum PanelMessage: Equatable, Sendable {
    public enum Badge: String, Sendable { case armed, triggered, changing }
    public struct Tab: Equatable, Sendable { public let id, title, icon: String; public let badge: Badge? }
    public struct ToolbarItem: Equatable, Sendable { public let id, title, icon: String; public let on, badge: Bool }

    case tabs([Tab], selected: String?)
    case toolbar(title: String, [ToolbarItem])
    case modal(Bool)
    case theme(dark: Bool)
    case openSetup

    public init?(_ body: Any) {
        guard let o = body as? [String: Any], let type = o["type"] as? String else { return nil }
        // limits: a page must not be able to fill the bar with garbage
        func items() -> [[String: Any]] { Array((o["items"] as? [[String: Any]] ?? []).prefix(6)) }
        func text(_ d: [String: Any], _ k: String) -> String? { (d[k] as? String).map { String($0.prefix(60)) } }
        switch type {
        case "tabs":
            let tabs = items().compactMap { d -> Tab? in
                guard let id = text(d, "id"), let title = text(d, "title") else { return nil }
                return Tab(id: id, title: title, icon: text(d, "icon") ?? "", badge: text(d, "badge").flatMap(Badge.init))
            }
            guard !tabs.isEmpty else { return nil }
            self = .tabs(tabs, selected: o["selected"] as? String)
        case "toolbar":
            self = .toolbar(title: text(o, "title") ?? "", items().compactMap { d in
                guard let id = text(d, "id"), let title = text(d, "title") else { return nil }
                return ToolbarItem(id: id, title: title, icon: text(d, "icon") ?? "", on: d["on"] as? Bool ?? false, badge: d["badge"] as? Bool ?? false)
            })
        case "modal": self = .modal(o["open"] as? Bool ?? false)
        case "theme": self = .theme(dark: o["dark"] as? Bool ?? true)
        case "openSetup": self = .openSetup
        default: return nil
        }
    }
}

/// The fold as the panel sees it, in the web view's coordinates.
public struct Fold: Equatable, Sendable {
    public let x, y, w, h: Double
    public let active: Bool
    public init(x: Double, y: Double, w: Double, h: Double, active: Bool) { self.x = x; self.y = y; self.w = w; self.h = h; self.active = active }
    var vertical: Bool { h > w }
}

public enum Bridge {
    public static let handler = "floorboard"

    public static func layoutJSON(_ fold: Fold?) -> String {
        guard let f = fold else { return "{\"fold\":null}" }
        func n(_ v: Double) -> String { String((v * 100).rounded() / 100) }
        return "{\"fold\":{\"x\":\(n(f.x)),\"y\":\(n(f.y)),\"w\":\(n(f.w)),\"h\":\(n(f.h)),\"axis\":\"\(f.vertical ? "vertical" : "horizontal")\",\"active\":\(f.active)}}"
    }

    /// Runs before any script of the page.
    public static func bootstrap(version: String, debug: Bool, nativeBars: Bool, fold: Fold?) -> String {
        """
        window.FloorboardApp = { openSetup: () => window.webkit.messageHandlers.\(handler).postMessage({ type: 'openSetup' }), isDebug: () => \(debug), version: () => \(string(version)) };
        window.FloorboardNative = { platform: 'ios', bridge: 1, nav: \(nativeBars), layout: \(layoutJSON(fold)) };
        """
    }

    public static func select(_ id: String) -> String { event("{\"type\":\"select\",\"id\":\(string(id))}") }
    public static func toolbar(_ id: String) -> String { event("{\"type\":\"toolbar\",\"id\":\(string(id))}") }
    public static func layout(_ fold: Fold?) -> String {
        let l = layoutJSON(fold)
        return "if (window.FloorboardNative) window.FloorboardNative.layout = \(l); " + event("{\"type\":\"layout\",\"layout\":\(l)}")
    }

    private static func event(_ detail: String) -> String { "window.dispatchEvent(new CustomEvent('fb-native', { detail: \(detail) }));" }
    /// A JavaScript string literal.
    static func string(_ s: String) -> String {
        let data = (try? JSONEncoder().encode(s)) ?? Data("\"\"".utf8)
        return String(decoding: data, as: UTF8.self).replacingOccurrences(of: "\u{2028}", with: "\\u2028").replacingOccurrences(of: "\u{2029}", with: "\\u2029")
    }
}
