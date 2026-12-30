import AppKit
@preconcurrency import ApplicationServices

// AX positions are UTF-16 offsets. Deliberately exclude dictation over selections
// or in the middle of a document: an unchanged prefix length is not a text marker.
struct EditSpan {
    let start: Int
    let source: String
    var length: Int { source.utf16.count }
    var end: Int { start + length }

    init?(count: Int, cursor: CFRange, output: String) {
        guard (0...1_000_000).contains(count), cursor.location == count, cursor.length == 0,
              (4...256).contains(output.utf16.count), Self.inline(output) else { return nil }
        start = count
        source = output
    }
    private static func inline(_ value: String) -> Bool {
        value.rangeOfCharacter(from:CharacterSet.controlCharacters.union(CharacterSet.newlines)) == nil
    }
    func bound(_ count: Int, _ cursor: CFRange) -> Bool {
        count == end && cursor.location == end && cursor.length == 0
    }
    func interior(_ count: Int, _ cursor: CFRange) -> Bool {
        // No extension beyond the verified range. A suffix typed after dictation
        // must not become a correction, even if the user later moves the caret.
        (3...length).contains(count - start) && end - count <= 16 &&
        cursor.location > start && cursor.location < count &&
        (0...16).contains(cursor.length) && cursor.length < count - cursor.location
    }
    func matches(_ candidate: String, cursor: CFRange) -> Bool {
        guard Self.inline(candidate), cursor.length == 0,
              interior(start + candidate.utf16.count, cursor) else { return false }
        let a = Array(source.utf16), b = Array(candidate.utf16)
        let left = zip(a,b).prefix(while: { $0.0 == $0.1 }).count
        let right = zip(a.dropFirst(left).reversed(),b.dropFirst(left).reversed())
            .prefix(while: { $0.0 == $0.1 }).count
        // The edit must be a short substitution surrounded by unchanged text.
        // The user should have left the insertion point at that edit.
        return left > 0 && right > 0 && (1...16).contains(a.count - left - right)
            && (1...16).contains(b.count - left - right) && cursor.location == start + b.count - right
    }
}

private struct EditPosition {
    let count: Int
    let cursor: CFRange
    static func read(_ element: AXUIElement) -> EditPosition? {
        let attributes = [kAXRoleAttribute, kAXSubroleAttribute, kAXFocusedAttribute,
                          kAXNumberOfCharactersAttribute, kAXSelectedTextRangeAttribute]
        var raw: CFArray?
        guard AXUIElementCopyMultipleAttributeValues(element, attributes as CFArray,
                  AXCopyMultipleAttributeOptions(rawValue:0), &raw) == .success,
              let raw, CFArrayGetCount(raw) == attributes.count else { return nil }
        let values = raw as [AnyObject]
        guard let role = values[0] as? String, role == "AXTextArea" || role == "AXTextField",
              (values[2] as? Bool) == true, let count = values[3] as? Int,
              (0...1_000_256).contains(count), CFGetTypeID(values[4]) == AXValueGetTypeID()
              else { return nil }
        // Some ordinary text areas omit subroles. Reject secure and unknown
        // special subroles, and do not treat a provider error as an ordinary field.
        if let subrole = values[1] as? String {
            guard ["", "AXUnknown", "AXTextArea", "AXTextField"].contains(subrole) else { return nil }
        } else {
            var error = AXError.success
            guard CFGetTypeID(values[1]) == AXValueGetTypeID(),
                  AXValueGetValue(values[1] as! AXValue,.axError,&error),
                  error == .attributeUnsupported || error == .noValue else { return nil }
        }
        var cursor = CFRange(location:0,length:0)
        guard AXValueGetValue(values[4] as! AXValue,.cfRange,&cursor),
              cursor.location >= 0, cursor.location <= count,
              cursor.length >= 0, cursor.length <= count - cursor.location else { return nil }
        return EditPosition(count:count,cursor:cursor)
    }
}

// A single worker serializes AX calls. Registration, every text query and
// teardown run off the UI thread. A cancelled session cannot start a new read.
private final class EditProbe: @unchecked Sendable {
    let target: Destination
    let span: EditSpan
    let deadline = ContinuousClock.now.advanced(by:.seconds(20))
    private let lock = NSLock()
    private var cancelled = false
    private let application: AXUIElement

