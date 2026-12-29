import Foundation
import CryptoKit
import Darwin

enum TransferSource: String, CaseIterable { case auto, primary, mirror }
enum DownloadPhase { case downloading, waiting, verifying, importing }
struct DownloadUpdate {
    var phase: DownloadPhase = .downloading
    var done: Int64 = 0
    var speed: Double = 0
    var source: TransferSource = .primary
    var retry: Int = 0
    var wait: Int = 0
    var code: String = ""
}

struct DownloadFailure: Error {
    let code: String

    static func translate(_ error: Error) -> DownloadFailure {
        if let problem = error as? DownloadFailure { return problem }
        let e = error as NSError
        if e.domain == NSURLErrorDomain {
            switch URLError.Code(rawValue: e.code) {
            case .cannotFindHost, .dnsLookupFailed: return .init(code: "DNS")
            case .cannotConnectToHost, .notConnectedToInternet: return .init(code: "CONNECT")
            case .timedOut: return .init(code: "TIMEOUT")
            case .secureConnectionFailed, .serverCertificateHasBadDate, .serverCertificateUntrusted,
                 .serverCertificateHasUnknownRoot, .serverCertificateNotYetValid: return .init(code: "TLS")
            default: return .init(code: "INTERRUPTED")
            }
        }
        if (e.domain == NSCocoaErrorDomain && e.code == NSFileWriteOutOfSpaceError) ||
            (e.domain == NSPOSIXErrorDomain && e.code == ENOSPC) { return .init(code: "DISK") }
        return .init(code: "WRITE")
    }
}

private typealias Report = @Sendable (DownloadUpdate) -> Void

private func available(_ url: URL, need: Int64) throws {
    let values = try url.deletingLastPathComponent().resourceValues(forKeys: [.volumeAvailableCapacityKey])
    if let bytes = values.volumeAvailableCapacity, Int64(bytes) < need + 128 * 1024 * 1024 {
        throw DownloadFailure(code: "DISK")
    }
}

private func sizeOf(_ url: URL) -> Int64 {
    guard let attributes = try? FileManager.default.attributesOfItem(atPath: url.path),
          attributes[.type] as? FileAttributeType == .typeRegular,
          let length = attributes[.size] as? NSNumber else { return 0 }
    return length.int64Value
}

struct ModelTransfer {
    let target: URL
    let length: Int64
    let hash: String
    let primary: URL
    let mirror: URL?
    var configuration: URLSessionConfiguration = .ephemeral
    var delays: [Int] = [2, 5, 15, 30]
    var partial: URL { target.appendingPathExtension("part") }
    var savedBytes: Int64 { let n = sizeOf(partial); return n <= length ? n : 0 }

    func verify(_ url: URL) throws {
        guard sizeOf(url) == length else { throw DownloadFailure(code: "VERIFY") }
        let input = try FileHandle(forReadingFrom: url)
        defer { try? input.close() }
        var sha = SHA256()
        while let data = try input.read(upToCount: 4 * 1024 * 1024), !data.isEmpty {
            try Task.checkCancellation()
            sha.update(data: data)
        }
        guard sha.finalize().map({ String(format:"%02x", $0) }).joined() == hash else {
            throw DownloadFailure(code: "VERIFY")
        }
    }

    func install(source: TransferSource = .auto, importing: URL? = nil,
                 progress: @escaping @Sendable (DownloadUpdate) -> Void) async throws {
        try Task.checkCancellation()
        let manager = FileManager.default
        let directory = target.deletingLastPathComponent()
        do {
            try manager.createDirectory(at: directory, withIntermediateDirectories: true)
            // A second copy of the app must not append to the same .part file.
            let fd = Darwin.open(target.appendingPathExtension("lock").path,
                                 O_RDWR | O_CREAT | O_EXLOCK | O_NONBLOCK | O_CLOEXEC | O_NOFOLLOW, 0o600)
            guard fd >= 0 else { throw DownloadFailure(code: "WRITE") }
            defer { Darwin.close(fd) }
            if manager.fileExists(atPath: target.path) {
                progress(.init(phase: .verifying, done: sizeOf(target)))
                do { try verify(target); return }
                catch is CancellationError { throw CancellationError() }
                catch { throw DownloadFailure(code: "EXISTS") }
            }
            let power = ProcessInfo.processInfo
            let activity = power.beginActivity(options: [.idleSystemSleepDisabled],
                                               reason: "FewerKeys model download and verification")
            defer { power.endActivity(activity) }
            if let file = importing {
                try importModel(file, progress: progress)
            } else {
                try await download(source, progress: progress)
            }
        } catch {
            if Task.isCancelled || error is CancellationError { throw CancellationError() }
            throw DownloadFailure.translate(error)
        }
    }

