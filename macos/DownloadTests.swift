import Foundation

private func checkDownload(_ passed: Bool, _ message: String) {
    if !passed { print("Download test failed:", message) }
    precondition(passed, message)
}

// Installed only in the ephemeral sessions below. Every request must match the
// script, including its destination and the byte offset on each retry.
private final class DownloadFixture: URLProtocol, @unchecked Sendable {
    enum Reply {
        case http(Int, Data, String? = nil)
        case interrupted(Data)
        case stall(AsyncStream<Void>.Continuation)
    }
    typealias Step = (url: URL, range: String?, reply: Reply)
    private static let queue = DispatchQueue(label: "FewerKeys.downloadTests")
    private static var pending = [Step]()

    static func expect(_ steps: Step...) {
        queue.sync {
            checkDownload(pending.isEmpty, "Expected request never arrived")
            pending = steps
        }
    }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func stopLoading() {}
    override func startLoading() {
        let step = Self.queue.sync { () -> Step in
            checkDownload(!Self.pending.isEmpty, "Unexpected request \(request)")
            return Self.pending.removeFirst()
        }
        let range = request.value(forHTTPHeaderField: "Range")
        checkDownload(request.url == step.url && request.httpMethod == "GET", "Unexpected URL or method \(request)")
        checkDownload(range == step.range, "Range \(range ?? "nil"), expected \(step.range ?? "nil")")
        switch step.reply {
        case .stall(let started):
            started.yield(())
        case .interrupted(let bytes):
            let response = HTTPURLResponse(url: step.url, statusCode: 200, httpVersion: "HTTP/1.1",
                                           headerFields: ["Content-Type": "application/octet-stream"])!
            client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
            client?.urlProtocol(self, didLoad: bytes)
            client?.urlProtocolDidFinishLoading(self)
        case .http(let status, let body, let contentRange):
            var headers = ["Content-Length": String(body.count), "Content-Type": "application/octet-stream"]
            headers["Content-Range"] = contentRange
            let response = HTTPURLResponse(url: step.url, statusCode: status, httpVersion: "HTTP/1.1",
                                           headerFields: headers)!
            client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
            if !body.isEmpty { client?.urlProtocol(self, didLoad: body) }
            client?.urlProtocolDidFinishLoading(self)
        }
    }
}

