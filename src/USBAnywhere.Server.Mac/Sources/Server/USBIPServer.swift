// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server for macOS - POSIX TCP Server (Port 3240)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

import Foundation

#if canImport(Darwin)
import Darwin
#elseif canImport(Glibc)
import Glibc
#endif

// The real user-space transport only exists where IOUSBHost is available;
// everywhere else `makeTransport` returns nil and the synthetic path is used.
#if canImport(IOUSBHost)
import IOKit
#endif

public final class USBIPServer {
    private let port: UInt16
    private let bindAddress: String
    private var serverSocket: Int32 = -1
    private let stateLock = NSLock()
    private var _isRunning: Bool = false
    private var isRunning: Bool {
        get {
            stateLock.lock()
            defer { stateLock.unlock() }
            return _isRunning
        }
        set {
            stateLock.lock()
            defer { stateLock.unlock() }
            _isRunning = newValue
        }
    }
    private let dispatchQueue = DispatchQueue(label: "com.usbanywhere.server.mac", attributes: .concurrent)
    private let activeSessions = ActiveSessionRegistry()
    public var onLog: ((String) -> Void)?
    
    public init(port: UInt16 = USBIPConstants.defaultPort, bindAddress: String = "0.0.0.0") {
        self.port = port
        self.bindAddress = bindAddress
    }
    
    private func emitLog(_ msg: String) {
        print(msg)
        onLog?(msg)
    }
    
