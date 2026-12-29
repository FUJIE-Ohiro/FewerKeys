import AppKit
import AVFoundation
import Carbon

// Keep microphone samples in memory. Each recording owns a separate tap and buffer.
final class Microphone {
    private let engine = AVAudioEngine()
    private var stream: Stream?

    func start() throws {
        guard stream == nil else { throw Failure.audio }
        let input = engine.inputNode
        // A disconnected device can still report a cached output format.
        let hardware = input.inputFormat(forBus:0)
        guard hardware.sampleRate.isFinite, hardware.sampleRate > 0, hardware.channelCount > 0 else { throw Failure.audio }
        let capture = try Stream(input.outputFormat(forBus:0))
        input.installTap(onBus:0, bufferSize:1024, format:nil) { buf,_ in capture.receive(buf) }
        engine.prepare()
        do {
            try engine.start()
            guard engine.isRunning else { throw Failure.audio }
            capture.started()
            stream = capture
        } catch {
            engine.stop()
            input.removeTap(onBus:0)
            throw error
        }
    }
    func meter() -> Double { stream?.meter() ?? 0 }
    func interrupted() -> Bool { stream?.interrupted(running:engine.isRunning) ?? true }
    func end() -> [Float] {
        guard let capture = stream else { return [] }
        let lost = interrupted()
        engine.stop()
        engine.inputNode.removeTap(onBus:0)
        stream = nil
        return lost ? [] : capture.result()
    }

    // Exercise the same conversion and watchdog without opening a real device.
    final class Stream {
        private let lock = NSLock()
        private let converter: AVAudioConverter
        private var samples = [Float]()
        private var level = 0.0
        private var failed = false
        private var lastFrame: ContinuousClock.Instant?

        init(_ format: AVAudioFormat) throws {
            guard format.sampleRate.isFinite, format.sampleRate > 0, format.channelCount > 0,
                  let mono = AVAudioFormat(standardFormatWithSampleRate:16000, channels:1),
                  let converter = AVAudioConverter(from:format,to:mono) else { throw Failure.audio }
            self.converter = converter
        }
        func started(at now: ContinuousClock.Instant = ContinuousClock.now) {
            lock.lock(); defer { lock.unlock() }
            if lastFrame == nil { lastFrame = now }
        }
        private func stalled(_ now: ContinuousClock.Instant) -> Bool {
            guard let lastFrame else { return false }
            return lastFrame.duration(to:now) >= .seconds(2)
        }
        func interrupted(running: Bool, at now: ContinuousClock.Instant = ContinuousClock.now) -> Bool {
            lock.lock(); defer { lock.unlock() }
            if !running || stalled(now) { failed = true }
            return failed
        }
        func receive(_ buf: AVAudioPCMBuffer, at now: ContinuousClock.Instant = ContinuousClock.now) {
            guard buf.frameLength > 0 else { return }
            lock.lock(); defer { lock.unlock() }
            guard !failed else { return }
            // A route change can alter the format or stop callbacks. Never
            // concatenate two sides of a gap and send an incomplete sentence.
            let count = ceil(Double(buf.frameLength)*16000/buf.format.sampleRate)
            guard !stalled(now), converter.inputFormat.isEqual(buf.format), count > 0, count <= 16000*92,
                  let dest = AVAudioPCMBuffer(pcmFormat:converter.outputFormat,frameCapacity:AVAudioFrameCount(count)+64)
            else { failed = true; return }
            var sent = false
            var err: NSError?
            let status = converter.convert(to:dest,error:&err) { _, result in
                if sent { result.pointee = .noDataNow; return nil }
                sent = true
                result.pointee = .haveData
                return buf
            }
            guard status != .error, status != .endOfStream, err == nil,
                  let ptr = dest.floatChannelData?[0] else { failed = true; return }
            guard dest.frameLength > 0 else { return }
            let block = UnsafeBufferPointer(start:ptr,count:Int(dest.frameLength))
            guard samples.count + block.count <= 16000*92, block.allSatisfy({ $0.isFinite }) else { failed = true; return }
            samples.append(contentsOf:block)
            level = min(1,Double(block.reduce(Float(0)) { max($0,abs($1)) })*6)
            lastFrame = now // Digital silence is still a healthy audio stream.
        }
        func meter() -> Double {
            lock.lock(); defer { lock.unlock() }
            return level
        }
        func result() -> [Float] {
            lock.lock(); defer { lock.unlock() }
            return failed ? [] : samples
        }
    }
}