func downloadTests() async throws {
    setbuf(stdout, nil)
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
    try fm.createDirectory(at: root, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: root) }
    let primary = URL(string: "https://primary.invalid/model.gguf")!
    let mirror = URL(string: "https://mirror.invalid/model.gguf")!
    let model = Data("GGUF0123456789".utf8)
    let length = Int64(model.count)
    let corrupt = Data("GGUF012345678X".utf8)
    let prefix = Data(model.prefix(4))
    let suffix = Data(model.dropFirst(4))
    let resume = "bytes=4-"
    let resumed = DownloadFixture.Reply.http(206, suffix, "bytes 4-13/14")

    func fixture(_ name: String, delays: [Int] = [0, 0], hasMirror: Bool = true) -> ModelTransfer {
        print("Testing model transfer:", name)
        var transfer = ModelTransfer(target: root.appendingPathComponent(name + ".gguf"),
            length: length, hash: "9c2f58908c1053288aaf85cc74080487daa42b811916e5cf6275a6512afc5779",
            primary: primary, mirror: hasMirror ? mirror : nil)
        transfer.configuration.protocolClasses = [DownloadFixture.self]
        transfer.configuration.timeoutIntervalForResource = 5
        transfer.delays = delays
        return transfer
    }

    func installed(_ transfer: ModelTransfer) throws {
        DownloadFixture.expect()
        checkDownload(try Data(contentsOf: transfer.target) == model, "Installed bytes differ")
        checkDownload(!fm.fileExists(atPath: transfer.partial.path), "Stale partial after installation")
    }

    func rejected(_ transfer: ModelTransfer, _ code: String, importing file: URL? = nil) async throws {
        do {
            try await transfer.install(source: .primary, importing: file) { _ in }
            checkDownload(false, "Expected rejection \(code)")
        } catch let failure as DownloadFailure {
            checkDownload(failure.code == code, "Expected \(code), got \(failure.code)")
        }
        DownloadFixture.expect()
        checkDownload(!fm.fileExists(atPath: transfer.target.path), "Invalid model was published")
    }

    // The first stream ends early after delivering a real prefix. The next
    // request must switch hosts and continue exactly where the write stopped.
    let dropped = fixture("stream-ended-early")
    DownloadFixture.expect((primary, nil, .interrupted(prefix)), (mirror, resume, resumed))
    try await dropped.install { _ in }
    try installed(dropped)

    let rangeRejected = fixture("range-rejected", hasMirror: false)
    try prefix.write(to: rangeRejected.partial)
    DownloadFixture.expect((primary, resume, .http(416, Data())), (primary, nil, .http(200, model)))
    try await rangeRejected.install { _ in }
    try installed(rangeRejected)

    let interrupted = fixture("resume")
    try prefix.write(to: interrupted.partial)
    DownloadFixture.expect((primary, resume, resumed))
    try await interrupted.install { _ in }
    try installed(interrupted)

    for (status, hasMirror) in [(403, true), (503, true), (503, false)] {
        let retry = fixture(hasMirror ? "fallback-\(status)" : "primary-retry", hasMirror: hasMirror)
        try prefix.write(to: retry.partial)
        DownloadFixture.expect((primary, resume, .http(status, Data("unavailable".utf8))),
                               (hasMirror ? mirror : primary, resume, resumed))
        try await retry.install(source: hasMirror ? .auto : .primary) { update in
            checkDownload((0...length).contains(update.done), "Out-of-bounds progress")
        }
        try installed(retry)
    }

    let restart = fixture("ignored-range")
    try Data("old!".utf8).write(to: restart.partial)
    DownloadFixture.expect((mirror, resume, .http(200, model)))
    try await restart.install(source: .mirror) { _ in }
    try installed(restart)

    let malformed = fixture("wrong-range", delays: [])
    try prefix.write(to: malformed.partial)
    // These bytes would pass SHA-256 if the wrong start offset were ignored.
    DownloadFixture.expect((primary, resume, .http(206, suffix, "bytes 3-12/14")))
    try await rejected(malformed, "RANGE")

    let bad = fixture("wrong-hash", delays: [])
    DownloadFixture.expect((primary, nil, .http(200, corrupt)))
    try await rejected(bad, "VERIFY")

    let cached = fixture("offline")
    try model.write(to: cached.partial)
    try await cached.install { _ in }
    try installed(cached)

    let local = fixture("import")
    let source = root.appendingPathComponent("selected.gguf")
    try corrupt.write(to: source)
    try await rejected(local, "IMPORT", importing: source)
    checkDownload(try Data(contentsOf: source) == corrupt, "Rejected import changed the source")
    try model.write(to: source)
    try await local.install(importing: source) { _ in }
    try installed(local)
    checkDownload(try Data(contentsOf: source) == model, "Import changed the source")

    let cancelled = fixture("cancel")
    try prefix.write(to: cancelled.partial)
    let (events, started) = AsyncStream<Void>.makeStream()
    DownloadFixture.expect((primary, resume, .stall(started)))
    let task = Task {
        defer { started.finish() }
        try await cancelled.install { _ in }
    }
    for await _ in events { task.cancel(); break }
    do {
        try await task.value
        checkDownload(false, "Cancelled transfer completed")
    } catch is CancellationError {
    } catch let error as URLError where error.code == .cancelled {}
    DownloadFixture.expect()
    checkDownload(!fm.fileExists(atPath: cancelled.target.path), "Cancelled model was published")
    checkDownload(try Data(contentsOf: cancelled.partial) == prefix, "Cancellation lost progress")
    print("Offline model transfer tests OK")
}