    init(_ destination: Destination, _ span: EditSpan) {
        target = destination
        self.span = span
        application = AXUIElementCreateApplication(destination.pid)
    }
    var live: Bool {
        lock.lock(); defer { lock.unlock() }
        return !cancelled && ContinuousClock.now < deadline
    }
    func invalidate() {
        lock.lock(); cancelled = true; lock.unlock()
    }
    func position() -> EditPosition? {
        guard live, let window = Destination.attr(application,kAXFocusedWindowAttribute as CFString),
              CFEqual(window,target.window),
              let focus = Destination.attr(application,kAXFocusedUIElementAttribute as CFString),
              CFEqual(focus,target.focus), live else { return nil }
        return EditPosition.read(target.focus)
    }
    func read(initial: Bool) -> String? {
        guard let before = position(), before.cursor.length == 0,
              initial ? span.bound(before.count,before.cursor) : span.interior(before.count,before.cursor)
              else { return nil }
        var range = CFRange(location:span.start,length:before.count - span.start)
        var raw: CFTypeRef?
        guard live, let parameter = AXValueCreate(.cfRange,&range),
              AXUIElementCopyParameterizedAttributeValue(target.focus,
                  kAXStringForRangeParameterizedAttribute as CFString,parameter,&raw) == .success,
              let value = raw as? String, value.utf16.count == range.length,
              let after = position(), before.count == after.count,
              before.cursor.location == after.cursor.location, after.cursor.length == 0, live else { return nil }
        if initial { return value.utf16.elementsEqual(span.source.utf16) ? value : nil }
        return span.matches(value,cursor:after.cursor) ? value : nil
    }
    func bind() -> AXObserver? {
        var observer: AXObserver?
        guard live, AXUIElementSetMessagingTimeout(application,0.09) == .success,
              AXUIElementSetMessagingTimeout(target.focus,0.09) == .success,
              AXObserverCreate(target.pid,{ sender, field, name, _ in
                  Task { @MainActor in
                      EditRangeWatch.signal(sender,field,name as String)
                  }
              },&observer) == .success, let observer else { return nil }
        guard AXObserverAddNotification(observer,target.focus,kAXValueChangedNotification as CFString,nil) == .success,
              AXObserverAddNotification(observer,target.focus,kAXSelectedTextChangedNotification as CFString,nil) == .success,
              read(initial:true) != nil else {
            remove(observer)
            return nil
        }
        return observer
    }
    func remove(_ observer: AXObserver) {
        AXObserverRemoveNotification(observer,target.focus,kAXValueChangedNotification as CFString)
        AXObserverRemoveNotification(observer,target.focus,kAXSelectedTextChangedNotification as CFString)
    }
}

@MainActor final class EditRangeWatch {
    private static weak var active: EditRangeWatch?
    nonisolated private static let queue = DispatchQueue(label:"FewerKeys.confirm-insertion",qos:.utility)
    private var probe: EditProbe?
    private var observer: AXObserver?
    private var activity: NSKeyValueObservation?
    private var complete: ((String?) -> Void)?
    private var expiry: Task<Void,Never>?
    private var settle: Task<Void,Never>?
    private var armed = false
    private var dirty = false
    private var generation = 0

    // Called only after the caller has verified permission for the specific app.
    func prepare(_ destination: Destination, output: String) -> Bool {
        cancel()
        var fieldPID: pid_t = 0, windowPID: pid_t = 0
        guard !TermCheck.sensitive(output), AXIsProcessTrusted(),
              NSWorkspace.shared.frontmostApplication?.processIdentifier == destination.pid,
              AXUIElementGetPid(destination.focus,&fieldPID) == .success, fieldPID == destination.pid,
              AXUIElementGetPid(destination.window,&windowPID) == .success, windowPID == destination.pid,
              AXUIElementSetMessagingTimeout(destination.focus,0.06) == .success else { return false }
        defer { AXUIElementSetMessagingTimeout(destination.focus,0) }
        guard let position = EditPosition.read(destination.focus),
              let span = EditSpan(count:position.count,cursor:position.cursor,output:output) else { return false }
        probe = EditProbe(destination,span)
        return true
    }

