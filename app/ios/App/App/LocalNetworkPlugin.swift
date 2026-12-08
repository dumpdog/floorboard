import Foundation
import Capacitor

/// The device's IPv4 addresses on Wi-Fi or Ethernet (en*), so the setup screen can sweep the right subnet.
/// Not compiled or run yet: written on Windows, see app/IOS.md.
@objc(LocalNetworkPlugin)
public class LocalNetworkPlugin: CAPPlugin, CAPBridgedPlugin {
    public let identifier = "LocalNetworkPlugin"
    public let jsName = "LocalNetwork"
    public let pluginMethods: [CAPPluginMethod] = [
        CAPPluginMethod(name: "getInterfaces", returnType: CAPPluginReturnPromise)
    ]

    @objc func getInterfaces(_ call: CAPPluginCall) {
        var result: [[String: Any]] = []
        var head: UnsafeMutablePointer<ifaddrs>?
        if getifaddrs(&head) == 0, let first = head {
            var cur: UnsafeMutablePointer<ifaddrs>? = first
            while let p = cur {
                defer { cur = p.pointee.ifa_next }
                guard let addr = p.pointee.ifa_addr, addr.pointee.sa_family == UInt8(AF_INET),
                      let mask = p.pointee.ifa_netmask else { continue }
                let name = String(cString: p.pointee.ifa_name)
                guard name.hasPrefix("en") else { continue }   // Wi-Fi / Ethernet; skips cellular (pdp_ip*) and VPN (utun*)
                var ipBuf = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                getnameinfo(addr, socklen_t(addr.pointee.sa_len), &ipBuf, socklen_t(ipBuf.count), nil, 0, NI_NUMERICHOST)
                let maskBits = mask.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { UInt32(bigEndian: $0.pointee.sin_addr.s_addr) }
                result.append(["ip": String(cString: ipBuf), "prefix": maskBits.nonzeroBitCount])
            }
            freeifaddrs(head)
        }
        call.resolve(["interfaces": result])
    }
}