    public func start() throws {
        serverSocket = socket(AF_INET, SOCK_STREAM, 0)
        guard serverSocket >= 0 else {
            throw NSError(domain: "USBIPServer", code: Int(errno), userInfo: [NSLocalizedDescriptionKey: "Failed to create socket"])
        }
        
        var yes: Int32 = 1
        setsockopt(serverSocket, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        
        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        var parsedAddr = in_addr()
        if inet_pton(AF_INET, bindAddress, &parsedAddr) == 1 {
            addr.sin_addr = parsedAddr
        } else {
            addr.sin_addr.s_addr = in_addr_t(0)
        }
        
        let bindResult = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                bind(serverSocket, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        
        guard bindResult == 0 else {
            close(serverSocket)
            serverSocket = -1
            throw NSError(domain: "USBIPServer", code: Int(errno), userInfo: [NSLocalizedDescriptionKey: "Failed to bind to port \(port) (port already in use)"])
        }
        
        guard listen(serverSocket, 10) == 0 else {
            close(serverSocket)
            serverSocket = -1
            throw NSError(domain: "USBIPServer", code: Int(errno), userInfo: [NSLocalizedDescriptionKey: "Failed to listen on socket"])
        }
        
        isRunning = true

        // Ensure Dynamic Control API (TCP 3241), UDP Discovery (UDP 3241), and Bonjour mDNS are active
        ControlServer.shared.start()
        DiscoveryResponder.shared.start()
        BonjourPublisher.shared.start(
            port: Int(port),
            hasAudioDevice: IOKitDeviceManager.shared.enumerateDevices().contains {
                $0.bDeviceClass == 0x01 || $0.interfaces.contains(where: { $0.interfaceClass == 0x01 })
            }
        )

        emitLog("🌐 USBAnywhere Server (macOS v3.7.1) listening on 0.0.0.0:\(port)")
        emitLog("⚡ Dynamic Control API & Discovery active on TCP/UDP port 3241")
        
        while isRunning {
            var clientAddr = sockaddr_in()
            var clientLen = socklen_t(MemoryLayout<sockaddr_in>.size)
            let clientFd = withUnsafeMutablePointer(to: &clientAddr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    accept(serverSocket, $0, &clientLen)
                }
            }
            
            guard clientFd >= 0 else {
                if !isRunning { break }
                continue
            }
            
            #if canImport(Darwin)
            var noSigPipe: Int32 = 1
            setsockopt(clientFd, SOL_SOCKET, SO_NOSIGPIPE, &noSigPipe, socklen_t(MemoryLayout<Int32>.size))
            #endif
            var tcpNoDelay: Int32 = 1
            setsockopt(clientFd, Int32(IPPROTO_TCP), TCP_NODELAY, &tcpNoDelay, socklen_t(MemoryLayout<Int32>.size))
            var rcvTimeout = timeval(tv_sec: 30, tv_usec: 0)
            setsockopt(clientFd, SOL_SOCKET, SO_RCVTIMEO, &rcvTimeout, socklen_t(MemoryLayout<timeval>.size))
            // A USB/IP client that stops reading must not park a worker in send() forever.
            var sndTimeout = timeval(tv_sec: 10, tv_usec: 0)
            setsockopt(clientFd, SOL_SOCKET, SO_SNDTIMEO, &sndTimeout, socklen_t(MemoryLayout<timeval>.size))
            // An idle-but-alive USB/IP client only sends TCP keepalive probes, so silence at
            // recv() is not a dead peer. Kernel keepalive probes release captured hardware in ~35s.
            var keepAlive: Int32 = 1
            setsockopt(clientFd, SOL_SOCKET, SO_KEEPALIVE, &keepAlive, socklen_t(MemoryLayout<Int32>.size))
            #if canImport(Darwin)
            var keepIdle: Int32 = 20
            var keepInterval: Int32 = 5
            var keepCount: Int32 = 3
            setsockopt(clientFd, IPPROTO_TCP, TCP_KEEPALIVE, &keepIdle, socklen_t(MemoryLayout<Int32>.size))
            setsockopt(clientFd, IPPROTO_TCP, TCP_KEEPINTVL, &keepInterval, socklen_t(MemoryLayout<Int32>.size))
            setsockopt(clientFd, IPPROTO_TCP, TCP_KEEPCNT, &keepCount, socklen_t(MemoryLayout<Int32>.size))
            #endif
            
            let clientIP = String(cString: inet_ntoa(clientAddr.sin_addr))
            guard ControlServer.isClientIPAllowed(clientIP) else {
                emitLog("🛡️ Rejected TCP 3240 connection from \(clientIP) (not in allowlist)")
                close(clientFd)
                continue
            }
            emitLog("📡 Client connected from \(clientIP)")
            
            dispatchQueue.async {
                self.handleClient(fd: clientFd, clientIP: clientIP)
            }
        }
    }
    
    public func stop() {
        isRunning = false
        ControlServer.shared.stop()
        DiscoveryResponder.shared.stop()
        BonjourPublisher.shared.stop()
        if serverSocket >= 0 {
            close(serverSocket)
            serverSocket = -1
        }
    }
    
    private func handleClient(fd: Int32, clientIP: String) {
        defer {
            close(fd)
            emitLog("🔌 Client disconnected: \(clientIP)")
        }
        
        // 1. Management Handshake Loop
        while isRunning {
            guard let headerData = readExact(fd: fd, count: 4, retryOnTimeout: false) else { return }
            let buf = ByteBuffer(data: headerData)
            guard let version = buf.readUInt16(),
                  let command = buf.readUInt16() else { return }
            
            if command == USBIPConstants.opReqDevlist {
                handleDevlist(fd: fd, version: version)
            } else if command == USBIPConstants.opReqImport {
                let success = handleImport(fd: fd, version: version)
                if success {
                    // Transitioned and completed URB streaming loop for the imported device
                    return
                }
            } else {
                emitLog("⚠️ Unknown management command opcode: \(String(format: "0x%04X", command))")
                return
            }
        }
    }
    
    private func handleDevlist(fd: Int32, version: UInt16) {
        // Read remaining 4 bytes status of OP_REQ_DEVLIST header
        guard readExact(fd: fd, count: 4, retryOnTimeout: false) != nil else { return }
        
        let allDevices = IOKitDeviceManager.shared.enumerateDevices()
        let exportedDevices = allDevices.filter { $0.isBound }
        
        emitLog("📋 Sending device list: \(exportedDevices.count) exported devices")
        let replyData = USBIPPackets.encodeDevlistReply(devices: exportedDevices)
        _ = writeExact(fd: fd, data: replyData)
    }
    
    private func handleImport(fd: Int32, version: UInt16) -> Bool {
        // Read 4 bytes status + 32 bytes busid
        guard let payload = readExact(fd: fd, count: 4 + USBIPConstants.maxBusIdLength, retryOnTimeout: false) else { return false }
        let buf = ByteBuffer(data: payload)
        _ = buf.readUInt32() // status
        guard let requestedBusId = buf.readFixedString(length: USBIPConstants.maxBusIdLength) else { return false }
        
        // Check policy and allow on-demand bind if not yet bound
        let policyCheck = IOKitDeviceManager.shared.isDeviceExportAllowed(busId: requestedBusId)
        guard policyCheck.allowed else {
            emitLog("🛡️ Export blocked by policy for '\(requestedBusId)': \(policyCheck.reason)")
            let errReply = USBIPPackets.encodeImportReply(device: nil, status: USBIPConstants.statusError)
            _ = writeExact(fd: fd, data: errReply)
            return false
        }

        if !IOKitDeviceManager.shared.isBound(busId: requestedBusId) {
            _ = IOKitDeviceManager.shared.bindDevice(busId: requestedBusId, dynamic: true)
        }

        let allDevices = IOKitDeviceManager.shared.enumerateDevices()
        guard let targetDev = allDevices.first(where: { $0.busId == requestedBusId && $0.isBound }) else {
            emitLog("❌ Requested busid '\(requestedBusId)' not found.")
            let errReply = USBIPPackets.encodeImportReply(device: nil, status: USBIPConstants.statusError)
            _ = writeExact(fd: fd, data: errReply)
            return false
        }

        let socketGuard = SocketLifecycleGuard(fd: fd)
        if activeSessions.registerOrTakeover(busId: targetDev.busId, guardObj: socketGuard) {
            emitLog("🔄 [Takeover] Replaced stale session for [\(targetDev.busId)]")
            Thread.sleep(forTimeInterval: 0.15)
        }

        // Capture real IOUSBHost transport BEFORE replying OP_REP_IMPORT OK, so failed captures
        // never silently fall back to synthetic replies on live macOS hardware.
        let transport: USBDeviceTransport?
        #if canImport(IOUSBHost)
        guard let capturedTransport = makeTransport(for: targetDev) else {
            activeSessions.release(busId: targetDev.busId, guardObj: socketGuard)
            emitLog("❌ Rejecting import for [\(targetDev.busId)]: IOUSBHost capture failed (\(IOUSBHostSession.lastInitError ?? "no IORegistry match"))")
            if !AutoBindManager.shared.isAutoBound(vidPid: targetDev.vidPidString) {
                _ = IOKitDeviceManager.shared.unbindDevice(busId: targetDev.busId)
            }
            let errReply = USBIPPackets.encodeImportReply(device: nil, status: USBIPConstants.statusError)
            _ = writeExact(fd: fd, data: errReply)
            return false
        }
        transport = capturedTransport
        #else
        transport = nil
        #endif
        
        emitLog("🔗 Attaching device [\(targetDev.busId)] \(targetDev.displayName)...")
        targetDev.isClaimed = true
        IOKitDeviceManager.shared.setClaimed(busId: targetDev.busId, claimed: true)

        let okReply = USBIPPackets.encodeImportReply(device: targetDev, status: USBIPConstants.statusOk)
        guard writeExact(fd: fd, data: okReply) else {
            activeSessions.release(busId: targetDev.busId, guardObj: socketGuard)
            transport?.close()
            targetDev.isClaimed = false
            IOKitDeviceManager.shared.setClaimed(busId: targetDev.busId, claimed: false)
            if !AutoBindManager.shared.isAutoBound(vidPid: targetDev.vidPidString) {
                _ = IOKitDeviceManager.shared.unbindDevice(busId: targetDev.busId)
            }
            return false
        }
        
        // Enter URB processing loop until client disconnects
        enterURBLoop(fd: fd, device: targetDev, transport: transport, socketGuard: socketGuard)
        activeSessions.release(busId: targetDev.busId, guardObj: socketGuard)

        // Client disconnected: release claimed status and trigger Dynamic Auto-Unbind (Zero-Host-Lockout)
        targetDev.isClaimed = false
        IOKitDeviceManager.shared.setClaimed(busId: targetDev.busId, claimed: false)

        if !AutoBindManager.shared.isAutoBound(vidPid: targetDev.vidPidString) {
            _ = IOKitDeviceManager.shared.unbindDevice(busId: targetDev.busId)
            emitLog("🔄 [Auto-Unbind] Released [\(targetDev.busId)] back to local macOS host")
        }
        return true
    }
    
    private func enterURBLoop(fd: Int32, device: USBDeviceInfo, transport: USBDeviceTransport?, socketGuard: SocketLifecycleGuard) {
        transport?.onDeviceRemoved = { [weak socketGuard] in
            socketGuard?.interrupt()
        }
        defer {
            socketGuard.markClosed()
            transport?.onDeviceRemoved = nil
            transport?.close()
        }

        let handler = URBHandler(device: device, transport: transport)

        // Transfers run on per-endpoint serial queues so FIFO order is preserved within each
        // endpoint+direction while still keeping CMD_UNLINK and independent endpoints responsive.
        let endpointQueues = EndpointQueuePool(labelPrefix: "com.usbanywhere.urb")
        let group = DispatchGroup()
        let writeLock = NSLock()
        let cancelRegistry = CancelRegistry()
        let maxPendingURBs = 128
        let maxPendingPerEndpoint = 32
        let maxPendingBytes = 8 * 1024 * 1024
        let replyWriter = BoundedReplyWriter(
            maxQueued: 256,
            enqueueTimeout: 5.0,
            writeHandler: { self.writeExact(fd: fd, data: $0) },
            onFailure: { socketGuard.interrupt() }
        )

        func sendUnlinkReply(
            seqnum: UInt32,
            devid: UInt32,
            direction: UInt32,
            ep: UInt32,
            unlinkSeqnum: UInt32
        ) -> (written: Bool, target: (ep: UInt8, direction: UInt32)?) {
            writeLock.lock()
            defer { writeLock.unlock() }
            let target = cancelRegistry.cancel(unlinkSeqnum)
            let retBuf = ByteBuffer()
            retBuf.writeUInt32(USBIPConstants.retUnlink)
            retBuf.writeUInt32(seqnum)
            retBuf.writeUInt32(devid)
            retBuf.writeUInt32(direction)
            retBuf.writeUInt32(ep)
            // USB/IP spec: -ECONNRESET (-104) when the URB was cancelled while in flight, 0 if already completed.
            retBuf.writeInt32(target != nil ? -104 : 0)
            retBuf.writeData(Data(repeating: 0, count: 24))
            return (replyWriter.enqueue(retBuf.rawData), target)
        }

        /// Writes a reply unless CMD_UNLINK for `seqnum` already arrived. The cancel check and
        /// the enqueue share one critical section, so an unlink can never slip in between
        /// "not cancelled" and the bytes entering the bounded writer queue.
        func reply(_ data: Data, seqnum: UInt32) -> Bool {
            writeLock.lock()
            defer { writeLock.unlock() }
            if cancelRegistry.complete(seqnum) {
                emitLog("⏹️ Dropped RET_SUBMIT for unlinked seq=\(seqnum)")
                return true
            }
            return replyWriter.enqueue(data)
        }

        emitLog("⚡ Active URB streaming session started for [\(device.busId)]")
        
        while isRunning {
            // Read USBIP Command Header (48 bytes)
            guard let headerData = readExact(fd: fd, count: 48) else { break }
            let buf = ByteBuffer(data: headerData)
            guard let cmdType = buf.readUInt32() else { break }
            
            if cmdType == USBIPConstants.cmdSubmit {
                guard let cmd = USBIPPackets.CmdSubmit.decode(from: buf) else { break }
                guard USBIPPackets.CmdSubmit.isValidBounds(
                    transferBufferLength: cmd.transferBufferLength,
                    direction: cmd.direction,
                    numberOfPackets: cmd.numberOfPackets
                ) else { break }
                
                // If OUT transfer, read payload buffer
                var fullCmd = cmd
                if cmd.direction == USBIPConstants.dirOut && cmd.transferBufferLength > 0 && cmd.transferBuffer.isEmpty {
                    guard let outData = readExact(fd: fd, count: Int(cmd.transferBufferLength)) else { break }
                    fullCmd = USBIPPackets.CmdSubmit(
                        seqnum: cmd.seqnum, devid: cmd.devid, direction: cmd.direction,
                        ep: cmd.ep, transferFlags: cmd.transferFlags,
                        transferBufferLength: cmd.transferBufferLength,
                        startFrame: cmd.startFrame, numberOfPackets: cmd.numberOfPackets,
                        interval: cmd.interval, setup: cmd.setup, transferBuffer: outData
                    )
                }

                // Consume trailing ISO packet descriptors so the stream stays synchronized.
                if cmd.numberOfPackets > 0 && cmd.numberOfPackets <= 1024 {
                    guard readExact(fd: fd, count: Int(cmd.numberOfPackets) * 16) != nil else { break }
                }

                let epByte = UInt8(fullCmd.ep & 0xFF)
                if cancelRegistry.inFlightCount >= maxPendingURBs ||
                    cancelRegistry.inFlightCount(ep: epByte, direction: fullCmd.direction) >= maxPendingPerEndpoint ||
                    cancelRegistry.inFlightBytes + Int(fullCmd.transferBufferLength) > maxPendingBytes {
                    let eagainReply = USBIPPackets.encodeRetSubmit(
                        seqnum: fullCmd.seqnum, devid: fullCmd.devid, direction: fullCmd.direction,
                        ep: fullCmd.ep, status: -11, actualLength: 0
                    )
                    writeLock.lock()
                    let ok = replyWriter.enqueue(eagainReply)
                    writeLock.unlock()
                    if !ok { break }
                    continue
                }
                
                // Registered here (reader thread, before dispatch) so a CMD_UNLINK that
                // arrives while the transfer is queued is still matched.
                guard cancelRegistry.register(
                    fullCmd.seqnum,
                    ep: epByte,
                    direction: fullCmd.direction,
                    byteCost: Int(fullCmd.transferBufferLength)
                ) else {
                    let dupReply = USBIPPackets.encodeRetSubmit(
                        seqnum: fullCmd.seqnum, devid: fullCmd.devid, direction: fullCmd.direction,
                        ep: fullCmd.ep, status: -32, actualLength: 0
                    )
                    writeLock.lock()
                    let ok = replyWriter.enqueue(dupReply)
                    writeLock.unlock()
                    if !ok { break }
                    continue
                }
                let pipeQueue = endpointQueues.queue(ep: fullCmd.ep, direction: fullCmd.direction)
                group.enter()
                pipeQueue.async {
                    defer { group.leave() }
                    if cancelRegistry.consumeIfCancelled(fullCmd.seqnum) {
                        self.emitLog("⏹️ Skipped unlinked queued URB seq=\(fullCmd.seqnum)")
                        return
                    }
                    let retPacket = handler.handleSubmit(cmd: fullCmd) {
                        cancelRegistry.isCancelled(fullCmd.seqnum) || !self.isRunning
                    }
                    if !reply(retPacket, seqnum: fullCmd.seqnum) {
                        socketGuard.interrupt()
                    } else if transport != nil, Self.retSubmitStatus(from: retPacket) == -19 {
                        socketGuard.interrupt()
                    }
                }
                
            } else if cmdType == USBIPConstants.cmdUnlink {
                guard let seqnum = buf.readUInt32(),
                      let devid = buf.readUInt32(),
                      let direction = buf.readUInt32(),
                      let ep = buf.readUInt32(),
                      let unlinkSeqnum = buf.readUInt32() else { break }
                let res = sendUnlinkReply(seqnum: seqnum, devid: devid, direction: direction, ep: ep, unlinkSeqnum: unlinkSeqnum)
                if !res.written { break }
                if let target = res.target, target.ep != 0 {
                    transport?.abortEndpoint(endpoint: target.ep, direction: target.direction)
                }
            } else {
                emitLog("⚠️ Unknown URB command: \(cmdType)")
                break
            }
        }
        
        // Abort any pending IN/OUT IOUSBHost requests first so workers drain promptly.
        transport?.abortAll()
        if group.wait(timeout: .now() + 5) == .timedOut {
            emitLog("⚠️ In-flight URB drain timed out; shutting the socket down to release workers")
            socketGuard.interrupt()
            _ = group.wait(timeout: .now() + 5)
        }
        cancelRegistry.clear()
        replyWriter.close()
        emitLog("🛑 URB streaming session ended for [\(device.busId)]")
    }
    
    /// Builds the real IOUSBHost transport for `device`, or nil to keep synthetic replies.
    /// A capture failure is never fatal: the session falls back to the synthetic path and
    /// the reason is logged with its IOKit error code.
    private func makeTransport(for device: USBDeviceInfo) -> USBDeviceTransport? {
        #if canImport(IOUSBHost)
        guard let entry = IOKitDeviceManager.shared.ioServices(for: device.busId) else {
            emitLog("⚠️ [transport] No IORegistry entry for [\(device.busId)]; using synthetic URB replies")
            return nil
        }
        // `ioServices` hands over retained references; the session keeps its own.
        defer {
            IOObjectRelease(entry.device)
            entry.interfaces.forEach { IOObjectRelease($0) }
        }
        guard let session = IOUSBHostSession(ioService: entry.device,
                                             interfaceServices: entry.interfaces,
                                             label: "[\(device.busId)]") else {
            emitLog("⚠️ [transport] deviceCapture failed for [\(device.busId)]: \(IOUSBHostSession.lastInitError ?? "unknown error"); using synthetic URB replies")
            return nil
        }
        emitLog("✅ [transport] IOUSBHost deviceCapture attached for [\(device.busId)] (\(entry.interfaces.count) interface(s))")
        return session
        #else
        return nil
        #endif
    }

    static func isValidIsoPacketCount(_ count: UInt32) -> Bool {
        count == 0 || count == UInt32.max || count <= 1024
    }

    static func retSubmitStatus(from retPacket: Data) -> Int32? {
        guard retPacket.count >= 24 else { return nil }
        let raw = (UInt32(retPacket[20]) << 24)
            | (UInt32(retPacket[21]) << 16)
            | (UInt32(retPacket[22]) << 8)
            | UInt32(retPacket[23])
        return Int32(bitPattern: raw)
    }

    private func readExact(fd: Int32, count: Int, retryOnTimeout: Bool = true) -> Data? {
        guard count >= 0 else { return nil }
        if count == 0 { return Data() }
        var data = Data(count: count)
        var totalRead = 0
        
        while totalRead < count {
            let bytesRead = data.withUnsafeMutableBytes { ptr -> Int in
                guard let base = ptr.baseAddress else { return -1 }
                return recv(fd, base.advanced(by: totalRead), count - totalRead, 0)
            }
            if bytesRead < 0 && errno == EINTR {
                if !isRunning { return nil }
                continue
            }
            if bytesRead < 0 && (errno == EAGAIN || errno == EWOULDBLOCK) {
                if !retryOnTimeout || !isRunning { return nil }
                continue
            }
            if bytesRead <= 0 {
                return nil
            }
            totalRead += bytesRead
        }
        return data
    }
    
    private func writeExact(fd: Int32, data: Data, timeoutMs: UInt64 = 10_000) -> Bool {
        var totalWritten = 0
        let count = data.count
        let deadlineNs = DispatchTime.now().uptimeNanoseconds &+ (timeoutMs * 1_000_000)
        
        while totalWritten < count {
            let nowNs = DispatchTime.now().uptimeNanoseconds
            if nowNs >= deadlineNs {
                return false
            }
            let remainingMs = Int32(min((deadlineNs - nowNs) / 1_000_000 + 1, 1000))
            var pfd = pollfd(fd: fd, events: Int16(POLLOUT), revents: 0)
            let ready = poll(&pfd, 1, remainingMs)
            if ready < 0 {
                if errno == EINTR { continue }
                return false
            }
            if ready == 0 {
                continue
            }
            let bytesWritten = data.withUnsafeBytes { ptr -> Int in
                guard let base = ptr.baseAddress else { return -1 }
                return send(fd, base.advanced(by: totalWritten), count - totalWritten, Int32(MSG_DONTWAIT))
            }
            if bytesWritten < 0 && (errno == EINTR || errno == EAGAIN || errno == EWOULDBLOCK) {
                continue
            }
            if bytesWritten <= 0 {
                return false
            }
            totalWritten += bytesWritten
        }
        return true
    }
}

internal final class SocketLifecycleGuard {
    private let fd: Int32
    private let lock = NSLock()
    private var closed = false
    private(set) var interrupted = false

