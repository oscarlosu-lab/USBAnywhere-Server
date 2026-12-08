// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - Diagnostic Bundle Exporter
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation

public enum DiagnosticsExporter {
    public static func defaultExportURL(appName: String = "USBAnywhere", preferredDirectory: URL? = nil) -> URL {
        let fm = FileManager.default
        let baseDir: URL
        if let preferred = preferredDirectory {
            baseDir = preferred
        } else if let desktop = fm.urls(for: .desktopDirectory, in: .userDomainMask).first {
            baseDir = desktop
        } else {
            baseDir = fm.temporaryDirectory
        }

        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyyMMdd_HHmmss"
        let ts = formatter.string(from: Date())
        return baseDir.appendingPathComponent("\(appName)_macOS_Diagnostics_\(ts).zip")
    }

    public static func buildDiagnosticReport(
        appName: String,
        version: String,
        primaryIp: String,
        serverPort: UInt16,
        isServerActive: Bool,
        devices: [USBDeviceInfo],
        recentLogs: [String],
        daemonLogTail: String? = nil
    ) -> String {
        var lines: [String] = []
        let nowStr = ISO8601DateFormatter().string(from: Date())
        lines.append("=== \(appName) macOS Server Diagnostic Report (\(nowStr)) ===")
        lines.append("Version: \(version)")
        lines.append("OS: \(ProcessInfo.processInfo.operatingSystemVersionString)")
        lines.append("Server Active: \(isServerActive)")
        lines.append("Primary IP: \(primaryIp):\(serverPort)")
        lines.append("Devices (\(devices.count)):")
        for dev in devices {
            lines.append("  \(dev.busId) [\(dev.vidPidString)] \(dev.displayName) | bound=\(dev.isBound) claimed=\(dev.isClaimed)")
        }

        lines.append("")
        lines.append("Recent UI Logs (\(recentLogs.count)):")
        for entry in recentLogs.prefix(200) {
            lines.append("  \(redactLine(entry))")
        }

        if let tail = daemonLogTail, !tail.isEmpty {
            lines.append("")
            lines.append("Daemon Log Tail:")
            for entry in tail.components(separatedBy: .newlines) {
                lines.append("  \(redactLine(entry))")
            }
        }

        return lines.joined(separator: "\n")
    }

    @discardableResult
    public static func exportBundle(
        to outputURL: URL? = nil,
        appName: String = "USBAnywhere",
        version: String,
        primaryIp: String,
        serverPort: UInt16,
        isServerActive: Bool,
        devices: [USBDeviceInfo],
        recentLogs: [String],
        daemonLogPath: String = LaunchdService.logPath
    ) throws -> URL {
        let fm = FileManager.default
        let targetZip = outputURL ?? defaultExportURL(appName: appName)
        let parentDir = targetZip.deletingLastPathComponent()
        if !fm.fileExists(atPath: parentDir.path) {
            try fm.createDirectory(at: parentDir, withIntermediateDirectories: true)
        }

        var daemonTail: String? = nil
        if let raw = try? String(contentsOfFile: daemonLogPath, encoding: .utf8) {
            let split = raw.components(separatedBy: .newlines)
            daemonTail = split.suffix(200).joined(separator: "\n")
        }

        let report = buildDiagnosticReport(
            appName: appName,
            version: version,
            primaryIp: primaryIp,
            serverPort: serverPort,
            isServerActive: isServerActive,
            devices: devices,
            recentLogs: recentLogs,
            daemonLogTail: daemonTail
        )

        let staging = fm.temporaryDirectory.appendingPathComponent("\(appName)_diag_\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: staging, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: staging) }

        try report.write(to: staging.appendingPathComponent("summary.txt"), atomically: true, encoding: .utf8)
        let uiText = recentLogs.map(redactLine).joined(separator: "\n")
        try uiText.write(to: staging.appendingPathComponent("ui_activity.log"), atomically: true, encoding: .utf8)

        let dittoPath = "/usr/bin/ditto"
        if fm.isExecutableFile(atPath: dittoPath) {
            if fm.fileExists(atPath: targetZip.path) {
                try? fm.removeItem(at: targetZip)
            }
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: dittoPath)
            proc.arguments = ["-c", "-k", "--norsrc", staging.path, targetZip.path]
            try proc.run()
            proc.waitUntilExit()
            if proc.terminationStatus == 0 && fm.fileExists(atPath: targetZip.path) {
                return targetZip
            }
        }

        let fallbackTxt = targetZip.deletingPathExtension().appendingPathExtension("txt")
        try report.write(to: fallbackTxt, atomically: true, encoding: .utf8)
        return fallbackTxt
    }

    private static func redactLine(_ line: String) -> String {
        let lower = line.lowercased()
        if lower.contains("control_token") || lower.contains("token=") || lower.contains("authorization:") {
            return "<redacted sensitive log line>"
        }
        return line
    }
}
