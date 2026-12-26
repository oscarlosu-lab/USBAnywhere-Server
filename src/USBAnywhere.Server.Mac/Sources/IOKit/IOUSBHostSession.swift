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

    public static let ioReturnUnderrun: UInt32 = 0xE00002E8
    public static let urbShortNotOkFlag: UInt32 = 0x0001
    public static let urbZeroPacketFlag: UInt32 = 0x0040
    public static let slowOutDrainTimeoutSeconds: TimeInterval = 30.0

    public static func shouldSkipClearHalt(endpointAddress: UInt8) -> Bool {
        (endpointAddress & 0x0F) == 0
    }

    public static func sanitizeHighSpeedInterval(_ bInterval: UInt8) -> UInt8 {
        max(1, min(16, bInterval))
    }

    public static func effectivePollIntervalUs(endpointType: UInt8, bInterval: UInt8, highSpeed: Bool) -> Double {
        guard endpointType == 1 || endpointType == 3 else { return 0.0 }
        if highSpeed {
            let clamped = sanitizeHighSpeedInterval(bInterval)
            return pow(2.0, Double(clamped - 1)) * 125.0
        }
        return Double(max(1, Int(bInterval))) * 1000.0
    }

    public static func effectivePollIntervalMs(endpointType: UInt8, bInterval: UInt8, highSpeed: Bool) -> Double {
        effectivePollIntervalUs(endpointType: endpointType, bInterval: bInterval, highSpeed: highSpeed) / 1000.0
    }

    public static func isTransientControlBusy(_ code: Int32) -> Bool {
        let u = UInt32(bitPattern: code)
        return u == 0xE00002D5 || u == 0xE00002D8 // kIOReturnBusy / kIOReturnNotReady
    }

    public static func isBenignHidControlStall(bmRequestType: UInt8, bRequest: UInt8, ioStatus: Int32) -> Bool {
        let u = UInt32(bitPattern: ioStatus)
        return bmRequestType == 0x21 &&
            (bRequest == 0x0A || bRequest == 0x0B) &&
            (u == 0xE0005000 || u == 0xE000404F)
    }

    public static func shouldRetryAfterInterfacePause(
        ioStatus: Int32,
        wasPaused: Bool,
        shouldAbort: Bool,
        attempt: Int
    ) -> Bool {
        attempt == 0 && wasPaused && !shouldAbort && UInt32(bitPattern: ioStatus) == 0xE00002EB
    }

    public static func isAcceptableShortTransfer(ioStatus: Int32, bytesTransferred: Int, shortNotOk: Bool = false) -> Bool {
        UInt32(bitPattern: ioStatus) == ioReturnUnderrun && bytesTransferred >= 0 && !shortNotOk
    }

    public static func mapIOReturnToLinuxErrno(_ code: Int32?) -> Int32 {
        guard let code = code else { return -32 }
        switch UInt32(bitPattern: code) {
        case 0xE0005000, 0xE000404F:             return -32    // kUSBHostReturnPipeStalled / kIOUSBPipeStalled -> EPIPE
        case 0xE00002D6, 0xE0004050, 0xE0004051: return -110   // kIOReturnTimeout / transaction timeout -> ETIMEDOUT
        case 0xE00002EB:                         return -104   // kIOReturnAborted -> ECONNRESET
        case 0xE00002C0, 0xE00002D9:             return -19    // kIOReturnNoDevice / kIOReturnNotAttached -> ENODEV
        case 0xE00002D5, 0xE00002C5:             return -16    // kIOReturnBusy / kIOReturnExclusiveAccess -> EBUSY
        case 0xE00002D8:                         return -11    // kIOReturnNotReady -> EAGAIN
        case 0xE00002E9:                         return -75    // kIOReturnOverrun -> EOVERFLOW
        case 0xE00002ED:                         return -71    // kIOReturnNotResponding -> EPROTO
        default:                                 return -5     // kIOReturnError -> EIO
        }
    }

    public static func shouldFollowWithZeroLengthPacket(
        direction: UInt32,
        transferFlags: UInt32,
        endpointType: UInt8?,
        maxPacketSize: Int?,
        bytesTransferred: Int
    ) -> Bool {
        guard direction == USBIPConstants.dirOut,
              (transferFlags & urbZeroPacketFlag) != 0,
              endpointType == 2,
              let mps = maxPacketSize, mps > 0,
              bytesTransferred > 0 else {
            return false
        }
        return (bytesTransferred % mps) == 0
    }

    public static func ok(_ data: Data, actualLength: UInt32? = nil) -> USBTransferResult {
        USBTransferResult(data: data, error: nil, actualLength: actualLength)
    }

    public static func fail(_ errno: Int32) -> USBTransferResult {
        USBTransferResult(data: nil, error: errno, actualLength: nil)
    }
}