    init(fd: Int32) {
        self.fd = fd
    }

    func interrupt() {
        lock.lock()
        defer { lock.unlock() }
        interrupted = true
        if !closed && fd >= 0 {
            shutdown(fd, SHUT_RDWR)
        }
    }

    func markClosed() {
        lock.lock()
        closed = true
        lock.unlock()
    }
}

internal final class ActiveSessionRegistry {
    private let lock = NSLock()
    private var active: [String: SocketLifecycleGuard] = [:]

    func registerOrTakeover(busId: String, guardObj: SocketLifecycleGuard) -> Bool {
        lock.lock()
        let prev = active[busId]
        active[busId] = guardObj
        lock.unlock()
        if let prev = prev, prev !== guardObj {
            prev.interrupt()
            return true
        }
        return false
    }

    func release(busId: String, guardObj: SocketLifecycleGuard) {
        lock.lock()
        if let current = active[busId], current === guardObj {
            active.removeValue(forKey: busId)
        }
        lock.unlock()
    }
}

/// Maintains one serial DispatchQueue per (endpoint, direction) so USB/IP URBs on the
/// same pipe execute in strict FIFO order without blocking other endpoints or CMD_UNLINK.
internal final class EndpointQueuePool {
    private let labelPrefix: String
    private let lock = NSLock()
    private var queues: [UInt64: DispatchQueue] = [:]

