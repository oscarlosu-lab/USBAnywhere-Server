// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - Dynamic Control Server (TCP Port 3241)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation

#if canImport(Darwin)
import Darwin
#elseif canImport(Glibc)
import Glibc
#endif

public final class MacControlRateLimiter {
    private static let loopbackIPs: Set<String> = ["127.0.0.1", "::1", "::ffff:127.0.0.1", ""]
    private let lock = NSLock()
    private let maxFailures: Int
    private let failureWindow: TimeInterval
    private let lockoutSeconds: TimeInterval
    private let burstLimit: Int
    private let burstWindow: TimeInterval
    private var failures: [String: [TimeInterval]] = [:]
    private var lockouts: [String: TimeInterval] = [:]
    private var requests: [String: [TimeInterval]] = [:]

    public init(
        maxFailures: Int = 5,
        failureWindow: TimeInterval = 60.0,
        lockoutSeconds: TimeInterval = 300.0,
        burstLimit: Int = 30,
        burstWindow: TimeInterval = 10.0
    ) {
        self.maxFailures = maxFailures
        self.failureWindow = failureWindow
        self.lockoutSeconds = lockoutSeconds
        self.burstLimit = burstLimit
        self.burstWindow = burstWindow
    }

    private func isLoopback(_ ip: String) -> Bool {
        Self.loopbackIPs.contains(ip.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    public func isLockedOut(clientIP: String, now: TimeInterval = Date().timeIntervalSince1970) -> Bool {
        if isLoopback(clientIP) { return false }
        lock.lock()
        defer { lock.unlock() }
        guard let until = lockouts[clientIP] else { return false }
        if now >= until {
            lockouts.removeValue(forKey: clientIP)
            return false
        }
        return true
    }

    public func allowRequest(clientIP: String, now: TimeInterval = Date().timeIntervalSince1970) -> Bool {
        if isLoopback(clientIP) { return true }
        lock.lock()
        defer { lock.unlock() }
        let cutoff = now - burstWindow
        var hist = (requests[clientIP] ?? []).filter { $0 > cutoff }
        if hist.count >= burstLimit {
            requests[clientIP] = hist
            return false
        }
        hist.append(now)
        requests[clientIP] = hist
        return true
    }

    @discardableResult
    public func recordAuthFailure(clientIP: String, now: TimeInterval = Date().timeIntervalSince1970) -> Bool {
        if isLoopback(clientIP) { return false }
        lock.lock()
        defer { lock.unlock() }
        let cutoff = now - failureWindow
        var list = (failures[clientIP] ?? []).filter { $0 > cutoff }
        list.append(now)
        if list.count >= maxFailures {
            failures.removeValue(forKey: clientIP)
            lockouts[clientIP] = now + lockoutSeconds
            return true
        }
        failures[clientIP] = list
        return false
    }

    public func recordAuthSuccess(clientIP: String) {
        lock.lock()
        defer { lock.unlock() }
        failures.removeValue(forKey: clientIP)
        lockouts.removeValue(forKey: clientIP)
    }
}

public final class ControlServer {
    private static let rateLimiter = MacControlRateLimiter()
    public static let shared = ControlServer()
    public static let defaultControlPort: UInt16 = 3241

    private var serverSocket: Int32 = -1
    private var isRunning: Bool = false
    private let queue = DispatchQueue(label: "com.usbanywhere.server.mac.control", attributes: .concurrent)

    private init() {}

    public static func isClientIPAllowed(_ ip: String) -> Bool {
        let raw = ProcessInfo.processInfo.environment["USBANYWHERE_ALLOWED_IPS"] ?? ""
        let allowed = raw.split(separator: ",").map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        if allowed.isEmpty { return true }
        return ip == "127.0.0.1" || ip == "::1" || allowed.contains(ip)
    }

    public func start(port: UInt16 = ControlServer.defaultControlPort) {
        guard !isRunning else { return }

        serverSocket = socket(AF_INET, SOCK_STREAM, 0)
        guard serverSocket >= 0 else { return }

        var yes: Int32 = 1
        setsockopt(serverSocket, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))

        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        addr.sin_addr.s_addr = in_addr_t(0) // INADDR_ANY

        let bindResult = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                bind(serverSocket, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }

        guard bindResult == 0 else {
            close(serverSocket)
            serverSocket = -1
            return
        }

        guard listen(serverSocket, 8) == 0 else {
            close(serverSocket)
            serverSocket = -1
            return
        }

        isRunning = true
        queue.async { [weak self] in
            self?.acceptLoop()
        }
    }

    public func stop() {
        isRunning = false
        if serverSocket >= 0 {
            close(serverSocket)
            serverSocket = -1
        }
    }

    private func acceptLoop() {
        while isRunning && serverSocket >= 0 {
            var clientAddr = sockaddr_in()
            var clientLen = socklen_t(MemoryLayout<sockaddr_in>.size)
            let clientFd = withUnsafeMutablePointer(to: &clientAddr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    accept(serverSocket, $0, &clientLen)
                }
            }

            guard clientFd >= 0 else {
                if !isRunning { break }
                continue
            }

            let clientIP = String(cString: inet_ntoa(clientAddr.sin_addr))
            guard Self.isClientIPAllowed(clientIP) else {
                let denied = "{\"status\":\"DENIED\",\"message\":\"Client IP not allowed\"}\n"
                _ = denied.withCString { send(clientFd, $0, strlen($0), 0) }
                close(clientFd)
                continue
            }
            queue.async { [weak self] in
                self?.handleClient(fd: clientFd, clientIP: clientIP)
            }
        }
    }