    private func importModel(_ file: URL, progress: Report) throws {
        guard file.isFileURL, file.pathExtension.lowercased() == "gguf", sizeOf(file) == length,
              let input = try? FileHandle(forReadingFrom: file) else { throw DownloadFailure(code: "IMPORT") }
        defer { try? input.close() }
        try available(target, need: length)
        let staged = target.appendingPathExtension(UUID().uuidString + ".import")
        let manager = FileManager.default
        guard manager.createFile(atPath: staged.path, contents: nil) else { throw DownloadFailure(code: "WRITE") }
        defer { try? manager.removeItem(at: staged) }
        let output = try FileHandle(forWritingTo: staged)
        defer { try? output.close() }
        var done: Int64 = 0
        var last: TimeInterval = 0
        while let chunk = try input.read(upToCount: 4 * 1024 * 1024), !chunk.isEmpty {
            try Task.checkCancellation()
            done += Int64(chunk.count)
            guard done <= length else { throw DownloadFailure(code: "IMPORT") }
            try output.write(contentsOf: chunk)
            let now = ProcessInfo.processInfo.systemUptime
            if now - last > 0.2 || done == length {
                progress(.init(phase: .importing, done: done))
                last = now
            }
        }
        try output.close()
        progress(.init(phase: .verifying, done: done))
        do { try verify(staged) }
        catch let failure as DownloadFailure where failure.code == "VERIFY" { throw DownloadFailure(code: "IMPORT") }
        try Task.checkCancellation()
        try manager.moveItem(at: staged, to: target)
        try? manager.removeItem(at: partial)
    }

    private func download(_ mode: TransferSource, progress: @escaping Report) async throws {
        var sources: [(TransferSource, URL)] = [(.primary, primary)]
        if let mirror, mode != .primary {
            if mode == .mirror { sources.removeAll() }
            sources.append((.mirror, mirror))
        }
        let manager = FileManager.default
        if manager.fileExists(atPath: partial.path) {
            let attrs = try manager.attributesOfItem(atPath: partial.path)
            guard attrs[.type] as? FileAttributeType == .typeRegular,
                  (attrs[.referenceCount] as? NSNumber)?.intValue == 1 else {
                throw DownloadFailure(code: "WRITE")
            }
            if sizeOf(partial) >= length {
                progress(.init(phase: .verifying, done: savedBytes, source: sources[0].0))
                do {
                    try verify(partial)
                    try Task.checkCancellation()
                    try manager.moveItem(at: partial, to: target)
                    return
                } catch let error as DownloadFailure where error.code == "VERIFY" {
                    try manager.removeItem(at: partial)
                }
            }
        }
        var noRange = Set<TransferSource>()
        var retry = 0
        while true {
            try Task.checkCancellation()
            let (origin, url) = sources[retry % sources.count]
            let offset = savedBytes
            let fresh = offset > 0 && noRange.contains(origin)
            let replacement = target.appendingPathExtension(UUID().uuidString + ".restart")
            defer { try? manager.removeItem(at: replacement) }
            do {
                try available(target, need: fresh ? length : length - offset)
                let start = fresh ? 0 : offset
                progress(.init(done: start, source: origin, retry: retry))
                let attempt = StreamTransfer(partial: partial, replacement: replacement, length: length,
                                             offset: start, origin: origin, report: progress)
                let candidate = try await attempt.run(url, configuration: configuration)
                try Task.checkCancellation()
                progress(.init(phase: .verifying, done: length, source: origin))
                do { try verify(candidate) }
                catch let e as DownloadFailure where e.code == "VERIFY" {
                    try manager.removeItem(at: candidate)
                    throw e
                }
                try Task.checkCancellation()
                try manager.moveItem(at: candidate, to: target)
                if candidate != partial { try? manager.removeItem(at: partial) }
                return
            } catch {
                // When a host ignores Range, keep the longer prefix if interrupted.
                if sizeOf(replacement) > sizeOf(partial) {
                    _ = try manager.replaceItemAt(partial, withItemAt: replacement)
                }
                try Task.checkCancellation()
                let problem = DownloadFailure.translate(error)
                let code = problem.code
                if code == "RANGE" && offset > 0 { noRange.insert(origin) }
                guard retry < delays.count, code != "DISK", code != "WRITE" else { throw problem }
                if ["VERIFY","HTTP 401","HTTP 403","HTTP 404","HTTP 410","TLS"].contains(code),
                   retry >= sources.count - 1 { throw problem }
                let delay = delays[retry]
                retry += 1
                for second in stride(from: delay, to: 0, by: -1) {
                    progress(.init(phase: .waiting, done: savedBytes, source: origin,
                                   retry: retry, wait: second, code: code))
                    try await Task.sleep(for: .seconds(1))
                }
            }
        }
    }
}

