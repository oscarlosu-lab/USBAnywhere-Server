// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - Protocol & URB Descriptors Unit Tests
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import XCTest
@testable import USBAnywhereServerMac

final class ProtocolTests: XCTestCase {

    func testDescriptorNamesForListReply() {
        let names = ControlServer.descriptorNames([
            ("1-1", "ACME\u{07} Corp", "  Gadget\r\n\t3000 "),
            ("1-2", nil, nil),
            ("1-3", "", String(repeating: "X", count: 400))
        ])
        XCTAssertEqual(names["1-1"], ["manufacturer": "ACME Corp", "product": "Gadget 3000"])
        XCTAssertNil(names["1-2"])
        XCTAssertNil(names["1-3"]?["manufacturer"])
        XCTAssertEqual(names["1-3"]?["product"]?.count, ControlServer.descriptorMaxLength)
    }
    
    func testByteBufferIntegerRoundtrip() {
        let buf = ByteBuffer()
        buf.writeUInt8(0x42)
        buf.writeUInt16(0x1234)
        buf.writeUInt32(0x89ABCDEF)
        buf.writeInt32(-42)
        
        XCTAssertEqual(buf.readUInt8(), 0x42)
        XCTAssertEqual(buf.readUInt16(), 0x1234)
        XCTAssertEqual(buf.readUInt32(), 0x89ABCDEF)
        XCTAssertEqual(buf.readInt32(), -42)
    }
    
    func testByteBufferFixedString() {
        let buf = ByteBuffer()
        buf.writeFixedString("1-1", length: 32)
        
        let result = buf.readFixedString(length: 32)
        XCTAssertEqual(result, "1-1")
    }
    
    func testDevlistReplyEncoding() {
        let dev = USBDeviceInfo(
            busId: "1-1",
            path: "/sys/devices/pci/usb1/1-1",
            busNum: 1,
            devNum: 1,
            speed: USBIPConstants.speedHigh,
            idVendor: 0x046D,
            idProduct: 0xC216,
            bcdDevice: 0x0100,
            bDeviceClass: 0,
            bDeviceSubClass: 0,
            bDeviceProtocol: 0,
            bConfigurationValue: 1,
            bNumConfigurations: 1,
            bNumInterfaces: 1,
            productName: "Logitech Dual Action",
            interfaces: [USBInterfaceInfo(interfaceClass: 3, interfaceSubClass: 0, interfaceProtocol: 0)]
        )
        
        let data = USBIPPackets.encodeDevlistReply(devices: [dev])
        XCTAssertGreaterThan(data.count, 0)
        
        let buf = ByteBuffer(data: data)
        XCTAssertEqual(buf.readUInt16(), USBIPConstants.protocolVersion)
        XCTAssertEqual(buf.readUInt16(), USBIPConstants.opRepDevlist)
        XCTAssertEqual(buf.readUInt32(), USBIPConstants.statusOk)
        XCTAssertEqual(buf.readUInt32(), 1) // 1 device
    }
    
    func testImportReplyEncoding() {
        let dev = USBDeviceInfo(
            busId: "2-3",
            path: "/sys/devices/pci/usb2/2-3",
            busNum: 2,
            devNum: 3,
            speed: USBIPConstants.speedFull,
            idVendor: 0x045E,
            idProduct: 0x028E,
            bcdDevice: 0x0114,
            bDeviceClass: 0,
            bDeviceSubClass: 0,
            bDeviceProtocol: 0,
            bConfigurationValue: 1,
            bNumConfigurations: 1,
            bNumInterfaces: 1,
            productName: "Xbox 360 Controller"
        )
        
        let data = USBIPPackets.encodeImportReply(device: dev, status: USBIPConstants.statusOk)
        let buf = ByteBuffer(data: data)
        XCTAssertEqual(buf.readUInt16(), USBIPConstants.protocolVersion)
        XCTAssertEqual(buf.readUInt16(), USBIPConstants.opRepImport)
        XCTAssertEqual(buf.readUInt32(), USBIPConstants.statusOk)
    }
    
    func testRetSubmitEncoding() {
        let payload = Data([0x01, 0x02, 0x03, 0x04])
        let ret = USBIPPackets.encodeRetSubmit(
            seqnum: 100,
            devid: 1,
            direction: USBIPConstants.dirIn,
            ep: 1,
            status: 0,
            actualLength: 4,
            transferData: payload
        )
        
        XCTAssertEqual(ret.count, 48 + 4) // 48 bytes header + 4 bytes payload
        let buf = ByteBuffer(data: ret)
        XCTAssertEqual(buf.readUInt32(), USBIPConstants.retSubmit)
        XCTAssertEqual(buf.readUInt32(), 100) // seqnum
        XCTAssertEqual(buf.readUInt32(), 1)   // devid
        XCTAssertEqual(buf.readUInt32(), USBIPConstants.dirIn)
    }

    func testURBStandardDescriptors() {
        let dev = USBDeviceInfo(
            busId: "1-4",
            path: "/usb/1-4",
            busNum: 1,
            devNum: 4,
            speed: USBIPConstants.speedHigh,
            idVendor: 0x28DE,
            idProduct: 0x1304,
            bcdDevice: 0x0100,
            bDeviceClass: 0xEF,
            bDeviceSubClass: 0x02,
            bDeviceProtocol: 0x01,
            bConfigurationValue: 1,
            bNumConfigurations: 1,
            bNumInterfaces: 1,
            manufacturer: "Valve",
            productName: "Steam Controller",
            serialNumber: "SN1234",
            interfaces: [USBInterfaceInfo(interfaceClass: 0x03, interfaceSubClass: 0, interfaceProtocol: 0)]
        )
        let handler = URBHandler(device: dev)

        // 1. Device Descriptor (18 bytes, bcdUSB == 0x0200)
        let devDesc = handler.createDeviceDescriptor()
        XCTAssertEqual(devDesc.count, 18)
        XCTAssertEqual(devDesc[0], 18)
        XCTAssertEqual(devDesc[1], 1)
        XCTAssertEqual(devDesc[2], 0x00) // bcdUSB LSB
        XCTAssertEqual(devDesc[3], 0x02) // bcdUSB MSB (USB 2.00)

        // 2. Configuration Descriptor (Header 9 + Interface 9 + HID 9 + Endpoint 7 = 34 bytes)
        let cfgDesc = handler.createConfigurationDescriptor()
        XCTAssertEqual(cfgDesc.count, 34)
        XCTAssertEqual(cfgDesc[0], 9)
        XCTAssertEqual(cfgDesc[1], 2) // USB_DT_CONFIG
        let wTotalLen = UInt16(cfgDesc[2]) | (UInt16(cfgDesc[3]) << 8)
        XCTAssertEqual(Int(wTotalLen), cfgDesc.count)

        // 3. String Descriptors (Index 0 = LangID 0x0409, Index 2 = UTF-16LE Product)
        let langDesc = handler.createStringDescriptor(index: 0)
        XCTAssertEqual(langDesc, Data([4, 3, 0x09, 0x04]))
        let prodDesc = handler.createStringDescriptor(index: 2)
        XCTAssertGreaterThan(prodDesc.count, 4)
        XCTAssertEqual(prodDesc[1], 3) // USB_DT_STRING
    }

