import Foundation

/// The address of a Floorboard host. The same rules as `app/src/lib/url.ts` (Android): keep the two in step.
public enum HostAddress {
    public static let defaultPort = 8095

    public struct Invalid: Error, Equatable {
        public let message: String
    }

    public static func parseIPv4(_ s: String) -> [UInt32]? {
        let parts = s.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4 else { return nil }
        var out: [UInt32] = []
        for p in parts {
            guard (1...3).contains(p.count), p.allSatisfy({ $0.isASCII && $0.isNumber }), let n = UInt32(p), n <= 255 else { return nil }
            out.append(n)
        }
        return out
    }

    /// Private, loopback and link-local addresses, `.local` / `.lan` style names and bare names.
    public static func isLocal(_ host: String) -> Bool {
        let h = host.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        if let o = parseIPv4(h) {
            return o[0] == 10 || o[0] == 127 || (o[0] == 172 && (16...31).contains(o[1])) || (o[0] == 192 && o[1] == 168) || (o[0] == 169 && o[1] == 254)
        }
        if h.contains(":") {
            return h == "::1" || h.hasPrefix("fc") || h.hasPrefix("fd") || ["fe8", "fe9", "fea", "feb"].contains { h.hasPrefix($0) }
        }
        if !h.contains(".") { return !h.isEmpty }
        return [".local", ".lan", ".home", ".internal", ".localdomain", ".home.arpa"].contains { h.hasSuffix($0) }
    }

    /// Turns what the user typed into an origin without a path. A bare host gets http and port 8095; plain http is for local hosts only.
    public static func normalise(_ input: String) -> Result<String, Invalid> {
        func bad(_ m: String) -> Result<String, Invalid> { .failure(Invalid(message: m)) }
        var s = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.isEmpty { return bad("Enter the address of your Floorboard host.") }
        let scheme = s.range(of: "://").map { s[..<$0.lowerBound].lowercased() }
        if let scheme, scheme != "http", scheme != "https" { return bad("Use an http:// or https:// address.") }
        if scheme == nil { s = "http://" + s }
        guard let c = URLComponents(string: s), var host = c.host, !host.isEmpty, host != "[]" else { return bad("That is not a valid address.") }
        if c.user != nil || c.password != nil { return bad("Do not put a user name or password in the address.") }
        if let p = c.port, !(1...65535).contains(p) { return bad("That is not a valid address.") }
        host = host.lowercased()
        // 300.1.1.1 is a typing mistake, not a name
        if host.allSatisfy({ $0.isNumber || $0 == "." }), parseIPv4(host) == nil { return bad("That is not a valid address.") }
        let https = scheme == "https"
        if !https && !isLocal(host) { return bad("Plain http is only allowed for hosts on your local network. Use https for anything else.") }
        if host.contains(":"), !host.hasPrefix("[") { host = "[\(host)]" }
        let port: Int? = c.port == 443 && https ? nil : (c.port ?? (https ? nil : defaultPort))
        return .success("\(https ? "https" : "http")://\(host)\(port.map { ":\($0)" } ?? "")")
    }

    /// The origin without the scheme, for showing.
    public static func display(_ origin: String) -> String {
        origin.range(of: "://").map { String(origin[$0.upperBound...]) } ?? origin
    }

    /// True when `url` belongs to the host the user chose.
    public static func sameOrigin(_ url: URL?, _ origin: String) -> Bool {
        guard let url, let o = URL(string: origin) else { return false }
        func port(_ u: URL) -> Int { u.port ?? (u.scheme?.lowercased() == "https" ? 443 : 80) }
        return url.scheme?.lowercased() == o.scheme?.lowercased() && url.host()?.lowercased() == o.host()?.lowercased() && port(url) == port(o)
    }
}