    init(labelPrefix: String) {
        self.labelPrefix = labelPrefix
    }

    static func pipeKey(ep: UInt32, direction: UInt32) -> UInt64 {
        if ep == 0 { return 0 }
        return (UInt64(ep & 0xFF) << 1) | UInt64(direction == USBIPConstants.dirIn ? 1 : 0)
    }

    func queue(ep: UInt32, direction: UInt32) -> DispatchQueue {
        let key = Self.pipeKey(ep: ep, direction: direction)
        lock.lock()
        defer { lock.unlock() }
        if let existing = queues[key] {
            return existing
        }
        let created = DispatchQueue(label: "\(labelPrefix).ep.\(key)")
        queues[key] = created
        return created
    }
}

/// Tracks CMD_SUBMIT seqnums that were unlinked while their transfer was still in flight,
/// so queued URBs can be skipped before execution and late replies dropped after RET_UNLINK.
internal final class CancelRegistry {
    private let lock = NSLock()
    private var inFlight: [UInt32: (ep: UInt8, direction: UInt32, byteCost: Int)] = [:]
    private var inFlightPerPipe: [UInt64: Int] = [:]
    private var cancelled: Set<UInt32> = []
    private var _inFlightBytes: Int = 0

    var inFlightCount: Int {
        lock.lock()
        defer { lock.unlock() }
        return inFlight.count
    }