public final class EndpointPauseCoordinator {
    private let lock = NSLock()
    private var pausedEndpoints: Set<UInt8> = []

    public init() {}

    public func pauseEndpoint(_ epAddr: UInt8) {
        // Never pause EP0 control transfers.
        if (epAddr & 0x0F) == 0 { return }
        lock.lock()
        pausedEndpoints.insert(epAddr)
        lock.unlock()
    }

    public func resumeEndpoint(_ epAddr: UInt8) {
        if (epAddr & 0x0F) == 0 { return }
        lock.lock()
        pausedEndpoints.remove(epAddr)
        lock.unlock()
    }

    public func isEndpointPaused(_ epAddr: UInt8) -> Bool {
        if (epAddr & 0x0F) == 0 { return false }
        lock.lock()
        let paused = pausedEndpoints.contains(epAddr)
        lock.unlock()
        return paused
    }

    public func waitIfPaused(_ epAddr: UInt8, timeout: TimeInterval = 2.0, shouldAbort: (() -> Bool)? = nil) -> Bool {
        if (epAddr & 0x0F) == 0 { return true }
        let deadline = DispatchTime.now() + timeout
        while isEndpointPaused(epAddr) {
            if shouldAbort?() == true || DispatchTime.now() >= deadline {
                return false
            }
            Thread.sleep(forTimeInterval: 0.005)
        }
        return true
    }
}

public protocol USBDeviceTransport: AnyObject {
    var onDeviceRemoved: (() -> Void)? { get set }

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

    func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult

    func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        transferFlags: UInt32,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult

    func abortEndpoint(endpoint: UInt8, direction: UInt32)
    func abortAll()
    func close()
}

public extension USBDeviceTransport {
    var onDeviceRemoved: (() -> Void)? {
        get { nil }
        set {}
    }

    func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult {
        bulkOrInterruptTransfer(endpoint: endpoint, direction: direction, data: data, maxLength: maxLength)
    }

    func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        transferFlags: UInt32,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult {
        bulkOrInterruptTransfer(endpoint: endpoint, direction: direction, data: data, maxLength: maxLength, shouldAbort: shouldAbort)
    }

    func abortEndpoint(endpoint: UInt8, direction: UInt32) {}
    func abortAll() {}
}

#if canImport(IOUSBHost)
import IOKit
import IOUSBHost
#if canImport(MacObjCGuard)
import MacObjCGuard
#endif

public final class IOUSBHostSession: USBDeviceTransport {
    private static let initErrorLock = NSLock()
    private static var _lastInitError: String?

    /// Cause of the last failed init, so the server can log a real IOKit error code.
    public static var lastInitError: String? {
        get {
            initErrorLock.lock()
            defer { initErrorLock.unlock() }
            return _lastInitError
        }
        set {
            initErrorLock.lock()
            defer { initErrorLock.unlock() }
            _lastInitError = newValue
        }
    }