    private func handleClient(fd: Int32, clientIP: String) {
        defer { close(fd) }

        if Self.rateLimiter.isLockedOut(clientIP: clientIP) || !Self.rateLimiter.allowRequest(clientIP: clientIP) {
            let limited = "{\"status\":\"RATE_LIMITED\",\"message\":\"Rate limit exceeded\"}\n"
            _ = limited.withCString { send(fd, $0, strlen($0), 0) }
            return
        }

        var buffer = [UInt8](repeating: 0, count: 1024)
        let bytesRead = recv(fd, &buffer, buffer.count, 0)
        guard bytesRead > 0 else { return }

        let rawCommand = String(decoding: buffer[0..<bytesRead], as: UTF8.self)
        let response = Self.processCommand(rawCommand)
        if response.contains("\"status\":\"DENIED\"") || response.contains("\"status\": \"DENIED\"") {
            Self.rateLimiter.recordAuthFailure(clientIP: clientIP)
        } else {
            Self.rateLimiter.recordAuthSuccess(clientIP: clientIP)
        }
        if let data = (response + "\n").data(using: .utf8) {
            _ = data.withUnsafeBytes { rawBuf in
                send(fd, rawBuf.baseAddress, data.count, 0)
            }
        }
    }

    /// Processes a single control command and returns a JSON response line
    public static func processCommand(_ rawInput: String) -> String {
        let trimmed = rawInput.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return #"{"status": "ERROR", "message": "Empty command"}"#
        }

        let parts = trimmed.split(separator: " ").map(String.init)
        let cmd = parts[0].uppercased()

