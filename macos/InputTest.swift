import AppKit
import ApplicationServices

// Pure comparisons and local AX value construction only. Never register a
// real shortcut, inspect another app, request permissions or modify text.
func testInputSafety() {
    for conflict in [0, 1, 2] {
        var attempts = [Int]()
        var removed = [Int]()
        let refs = Keys.pair(register: { index -> Int? in
            attempts.append(index)
            return index == conflict ? nil : index
        }, undo: { removed.append($0) })
        precondition(attempts == (conflict == 0 ? [0] : [0,1]))
        precondition(removed == (conflict == 1 ? [0] : []))
        precondition(refs == (conflict == 2 ? [0,1] : []))
    }

    var range = CFRange(location:5,length:0)
    let caret = Destination.textRange(AXValueCreate(.cfRange, &range))
    precondition(caret == NSRange(location:5,length:0))
    range.location = -1
    precondition(Destination.textRange(AXValueCreate(.cfRange, &range)) == nil)
    precondition(Destination.textRange(nil) == nil)
    precondition(Destination.textRange("invalid" as CFString) == nil)

    let pid = getpid()
    let field = AXUIElementCreateApplication(pid)
    let window = AXUIElementCreateSystemWide()
    let original = Destination(pid:pid,focus:field,window:window,selection:caret!)
    precondition(original.matches(original,frontmost:pid))
    precondition(!original.matches(original,frontmost:nil))
    precondition(!original.matches(original,frontmost:pid+1))
    let moved = Destination(pid:pid,focus:field,window:window,selection:NSRange(location:6,length:0))
    let selected = Destination(pid:pid,focus:field,window:window,selection:NSRange(location:5,length:3))
    precondition(!original.matches(moved,frontmost:pid))
    precondition(!original.matches(selected,frontmost:pid))
    precondition(!selected.matches(original,frontmost:pid))
    let newField = Destination(pid:pid,focus:window,window:window,selection:caret!)
    let newWindow = Destination(pid:pid,focus:field,window:field,selection:caret!)
    precondition(!original.matches(newField,frontmost:pid))
    precondition(!original.matches(newWindow,frontmost:pid))
    print("Hotkey rollback, focus and selection guards OK")
}