    private var device: IOUSBHostDevice? = nil
    private let label: String
    private let queue = DispatchQueue(label: "com.usbanywhere.iousbhost")
    private var interfaces: [IOUSBHostInterface] = []
    private var interfaceByNumber: [UInt8: IOUSBHostInterface] = [:]
    private var endpointsByInterface: [UInt8: Set<UInt8>] = [:]
    private var endpointTypes: [UInt8: UInt8] = [:]
    private var endpointMaxPacketSizes: [UInt8: Int] = [:]
    private var endpointIntervals: [UInt8: UInt8] = [:]
    private var pipes: [UInt8: IOUSBHostPipe] = [:]
    private var missingPipeLogged: Set<UInt8> = []
    private var isClosed = false
    private let lock = NSLock()
    /// EP0 is one shared pipe: concurrent control transfers would interleave their
    /// setup/data/status stages, so they are serialized here.
    private let controlLock = NSLock()
    private let pauseCoordinator = EndpointPauseCoordinator()
    public var onDeviceRemoved: (() -> Void)?

    /// Maps an IOReturn to the negative Linux errno a USB/IP client expects.
    static func linuxErrno(_ code: Int32?) -> Int32 {
        USBTransferResult.mapIOReturnToLinuxErrno(code)
    }

    private static func runObjCGuarded<T>(_ body: () throws -> T) throws -> T {
        #if canImport(MacObjCGuard)
        var swiftError: Error?
        var result: T?
        var nsError: NSError?
        let ok = MacObjCTryExecute({
            do {
                result = try body()
            } catch {
                swiftError = error
            }
        }, &nsError)
        if !ok {
            throw nsError ?? NSError(domain: "MacObjCGuard.Exception", code: -5, userInfo: nil)
        }
        if let swiftError {
            throw swiftError
        }
        return result!
        #else
        return try body()
        #endif
    }

    private func handleDeviceTerminated() {
        lock.lock()
        let alreadyClosed = isClosed
        isClosed = true
        let activePipes = Array(pipes.values)
        let callback = onDeviceRemoved
        lock.unlock()
        if !alreadyClosed {
            DispatchQueue.global(qos: .userInitiated).async {
                for pipe in activePipes {
                    try? Self.runObjCGuarded { try pipe.__abort(with: .asynchronous) }
                }
                callback?()
            }
        }
    }

    public init?(ioService: io_service_t, interfaceServices: [io_service_t] = [], label: String = "usb") {
        self.label = label
        var dev: IOUSBHostDevice?
        do {
            dev = try Self.runObjCGuarded {
                try IOUSBHostDevice(__ioService: ioService, options: [.deviceCapture], queue: queue, interestHandler: { [weak self] _, messageType, _ in
                    if messageType == 0xE000_0010 {
                        self?.handleDeviceTerminated()
                    }
                })
            }
        } catch {
            let code = Int32(truncatingIfNeeded: (error as NSError).code)
            IOUSBHostSession.lastInitError = "\(error) (IOReturn 0x\(String(UInt32(bitPattern: code), radix: 16)))"
            return nil
        }
        guard let capturedDev = dev else { return nil }
        var opened: [IOUSBHostInterface] = []
        for intfSvc in interfaceServices {
            if let intf = try? Self.runObjCGuarded({
                try IOUSBHostInterface(__ioService: intfSvc, options: [.deviceCapture], queue: queue, interestHandler: nil)
            }) {
                opened.append(intf)
            }
        }
        // A capture without a single usable interface is not a transport: no pipe can ever
        // resolve, so every URB would fail. Refusing the session keeps the synthetic path
        // (with its working enumeration) instead of a device that looks attached but is dead.
        guard !opened.isEmpty else {
            IOUSBHostSession.lastInitError = "kIOReturnNotAttached: device captured but no interface could be opened"
            try? Self.runObjCGuarded { capturedDev.destroy() }
            return nil
        }
        self.device = capturedDev
        self.interfaces = opened
        for intf in opened {
            indexInterfaceEndpoints(intf)
        }
    }

