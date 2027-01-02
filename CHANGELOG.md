# CHANGELOG - USBAnywhere Server

## [Unreleased]

### Fixed
- **Devices connected through a local tunnel (Linux)**: with addresses such as `127.0.0.1:13240`, `usbanywhere-ctl` sent the list and stop-sharing messages to this computer instead of the remote server. The list could show devices from this computer, and disconnecting or going to sleep could stop sharing one of them.
- **Installer cleanup (Windows)**: removing leftovers of very old versions no longer relies on settings that any program of the user can change, so the installer cannot be led to delete a file from another folder.
- **Taking a device back (Linux)**: when the owner stopped sharing a device that a client was using, that client reconnected and took it again at once. Now it stays away until the owner shares the device again or another client uses it.
- **Two clients and one device (Linux)**: a client could take or release a device that another client was using. The server now answers that it is in use, as the Windows server does. A device can still be taken over when its client stops contacting the server. The Linux client now contacts it every 10 seconds while a device is attached, and so does the next Android version; Android 4.0.1 and earlier are protected only for the first 30 seconds.

## [4.0.1] - 2027-01-01

### Added
- **Update notice**: the Windows server shows a banner when a new version is available, with a 24-hour snooze and a skip-version option. Downloads are checked against the published SHA-256 before use.
- **Take a device back (Windows)**: the owner can disconnect a remote user from the server window. The device is released at once, and that computer cannot take it again for 5 minutes unless someone else uses it first or you stop and share it again.
- **Other USB sharing programs (Windows)**: the activity log tells you when VirtualHere, USB Network Gate, USB Redirector, FlexiHub or usbipd-win is running. Nothing is closed or blocked.
- **Move from SnakeUSBIP (Windows)**: the installer offers to uninstall SnakeUSBIP Server and keeps your settings, start-with-Windows choice and firewall access. Silent installations never remove it.

### Fixed
- **Devices "not available" after restarting Windows**: if Windows left the USB capture driver stopped, the server now starts it. Before, sharing kept failing until the driver was reinstalled.
- **Devices stay shared after a client releases them (Windows)**, and the log explains why a device could not be handed to a client.
- **Linux suspend and resume**: devices attached through a TCP port other than 3240 are restored through that same port.
- **Linux `usbanywhere-ctl` crash with attached devices**: `attach`, `detach` and `suspend` no longer fail when a device is already attached; the local vhci port and the remote TCP port are now kept separate.
- **Empty box instead of the diagnostics icon**: the diagnostics and log export buttons on Windows now use an icon that Windows can draw.
- **Uninstalling the Windows server while it is open**: the uninstaller now closes the server first. Before, it kept running and its program file was left behind.
- **Updating on macOS**: after the download, Finder now shows the new version. Before, it was unpacked in a hidden temporary folder and the update notice just disappeared.
- **Clear answer when a USB device is in use (Windows)**: connecting to a device that a program holds open no longer waits for more than a minute; the client says it is in use, in your language.
- **Portable update in folders with accents (Windows)**: updating the portable server now works when its folder name contains letters such as `ñ` or `á`; before, the old version stayed in place.
- **Update picks the right file (Windows)**: the Windows server only accepts Windows packages when looking for an update.

## [4.0.0] - 2026-12-29

