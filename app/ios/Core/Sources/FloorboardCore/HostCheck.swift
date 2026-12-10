import Foundation

/// Checks that an address is a Floorboard host: `/healthz` says "ok" and `/status` starts with "Floorboard Host".
public enum HostCheck {
    public typealias Get = @Sendable (_ url: String, _ timeout: TimeInterval) async throws -> (status: Int, text: String)

    /// Nil when the host is fine, otherwise what to tell the user.
    public static func problem(_ origin: String, timeout: TimeInterval = 3, get: Get) async -> String? {
        let notFloorboard = "Something answered, but it is not a Floorboard host."
        do {
            let h = try await get(origin + "/healthz", timeout)
            guard h.status == 200, h.text.trimmingCharacters(in: .whitespacesAndNewlines) == "ok" else { return notFloorboard }
        } catch {
            return "Could not reach the host. Check the address and that you are on the same network."
        }
        do {
            let s = try await get(origin + "/status", timeout)
            return s.status == 200 && s.text.hasPrefix("Floorboard Host") ? nil : notFloorboard
        } catch {
            return "The host did not answer its status page."
        }
    }
}