    func inFlightCount(ep: UInt8, direction: UInt32) -> Int {
        let key = EndpointQueuePool.pipeKey(ep: UInt32(ep), direction: direction)
        lock.lock()
        defer { lock.unlock() }
        return inFlightPerPipe[key] ?? 0
    }

    var inFlightBytes: Int {
        lock.lock()
        defer { lock.unlock() }
        return _inFlightBytes
    }

    private func decrementPipeCount(ep: UInt8, direction: UInt32) {
        let key = EndpointQueuePool.pipeKey(ep: UInt32(ep), direction: direction)
        if let count = inFlightPerPipe[key] {
            if count <= 1 {
                inFlightPerPipe.removeValue(forKey: key)
            } else {
                inFlightPerPipe[key] = count - 1
            }
        }
    }

    /// Called before a CMD_SUBMIT is dispatched. Returns false if `seqnum` is already in flight.
    @discardableResult
    func register(_ seqnum: UInt32, ep: UInt8 = 0, direction: UInt32 = 0, byteCost: Int = 0) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if inFlight[seqnum] != nil {
            return false
        }
        let safeCost = max(0, byteCost)
        inFlight[seqnum] = (ep, direction, safeCost)
        let key = EndpointQueuePool.pipeKey(ep: UInt32(ep), direction: direction)
        inFlightPerPipe[key, default: 0] += 1
        _inFlightBytes += safeCost
        return true
    }

