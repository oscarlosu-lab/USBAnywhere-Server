// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - GUI Server View Model
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation
import Combine
#if canImport(SwiftUI)
import SwiftUI
#endif
#if canImport(AppKit)
import AppKit
#endif

public final class ServerViewModel: ObservableObject {
    @Published public var isServerActive: Bool = false
    @Published public var devices: [USBDeviceInfo] = []
    @Published public var activeClientsCount: Int = 0
    @Published public var primaryIpAddress: String = "127.0.0.1"
    @Published public var logs: [String] = []
    @Published public var searchText: String = ""
    @Published public var autoBindCount: Int = 0
    @Published public var serverPort: UInt16 = 3240
    @Published public var showingSettings: Bool = false
    @Published public var showNotifications: Bool {
        didSet {
            UserDefaults.standard.set(showNotifications, forKey: "ShowNotifications")
        }
    }
    @Published public var autoCheckUpdates: Bool {
        didSet {
            UserDefaults.standard.set(autoCheckUpdates, forKey: "AutoCheckUpdates")
        }
    }
    @Published public var pendingUpdate: MacUpdateRelease? = nil
    @Published public var currentLanguage: String {
        didSet {
            UserDefaults.standard.set(currentLanguage, forKey: "AppLanguage")
        }
    }

    private var server: USBIPServer?
    private var timer: Timer?

    public init() {
        let savedLang = UserDefaults.standard.string(forKey: "AppLanguage")
        self.currentLanguage = MacAppLocalization.resolveLanguage(saved: savedLang)
        if UserDefaults.standard.object(forKey: "ShowNotifications") == nil {
            self.showNotifications = true
        } else {
            self.showNotifications = UserDefaults.standard.bool(forKey: "ShowNotifications")
        }
        if UserDefaults.standard.object(forKey: "AutoCheckUpdates") == nil {
            self.autoCheckUpdates = true
        } else {
            self.autoCheckUpdates = UserDefaults.standard.bool(forKey: "AutoCheckUpdates")
        }
        detectPrimaryIP()
        refreshDevices()
        startDiscoveryServices()
        startBackgroundMonitoring()
        checkUpdatesIfNeeded(isManual: false)
    }

    public var isRightToLeft: Bool {
        MacAppLocalization.isRightToLeft(currentLanguage)
    }

    public var languageBadge: String {
        MacAppLocalization.languageBadge(for: currentLanguage)
    }

    public func t(_ key: String) -> String {
        MacAppLocalization.text(key, language: currentLanguage)
    }

    public func toggleLanguage() {
        currentLanguage = MacAppLocalization.toggleLanguage(current: currentLanguage)
    }

    public func checkUpdatesIfNeeded(isManual: Bool) {
        let now = Date()
        let lastCheck = UserDefaults.standard.object(forKey: "LastUpdateCheckUtc") as? Date
        if !isManual && !MacUpdateChecker.shouldRunAutomaticCheck(
            autoCheckEnabled: autoCheckUpdates,
            lastCheckUtc: lastCheck,
            nowUtc: now
        ) {
            return
        }

        let currentVersion = MacUpdateChecker.currentAppVersion()
        MacUpdateChecker.fetchLatestRelease(currentVersion: currentVersion) { [weak self] release in
            DispatchQueue.main.async {
                guard let self, let release else { return }
                UserDefaults.standard.set(now, forKey: "LastUpdateCheckUtc")
                let skipped = UserDefaults.standard.string(forKey: "SkippedUpdateVersion") ?? ""
                let snoozeUntil = UserDefaults.standard.object(forKey: "UpdateSnoozeUntilUtc") as? Date
                guard MacUpdateChecker.shouldPrompt(
                    currentVersion: release.currentVersion,
                    latestVersion: release.latestVersion,
                    autoCheckEnabled: self.autoCheckUpdates,
                    skippedVersion: skipped,
                    snoozeUntilUtc: snoozeUntil,
                    nowUtc: Date(),
                    isManualCheck: isManual
                ) else { return }

                self.pendingUpdate = release
                self.appendLog("⬆️ New version v\(release.latestVersion) available")
            }
        }
    }

