// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - GitHub Releases & SHA256SUMS Updater
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation
#if canImport(CryptoKit)
import CryptoKit
#endif

public struct MacUpdateRelease: Equatable {
    public let currentVersion: String
    public let latestVersion: String
    public let updateAvailable: Bool
    public let downloadUrl: URL?
    public let assetName: String?
    public let sha256SumsUrl: URL?
    public let htmlUrl: URL?

    public init(
        currentVersion: String,
        latestVersion: String,
        updateAvailable: Bool,
        downloadUrl: URL? = nil,
        assetName: String? = nil,
        sha256SumsUrl: URL? = nil,
        htmlUrl: URL? = nil
    ) {
        self.currentVersion = currentVersion
        self.latestVersion = latestVersion
        self.updateAvailable = updateAvailable
        self.downloadUrl = downloadUrl
        self.assetName = assetName
        self.sha256SumsUrl = sha256SumsUrl
        self.htmlUrl = htmlUrl
    }
}

public enum MacUpdateChecker {
    public static let releasesApiUrl = "https://api.github.com/repos/oscarlosu-lab/USBAnywhere-Server/releases/latest"
    public static let autoCheckCooldownSeconds: TimeInterval = 12 * 3600
    public static let postponeDurationSeconds: TimeInterval = 24 * 3600
    private static let allowedHosts: Set<String> = [
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"
    ]

    public static func currentAppVersion() -> String {
        (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String)?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? "0.0.0"
    }

    public static func isTrustedUrl(_ url: URL) -> Bool {
        guard url.scheme?.lowercased() == "https",
              let host = url.host?.lowercased(),
              allowedHosts.contains(host),
              !url.path.contains("..") else {
            return false
        }
        return true
    }

    public static func normalizeVersion(_ raw: String) -> String {
        raw.trimmingCharacters(in: CharacterSet(charactersIn: "vV "))
    }

    public static func shouldRunAutomaticCheck(
        autoCheckEnabled: Bool,
        lastCheckUtc: Date?,
        nowUtc: Date,
        cooldown: TimeInterval = autoCheckCooldownSeconds
    ) -> Bool {
        guard autoCheckEnabled else { return false }
        guard let lastCheckUtc else { return true }
        if nowUtc < lastCheckUtc { return true }
        return nowUtc.timeIntervalSince(lastCheckUtc) >= cooldown
    }

    public static func shouldPrompt(
        currentVersion: String,
        latestVersion: String,
        autoCheckEnabled: Bool,
        skippedVersion: String,
        snoozeUntilUtc: Date?,
        nowUtc: Date,
        isManualCheck: Bool
    ) -> Bool {
        guard isNewerVersion(latest: latestVersion, current: currentVersion) else { return false }
        if isManualCheck { return true }
        guard autoCheckEnabled else { return false }
        if let snoozeUntilUtc, nowUtc < snoozeUntilUtc { return false }
        let normSkipped = normalizeVersion(skippedVersion).lowercased()
        let normLatest = normalizeVersion(latestVersion).lowercased()
        if !normSkipped.isEmpty && normSkipped == normLatest { return false }
        return true
    }

    public static func parseLatestReleaseJson(_ data: Data, currentVersion: String) -> MacUpdateRelease? {
        guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let tag = (obj["tag_name"] as? String) ?? ""
        let latest = normalizeVersion(tag)
        let current = normalizeVersion(currentVersion)
        let htmlUrl = (obj["html_url"] as? String).flatMap { URL(string: $0) }

        var downloadUrl: URL?
        var assetName: String?
        var sumsUrl: URL?

        if let assets = obj["assets"] as? [[String: Any]] {
            for asset in assets {
                guard let name = asset["name"] as? String,
                      let urlStr = asset["browser_download_url"] as? String,
                      let url = URL(string: urlStr) else { continue }
                if name.caseInsensitiveCompare("SHA256SUMS-macOS.txt") == .orderedSame {
                    sumsUrl = url
                } else if name.caseInsensitiveCompare("SHA256SUMS.txt") == .orderedSame && sumsUrl == nil {
                    sumsUrl = url
                } else {
                    let lower = name.lowercased()
                    let isDmg = lower.hasSuffix(".dmg")
                    let isAppZip = lower.contains("macos") && lower.hasSuffix(".app.zip")
                    let isMacZip = lower.contains("macos") && lower.hasSuffix(".zip")
                    if isDmg || isAppZip || isMacZip {
                        let currentLower = assetName?.lowercased() ?? ""
                        let currentIsPreferred = currentLower.hasSuffix(".dmg") || currentLower.hasSuffix(".app.zip")
                        if downloadUrl == nil || ((isDmg || isAppZip) && !currentIsPreferred) {
                            assetName = name
                            downloadUrl = url
                        }
                    }
                }
            }
        }

        let isNewer = isNewerVersion(latest: latest, current: current)
        return MacUpdateRelease(
            currentVersion: current,
            latestVersion: latest.isEmpty ? current : latest,
            updateAvailable: isNewer,
            downloadUrl: downloadUrl,
            assetName: assetName,
            sha256SumsUrl: sumsUrl,
            htmlUrl: htmlUrl
        )
    }