### Added & Changed
- **Unified Ecosystem Version (`v4.0.0`)**: Aligned `USBAnywhere-Server`, `USBAnywhere`, and `USBAnywhere-Android` on `v4.0.0`.
- **100% Native Windows USB/IP Server Engine**: Removed third-party user-space server software (`usbipd-win`); `NativeUsbipServerEngine`, `NativeVBoxDriverInstaller`, `VBoxUsbMonClient`, and `VBoxUsbFilterManager` run directly over untouched Oracle-signed **`VBoxUSB 7.2.24`** kernel drivers (`VBoxUSB.{sys,inf,cat}` + `VBoxUSBMon.sys`), with conditional `NeedsDriverUpdate` checks and CfgMgr32+CyclePort capture lifecycle.
- **Legacy `usbipd-win` Anti-Hang Migration Fix**: Added `PrepareLegacyServicesForUninstall(5000)` and `IsLegacyUsbipdMonitorPresent()` so legacy `VBoxUSBMon` `STOP_PENDING` states exit cleanly with reboot code `3010` instead of stalling on `MsiInstaller Error 1921`, backed by regression tests (`354/354` .NET server tests).
- **Obsidian UX, 15-Language Quick Switcher & Diagnostics**: Modernized UI styling, instant `English ↔ System` language toggle across 15 locales, and 1-click Zero-Leak diagnostic export.
- **Complete Linux Uninstaller Parity**: Updated `scripts/uninstall-server-linux.sh` to remove `usbanywhere-autounbind.service`, legacy `usbanywhere-autobind.service`, `/etc/usbanywhere`, Avahi service, DualSense & autobind udev rules, and `/usr/local/bin/usbanywhere-mcp.py`.
- **Windows Server Startup Resilience (`#20`)**: Hardened `TlsTunnelService.CreateSelfSignedCertificate` against invalid/empty/non-IDN hostnames and PKCS#12 reload failures (with `EphemeralKeySet`/in-memory fallback), lazy-initialized `TlsTunnelService` only when enabled, guarded `InitializeNotifyIcon` (setting `Icon` before `Visible = true`) and `PowerModeChanged`, and added `LogService.UnwrapException` for actionable crash dialogs and full stack chains (`StartupResilienceTests`). Thanks to **[@wzb19880917](https://github.com/wzb19880917)** for reporting the startup crash.

## [3.7.1] - 2026-12-26

### Added & Fixed
- **Universal 6-Layer USB Device Name, Revision & Class Detection**: Resolves real hardware product names independently of the Windows OS language via a single-pass SetupAPI scan (`FriendlyName` → `oem*.inf` `DeviceDesc` → bus-reported `iProduct` with `&MI_xx` composite fallback → DirectInput/Joystick OEM registry → offline `usb.ids` + `usb.ids.extra` → cleaned `usbipd` / non-generic WMI / USB-IF `CompatibleIds` class fallback).
- **Offline `usb.ids` + `usb.ids.extra` Bundled in Windows Server (`ServerUsbIdsService`)**: Added offline database (`3,427` vendors, `20,538` products + `22,863` extra entries) to the build output and Inno Setup installer, filtering out generic placeholder entries.
- **Hardware Revision (`Rev`) & Icon/Type Accuracy**: Extracts `REV_xxxx` from `HardwareIds` and keeps `Revision` and `UsbClassCategory` synced on refresh. Fixed RGB/LED controllers (`AURA LED Controller`) no longer matching as Game Controllers, added `\bkb\b` / `\bmic\b` / `\bcam\b` / `Display` heuristics, and added USB-IF `CompatibleIds` fallback (`USB\Class_XX`) with exact prefix matching (`275/275` .NET server tests).
- **macOS Universal Build (`macos-15-intel`)**: Builds true Universal binaries (`arm64` + `x86_64`) reliably without arm64 runner queue timeouts.

## [3.7.0] - 2026-12-26

### Added & Hardened
- **Custom USB/IP TCP Port (`#45`)**: Added configurable listening port in Windows Server **Settings** (transparent TCP forwarder to `127.0.0.1:3240` with automatic Windows Defender Firewall updates, validated `SettingsWindow`, `STATUS`/`PAIR` `usbip_port`, clipboard `host:port`) and `usbanywhere-ctl policy port <port>` on Linux.
- **Multi-User & Shared Teams (`#44`)**: Added `DeviceOccupancyService` and Linux control-daemon parity for **Strict Shared-Only mode** (`OnlyExposeSharedDevices` / `only-shared on|off`), server-side nicknames keyed by `VID:PID:Serial` / `bus:<busid>` / `VID:PID` (`Set Nickname...` / `policy nickname`), occupant tracking with a 15-second explicit `CLAIM` grace window, and `REQUEST_RELEASE` / `POLL_REQUESTS` / `RESPOND_RELEASE` / `RELEASE_STATUS` workflow localized across all 15 languages.
- **macOS Swift URB Backpressure & `SetInterface` Hardening**: Added per-endpoint in-flight URB quotas (`32`) in `CancelRegistry`, decoupled `BoundedReplyWriter` (`256` queue, `5 s` timeout), synchronous pipe abort with guaranteed `defer` re-indexing and transient busy retry in `selectAlternateInterface`, interface-pause retry in `bulkOrInterruptTransfer`, benign HID `SET_IDLE`/`SET_PROTOCOL` stall handling, `HidIdleRateTracker`, and Bonjour `audio=1` TXT metadata.
- **TLS & CI Improvements**: Added TCP keep-alive (`20/5/3`), `NoDelay`, `AllowRenegotiation = false`, and `10 s` handshake timeouts in `TlsTunnelService` (`216/216` .NET server unit tests), Linux Avahi `platform=linux` TXT record, and split path-filtered `.github/workflows/ci-macos.yml` with concurrency cancellation.

