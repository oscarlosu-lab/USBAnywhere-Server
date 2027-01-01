# 🌐 USBAnywhere Server — Desktop USB/IP Server (Windows & macOS)

🌐 **Language / Idioma:** **English** | [Español](README_ES.md)

**v4.0.1** | [🌍 Official Website](https://oscarlosu-lab.github.io/USBAnywhere/) | [📦 Releases & Downloads](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest) | [🔗 USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere) | [📱 USBAnywhere Android](https://github.com/oscarlosu-lab/USBAnywhere-Android) | [💬 Reddit Community](https://www.reddit.com/r/UsbAnywhere/) | [📖 Windows Manual](docs/USAGE_EN.md) | [🍎 macOS Manual](docs/USAGE_MACOS_EN.md) | [🛠️ Troubleshooting](docs/TROUBLESHOOTING.md)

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

## 🆕 What's New in v4.0.1

- 🔌 **Take a Device Back**: Disconnect a remote user from the Windows server window; the device is released at once.
- 🔄 **Fewer "Not Available" Errors**: The server starts the USB capture driver if Windows left it stopped, and says clearly when a device is in use.
- 🔔 **Update Notice**: A banner tells you about new versions, with a 24-hour snooze and a skip option.
- 🐧 **Linux `usbanywhere-ctl`**: `attach`, `detach` and `suspend` no longer fail when a device is already attached.
- 🍎 **macOS**: After downloading an update, Finder shows the new version.

> 📜 Full history of previous versions: [CHANGELOG.md](CHANGELOG.md).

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

1. Download `USBAnywhere-Server_Setup_v4.0.1.exe` or the portable ZIP from [USBAnywhere Server Latest Release](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest).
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

## 🐧 Quick Start — Linux Server & Client (`usbanywhere-ctl` v4.0.1)

On your Linux machine or Raspberry Pi, open **Terminal** and run:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-linux.sh | sudo bash
```

**Using `usbanywhere-ctl` as a Linux Client (`vhci_hcd` + On-Demand `TCP 3241`)**:
```bash
sudo usbanywhere-ctl scan                        # Discover USBAnywhere servers on LAN & VPN
sudo usbanywhere-ctl remote 192.0.2.50         # List exported + On-Demand USB devices on remote server
sudo usbanywhere-ctl connect 192.0.2.50 1-1.4  # Dynamically bind & attach a remote USB peripheral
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
sudo usbanywhere-ctl policy allow-ip 192.0.2.50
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


## 📸 Screenshots (v4.0.0)

| Windows Server (Dark) | Windows Server (Light) |
|---|---|
| ![USBAnywhere Server v4.0.0 Dark](docs/assets/captures/capture_01_server_dark.png) | ![USBAnywhere Server v4.0.0 Light](docs/assets/captures/capture_02_server_light.png) |

> **Key highlights in v4.0.0**: Native VBoxUSB 7.2.24 drivers, TLS tunnel with IP whitelist enforcement, resilient SAN certificate generation (#20), Universal macOS server binary, 15 languages, and 1-click redacted diagnostics.

## 🙏 Credits

- **[@drowhunter](https://github.com/drowhunter)** — Feedback and testing for `asInvoker` startup + on-demand UAC elevation behavior on Windows.
- **[@wxz2672554287](https://github.com/wxz2672554287)** — Diagnosing the macOS transport fault and contributing the fix (`#14`).
- **[@wzb19880917](https://github.com/wzb19880917)** — Reporting the Windows Server startup crash that drove TLS certificate/tray initialization hardening (`#20`).

## 📄 License

This project is licensed under the **GNU General Public License v3.0 (GPLv3)**. **GPLv3 copyleft prohibits closed-source proprietary commercial reuse** and requires preserving all copyright notices with prominent attribution to **oscarlosu-lab** (`https://github.com/oscarlosu-lab`) for any full or partial reuse.

See [LICENSE](LICENSE) for full legal terms and conditions.

---

Developed by [oscarlosu-lab](https://github.com/oscarlosu-lab)
