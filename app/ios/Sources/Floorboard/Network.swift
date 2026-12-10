import Foundation
import FloorboardCore

enum Network {
    private static let session: URLSession = {
        let c = URLSessionConfiguration.ephemeral
        c.waitsForConnectivity = false
        c.requestCachePolicy = .reloadIgnoringLocalCacheData
        return URLSession(configuration: c)
    }()

    static func problem(_ origin: String, timeout: TimeInterval = 4) async -> String? {
        await HostCheck.problem(origin, timeout: timeout) { url, timeout in
            guard let u = URL(string: url) else { throw URLError(.badURL) }
            let (data, response) = try await session.data(for: URLRequest(url: u, timeoutInterval: timeout))
            return ((response as? HTTPURLResponse)?.statusCode ?? 0, String(decoding: data.prefix(4096), as: UTF8.self))
        }
    }

    /// The phone's own Wi-Fi and Ethernet addresses.
    static func interfaces() -> [Interface] {
        var list: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&list) == 0 else { return [] }
        defer { freeifaddrs(list) }
        var out: [Interface] = []
        var cursor = list
        while let p = cursor {
            let i = p.pointee
            cursor = i.ifa_next
            guard let addr = i.ifa_addr, let mask = i.ifa_netmask, addr.pointee.sa_family == UInt8(AF_INET),
                  i.ifa_flags & UInt32(IFF_UP) != 0, String(cString: i.ifa_name).hasPrefix("en") else { continue }
            func ipv4(_ a: UnsafeMutablePointer<sockaddr>) -> UInt32 {
                a.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { UInt32(bigEndian: $0.pointee.sin_addr.s_addr) }
            }
            let ip = ipv4(addr)
            out.append(Interface(ip: "\(ip >> 24).\(ip >> 16 & 255).\(ip >> 8 & 255).\(ip & 255)", prefix: ipv4(mask).nonzeroBitCount))
        }
        return out
    }
}