    /// Called when CMD_UNLINK arrives; only a transfer that is still in flight is marked.
    @discardableResult
    func cancel(_ seqnum: UInt32) -> (ep: UInt8, direction: UInt32)? {
        lock.lock()
        defer { lock.unlock() }
        guard let target = inFlight[seqnum] else { return nil }
        cancelled.insert(seqnum)
        return (target.ep, target.direction)
    }

    func isCancelled(_ seqnum: UInt32) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return cancelled.contains(seqnum)
    }

    /// Called before a queued worker starts executing; consumes and skips if already unlinked.
    func consumeIfCancelled(_ seqnum: UInt32) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        guard cancelled.remove(seqnum) != nil else { return false }
        if let entry = inFlight.removeValue(forKey: seqnum) {
            decrementPipeCount(ep: entry.ep, direction: entry.direction)
            _inFlightBytes = max(0, _inFlightBytes - entry.byteCost)
        }
        return true
    }

    /// Called once the transfer finished: returns true when its reply must be dropped.
    func complete(_ seqnum: UInt32) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if let entry = inFlight.removeValue(forKey: seqnum) {
            decrementPipeCount(ep: entry.ep, direction: entry.direction)
            _inFlightBytes = max(0, _inFlightBytes - entry.byteCost)
        }
        return cancelled.remove(seqnum) != nil
    }

    func clear() {
        lock.lock()
        inFlight.removeAll()
        inFlightPerPipe.removeAll()
        cancelled.removeAll()
        _inFlightBytes = 0
        lock.unlock()
    }
}

