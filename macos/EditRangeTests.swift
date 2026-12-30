import Foundation

// Never register an observer or request accessibility permission in CI.
func editRangeTests() {
    func cursor(_ location: Int, _ length: Int = 0) -> CFRange {
        CFRange(location:location,length:length)
    }
    let original = "请缺了会议时间。"
    precondition(EditSpan(count:7,cursor:cursor(6),output:original) == nil)
    precondition(EditSpan(count:7,cursor:cursor(7,1),output:original) == nil)
    precondition(EditSpan(count:7,cursor:cursor(7),output:"line\nbreak") == nil)
    precondition(EditSpan(count:7,cursor:cursor(7),output:String(repeating:"x",count:257)) == nil)
    let span = EditSpan(count:7,cursor:cursor(7),output:original)!
    precondition(span.bound(15,cursor(15)))
    precondition(!span.bound(15,cursor(14)) && !span.bound(16,cursor(16)))
    precondition(span.interior(15,cursor(8,2)))
    precondition(span.matches("请确认会议时间。",cursor:cursor(10)))
    precondition(!span.matches(original,cursor:cursor(10)))
    precondition(!span.matches("请确认会议时间。",cursor:cursor(10,1)))
    precondition(!span.matches("请确认会议时间。",cursor:cursor(15)))
    precondition(!span.matches("请缺了会议时间。续写",cursor:cursor(17)))
    precondition(!span.matches("请确认会议时间。续写",cursor:cursor(10)))
    precondition(!span.matches("请会议时间。",cursor:cursor(8)))
    precondition(!span.matches("另一条新消息。",cursor:cursor(10)))
    precondition(!span.matches("",cursor:cursor(7)))
    let utf = EditSpan(count:0,cursor:cursor(0),output:"🎤 meet Joan.")!
    precondition(utf.length == 13)
    precondition(utf.matches("🎤 meet John.",cursor:cursor(11)))
    precondition(!utf.interior(14,cursor(11)))
    print("Bounded edit range, UTF-16, append and invalidation checks OK")
}
