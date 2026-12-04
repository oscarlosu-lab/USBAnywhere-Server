// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - IOUSBHost Real User-Space USB Transport
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation

/// Outcome of a single transfer. Exactly one of `data` (success) or `error` (a negative
/// Linux errno) is set. The result travels with the reply, so concurrent transfers on
/// different endpoints can never read or overwrite each other's error.
public struct USBTransferResult {
    public let data: Data?
    public let error: Int32?
    public let actualLength: UInt32?

    public init(data: Data?, error: Int32?, actualLength: UInt32? = nil) {
        self.data = data
        self.error = error
        self.actualLength = actualLength
    }

    public static func ok(_ data: Data, actualLength: UInt32? = nil) -> USBTransferResult {
        USBTransferResult(data: data, error: nil, actualLength: actualLength)
    }

    public static func fail(_ errno: Int32) -> USBTransferResult {
        USBTransferResult(data: nil, error: errno, actualLength: nil)
    }
}

public protocol USBDeviceTransport {
    func controlTransfer(
        bmRequestType: UInt8,
        bRequest: UInt8,
        wValue: UInt16,
        wIndex: UInt16,
        data: Data?,
        maxLength: Int
    ) -> USBTransferResult

    func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int
    ) -> USBTransferResult

    func close()
}

#if canImport(IOUSBHost)
import IOKit
import IOUSBHost

public final class IOUSBHostSession: USBDeviceTransport {
    /// Cause of the last failed init, so the server can log a real IOKit error code.
    public static private(set) var lastInitError: String?

    private let device: IOUSBHostDevice?
    private let label: String
    private let queue = DispatchQueue(label: "com.usbanywhere.iousbhost")
    private var interfaces: [IOUSBHostInterface] = []
    private var pipes: [UInt8: IOUSBHostPipe] = [:]
    private var missingPipeLogged: Set<UInt8> = []
    private let lock = NSLock()
    /// EP0 is one shared pipe: concurrent control transfers would interleave their
    /// setup/data/status stages, so they are serialized here.
    private let controlLock = NSLock()
    /// Maps an IOReturn to the negative Linux errno a USB/IP client expects.
    static func linuxErrno(_ code: Int32?) -> Int32 {
        guard let code = code else { return -32 }
        switch UInt32(bitPattern: code) {
        case 0xE0005000:                         return -32    // kUSBHostReturnPipeStalled -> EPIPE
        case 0xE00002D6, 0xE0004050, 0xE0004051: return -110   // kIOReturnTimeout / transaction timeout -> ETIMEDOUT
        case 0xE00002EB:                         return -104   // kIOReturnAborted -> ECONNRESET
        case 0xE00002C0:                         return -19    // kIOReturnNoDevice -> ENODEV
        default:                                 return -5     // kIOReturnError -> EIO
        }
    }

    public init?(ioService: io_service_t, interfaceServices: [io_service_t] = [], label: String = "usb") {
        self.label = label
        let dev: IOUSBHostDevice
        do {
            dev = try IOUSBHostDevice(__ioService: ioService, options: [.deviceCapture], queue: queue, interestHandler: nil)
        } catch {
            let code = Int32(truncatingIfNeeded: (error as NSError).code)
            IOUSBHostSession.lastInitError = "\(error) (IOReturn 0x\(String(UInt32(bitPattern: code), radix: 16)))"
            return nil
        }
        var opened: [IOUSBHostInterface] = []
        for intfSvc in interfaceServices {
            if let intf = try? IOUSBHostInterface(__ioService: intfSvc, options: [.deviceCapture], queue: queue, interestHandler: nil) {
                opened.append(intf)
            }
        }
        // A capture without a single usable interface is not a transport: no pipe can ever
        // resolve, so every URB would fail. Refusing the session keeps the synthetic path
        // (with its working enumeration) instead of a device that looks attached but is dead.
        guard !opened.isEmpty else {
            IOUSBHostSession.lastInitError = "kIOReturnNotAttached: device captured but no interface could be opened"
            dev.destroy()
            return nil
        }
        self.device = dev
        self.interfaces = opened
    }


