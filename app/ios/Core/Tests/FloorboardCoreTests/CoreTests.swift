import Foundation
import Testing
@testable import FloorboardCore

private func origin(_ s: String) -> String? { try? HostAddress.normalise(s).get() }

@Suite struct HostAddressTests {
    @Test(arguments: [
        ("10.1.1.10", "http://10.1.1.10:8095"), ("10.1.2.3:9000", "http://10.1.2.3:9000"), ("http://10.1.2.3:9000/x?y", "http://10.1.2.3:9000"),
        ("floorboard.local", "http://floorboard.local:8095"), (" NAS ", "http://nas:8095"), ("http://nas", "http://nas:8095"),
        ("https://panel.example.com/", "https://panel.example.com"), ("https://panel.example.com:8443", "https://panel.example.com:8443"),
        ("https://panel.example.com:443", "https://panel.example.com"), ("[fd00::1]", "http://[fd00::1]:8095"),
    ]) func accepts(_ input: String, _ want: String) { #expect(origin(input) == want) }

    @Test(arguments: ["", "  ", "http://panel.example.com", "8.8.8.8", "ftp://10.0.0.1", "http://a:b@10.0.0.1", "http://", "300.1.1.1", "10.0.0", "javascript://x", "10.0.0.1:99999"])
    func refuses(_ input: String) { #expect(origin(input) == nil) }

    @Test func localHosts() {
        for h in ["10.0.0.1", "172.16.0.1", "172.31.9.9", "169.254.1.1", "127.0.0.1", "localhost", "a.lan", "x.home.arpa", "::1", "[fe80::1]"] { #expect(HostAddress.isLocal(h), "\(h)") }
        for h in ["172.32.0.1", "172.15.0.1", "11.0.0.1", "example.com", "local.example.com", "2001:db8::1", ""] { #expect(!HostAddress.isLocal(h), "\(h)") }
    }

    @Test func origins() {
        let o = "http://10.0.0.5:8095"
        #expect(HostAddress.sameOrigin(URL(string: "http://10.0.0.5:8095/admin"), o))
        for u in ["http://10.0.0.5/", "https://10.0.0.5:8095/", "http://10.0.0.6:8095/", "http://10.0.0.5:8095@evil.example/"] { #expect(!HostAddress.sameOrigin(URL(string: u), o), "\(u)") }
        #expect(HostAddress.sameOrigin(URL(string: "https://p.example:443/x"), "https://p.example"))
    }
}

@Suite struct DiscoveryTests {
    @Test func nearestFirstWithoutSelf() {
        let h = Discovery.subnetHosts(ip: "192.0.2.100", prefix: 24)
        #expect(h.count == 253)
        #expect(Array(h.prefix(4)) == ["192.0.2.99", "192.0.2.101", "192.0.2.98", "192.0.2.102"])
        #expect(!h.contains("192.0.2.0") && !h.contains("192.0.2.255") && !h.contains("192.0.2.100"))
        #expect(Set(Discovery.subnetHosts(ip: "10.0.0.5", prefix: 29)) == ["10.0.0.1", "10.0.0.2", "10.0.0.3", "10.0.0.4", "10.0.0.6"])
        #expect(Discovery.subnetHosts(ip: "10.0.5.1", prefix: 16).count == 253)
        #expect(Discovery.subnetHosts(ip: "nope", prefix: 24).isEmpty && Discovery.subnetHosts(ip: "10.0.0.1", prefix: 31).isEmpty)
    }
    @Test func privateNetworksOnly() {
        #expect(Discovery.candidates([.init(ip: "192.0.2.1", prefix: 24), .init(ip: "127.0.0.1", prefix: 8), .init(ip: "169.254.3.3", prefix: 16)]).isEmpty)
        let c = Discovery.candidates([.init(ip: "10.1.1.10", prefix: 24), .init(ip: "10.1.1.20", prefix: 24)])
        #expect(c.count == 254 && Set(c).count == 254)
    }
    @Test func subnets() {
        #expect(Discovery.parseSubnet("10.20.30.0/24") == .init(ip: "10.20.30.0", prefix: 24))
        #expect(Discovery.parseSubnet(" 10.20.30 ") == .init(ip: "10.20.30.0", prefix: 24))
        for s in ["", "abc", "300.1.1.1", "10.0.0.0/31", "10.0.0.0/4", "10.0", "10.0.0.0/24/1", "10.0.0.0/x"] { #expect(Discovery.parseSubnet(s) == nil, "\(s)") }
    }
    @Test func probeFindsHostsAndRespectsTheLimit() async {
        actor Meter { var now = 0, peak = 0; func up() { now += 1; peak = max(peak, now) }; func down() { now -= 1 } }
        let meter = Meter(), all = Discovery.candidates([.init(ip: "10.0.0.9", prefix: 24)])
        var found: [String] = []
        for await h in Discovery.probe(all, concurrency: 8, check: { o in
            await meter.up(); try? await Task.sleep(for: .milliseconds(1)); await meter.down(); return o == "http://10.0.0.42:8095"
        }) { found.append(h) }
        #expect(found == ["http://10.0.0.42:8095"])
        #expect(await meter.peak <= 8)
    }
    @Test func probeCountsWhatItChecked() async {
        actor Count { var last = 0; func set(_ n: Int) { last = n } }
        let all = Discovery.candidates([.init(ip: "10.0.0.9", prefix: 29)]), full = Count(), none = Count()
        for await _ in Discovery.probe(all, progress: { await full.set($0) }, check: { _ in false }) {}
        for await _ in Discovery.probe(all, budget: .zero, progress: { await none.set($0) }, check: { _ in false }) {}
        #expect(await full.last == all.count)
        #expect(await none.last == 0)
    }
    @Test func sweepNotes() {
        #expect(Discovery.sweepNote(found: 0, checked: 253, total: 253)?.hasPrefix("No host found.") == true)
        #expect(Discovery.sweepNote(found: 0, checked: 240, total: 253)?.hasPrefix("Checked 240 of 253 addresses — no host found.") == true)
        #expect(Discovery.sweepNote(found: 1, checked: 100, total: 253) == "Checked 100 of 253 addresses.")
        #expect(Discovery.sweepNote(found: 1, checked: 253, total: 253) == nil)
    }
    @Test func probeStopsWhenTheTimeIsSpent() async {
        actor Count { var n = 0; func add() { n += 1 } }
        let count = Count(), all = Discovery.candidates([.init(ip: "10.0.0.9", prefix: 24)])
        for await _ in Discovery.probe(all, concurrency: 4, budget: .milliseconds(60), check: { _ in await count.add(); try? await Task.sleep(for: .milliseconds(30)); return false }) {}
        #expect(await count.n < 40)
    }
}

@Suite struct HostCheckTests {
    struct Down: Error {}
    @Test func checks() async {
        #expect(await HostCheck.problem("http://h", get: { u, _ in (200, u.hasSuffix("/healthz") ? "ok\n" : "Floorboard Host 0.1\nx") }) == nil)
        #expect(await HostCheck.problem("http://h", get: { _, _ in (200, "<html>") })?.contains("not a Floorboard") == true)
        #expect(await HostCheck.problem("http://h", get: { u, _ in (200, u.hasSuffix("/healthz") ? "ok" : "Other") })?.contains("not a Floorboard") == true)
        #expect(await HostCheck.problem("http://h", get: { _, _ in throw Down() })?.contains("Could not reach") == true)
        #expect(await HostCheck.problem("http://h", get: { u, _ in if u.hasSuffix("/status") { throw Down() }; return (200, "ok") })?.contains("status page") == true)
    }
}

@Suite struct BridgeTests {
    @Test func tabs() {
        let m = PanelMessage(["type": "tabs", "selected": "home", "items": [["id": "home", "title": "Home", "icon": "plan"], ["id": "security", "title": "Security", "icon": "shield", "badge": "armed"], ["title": "no id"]]] as [String: Any])
        #expect(m == .tabs([.init(id: "home", title: "Home", icon: "plan", badge: nil), .init(id: "security", title: "Security", icon: "shield", badge: .armed)], selected: "home"))
        #expect(PanelMessage(["type": "tabs", "items": [["id": "a", "title": "A"]], "selected": NSNull()] as [String: Any]) == .tabs([.init(id: "a", title: "A", icon: "", badge: nil)], selected: nil))
        #expect(PanelMessage(["type": "tabs", "items": []] as [String: Any]) == nil)
    }
    @Test func others() {
        #expect(PanelMessage(["type": "toolbar", "title": "Home", "items": [["id": "status", "title": "Status", "icon": "check", "on": true]]] as [String: Any]) == .toolbar(title: "Home", [.init(id: "status", title: "Status", icon: "check", on: true, badge: false)]))
        #expect(PanelMessage(["type": "modal", "open": true] as [String: Any]) == .modal(true))
        #expect(PanelMessage(["type": "theme", "dark": false] as [String: Any]) == .theme(dark: false))
        #expect(PanelMessage(["type": "openSetup"]) == .openSetup)
        for bad in ["x", ["type": "nope"], [String: String](), 3] as [Any] { #expect(PanelMessage(bad) == nil) }
    }
    @Test func layout() throws {
        #expect(Bridge.layoutJSON(nil) == "{\"fold\":null}")
        func axis(_ f: Fold) throws -> String? {
            let o = try JSONSerialization.jsonObject(with: Data(Bridge.layoutJSON(f).utf8)) as? [String: [String: Any]]
            return o?["fold"]?["axis"] as? String
        }
        #expect(try axis(Fold(x: 455.5, y: 0, w: 40, h: 669, active: true)) == "vertical")
        #expect(try axis(Fold(x: 0, y: 455.5, w: 669, h: 40, active: false)) == "horizontal")
    }
    @Test func scriptsEscape() {
        #expect(Bridge.select("a\"); alert(1); (\"").contains("\\\"); alert(1); (\\\""))
        #expect(Bridge.bootstrap(version: "0.1", debug: true, nativeBars: false, fold: nil).contains("nav: false"))
    }
}
