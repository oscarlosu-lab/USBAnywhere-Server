# 🍎 USBAnywhere Server for macOS — User Guide

English | [Español](USAGE_MACOS_ES.md)

---

## Overview

**USBAnywhere Server for macOS** allows your Mac (Apple Silicon M1/M2/M3/M4 or Intel) to share local physical USB devices (such as **flight sticks, simracing wheels, gamepads/joysticks, MIDI instruments, webcams, serial adapters, or dongles**) over the network to any Windows PC running the **USBAnywhere Client**.

It acts as a native USB/IP server listening on standard TCP port `3240`.

[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Project-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white)](https://ko-fi.com/oscarlosu)

---

## ⚡ 1-Click Quick Install

Open **Terminal** on your Mac and run:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-mac.sh | sudo bash
```

The installer will:
1. Detect your hardware architecture (`arm64` Apple Silicon or `x86_64` Intel).
2. Install the universal binary to `/usr/local/bin/usbanywhere-server-mac`.
3. Configure and activate `/Library/LaunchDaemons/com.usbanywhere.server.plist` to run automatically at boot.
4. Auto-export non-hub USB peripherals.

---

## 🚀 Usage

### 1. View Connected USB Devices
To list connected hardware and their assigned USB bus IDs:

```bash
usbanywhere-server-mac list
```

Example output:
```text
Discovered USB Devices:
  [1-1] Logitech Inc. - Extreme 3D Pro (046D:C215) - 🟡 SHARED
  [1-2] Sony Interactive - DualSense Wireless Controller (054C:0CE6) - 🟡 SHARED
```

### 2. Manual Bind / Unbind
If you do not want to share all devices automatically:

```bash
# Bind specific device:
usbanywhere-server-mac bind 1-1

# Unbind device:
usbanywhere-server-mac unbind 1-1
```

### 3. Connect from Windows PC
1. Open **USBAnywhere Client** on your Windows PC.
2. Enter your Mac's IP address (e.g. `192.168.1.50`).
3. Click **List Devices** (or press **Enter**).
4. Select your joystick/controller and click **Connect**.
5. Windows will recognize the device natively through its standard kernel PnP drivers!

---

## 🔧 Managing Background Service

### Check Service Status
```bash
sudo launchctl list | grep com.usbanywhere.server
```

### View Live Logs
```bash
tail -f /var/log/usbanywhere-server.log
```

### Stop Service
```bash
sudo launchctl unload -w /Library/LaunchDaemons/com.usbanywhere.server.plist
```

### Start Service
```bash
sudo launchctl load -w /Library/LaunchDaemons/com.usbanywhere.server.plist
```

### Uninstall
```bash
sudo usbanywhere-server-mac uninstall-service
```
Or run the uninstall script:
```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/uninstall-server-mac.sh | sudo bash
```

---

---

## 🖥️ Native macOS GUI & Menu Bar App Architecture

USBAnywhere Server for macOS includes both an interactive command-line interface / background LaunchDaemon and a native SwiftUI desktop interface:

- **Top Status & IP Indicator**: Live server state with click-to-copy IP address badge and active port indicator (3240).
- **Interactive Peripheral Cards**: Device cards displaying hardware classification badges (HID, Video, Audio, Serial), Bus IDs, `VID:PID`, speed ratings, and instant Share/Stop toggles.
- **Auto-Bind Engine**: Automatically re-exports remembered USB peripherals by hardware signature whenever reconnected.
- **Menu Bar Extra (`NSStatusItem`)**: Quick system tray controls to monitor shared devices, toggle all exports, and copy host IP directly from the macOS status bar.
- **Multi-Tier Auto-Discovery**: Integrated UDP 3241 responder and Bonjour mDNS publishing (`_usbanywhere._tcp`) for zero-configuration discovery by Windows and Android clients.
- **Control API Security & UAS Warning (`v3.5.0`)**: `ControlServer.swift` supports optional IP allowlist and `control_token` verification on TCP `3241`, and `USBIPServer.swift` flags UAS storage devices.
- **Real `IOUSBHost` User-Space USB Transport (`v3.5.0`)**: `IOUSBHostSession.swift` bridges control, bulk, and interrupt URBs directly through macOS `IOUSBHost` (`[.deviceCapture]`) without kernel extensions.
- **Virtual UAC1 Microphone & `BindAddress` Scoping (`v3.5.0`)**: `VirtualMacMicDevice.swift` captures 48 kHz/16-bit PCM audio via `AVAudioEngine`, and `USBIPServer` supports explicit `bindAddress` scoping (default `0.0.0.0`).
- **SHA-256 Verified Updater (`v3.5.0`)**: `MacUpdateChecker.swift` checks GitHub Releases and validates `SHA256SUMS.txt` via `CryptoKit`.

---

## 🛠️ Building from Source

Requirements:
- macOS 12 Monterey or newer
- Swift 5.9+ / Xcode Command Line Tools (`xcode-select --install`)

```bash
cd src/USBAnywhere.Server.Mac
swift build -c release
cp .build/release/usbanywhere-server-mac /usr/local/bin/
```

## 🩺 Exporting Diagnostic Logs

- **GUI**: Click **`Export`** in the *Live Server Activity* panel to save a `.zip` diagnostic bundle to your Desktop and reveal it in Finder.
- **CLI**: Run `usbanywhere-server-mac export-logs [output.zip]` (or `usbanywhere-ctl export-logs`).