    public func controlTransfer(
        bmRequestType: UInt8,
        bRequest: UInt8,
        wValue: UInt16,
        wIndex: UInt16,
        data: Data?,
        maxLength: Int
    ) -> USBTransferResult {
        guard let dev = device else { return .fail(-19) }   // ENODEV
        controlLock.lock()
        defer { controlLock.unlock() }
        let request = IOUSBDeviceRequest(
            bmRequestType: bmRequestType,
            bRequest: bRequest,
            wValue: wValue,
            wIndex: wIndex,
            wLength: UInt16(min(maxLength, 4096))
        )
        var bytesTransferred = 0
        if (bmRequestType & 0x80) != 0 {
            guard let buffer = NSMutableData(length: max(1, maxLength)) else { return .fail(-12) }   // ENOMEM
            do {
                try dev.__send(request, data: buffer, bytesTransferred: &bytesTransferred, completionTimeout: 1.5)
                return .ok(Data(bytes: buffer.bytes, count: max(0, min(bytesTransferred, buffer.length))))
            } catch {
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
            }
        } else {
            let outBuf = data.map { NSMutableData(data: $0) }
            do {
                try dev.__send(request, data: outBuf, bytesTransferred: &bytesTransferred, completionTimeout: 1.5)
                return .ok(Data(), actualLength: UInt32(max(0, bytesTransferred)))
            } catch {
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
            }
        }
    }

    private func resolvePipe(endpointAddress: UInt8) -> IOUSBHostPipe? {
        lock.lock()
        defer { lock.unlock() }
        if let cached = pipes[endpointAddress] {
            return cached
        }
        for intf in interfaces {
            if let pipe = try? intf.copyPipe(withAddress: Int(endpointAddress)) {
                pipes[endpointAddress] = pipe
                return pipe
            }
        }
        // No pipe: the caller falls back to a synthetic reply, which would silently hide a
        // broken data path, so say it once per endpoint instead of staying quiet.
        if !missingPipeLogged.contains(endpointAddress) {
            missingPipeLogged.insert(endpointAddress)
            print("⚠️ [transport] \(label) no pipe for ep 0x\(String(format: "%02x", endpointAddress)) (\(interfaces.count) interface(s) open)")
        }
        return nil
    }

    public func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int
    ) -> USBTransferResult {
        let epAddr: UInt8 = direction == 1 ? (endpoint | 0x80) : (endpoint & 0x7F)
        guard let pipe = resolvePipe(endpointAddress: epAddr) else {
            return .fail(-19)   // ENODEV: no such pipe
        }
        if direction == 1 {
            guard let buf = NSMutableData(length: max(1, maxLength)) else { return .fail(-12) }
            let sem = DispatchSemaphore(value: 0)
            var ioStatus: IOReturn = kIOReturnError
            var transferred: Int = 0
            do {
                try pipe.enqueueIORequest(with: buf, completionTimeout: 1.5) { status, bytes in
                    ioStatus = status
                    transferred = bytes
                    sem.signal()
                }
                if sem.wait(timeout: .now() + 2.0) == .success {
                    if ioStatus == kIOReturnSuccess {
                        return .ok(Data(bytes: buf.bytes, count: max(0, min(transferred, buf.length))))
                    }
                    return .fail(Self.linuxErrno(ioStatus))
                }
                return .fail(-110)   // ETIMEDOUT: completion never arrived
            } catch {
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
            }
        } else {
            let outData = data ?? Data()
            let buf = NSMutableData(data: outData)
            let sem = DispatchSemaphore(value: 0)
            var ioStatus: IOReturn = kIOReturnError
            var transferred: Int = 0
            do {
                try pipe.enqueueIORequest(with: buf, completionTimeout: 1.5) { status, bytes in
                    ioStatus = status
                    transferred = bytes
                    sem.signal()
                }
                if sem.wait(timeout: .now() + 2.0) == .success {
                    if ioStatus == kIOReturnSuccess {
                        return .ok(Data(), actualLength: UInt32(max(0, transferred)))
                    }
                    return .fail(Self.linuxErrno(ioStatus))
                }
                return .fail(-110)
            } catch {
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
            }
        }
    }

    public func close() {
        lock.lock()
        // IOUSBHostPipe is a Swift-managed IOUSBHostObject: dropping the reference releases
        // it and its dealloc calls destroy() (IOUSBHostObject.h: "is free'd destroy will be
        // called automatically"). No explicit destroy() is exposed on the pipe binding.
        pipes.removeAll()
        for intf in interfaces {
            intf.destroy()
        }
        interfaces.removeAll()
        lock.unlock()
        device?.destroy()
    }
}
#endif