    func observe(_ completion: @escaping (String?) -> Void) {
        guard let probe, probe.live, complete == nil,
              let application = NSWorkspace.shared.frontmostApplication,
              application.processIdentifier == probe.target.pid else { cancel(); completion(nil); return }
        Self.active?.cancel()
        Self.active = self
        complete = completion
        activity = application.observe(\.isActive,options:[.new]) { [weak self] _, change in
            if change.newValue != true {
                Task { @MainActor in self?.finish(probe,nil) }
            }
        }
        expiry = Task { [weak self] in
            try? await Task.sleep(until:probe.deadline,clock:.continuous)
            guard !Task.isCancelled else { return }
            self?.finish(probe,nil)
        }
        Self.queue.async { [weak self] in
            let sender = probe.bind()
            DispatchQueue.main.async {
                guard let self, self.probe === probe, probe.live, let sender else {
                    if let sender { Self.queue.async { probe.remove(sender) } }
                    self?.finish(probe,nil)
                    return
                }
                self.observer = sender
                CFRunLoopAddSource(CFRunLoopGetMain(),AXObserverGetRunLoopSource(sender),.commonModes)
            }
        }
    }

    fileprivate static func signal(_ sender: AXObserver, _ field: AXUIElement, _ name: String) {
        guard let owner = active, let observer = owner.observer,
              CFEqual(sender,observer), let probe = owner.probe else { return }
        guard probe.live, CFEqual(field,probe.target.focus),
              NSWorkspace.shared.frontmostApplication?.processIdentifier == probe.target.pid
              else { owner.finish(probe,nil); return }
        owner.receive(probe,changed:name == kAXValueChangedNotification)
    }

    private func receive(_ probe: EditProbe, changed: Bool) {
        // The editor must report a move into the original dictation BEFORE a
        // text change. Appending, sending a message and typing a new one cannot arm it.
        if changed && !armed { finish(probe,nil); return }
        generation &+= 1
        let ticket = generation
        dirty = dirty || changed
        settle?.cancel()
        Self.queue.async { [weak self] in
            let position = probe.position()
            DispatchQueue.main.async {
                guard let self, self.probe === probe else { return }
                guard let position, probe.live else { self.finish(probe,nil); return }
                if !self.armed && probe.span.bound(position.count,position.cursor) { return }
                guard probe.span.interior(position.count,position.cursor),
                      self.armed || position.count == probe.span.end else {
                    self.finish(probe,nil)
                    return
                }
                self.armed = true
                if self.dirty && ticket == self.generation { self.review(probe,ticket:ticket) }
            }
        }
    }

    private func review(_ probe: EditProbe, ticket: Int) {
        settle = Task { [weak self] in
            try? await Task.sleep(for:.seconds(2))
            guard !Task.isCancelled, let self, self.probe === probe, probe.live,
                  NSWorkspace.shared.frontmostApplication?.processIdentifier == probe.target.pid else { return }
            Self.queue.async { [weak self] in
                let edited = probe.read(initial:false)
                DispatchQueue.main.async {
                    guard let self, self.generation == ticket else { return }
                    self.finish(probe,edited)
                }
            }
        }
    }

    private func finish(_ probe: EditProbe, _ value: String?) {
        guard self.probe === probe else { return }
        let callback = complete
        let valid = probe.live && NSWorkspace.shared.frontmostApplication?.processIdentifier == probe.target.pid
        cancel()
        callback?(valid ? value : nil)
    }

    func cancel() {
        probe?.invalidate()
        if let probe, let observer {
            CFRunLoopRemoveSource(CFRunLoopGetMain(),AXObserverGetRunLoopSource(observer),.commonModes)
            Self.queue.async { probe.remove(observer) }
        }
        if Self.active === self { Self.active = nil }
        expiry?.cancel()
        settle?.cancel()
        activity?.invalidate()
        probe = nil
        observer = nil
        complete = nil
        expiry = nil
        settle = nil
        activity = nil
        armed = false
        dirty = false
        generation &+= 1
    }
}