    func testMacUpdateCheckerSemVerAndShaSums() {
        XCTAssertTrue(MacUpdateChecker.isNewerVersion(latest: "v3.5.0", current: "3.4.0"))
        XCTAssertFalse(MacUpdateChecker.isNewerVersion(latest: "3.4.0", current: "3.4.0"))
        let sums = MacUpdateChecker.parseSha256Sums(
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  USBAnywhere-Server-macOS.dmg\n"
        )
        XCTAssertEqual(sums["USBAnywhere-Server-macOS.dmg"]?.count, 64)

        let now = Date(timeIntervalSince1970: 1_798_718_400)
        let snooze = now.addingTimeInterval(MacUpdateChecker.postponeDurationSeconds)
        XCTAssertFalse(MacUpdateChecker.shouldPrompt(currentVersion: "4.0.0", latestVersion: "4.1.0", autoCheckEnabled: true, skippedVersion: "", snoozeUntilUtc: snooze, nowUtc: now.addingTimeInterval(23 * 3600), isManualCheck: false))
        XCTAssertTrue(MacUpdateChecker.shouldPrompt(currentVersion: "4.0.0", latestVersion: "4.1.0", autoCheckEnabled: true, skippedVersion: "", snoozeUntilUtc: snooze, nowUtc: now.addingTimeInterval(24 * 3600), isManualCheck: false))
        XCTAssertFalse(MacUpdateChecker.shouldPrompt(currentVersion: "4.0.0", latestVersion: "v4.1.0", autoCheckEnabled: true, skippedVersion: "4.1.0", snoozeUntilUtc: nil, nowUtc: now, isManualCheck: false))
        XCTAssertTrue(MacUpdateChecker.shouldPrompt(currentVersion: "4.0.0", latestVersion: "v4.2.0", autoCheckEnabled: true, skippedVersion: "4.1.0", snoozeUntilUtc: nil, nowUtc: now, isManualCheck: false))
        XCTAssertTrue(MacUpdateChecker.shouldPrompt(currentVersion: "4.0.0", latestVersion: "v4.1.0", autoCheckEnabled: false, skippedVersion: "4.1.0", snoozeUntilUtc: snooze, nowUtc: now, isManualCheck: true))
        XCTAssertTrue(MacUpdateChecker.shouldRunAutomaticCheck(autoCheckEnabled: true, lastCheckUtc: now.addingTimeInterval(3600), nowUtc: now))
        XCTAssertTrue(MacUpdateChecker.isTrustedUrl(URL(string: "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.1.0/SHA256SUMS.txt")!))
        XCTAssertFalse(MacUpdateChecker.isTrustedUrl(URL(string: "https://evil.example.com/SHA256SUMS.txt")!))
    }

    func testMacUpdateCheckerPrefersMacOsSumsAndAppZip() throws {
        let genericFirstJson = """
        {
          "tag_name": "v4.0.1",
          "html_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/tag/v4.0.1",
          "assets": [
            { "name": "USBAnywhere-Server-macOS-v4.0.1.zip", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/USBAnywhere-Server-macOS-v4.0.1.zip" },
            { "name": "USBAnywhere-Server-macOS-v4.0.1.app.zip", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/USBAnywhere-Server-macOS-v4.0.1.app.zip" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/SHA256SUMS.txt" },
            { "name": "SHA256SUMS-macOS.txt", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/SHA256SUMS-macOS.txt" }
          ]
        }
        """
        let genericFirst = try XCTUnwrap(MacUpdateChecker.parseLatestReleaseJson(Data(genericFirstJson.utf8), currentVersion: "4.0.0"))
        XCTAssertTrue(genericFirst.updateAvailable)
        XCTAssertEqual(genericFirst.assetName, "USBAnywhere-Server-macOS-v4.0.1.app.zip")
        XCTAssertEqual(genericFirst.sha256SumsUrl?.lastPathComponent, "SHA256SUMS-macOS.txt")

        let macFirstJson = """
        {
          "tag_name": "v4.0.1",
          "assets": [
            { "name": "SHA256SUMS-macOS.txt", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/SHA256SUMS-macOS.txt" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/SHA256SUMS.txt" }
          ]
        }
        """
        let macFirst = try XCTUnwrap(MacUpdateChecker.parseLatestReleaseJson(Data(macFirstJson.utf8), currentVersion: "4.0.0"))
        XCTAssertEqual(macFirst.sha256SumsUrl?.lastPathComponent, "SHA256SUMS-macOS.txt")

        let genericOnlyJson = """
        {
          "tag_name": "v4.0.1",
          "assets": [
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/download/v4.0.1/SHA256SUMS.txt" }
          ]
        }
        """
        let genericOnly = try XCTUnwrap(MacUpdateChecker.parseLatestReleaseJson(Data(genericOnlyJson.utf8), currentVersion: "4.0.0"))
        XCTAssertEqual(genericOnly.sha256SumsUrl?.lastPathComponent, "SHA256SUMS.txt")
    }

    func testVirtualMacMicDescriptorAndRingBuffer() {
        let mic = VirtualMacMicDevice()
        let dev = mic.buildDeviceDescriptor()
        XCTAssertEqual(dev.count, 18)
        let cfg = mic.buildUac1ConfigDescriptor()
        XCTAssertGreaterThanOrEqual(cfg.count, 36)
        mic.pushPcmFrame(Data([0x11, 0x22, 0x33, 0x44]))
        XCTAssertEqual(mic.readFrame(byteCount: 4), Data([0x11, 0x22, 0x33, 0x44]))
    }

