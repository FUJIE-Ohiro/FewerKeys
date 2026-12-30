import AppKit
import AVFoundation
import Carbon

// Keep microphone samples in memory. Each recording owns a separate tap and buffer.
final class Microphone {
    private let lock = NSLock()
    private let engine = AVAudioEngine()
    private var samples = [Float]()
    private var level = 0.0
    private var failed = false

    func start() throws {
        let input = engine.inputNode
        let format = input.outputFormat(forBus:0)
        guard format.sampleRate > 0, format.channelCount > 0,
              let mono = AVAudioFormat(standardFormatWithSampleRate:16000, channels:1),
              let converter = AVAudioConverter(from:format,to:mono) else { throw Failure.audio }
        input.installTap(onBus:0, bufferSize:1024, format:format) { [weak self] buf,_ in
            guard let self else { return }
            let cap = AVAudioFrameCount(ceil(Double(buf.frameLength)*16000/format.sampleRate)) + 64
            guard let dest = AVAudioPCMBuffer(pcmFormat:mono,frameCapacity:cap) else { return }
            var sent = false
            var err: NSError?
            let status = converter.convert(to:dest,error:&err) { _, result in
                if sent { result.pointee = .noDataNow; return nil }
                sent = true
                result.pointee = .haveData
                return buf
            }
            self.lock.lock()
            defer { self.lock.unlock() }
            guard status != .error, let ptr = dest.floatChannelData?[0] else { self.failed = true; return }
            let block = UnsafeBufferPointer(start:ptr,count:Int(dest.frameLength))
            if self.samples.count + block.count <= 16000*92 { self.samples.append(contentsOf:block) }
            self.level = min(1,Double(block.reduce(Float(0)) { max($0,abs($1)) })*6)
        }
        engine.prepare()
        do { try engine.start() } catch { input.removeTap(onBus:0); throw error }
    }
    func meter() -> Double {
        lock.lock(); defer { lock.unlock() }
        return level
    }
    func end() -> [Float] {
        engine.stop()
        engine.inputNode.removeTap(onBus:0)
        lock.lock(); defer { lock.unlock() }
        return failed ? [] : samples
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
            Unmanaged<Keys>.fromOpaque(user).takeUnretainedValue().action?(key.id == 1)
            return noErr
        }, 1, &type, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }
    func configure(_ code: Int) -> Bool {
        for ref in refs { UnregisterEventHotKey(ref) }
        refs.removeAll()
        guard handler != nil else { return false }
        for index in 0...1 {
            var ref: EventHotKeyRef?
            let mod = index == 0 ? optionKey : (optionKey | shiftKey)
            let id = EventHotKeyID(signature:0x464b4559,id:UInt32(index))
            let status = RegisterEventHotKey(UInt32(code), UInt32(mod), id, GetApplicationEventTarget(), 0, &ref)
            if status == noErr, let ref { refs.append(ref) }
        }
        return refs.count == 2
    }
    deinit {
        for ref in refs { UnregisterEventHotKey(ref) }
        if let handler { RemoveEventHandler(handler) }
    }
}

// Require the original process, window and focused element. Never simulate a paste
// into a different field, a password field, or an unverified destination.
struct Destination {
    let pid: pid_t
    let focus: AXUIElement
    let window: AXUIElement
    static func attr(_ el: AXUIElement, _ key: CFString) -> CFTypeRef? {
        var result: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, key, &result) == .success else { return nil }
        return result
    }
    static func current() -> Destination? {
        guard AXIsProcessTrusted(), let app = NSWorkspace.shared.frontmostApplication,
              app.processIdentifier != getpid() else { return nil }
        let el = AXUIElementCreateApplication(app.processIdentifier)
        guard let w = attr(el,kAXFocusedWindowAttribute as CFString),
              let f = attr(el,kAXFocusedUIElementAttribute as CFString),
              CFGetTypeID(w) == AXUIElementGetTypeID(), CFGetTypeID(f) == AXUIElementGetTypeID() else { return nil }
        let focus = f as! AXUIElement
        guard let role = attr(focus,kAXRoleAttribute as CFString) as? String,
              ["AXTextField","AXTextArea","AXComboBox","AXSearchField"].contains(role),
              (attr(focus,kAXSubroleAttribute as CFString) as? String) != "AXSecureTextField" else { return nil }
        return Destination(pid:app.processIdentifier, focus:focus, window:w as! AXUIElement)
    }
    static func singleLine(_ value:String) -> String {
        value.split(whereSeparator: { $0.isNewline }).joined(separator:" ")
    }
    func insert(_ value: String) -> Bool {
        guard let now = Self.current(), pid == now.pid,
              CFEqual(window,now.window), CFEqual(focus,now.focus) else { return false }
        let single = Self.singleLine(value)
        return AXUIElementSetAttributeValue(focus,kAXSelectedTextAttribute as CFString,single as CFString) == .success
    }
}
