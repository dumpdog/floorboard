/// SF Symbols for the panel's pages and buttons, by id; the icon name is the fallback for ones added later.
public enum Symbols {
    public static func tab(_ t: PanelMessage.Tab) -> String {
        if t.id == "security" {
            switch t.badge {
            case .armed: return "lock.shield"
            case .triggered: return "exclamationmark.shield"
            case .changing: return "shield.lefthalf.filled"
            case nil: return "shield"
            }
        }
        return name(id: t.id, icon: t.icon)
    }

    public static func name(id: String, icon: String) -> String {
        byId[id] ?? byIcon[icon] ?? "circle"
    }

    private static let byId = [
        "home": "house", "devices": "square.grid.2x2", "media": "music.note", "climate": "thermometer.medium",
        "scenes": "wand.and.stars", "status": "info.circle",
    ]
    private static let byIcon = [
        "camera": "video", "bulb": "lightbulb", "bolt": "bolt", "door": "door.left.hand.closed", "window": "window.vertical.closed",
        "flame": "flame", "drop": "drop", "sliders": "slider.horizontal.3", "list": "list.bullet", "heart": "heart",
        "thermo": "thermometer.medium", "grid": "square.grid.2x2", "home": "house", "plan": "house", "media": "music.note", "shield": "shield",
    ]
    public static var all: [String] { Array(byId.values) + Array(byIcon.values) + ["lock.shield", "exclamationmark.shield", "shield.lefthalf.filled", "shield"] }
}