    private final class MockTransport: USBDeviceTransport {
        func controlTransfer(bmRequestType: UInt8, bRequest: UInt8, wValue: UInt16, wIndex: UInt16, data: Data?, maxLength: Int) -> USBTransferResult {
            return .ok(Data([0xAA, 0xBB]))
        }
        func bulkOrInterruptTransfer(endpoint: UInt8, direction: UInt32, data: Data?, maxLength: Int) -> USBTransferResult {
            return .ok(Data([0xCC, 0xDD, 0xEE]))
        }
        func close() {}
    }

    func testURBHandlerDelegatesToTransport() {
        let dev = USBDeviceInfo(
            busId: "1-9", path: "/usb/1-9", busNum: 1, devNum: 9,
            speed: USBIPConstants.speedHigh, idVendor: 0x1209, idProduct: 0x5541,
            bcdDevice: 0x0100, bDeviceClass: 0, bDeviceSubClass: 0, bDeviceProtocol: 0,
            bConfigurationValue: 1, bNumConfigurations: 1, bNumInterfaces: 1
        )
        let handler = URBHandler(device: dev, transport: MockTransport())
        let cmd = USBIPPackets.CmdSubmit(
            seqnum: 7, devid: 1, direction: USBIPConstants.dirIn, ep: 1,
            transferFlags: 0, transferBufferLength: 3, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data()
        )
        let reply = handler.handleSubmit(cmd: cmd)
        XCTAssertEqual(reply.suffix(3), Data([0xCC, 0xDD, 0xEE]))
    }

    private final class FailingTransport: USBDeviceTransport {
        func controlTransfer(bmRequestType: UInt8, bRequest: UInt8, wValue: UInt16, wIndex: UInt16, data: Data?, maxLength: Int) -> USBTransferResult {
            return .fail(-32)
        }
        func bulkOrInterruptTransfer(endpoint: UInt8, direction: UInt32, data: Data?, maxLength: Int) -> USBTransferResult {
            return .fail(-110)
        }
        func close() {}
    }

    private func retField(_ data: Data, _ offset: Int) -> UInt32 {
        let bytes = [UInt8](data[offset..<offset + 4])
        return (UInt32(bytes[0]) << 24) | (UInt32(bytes[1]) << 16) | (UInt32(bytes[2]) << 8) | UInt32(bytes[3])
    }

    private func sampleDevice() -> USBDeviceInfo {
        USBDeviceInfo(
            busId: "1-9", path: "/usb/1-9", busNum: 1, devNum: 9,
            speed: USBIPConstants.speedHigh, idVendor: 0x1209, idProduct: 0x5541,
            bcdDevice: 0x0100, bDeviceClass: 0, bDeviceSubClass: 0, bDeviceProtocol: 0,
            bConfigurationValue: 1, bNumConfigurations: 1, bNumInterfaces: 1
        )
    }

    /// A live transport's failure must reach the client as that URB's own errno.
    func testTransportErrorIsPropagated() {
        let handler = URBHandler(device: sampleDevice(), transport: FailingTransport())
        let cmd = USBIPPackets.CmdSubmit(
            seqnum: 8, devid: 1, direction: USBIPConstants.dirIn, ep: 1,
            transferFlags: 0, transferBufferLength: 3, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data()
        )
        let reply = handler.handleSubmit(cmd: cmd)
        XCTAssertEqual(Int32(bitPattern: retField(reply, 20)), -110)
        XCTAssertEqual(retField(reply, 24), 0)
    }

    /// Without a transport the legacy synthetic reply is unchanged (status 0, zeroed payload).
    func testNilTransportKeepsSyntheticReply() {
        let handler = URBHandler(device: sampleDevice())
        let cmd = USBIPPackets.CmdSubmit(
            seqnum: 9, devid: 1, direction: USBIPConstants.dirIn, ep: 2,
            transferFlags: 0, transferBufferLength: 4, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data()
        )
        let reply = handler.handleSubmit(cmd: cmd)
        XCTAssertEqual(Int32(bitPattern: retField(reply, 20)), 0)
        XCTAssertEqual(retField(reply, 24), 4)
    }

    func testCancelRegistryTracksUnlinkSeqnum() {
        let registry = CancelRegistry()
        registry.register(42, ep: 1, direction: USBIPConstants.dirIn)
        XCTAssertEqual(registry.inFlightCount, 1)
        let target = registry.cancel(42)
        XCTAssertEqual(target?.ep, 1)
        XCTAssertEqual(target?.direction, USBIPConstants.dirIn)
        XCTAssertTrue(registry.isCancelled(42))
        XCTAssertTrue(registry.complete(42))
        XCTAssertEqual(registry.inFlightCount, 0)

        registry.register(43, ep: 2, direction: USBIPConstants.dirOut)
        XCTAssertFalse(registry.isCancelled(43))
        XCTAssertFalse(registry.complete(43))

        registry.register(44, ep: 2, direction: USBIPConstants.dirOut)
        XCTAssertNotNil(registry.cancel(44))
        XCTAssertTrue(registry.consumeIfCancelled(44))
        XCTAssertEqual(registry.inFlightCount, 0)
        XCTAssertFalse(registry.consumeIfCancelled(44))

        XCTAssertNil(registry.cancel(99))
        registry.register(99)
        XCTAssertFalse(registry.complete(99))
    }

    func testControlInClampsToTransferBufferLength() {
        let handler = URBHandler(device: sampleDevice(), transport: MockTransport())
        let setup = Data([0x80, 0x06, 0x00, 0x01, 0x00, 0x00, 0x40, 0x00])
        let cmd = USBIPPackets.CmdSubmit(
            seqnum: 13, devid: 1, direction: USBIPConstants.dirIn, ep: 0,
            transferFlags: 0, transferBufferLength: 1, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: setup, transferBuffer: Data()
        )
        let reply = handler.handleSubmit(cmd: cmd)
        XCTAssertEqual(Int32(bitPattern: retField(reply, 20)), 0)
        XCTAssertEqual(retField(reply, 24), 1)
        XCTAssertEqual(reply.count, 49)
        XCTAssertEqual(reply.suffix(1), Data([0xAA]))
    }