final class Keys {
    var refs = [EventHotKeyRef]()
    var handler: EventHandlerRef?
    var action: ((Bool)->Void)?
    init() {
        var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, user in
            guard let user, let event else { return OSStatus(eventNotHandledErr) }
            var key = EventHotKeyID()
            let result = GetEventParameter(event, EventParamName(kEventParamDirectObject),
                EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &key)
            guard result == noErr, key.signature == 0x464b4559 else { return OSStatus(eventNotHandledErr) }
            let owner = Unmanaged<Keys>.fromOpaque(user).takeUnretainedValue()
            guard owner.refs.count == 2, key.id <= 1 else { return OSStatus(eventNotHandledErr) }
            owner.action?(key.id == 1)
            return noErr
        }, 1, &type, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }
    // Don't keep intercepting a shortcut after reporting that the pair is unavailable.
    static func pair<T>(register: (Int) -> T?, undo: (T) -> Void) -> [T] {
        guard let raw = register(0) else { return [] }
        guard let smart = register(1) else { undo(raw); return [] }
        return [raw, smart]
    }
    func configure(_ code: Int) -> Bool {
        for ref in refs { UnregisterEventHotKey(ref) }
        refs.removeAll()
        guard handler != nil, let keyCode = UInt32(exactly: code) else { return false }
        refs = Self.pair(register: { index -> EventHotKeyRef? in
            var ref: EventHotKeyRef?
            let mod = index == 0 ? optionKey : (optionKey | shiftKey)
            let id = EventHotKeyID(signature:0x464b4559,id:UInt32(index))
            let status = RegisterEventHotKey(keyCode, UInt32(mod), id, GetApplicationEventTarget(), 0, &ref)
            return status == noErr ? ref : nil
        }, undo: { _ = UnregisterEventHotKey($0) })
        return refs.count == 2
    }
    deinit {
        for ref in refs { UnregisterEventHotKey(ref) }
        if let handler { RemoveEventHandler(handler) }
    }
}

// Never simulate a paste. A document can stay focused while the user moves
// the caret or selects something else during transcription.
struct Destination {
    let pid: pid_t
    let focus: AXUIElement
    let window: AXUIElement
    let selection: NSRange
    static func attr(_ el: AXUIElement, _ key: CFString) -> CFTypeRef? {
        var result: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, key, &result) == .success else { return nil }
        return result
    }
    static func textRange(_ raw: CFTypeRef?) -> NSRange? {
        guard let raw, CFGetTypeID(raw) == AXValueGetTypeID() else { return nil }
        let value = raw as! AXValue
        var range = CFRange(location:0,length:0)
        guard AXValueGetType(value) == .cfRange, AXValueGetValue(value, .cfRange, &range),
              range.location >= 0, range.location != NSNotFound, range.length >= 0,
              range.length <= Int.max - range.location else { return nil }
        return NSRange(location:range.location,length:range.length)
    }
    private static func selectionIn(_ focus: AXUIElement) -> NSRange? {
        var subrole: CFTypeRef?
        switch AXUIElementCopyAttributeValue(focus, kAXSubroleAttribute as CFString, &subrole) {
        case .success:
            guard let name = subrole as? String, name != "AXSecureTextField" else { return nil }
        case .attributeUnsupported, .noValue: break
        default: return nil
        }
        // Editors supporting multiple cursors can expose just the first range
        // through AXSelectedTextRange. Reject ambiguous destinations.
        var ranges: CFTypeRef?
        switch AXUIElementCopyAttributeValue(focus, kAXSelectedTextRangesAttribute as CFString, &ranges) {
        case .success:
            guard let list = ranges as? NSArray, list.count <= 1 else { return nil }
        case .attributeUnsupported, .noValue: break
        default: return nil
        }
        return textRange(attr(focus,kAXSelectedTextRangeAttribute as CFString))
    }
    static func current() -> Destination? {
        guard AXIsProcessTrusted(), let app = NSWorkspace.shared.frontmostApplication,
              app.processIdentifier != getpid() else { return nil }
        let el = AXUIElementCreateApplication(app.processIdentifier)
        // Bound synchronous AX reads before microphone startup. Timeouts are
        // per object; the focused element doesn't inherit its app's timeout.
        guard AXUIElementSetMessagingTimeout(el,0.12) == .success,
              let w = attr(el,kAXFocusedWindowAttribute as CFString),
              let f = attr(el,kAXFocusedUIElementAttribute as CFString),
              CFGetTypeID(w) == AXUIElementGetTypeID(), CFGetTypeID(f) == AXUIElementGetTypeID() else { return nil }
        let focus = f as! AXUIElement
        guard AXUIElementSetMessagingTimeout(focus,0.12) == .success,
              let role = attr(focus,kAXRoleAttribute as CFString) as? String,
              ["AXTextField","AXTextArea","AXComboBox","AXSearchField"].contains(role),
              let selection = selectionIn(focus),
              NSWorkspace.shared.frontmostApplication?.processIdentifier == app.processIdentifier else { return nil }
        return Destination(pid:app.processIdentifier, focus:focus, window:w as! AXUIElement, selection:selection)
    }
    func matches(_ now: Destination, frontmost: pid_t?) -> Bool {
        pid == frontmost && pid == now.pid && selection == now.selection &&
            CFEqual(window,now.window) && CFEqual(focus,now.focus)
    }
    func insert(_ value: String) -> Bool {
        let single = value.split(whereSeparator: { $0.isNewline }).joined(separator:" ")
        guard !single.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,
              let now = Self.current(),
              AXUIElementSetMessagingTimeout(now.focus,1.0) == .success,
              matches(now, frontmost:NSWorkspace.shared.frontmostApplication?.processIdentifier) else { return false }
        return AXUIElementSetAttributeValue(now.focus,kAXSelectedTextAttribute as CFString,single as CFString) == .success
    }
}