## [3.6.1] - 2026-12-21
### Added & Hardened
- Added zero-allocation `UsbipWireGuard` for strict header/payload bounds, empty `OP_REP_DEVLIST` encoding, High-Speed `bInterval` microframe math, and fragmented stream reads.
- Hardened macOS Swift server: `EINTR` retry and bounds checks in `readExact`, negative-length guard in `ByteBuffer.readData`, `EndpointPauseCoordinator` keeping EP0 control transfers unblocked during endpoint pauses, transient `kIOReturnBusy`/`NotReady` control retry, asynchronous pipe aborts, and HS HID `bInterval=4` (1000 Hz).
- Added macOS LaunchAgent login-item toggle, safe `.app`-guarded `MacNotificationService`, `.app` bundle packaging with conditional Developer ID signing/notarization in CI (ad-hoc fallback when secrets are absent).
- Replaced hardcoded Windows Server toast attribution with dynamic assembly version and updated `Microsoft.Windows.CsWin32` to `0.3.382`.

## [3.6.0] - 2026-12-16

### Added & Hardened
- **macOS `IOUSBHost` & Diagnostics Parity**: Added `bInterval`-aware endpoint polling, synchronous abort and 30s drain on disconnect, stale session takeover (`ActiveSessionRegistry`), and anonymous `hardware_fingerprint.json` in `DiagnosticsExporter` bundles.
- **Linux Driver & Serial Guard**: Added `no_prebind_reset` serial guard, sysfs serial inspection, anonymous hardware fingerprint export in `usbanywhere-ctl`, and automatic Linux driver restoration on unbind.
- **macOS 15-Language i18n & Security**: Added 15-language localization with RTL support, TCP `3241` control rate limiting, firewall cleanup, and bumped `System.Management` to `10.0.16`.

## [3.5.8] - 2026-12-15

### Added & Fixed
- **Interface in 15 languages**: English, Spanish, Simplified Chinese, Japanese, Korean, German, French, Portuguese, Hindi, Arabic (right-to-left), Russian, Italian, Indonesian, Turkish and Polish, detected from the system language, with a one-click English ↔ System toggle.
- **Better device names**: an extra USB ID database plus a fallback to the device's own descriptor strings when a VID:PID is unknown.
- **Control suite & release hardening**: bumped `usbanywhere-ctl` to `3.6.8`, switched `SHA256SUMS.txt` to LF line endings, added timeouts to test subprocesses, aligned CodeQL `v4.39.6`, pinned `.NET 9`-compatible NuGet bounds, and added Spanish security policy (`SECURITY_ES.md`).

## [3.5.7] - 2026-12-10

### Added & Fixed
- **macOS `IOUSBHost` transport hardening**: `TCP_NODELAY` on USB/IP sockets for lower input latency, an Objective-C exception guard (`MacObjCGuard`) so IOKit exceptions no longer take down the daemon, and keepalive-aware idle handling that releases captured hardware when a client really disappears.
- **Linux server maintenance (`usbanywhere-ctl update`)**: New one-command updater; the installer no longer performs Arch/Manjaro partial upgrades (`pacman -Syu`), the systemd unit recovers cleanly on restart, and Steam Controller / Valve dongles (`28de`) are reset from `hid-steam` before binding.

## [3.5.6] - 2026-12-08

### Fixed & Hardened
- **macOS `IOUSBHost` Short-Packet Underrun Fix (`IOUSBHostSession.swift`)**: Accept `kIOReturnUnderrun` (`0xE00002E8`) when `actualLength > 0` on IN transfers instead of aborting valid short packets, verified with new `ProtocolTests.swift` unit tests.
- **VBoxUSB 7.2.x Driver Advisory (`DriverInstaller.cs`, `VBoxDriverAdvisoryTests.cs`)**: Added `EvaluateVBoxUsbDriverInf` to warn when `VBoxUSB.inf` is older than `7.2.14` on Windows 11.
- **macOS URB Framing, Owner-Only ACLs & Portable Thread Pool**: Consolidated owner-only ACL enforcement, macOS URB framing checks, and portable thread pool bounds.