    func testEndpointQueuePoolPreservesFifoPerEndpoint() {
        XCTAssertEqual(
            EndpointQueuePool.pipeKey(ep: 0, direction: USBIPConstants.dirIn),
            EndpointQueuePool.pipeKey(ep: 0, direction: USBIPConstants.dirOut)
        )
        XCTAssertNotEqual(
            EndpointQueuePool.pipeKey(ep: 1, direction: USBIPConstants.dirIn),
            EndpointQueuePool.pipeKey(ep: 1, direction: USBIPConstants.dirOut)
        )

        let pool = EndpointQueuePool(labelPrefix: "com.usbanywhere.test")
        let queue = pool.queue(ep: 2, direction: USBIPConstants.dirOut)
        let group = DispatchGroup()
        let orderLock = NSLock()
        var executed: [Int] = []

        for idx in 0..<20 {
            group.enter()
            queue.async {
                orderLock.lock()
                executed.append(idx)
                orderLock.unlock()
                group.leave()
            }
        }
        XCTAssertEqual(group.wait(timeout: .now() + 5), .success)
        XCTAssertEqual(executed, Array(0..<20))
    }

    private final class OutLengthTransport: USBDeviceTransport {
        func controlTransfer(bmRequestType: UInt8, bRequest: UInt8, wValue: UInt16, wIndex: UInt16, data: Data?, maxLength: Int) -> USBTransferResult {
            return .ok(Data(), actualLength: UInt32(data?.count ?? 0))
        }
        func bulkOrInterruptTransfer(endpoint: UInt8, direction: UInt32, data: Data?, maxLength: Int) -> USBTransferResult {
            return .ok(Data(), actualLength: UInt32(data?.count ?? 0))
        }
        func close() {}
    }

    func testTransportOutActualLengthIsReported() {
        let handler = URBHandler(device: sampleDevice(), transport: OutLengthTransport())

        // Control OUT (5 bytes)
        let ctrlSetup = Data([0x21, 0x09, 0x00, 0x02, 0x00, 0x00, 0x05, 0x00])
        let ctrlCmd = USBIPPackets.CmdSubmit(
            seqnum: 10, devid: 1, direction: USBIPConstants.dirOut, ep: 0,
            transferFlags: 0, transferBufferLength: 5, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: ctrlSetup, transferBuffer: Data([1, 2, 3, 4, 5])
        )
        let ctrlReply = handler.handleSubmit(cmd: ctrlCmd)
        XCTAssertEqual(Int32(bitPattern: retField(ctrlReply, 20)), 0)
        XCTAssertEqual(retField(ctrlReply, 24), 5)
        XCTAssertEqual(ctrlReply.count, 48)

        // Bulk OUT (8 bytes)
        let bulkCmd = USBIPPackets.CmdSubmit(
            seqnum: 11, devid: 1, direction: USBIPConstants.dirOut, ep: 2,
            transferFlags: 0, transferBufferLength: 8, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data(repeating: 0xAB, count: 8)
        )
        let bulkReply = handler.handleSubmit(cmd: bulkCmd)
        XCTAssertEqual(Int32(bitPattern: retField(bulkReply, 20)), 0)
        XCTAssertEqual(retField(bulkReply, 24), 8)
        XCTAssertEqual(bulkReply.count, 48)

        // Bulk OUT ZLP (0 bytes)
        let zlpCmd = USBIPPackets.CmdSubmit(
            seqnum: 12, devid: 1, direction: USBIPConstants.dirOut, ep: 2,
            transferFlags: 0, transferBufferLength: 0, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data()
        )
        let zlpReply = handler.handleSubmit(cmd: zlpCmd)
        XCTAssertEqual(Int32(bitPattern: retField(zlpReply, 20)), 0)
        XCTAssertEqual(retField(zlpReply, 24), 0)
        XCTAssertEqual(zlpReply.count, 48)
    }

    func testProtocolHardeningZeroWLenDuplicateSeqAndIsoCount() throws {
        let registry = CancelRegistry()
        XCTAssertTrue(registry.register(42, ep: 1, direction: USBIPConstants.dirIn))
        XCTAssertFalse(registry.register(42, ep: 1, direction: USBIPConstants.dirIn))
        _ = registry.complete(42)
        XCTAssertTrue(registry.register(42, ep: 1, direction: USBIPConstants.dirIn))

        XCTAssertTrue(URBHandler.isValidStandardWValue(0x0001))
        XCTAssertFalse(URBHandler.isValidStandardWValue(0x0101))
        XCTAssertTrue(USBIPServer.isValidIsoPacketCount(0))
        XCTAssertTrue(USBIPServer.isValidIsoPacketCount(UInt32.max))
        XCTAssertTrue(USBIPServer.isValidIsoPacketCount(1024))
        XCTAssertFalse(USBIPServer.isValidIsoPacketCount(1025))

        let tx = OutLengthTransport()
        let handler = URBHandler(device: sampleDevice(), transport: tx)

        // SET_CONFIGURATION with wLen == 0 and non-zero transferBufferLength must report actualLength == 0
        let setCfgSetup = Data([0x00, 0x09, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00])
        let setCfgCmd = USBIPPackets.CmdSubmit(
            seqnum: 20, devid: 1, direction: USBIPConstants.dirOut, ep: 0,
            transferFlags: 0, transferBufferLength: 64, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: setCfgSetup, transferBuffer: Data()
        )
        let setCfgReply = handler.handleSubmit(cmd: setCfgCmd)
        XCTAssertEqual(Int32(bitPattern: retField(setCfgReply, 20)), 0)
        XCTAssertEqual(retField(setCfgReply, 24), 0)

        // SET_CONFIGURATION with non-zero wValue high byte must fail with -32
        let badCfgSetup = Data([0x00, 0x09, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00])
        let badCfgCmd = USBIPPackets.CmdSubmit(
            seqnum: 21, devid: 1, direction: USBIPConstants.dirOut, ep: 0,
            transferFlags: 0, transferBufferLength: 0, startFrame: 0,
            numberOfPackets: 0, interval: 0, setup: badCfgSetup, transferBuffer: Data()
        )
        let badCfgReply = handler.handleSubmit(cmd: badCfgCmd)
        XCTAssertEqual(Int32(bitPattern: retField(badCfgReply, 20)), -32)
        XCTAssertEqual(retField(badCfgReply, 24), 0)
    }