/// Decouples socket writes from URB worker threads using a bounded FIFO queue and enqueue timeout,
/// so a slow reader cannot stall per-endpoint processing indefinitely.
internal final class BoundedReplyWriter {
    private let maxQueued: Int
    private let enqueueTimeout: TimeInterval
    private let writeHandler: (Data) -> Bool
    private let onFailure: () -> Void
    private let condition = NSCondition()
    private let workerQueue = DispatchQueue(label: "com.usbanywhere.reply.writer")
    private let doneGroup = DispatchGroup()
    private var queue: [Data] = []
    private var head: Int = 0
    private var closed: Bool = false
    private var failed: Bool = false
    private var started: Bool = false

    init(
        maxQueued: Int = 256,
        enqueueTimeout: TimeInterval = 5.0,
        writeHandler: @escaping (Data) -> Bool,
        onFailure: @escaping () -> Void = {}
    ) {
        self.maxQueued = max(1, maxQueued)
        self.enqueueTimeout = max(0.05, enqueueTimeout)
        self.writeHandler = writeHandler
        self.onFailure = onFailure
        startLocked()
    }

    private func startLocked() {
        started = true
        doneGroup.enter()
        workerQueue.async {
            self.drainLoop()
            self.doneGroup.leave()
        }
    }

    private var queuedCount: Int {
        queue.count - head
    }

