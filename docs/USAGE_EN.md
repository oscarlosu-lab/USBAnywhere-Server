# USBAnywhere Server - User Manual

🌐 **Language:** English | [Español](USAGE_ES.md)

## Table of Contents

1. [Introduction](#introduction)
2. [Installation](#installation)
3. [First Run](#first-run)
4. [Sharing USB Devices](#sharing-usb-devices)
5. [Connecting from Client](#connecting-from-client)
6. [Troubleshooting](#troubleshooting)
7. [Uninstallation](#uninstallation)

---

## Introduction

**USBAnywhere Server** allows you to share USB devices connected to your Windows PC over the network. Other computers running **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** can then connect to these devices as if they were plugged in locally.

### Use Cases

- **3D Printers & Laser Engravers**: Share your printer or controller from any PC
- **License Dongles**: Share software protection keys over LAN
- **Scanners & Webcams**: Use from any workstation
- **Serial/UART & Development Boards (CH340, Arduino, ESP32)**: Flash and debug remotely

---

## Installation

### Requirements
- Windows 10/11 (64-bit)
- Administrator privileges
- Local network connection (TCP Port 3240)

### Steps

1. Download the latest release from [GitHub Releases](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
2. Run `USBAnywhere-Server_Setup_v4.0.1.exe` or extract `USBAnywhere-Server-v4.0.1-x64-Portable.zip`

---

## First Run

1. Launch `USBAnywhere-Server.exe` (requests Administrator privileges automatically)
2. If the signed USB capture drivers are not installed yet, the application will install them automatically (and offer to replace legacy `usbipd-win` if present).

---

## Sharing USB Devices

### Share a Single Device or Share All

1. Click **📤 Share** next to any USB device, or click **⚡ Share All** in the top toolbar to share all eligible devices at once.
2. Status changes to `Shared` (or `Attached` when a client connects).
3. Click the green **IP badge** (`IP: x.x.x.x:3240`) in the header to copy the server's IP address to your clipboard.

### Stop Sharing

1. Click **🚫 Stop** on any shared or attached device to return it to local-only access.

---

## Connecting from Client

### Using USBAnywhere Client (Recommended)

1. Download **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere/releases/latest)** (or click **🔗 USBAnywhere Client** in the server toolbar)
2. Paste your server's IP address
3. Click **Scan** and connect to your shared USB devices!

---

## Troubleshooting

See [Troubleshooting Guide](TROUBLESHOOTING.md) or click **⚙️ Settings → 🛡️ Configure Firewall** to open TCP port 3240 in Windows Defender Firewall.

---

## Uninstallation

1. Open **USBAnywhere Server**
2. Click **🗑️ Uninstall Driver** if you wish to remove the USB capture driver service
3. Use Windows Installed Apps to uninstall **USBAnywhere Server** (or delete the folder if using Portable mode)

## Security, Pairing & Compatibility (`v4.0.0`)

- **6-Digit Pairing & Optional TLS 1.3 Tunnel (`TCP 3243`)**: `PairingService` and `TlsTunnelService` generate single-use 6-digit pairing codes (5-minute TTL, 5-failure lockout), advertise SHA-256 certificate fingerprints, and scope `3240, 3241, 3243` listeners/firewall rules via `BindAddress`.
- **Wake-from-Sleep Sync, `[Rev:XXXX]` & WTS Isolation**: Automatically re-synchronizes USB devices after Windows resume, displays hardware `Rev` in the Server UI, and enforces WTS session isolation.
- **IP Whitelist Hardening**: When an IP whitelist is configured, `DiscoveryResponderService` enforces the allowlist on TCP `3241` inventory requests as well as discovery probes.
- **Linux/macOS Control API & MCP (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**: Supports `pair --json`, `tls-tunnel`, `allowed_ips`, constant-time HMAC `control_token`, loopback-only `PAIR_CREATE`, and `uas` storage notices.

## Linux Server Maintenance (`v4.0.0`)

- **One-command update**: `sudo usbanywhere-ctl update` checks GitHub for a newer server release, verifies the installer script and applies it after a `[y/N]` confirmation (`--check` only reports; `--force` reinstalls services and rules).
- **Arch / Manjaro**: The installer no longer performs partial upgrades (`pacman -Sy`); it uses a full upgrade (`pacman -Syu`) so system libraries are never left half-updated.
- **systemd**: The service unit recovers cleanly after restarts or crashes (`systemctl restart`).
- **Steam Controller / Valve dongles (`28de`)**: Before binding, the server releases the `hid-steam` driver interfaces and resets the device so it leaves *lizard mode* cleanly when attached on the client.

## Custom USB/IP TCP Port

- **Windows Server**: open **Settings** → **USB/IP TCP port** to choose a custom listening port (default `3240`). The built-in server binds directly to the configured port and updates Windows Defender Firewall rules automatically while keeping discovery/control on port `3241`.
- **Linux Server**: run `sudo usbanywhere-ctl policy port <port>` and restart the service so `usbipd` listens on the configured port (control/discovery stays on `3241`).
- **Clients**: connect using `host:port` or `[ipv6]:port` (for example, `usb-host.local:8000` or `198.51.100.10:8000`).

## Multi-User & Shared Teams

For shared offices or lab setups (such as USB license dongles shared across workstations):

- **Strict Shared-Only mode**: enable **Only expose explicitly shared devices** in the Windows Server **Settings** window, or run `usbanywhere-ctl policy only-shared on` on Linux (`off` to restore on-demand binding). When enabled, remote clients only see explicitly shared devices and on-demand `BIND` requests for unshared ports are rejected.
- **Server-side nicknames**: right-click a device in the Windows Server list → **Set Nickname...**, or run `usbanywhere-ctl policy nickname <vid:pid:serial|bus:busid|vid:pid> "<Label>"` on Linux (`--clear` to remove). Nicknames are keyed by `VID:PID:Serial` when a real USB serial is available (falling back to `bus:<busid>` / `VID:PID`) and advertised automatically to every client.
- **Occupant visibility & Request Release**: devices currently attached by another workstation display holder information and elapsed duration. Clients can send a **Request Release** prompt so the active holder can disconnect and hand over the device with one click.

## 📸 Screenshots (v4.0.0)

| Windows Server (Dark) | Windows Server (Light) |
|---|---|
| ![USBAnywhere Server v4.0.0 Dark](assets/captures/capture_01_server_dark.png) | ![USBAnywhere Server v4.0.0 Light](assets/captures/capture_02_server_light.png) |

> **Key highlights in v4.0.0**: Native VBoxUSB 7.2.24 drivers, TLS tunnel with IP whitelist enforcement, resilient SAN certificate generation (#20), Universal macOS server binary, 15 languages, and 1-click redacted diagnostics.