    public static func fetchLatestRelease(currentVersion: String, completion: @escaping (MacUpdateRelease?) -> Void) {
        guard let url = URL(string: releasesApiUrl) else {
            completion(nil)
            return
        }
        var request = URLRequest(url: url, timeoutInterval: 15)
        request.setValue("USBAnywhere-Server-Mac/\(currentVersion)", forHTTPHeaderField: "User-Agent")
        URLSession.shared.dataTask(with: request) { data, response, _ in
            guard let http = response as? HTTPURLResponse, http.statusCode == 200, let data else {
                completion(nil)
                return
            }
            completion(parseLatestReleaseJson(data, currentVersion: currentVersion))
        }.resume()
    }

    public static func downloadAndVerify(
        release: MacUpdateRelease,
        completion: @escaping (Result<URL, Error>) -> Void
    ) {
        guard let assetUrl = release.downloadUrl,
              let assetName = release.assetName,
              let sumsUrl = release.sha256SumsUrl,
              isTrustedUrl(assetUrl),
              isTrustedUrl(sumsUrl) else {
            completion(.failure(NSError(domain: "MacUpdateChecker", code: 1, userInfo: [NSLocalizedDescriptionKey: "Missing or untrusted update/checksum URL."])))
            return
        }

        URLSession.shared.dataTask(with: sumsUrl) { sumsData, sumsResp, sumsErr in
            if let sumsErr {
                completion(.failure(sumsErr))
                return
            }
            guard let http = sumsResp as? HTTPURLResponse, http.statusCode == 200,
                  let sumsData,
                  let sumsText = String(data: sumsData, encoding: .utf8),
                  let expectedHex = parseSha256Sums(sumsText)[assetName] else {
                completion(.failure(NSError(domain: "MacUpdateChecker", code: 2, userInfo: [NSLocalizedDescriptionKey: "Checksum entry not found in SHA256SUMS.txt."])))
                return
            }

            URLSession.shared.dataTask(with: assetUrl) { fileData, fileResp, fileErr in
                if let fileErr {
                    completion(.failure(fileErr))
                    return
                }
                guard let fileHttp = fileResp as? HTTPURLResponse, fileHttp.statusCode == 200,
                      let fileData,
                      verifySha256(data: fileData, expectedHex: expectedHex) else {
                    completion(.failure(NSError(domain: "MacUpdateChecker", code: 3, userInfo: [NSLocalizedDescriptionKey: "SHA-256 verification failed."])))
                    return
                }

                let tempDir = FileManager.default.temporaryDirectory
                    .appendingPathComponent("usbanywhere-upd-\(UUID().uuidString)", isDirectory: true)
                let safeName = (assetName as NSString).lastPathComponent
                let destUrl = tempDir.appendingPathComponent(safeName)
                do {
                    try FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
                    try fileData.write(to: destUrl, options: .atomic)
                    completion(.success(destUrl))
                } catch {
                    try? FileManager.default.removeItem(at: tempDir)
                    completion(.failure(error))
                }
            }.resume()
        }.resume()
    }

    public static func isNewerVersion(latest: String, current: String) -> Bool {
        let parse: (String) -> [Int] = { v in
            v.trimmingCharacters(in: CharacterSet(charactersIn: "vV "))
                .split(separator: "-")
                .first?
                .split(separator: ".")
                .compactMap { Int($0) } ?? []
        }
        let a = parse(latest)
        let b = parse(current)
        let count = max(a.count, b.count)
        for i in 0..<count {
            let av = i < a.count ? a[i] : 0
            let bv = i < b.count ? b[i] : 0
            if av != bv { return av > bv }
        }
        return false
    }

    public static func parseSha256Sums(_ text: String) -> [String: String] {
        var result: [String: String] = [:]
        for line in text.split(whereSeparator: \.isNewline) {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty { continue }
            let parts = trimmed.split(whereSeparator: \.isWhitespace)
            if parts.count >= 2 {
                let hash = String(parts[0]).lowercased()
                let file = String(parts[1]).trimmingCharacters(in: CharacterSet(charactersIn: "*"))
                if hash.count == 64 {
                    result[file] = hash
                }
            }
        }
        return result
    }

    public static func verifySha256(data: Data, expectedHex: String) -> Bool {
        #if canImport(CryptoKit)
        let digest = SHA256.hash(data: data)
        let hex = digest.map { String(format: "%02x", $0) }.joined()
        return hex == expectedHex.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        #else
        return false
        #endif
    }
}