    func enqueue(_ data: Data) -> Bool {
        let deadline = Date().addingTimeInterval(enqueueTimeout)
        var invokeFailure = false
        condition.lock()
        while queuedCount >= maxQueued && !closed && !failed {
            if !condition.wait(until: deadline) {
                if queuedCount >= maxQueued && !closed && !failed {
                    failed = true
                    queue.removeAll(keepingCapacity: false)
                    head = 0
                    invokeFailure = true
                    condition.broadcast()
                }
                break
            }
        }
        if closed || failed {
            condition.unlock()
            if invokeFailure {
                onFailure()
            }
            return false
        }
        queue.append(data)
        condition.signal()
        condition.unlock()
        return true
    }

    private func drainLoop() {
        while true {
            condition.lock()
            while queuedCount == 0 && !closed && !failed {
                condition.wait()
            }
            if failed || (closed && queuedCount == 0) {
                queue.removeAll(keepingCapacity: false)
                head = 0
                condition.broadcast()
                condition.unlock()
                return
            }
            let next = queue[head]
            head += 1
            if head >= queue.count {
                queue.removeAll(keepingCapacity: false)
                head = 0
            } else if head >= 64 && head * 2 >= queue.count {
                queue.removeFirst(head)
                head = 0
            }
            condition.signal()
            condition.unlock()

            if !writeHandler(next) {
                condition.lock()
                failed = true
                queue.removeAll(keepingCapacity: false)
                head = 0
                condition.broadcast()
                condition.unlock()
                onFailure()
                return
            }
        }
    }

    func close(waitTimeout: TimeInterval = 2.0) {
        condition.lock()
        let wasStarted = started
        if closed {
            condition.unlock()
            if wasStarted {
                _ = doneGroup.wait(timeout: .now() + waitTimeout)
            }
            return
        }
        closed = true
        condition.broadcast()
        condition.unlock()
        if wasStarted {
            _ = doneGroup.wait(timeout: .now() + waitTimeout)
        }
    }
}
