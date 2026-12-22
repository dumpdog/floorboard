import Foundation

/// One network interface of the phone.
public struct Interface: Equatable, Sendable {
    public let ip: String
    public let prefix: Int
    public init(ip: String, prefix: Int) { self.ip = ip; self.prefix = prefix }
}

/// Finding the host by asking every address of the subnet for `/healthz`. The same rules as `app/src/lib/subnet.ts`.
public enum Discovery {
    /// The /24 around the phone (or the real subnet if it is smaller), without network, broadcast and the phone itself; nearest first.
    public static func subnetHosts(ip: String, prefix: Int) -> [String] {
        guard let o = HostAddress.parseIPv4(ip), (8...30).contains(prefix) else { return [] }
        let n = o[0] << 24 | o[1] << 16 | o[2] << 8 | o[3]
        let mask = UInt32.max << UInt32(32 - max(prefix, 24))
        let net = n & mask, broadcast = net | ~mask
        func distance(_ a: UInt32) -> UInt32 { a > n ? a - n : n - a }
        return ((net + 1)..<broadcast).filter { $0 != n }
            .sorted { (distance($0), $0) < (distance($1), $1) }
            .map { "\($0 >> 24).\($0 >> 16 & 255).\($0 >> 8 & 255).\($0 & 255)" }
    }

    /// Origins to ask, for private networks only, without duplicates.
    public static func candidates(_ interfaces: [Interface], port: Int = HostAddress.defaultPort) -> [String] {
        var seen = Set<String>(), out: [String] = []
        for f in interfaces {
            guard let o = HostAddress.parseIPv4(f.ip), o[0] != 127, o[0] != 169, HostAddress.isLocal(f.ip) else { continue }
            for h in subnetHosts(ip: f.ip, prefix: f.prefix) where seen.insert(h).inserted { out.append("http://\(h):\(port)") }
        }
        return out
    }

    /// "10.20.30.0/24", "10.20.30.0" or "10.20.30".
    public static func parseSubnet(_ input: String) -> Interface? {
        let halves = input.trimmingCharacters(in: .whitespaces).split(separator: "/", omittingEmptySubsequences: false)
        guard let first = halves.first, halves.count <= 2 else { return nil }
        var parts = first.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
        guard (3...4).contains(parts.count) else { return nil }
        if parts.count == 3 { parts.append("0") }
        let ip = parts.joined(separator: ".")
        guard HostAddress.parseIPv4(ip) != nil else { return nil }
        let prefix = halves.count == 2 ? Int(halves[1]) : 24
        guard let prefix, (8...30).contains(prefix) else { return nil }
        return Interface(ip: ip, prefix: prefix)
    }

    /// What to say after a sweep: the time budget can end it early, and then "no host" would claim more than was checked. Nil when nothing needs saying.
    public static func sweepNote(found: Int, checked: Int, total: Int) -> String? {
        let partial = checked < total, of = "Checked \(checked) of \(total) addresses"
        if found > 0 { return partial ? "\(of)." : nil }
        let help = "Floorboard needs Local Network access (Settings, Apps, Floorboard). Search again, or enter the address."
        return partial ? "\(of) — no host found. \(help)" : "No host found. \(help)"
    }

    /// Asks the candidates, `concurrency` at a time, until all are done, the time is spent or the task is cancelled. Yields each host as it is found
    /// and tells `progress` how many candidates have answered or timed out so far.
    public static func probe(_ candidates: [String], concurrency: Int = 48, budget: Duration = .seconds(5),
                             progress: @escaping @Sendable (Int) async -> Void = { _ in },
                             check: @escaping @Sendable (String) async -> Bool) -> AsyncStream<String> {
        AsyncStream { continuation in
            let task = Task {
                let end = ContinuousClock.now + budget
                await withTaskGroup(of: String?.self) { group in
                    var next = candidates.makeIterator()
                    func add() {
                        guard !Task.isCancelled, ContinuousClock.now < end, let c = next.next() else { return }
                        group.addTask { await check(c) ? c : nil }
                    }
                    for _ in 0..<concurrency { add() }
                    var checked = 0
                    while let hit = await group.next() {
                        checked += 1
                        await progress(checked)
                        if let hit { continuation.yield(hit) }
                        add()
                    }
                }
                continuation.finish()
            }
            continuation.onTermination = { _ in task.cancel() }
        }
    }
}