        switch cmd {
        case "LIST":
            let devices = IOKitDeviceManager.shared.enumerateDevices()
            let lines = devices.map { $0.dynamicInventoryLine }
            var payload: [String: Any] = [
                "status": "OK",
                "devices": lines
            ]
            // iManufacturer / iProduct from IOKit ("USB Vendor Name" / "USB Product Name"):
            // a naming fallback for clients. Optional key; older clients ignore it.
            let names = ControlServer.descriptorNames(devices.map { (busId: $0.busId, manufacturer: $0.manufacturer, product: $0.productName) })
            if !names.isEmpty {
                payload["descriptor_names"] = names
            }
            return encodeJSON(payload)

        case "BIND":
            guard parts.count >= 2 else {
                return #"{"status": "ERROR", "message": "Missing busid"}"#
            }
            let targetBus = parts[1]
            let check = IOKitDeviceManager.shared.isDeviceExportAllowed(busId: targetBus)
            if !check.allowed {
                return encodeJSON([
                    "status": "DENIED",
                    "busid": targetBus,
                    "action": "bind",
                    "message": check.reason
                ])
            }
            let ok = IOKitDeviceManager.shared.bindDevice(busId: targetBus, dynamic: true)
            return encodeJSON([
                "status": ok ? "OK" : "ERROR",
                "busid": targetBus,
                "action": "bind"
            ])

        case "UNBIND":
            guard parts.count >= 2 else {
                return #"{"status": "ERROR", "message": "Missing busid"}"#
            }
            let targetBus = parts[1]
            let ok = IOKitDeviceManager.shared.unbindDevice(busId: targetBus)
            return encodeJSON([
                "status": ok ? "OK" : "ERROR",
                "busid": targetBus,
                "action": "unbind"
            ])

        case "STATUS":
            let devices = IOKitDeviceManager.shared.enumerateDevices()
            let devList: [[String: Any]] = devices.map { dev in
                [
                    "busid": dev.busId,
                    "vid_pid": dev.vidPidString,
                    "name": dev.displayName,
                    "bound": dev.isBound,
                    "connected_clients": dev.isClaimed ? 1 : 0
                ]
            }
            let payload: [String: Any] = [
                "status": "OK",
                "running": true,
                "port_active": true,
                "service_manager": "launchd",
                "devices": devList
            ]
            return encodeJSON(payload)

        case "POLICY":
            let st = IOKitDeviceManager.shared.getState()
            let pol: [String: Any] = [
                "allow_all": st.allowAll,
                "allowlist": st.allowlist,
                "denylist": st.denylist,
                "protect_local_hid": st.protectLocalHid,
                "skip_classes": ["09"]
            ]
            return encodeJSON(["status": "OK", "policy": pol])

        default:
            return #"{"status": "ERROR", "message": "Unknown command"}"#
        }
    }

    private static func encodeJSON(_ dict: [String: Any]) -> String {
        guard let data = try? JSONSerialization.data(withJSONObject: dict, options: []),
              let str = String(data: data, encoding: .utf8) else {
            return #"{"status": "ERROR", "message": "Serialization failed"}"#
        }
        return str
    }
    static let descriptorMaxLength = 126

    /// Removes control characters, collapses whitespace and caps the length.
    static func sanitizeDescriptor(_ value: String?) -> String {
        guard let value = value else { return "" }
        var out = ""
        var lastSpace = true
        for scalar in value.unicodeScalars {
            if CharacterSet.whitespacesAndNewlines.contains(scalar) {
                if !lastSpace { out.append(" ") }
                lastSpace = true
            } else if !CharacterSet.controlCharacters.contains(scalar) && scalar != "\u{FFFD}" {
                out.unicodeScalars.append(scalar)
                lastSpace = false
            }
        }
        var text = out.trimmingCharacters(in: .whitespaces)
        if text.count > descriptorMaxLength {
            text = String(text.prefix(descriptorMaxLength)).trimmingCharacters(in: .whitespaces)
        }
        return text
    }

    /// busid -> ["manufacturer": ..., "product": ...] for the LIST "descriptor_names" field.
    static func descriptorNames(_ devices: [(busId: String, manufacturer: String?, product: String?)]) -> [String: [String: String]] {
        var result: [String: [String: String]] = [:]
        for device in devices where !device.busId.isEmpty {
            var entry: [String: String] = [:]
            let manufacturer = sanitizeDescriptor(device.manufacturer)
            let product = sanitizeDescriptor(device.product)
            if !manufacturer.isEmpty { entry["manufacturer"] = manufacturer }
            if !product.isEmpty { entry["product"] = product }
            if !entry.isEmpty { result[device.busId] = entry }
        }
        return result
    }
}