    func testShortTransferUnderrunAndControlShortNotOkTolerance() throws {
        XCTAssertTrue(USBTransferResult.isAcceptableShortTransfer(ioStatus: Int32(bitPattern: 0xE00002E8), bytesTransferred: 18))
        XCTAssertFalse(USBTransferResult.isAcceptableShortTransfer(ioStatus: Int32(bitPattern: 0xE00002E8), bytesTransferred: 18, shortNotOk: true))
        XCTAssertFalse(USBTransferResult.isAcceptableShortTransfer(ioStatus: -5, bytesTransferred: 18))

        let tx = OutLengthTransport()
        let handler = URBHandler(device: sampleDevice(), transport: tx)

        // Control IN with URB_SHORT_NOT_OK (0x0001) requesting 255 bytes when device returns 18 bytes
        let getDescSetup = Data([0x80, 0x06, 0x00, 0x01, 0x00, 0x00, 0xFF, 0x00])
        let shortCtrlCmd = USBIPPackets.CmdSubmit(
            seqnum: 30, devid: 1, direction: USBIPConstants.dirIn, ep: 0,
            transferFlags: USBTransferResult.urbShortNotOkFlag, transferBufferLength: 255,
            startFrame: 0, numberOfPackets: 0, interval: 0, setup: getDescSetup, transferBuffer: Data()
        )
        let shortCtrlReply = handler.handleSubmit(cmd: shortCtrlCmd)
        XCTAssertEqual(Int32(bitPattern: retField(shortCtrlReply, 20)), 0)

        // HID Report Descriptor GET_DESCRIPTOR (0x22)
        let hidReportSetup = Data([0x81, 0x06, 0x00, 0x22, 0x00, 0x00, 0x40, 0x00])
        let hidCmd = USBIPPackets.CmdSubmit(
            seqnum: 31, devid: 1, direction: USBIPConstants.dirIn, ep: 0,
            transferFlags: 0, transferBufferLength: 64,
            startFrame: 0, numberOfPackets: 0, interval: 0, setup: hidReportSetup, transferBuffer: Data()
        )
        let hidReply = handler.handleSubmit(cmd: hidCmd)
        XCTAssertEqual(Int32(bitPattern: retField(hidReply, 20)), 0)
    }