    public func acceptPendingUpdate() {
        guard let release = pendingUpdate else { return }
        UserDefaults.standard.removeObject(forKey: "UpdateSnoozeUntilUtc")
        UserDefaults.standard.set("", forKey: "SkippedUpdateVersion")
        MacUpdateChecker.downloadAndVerify(release: release) { [weak self] result in
            DispatchQueue.main.async {
                switch result {
                case .success(let localUrl):
                    #if os(macOS)
                    // Opening a zip would unpack it out of sight in the temporary folder, so show it in Finder instead.
                    if localUrl.pathExtension.lowercased() == "dmg" {
                        NSWorkspace.shared.open(localUrl)
                    } else {
                        NSWorkspace.shared.activateFileViewerSelecting([localUrl])
                    }
                    self?.appendLog("⬇️ v\(release.latestVersion) downloaded and verified. Quit this app, open the file shown in Finder and move the new app to Applications.")
                    #endif
                    self?.pendingUpdate = nil
                case .failure(let err):
                    self?.appendLog("❌ Update verification failed: \(err.localizedDescription)")
                }
            }
        }
    }

    public func postponePendingUpdate() {
        let snooze = Date().addingTimeInterval(MacUpdateChecker.postponeDurationSeconds)
        UserDefaults.standard.set(snooze, forKey: "UpdateSnoozeUntilUtc")
        pendingUpdate = nil
    }

    public func skipPendingUpdate() {
        if let release = pendingUpdate {
            UserDefaults.standard.set(MacUpdateChecker.normalizeVersion(release.latestVersion), forKey: "SkippedUpdateVersion")
            UserDefaults.standard.removeObject(forKey: "UpdateSnoozeUntilUtc")
        }
        pendingUpdate = nil
    }

