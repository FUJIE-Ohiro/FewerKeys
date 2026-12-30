import AppKit
import Combine
import CryptoKit
import Security

struct LearnedPair: Codable, Identifiable, Equatable {
    var id = UUID()
    let scope: String
    var source: String
    var target: String
    var count: Int
    var approved: Bool
    var shared: Bool
}
struct LearningStats: Codable, Equatable {
    var attempts = 0, observed = 0, skipped = 0, suggested = 0, applied = 0
}
private struct Profile: Codable {
    var enabled = false
    var apps = [String:String]()
    var pairs = [LearnedPair]()
    var stats = LearningStats()
    var custom: String?
}

// Keep the key in the login keychain. Never persist dictation or surrounding text.
// No file or Keychain entry is needed until the user opts in or saves a setting.
struct LearningStore {
    let url: URL
    let temporaryKey: SymmetricKey?
    init(url:URL? = nil, temporaryKey:SymmetricKey? = nil) {
        self.url = url ?? FileManager.default.urls(for:.applicationSupportDirectory, in:.userDomainMask)[0]
            .appendingPathComponent("FewerKeys/Personal/learning.sealed")
        self.temporaryKey = temporaryKey
    }
    private func key(create: Bool) throws -> SymmetricKey {
        if let temporaryKey { return temporaryKey }
        var q: [String:Any] = [kSecClass as String:kSecClassGenericPassword,
            kSecAttrService as String:"io.github.fujie-ohiro.FewerKeys.LocalProfile.v1",
            kSecAttrAccount as String:"local-learning", kSecAttrSynchronizable as String:false]
        var read = q
        read[kSecReturnData as String] = true
        var found: CFTypeRef?
        let status = SecItemCopyMatching(read as CFDictionary, &found)
        if status == errSecSuccess, let data = found as? Data, data.count == 32 { return SymmetricKey(data:data) }
        guard status == errSecItemNotFound, create else { throw Failure.edit }
        let key = SymmetricKey(size:.bits256)
        q[kSecValueData as String] = key.withUnsafeBytes { Data($0) }
        q[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        guard SecItemAdd(q as CFDictionary, nil) == errSecSuccess else { throw Failure.edit }
        return key
    }
    fileprivate func load() throws -> Profile {
        guard FileManager.default.fileExists(atPath:url.path) else { return Profile() }
        guard (try url.resourceValues(forKeys:[.fileSizeKey]).fileSize ?? Int.max) <= 1_000_000 else { throw Failure.edit }
        let box = try AES.GCM.SealedBox(combined:Data(contentsOf:url))
        let bytes = try AES.GCM.open(box,using:key(create:false))
        return try JSONDecoder().decode(Profile.self,from:bytes)
    }
    fileprivate func save(_ profile:Profile) throws {
        let root = url.deletingLastPathComponent()
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        guard let bytes = try AES.GCM.seal(JSONEncoder().encode(profile),using:key(create:!FileManager.default.fileExists(atPath:url.path))).combined else { throw Failure.edit }
        try bytes.write(to:url,options:.atomic)
    }
}

struct WritingContext {
    var custom: String?
    var hints = [LearnedPair]()
    func instruction(_ fallback:String, for raw:String) -> String {
        let base = custom ?? fallback
        if hints.isEmpty { return base }
        let cjk = raw.range(of:"[一-鿿ぁ-ヿ]",options:.regularExpression) != nil
        let jp = raw.range(of:"[ぁ-ヿ]",options:.regularExpression) != nil
        let guide = jp ? "次の表記候補は文脈に合う場合だけ使います。引用や曖昧な場合は原文を残します。" :
            cjk ? "仅当语境明确支持时选用下列候选写法，引用或两者皆可时保留原词。" :
            "Use these spelling hints only when supported by context. Keep quoted or ambiguous originals."
        return base + "\n" + guide + "\n" + hints.map { $0.source + " → " + $0.target }.joined(separator:"\n")
    }
}

enum TermCheck {
    static func valid(_ s:String) -> Bool {
        (2...24).contains(s.count) &&
        s.range(of:"^(?:[一-鿿ぁ-ヿ々ー]+|[A-Za-z]+(?: [A-Za-z]+){0,2})$",options:.regularExpression) != nil &&
        !s.contains(where:\.isNewline) && !sensitive(s)
    }
    static func sensitive(_ s:String) -> Bool {
        s.range(of:#"[0-9@<>{}/\\%#=]|密码|密钥|口令|验证码|地址|账号|银行卡|暗証|パスワード|\b(?:pin|password|otp|secret|address|email|token|key|account|ssn)\b"#,
                options:[.caseInsensitive,.regularExpression]) != nil
    }
    static func letter(_ ch:Character) -> Bool { ch.isASCII && ch.isLetter }
    static func contains(_ word:String, in text:String) -> Bool {
        if word.first.map(letter) != true { return text.contains(word) }
        return text.range(of:"(?<![A-Za-z])" + NSRegularExpression.escapedPattern(for:word) + "(?![A-Za-z])",options:.regularExpression) != nil
    }
    // Learn one short substitution, never a sentence, suffix typed after dictation,
    // deletion or a change containing a number, credential marker or punctuation.
    static func pair(from before:String, to after:String) -> (String,String)? {
        guard before != after, before.utf16.count <= 256, after.utf16.count <= 256,
              !sensitive(before), !sensitive(after) else { return nil }
        let a = Array(before), b = Array(after), n = min(a.count,b.count)
        var l = 0, r = 0
        while l < n && a[l] == b[l] { l += 1 }
        while r < n-l && a[a.count-1-r] == b[b.count-1-r] { r += 1 }
        guard l+r < n, l+r >= 2 else { return nil }
        if letter(a[l]) || letter(b[l]) {
            while l > 0 && letter(a[l-1]) { l -= 1 }
            while r > 0 && letter(a[a.count-r]) { r -= 1 }
        }
        guard l+r >= 2, (a.prefix(l) + a.suffix(r)).contains(where:\.isLetter) else { return nil }
        let x = String(a[l..<(a.count-r)]), y = String(b[l..<(b.count-r)])
        guard valid(x), valid(y), (x.count <= 6 || x.first!.isASCII),
              (y.count <= 6 || y.first!.isASCII), before.components(separatedBy:x).count == 2,
              !contains(y,in:before), !contains(x,in:after) else { return nil }
        return (x,y)
    }
}

@MainActor final class LocalLearning: ObservableObject {
    nonisolated static let pad = "@dictation"
    nonisolated static func canAuthorize(_ id:String) -> Bool {
        let lower = id.lowercased()
        guard id.count <= 200, id.range(of:#"^[a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9_-]+)+$"#,options:.regularExpression) != nil else { return false }
        let blocked = ["fewerkeys","terminal","iterm","kitty","alacritty","wezterm","ghostty","warp-terminal",
                       "password","keychain","securityagent","loginwindow","bitwarden","keepass","dashlane",
                       "lastpass","protonpass","credential","authenticator","systempreferences","wallet","secureinput"]
        return !blocked.contains(where:lower.contains)
    }
    enum Feedback:Equatable { case idle, watching, pending, skipped, cancelled, reviewed }
    private let store:LearningStore?
    @Published private var data = Profile()
    @Published private(set) var failure = false
    @Published private(set) var feedback = Feedback.idle
    private var last: (id:UUID, prior:LearnedPair?)?
    let watch = EditRangeWatch()
    var enabled:Bool { data.enabled && !failure }
    var apps:[String:String] { data.apps }
    var pairs:[LearnedPair] { data.pairs }
    var stats:LearningStats { data.stats }
    var prompt:String { data.custom ?? Writer.prompt }
    var canUndo:Bool { last != nil || feedback == .watching }
    init(store:LearningStore? = nil) {
        self.store = store
        do { data = try store?.load() ?? Profile() }
        catch { failure = true }
    }
    @discardableResult private func save(_ change:(inout Profile)->Void) -> Bool {
        guard !failure else { return false }
        var updated = data
        change(&updated)
        do { try store?.save(updated); data = updated; return true }
        catch { watch.cancel(); failure = true; data.enabled = false; return false }
    }
    func allowed(_ scope:String) -> Bool {
        enabled && (scope == Self.pad || (apps[scope] != nil && Self.canAuthorize(scope)))
    }
    func resetTake() {
        watch.cancel()
        last = nil
        feedback = .idle
    }
    func setEnabled(_ value:Bool) {
        resetTake()
        save { $0.enabled = value }
    }
    func authorize(_ apps:[String:String]) {
        guard enabled else { return }
        save { d in
            for (id,name) in apps where d.apps.count < 40 && Self.canAuthorize(id) {
                d.apps[id] = String(name.prefix(100))
            }
        }
    }
    func revoke(_ id:String) {
        resetTake()
        save { d in d.apps[id] = nil; d.pairs.removeAll{$0.scope == id} }
    }
    func remove(_ id:UUID) {
        resetTake()
        save { $0.pairs.removeAll{$0.id == id} }
    }
    func approve(_ id:UUID,shared:Bool) {
        guard let i = pairs.firstIndex(where:{$0.id == id}) else { return }
        resetTake()
        save { d in d.pairs[i].approved = true; d.pairs[i].shared = shared }
    }
    @discardableResult func savePair(id:UUID?,scope:String,source:String,target:String,shared:Bool) -> Bool {
        guard scope == Self.pad || apps[scope] != nil, TermCheck.valid(source), TermCheck.valid(target),
              source != target, !pairs.contains(where:{$0.id != id && $0.scope == scope && $0.source == source && $0.target == target}),
              pairs.count < 200 || pairs.contains(where:{$0.id == id}) else { return false }
        resetTake()
        return save { d in
            d.pairs.removeAll{$0.id == id}
            d.pairs.insert(LearnedPair(id:id ?? UUID(),scope:scope,source:source,target:target,count:1,approved:true,shared:shared),at:0)
        }
    }
    @discardableResult func savePrompt(_ text:String) -> Bool {
        let x = text.trimmingCharacters(in:.whitespacesAndNewlines)
        guard !x.isEmpty, x.count <= 1600, x.utf8.count <= 6400,
              x.range(of:#"<\||\|>|</?think|[\x00-\x09\x0b-\x1f\x7f-\x9f\u200b\u202a-\u202e\u2066-\u2069]"#,options:[.regularExpression,.caseInsensitive]) == nil else { return false }
        return save { $0.custom = x == Writer.prompt ? nil : x }
    }
    func export(to url:URL) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(pairs).write(to:url,options:.atomic)
    }
    func clear() {
        resetTake()
        do {
            if let url = store?.url, FileManager.default.fileExists(atPath:url.path) { try FileManager.default.removeItem(at:url) }
            data = Profile()
            failure = false
        } catch { failure = true; data.enabled = false }
    }

    func context(_ raw:String,scope:String?) -> WritingContext {
        var result = WritingContext(custom:failure ? nil : data.custom)
        guard let scope, allowed(scope), !TermCheck.sensitive(raw),
              raw.range(of:"[“”「」『』\"]",options:.regularExpression) == nil else { return result }
        // A conflict must be resolved in the vocabulary, never by arbitrary ordering.
        let eligible = pairs.filter { $0.approved && ($0.scope == scope || $0.shared) }
        var seen = Set<String>()
        for pair in eligible where TermCheck.contains(pair.source,in:raw) {
            guard raw.count >= pair.source.count+2, !TermCheck.contains(pair.target,in:raw),
                  raw.components(separatedBy:pair.source).count == 2,
                  !eligible.contains(where:{$0.source == pair.source && $0.target != pair.target}),
                  seen.insert(pair.source).inserted else { continue }
            result.hints.append(pair)
            if result.hints.count == 3 { break }
        }
        return result
    }
    func recordUse(_ context:WritingContext, output:String) {
        guard enabled, !context.hints.isEmpty else { return }
        save { d in
            d.stats.suggested += context.hints.count
            d.stats.applied += context.hints.filter {
                TermCheck.contains($0.target,in:output) && !TermCheck.contains($0.source,in:output)
            }.count
        }
    }
    func skip(_ scope:String) {
        guard allowed(scope) else { return }
        feedback = .skipped
        save { d in d.stats.attempts += 1; d.stats.skipped += 1 }
    }
    func correction(_ scope:String, original:String, edited:String) {
        guard allowed(scope) else { return }
        guard let (x,y) = TermCheck.pair(from:original,to:edited) else { skip(scope); return }
        let prior = pairs.first { $0.scope == scope && $0.source == x && $0.target == y }
        guard prior != nil || pairs.count < 200 else { skip(scope); return }
        var item = prior ?? LearnedPair(scope:scope,source:x,target:y,count:0,approved:false,shared:false)
        item.count += 1
        if save({ d in
            d.stats.attempts += 1; d.stats.observed += 1
            d.pairs.removeAll{$0.id == item.id}
            d.pairs.insert(item,at:0)
        }) {
            last = (item.id,prior)
            feedback = item.approved ? .reviewed : .pending
        }
    }
    func undoLast() {
        if feedback == .watching { resetTake(); feedback = .cancelled; return }
        guard let last else { return }
        if save({ d in
            d.pairs.removeAll{$0.id == last.id}
            if let old = last.prior { d.pairs.insert(old,at:0) }
            d.stats.attempts = max(0,d.stats.attempts-1)
            d.stats.observed = max(0,d.stats.observed-1)
        }) {
            self.last = nil
            feedback = .cancelled
        }
    }
    func observe(_ scope:String, original:String) {
        guard allowed(scope) else { watch.cancel(); return }
        feedback = .watching
        watch.observe { [weak self] change in
            guard let self, self.feedback == .watching, self.allowed(scope) else { return }
            if let change { self.correction(scope,original:original,edited:change) }
            else { self.skip(scope) }
        }
    }
}