    private func indexInterfaceEndpoints(_ intf: IOUSBHostInterface) {
        let intfDesc = intf.interfaceDescriptor
        let cfgDesc = intf.configurationDescriptor
        let intfNum = intfDesc.pointee.bInterfaceNumber
        let totalLen = Int(UInt16(littleEndian: cfgDesc.pointee.wTotalLength))
        let basePtr = UnsafeRawPointer(cfgDesc)
        let intfPtr = UnsafeRawPointer(intfDesc)
        let offset = basePtr.distance(to: intfPtr)

        lock.lock()
        interfaceByNumber[intfNum] = intf
        var epSet = Set<UInt8>()
        if offset >= 0, offset + Int(intfDesc.pointee.bLength) <= totalLen {
            let bytes = Data(bytes: basePtr, count: totalLen)
            var idx = offset + Int(intfDesc.pointee.bLength)
            while idx + 2 <= totalLen {
                let len = Int(bytes[idx])
                if len < 2 || idx + len > totalLen { break }
                let descType = bytes[idx + 1]
                if descType == 4 { break } // next interface descriptor
                if descType == 5 && len >= 7 {
                    let epAddr = bytes[idx + 2]
                    let epType = bytes[idx + 3] & 0x03
                    let mps = Int(UInt16(bytes[idx + 4]) | (UInt16(bytes[idx + 5]) << 8)) & 0x07FF
                    let interval = bytes[idx + 6]
                    epSet.insert(epAddr)
                    endpointTypes[epAddr] = epType
                    endpointMaxPacketSizes[epAddr] = mps
                    endpointIntervals[epAddr] = interval
                }
                idx += len
            }
        }
        endpointsByInterface[intfNum] = epSet
        lock.unlock()
    }

    private func reconfigureDevice(configuration: UInt8) throws {
        guard let dev = device else {
            throw NSError(domain: "IOUSBHostSession", code: -19, userInfo: nil)
        }
        lock.lock()
        let oldPipes = Array(pipes.values)
        let oldInterfaces = interfaces
        pipes.removeAll()
        interfaces.removeAll()
        interfaceByNumber.removeAll()
        endpointsByInterface.removeAll()
        endpointTypes.removeAll()
        endpointMaxPacketSizes.removeAll()
        lock.unlock()

        for pipe in oldPipes {
            try? Self.runObjCGuarded { try pipe.__abort(with: .asynchronous) }
        }
        for intf in oldInterfaces {
            try? Self.runObjCGuarded { intf.destroy() }
        }

        try Self.runObjCGuarded {
            try dev.__configure(withValue: Int(configuration), matchInterfaces: false)
        }

        let deadline = DispatchTime.now() + 2.5
        var reopened: [IOUSBHostInterface] = []
        while DispatchTime.now() < deadline {
            var iterator: io_iterator_t = 0
            if IORegistryEntryGetChildIterator(dev.ioService, kIOServicePlane, &iterator) == KERN_SUCCESS {
                var candidate: [IOUSBHostInterface] = []
                while case let child = IOIteratorNext(iterator), child != 0 {
                    defer { IOObjectRelease(child) }
                    if IOObjectConformsTo(child, "IOUSBHostInterface") != 0 ||
                       IOObjectConformsTo(child, kIOUSBInterfaceClassName) != 0,
                       let intf = (try? Self.runObjCGuarded {
                           try IOUSBHostInterface(__ioService: child, options: [.deviceCapture], queue: queue, interestHandler: nil)
                       }) ?? (try? Self.runObjCGuarded {
                           try IOUSBHostInterface(__ioService: child, options: [], queue: queue, interestHandler: nil)
                       }) {
                        candidate.append(intf)
                    }
                }
                IOObjectRelease(iterator)
                if !candidate.isEmpty {
                    reopened = candidate
                    break
                }
            }
            Thread.sleep(forTimeInterval: 0.1)
        }

        guard !reopened.isEmpty else {
            throw NSError(domain: "IOUSBHostSession", code: -19, userInfo: nil)
        }
        lock.lock()
        interfaces = reopened
        lock.unlock()
        for intf in reopened {
            indexInterfaceEndpoints(intf)
        }
    }