    public func startServer(port: UInt16 = 3240) {
        guard !isServerActive else { return }
        self.serverPort = port
        let srv = USBIPServer(port: port)
        srv.onLog = { [weak self] msg in
            self?.appendLog(msg)
            self?.refreshDevices()
        }
        server = srv
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            do {
                try self?.server?.start()
            } catch {
                DispatchQueue.main.async {
                    self?.appendLog("❌ Server error: \(error.localizedDescription)")
                    self?.isServerActive = false
                }
            }
        }
        isServerActive = true
        appendLog("✅ USBAnywhere Server active on TCP port \(port) (Control API: 3241)")
        MacNotificationService.notify(
            title: "USBAnywhere Server",
            body: "Listening on TCP port \(port)",
            enabled: showNotifications
        )
    }

    public func stopServer() {
        server?.stop()
        server = nil
        isServerActive = false
        appendLog("🛑 USBAnywhere Server stopped")
        MacNotificationService.notify(
            title: "USBAnywhere Server",
            body: "Server stopped",
            enabled: showNotifications
        )
    }

    public func toggleServer() {
        if isServerActive {
            stopServer()
        } else {
            startServer(port: serverPort)
        }
    }

    public func refreshDevices() {
        let rawDevices = IOKitDeviceManager.shared.enumerateDevices()
        let autoBound = AutoBindManager.shared.getAutoBoundList()
        
        // Auto-export remembered pinned devices
        for dev in rawDevices {
            if autoBound.contains(dev.vidPidString.uppercased()) && !dev.isBound {
                _ = IOKitDeviceManager.shared.bindDevice(busId: dev.busId)
                dev.isBound = true
            }
        }
        let claimedCount = rawDevices.filter { $0.isClaimed }.count
        
        DispatchQueue.main.async {
            self.devices = rawDevices
            self.autoBindCount = autoBound.count
            self.activeClientsCount = claimedCount
        }
    }

    public func toggleShare(device: USBDeviceInfo) {
        if device.isBound {
            _ = IOKitDeviceManager.shared.unbindDevice(busId: device.busId)
            device.isBound = false
            appendLog("⚪ Device unshared: \(device.displayName)")
        } else {
            let check = IOKitDeviceManager.shared.isDeviceExportAllowed(busId: device.busId, device: device)
            if !check.allowed {
                appendLog("🛡️ Blocked by policy: \(check.reason)")
                return
            }
            _ = IOKitDeviceManager.shared.bindDevice(busId: device.busId)
            device.isBound = true
            appendLog("🟢 Device shared: \(device.displayName) on Bus \(device.busId)")
        }
        refreshDevices()
    }

    public func shareAll() {
        let count = IOKitDeviceManager.shared.bindAllDevices()
        appendLog("⚡ Shared all non-hub USB peripherals (\(count) exported)")
        refreshDevices()
    }

    public func stopAll() {
        for dev in devices where dev.isBound {
            _ = IOKitDeviceManager.shared.unbindDevice(busId: dev.busId)
        }
        appendLog("🛑 Stopped sharing all devices")
        refreshDevices()
    }

    public func toggleAutoBind(device: USBDeviceInfo) {
        let isNowAutoBound = AutoBindManager.shared.toggleAutoBind(vidPid: device.vidPidString)
        if isNowAutoBound && !device.isBound {
            _ = IOKitDeviceManager.shared.bindDevice(busId: device.busId)
            device.isBound = true
        }
        appendLog("📌 Auto-Bind \(isNowAutoBound ? "enabled" : "disabled") for [\(device.vidPidString)] \(device.cleanProductName)")
        refreshDevices()
    }

    public func copyIpToClipboard() {
        #if os(macOS)
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(primaryIpAddress, forType: .string)
        appendLog("📋 Server IP '\(primaryIpAddress)' copied to clipboard")
        #endif
    }

    public func exportDiagnostics() {
        let devicesSnapshot = devices
        let logsSnapshot = logs
        let ipSnapshot = primaryIpAddress
        let portSnapshot = serverPort
        let activeSnapshot = isServerActive

        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            do {
                let url = try DiagnosticsExporter.exportBundle(
                    appName: "USBAnywhere",
                    version: "4.0.1",
                    primaryIp: ipSnapshot,
                    serverPort: portSnapshot,
                    isServerActive: activeSnapshot,
                    devices: devicesSnapshot,
                    recentLogs: logsSnapshot
                )
                DispatchQueue.main.async {
                    self?.appendLog("🩺 Diagnostics exported: \(url.path)")
                    #if os(macOS)
                    NSWorkspace.shared.activateFileViewerSelecting([url])
                    #endif
                }
            } catch {
                DispatchQueue.main.async {
                    self?.appendLog("❌ Failed to export diagnostics: \(error.localizedDescription)")
                }
            }
        }
    }

    public func appendLog(_ message: String) {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        let timestamp = formatter.string(from: Date())
        DispatchQueue.main.async {
            self.logs.insert("[\(timestamp)] \(message)", at: 0)
            if self.logs.count > 100 {
                self.logs.removeLast()
            }
        }
    }

    private func detectPrimaryIP() {
        var address = "127.0.0.1"
        var ifaddr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddr) == 0 else { return }
        defer { freeifaddrs(ifaddr) }

        var ptr = ifaddr
        while ptr != nil {
            let interface = ptr!.pointee
            let addrFamily = interface.ifa_addr.pointee.sa_family
            if addrFamily == UInt8(AF_INET) {
                let name = String(cString: interface.ifa_name)
                if name == "en0" || name.starts(with: "en") || name == "wlan0" {
                    var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                    getnameinfo(interface.ifa_addr, socklen_t(interface.ifa_addr.pointee.sa_len),
                                &hostname, socklen_t(hostname.count),
                                nil, socklen_t(0), NI_NUMERICHOST)
                    let ipStr = String(cString: hostname)
                    if !ipStr.starts(with: "127.") {
                        address = ipStr
                        break
                    }
                }
            }
            ptr = interface.ifa_next
        }
        self.primaryIpAddress = address
    }

    private func startDiscoveryServices() {
        ControlServer.shared.start()
        DiscoveryResponder.shared.start()
        BonjourPublisher.shared.start(port: Int(serverPort))
    }

    private func startBackgroundMonitoring() {
        timer = Timer.scheduledTimer(withTimeInterval: 2.0, repeats: true) { [weak self] _ in
            self?.refreshDevices()
        }
    }

    deinit {
        timer?.invalidate()
        ControlServer.shared.stop()
        DiscoveryResponder.shared.stop()
        BonjourPublisher.shared.stop()
        stopServer()
    }
}
