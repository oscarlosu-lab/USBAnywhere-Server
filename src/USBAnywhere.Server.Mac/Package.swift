// swift-tools-version: 5.9
// The swift-tools-version declares the minimum version of Swift required to build this package.

import PackageDescription

let package = Package(
    name: "USBAnywhereServerMac",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(
            name: "usbanywhere-server-mac",
            targets: ["USBAnywhereServerMac"]
        )
    ],
    dependencies: [],
    targets: [
        .target(
            name: "MacObjCGuard",
            path: "Sources/MacObjCGuard",
            publicHeadersPath: "include"
        ),
        .executableTarget(
            name: "USBAnywhereServerMac",
            dependencies: ["MacObjCGuard"],
            path: "Sources",
            exclude: ["MacObjCGuard"],
            linkerSettings: [
                .linkedFramework("IOKit"),
                .linkedFramework("IOUSBHost"),
                .linkedFramework("AVFoundation"),
                .linkedFramework("CoreFoundation"),
                .linkedFramework("Network"),
                .linkedFramework("AppKit"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("UserNotifications")
            ]
        ),
        .testTarget(
            name: "USBAnywhereServerMacTests",
            dependencies: ["USBAnywhereServerMac"],
            path: "Tests"
        )
    ]
)
