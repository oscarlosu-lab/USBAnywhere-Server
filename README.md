# 🌐 USBAnywhere Server — Desktop USB/IP Server (Windows & macOS)

🌐 **Language / Idioma:** **English** | [Español](README_ES.md)

**v4.0.0** | [🌍 Official Website](https://oscarlosu-lab.github.io/USBAnywhere/) | [📦 Releases & Downloads](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest) | [🔗 USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere) | [📱 USBAnywhere Android](https://github.com/oscarlosu-lab/USBAnywhere-Android) | [💬 Reddit Community](https://www.reddit.com/r/UsbAnywhere/) | [📖 Windows Manual](docs/USAGE_EN.md) | [🍎 macOS Manual](docs/USAGE_MACOS_EN.md) | [🛠️ Troubleshooting](docs/TROUBLESHOOTING.md)

> [!CAUTION]
> **Security Warning — Official Downloads Only:** Official releases are distributed **exclusively** via [oscarlosu-lab/USBAnywhere/releases](https://github.com/oscarlosu-lab/USBAnywhere/releases), [oscarlosu-lab/USBAnywhere-Server/releases](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases), [oscarlosu-lab/USBAnywhere-Android/releases](https://github.com/oscarlosu-lab/USBAnywhere-Android/releases), [oscarlosu-lab/USBAnywhere-Downloads](https://github.com/oscarlosu-lab/USBAnywhere-Downloads), and [oscarlosu-lab/SnakeUSBIP/releases](https://github.com/oscarlosu-lab/SnakeUSBIP/releases). Do **not** download files from third-party GitHub Pages mirrors or impersonation clones (such as `kingakov2908/USBAnywhere`, `kingakov2908.github.io`, `Sabinsuborderhyperoartia354/USBAnywhere-Android`, or `sabinsuborderhyperoartia354.github.io`). Always verify SHA-256 checksums.

**Share local USB peripherals from Windows PCs and Apple Macs over your network — Zero hassle.**

A unified desktop server suite combining:
- **Windows**: Modern .NET 9.0 WPF GUI with a built-in native USB/IP server powered by untouched signed VBoxUSB kernel drivers (zero third-party user-space software).
- **macOS**: Native Swift daemon & CLI tool using userspace IOKit with Universal binary support (Apple Silicon M1/M2/M3/M4 & Intel).

Part of the **[USBAnywhere v3.0+ Open-Source Ecosystem](https://github.com/oscarlosu-lab/USBAnywhere)**.

[![CI Build & Tests](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/ci.yml)
[![CodeQL SAST](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/codeql.yml)
[![Gitleaks Secret Scan](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/security.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/security.yml)
[![macOS Universal Build](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/release-mac.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/release-mac.yml)
[![Latest Release](https://img.shields.io/github/v/release/oscarlosu-lab/USBAnywhere-Server?style=flat-square&logo=github&color=0ea5e9)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
[![Suite Downloads](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/oscarlosu-lab/oscarlosu-lab/main/badges/usbanywhere-suite.json&style=flat-square&logo=github)](https://github.com/oscarlosu-lab/USBAnywhere/releases)
[![Server Downloads](https://img.shields.io/github/downloads/oscarlosu-lab/USBAnywhere-Server/total?style=flat-square&logo=github&color=blue&label=Server%20Downloads)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases)
[![Mirror Downloads](https://img.shields.io/github/downloads/oscarlosu-lab/USBAnywhere-Downloads/total?style=flat-square&logo=github&color=0ea5e9&label=Mirror%20Downloads)](https://github.com/oscarlosu-lab/USBAnywhere-Downloads/releases)
[![Last Commit](https://img.shields.io/github/last-commit/oscarlosu-lab/USBAnywhere-Server?style=flat-square&color=10b981)](https://github.com/oscarlosu-lab/USBAnywhere-Server/commits/main)
[![Security Policy](https://img.shields.io/badge/Security-Policy-10b981?style=flat-square&logo=shield&logoColor=white)](SECURITY.md)
[![SHA-256 Verified](https://img.shields.io/badge/Checksums-SHA--256%20Verified-14b8a6?style=flat-square)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
[![GitHub Stars](https://img.shields.io/github/stars/oscarlosu-lab/USBAnywhere-Server?style=flat-square&logo=github&color=yellow)](https://github.com/oscarlosu-lab/USBAnywhere-Server/stargazers)
[![License](https://img.shields.io/badge/License-GPLv3-blue.svg?style=flat-square)](https://www.gnu.org/licenses/gpl-3.0)
[![Platform Windows](https://img.shields.io/badge/platform-Windows%2010%2F11%20(x64)-lightgrey?style=flat-square&logo=windows)](https://github.com/oscarlosu-lab/USBAnywhere-Server)
[![Platform macOS](https://img.shields.io/badge/platform-macOS%20(Apple%20Silicon%20%2F%20Intel)-lightgrey?style=flat-square&logo=apple)](docs/USAGE_MACOS_EN.md)
[![Website](https://img.shields.io/badge/Website-USBAnywhere-06B6D4?style=flat-square&logo=googlechrome&logoColor=white)](https://oscarlosu-lab.github.io/USBAnywhere/)
[![Reddit Community](https://img.shields.io/badge/Reddit-r%2FUsbAnywhere-FF4500?style=flat-square&logo=reddit&logoColor=white)](https://www.reddit.com/r/UsbAnywhere/)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Project-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white)](https://ko-fi.com/oscarlosu)

> **Need the Client instead?** Install **[USBAnywhere](https://github.com/oscarlosu-lab/USBAnywhere)** on the Windows/Linux machine where you want to *use* the remote USB device. (Linux/Raspberry Pi hosts use `scripts/install-server.sh` from that repo; `USBAnywhere-Server` is only for **Windows & macOS** host machines, and `SnakeUSBIP` is the staging/testing branch currently migrating into **USBAnywhere**, the final production product.)

---

## 🆕 What's New in v4.0.0

- 🔍 **Universal 6-Layer USB Name, `Rev` & Class Detection**: Language-independent resolution using SetupAPI `FriendlyName`, third-party `oem*.inf` `DeviceDesc`, firmware `iProduct` (`&MI_xx` fallback), Joystick OEM registry, bundled offline `usb.ids` + `usb.ids.extra`, and USB-IF `CompatibleIds` class codes (`275/275` .NET tests).
- 💡 **Accurate Icons & Hardware `Rev`**: Fixed `Rev` column population from `HardwareIds`, stopped RGB/LED controllers (`AURA LED Controller`) from classifying as Game Controllers, and added word-boundary detection for keyboards, mics, cameras, and displays.
- 🍎 **macOS Universal Binary CI (`arm64` + `x86_64`)**: Switched Swift CI/release jobs to `macos-15-intel` compiling true Universal binaries reliably.

## 🆕 What's New in v3.7.0

- 🔌 **Custom USB/IP TCP Port (`#45`)**: Configure a custom USB/IP listening port in Windows Server Settings (transparent forwarder + automatic firewall rules) or `usbanywhere-ctl policy port <port>` on Linux while keeping control/discovery on port `3241`.
- 👥 **Multi-User & Shared Teams (`#44`)**: Added Strict Shared-Only mode (`OnlyExposeSharedDevices` / `policy only-shared`), server-side device nicknames (`VID:PID:Serial` / `bus:<busid>` / `VID:PID`), occupant tracking, and the one-click **Request Release** workflow across Windows Server, Linux `usbanywhere-ctl`, and all 15 languages.
- 🍎 **macOS Swift & TLS Hardening**: Per-endpoint URB quotas (`32`), decoupled bounded TCP reply writer (`256`), hardened `selectAlternateInterface` with synchronous abort and guaranteed endpoint re-indexing, benign HID `SET_IDLE`/`SET_PROTOCOL` stall handling, Bonjour `audio=1` TXT metadata, and TCP keep-alive + `AllowRenegotiation = false` in `TlsTunnelService` (`216/216` .NET server tests).

## 🆕 What's New in v3.6.1

- 🍎 **macOS `IOUSBHost` & Diagnostics Parity**: Added `bInterval`-aware polling, synchronous async-abort/30s drain on disconnect, stale session takeover, and anonymous `hardware_fingerprint.json` inside `DiagnosticsExporter` bundles.
- 🐧 **Linux Driver & Serial Guard Hardening**: Added `no_prebind_reset` serial guard for sensitive HID/controller dongles, sysfs serial reading, and automatic driver restoration on unbind.
- 🔐 **15-Language macOS UI & Control Rate-Limit**: Full 15-language localization with RTL support, TCP `3241` rate limiting, firewall cleanup, and `System.Management` `10.0.16`.

## 🆕 What's New in v3.5.8

- 🌍 **Interface in 15 languages**: Windows Server UI now ships in `es`, `en`, `zh-CN`, `ja`, `ko`, `de`, `fr`, `pt`, `hi`, `ar` (RTL), `ru`, `it`, `id`, `tr`, and `pl` with system language detection and a one-click **English ↔ System** toggle.
- 🏷️ **Better device names**: Extra USB ID database plus `iManufacturer`/`iProduct` descriptor fallback (`Control API LIST` / `UsbDescriptorNames`) when a `VID:PID` is missing from `usb.ids`.
- 🛡️ **Hardening & Release Parity**: `usbanywhere-ctl` `v3.6.8`, LF-encoded `SHA256SUMS.txt`, subprocess test timeouts, and Spanish security policy (`SECURITY_ES.md`).

## 🆕 What's New in v3.5.7

- 🍎 **macOS `IOUSBHost` transport hardening**: `TCP_NODELAY` on USB/IP sockets for lower input latency, an Objective-C exception guard (`MacObjCGuard`) so IOKit exceptions no longer take down the daemon, and keepalive-aware idle handling that releases captured hardware when a client really disappears.
- 🐧 **Linux server maintenance (`usbanywhere-ctl update`)**: New one-command updater; the installer no longer performs Arch/Manjaro partial upgrades (`pacman -Syu`), the systemd unit recovers cleanly on restart, and Steam Controller / Valve dongles (`28de`) are reset from `hid-steam` before binding.

## 🆕 What's New in v3.5.6

- 🩺 **1-Click Diagnostic Log Export (Windows, macOS & Linux)**:
  - **Windows GUI**: Click **`🩺 Export Log`** in the Activity Log bar (or export from `🔍 Diagnostics`) to generate a redacted `.zip` bundle (`summary.txt`, `ui_activity.log`, `usbipd_list.txt`, and latest `.log` files), reveal it in Explorer, and optionally open GitHub Issues.
  - **macOS Server**: Click **`Export`** in Live Server Activity or run `usbanywhere-server-mac export-logs`.
  - **Linux CLI (`usbanywhere-ctl v3.6.5`)**: Run `usbanywhere-ctl export-logs` or press `[e]` in the interactive dashboard.

## 🆕 What's New in v3.5.4

- 🍎 **macOS `IOUSBHost` Real USB Transport & Concurrency Hardening (`#14`)**: Wired `IOUSBHostSession` into `URBHandler`, rejected failed `deviceCapture` before `OP_REP_IMPORT OK`, enforced per-`(endpoint, direction)` FIFO serial queues (`EndpointQueuePool`), enabled idle-safe `completionTimeout: 0` IN pipes with `IOUSBHostPipe.__abort(with: .synchronous)` on `CMD_UNLINK`/disconnect, fixed OUT `actualLength` & ZLP (`nil` buffer), atomic `RET_UNLINK` (`-104`/`0`), `CLEAR_FEATURE(ENDPOINT_HALT)` `clearStall()`, and `SO_KEEPALIVE` + `EAGAIN` clean shutdown.
- 🙏 **Credits**: Thanks to **[@wxz2672554287](https://github.com/wxz2672554287)** for diagnosing and contributing the initial macOS `IOUSBHostSession` transport & `EAGAIN` keepalive fix (`#14`).

## 🆕 What's New in v3.5.3

- 🎮 **Game Controller OEM Names (`GameControllerNameService`)**: Resolves real wheel, pedal, throttle, and HOTAS names from the Windows Joystick OEM registry instead of generic `USB Input Device` labels, plus SimRacing/Flight-Sim vendor icons (`CAMMUS`, `Moza`, `Thrustmaster`, `Fanatec`, `VKB`, `VIRPIL`, `WinWing`).
- 🔧 **Portable `usbipd-win` Driver Detection (`DriverInstaller`, `UsbipdService`)**: Checks the `Devices` registry subkey so the portable server prompts for driver setup cleanly before polling USB devices.
- 🙏 **Credits**: Thanks to **[@drowhunter](https://github.com/drowhunter)** for the SimRacing/Joystick OEM name and portable driver detection improvements!

## 🆕 What's New in v3.5.2

- ⚡ **Instant Launch (`asInvoker`) & On-Demand Elevation**: Launches immediately as a standard user without blocking on a UAC prompt at startup (`runascurrentuser` post-install). Privileged actions (`usbipd` bind/unbind, single-UAC batched `netsh -f` firewall rules, and in-place MSI driver setup) elevate cleanly only when needed.
- 🛡️ **Clickable Admin/User Status Badge**: Displays an amber `USER` badge in standard-user mode that restarts the server elevated (`TryRestartAsAdmin`) with a single click.

## 🆕 What's New in v3.5.1

- 🏷️ **Accurate Runtime Version Reporting**: Fixed startup log and window header to display the actual assembly version instead of a stale hardcoded string.
- 🌐 **Bilingual Windows Installer (`#27`)**: Added `[CustomMessages]` for English and Spanish tasks and uninstall shortcuts in `USBAnywhere-Server.iss`.
- 🍎 **macOS Version Parity**: Synchronized Swift server UI, Bonjour TXT metadata, and Avahi records to `v3.5.1`.

## 🆕 What's New in v3.5.0
- 🔐 **Zero-Config 6-Digit Pairing & Optional TLS 1.3 Tunnel (`PairingService`, `TlsTunnelService`)** - One-time 6-digit pairing codes, `BindAddress` firewall/listener scoping (`3240, 3241, 3243`), TLS SHA-256 fingerprint advertisement, and `[Rev:XXXX]` column in Server UI.
- 🪟 **Wake-from-Sleep Sync & Multi-Session Isolation** - Auto-refreshes devices on `PowerModes.Resume` and enforces WTS session isolation.
- 🍎 **macOS `IOUSBHost` Real Transport & Virtual Mac Mic (`IOUSBHostSession`, `VirtualMacMicDevice`)** - Real `IOUSBHostInterface` pipe transfers, `AVAudioEngine` 48 kHz mono UAC1 capture, and SHA-256 GitHub Releases updater.
- 🐧 **Synced Linux Control Suite & 6-Tool MCP Server (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**.

## 🆕 What's New in v3.4.0

- 🔒 **Control Plane IP Allowlist & Token Auth (`usbanywhere-ctl`, `ControlServer.swift`)** — Optional `allowed_ips` whitelist and constant-time HMAC `control_token` authentication for TCP `3241` (`policy allow-ip|deny-ip|set-token|clear-token`).
- 💾 **UAS Mass-Storage Detection** — Detects USB Attached SCSI (`uas`) drives alongside `usb-storage` and surfaces compatibility warnings before binding external SSDs.
- 🛡️ **Windows Discovery Whitelist Hardening (`DiscoveryResponderService.cs`)** — Enforces the configured client IP allowlist on TCP `3241` inventory requests as well as discovery probes.

---

## ✨ Features

- 🖥️ **Windows & 🍎 macOS Server Support** — Share devices from either Windows or Mac across your LAN, Wi-Fi, or VPN.
- 📡 **Multi-Tier Auto-Discovery** — Native UDP 3241 discovery responder and mDNS Zeroconf service advertising so clients find servers in milliseconds.
- 🎮 **Perfect for Joysticks, SimRacing & Gaming** — Forward flight sticks, racing wheels, gamepads, DACs, and serial adapters with minimal latency.
- 🔧 **Zero Configuration on Windows** — Auto-installs signed VBoxUSB capture drivers on first run (and replaces legacy `usbipd-win` automatically when present).
- ⚡ **1-Click Auto-Setup on macOS** — Automated curl/bash script sets up universal Swift daemon with LaunchDaemon persistence.
- 📤 **One-Click & Share All** — Instant Share/Stop toggles or **⚡ Share All** for all local USB peripherals.
- 🔄 **Persistent Auto-Bind** — Automatically re-shares remembered devices when plugged back in.
- 🛡️ **Hardened Firewall & Security** — Windows Firewall rules restricted to local subnet; secure daemon privileges.
- 🎨 **Dynamic Dark & Light Themes (Windows)** — Instant runtime theme switching, 15-language UI (English ↔ System toggle), and 1-click redacted diagnostics.

---

## 🚀 Quick Start — Windows Server

1. Download `USBAnywhere-Server_Setup_v4.0.0.exe` or the portable ZIP from [USBAnywhere Server Latest Release](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest).
2. Launch `USBAnywhere-Server.exe` normally (`asInvoker`, no forced admin prompt on startup — UAC elevation is requested on demand only for driver install/bind actions).
3. Click **📤 Share** on any device (or **⚡ Share All**).
4. Click the green **IP badge** in the header to copy your server IP address.
5. In **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** on another Windows PC, enter the IP and click **Connect**!

---

## 🍎 Quick Start — macOS Server

On your Mac (Apple Silicon or Intel), open **Terminal** and run:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-mac.sh | sudo bash
```

To list connected devices and check export status:
```bash
usbanywhere-server-mac list
```

See [macOS User Guide (English)](docs/USAGE_MACOS_EN.md) / [Guía de macOS (Español)](docs/USAGE_MACOS_ES.md) for full options.

---

## 🐧 Quick Start — Linux Server & Client (`usbanywhere-ctl` v4.0.0)

On your Linux machine or Raspberry Pi, open **Terminal** and run:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-linux.sh | sudo bash
```

**Using `usbanywhere-ctl` as a Linux Client (`vhci_hcd` + On-Demand `TCP 3241`)**:
```bash
sudo usbanywhere-ctl scan                        # Discover USBAnywhere servers on LAN & VPN
sudo usbanywhere-ctl remote 192.168.1.50         # List exported + On-Demand USB devices on remote server
sudo usbanywhere-ctl connect 192.168.1.50 1-1.4  # Dynamically bind & attach a remote USB peripheral
sudo usbanywhere-ctl ports                       # Show attached virtual client USB ports
sudo usbanywhere-ctl disconnect all              # Detach & release device back to remote host
```

---

## 🎛️ USBAnywhere Control Suite (`usbanywhere-ctl`)

Both macOS and Linux installations include the **USBAnywhere Control Suite** (`usbanywhere-ctl`), a unified, zero-dependency interactive TUI dashboard and CLI management tool:

```bash
# Launch interactive TUI Control Dashboard:
usbanywhere-ctl

# Run complete system health check:
usbanywhere-ctl doctor

# Run binary USB/IP protocol loopback self-test:
usbanywhere-ctl test

# Service management:
usbanywhere-ctl status
sudo usbanywhere-ctl start
sudo usbanywhere-ctl stop
sudo usbanywhere-ctl restart

# Server & Control Suite update (preserves /etc/usbanywhere):
usbanywhere-ctl update --check
sudo usbanywhere-ctl update
sudo usbanywhere-ctl update --force

# Device inventory & binding:
usbanywhere-ctl list
sudo usbanywhere-ctl share 1-1
sudo usbanywhere-ctl unshare 1-1

# Control Plane security policy (TCP 3241) & DualSense SBC fix:
sudo usbanywhere-ctl policy show
sudo usbanywhere-ctl policy allow-ip 192.168.1.50
sudo usbanywhere-ctl policy set-token <secret>
sudo usbanywhere-ctl fix-dualsense enable

# View live colorized daemon logs:
usbanywhere-ctl logs
```

---

## 🔗 USBAnywhere Ecosystem

| Component | Platform / Role | Description |
|---|---|---|
| **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** | 🖥️ Windows 10/11 (x64 / ARM64) | Connect to remote USB devices with WHQL drivers & WSK engine |
| **[USBAnywhere Server](https://github.com/oscarlosu-lab/USBAnywhere-Server)** | 🌐 Windows & 🍎 macOS | Desktop USB/IP server with GUI (Windows) & Swift daemon (macOS) |
| **[USBAnywhere Android](https://github.com/oscarlosu-lab/USBAnywhere-Android)** | 📱 Android & Android TV | Rootless USB/IP server, Sunshine handoff & DualSense haptics |
| **[Linux Server Script](https://github.com/oscarlosu-lab/USBAnywhere/blob/main/scripts/install-server.sh)** | 🐧 Linux & Raspberry Pi | 1-Click kernel USB/IP server auto-bind daemon |
| **[Official Website](https://oscarlosu-lab.github.io/USBAnywhere/)** | 🌍 Web Portal | Interactive guides, documentation & download hub |
| **[Reddit Community](https://www.reddit.com/r/UsbAnywhere/)** | 💬 r/UsbAnywhere | Support, discussions, community setups & announcements |
| **[Support on Ko-fi](https://ko-fi.com/oscarlosu)** | ☕ Community | Support hosting, driver testing & open-source engineering |

## ⚙️ Requirements

- **Windows**: Windows 10/11 (x64), standard user launch (`asInvoker`; on-demand UAC elevation for driver setup/binding), TCP port 3240.
- **macOS**: macOS 12 Monterey or newer (Apple Silicon M1/M2/M3/M4 or Intel x86_64), TCP port 3240.

## 🙏 Credits

- **[@drowhunter](https://github.com/drowhunter)** — Feedback and testing for `asInvoker` startup + on-demand UAC elevation behavior on Windows.

## 📄 License

This project is licensed under the **GNU General Public License v3.0 (GPLv3)**. **GPLv3 copyleft prohibits closed-source proprietary commercial reuse** and requires preserving all copyright notices with prominent attribution to **oscarlosu-lab** (`https://github.com/oscarlosu-lab`) for any full or partial reuse.

See [LICENSE](LICENSE) for full legal terms and conditions.

---

Developed by [oscarlosu-lab](https://github.com/oscarlosu-lab)