    func testIOReturnMappingAndZeroLengthPacketPredicate() throws {
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE000404F)), -32)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE0005000)), -32)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002D9)), -19)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002C0)), -19)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002E9)), -75)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002ED)), -71)

        XCTAssertTrue(USBTransferResult.shouldFollowWithZeroLengthPacket(
            direction: USBIPConstants.dirOut,
            transferFlags: USBTransferResult.urbZeroPacketFlag,
            endpointType: 2,
            maxPacketSize: 64,
            bytesTransferred: 64
        ))
        XCTAssertFalse(USBTransferResult.shouldFollowWithZeroLengthPacket(
            direction: USBIPConstants.dirIn,
            transferFlags: USBTransferResult.urbZeroPacketFlag,
            endpointType: 2,
            maxPacketSize: 64,
            bytesTransferred: 64
        ))
        XCTAssertFalse(USBTransferResult.shouldFollowWithZeroLengthPacket(
            direction: USBIPConstants.dirOut,
            transferFlags: USBTransferResult.urbZeroPacketFlag,
            endpointType: 3,
            maxPacketSize: 64,
            bytesTransferred: 64
        ))
        XCTAssertFalse(USBTransferResult.shouldFollowWithZeroLengthPacket(
            direction: USBIPConstants.dirOut,
            transferFlags: USBTransferResult.urbZeroPacketFlag,
            endpointType: 2,
            maxPacketSize: 64,
            bytesTransferred: 63
        ))
        XCTAssertFalse(USBTransferResult.shouldFollowWithZeroLengthPacket(
            direction: USBIPConstants.dirOut,
            transferFlags: 0,
            endpointType: 2,
            maxPacketSize: 64,
            bytesTransferred: 64
        ))
    }

    private final class BulkShortNotOkTransport: USBDeviceTransport {
        func controlTransfer(bmRequestType: UInt8, bRequest: UInt8, wValue: UInt16, wIndex: UInt16, data: Data?, maxLength: Int) -> USBTransferResult {
            .ok(Data([0x12, 0x01]))
        }
        func bulkOrInterruptTransfer(endpoint: UInt8, direction: UInt32, data: Data?, maxLength: Int) -> USBTransferResult {
            .ok(Data([0xDE, 0xAD]))
        }
        func bulkOrInterruptTransfer(endpoint: UInt8, direction: UInt32, data: Data?, maxLength: Int, transferFlags: UInt32, shouldAbort: (() -> Bool)?) -> USBTransferResult {
            let partial = Data([0xDE, 0xAD])
            if direction == USBIPConstants.dirIn && (transferFlags & USBTransferResult.urbShortNotOkFlag) != 0 && partial.count < maxLength {
                return USBTransferResult(data: partial, error: -121, actualLength: UInt32(partial.count))
            }
            return .ok(partial)
        }
        func close() {}
    }

    func testBulkShortNotOkPropagatesEREMOTEIOAndCancelRegistryByteBudget() throws {
        let handler = URBHandler(device: sampleDevice(), transport: BulkShortNotOkTransport())
        let cmd = USBIPPackets.CmdSubmit(
            seqnum: 40, devid: 1, direction: USBIPConstants.dirIn, ep: 1,
            transferFlags: USBTransferResult.urbShortNotOkFlag, transferBufferLength: 64,
            startFrame: 0, numberOfPackets: 0, interval: 0, setup: Data(), transferBuffer: Data()
        )
        let reply = handler.handleSubmit(cmd: cmd)
        XCTAssertEqual(Int32(bitPattern: retField(reply, 20)), -121)
        XCTAssertEqual(retField(reply, 24), 2)
        XCTAssertEqual(reply.suffix(2), Data([0xDE, 0xAD]))

        let registry = CancelRegistry()
        XCTAssertTrue(registry.register(1, ep: 1, direction: USBIPConstants.dirOut, byteCost: 4096))
        XCTAssertTrue(registry.register(2, ep: 1, direction: USBIPConstants.dirIn, byteCost: 1024))
        XCTAssertEqual(registry.inFlightBytes, 5120)
        _ = registry.cancel(1)
        XCTAssertTrue(registry.consumeIfCancelled(1))
        XCTAssertEqual(registry.inFlightBytes, 1024)
        XCTAssertFalse(registry.complete(2))
        XCTAssertEqual(registry.inFlightBytes, 0)
        registry.clear()
        XCTAssertEqual(registry.inFlightBytes, 0)
    }

    func testDataPlaneHardeningHelpersAndSessionTakeover() {
        XCTAssertTrue(USBTransferResult.shouldSkipClearHalt(endpointAddress: 0x00))
        XCTAssertTrue(USBTransferResult.shouldSkipClearHalt(endpointAddress: 0x80))
        XCTAssertFalse(USBTransferResult.shouldSkipClearHalt(endpointAddress: 0x01))
        XCTAssertFalse(USBTransferResult.shouldSkipClearHalt(endpointAddress: 0x82))
        XCTAssertEqual(USBTransferResult.slowOutDrainTimeoutSeconds, 30.0)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002EB)), -104)

        XCTAssertEqual(USBTransferResult.effectivePollIntervalMs(endpointType: 3, bInterval: 1, highSpeed: true), 0.125)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalMs(endpointType: 3, bInterval: 4, highSpeed: true), 1.0)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalMs(endpointType: 3, bInterval: 8, highSpeed: false), 8.0)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalMs(endpointType: 2, bInterval: 8, highSpeed: true), 0.0)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalUs(endpointType: 3, bInterval: 1, highSpeed: true), 125.0)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalUs(endpointType: 3, bInterval: 4, highSpeed: true), 1000.0)
        XCTAssertEqual(USBTransferResult.effectivePollIntervalUs(endpointType: 3, bInterval: 16, highSpeed: true), 4_096_000.0)
        XCTAssertEqual(USBTransferResult.sanitizeHighSpeedInterval(0), 1)
        XCTAssertEqual(USBTransferResult.sanitizeHighSpeedInterval(200), 16)
        XCTAssertTrue(USBTransferResult.isTransientControlBusy(Int32(bitPattern: 0xE00002D5)))
        XCTAssertTrue(USBTransferResult.isTransientControlBusy(Int32(bitPattern: 0xE00002D8)))
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002D5)), -16)
        XCTAssertEqual(USBTransferResult.mapIOReturnToLinuxErrno(Int32(bitPattern: 0xE00002D8)), -11)

        // EP0 must never be paused when a data endpoint pauses.
        let pause = EndpointPauseCoordinator()
        pause.pauseEndpoint(0x00)
        pause.pauseEndpoint(0x80)
        XCTAssertFalse(pause.isEndpointPaused(0x00))
        XCTAssertFalse(pause.isEndpointPaused(0x80))
        pause.pauseEndpoint(0x81)
        XCTAssertTrue(pause.isEndpointPaused(0x81))
        XCTAssertFalse(pause.isEndpointPaused(0x00))
        let resumeQueue = DispatchQueue(label: "test.pause.resume")
        resumeQueue.asyncAfter(deadline: .now() + 0.02) {
            pause.resumeEndpoint(0x81)
        }
        XCTAssertTrue(pause.waitIfPaused(0x81, timeout: 1.0))

        // Fragmented 1-byte TCP stream reassembly and strict bounds checks.
        let streamBuf = FragmentedStreamBuffer()
        let outPayload = Data([0xAA, 0xBB, 0xCC, 0xDD])
        let rawSubmit = ByteBuffer()
        rawSubmit.writeUInt32(USBIPConstants.cmdSubmit)
        rawSubmit.writeUInt32(77) // seqnum
        rawSubmit.writeUInt32(1)  // devid
        rawSubmit.writeUInt32(USBIPConstants.dirOut)
        rawSubmit.writeUInt32(2)  // ep
        rawSubmit.writeUInt32(0)  // flags
        rawSubmit.writeUInt32(UInt32(outPayload.count))
        rawSubmit.writeUInt32(0)  // startFrame
        rawSubmit.writeUInt32(0)  // numPackets
        rawSubmit.writeUInt32(0)  // interval
        rawSubmit.writeData(Data(repeating: 0, count: 8)) // setup
        rawSubmit.writeData(outPayload)

        for byte in rawSubmit.rawData {
            streamBuf.append(Data([byte]))
        }
        let headerChunk = streamBuf.takeExact(48)
        XCTAssertNotNil(headerChunk)
        let hBuf = ByteBuffer(data: headerChunk!)
        XCTAssertEqual(hBuf.readUInt32(), USBIPConstants.cmdSubmit)
        let decoded = USBIPPackets.CmdSubmit.decode(from: hBuf)
        XCTAssertNotNil(decoded)
        XCTAssertEqual(decoded?.seqnum, 77)
        XCTAssertEqual(streamBuf.takeExact(Int(decoded!.transferBufferLength)), outPayload)

        // Negative length readData must return nil safely, and empty DEVLIST must be 12 bytes.
        XCTAssertNil(ByteBuffer(data: Data([1, 2, 3])).readData(length: -1))
        let emptyDevlist = USBIPPackets.encodeDevlistReply(devices: [])
        XCTAssertEqual(emptyDevlist.count, 12)
        let devlistHeader = USBIPPackets.decodeDevlistHeader(from: ByteBuffer(data: emptyDevlist))
        XCTAssertEqual(devlistHeader?.deviceCount, 0)
        XCTAssertFalse(USBIPPackets.CmdSubmit.isValidBounds(transferBufferLength: USBIPConstants.maxTransferBufferLength + 1, direction: 0, numberOfPackets: 0))
        XCTAssertFalse(USBIPPackets.CmdSubmit.isValidBounds(transferBufferLength: 64, direction: 2, numberOfPackets: 0))
        XCTAssertFalse(USBIPPackets.CmdSubmit.isValidBounds(transferBufferLength: 64, direction: 1, numberOfPackets: 2048))

        // Synthetic High-Speed HID descriptor uses bInterval=4 (1ms / 1000Hz on HS).
        let hsHid = USBDeviceInfo(
            busId: "1-9", path: "/dev/hs", busNum: 1, devNum: 9,
            speed: USBIPConstants.speedHigh, idVendor: 0x346E, idProduct: 0x0001,
            bcdDevice: 0x0100, bDeviceClass: 0, bDeviceSubClass: 0, bDeviceProtocol: 0,
            bConfigurationValue: 1, bNumConfigurations: 1, bNumInterfaces: 1,
            interfaces: [USBInterfaceInfo(interfaceClass: 0x03, interfaceSubClass: 0, interfaceProtocol: 0)]
        )
        let cfg = URBHandler(device: hsHid).createConfigurationDescriptor()
        XCTAssertEqual(cfg.last, 4)

        let sessionReg = ActiveSessionRegistry()
        let g1 = SocketLifecycleGuard(fd: -1)
        let g2 = SocketLifecycleGuard(fd: -1)
        XCTAssertFalse(sessionReg.registerOrTakeover(busId: "1-1", guardObj: g1))
        XCTAssertFalse(g1.interrupted)
        XCTAssertTrue(sessionReg.registerOrTakeover(busId: "1-1", guardObj: g2))
        XCTAssertTrue(g1.interrupted)
        XCTAssertFalse(g2.interrupted)
        sessionReg.release(busId: "1-1", guardObj: g1)
        let g3 = SocketLifecycleGuard(fd: -1)
        XCTAssertTrue(sessionReg.registerOrTakeover(busId: "1-1", guardObj: g3))
        XCTAssertTrue(g2.interrupted)
    }

    func testMacAppLocalization15LanguagesAndRtl() {
        XCTAssertEqual(MacAppLocalization.supportedLanguages.count, 15)
        XCTAssertTrue(MacAppLocalization.hasCompleteTranslations())
        XCTAssertTrue(MacAppLocalization.isRightToLeft("ar"))
        XCTAssertFalse(MacAppLocalization.isRightToLeft("es"))
        XCTAssertEqual(MacAppLocalization.toggleLanguage(current: "en", systemLanguage: "es"), "es")
        XCTAssertEqual(MacAppLocalization.toggleLanguage(current: "es", systemLanguage: "es"), "en")
        XCTAssertEqual(MacAppLocalization.text("settings", language: "ar"), "الإعدادات")
    }

    func testControlRateLimiterLockoutAndLoopback() {
        let limiter = MacControlRateLimiter(maxFailures: 5, failureWindow: 60.0, lockoutSeconds: 300.0, burstLimit: 30, burstWindow: 10.0)
        let remote = "192.0.2.50"
        for _ in 0..<30 {
            XCTAssertTrue(limiter.allowRequest(clientIP: remote, now: 100.0))
        }
        XCTAssertFalse(limiter.allowRequest(clientIP: remote, now: 100.0))

        for i in 0..<4 {
            XCTAssertFalse(limiter.recordAuthFailure(clientIP: remote, now: 200.0 + Double(i)))
        }
        XCTAssertTrue(limiter.recordAuthFailure(clientIP: remote, now: 204.0))
        XCTAssertTrue(limiter.isLockedOut(clientIP: remote, now: 250.0))
        XCTAssertFalse(limiter.isLockedOut(clientIP: "127.0.0.1", now: 250.0))
        limiter.recordAuthSuccess(clientIP: remote)
        XCTAssertFalse(limiter.isLockedOut(clientIP: remote, now: 250.0))
    }
    func testHardwareFingerprintJSONIsAnonymousAndAccurate() throws {
        let dev = USBDeviceInfo(
            busId: "1-9",
            path: "/dev/bus/usb/001/009",
            busNum: 1,
            devNum: 9,
            speed: USBIPConstants.speedHigh,
            idVendor: 0x28DE,
            idProduct: 0x1304,
            bcdDevice: 0x0100,
            bDeviceClass: 0xEF,
            bDeviceSubClass: 0x02,
            bDeviceProtocol: 0x01,
            bConfigurationValue: 1,
            bNumConfigurations: 1,
            bNumInterfaces: 1,
            manufacturer: "PrivateVendor",
            productName: "SecretProduct",
            serialNumber: "SN_SECRET_999",
            interfaces: [USBInterfaceInfo(interfaceClass: 0x03, interfaceSubClass: 0, interfaceProtocol: 0)],
            isBound: true,
            isClaimed: false
        )

        let jsonStr = DiagnosticsExporter.buildHardwareFingerprintJSON(version: "3.6.0", devices: [dev])
        XCTAssertTrue(jsonStr.contains("3.6.0"))
        XCTAssertTrue(jsonStr.contains("28DE:1304"))
        XCTAssertFalse(jsonStr.contains("SN_SECRET_999"))
        XCTAssertFalse(jsonStr.contains("/dev/bus/usb"))
        XCTAssertFalse(jsonStr.contains("PrivateVendor"))
        XCTAssertFalse(jsonStr.contains("SecretProduct"))
        XCTAssertFalse(jsonStr.contains("192.168."))

        let data = try XCTUnwrap(jsonStr.data(using: .utf8))
        let obj = try XCTUnwrap(try JSONSerialization.jsonObject(with: data) as? [String: Any])
        XCTAssertEqual(obj["schema_version"] as? Int, 1)
        XCTAssertEqual(obj["version"] as? String, "3.6.0")
        XCTAssertEqual(obj["os_platform"] as? String, "macos")
        let devices = try XCTUnwrap(obj["devices"] as? [[String: Any]])
        XCTAssertEqual(devices.count, 1)
        XCTAssertEqual(devices[0]["vid_pid"] as? String, "28DE:1304")
        XCTAssertEqual(devices[0]["is_bound"] as? Bool, true)
        XCTAssertEqual(devices[0]["is_claimed"] as? Bool, false)
        XCTAssertEqual(devices[0]["has_serial"] as? Bool, true)
        XCTAssertEqual(devices[0]["is_steam"] as? Bool, true)
    }

    func testCancelRegistryPerEndpointQuotaIsolatesOtherEndpoints() {
        let registry = CancelRegistry()
        for seq: UInt32 in 1...32 {
            XCTAssertTrue(registry.register(seq, ep: 0x02, direction: USBIPConstants.dirOut, byteCost: 64))
        }
        XCTAssertEqual(registry.inFlightCount(ep: 0x02, direction: USBIPConstants.dirOut), 32)
        XCTAssertEqual(registry.inFlightCount(ep: 0x81, direction: USBIPConstants.dirIn), 0)
        XCTAssertTrue(registry.register(100, ep: 0x81, direction: USBIPConstants.dirIn, byteCost: 64))
        XCTAssertEqual(registry.inFlightCount(ep: 0x81, direction: USBIPConstants.dirIn), 1)
        XCTAssertEqual(registry.inFlightCount, 33)

        XCTAssertFalse(registry.complete(1))
        XCTAssertEqual(registry.inFlightCount(ep: 0x02, direction: USBIPConstants.dirOut), 31)
        XCTAssertNotNil(registry.cancel(2))
        XCTAssertTrue(registry.consumeIfCancelled(2))
        XCTAssertEqual(registry.inFlightCount(ep: 0x02, direction: USBIPConstants.dirOut), 30)

        registry.clear()
        XCTAssertEqual(registry.inFlightCount, 0)
        XCTAssertEqual(registry.inFlightCount(ep: 0x02, direction: USBIPConstants.dirOut), 0)
        XCTAssertEqual(registry.inFlightCount(ep: 0x81, direction: USBIPConstants.dirIn), 0)
    }

    func testBoundedReplyWriterPreservesOrderAndFailsOnTimeout() {
        let lock = NSLock()
        var received: [Data] = []
        let writer = BoundedReplyWriter(maxQueued: 8, enqueueTimeout: 1.0, writeHandler: { data in
            lock.lock()
            received.append(data)
            lock.unlock()
            return true
        })
        for i in 0..<20 {
            XCTAssertTrue(writer.enqueue(Data([UInt8(i)])))
        }
        writer.close(waitTimeout: 2.0)
        XCTAssertEqual(received.count, 20)
        XCTAssertEqual(received.map { $0[0] }, Array(0..<20).map { UInt8($0) })

        let releaseGate = DispatchSemaphore(value: 0)
        let failureExp = expectation(description: "writer reports failure on enqueue timeout")
        let stalled = BoundedReplyWriter(
            maxQueued: 1,
            enqueueTimeout: 0.1,
            writeHandler: { _ in
                _ = releaseGate.wait(timeout: .now() + 2.0)
                return true
            },
            onFailure: {
                failureExp.fulfill()
            }
        )
        XCTAssertTrue(stalled.enqueue(Data([1])))
        XCTAssertTrue(stalled.enqueue(Data([2])))
        XCTAssertFalse(stalled.enqueue(Data([3])))
        wait(for: [failureExp], timeout: 2.0)
        releaseGate.signal()
        stalled.close(waitTimeout: 2.0)
    }

    func testBenignHidControlStallAndInterfacePauseRetryHelpers() {
        let pipeStalled = Int32(bitPattern: 0xE0005000)
        let legacyStalled = Int32(bitPattern: 0xE000404F)
        let aborted = Int32(bitPattern: 0xE00002EB)

        XCTAssertTrue(USBTransferResult.isBenignHidControlStall(bmRequestType: 0x21, bRequest: 0x0A, ioStatus: pipeStalled))
        XCTAssertTrue(USBTransferResult.isBenignHidControlStall(bmRequestType: 0x21, bRequest: 0x0B, ioStatus: legacyStalled))
        XCTAssertFalse(USBTransferResult.isBenignHidControlStall(bmRequestType: 0x21, bRequest: 0x09, ioStatus: pipeStalled))
        XCTAssertFalse(USBTransferResult.isBenignHidControlStall(bmRequestType: 0x00, bRequest: 0x0A, ioStatus: pipeStalled))
        XCTAssertFalse(USBTransferResult.isBenignHidControlStall(bmRequestType: 0x21, bRequest: 0x0A, ioStatus: aborted))

        XCTAssertTrue(USBTransferResult.shouldRetryAfterInterfacePause(ioStatus: aborted, wasPaused: true, shouldAbort: false, attempt: 0))
        XCTAssertFalse(USBTransferResult.shouldRetryAfterInterfacePause(ioStatus: aborted, wasPaused: false, shouldAbort: false, attempt: 0))
        XCTAssertFalse(USBTransferResult.shouldRetryAfterInterfacePause(ioStatus: aborted, wasPaused: true, shouldAbort: true, attempt: 0))
        XCTAssertFalse(USBTransferResult.shouldRetryAfterInterfacePause(ioStatus: aborted, wasPaused: true, shouldAbort: false, attempt: 1))
        XCTAssertFalse(USBTransferResult.shouldRetryAfterInterfacePause(ioStatus: pipeStalled, wasPaused: true, shouldAbort: false, attempt: 0))
    }

    func testHidIdleRateTrackerDurationAndDuplicateSuppression() {
        let tracker = HidIdleRateTracker()
        let idleReport = Data([0, 0, 0, 0])
        let activeReport = Data([0, 0, 0x04, 0])

        tracker.recordSetIdle(interface: 0, wValue: 0x0500) // 5 * 4ms = 20ms
        XCTAssertEqual(tracker.idleIntervalMs(for: 0), 20)
        XCTAssertFalse(tracker.shouldSuppressDuplicateIdleReport(interface: 0, report: idleReport, nowMs: 100))
        XCTAssertTrue(tracker.shouldSuppressDuplicateIdleReport(interface: 0, report: idleReport, nowMs: 110))
        XCTAssertFalse(tracker.shouldSuppressDuplicateIdleReport(interface: 0, report: idleReport, nowMs: 120))
        XCTAssertFalse(tracker.shouldSuppressDuplicateIdleReport(interface: 0, report: activeReport, nowMs: 125))
        XCTAssertFalse(tracker.shouldSuppressDuplicateIdleReport(interface: 0, report: activeReport, nowMs: 126))

        tracker.recordSetIdle(interface: 1, wValue: 0x0000) // indefinite
        XCTAssertEqual(tracker.idleIntervalMs(for: 1), 0)
        XCTAssertFalse(tracker.shouldSuppressDuplicateIdleReport(interface: 1, report: idleReport, nowMs: 100))
        XCTAssertTrue(tracker.shouldSuppressDuplicateIdleReport(interface: 1, report: idleReport, nowMs: 5000))
    }

    func testBonjourPublisherTXTRecordAudioMetadata() {
        let base = BonjourPublisher.buildTXTRecord(version: "4.0.0", hasAudioDevice: false)
        XCTAssertEqual(String(data: base["proto"] ?? Data(), encoding: .utf8), "usbip")
        XCTAssertEqual(String(data: base["version"] ?? Data(), encoding: .utf8), "4.0.0")
        XCTAssertEqual(String(data: base["platform"] ?? Data(), encoding: .utf8), "macOS")
        XCTAssertNil(base["audio"])

        let withAudio = BonjourPublisher.buildTXTRecord(version: "4.0.0", hasAudioDevice: true)
        XCTAssertEqual(String(data: withAudio["audio"] ?? Data(), encoding: .utf8), "1")
    }
}