## [3.5.5] - 2026-12-08

### Added & Improved
- **1-Click Detailed Diagnostic Log Export (`ServerDiagnosticsService`)**:
  - Added a visible **`🩺 Export Log`** button in the Activity Log header (and quick-export prompt inside `🔍 Diagnostics`) to package `summary.txt`, `ui_activity.log`, `usbipd_list.txt`, and the 3 most recent `.log` files into a `.zip` bundle (opened automatically in File Explorer with an optional GitHub Issues prompt).
  - Supports active/locked log files via `FileShare.ReadWrite` and strictly redacts `PIN`, `ControlToken`, and `WebhookUrl`.
- **macOS Server Diagnostic Export (`DiagnosticsExporter`)**:
  - Added an **`Export`** button in the SwiftUI Live Server Activity panel (reveals the `.zip` in Finder) plus `diagnostics` / `export-logs` CLI subcommands (`usbanywhere-server-mac export-logs`).
- **Linux & macOS CLI (`usbanywhere-ctl v3.6.5`)**:
  - Added `usbanywhere-ctl export-logs [-o path] [--json]` and interactive dashboard option `[e] Export Diagnostic ZIP` with bounded `lsusb`, `usbip`, `dmesg`, `journalctl`, and redacted `policy_redacted.json`.

## [3.5.4] - 2026-12-04

### Fixed & Hardened
- **macOS `IOUSBHost` Real USB Transport & Concurrency Hardening (`#14`)**:
  - Wired `IOUSBHostSession` into `URBHandler` (`makeTransport(for:)`) and rejected `OP_REQ_IMPORT` cleanly before `OP_REP_IMPORT OK` if `deviceCapture` fails instead of silently falling back to synthetic replies.
  - Replaced the global concurrent URB pool with per-`(endpoint, direction)` FIFO serial queues (`EndpointQueuePool`) and `maxPendingURBs = 128` back-pressure (`-EAGAIN`), preserving strict USB ordering without blocking `CMD_UNLINK`.
  - Enabled idle-safe `completionTimeout: 0` on IN/OUT pipes with `IOUSBHostPipe.__abort(with: .synchronous)` on `CMD_UNLINK` and disconnect, skipped queued unlinked URBs via `CancelRegistry.consumeIfCancelled(_:)`, fixed OUT `actualLength` & Zero-Length Packets (`nil` `NSMutableData?`), atomic `RET_UNLINK` (`-104`/`0`), `CLEAR_FEATURE(ENDPOINT_HALT)` `clearStall()`, Control/Bulk IN length clamping, `SO_KEEPALIVE` + `EAGAIN` retry/clean shutdown, and thread-safe `isRunning`/`lastInitError`.