// One serial delegate per attempt. Only the cancellation flag and task cross queues.
// Do not return to the UI until the final delegate callback has closed the file.
private final class StreamTransfer: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    private let partial: URL
    private let replacement: URL
    private let length: Int64
    private let offset: Int64
    private let origin: TransferSource
    private let report: Report
    private let lock = NSLock()
    private var task: URLSessionDataTask?
    private var cancelled = false
    private var completion: CheckedContinuation<URL, Error>?
    private var failure: Error?
    private var output: FileHandle?
    private var path: URL?
    private var done: Int64 = 0
    private var received: Int64 = 0
    private var start = ProcessInfo.processInfo.systemUptime
    private var last: TimeInterval = 0

    init(partial: URL, replacement: URL, length: Int64, offset: Int64, origin: TransferSource,
         report: @escaping Report) {
        self.partial = partial
        self.replacement = replacement
        self.length = length
        self.offset = offset
        self.origin = origin
        self.report = report
    }

    func run(_ url: URL, configuration: URLSessionConfiguration) async throws -> URL {
        guard url.scheme == "https" else { throw DownloadFailure(code: "TLS") }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 90)
        request.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
        if offset > 0 { request.setValue("bytes=\(offset)-", forHTTPHeaderField: "Range") }
        let session = URLSession(configuration: configuration, delegate: self, delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        return try await withTaskCancellationHandler(operation: {
            try await withCheckedThrowingContinuation { continuation in
                lock.lock()
                defer { lock.unlock() }
                if cancelled {
                    continuation.resume(throwing: CancellationError())
                    return
                }
                completion = continuation
                task = session.dataTask(with: request)
                task?.resume()
            }
        }, onCancel: {
            self.lock.lock()
            self.cancelled = true
            let current = self.task
            self.lock.unlock()
            current?.cancel()
        })
    }

    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping (URLRequest?) -> Void) {
        guard request.url?.scheme == "https" else {
            failure = DownloadFailure(code: "TLS")
            completionHandler(nil)
            return
        }
        var next = request
        if offset > 0 { next.setValue("bytes=\(offset)-", forHTTPHeaderField: "Range") }
        next.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
        completionHandler(next)
    }

    private func open(_ response: URLResponse) throws {
        guard let http = response as? HTTPURLResponse, http.url?.scheme == "https" else {
            throw DownloadFailure(code: "TLS")
        }
        switch http.statusCode {
        case 206:
            let expected = "bytes \(offset)-\(length-1)/\(length)"
            guard http.value(forHTTPHeaderField: "Content-Range")?.lowercased() == expected else {
                throw DownloadFailure(code: "RANGE")
            }
            done = offset
        case 200:
            done = 0
        case 416:
            throw DownloadFailure(code: "RANGE")
        default:
            throw DownloadFailure(code: "HTTP \(http.statusCode)")
        }
        if let header = http.value(forHTTPHeaderField: "Content-Length"),
           Int64(header) != length - done { throw DownloadFailure(code: "RANGE") }

        // Never append a 200 (the entire file) to the existing prefix.
        let destination = done == 0 && sizeOf(partial) > 0 ? replacement : partial
        if destination == replacement { try available(destination, need: length) }
        let fd = Darwin.open(destination.path, O_CREAT | O_WRONLY | O_NOFOLLOW | O_CLOEXEC, 0o600)
        guard fd >= 0 else { throw DownloadFailure(code: errno == ENOSPC ? "DISK" : "WRITE") }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        output = file
        guard try file.seekToEnd() == UInt64(done) else { throw DownloadFailure(code: "WRITE") }
        path = destination
        start = ProcessInfo.processInfo.systemUptime
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        do {
            try open(response)
            completionHandler(.allow)
        } catch {
            failure = failure ?? error
            completionHandler(.cancel)
        }
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        guard failure == nil, let output else { return }
        do {
            guard Int64(data.count) <= length - done else { throw DownloadFailure(code: "RANGE") }
            try output.write(contentsOf: data)
            done += Int64(data.count)
            received += Int64(data.count)
            let now = ProcessInfo.processInfo.systemUptime
            if now - last >= 0.25 || done == length {
                report(.init(done: done, speed: Double(received) / max(0.25, now - start), source: origin))
                last = now
            }
        } catch {
            failure = error
            dataTask.cancel()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        do { try output?.close() } catch { failure = failure ?? error }
        lock.lock()
        self.task = nil
        let stopped = cancelled
        lock.unlock()
        defer { completion = nil }
        if stopped { completion?.resume(throwing: CancellationError()) }
        else if let reason = failure ?? error { completion?.resume(throwing: reason) }
        else if let path, done == length { completion?.resume(returning: path) }
        else { completion?.resume(throwing: DownloadFailure(code: "INTERRUPTED")) }
    }
}
