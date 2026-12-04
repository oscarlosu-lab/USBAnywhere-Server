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
    private var isRunning: Bool = false
    private let dispatchQueue = DispatchQueue(label: "com.usbanywhere.server.mac", attributes: .concurrent)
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
        BonjourPublisher.shared.start(port: Int(port))

        emitLog("🌐 USBAnywhere Server (macOS v3.5.3) listening on 0.0.0.0:\(port)")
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
            var rcvTimeout = timeval(tv_sec: 30, tv_usec: 0)
            setsockopt(clientFd, SOL_SOCKET, SO_RCVTIMEO, &rcvTimeout, socklen_t(MemoryLayout<timeval>.size))
            // A USB/IP client that stops reading must not park a worker in send() forever.
            var sndTimeout = timeval(tv_sec: 10, tv_usec: 0)
            setsockopt(clientFd, SOL_SOCKET, SO_SNDTIMEO, &sndTimeout, socklen_t(MemoryLayout<timeval>.size))
            // B1: an idle-but-alive USB/IP client only sends TCP keepalive probes (1 byte with a
            // repeated seq that the kernel consumes, never recv()), so silence at the socket is
            // NOT evidence of a dead peer and an app-level idle timer would kill healthy
            // sessions. Let the kernel prove liveness: if the peer really is gone, the socket
            // errors out after keepIdle + keepCnt*keepIntvl (~60s) and the deferred
            // transport.close() releases the captured device instead of holding it until reboot.
            var keepAlive: Int32 = 1
            setsockopt(clientFd, SOL_SOCKET, SO_KEEPALIVE, &keepAlive, socklen_t(MemoryLayout<Int32>.size))
            #if canImport(Darwin)
            var keepIdle: Int32 = 30
            var keepInterval: Int32 = 10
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
            guard let headerData = readExact(fd: fd, count: 4) else { return }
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
        _ = readExact(fd: fd, count: 4)
        
        let allDevices = IOKitDeviceManager.shared.enumerateDevices()
        let exportedDevices = allDevices.filter { $0.isBound }
        
        emitLog("📋 Sending device list: \(exportedDevices.count) exported devices")
        let replyData = USBIPPackets.encodeDevlistReply(devices: exportedDevices)
        _ = writeExact(fd: fd, data: replyData)
    }
    
    private func handleImport(fd: Int32, version: UInt16) -> Bool {
        // Read 4 bytes status + 32 bytes busid
        guard let payload = readExact(fd: fd, count: 4 + USBIPConstants.maxBusIdLength) else { return false }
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
        
        emitLog("🔗 Attaching device [\(targetDev.busId)] \(targetDev.displayName)...")
        targetDev.isClaimed = true
        IOKitDeviceManager.shared.setClaimed(busId: targetDev.busId, claimed: true)

        let okReply = USBIPPackets.encodeImportReply(device: targetDev, status: USBIPConstants.statusOk)
        _ = writeExact(fd: fd, data: okReply)
        
        // Enter URB processing loop until client disconnects
        enterURBLoop(fd: fd, device: targetDev)

        // Client disconnected: release claimed status and trigger Dynamic Auto-Unbind (Zero-Host-Lockout)
        targetDev.isClaimed = false
        IOKitDeviceManager.shared.setClaimed(busId: targetDev.busId, claimed: false)

        if !AutoBindManager.shared.isAutoBound(vidPid: targetDev.vidPidString) {
            _ = IOKitDeviceManager.shared.unbindDevice(busId: targetDev.busId)
            emitLog("🔄 [Auto-Unbind] Released [\(targetDev.busId)] back to local macOS host")
        }
        return true
    }
    
    private func enterURBLoop(fd: Int32, device: USBDeviceInfo) {
        // Real IOUSBHost transport when the device can be captured; nil keeps the
        // synthetic reply path (unit tests and unsupported hosts).
        let transport = makeTransport(for: device)
        defer { transport?.close() }

        let handler = URBHandler(device: device, transport: transport)

        // Transfers run on a bounded concurrent pool so the reader never blocks for a
        // 1.5-2.0s IOUSBHost timeout: CMD_UNLINK must stay responsive, otherwise the
        // client's unlink waits behind an in-flight transfer. Replies may therefore be
        // out of order, which USB/IP permits (they are matched by seqnum).
        let workers = DispatchQueue(label: "com.usbanywhere.urb.workers", attributes: .concurrent)
        let inFlight = DispatchSemaphore(value: 8)
        let group = DispatchGroup()
        let writeLock = NSLock()
        let cancelRegistry = CancelRegistry()

        func sendUnlinkReply(seqnum: UInt32, devid: UInt32, direction: UInt32, ep: UInt32, unlinkSeqnum: UInt32) -> Bool {
            writeLock.lock()
            defer { writeLock.unlock() }
            let wasInFlight = cancelRegistry.cancel(unlinkSeqnum)
            let retBuf = ByteBuffer()
            retBuf.writeUInt32(USBIPConstants.retUnlink)
            retBuf.writeUInt32(seqnum)
            retBuf.writeUInt32(devid)
            retBuf.writeUInt32(direction)
            retBuf.writeUInt32(ep)
            // USB/IP spec: -ECONNRESET (-104) when the URB was cancelled while in flight, 0 if already completed.
            retBuf.writeInt32(wasInFlight ? -104 : 0)
            retBuf.writeData(Data(repeating: 0, count: 24))
            return writeExact(fd: fd, data: retBuf.rawData)
        }

        /// Writes a reply unless CMD_UNLINK for `seqnum` already arrived. The cancel check and
        /// the write share one critical section, so an unlink can never slip in between
        /// "not cancelled" and the bytes reaching the socket.
        func reply(_ data: Data, seqnum: UInt32) -> Bool {
            writeLock.lock()
            defer { writeLock.unlock() }
            if cancelRegistry.complete(seqnum) {
                emitLog("⏹️ Dropped RET_SUBMIT for unlinked seq=\(seqnum)")
                return true
            }
            return writeExact(fd: fd, data: data)
        }

        emitLog("⚡ Active URB streaming session started for [\(device.busId)]")
        
        while isRunning {
            // Read USBIP Command Header (48 bytes)
            guard let headerData = readExact(fd: fd, count: 48) else { break }
            let buf = ByteBuffer(data: headerData)
            guard let cmdType = buf.readUInt32() else { break }
            
            if cmdType == USBIPConstants.cmdSubmit {
                guard let cmd = USBIPPackets.CmdSubmit.decode(from: buf) else { break }
                guard cmd.transferBufferLength <= 1_048_576 else { break }
                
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
                
                // Registered here (reader thread, before dispatch) so a CMD_UNLINK that
                // arrives while the transfer is queued is still matched.
                cancelRegistry.register(fullCmd.seqnum)
                let submit: () -> Void = {
                    let retPacket = handler.handleSubmit(cmd: fullCmd)
                    if !reply(retPacket, seqnum: fullCmd.seqnum) {
                        shutdown(fd, SHUT_RDWR)
                    }
                }
                // Back-pressure: with 8 transfers already outstanding the reader runs this
                // one inline instead of starving itself of the CMD_UNLINK packets behind it.
                if inFlight.wait(timeout: .now()) == .success {
                    group.enter()
                    workers.async {
                        submit()
                        inFlight.signal()
                        group.leave()
                    }
                } else {
                    submit()
                }
                
            } else if cmdType == USBIPConstants.cmdUnlink {
                guard let seqnum = buf.readUInt32(),
                      let devid = buf.readUInt32(),
                      let direction = buf.readUInt32(),
                      let ep = buf.readUInt32(),
                      let unlinkSeqnum = buf.readUInt32() else { break }
                if !sendUnlinkReply(seqnum: seqnum, devid: devid, direction: direction, ep: ep, unlinkSeqnum: unlinkSeqnum) { break }
            } else {
                emitLog("⚠️ Unknown URB command: \(cmdType)")
                break
            }
        }
        
        // Drain in-flight transfers, but never forever: a worker stuck in a blocking send can
        // only be released by closing the socket underneath it.
        if group.wait(timeout: .now() + 15) == .timedOut {
            emitLog("⚠️ In-flight URB drain timed out; shutting the socket down to release workers")
            shutdown(fd, SHUT_RDWR)
            _ = group.wait(timeout: .now() + 5)
        }
        cancelRegistry.clear()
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

    private func readExact(fd: Int32, count: Int) -> Data? {
        var data = Data(count: count)
        var totalRead = 0
        
        while totalRead < count {
            let bytesRead = data.withUnsafeMutableBytes { ptr -> Int in
                guard let base = ptr.baseAddress else { return -1 }
                return recv(fd, base.advanced(by: totalRead), count - totalRead, 0)
            }
            if bytesRead < 0 && (errno == EAGAIN || errno == EWOULDBLOCK) {
                if !isRunning { return nil }
                continue
            }
            if bytesRead <= 0 {
                return nil
            }
            totalRead += bytesRead
        }
        return data
    }
    
    private func writeExact(fd: Int32, data: Data) -> Bool {
        var totalWritten = 0
        let count = data.count
        
        while totalWritten < count {
            let bytesWritten = data.withUnsafeBytes { ptr -> Int in
                guard let base = ptr.baseAddress else { return -1 }
                return send(fd, base.advanced(by: totalWritten), count - totalWritten, 0)
            }
            if bytesWritten <= 0 {
                return false
            }
            totalWritten += bytesWritten
        }
        return true
    }
}

/// Tracks CMD_SUBMIT seqnums that were unlinked while their transfer was still in flight,
/// so the late reply is dropped instead of being sent after RET_UNLINK.
internal final class CancelRegistry {
    private let lock = NSLock()
    private var inFlight: Set<UInt32> = []
    private var cancelled: Set<UInt32> = []

    /// Called before a CMD_SUBMIT is dispatched.
    func register(_ seqnum: UInt32) {
        lock.lock()
        inFlight.insert(seqnum)
        lock.unlock()
    }

    /// Called when CMD_UNLINK arrives; only a transfer that is still in flight is marked.
    @discardableResult
    func cancel(_ seqnum: UInt32) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if inFlight.contains(seqnum) {
            cancelled.insert(seqnum)
            return true
        }
        return false
    }

    /// Called once the transfer finished: returns true when its reply must be dropped.
    func complete(_ seqnum: UInt32) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        inFlight.remove(seqnum)
        return cancelled.remove(seqnum) != nil
    }


    func clear() {
        lock.lock()
        inFlight.removeAll()
        cancelled.removeAll()
        lock.unlock()
    }
}