- **Verification**: `106/106` .NET 9 xUnit + `20/20` macOS Swift XCTest passing (`5` `DiscoveryTests` + `15` `ProtocolTests`).
- **Community Credits**: Special thanks to **[@wxz2672554287](https://github.com/wxz2672554287)** for diagnosing and contributing the initial macOS `IOUSBHostSession` transport & `EAGAIN` keepalive fix (`#14`).

## [3.5.3] - 2026-12-03

### Added & Fixed
- **Strict Portable `usbipd-win` Detection (`DriverInstaller`, `UsbipdService`)**: Requires `HKLM\SOFTWARE\usbipd-win\Devices` and `<APPLICATIONFOLDER>\usbipd.exe` so the portable server prompts for driver installation cleanly before polling USB devices.
- **Game Controller OEM Name Resolution (`GameControllerNameService`, `UsbipdService`)**: Resolves friendly wheel, pedal, throttle, and HOTAS names from the Windows Joystick OEM registry instead of generic `USB Input Device` labels.
- **SimRacing & Flight-Sim Icons (`DeviceIconHelper`)**: Added CAMMUS (`0x3416`), Moza Racing (`0x346E`), Thrustmaster (`0x044F`), Fanatec (`0x0EB7`), VKB (`0x231D`), VIRPIL (`0x3344`), WinWing (`0x4098`), and sim-rig keywords (`wheel`, `throttle`, `rudder`, `pedal`, `hotas`, `yoke`).
- **Verification**: `106/106` xUnit tests passing (`ServerImprovementsTests` added).
- **Community Credits**: Special thanks to **[@drowhunter](https://github.com/drowhunter)** (from the Yaw U Extreme Flight Discord / `drowhunter/USBAnywhere-Server`) for identifying and prototyping these improvements.

## [3.5.2] - 2026-12-02

### Changed & Fixed
- **Instant `asInvoker` Launch & On-Demand Elevation (`app.manifest`, `App.xaml.cs`, `UsbipdService`, `FirewallService`, `DriverInstaller`, `USBAnywhere-Server.iss`)**:
  - Switched Windows application manifest from `requireAdministrator` to `asInvoker` and installer post-install launch to `runascurrentuser`, eliminating silent/hidden UAC startup stalls.
  - Elevated `usbipd` bind/unbind commands (`Verb = "runas"`), in-place `msiexec`/`winget` driver install/uninstall, and single-UAC batched `netsh -f` firewall rules on demand with clean UAC cancellation handling (`NativeErrorCode == 1223`).
  - Added mutex-safe `App.TryRestartAsAdmin()` triggered from the clickable amber `USER`/`USUARIO` header badge (`MainWindow.xaml.cs`).

## [3.5.1] - 2026-12-02

### Fixed
- **Runtime Version Display**: Show actual assembly version in server startup log and window header instead of stale hardcoded string (`755be8d`).
- **Windows Installer Localization (`#27`)**: Localized Inno Setup tasks and uninstall shortcuts for English and Spanish via `[CustomMessages]` in `USBAnywhere-Server.iss`.
- **macOS & Avahi Version Parity**: Synchronized Swift server UI, Bonjour TXT metadata, and Linux Avahi service template to `3.5.1`.

## [3.5.0] - 2026-11-27

### Added
- **Unified `PAIR` / `TOKEN` Endpoint & Optional TLS 1.3 Tunnel (`PairingService`, `TlsTunnelService`)**:
  - Added single-use 6-digit pairing codes (5-minute TTL, 5-failure lockout), `BindAddress` TCP/UDP/firewall scoping (`3240, 3241, 3243`), TLS SHA-256 fingerprint advertisement, and `Rev` hardware revision column (`[Rev:XXXX]`) in Windows Server UI and `LIST`.
- **Windows Wake-from-Sleep Sync & Multi-Session Isolation (`SessionIsolationService`)**:
  - Automatically re-synchronizes USB inventory on `PowerModes.Resume` and enforces WTS session isolation settings.
- **macOS `IOUSBHost` Real USB Transport, Virtual UAC1 Mac Mic & Updater (`IOUSBHostSession.swift`, `VirtualMacMicDevice.swift`, `MacUpdateChecker.swift`)**:
  - Implemented `IOUSBHostDevice`/`IOUSBHostInterface` pipe transfers, `AVAudioEngine` 48 kHz mono virtual microphone capture, `BindAddress` support in `USBIPServer.swift`, and SHA-256 GitHub Releases updater.
- **Synced Linux Control Suite & MCP Server (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**:
  - Added pairing (`pair --json`), TLS tunnel (`tls-tunnel`), automatic USB autosuspend protection, `bind_address` systemd drop-ins, `--reset`, `--json` diagnostics, and 6-tool stdio MCP server.

### Fixed
- **Pre-Release E2E & Stress Hardening (`DiscoveryResponderService`, `TlsTunnelService`, `usbanywhere-ctl`, `usbanywhere-mcp.py`, `USBAnywhere-Server.iss`)**:
  - Added lock-synchronized `PAIR` whitelist/token persistence, `"token"`/`"control_token"`/`"server_name"` protocol aliases, `SemaphoreSlim(64, 64)` TLS concurrency bounds, and 10s TLS handshake timeouts.
  - Restricted remote `PAIR_CREATE` on Linux TCP `3241` to loopback unless `control_token` is set, persisted pairing state (`0o600`), raised `listen(64)`, added non-blocking `logs` defaults, and isolated MCP `stdout`.
  - Assigned an independent `AppId` in `USBAnywhere-Server.iss` with safe legacy uninstall key cleanup that preserves user data and coexisting `SnakeUSBIP` installations.

## [3.4.0] - 2026-11-26

### Added
- **Control Plane IP Allowlist & Token Auth (`usbanywhere-ctl`, `ControlServer.swift`)**:
  - Added optional `allowed_ips` whitelist and constant-time HMAC `control_token` authentication for TCP `3241` control commands (`policy allow-ip|deny-ip|set-token|clear-token`).
- **UAS Mass-Storage Detection (`usbanywhere-ctl`, `USBIPServer.swift`)**:
  - Detects USB Attached SCSI (`uas`) devices alongside `usb-storage` and surfaces clear compatibility notices before binding external SSDs.
- **Windows Server Discovery Whitelist Hardening (`DiscoveryResponderService.cs`)**:
  - Enforces client IP whitelist checks before serving device inventory over TCP `3241`.
- **Synced `usbanywhere-ctl` Linux Control Suite (PR #21)**:
  - Includes interactive `sudo` re-exec, expanded dashboard modes, and optional `client-guard` sleep inhibitor.

## [3.3.2] - 2026-11-15

### Fixed
- **Windows 11 Multi-Size System Tray Icon (`MainWindow.InitializeNotifyIcon`)**:
  - Added `<Resource Include="icon.ico" />` in `USBAnywhere.Server.csproj` and updated `InitializeNotifyIcon()` to load `icon.ico` using `WinForms.SystemInformation.SmallIconSize` (pack URI → disk `icon.ico` → associated Win32 icon → `SystemIcons.Application`), preventing blank or clipped notification tray icons on Windows 11 builds.
- **Linux `usbip-host` Control IN `URB_SHORT_NOT_OK` Kernel Patch (`patches/rpi-dwc-usbip-host/`)**:
  - Added `04-clear-short-not-ok.patch`, updated `build-patched-usbip-host.sh`, `README.md`, and `SHA256SUMS.txt` so `masking_bogus_flags()` clears `URB_SHORT_NOT_OK` on Control URBs while preserving short-read rejection only on Bulk/Interrupt IN endpoints.
- **macOS Server (`USBAnywhere.Server.Mac`) & Version Metadata**:
  - Updated version strings across Windows/macOS UI, Bonjour TXT metadata, installer, and `usbanywhere-ctl` to `3.3.2`.

## [3.3.1] - 2026-11-11

### Fixed
- **Linux `usbanywhere-ctl` Bind/Unbind Race & `SDEV_ST_ERROR` Recovery (Issue #9)**:
  - Added per-`busid` `threading.Lock`, `udevadm settle`, and real `/sys/bus/usb/drivers/usbip-host/<busid>/usbip_status` verification in `share_device()`.
  - Waits for `SDEV_ST_USED` (`2`) / `SDEV_ST_ERROR` (`3`) settlement and automatically unbinds/retries stalled `SDEV_ST_ERROR` devices, fixing re-attach failures after USBIP detach.
- **Raspberry Pi `dwc_otg` Kernel Patch (`patches/rpi-dwc-usbip-host/`, Issue #9)**:
  - Fixed `usbip-host-y` Kbuild objects in `build-patched-usbip-host.sh` (`stub_dev.o stub_main.o stub_rx.o stub_tx.o`, omitting `usbip_common.o`) and regenerated `SHA256SUMS.txt`.
- **macOS Server (`USBAnywhere.Server.Mac`)**:
  - Updated advertised Bonjour/log/UI version metadata to `3.3.1`.

## [3.3.0] - 2026-11-10

### Added
- **Universal Linux Client Mode (`scripts/usbanywhere-ctl` v3.3.0)**:
  - Full client support on Linux (Ubuntu, Debian, Mint, Arch, Fedora, SteamOS, Bazzite) via the kernel `vhci_hcd` virtual host controller.
  - Seamless compatibility with **On-Demand Dynamic Binding (`TCP 3241`)**: `usbanywhere-ctl` automatically queries `LIST` on TCP 3241, dispatches `BIND <busid>` prior to `usbip attach`, and sends `UNBIND <busid>` on `disconnect` to return the peripheral to the remote host.
  - New CLI commands (`scan [subnet]`, `remote <ip>`, `connect <ip> <busid>`, `disconnect [port|all]`, `ports`) and interactive Control Dashboard options (`[9]` Connect Remote Device, `[0]` Disconnect Client Port).

### Fixed
- **DualSense Audio Interface De-Authorization & Raspberry Pi `dwc_otg` Diagnostics (Issue #6)**:
  - Updated `99-usbanywhere-dualsense-fix.rules` to match `ENV{DEVTYPE}=="usb_interface"` using parent `ATTRS{idVendor}=="054c"` and `ATTR{bInterfaceClass}=="01", ATTR{authorized}="0"` for both `0ce6` (DualSense) and `0df2` (DualSense Edge), plus automatic `dwc_otg` warning in `usbanywhere-ctl doctor`.
- **Unix LF Line-Ending Enforcement**:
  - Enforced `eol=lf` via `.gitattributes` across all shell scripts (`*.sh`), `udev` rules (`*.rules`), and `usbanywhere-ctl`.

---

## [3.2.0] - 2026-11-01

### Added
- **Obsidian Precision Design System (Windows & macOS v3.2.0)**:
  - Unified Obsidian Precision palette across Windows WPF (`App.xaml`, `ThemeService.cs`, `MainWindow.xaml`, `SettingsWindow.xaml`) and macOS SwiftUI (`Theme.swift`, `MainView.swift`, `MenuBarView.swift`, `SettingsView.swift`).
  - Added dedicated `AccentForeground`, `DataGridBg`, `DataGridAltBg`, and `AccentButton` styles ensuring WCAG-compliant contrast in both Dark (`#D2F800` lime with `#0B0C0E` text) and Light (`#111827` slate with `#FFFFFF` text) themes.
- **Unified TCP 3241 Dynamic Control Daemon (Windows, Linux, macOS)**:
  - **Windows Server (`DiscoveryResponderService.cs`)**: Added TCP 3241 control listener supporting `LIST`, `BIND <busid>`, `UNBIND <busid>`, and `STATUS` alongside UDP 3241 LAN broadcast discovery.
  - **Linux Server (`scripts/usbanywhere-ctl`)**: Added `/etc/usbanywhere/policy.json` Host Export Policy (`allowlist`/`blocklist`, VID:PID & BusID rules), composite child `bInterfaceClass` inspection, Valve Steam Controller (`28de:*`) detection, and USB Hub filtering.
  - **macOS Server (`ControlServer.swift`, `IOKitDeviceManager.swift`, `URBHandler.swift`)**: Added POSIX TCP 3241 control daemon, shared `/tmp/usbanywhere-mac-state.json` IPC synchronization between CLI and daemon, auto-unbind on client disconnect, and full USB descriptor generation (`0x01`, `0x02`, `0x03`, `0x06`, `0x22`).

### Fixed
- **Fixed Auto-Unbind vs Auto-Bind Loop on Windows & Linux**:
  - Windows Server now tracks devices released by `AutoUnbindOnDisconnect` (`_releasedByAutoUnbindBusIds`) so `AutoBindEnabled` never re-binds a device 2 seconds after client detachment until physical replug or manual share.
  - Linux installer (`install-server-linux.sh`) now purges legacy `usbanywhere-autobind.service` units and normalizes CRLF line endings via `.gitattributes`.
- **Fixed Windows Firewall Rule Scope for Dynamic Control & VPNs**:
  - Updated `FirewallService.cs` to open TCP `3240,3241` and UDP `3241` across `localsubnet`, RFC1918 private ranges, and Tailscale/ZeroTier CGNAT (`100.64.0.0/10`).
- **Fixed macOS CI Build & Bundle Execution**:
  - Updated `.github/workflows/ci.yml` to invoke `.build/release/usbanywhere-server-mac` directly during headless CI verification so `NSApplication` bundle detection does not launch the GUI loop in CLI tests.

---

## [3.1.0] - 2026-10-31

### Added
- **Auto-Unbind on Disconnect (`AutoUnbindOnDisconnect`)**:
  - Automatically unbinds shared USB devices when the remote client disconnects (`Attached` -> `Shared` transition), releasing them back to the host Windows machine's native device stack (XInput/HID/DirectInput).
  - Configurable toggle in Settings UI and persisted in `AppSettings.json`.
- **Linux Dynamic Daemon & Sysfs Auto-Release Synchronization**:
  - Synchronized `scripts/usbanywhere-ctl` and `scripts/install-server-linux.sh` across server repositories.
  - Added sysfs `usbip_status` watcher (releasing devices when remote client detaches) and dynamic control socket on TCP port 3241.

---

## [3.0.1] - 2026-10-26

### Added
- **Native macOS USB/IP Server (src/USBAnywhere.Server.Mac)** 🍏
  - Pure Swift 5.9+ implementation using Apple's Userspace IOKit.framework and IOUSBHostInterface.
  - Universal binary: runs natively on Apple Silicon (**M1, M2, M3, M4**) and Intel (x86_64).
  - Exclusive interface seizure (USBDeviceOpenSeize) without requiring kernel extensions (.kext) or disabling SIP.
  - 1-Click terminal installer (install-server-mac.sh) with persistent launchd LaunchDaemon management.
- **Dual-Job CI Workflow with Live Loopback Integration Testing** 🧪
  - Automated GitHub Actions running on Windows (.NET 9) and macOS 14 (Apple Silicon runner).
  - Live TCP loopback handshake verification (OP_REQ_DEVLIST on port 3240) in CI on macOS Darwin arm64.

### Fixed
- **Hardened Windows Firewall Configuration** 🛡️
  - Firewall rule for port 3240 is now restricted strictly to **Private** and **Domain** network profiles, preventing exposure on untrusted Public networks.
- **Dependency & SDK Alignment** 📦
  - Bumped Microsoft.NET.Test.Sdk to 17.12.0 for .NET 9 compatibility.

---

## [3.0.0] - 2026-10-24

### Added
- **Rebrand & Migration to USBAnywhere Server v3.0.0 (.NET 9.0)** 🌐
  - Migrated entire project from `SnakeUSBIP-Server` (.NET 8.0) to `USBAnywhere-Server` (.NET 9.0) and linked directly with the **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** ecosystem.
- **One-Click "Share All" (`⚡ Share All`)** ⚡
  - Added a dedicated toolbar button to share all eligible local USB devices in a single click.
- **Interactive Server IP Badge & Client Launcher (`🔗 USBAnywhere Client`)** 🔗
  - Displays the active LAN IPv4 address and TCP port (`3240`) in the header (click to copy to clipboard) and launches `USBAnywhere.exe` locally or opens the client release page.
- **Persistent Auto-Bind Device Memory** 🔄
  - Sharing a device automatically registers its `VID:PID` in `AutoBindDevices`, and stopping it removes it, with concurrency protection against overlapping bind calls.

### Fixed
- **Fixed `Attached` and `Shared (forced)` Status Parsing** 🛠️
  - Updated `UsbipdService` regex to capture multi-word states (`Shared (forced)`, `Attached`) and stop before the `Persisted:` section, ensuring the **🚫 Stop** button remains visible for attached and force-shared devices.
- **Fixed Dynamic Theme Switching (`DynamicResource`)** 🎨
  - Removed shadowed `StaticResource` brushes in `MainWindow.xaml` and `SettingsWindow.xaml` so Dark/Light theme switching updates all UI elements immediately.
- **Fixed False Portable Detection in `C:\Program Files`** 📁
  - Updated `PathService` so running as Administrator inside `Program Files` correctly uses `%AppData%\USBAnywhere-Server` unless an explicit `.portable` / `portable.flag` file is present.
- **Fixed CLI Flags (`--minimized`, `--install-driver`) & Startup Preferences** 🚀
  - `MainWindow` now honors `--minimized`, `--install-driver`, `StartMinimized`, `CheckForUpdates`, and persists language selection in `SettingsService`.
- **Fail-Closed SHA-256 Auto-Updater (Setup & Portable)** 🔒
  - `UpdateService` now enforces `SHA256SUMS.txt` verification fail-closed and supports both `.exe` installer and `.zip` portable self-updates.

---
## [2.0.1] - 2026-10-19

### Fixed
- **Atomic Settings Persistence & Path Fix** 💾
- **Flicker-Free UI DataGrid** ⚡
- **Installer Drivers Missing** 📦
- **Safe MSI Uninstaller** 🧹
- **Elevated Windows Startup via Task Scheduler** 🚀
- **Fail-Closed SHA-256 Update Verification** 🛡️
- **Single-Instance Mutex Protection** 🔒