    private func selectAlternateInterface(interfaceNumber: UInt8, alternateSetting: UInt8) throws -> Bool {
        lock.lock()
        guard let intf = interfaceByNumber[interfaceNumber] else {
            lock.unlock()
            return false
        }
        let epAddrs = endpointsByInterface[interfaceNumber] ?? []
        var pipesToAbort: [IOUSBHostPipe] = []
        for addr in epAddrs {
            if let p = pipes.removeValue(forKey: addr) {
                pipesToAbort.append(p)
            }
        }
        lock.unlock()

        for addr in epAddrs {
            pauseCoordinator.pauseEndpoint(addr)
        }
        defer {
            indexInterfaceEndpoints(intf)
            for addr in epAddrs {
                pauseCoordinator.resumeEndpoint(addr)
            }
        }
        for pipe in pipesToAbort {
            try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
        }

        lock.lock()
        for addr in epAddrs {
            endpointTypes.removeValue(forKey: addr)
            endpointMaxPacketSizes.removeValue(forKey: addr)
            endpointIntervals.removeValue(forKey: addr)
        }
        endpointsByInterface.removeValue(forKey: interfaceNumber)
        lock.unlock()

        for attempt in 0..<2 {
            do {
                try Self.runObjCGuarded {
                    try intf.selectAlternateSetting(Int(alternateSetting))
                }
                return true
            } catch {
                let code = Int32(truncatingIfNeeded: (error as NSError).code)
                if attempt == 0 && USBTransferResult.isTransientControlBusy(code) {
                    Thread.sleep(forTimeInterval: 0.015)
                    continue
                }
                throw error
            }
        }
        return false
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
        // Standard SET_ADDRESS is host-virtualized on USB/IP; acknowledge locally without touching physical bus.
        if bmRequestType == 0x00 && bRequest == 0x05 {
            guard wValue <= 127 && wIndex == 0 && maxLength == 0 else { return .fail(-32) }
            return .ok(Data(), actualLength: 0)
        }
        // Standard SET_CONFIGURATION reconfigures captured device and reopens interface nubs.
        if bmRequestType == 0x00 && bRequest == 0x09 {
            guard wIndex == 0 && maxLength == 0 && wValue <= 255 else { return .fail(-32) }
            controlLock.lock()
            defer { controlLock.unlock() }
            do {
                try reconfigureDevice(configuration: UInt8(wValue))
                return .ok(Data(), actualLength: 0)
            } catch {
                let nsErr = error as NSError
                if nsErr.domain == "IOUSBHostSession" && nsErr.code < 0 {
                    return .fail(Int32(nsErr.code))
                }
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: nsErr.code)))
            }
        }
        // Standard SET_INTERFACE selects alternate setting and refreshes pipes for that interface.
        if bmRequestType == 0x01 && bRequest == 0x0B {
            guard maxLength == 0 && wIndex <= 255 && wValue <= 255 else { return .fail(-32) }
            controlLock.lock()
            defer { controlLock.unlock() }
            do {
                let ok = try selectAlternateInterface(interfaceNumber: UInt8(wIndex), alternateSetting: UInt8(wValue))
                return ok ? .ok(Data(), actualLength: 0) : .fail(-32)
            } catch {
                return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
            }
        }
        // Standard CLEAR_FEATURE(ENDPOINT_HALT) must never be issued on EP0; for non-zero endpoints clear host pipe halt state.
        if bmRequestType == 0x02 && bRequest == 0x01 && wValue == 0x0000 {
            let epAddr = UInt8(wIndex & 0xFF)
            if USBTransferResult.shouldSkipClearHalt(endpointAddress: epAddr) {
                return .ok(Data(), actualLength: 0)
            }
            if let pipe = resolvePipe(endpointAddress: epAddr) {
                pauseCoordinator.pauseEndpoint(epAddr)
                defer { pauseCoordinator.resumeEndpoint(epAddr) }
                do {
                    try Self.runObjCGuarded { try pipe.clearStall() }
                    return .ok(Data(), actualLength: 0)
                } catch {
                    return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
                }
            }
        }
        controlLock.lock()
        defer { controlLock.unlock() }
        let clampedLength = min(max(0, maxLength), 4096)
        let request = IOUSBDeviceRequest(
            bmRequestType: bmRequestType,
            bRequest: bRequest,
            wValue: wValue,
            wIndex: wIndex,
            wLength: UInt16(clampedLength)
        )
        var bytesTransferred = 0
        if (bmRequestType & 0x80) != 0 {
            let buffer: NSMutableData? = clampedLength > 0 ? NSMutableData(length: clampedLength) : nil
            if clampedLength > 0 && buffer == nil { return .fail(-12) }   // ENOMEM
            for attempt in 0..<2 {
                bytesTransferred = 0
                do {
                    try Self.runObjCGuarded {
                        try dev.__send(request, data: buffer, bytesTransferred: &bytesTransferred, completionTimeout: 5.0)
                    }
                    if let buffer {
                        return .ok(Data(bytes: buffer.bytes, count: max(0, min(bytesTransferred, buffer.length))))
                    }
                    return .ok(Data(), actualLength: 0)
                } catch {
                    let code = Int32(truncatingIfNeeded: (error as NSError).code)
                    if attempt == 0 && USBTransferResult.isTransientControlBusy(code) {
                        Thread.sleep(forTimeInterval: 0.015)
                        continue
                    }
                    if let buffer, USBTransferResult.isAcceptableShortTransfer(ioStatus: code, bytesTransferred: bytesTransferred, shortNotOk: false) {
                        return .ok(Data(bytes: buffer.bytes, count: max(0, min(bytesTransferred, buffer.length))))
                    }
                    return .fail(Self.linuxErrno(code))
                }
            }
            return .fail(-16)
        } else {
            let outBuf: NSMutableData? = (clampedLength > 0 ? data.flatMap { $0.isEmpty ? nil : NSMutableData(data: $0) } : nil)
            for attempt in 0..<2 {
                bytesTransferred = 0
                do {
                    try Self.runObjCGuarded {
                        try dev.__send(request, data: outBuf, bytesTransferred: &bytesTransferred, completionTimeout: 5.0)
                    }
                    return .ok(Data(), actualLength: UInt32(max(0, bytesTransferred)))
                } catch {
                    let code = Int32(truncatingIfNeeded: (error as NSError).code)
                    if attempt == 0 && USBTransferResult.isTransientControlBusy(code) {
                        Thread.sleep(forTimeInterval: 0.015)
                        continue
                    }
                    if USBTransferResult.isBenignHidControlStall(bmRequestType: bmRequestType, bRequest: bRequest, ioStatus: code) {
                        return .ok(Data(), actualLength: UInt32(clampedLength))
                    }
                    return .fail(Self.linuxErrno(code))
                }
            }
            return .fail(-16)
        }
    }

    private func isAborted(_ shouldAbort: (() -> Bool)?) -> Bool {
        lock.lock()
        let closed = isClosed
        lock.unlock()
        return closed || (shouldAbort?() == true)
    }

    private func resolvePipe(endpointAddress: UInt8) -> IOUSBHostPipe? {
        lock.lock()
        defer { lock.unlock() }
        if isClosed {
            return nil
        }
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
        bulkOrInterruptTransfer(endpoint: endpoint, direction: direction, data: data, maxLength: maxLength, transferFlags: 0, shouldAbort: nil)
    }

    public func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult {
        bulkOrInterruptTransfer(endpoint: endpoint, direction: direction, data: data, maxLength: maxLength, transferFlags: 0, shouldAbort: shouldAbort)
    }

    public func bulkOrInterruptTransfer(
        endpoint: UInt8,
        direction: UInt32,
        data: Data?,
        maxLength: Int,
        transferFlags: UInt32,
        shouldAbort: (() -> Bool)?
    ) -> USBTransferResult {
        let epAddr: UInt8 = direction == 1 ? (endpoint | 0x80) : (endpoint & 0x7F)
        guard pauseCoordinator.waitIfPaused(epAddr, timeout: 2.0, shouldAbort: { self.isAborted(shouldAbort) }) else {
            return .fail(-104)   // ECONNRESET
        }
        for attempt in 0..<2 {
            guard let pipe = resolvePipe(endpointAddress: epAddr) else {
                return .fail(-19)   // ENODEV: no such pipe
            }
            if direction == 1 {
                guard let buf = NSMutableData(length: max(1, maxLength)) else { return .fail(-12) }
                let sem = DispatchSemaphore(value: 0)
                var ioStatus: IOReturn = kIOReturnError
                var transferred: Int = 0
                do {
                    // completionTimeout: 0 keeps idle interrupt/bulk IN URBs pending until data arrives or abort() is called.
                    try Self.runObjCGuarded {
                        try pipe.enqueueIORequest(with: buf, completionTimeout: 0) { status, bytes in
                            ioStatus = status
                            transferred = bytes
                            sem.signal()
                        }
                    }
                    while sem.wait(timeout: .now() + 0.25) == .timedOut {
                        if isAborted(shouldAbort) {
                            try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
                            _ = sem.wait(timeout: .now() + 1.0)
                            return .fail(-104)   // ECONNRESET
                        }
                    }
                    let shortNotOk = (transferFlags & USBTransferResult.urbShortNotOkFlag) != 0
                    if ioStatus == kIOReturnSuccess || UInt32(bitPattern: ioStatus) == USBTransferResult.ioReturnUnderrun {
                        let payload = Data(bytes: buf.bytes, count: max(0, min(transferred, buf.length)))
                        if shortNotOk && payload.count < maxLength {
                            return USBTransferResult(data: payload, error: -121, actualLength: UInt32(payload.count))
                        }
                        if ioStatus == kIOReturnSuccess ||
                            USBTransferResult.isAcceptableShortTransfer(ioStatus: ioStatus, bytesTransferred: transferred, shortNotOk: false) {
                            return .ok(payload)
                        }
                    }
                    if USBTransferResult.shouldRetryAfterInterfacePause(
                        ioStatus: ioStatus,
                        wasPaused: pauseCoordinator.isEndpointPaused(epAddr),
                        shouldAbort: isAborted(shouldAbort),
                        attempt: attempt
                    ) {
                        guard pauseCoordinator.waitIfPaused(epAddr, timeout: 2.0, shouldAbort: { self.isAborted(shouldAbort) }) else {
                            return .fail(-104)
                        }
                        continue
                    }
                    return .fail(Self.linuxErrno(ioStatus))
                } catch {
                    return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
                }
            } else {
                let outData = data ?? Data()
                // Apple IOUSBHostPipe uses nil NSMutableData for Zero-Length Packets (ZLP).
                let buf: NSMutableData? = outData.isEmpty ? nil : NSMutableData(data: outData)
                let sem = DispatchSemaphore(value: 0)
                var ioStatus: IOReturn = kIOReturnError
                var transferred: Int = 0
                do {
                    try Self.runObjCGuarded {
                        try pipe.enqueueIORequest(with: buf, completionTimeout: 0) { status, bytes in
                            ioStatus = status
                            transferred = bytes
                            sem.signal()
                        }
                    }
                    let deadline = DispatchTime.now() + USBTransferResult.slowOutDrainTimeoutSeconds
                    while sem.wait(timeout: .now() + 0.25) == .timedOut {
                        if isAborted(shouldAbort) {
                            try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
                            _ = sem.wait(timeout: .now() + 1.0)
                            return .fail(-104)   // ECONNRESET
                        }
                        if DispatchTime.now() >= deadline {
                            try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
                            _ = sem.wait(timeout: .now() + 1.0)
                            return .fail(-110)   // ETIMEDOUT
                        }
                    }
                    guard ioStatus == kIOReturnSuccess else {
                        if USBTransferResult.shouldRetryAfterInterfacePause(
                            ioStatus: ioStatus,
                            wasPaused: pauseCoordinator.isEndpointPaused(epAddr),
                            shouldAbort: isAborted(shouldAbort),
                            attempt: attempt
                        ) {
                            guard pauseCoordinator.waitIfPaused(epAddr, timeout: 2.0, shouldAbort: { self.isAborted(shouldAbort) }) else {
                                return .fail(-104)
                            }
                            continue
                        }
                        return .fail(Self.linuxErrno(ioStatus))
                    }
                    lock.lock()
                    let epType = endpointTypes[epAddr]
                    let epMps = endpointMaxPacketSizes[epAddr]
                    lock.unlock()
                    if USBTransferResult.shouldFollowWithZeroLengthPacket(
                        direction: direction,
                        transferFlags: transferFlags,
                        endpointType: epType,
                        maxPacketSize: epMps,
                        bytesTransferred: transferred
                    ) {
                        let zlpSem = DispatchSemaphore(value: 0)
                        var zlpStatus: IOReturn = kIOReturnError
                        try Self.runObjCGuarded {
                            try pipe.enqueueIORequest(with: nil, completionTimeout: 0) { status, _ in
                                zlpStatus = status
                                zlpSem.signal()
                            }
                        }
                        while zlpSem.wait(timeout: .now() + 0.25) == .timedOut {
                            if isAborted(shouldAbort) {
                                try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
                                _ = zlpSem.wait(timeout: .now() + 1.0)
                                return .fail(-104)
                            }
                            if DispatchTime.now() >= deadline {
                                try? Self.runObjCGuarded { try pipe.__abort(with: .synchronous) }
                                _ = zlpSem.wait(timeout: .now() + 1.0)
                                return .fail(-110)
                            }
                        }
                        if zlpStatus != kIOReturnSuccess {
                            return .fail(Self.linuxErrno(zlpStatus))
                        }
                    }
                    return .ok(Data(), actualLength: UInt32(max(0, transferred)))
                } catch {
                    return .fail(Self.linuxErrno(Int32(truncatingIfNeeded: (error as NSError).code)))
                }
            }
        }
        return .fail(-104)
    }

    public func abortEndpoint(endpoint: UInt8, direction: UInt32) {
        let epAddr: UInt8 = direction == 1 ? (endpoint | 0x80) : (endpoint & 0x7F)
        lock.lock()
        let pipe = pipes[epAddr]
        lock.unlock()
        if let pipe = pipe {
            try? Self.runObjCGuarded { try pipe.__abort(with: .asynchronous) }
        }
    }

    public func abortAll() {
        lock.lock()
        isClosed = true
        let activePipes = Array(pipes.values)
        lock.unlock()
        for pipe in activePipes {
            try? Self.runObjCGuarded { try pipe.__abort(with: .asynchronous) }
        }
    }

    public func close() {
        abortAll()
        lock.lock()
        // IOUSBHostPipe is a Swift-managed IOUSBHostObject: dropping the reference releases
        // it and its dealloc calls destroy() (IOUSBHostObject.h: "is free'd destroy will be
        // called automatically"). No explicit destroy() is exposed on the pipe binding.
        pipes.removeAll()
        for intf in interfaces {
            try? Self.runObjCGuarded { intf.destroy() }
        }
        interfaces.removeAll()
        interfaceByNumber.removeAll()
        endpointsByInterface.removeAll()
        endpointTypes.removeAll()
        endpointMaxPacketSizes.removeAll()
        endpointIntervals.removeAll()
        onDeviceRemoved = nil
        lock.unlock()
        if let dev = device {
            try? Self.runObjCGuarded { dev.destroy() }
        }
    }
}
#endif
